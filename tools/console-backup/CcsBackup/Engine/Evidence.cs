// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The evidence a strict operation (restore, preparation, Return to Original Software, rescue, Console Composer) relies on, bound into its
// reviewed plan and checked again at its write boundary:
//   BoundArchive  one backup file as the plan saw it: its role, path, SHA-256, size, completion time, console, simulated or real, whether
//                 it holds everything a restore needs, a digest of its members (coverage) and the console session that made it (when this
//                 operation made it). Its DigestLine goes into the plan's digest, so a confirmation names exactly these bytes.
//   Hold          opens each bound file for reading and keeps it open, sharing it for reading only: while held, no program can change,
//                 replace, rename or delete it. The check and every later use read the same file. Its Verify makes a held file's
//                 complete check once: a second complete read of a file that cannot change reads the same bytes, so everything that
//                 relies on the file while it is held (the plan's own check, the admission's) uses that one check, each with its own
//                 comparisons. A file the hold could not open this way is checked anew every time.
//                 December 24, 2026: a hold may last from the plan through the confirmation in one session (Preparation.Execute takes
//                 the plan's hold): the file's identity is then checked at the confirmation (Intact: the same file, by its volume and file
//                 number, its size and its last write, through the handle kept open and through the path), and every comparison is made
//                 again from that one complete check. A file the hold no longer covers is checked completely again.
//                 A hold may also start from another worker's complete check (Seed): Install on Console's first backup is verified
//                 completely by the backup worker that made it, which keeps the file open the same way from just before that check until
//                 it ends; Classic Cart Studio opens it the same way while that worker still holds it and keeps it open until the
//                 preparation's worker has opened it too. That worker's record of the file (CarryRecord: its volume and file number, size
//                 and last write, and the check's exact result, CheckText) then stands for the file when the file this hold opened is that
//                 same file, unchanged; anything else, or no record, and the file is checked completely as before.
//   Recheck       the bound file verified again from scratch, under the hold, immediately before the first write: missing, changed,
//                 unreadable, incomplete, another console's, the other kind (simulated/real) or another session's refuses, with nothing
//                 written and the confirmation not used up.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CcsBackup.Engine
{
    public sealed class BoundArchive
    {
        public string Role, Path, Sha256, CompletedUtc, Hwid, Coverage, Session; public long Bytes; public bool Simulated, RestoreReady;
        /// <summary>how a backup made before this session stands for the console's current state in it (Engine/Continuity.cs): "carried"
        /// (the first-time setup's backup, by its one-time token; ProofRef the token) or "matched" (compared part for part on the console;
        /// ProofRef its record). null: made in this session, or not current-state evidence.</summary>
        public string Proof, ProofRef;

        /// <summary>a verified backup, bound as the plan sees it. session: the console session that made it (null when it was not made in
        /// this operation's session).</summary>
        public static BoundArchive From(string role, string path, Verification v, string session = null) => new BoundArchive
        {
            Role = role, Path = path, Sha256 = v.ArchiveSha256, Bytes = v.Bytes, CompletedUtc = v.Manifest?.S("completed_utc"), Hwid = ConsoleIdentity.NormalizeHwid(v.Hwid),
            Simulated = v.Simulated, RestoreReady = v.RestoreReady, Coverage = CoverageOf(v), Session = session,
        };

        /// <summary>a digest of the archive's members (name, size, SHA-256), so the plan says exactly what the file covers</summary>
        public static string CoverageOf(Verification v)
        {
            var sb = new StringBuilder("ccs-coverage/1\n");
            foreach (var kv in v.Members.OrderBy(x => x.Key, StringComparer.Ordinal)) sb.Append(kv.Key).Append(' ').Append(kv.Value.size.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(kv.Value.sha256).Append('\n');
            using (var h = SHA256.Create()) return Hex.Of(h.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
        }

        public string DigestLine() => string.Join("|", Role, Path, Sha256, Bytes.ToString(CultureInfo.InvariantCulture), CompletedUtc, Hwid, Simulated ? "simulated" : "real", RestoreReady ? "restore-ready" : "not-restore-ready", Coverage, Session ?? "-")
            + (Proof == null ? "" : "|" + Proof + ":" + ProofRef);

        public JObj ToJson() => new JObj
        {
            { "role", Role }, { "path", Path }, { "sha256", Sha256 }, { "bytes", Bytes }, { "completed_utc", CompletedUtc }, { "console", ConsoleIdentity.HwidTag(Hwid) },
            { "simulated", Simulated }, { "restore_ready", RestoreReady }, { "coverage", Coverage }, { "session", Session }, { "proof", Proof },
        };
    }

    public static class Evidence
    {
        /// <summary>Open files kept open for reading only, shared for reading only: no one can write, replace, rename or delete them while
        /// held. Dispose releases them.</summary>
        public sealed class Hold : IDisposable
        {
            readonly List<FileStream> open = new List<FileStream>();
            readonly Dictionary<string, long> held = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);   // full path -> its size
            readonly Dictionary<string, (FileStream f, FileId id)> ids = new Dictionary<string, (FileStream, FileId)>(StringComparer.OrdinalIgnoreCase);
            void Keep(string k, FileStream f) { open.Add(f); held[k] = f.Length; var id = FileId.Of(f); if (id != null) ids[k] = (f, id); }
            readonly Dictionary<string, Verification> seen = new Dictionary<string, Verification>(StringComparer.OrdinalIgnoreCase);
            public string Problem { get; private set; }
            /// <summary>complete checks made under this hold, and checks answered from one already made under it</summary>
            public int Passes { get; private set; }
            public int Reused { get; private set; }
            /// <summary>complete checks this hold took from the worker that made them (Seed)</summary>
            public int Carried { get; private set; }
            /// <summary>the bytes of the files kept open</summary>
            public long Bytes => held.Values.Sum();
            static string Key(string p) { try { return System.IO.Path.GetFullPath(p); } catch (Exception) { return p; } }
            public bool Holds(string path) => !string.IsNullOrEmpty(path) && held.ContainsKey(Key(path));

            /// <summary>one more file kept open the same way; false when it cannot be opened so (it is then not held)</summary>
            public bool Add(string path)
            {
                if (string.IsNullOrEmpty(path)) return false;
                var k = Key(path); if (held.ContainsKey(k)) return true;
                try { var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.None); Keep(k, f); return true; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { return false; }
            }

            /// <summary>The file's complete check (Verifier.VerifyFile), made once while this hold keeps the file open: the next request
            /// for the same file gets that check. Only a check that passed is kept; a file this hold does not keep open is checked anew
            /// every time, as is one whose check failed.</summary>
            public Verification Verify(string path, Func<bool> cancelled = null, Action<long, long> progress = null)
            {
                var k = Key(path ?? "");
                if (seen.TryGetValue(k, out var had)) { Reused++; return had; }
                bool kept = !string.IsNullOrEmpty(path) && File.Exists(path) && Add(path);
                var v = Verifier.VerifyFile(path, null, cancelled, progress); Passes++;
                if (kept && v.Ok) seen[k] = v;
                return v;
            }

            public static Hold Open(params string[] paths)
            {
                var h = new Hold();
                foreach (var p in paths.Where(x => x != null).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try { var f = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.None); h.Keep(Key(p), f); }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { h.Problem = global::CcsBackup.L10n.Msg.T("workbench.evidence.cannot_be_opened_for_checking", "file_not_found_exception", (ex is FileNotFoundException || ex is DirectoryNotFoundException ? "yes" : "no"), "file", System.IO.Path.GetFileName(p), "message", !(ex is FileNotFoundException || ex is DirectoryNotFoundException) ? (object)(ex.Message.TrimEnd('.')) : null); break; }
                }
                return h;
            }
            /// <summary>The complete checks another worker made of files this PC has kept open since (records from CarryRecord, given by
            /// Classic Cart Studio, which kept each file open for reading only from before that worker ended): each file is opened and kept
            /// open here the same way, and its record's check stands for it only when the file opened is the record's file (its volume and
            /// file number), with the same size and last write, and the check passed and covers that size. Every comparison is still made
            /// from that check by whoever asks for it (Verify). A record that does not match leaves the file held and its check to be made
            /// completely when it is asked for. Returns how many checks were taken.</summary>
            public int Seed(IEnumerable<Dictionary<string, object>> records)
            {
                int n = 0;
                foreach (var r in records ?? Enumerable.Empty<Dictionary<string, object>>())
                {
                    var path = r?.S("path"); if (string.IsNullOrEmpty(path)) continue;
                    var k = Key(path); if (seen.ContainsKey(k)) continue;
                    if (!Add(path) || !ids.TryGetValue(k, out var at)) continue;
                    var was = FileId.Parse(r.S("id"), r.L("size"), r.L("written"));
                    if (was == null || !at.id.Same(was, true)) continue;
                    var v = CheckOf(r.S("check"));
                    if (v == null || !v.Ok || v.Bytes != at.f.Length) continue;
                    seen[k] = v; Carried++; n++;
                }
                return n;
            }

            /// <summary>whether this hold made a complete check of the file that passed (Verify then reads nothing)</summary>
            public bool Verified(string path) => !string.IsNullOrEmpty(path) && seen.ContainsKey(Key(path));

            /// <summary>null while every file this hold keeps open is still the same file: by the handle kept open, its volume and file
            /// number, size and last write are what they were when it was opened, and the path names that same file now. Otherwise the
            /// file's name and what differs; its check is then forgotten, so the next Verify reads it completely again.</summary>
            public string Intact()
            {
                foreach (var kv in ids.ToList())
                {
                    string why = null;
                    var now = FileId.Of(kv.Value.f);
                    if (now == null || !now.Same(kv.Value.id, true)) why = "handle";
                    else
                    {
                        try { using (var g = new FileStream(kv.Key, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None)) { var at = FileId.Of(g); if (at == null || !at.Same(kv.Value.id, false)) why = "path"; } }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { why = "path"; }
                    }
                    if (why != null) { seen.Remove(kv.Key); return System.IO.Path.GetFileName(kv.Key) + ": " + why; }
                }
                return null;
            }

            public void Dispose() { foreach (var f in open) try { f.Dispose(); } catch { } open.Clear(); held.Clear(); seen.Clear(); ids.Clear(); }
        }

        /// <summary>a file's identity as Windows keeps it for an open handle: volume serial number and file number, with its size and last
        /// write time (GetFileInformationByHandle)</summary>
        public sealed class FileId
        {
            public uint Volume, IndexHigh, IndexLow, SizeHigh, SizeLow; public long Written;
            /// <summary>the volume and file number as one word ("vvvvvvvv-hhhhhhhhllllllll"), and the size</summary>
            public string Text => Volume.ToString("x8", CultureInfo.InvariantCulture) + "-" + IndexHigh.ToString("x8", CultureInfo.InvariantCulture) + IndexLow.ToString("x8", CultureInfo.InvariantCulture);
            public long Size => ((long)SizeHigh << 32) | SizeLow;
            /// <summary>the identity Text, Size and Written name; null when they do not name one</summary>
            public static FileId Parse(string text, long size, long written)
            {
                if (text == null || text.Length != 25 || text[8] != '-' || size < 0 || written <= 0) return null;
                if (!uint.TryParse(text.Substring(0, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var vol)
                    || !uint.TryParse(text.Substring(9, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var hi)
                    || !uint.TryParse(text.Substring(17, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var lo)) return null;
                return new FileId { Volume = vol, IndexHigh = hi, IndexLow = lo, SizeHigh = (uint)(size >> 32), SizeLow = (uint)(size & 0xffffffff), Written = written };
            }
            public bool Same(FileId o, bool sizeAndTime) => o != null && Volume == o.Volume && IndexHigh == o.IndexHigh && IndexLow == o.IndexLow
                && (!sizeAndTime || SizeHigh == o.SizeHigh && SizeLow == o.SizeLow && Written == o.Written);
            [StructLayout(LayoutKind.Sequential, Pack = 4)]   // BY_HANDLE_FILE_INFORMATION: its FILETIMEs are two DWORDs, 4-byte aligned
            struct Info { public uint Attributes; public long Created, Accessed, Written; public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow; }
            [DllImport("kernel32.dll", SetLastError = true)]
            static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle h, out Info info);
            public static FileId Of(FileStream f)
            {
                try
                {
                    if (f == null || !GetFileInformationByHandle(f.SafeFileHandle, out var i)) return null;
                    return new FileId { Volume = i.Volume, IndexHigh = i.IndexHigh, IndexLow = i.IndexLow, SizeHigh = i.SizeHigh, SizeLow = i.SizeLow, Written = i.Written };
                }
                catch (Exception) { return null; }
            }
        }

        /// <summary>the longest check text a record carries (CarryRecord): the worker reads requests of up to 100,000 characters</summary>
        public const int MaxCheckText = 60000;

        /// <summary>a passed complete check, exactly, as text (CheckOf reads it back): every field of the Verification</summary>
        public static string CheckText(Verification v)
        {
            if (v == null || !v.Ok) return null;
            var o = new JObj
            {
                { "schema", "ccs-check/1" }, { "manifest", v.Manifest }, { "sha256", v.ArchiveSha256 }, { "bytes", v.Bytes },
                { "restore_ready", v.RestoreReady }, { "recovery_baseline", v.RecoveryBaseline }, { "simulated", v.Simulated }, { "relationship_confirmed", v.RelationshipConfirmed }, { "repair_map", v.RepairMap },
                { "hwid", v.Hwid }, { "console_tag", v.ConsoleTag }, { "state_kind", v.StateKind }, { "original_source", v.OriginalSource }, { "model", v.Model?.Id }, { "board", v.Board }, { "region", v.Region },
                { "restore_targets", v.RestoreTargets.Cast<object>().ToList() },
                { "damaged", v.DamagedComponents.Select(kv => (object)new List<object> { kv.Key, kv.Value }).ToList() },
                { "members", v.Members.Select(kv => (object)new List<object> { kv.Key, kv.Value.sha256, kv.Value.md5, kv.Value.size }).ToList() },
            };
            return Json.Write(o);
        }

        /// <summary>the check CheckText wrote; null when the text is not one</summary>
        public static Verification CheckOf(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > MaxCheckText) return null;
            try
            {
                var d = Json.Parse(text);
                if (d.S("schema") != "ccs-check/1" || d.O("manifest") == null || !Hex.IsHex(d.S("sha256"), 64) || d.L("bytes") <= 0) return null;
                var v = new Verification
                {
                    Manifest = d.O("manifest"), ArchiveSha256 = d.S("sha256"), Bytes = d.L("bytes"),
                    RestoreReady = d.B("restore_ready"), RecoveryBaseline = d.B("recovery_baseline"), Simulated = d.B("simulated"), RelationshipConfirmed = d.B("relationship_confirmed"), RepairMap = d.B("repair_map"),
                    Hwid = d.S("hwid"), ConsoleTag = d.S("console_tag"), StateKind = d.S("state_kind"), OriginalSource = d.S("original_source"), Board = d.S("board"), Region = d.S("region"),
                };
                var model = d.S("model"); v.Model = model == null ? null : ConsoleModels.ById(model);
                if (model != null && v.Model == null) return null;
                foreach (var t in d.A("restore_targets") ?? new List<object>()) { if (!(t is string ts)) return null; v.RestoreTargets.Add(ts); }
                foreach (var x in d.A("damaged") ?? new List<object>()) { var p = Items(x); if (p == null || p.Count != 2 || !(p[0] is string a) || !(p[1] is string b)) return null; v.DamagedComponents[a] = b; }
                foreach (var x in d.A("members") ?? new List<object>())
                {
                    var p = Items(x); if (p == null || p.Count != 4 || !(p[0] is string name) || !(p[1] is string sha) || !(p[2] is string md5) || !(p[3] is int || p[3] is long || p[3] is decimal)) return null;
                    v.Members[name] = (sha, md5, Convert.ToInt64(p[3], CultureInfo.InvariantCulture));
                }
                return v;
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidCastException || ex is OverflowException || ex is ArgumentException) { return null; }
        }

        /// <summary>a list inside parsed JSON (the reader gives nested lists as arrays); null when x is not one</summary>
        static List<object> Items(object x) => x is object[] a ? a.ToList() : x is System.Collections.ArrayList al ? al.Cast<object>().ToList() : x as List<object>;

        /// <summary>the record of a backup file this worker checked completely and keeps open for reading only (f, opened before that
        /// check), for the preparation's worker (Hold.Seed): its path, its identity now (by f) and the check. null when its identity cannot
        /// be read, the check did not pass or is too long to carry, or the path no longer names the file f keeps open.</summary>
        public static JObj CarryRecord(FileStream f, string path, Verification v)
        {
            var id = FileId.Of(f); var text = CheckText(v);
            if (id == null || text == null || text.Length > MaxCheckText || id.Size != v.Bytes) return null;
            try { using (var g = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.None)) { var at = FileId.Of(g); if (at == null || !at.Same(id, true)) return null; } }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException) { return null; }
            return new JObj { { "path", System.IO.Path.GetFullPath(path) }, { "id", id.Text }, { "size", id.Size }, { "written", id.Written }, { "check", text } };
        }

        /// <summary>null when the file under the hold is still exactly the bound archive; otherwise the reason, in plain words</summary>
        public static string Recheck(BoundArchive b, string hwid, bool simulated, string session, Func<bool> cancelled) => Recheck(b, hwid, simulated, session, cancelled, out _);

        /// <summary>the same; verification: the new check of the file (null when it was not read). hold: the hold that keeps the plan's
        /// files open; the file's complete check is then the one made under it (Hold.Verify), and every comparison here is made as
        /// before. progress: bytes read so far and in all, while the file is read.</summary>
        public static string Recheck(BoundArchive b, string hwid, bool simulated, string session, Func<bool> cancelled, out Verification verification, Hold hold = null, Action<long, long> progress = null)
        {
            verification = null;
            var name = b?.Role ?? "backup";
            if (b == null || string.IsNullOrEmpty(b.Path) || !Hex.IsHex(b.Sha256, 64)) return global::CcsBackup.L10n.Msg.T("workbench.evidence.plan_does_not_name_its_completely", "name", name);
            if (!File.Exists(b.Path)) return global::CcsBackup.L10n.Msg.T("workbench.evidence.is_missing", "name", name, "path", b.Path);
            var v = hold != null ? hold.Verify(b.Path, cancelled, progress) : Verifier.VerifyFile(b.Path, null, cancelled, progress); verification = v;
            if (!v.Ok) return global::CcsBackup.L10n.Msg.T("workbench.evidence.no_longer_passes_its_check", "name", name, "problems", v.Problems[0]);
            if (v.ArchiveSha256 != b.Sha256 || v.Bytes != b.Bytes) return global::CcsBackup.L10n.Msg.T("workbench.evidence.changed_after_the_review", "name", name);
            if (v.Manifest?.S("completed_utc") != b.CompletedUtc || BoundArchive.CoverageOf(v) != b.Coverage || v.RestoreReady != b.RestoreReady) return global::CcsBackup.L10n.Msg.T("workbench.evidence.does_not_match_what_the_review", "name", name);
            if (!ConsoleIdentity.SameConsole(v.Hwid, hwid) || ConsoleIdentity.NormalizeHwid(v.Hwid) != b.Hwid) return global::CcsBackup.L10n.Msg.T("workbench.evidence.belongs_to_a_different_console", "name", name);
            if (v.Simulated != simulated || b.Simulated != simulated) return global::CcsBackup.L10n.Msg.T("workbench.engine_shared.simulated_console_s_backup_and_a");
            if (b.Session != null && b.Session != session) return global::CcsBackup.L10n.Msg.T("workbench.evidence.was_made_in_an_earlier_connection", "name", name);
            return null;
        }
    }
}
