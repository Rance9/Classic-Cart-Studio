// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Console Composer's execution: chosen files from one or more verified backups put on THIS console's data storage, in the files image
// (ram/ccsfiles, scope "compose": clover/profiles/, hakchi/games/, ccs/), under the STRICT policy and its own boundary Gate.ComposerWrites:
//   rebuild   sources: backups of this console (any dates); each chosen file is taken from the backup named for it
//   migrate   source: a backup of ANOTHER console. Only its user files and Classic Cart Studio data move; this console keeps its own startup
//             software, bootloaders, storage table and identity (none of those is ever written here). What cannot move is listed.
//   plan      every source verified from scratch and bound (Evidence); each file read from the source's data storage and checked against
//             that backup's own file list (SHA-256) when it has one; the console's current state of each target read (stat); a complete
//             backup of the console as it is now, made in this session and bound with the session; one-time confirmation
//   execute   the console, every source and the protective backup held read-only and verified again; the record saved first; then each
//             file once (stage, compare, new name, rename, sync, read back); the first failure stops every later change
// A shared composition file (Compose/) only describes choices: it can never authorize a write or stand in for any of this.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Ext4;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CcsBackup.Engine
{
    public sealed class ComposeItem { public string SourceBackup, SourcePath, TargetPath; }

    public sealed class ComposePlan
    {
        public string Kind, Hwid, ConsoleTag, Session, Digest, Nonce, Refusal; public DateTime ExpiresUtc; public bool Simulated;
        public List<BoundArchive> Sources = new List<BoundArchive>(); public BoundArchive Protective;
        public List<PlannedFileChange> Changes = new List<PlannedFileChange>(); public List<string> Skipped = new List<string>(), Notes = new List<string>();
        public JObj ToJson() => new JObj
        {
            { "kind", Kind }, { "console_tag", ConsoleTag }, { "evidence", Sources.Concat(new[] { Protective }).Where(x => x != null).Select(x => (object)x.ToJson()).ToList() },
            { "changes", Changes.Select(c => (object)new JObj { { "op", c.Op }, { "path", c.Path }, { "new_sha256", c.NewSha256 }, { "bytes", c.Bytes }, { "old", c.OldState } }).ToList() },
            { "skipped", Skipped }, { "notes", Notes }, { "refusal", Refusal }, { "digest", Digest }, { "nonce", Nonce }, { "expires_utc", ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) },
        };
    }

    public static class ComposerEngine
    {
        static string Sha(byte[] b) { using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(b)); }

        /// <summary>a file from a verified backup's data storage, checked against that backup's own file list when it has one</summary>
        internal static byte[] FileOf(string backup, string path, out string why)
        {
            why = null;
            try
            {
                var m = History.Peek(backup);
                var dev = (m?.O("layout")?.A("partitions") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault(x => x.S("label") == "data" || x.S("label") == "rootfs_data")?.S("device");
                using (var z = ZipReader.Open(backup, BackupFormat.Allowed))
                {
                    var e = dev == null ? null : z.Find("restore/" + dev + ".img"); if (e == null || e.Method != 0) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_has_no_data_storage"); return null; }
                    var fs = new Ext4Reader(z.StoredWindow(e)); var ino = fs.Lookup("/" + path);
                    if (ino == null) { why = global::CcsBackup.L10n.Msg.T("workbench.composer_engine.not_in_that_backup"); return null; }
                    if (!fs.IsRegular(ino.Value)) { why = global::CcsBackup.L10n.Msg.T("workbench.composer_engine.not_a_regular_file_in_that"); return null; }
                    if (fs.FileSize(fs.Inode(ino.Value)) > FilesEngine.MaxFileBytes) { why = global::CcsBackup.L10n.Msg.T("workbench.composer_engine.larger_than", "size", Units.Gb(FilesEngine.MaxFileBytes)); return null; }
                    var b = fs.ReadAll(ino.Value, FilesEngine.MaxFileBytes);
                    var inv = z.Find(BackupFormat.InventoryName);
                    if (inv != null)
                    {
                        Dictionary<string, object> d; using (var st = z.OpenMember(inv)) using (var r = new StreamReader(st)) d = Json.Parse(r.ReadToEnd());
                        var row = (d.A("entries") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault(x => x.S("path") == "/" + path);
                        if (row != null && row.S("sha256") != null && row.S("sha256") != Sha(b)) { why = global::CcsBackup.L10n.Msg.T("workbench.composer_engine.its_bytes_differ_from_the_backup"); return null; }
                    }
                    return b;
                }
            }
            catch (Exception ex) when (ex is IOException || ex is Ext4Exception || ex is InvalidDataException) { why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.it_could_not_be_read_2", "error", ex.Message); return null; }
        }

        /// <summary>kind: "rebuild" (sources are this console's backups) or "migrate" (one source, another console's backup)</summary>
        public static (ComposePlan plan, string why) Plan(RecoveryConsole con, EngineContext ctx, string kind, IList<ComposeItem> items)
        {
            if (con.Profile != SessionProfile.Files) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_is_not_in_a_file"));
            if (kind != "rebuild" && kind != "migrate") return (null, global::CcsBackup.L10n.Msg.T("workbench.composer_engine.unknown_composition"));
            if (items == null || items.Count == 0) return (null, global::CcsBackup.L10n.Msg.T("workbench.composer_engine.nothing_was_chosen"));
            var id = con.Identify(); var mw = ConsoleModels.RefusalFor(id, "composition") ?? ConsoleData.Refusal(id); if (mw != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", mw));
            var p = new ComposePlan { Kind = kind, Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, Simulated = con.Simulated };
            var verified = new Dictionary<string, Verification>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in items.Select(i => i.SourceBackup).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(src) || !File.Exists(src)) return (null, global::CcsBackup.L10n.Msg.T("workbench.composer_engine.source_backup_is_missing", "src", src));
                var v = Verifier.VerifyFile(src, null, ctx.Cancelled);
                if (!v.Ok) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.did_not_pass_its_check", "file", Path.GetFileName(src), "problems", v.Problems[0]));
                if (v.Simulated != con.Simulated) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.simulated_console_s_backup_and_a"));
                if (v.Model == null || v.Model != (id.Model ?? ConsoleModels.Nes)) return (null, global::CcsBackup.L10n.Msg.T("workbench.composer_engine.is_a_backup_of_not_of", "file", Path.GetFileName(src), "name", v.Model?.Name ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.console_this_version_does_not_support"), "model", (id.Model ?? ConsoleModels.Nes).Name));
                bool same = ConsoleIdentity.SameConsole(v.Hwid, id.Hwid);
                if (kind == "rebuild" && !same) return (null, global::CcsBackup.L10n.Msg.T("workbench.composer_engine.is_a_backup_of_another_console", "file", Path.GetFileName(src)));
                if (kind == "migrate" && same) return (null, global::CcsBackup.L10n.Msg.T("workbench.composer_engine.is_a_backup_of_this_console", "file", Path.GetFileName(src)));
                var rw = kind == "migrate" ? ConsoleData.RegionRefusal(v.Model, v.Region, id.Region) : null; if (rw != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", rw));
                verified[src] = v; p.Sources.Add(BoundArchive.From(kind == "migrate" ? global::CcsBackup.L10n.Msg.T("workbench.composer_engine.source_backup_of_another_console") : global::CcsBackup.L10n.Msg.T("workbench.composer_engine.source_backup"), src, v));
            }
            if (kind == "migrate" && p.Sources.Count != 1) return (null, global::CcsBackup.L10n.Msg.T("workbench.composer_engine.migration_takes_one_source_console_s"));
            var targets = new HashSet<string>(StringComparer.Ordinal);
            foreach (var it in items)
            {
                var target = it.TargetPath ?? it.SourcePath;
                if (!FilesEngine.PathOk(it.SourcePath ?? "") || !FilesEngine.PathOk(target)) { p.Skipped.Add(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.not_a_file_name_this_accepts", "source_path", it.SourcePath ?? "?")); continue; }
                if (!FilesEngine.InScope("compose", target)) { p.Skipped.Add(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.not_something_console_composer_moves_only", "target", target)); continue; }
                if (SegaCleanup.NeverWritten(target)) { p.Skipped.Add(target + ": " + SegaCleanup.NotWritten); continue; }
                if (!targets.Add(target)) return (null, global::CcsBackup.L10n.Msg.T("workbench.composer_engine.is_chosen_twice", "target", target));
                var bytes = FileOf(it.SourceBackup, it.SourcePath, out var why);
                if (bytes == null) { p.Skipped.Add(it.SourcePath + ": " + why); continue; }
                var (state, n) = con.FileStat("compose", target);
                if (state == "folder" || state == "link" || state == "special") { p.Skipped.Add(global::CcsBackup.L10n.Msg.T("workbench.package_composer.skipped_kind_on_console", "state", state, "target", target)); continue; }
                var sha = Sha(bytes);
                if (state == sha) { p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.is_already_the_same_on_this", "target", target)); continue; }
                p.Changes.Add(new PlannedFileChange { Op = "put", Path = target, Data = bytes, Bytes = bytes.LongLength, NewSha256 = sha, OldState = state, OldBytes = n });
            }
            if (p.Changes.Count == 0) { p.Refusal = global::CcsBackup.L10n.Msg.T("workbench.composer_engine.nothing_needs_to_change_on_this", "skipped", (p.Skipped.Count > 0 ? "yes" : "no")); return (p, null); }
            if (kind == "migrate") p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.this_console_keeps_its_own_startup"));
            if (p.Changes.Any(c => c.OldState != "absent")) p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.files_on_this_console_will_be", "count", p.Changes.Count(c => c.OldState != "absent")));
            // protect: the console as it is now, in this session (strict policy)
            ctx.Say("protect", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backing_up_the_console_as_it"));
            var prot = CaptureEngine.Run(con, ctx);
            if (!prot.Ok || prot.Verification == null || !prot.Verification.Ok || !ConsoleIdentity.SameConsole(prot.Verification.Hwid, id.Hwid) || !prot.Verification.RestoreReady)
                return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.backup_of_the_console_as_it", "problem", prot.Problem ?? prot.State));
            p.Protective = BoundArchive.From(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.backup_made_just_now_before_composing"), prot.PrimaryPath, prot.Verification, con.SessionId);
            var room = Capacity.Check(prot.PrimaryPath, p.Changes, out var need, out var have); if (room != null) return (null, global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_written", "room", room));
            p.Notes.Add(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.space_about_of_the_available_on", "size", Units.Gb(need), "size_2", Units.Gb(have)));
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow; p.Digest = DigestOf(p);
            return (p, null);
        }

        static string DigestOf(ComposePlan p)
        {
            var sb = new StringBuilder("ccs-compose-plan/1\n").Append(p.Kind).Append('\n').Append(ConsoleIdentity.NormalizeHwid(p.Hwid)).Append('\n').Append(p.Session).Append('\n');
            foreach (var s in p.Sources) sb.Append(s.DigestLine()).Append('\n');
            sb.Append(p.Protective?.DigestLine()).Append('\n');
            foreach (var c in p.Changes) sb.Append(c.Path).Append(' ').Append(c.NewSha256).Append(' ').Append(c.Bytes.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(c.OldState).Append('\n');
            sb.Append(p.Nonce);
            using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        public static FileOutcome Execute(RecoveryConsole con, ComposePlan plan, string digest, string nonce, EngineContext ctx)
        {
            var o = new FileOutcome();
            FileOutcome Refuse(string why) { o.State = "refused"; o.Problem = why; return o; }
            if (plan == null || plan.Refusal != null) return Refuse(plan?.Refusal ?? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.no_plan"));
            if (digest != plan.Digest || nonce != plan.Nonce || plan.Nonce == null || DigestOf(plan) != plan.Digest) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.confirmation_does_not_match_the_reviewed"));
            if (DateTime.UtcNow > plan.ExpiresUtc) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.confirmation_is_more_than_10_minutes"));
            if (con.SessionId != plan.Session || plan.Protective?.Session != plan.Session) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.console_was_connected_again_after_the"));
            var id = con.Identify();
            if (!ConsoleIdentity.SameConsole(id.Hwid, plan.Hwid)) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.different_console_is_connected_now_nothing"));
            using (var hold = Evidence.Hold.Open(plan.Sources.Select(s => s.Path).Concat(new[] { plan.Protective.Path }).ToArray()))
            {
                if (hold.Problem != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.backup_the_composition_relies_on_cannot", "problem", hold.Problem));
                foreach (var s in plan.Sources) { var why = Evidence.Recheck(s, s.Hwid, con.Simulated, null, ctx.Cancelled); if (why != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_2", "why", why)); }
                var pw = Evidence.Recheck(plan.Protective, plan.Hwid, con.Simulated, con.SessionId, ctx.Cancelled); if (pw != null) return Refuse(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed", "value", pw));
                Record rec;
                try { rec = Record.Start(ctx.Settings.RecordsFolder, Guid.NewGuid().ToString("N").Substring(0, 12), "compose", new JObj { { "plan", plan.ToJson() }, { "console_tag", plan.ConsoleTag }, { "simulated", con.Simulated } }); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return Refuse(global::CcsBackup.L10n.Msg.T("workbench.composer_engine.composition_s_record_could_not_be", "error", ex.Message)); }
                plan.Nonce = null;
                o.RecordFile = rec.File; var log = new List<object>();
                var auth = new WriteAuthority(plan.Digest, plan.Hwid, plan.Changes.Select(c => "put:" + c.Path).ToArray(), () => con.Simulated || Gate.ComposerWrites, Gate.ComposerText);
                rec.State("writing"); con.Card("writing");
                foreach (var c in plan.Changes)
                {
                    if (ctx.Cancelled()) { rec.State("stopped", global::CcsBackup.L10n.Msg.T("workbench.composer_engine.canceled_between_files")); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.composer_engine.canceled_files_written", "done", (o.Done.Count == 0 ? "yes" : "no"), "list", !(o.Done.Count == 0) ? (object)(string.Join(", ", o.Done)) : null); return o; }
                    ctx.Say("compose", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.writing", "path", c.Path));
                    WriteResult r;
                    try { r = con.FileStep("put", "compose", c.Path, c.NewSha256, c.OldState, c.Data, auth); }
                    catch (GateClosedException ex) { rec.State("refused", ex.Message); o.State = "refused"; o.Problem = ex.Message; return o; }
                    log.Add(new JObj { { "path", c.Path }, { "state", r.Ok ? "written-and-read-back" : "failed" }, { "detail", r.Line ?? r.Problem }, { "at", Record.Now() } }); rec.Set("changes", log).Save();
                    if (!r.Ok) { rec.State("stopped", r.Problem); con.Card("stopped"); o.State = "stopped"; o.Problem = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.stopped_at_nothing_more_was_changed", "path", c.Path, "problem", global::CcsBackup.L10n.Msg.Reason(r.Problem)); return o; }
                    o.Done.Add(c.Path);
                }
                rec.State("changed"); con.Card("done"); o.State = "changed"; return o;
            }
        }
    }
}
