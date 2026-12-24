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
            readonly Dictionary<string, Verification> seen = new Dictionary<string, Verification>(StringComparer.OrdinalIgnoreCase);
            public string Problem { get; private set; }
            /// <summary>complete checks made under this hold, and checks answered from one already made under it</summary>
            public int Passes { get; private set; }
            public int Reused { get; private set; }
            /// <summary>the bytes of the files kept open</summary>
            public long Bytes => held.Values.Sum();
            static string Key(string p) { try { return System.IO.Path.GetFullPath(p); } catch (Exception) { return p; } }
            public bool Holds(string path) => !string.IsNullOrEmpty(path) && held.ContainsKey(Key(path));

            /// <summary>one more file kept open the same way; false when it cannot be opened so (it is then not held)</summary>
            public bool Add(string path)
            {
                if (string.IsNullOrEmpty(path)) return false;
                var k = Key(path); if (held.ContainsKey(k)) return true;
                try { var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.None); open.Add(f); held[k] = f.Length; return true; }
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
                    try { var f = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.None); h.open.Add(f); h.held[Key(p)] = f.Length; }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { h.Problem = global::CcsBackup.L10n.Msg.T("workbench.evidence.cannot_be_opened_for_checking", "file_not_found_exception", (ex is FileNotFoundException || ex is DirectoryNotFoundException ? "yes" : "no"), "file", System.IO.Path.GetFileName(p), "message", !(ex is FileNotFoundException || ex is DirectoryNotFoundException) ? (object)(ex.Message.TrimEnd('.')) : null); break; }
                }
                return h;
            }
            public void Dispose() { foreach (var f in open) try { f.Dispose(); } catch { } open.Clear(); held.Clear(); seen.Clear(); }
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
