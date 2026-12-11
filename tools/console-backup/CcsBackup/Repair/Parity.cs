// Classic Cart Studio console backup engine: PAR2 parity for a finished backup, and the one-file transport copy. Copyright (C) 2026 Rance9.
// GPL-3.0-or-later.
//   Protect    parity for ONE complete backup that passes its full check: "<backup>.par2" (the index) and its volume files beside it
//              (Par2Native: the single-file host's libpar2, or ccs-par2.dll in Classic Cart Studio for Windows), then checked at once, and
//              its parameters recorded in "<backup>.parity.json" (ccs-backup-parity/1). The parity protects the backup file only; nothing
//              protects itself. A damaged or unfinished backup is never given parity.
//   Check      the backup against its parity (reads only).
//   Rebuild    a damaged backup rebuilt from its parity into a NEW file "<name> (repaired with parity <time>).zip", then given the full
//              check; the damaged file and the parity are only read. Recovery is only as good as the intact parity: a backup damaged
//              beyond its recovery blocks cannot be rebuilt, and nothing is written then.
//   Transport  one file to move or store a protected backup: an outer ZIP "<name> (one file with parity).zip" holding backup/<name>.zip,
//              parity/<its .par2 files> and transport.json (each member's SHA-256 and size), all stored. The outer file is not itself
//              protected by that parity. Unpack writes the backup and its parity into a chosen folder (new names, never over a file) and
//              compares each part with transport.json. A part damaged on the way is still unpacked: the parity is there to rebuild the backup
//              (into a new file, checked in full); a damaged parity file only lowers what can be rebuilt. Nothing is called a backup unless it
//              passes its own full check.
using CcsBackup.Archive;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CcsBackup.Repair
{
    public sealed class ParityResult
    {
        public bool Ok; public string Text, OutputPath, RecordPath; public Par2Report Report; public Verification OutputCheck;
    }

    public static class Parity
    {
        public const string RecordSchema = "ccs-backup-parity/1", TransportSchema = "ccs-backup-transport/1", TransportDescriptor = "transport.json";
        public static string IndexOf(string backup) => backup + ".par2";
        public static string RecordOf(string backup) => backup + ".parity.json";
        /// <summary>the backup's parity files as they are on disk: the index and its volumes (name.volNNN+MMM.par2)</summary>
        public static List<string> FilesOf(string backup)
        {
            var dir = Path.GetDirectoryName(backup); var name = Path.GetFileName(backup);
            var l = new List<string>(); if (File.Exists(IndexOf(backup))) l.Add(IndexOf(backup));
            if (Directory.Exists(dir)) l.AddRange(Directory.GetFiles(dir, name + ".vol*.par2").OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
            return l;
        }
        static string Sha(string path) { using (var f = File.OpenRead(path)) using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(f)); }
        static Action<Par2Stage, int> Stages(Action<string, long, long> p, string what) => (st, pm) => p?.Invoke(what + " (" + st + ")", pm, 1000);

        public static ParityResult Protect(string backup, int percent, Action<string, long, long> progress = null, CancellationToken cancel = default)
        {
            var r = new ParityResult();
            if (!Par2Native.Available) { r.Text = Par2Native.UnavailableReason; return r; }
            if (FilesOf(backup).Count > 0) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.this_backup_already_has_recovery_data"); return r; }
            var v = External.AnyBackup.Verify(backup, null, () => cancel.IsCancellationRequested, (d, t) => progress?.Invoke(global::CcsBackup.L10n.Msg.T("workbench.parity.checking_the_backup"), d, t));
            if (!v.Ok) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.recovery_data_is_made_only_for", "problems", v.Problems.FirstOrDefault()); return r; }
            var c = Par2Native.Create(backup, IndexOf(backup), percent, 1, 0, Stages(progress, global::CcsBackup.L10n.Msg.T("workbench.parity.making_recovery_data")), cancel); r.Report = c;
            if (!c.Ok) { r.Text = c.Message; return r; }
            var k = Par2Native.Verify(IndexOf(backup), backup, 0, Stages(progress, global::CcsBackup.L10n.Msg.T("workbench.parity.checking_the_recovery_data")), cancel);
            var rec = new JObj
            {
                { "schema", RecordSchema }, { "backup", Path.GetFileName(backup) }, { "backup_sha256", v.ArchiveSha256 }, { "backup_bytes", v.Bytes },
                { "percent", (long)percent }, { "block_size", (long)c.BlockSize }, { "source_blocks", (long)c.SourceBlocks }, { "recovery_blocks", (long)c.RecoveryBlocks },
                { "recovery_files", (long)c.RecoveryFiles }, { "parity_bytes", c.ParityBytes }, { "library", Par2Native.LibraryVersion }, { "host", Par2Native.HostVersion + " " + Par2Native.HostArchitecture },
                { "files", FilesOf(backup).Select(f => (object)new JObj { { "name", Path.GetFileName(f) }, { "bytes", new FileInfo(f).Length }, { "sha256", Sha(f) } }).ToList() },
                { "created_utc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) }, { "check", k.Status.ToString() }, { "check_text", k.Message },
            };
            Durable.WriteAtomic(RecordOf(backup), Json.Bytes(rec)); r.RecordPath = RecordOf(backup);
            r.Ok = k.Ok; r.Report = c; r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.recovery_data_did_not_pass_its", "form", (k.Ok ? "yes" : "no"), "error", c.Message, "error_2", !(k.Ok) ? (object)(k.Message) : null);
            return r;
        }

        public static ParityResult Check(string backup, Action<string, long, long> progress = null, CancellationToken cancel = default)
        {
            var r = new ParityResult();
            if (!Par2Native.Available) { r.Text = Par2Native.UnavailableReason; return r; }
            if (!File.Exists(IndexOf(backup))) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.this_backup_has_no_recovery_data"); return r; }
            var k = Par2Native.Verify(IndexOf(backup), backup, 0, Stages(progress, global::CcsBackup.L10n.Msg.T("workbench.parity.checking_against_the_recovery_data")), cancel);
            r.Report = k; r.Ok = k.Ok; r.Text = k.Message; return r;
        }

        public static ParityResult Rebuild(string backup, Action<string, long, long> progress = null, CancellationToken cancel = default)
        {
            var r = new ParityResult();
            if (!Par2Native.Available) { r.Text = Par2Native.UnavailableReason; return r; }
            var dir = Path.GetDirectoryName(backup);
            var outName = Path.GetFileNameWithoutExtension(backup) + " (repaired with parity " + DateTime.Now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture) + ").zip";
            var output = Path.Combine(dir, outName);
            if (File.Exists(output)) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.file_with_the_repaired_name_already"); return r; }
            // The native rebuild works in a hidden folder named after its output, beside it, holding a file with the backup's own name, and
            // checks and names its result with ordinary Windows paths (at most 260 characters). Two long names in one path passed that limit
            // in an ordinary backup folder (the parity library wrote the file, the host could not find it, and its working folder with a
            // whole backup in it was left behind), so the rebuild gets a short new name and the result is renamed beside it once the native
            // rebuild succeeds.
            var temp = Path.Combine(dir, "~ccs-rebuild-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            var k = Par2Native.Repair(IndexOf(backup), backup, temp, 0, Stages(progress, global::CcsBackup.L10n.Msg.T("workbench.parity.rebuilding_from_the_recovery_data")), cancel); r.Report = k;
            if (k.Status == Par2Status.NotNeeded) { r.Ok = true; r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.backup_is_intact_nothing_needed_rebuilding"); return r; }
            k.Message = (k.Message ?? "").Replace(Path.GetFileName(temp), outName);
            if (!k.Ok) { r.Text = k.Message; return r; }
            try { File.Move(temp, output); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { try { File.Delete(temp); } catch (Exception) { } r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.rebuilt_file_could_not_be_named", "out_name", outName, "message", ex.Message.TrimEnd('.')); return r; }
            var v = External.AnyBackup.Verify(output, null, () => cancel.IsCancellationRequested, (d, t) => progress?.Invoke(global::CcsBackup.L10n.Msg.T("workbench.parity.checking_the_rebuilt_backup"), d, t)); r.OutputCheck = v; r.OutputPath = output;
            r.Ok = v.Ok; r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.rebuilt_file_does_not_pass_the", "form", (v.Ok ? "yes" : "no"), "error", k.Message, "problems", !(v.Ok) ? (object)(v.Problems.FirstOrDefault()) : null);
            return r;
        }

        public static ParityResult MakeTransport(string backup, string destinationFolder, Action<string, long, long> progress = null, CancellationToken cancel = default)
        {
            var r = new ParityResult();
            var files = FilesOf(backup);
            if (files.Count == 0) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.make_the_backup_s_recovery_data"); return r; }
            var k = Check(backup, progress, cancel); if (!k.Ok) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.backup_does_not_match_its_recovery", "text", k.Text); return r; }
            var outPath = Path.Combine(destinationFolder, Path.GetFileNameWithoutExtension(backup) + " (one file with parity).zip");
            if (File.Exists(outPath)) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.file_with_that_name_already_exists"); return r; }
            var tmp = outPath + ".partial"; var rows = new List<object>();
            try
            {
                using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.ReadWrite))
                {
                    var w = new ZipWriter(f, DateTime.Now);
                    var readme = Encoding.UTF8.GetBytes("CCS Console Workbench - a console backup with its parity, in one file\r\n\r\nOpen it with CCS Console Workbench (Backup Repair, Unpack a One-File Copy). It checks every part, then the backup\r\nagainst its parity (rebuilding a new file when it is damaged and the parity can), then the backup's own full check.\r\nThe parity protects the backup inside; it does not protect this outer file.\r\n");
                    w.Add("README.txt", true, s => s.Write(readme, 0, readme.Length));
                    foreach (var (src, name) in new[] { (backup, "backup/" + Path.GetFileName(backup)) }.Concat(files.Select(p => (p, "parity/" + Path.GetFileName(p)))))
                    {
                        if (cancel.IsCancellationRequested) throw new OperationCanceledException();
                        progress?.Invoke(global::CcsBackup.L10n.Msg.T("workbench.parity.copying", "file", Path.GetFileName(src)), 0, 0);
                        var e = w.Add(name, false, o => { using (var s = File.OpenRead(src)) Streams.Copy(s, o, -1, () => cancel.IsCancellationRequested); }, true);
                        rows.Add(new JObj { { "name", name }, { "bytes", e.info.Size }, { "sha256", e.sha256 } });
                    }
                    var desc = Json.Bytes(new JObj { { "schema", TransportSchema }, { "backup", "backup/" + Path.GetFileName(backup) }, { "members", rows }, { "created_utc", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) } });
                    w.Add(TransportDescriptor, true, s => s.Write(desc, 0, desc.Length));
                    w.Finish(); f.Flush(true);
                }
                File.Move(tmp, outPath);
            }
            catch (OperationCanceledException) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.canceled_no_one_file_copy_was"); return r; }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            r.Ok = true; r.OutputPath = outPath; r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.made_the_backup_and_its_recovery", "file", Path.GetFileName(outPath), "files_count", files.Count);
            return r;
        }

        public static ParityResult Unpack(string transport, string destinationFolder, Action<string, long, long> progress = null, CancellationToken cancel = default)
        {
            var r = new ParityResult(); var written = new List<string>(); var damaged = new List<string>();
            try
            {
                using (var z = ZipReader.Open(transport, n => n == "README.txt" || n == TransportDescriptor || n.StartsWith("backup/") || n.StartsWith("parity/")))
                {
                    var de = z.Find(TransportDescriptor) ?? throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.parity.it_is_not_a_one_file", "transport_descriptor", TransportDescriptor));
                    Dictionary<string, object> d; using (var s = z.OpenMember(de)) using (var t = new StreamReader(s)) d = Json.Parse(t.ReadToEnd());
                    if (d.S("schema") != TransportSchema) throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.parity.it_is_not_a_one_file_copy_this"));
                    string backupOut = null;
                    foreach (var m in (d.A("members") ?? new List<object>()).OfType<Dictionary<string, object>>())
                    {
                        var name = m.S("name") ?? ""; var file = name.Substring(name.IndexOf('/') + 1);
                        if (!(name.StartsWith("backup/") || name.StartsWith("parity/")) || file.Length == 0 || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || file.Contains("..")) throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.parity.it_names_a_file_that_is", "name", name));
                        var e = z.Find(name) ?? throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.parity.is_listed_but_missing", "name", name));
                        var target = Path.Combine(destinationFolder, file);
                        if (File.Exists(target)) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.parity.already_exists_in_the_folder_nothing", "file", file));
                        progress?.Invoke("Unpacking " + file, 0, 0);
                        string sha;
                        // stored parts are read raw: a part damaged on the way is still unpacked, for the parity to rebuild
                        using (var s = e.Method == 0 ? z.StoredWindow(e) : z.OpenMember(e)) using (var o = new FileStream(target, FileMode.CreateNew, FileAccess.Write)) { written.Add(target); var h = new HashingSink(o, null, () => cancel.IsCancellationRequested); Streams.Copy(s, h, -1, () => cancel.IsCancellationRequested); h.Finish(); sha = h.Sha256; o.Flush(true); }
                        if (sha != m.S("sha256") || new FileInfo(target).Length != m.L("bytes")) damaged.Add(file);
                        if (name == d.S("backup")) backupOut = target;
                    }
                    if (backupOut == null) throw new InvalidDataException(global::CcsBackup.L10n.Msg.T("workbench.parity.it_holds_no_backup"));
                    r.OutputPath = backupOut;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ZipFormatException || ex is OperationCanceledException)
            {
                foreach (var w in written) try { File.Delete(w); } catch { }
                r.Text = ex is OperationCanceledException ? global::CcsBackup.L10n.Msg.T("workbench.parity.canceled_nothing_was_kept") : global::CcsBackup.L10n.Msg.T("workbench.parity.one_file_copy_could_not_be", "error", ex.Message); r.OutputPath = null; return r;
            }
            var hurt = damaged.Count == 0 ? "" : global::CcsBackup.L10n.Msg.T("workbench.parity.damaged_on_the_way", "list", string.Join(", ", damaged)) + " ";
            var k = Check(r.OutputPath, progress, cancel);
            if (k.Report?.Status == Par2Status.DamagedRepairable) { var b = Rebuild(r.OutputPath, progress, cancel); b.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.unpacked_to_the_backup_inside_was", "destination_folder", destinationFolder, "hurt", hurt, "text", b.Text); return b; }
            var v = External.AnyBackup.Verify(r.OutputPath, null, () => cancel.IsCancellationRequested); r.OutputCheck = v; r.Ok = v.Ok;
            r.Text = global::CcsBackup.L10n.Msg.T("workbench.parity.unpacked_to_the_backup_does_not", "form", (k.Ok ? "yes" : "no" + "_" + (Par2Native.Available ? "yes" : "no")) + "_" + (v.Ok ? "yes" : "no"), "destination_folder", destinationFolder, "hurt", hurt, "text", !(k.Ok) && (Par2Native.Available) ? (object)(k.Text) : null, "problems", !(v.Ok) ? (object)(v.Problems.FirstOrDefault()) : null);
            return r;
        }
    }
}
