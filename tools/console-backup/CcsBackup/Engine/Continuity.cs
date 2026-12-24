// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The evidence of the console's current state that preparation (Preparation.Prepare) can rely on instead of making a new backup in its
// own session. Each is decided by what the console and the backup file show, never by a backup's time, name, model or console alone:
//   carried   a first-time setup's backup, made by the backup program in the console's RAM just before that same program started the
//             preparation program in its place (Install on Console: the first backup, then Continue to Prepare Console). Once the backup
//             was complete, verified and restore-ready, the worker kept a one-time token in two places: a continuity record on this PC
//             (the backup's file, its SHA-256, size and completion time, the console and its model) and the backup program's RAM (ccsbr
//             carry). The hand-over gives the token to the preparation program on its command line (ccs.carry=), which reports it (identify
//             "carry"). A restart clears RAM and starts without it, so a reported token shows the console ran only those two programs since
//             the backup, and neither writes the console's storage before a confirmed plan. A token is used once: the first confirmed
//             preparation marks it used before its first write (Use), and a used token is never carried again.
//   matched   an existing complete, verified backup of this console (the newest one) that the console, read again now on its own (ccsbr
//             digest: the console's own MD5 and byte count of every part the backup holds, nothing sent), shows to be its exact current
//             state, part for part: the startup software and spare slot (from the identification), the boot stages, the storage table and
//             every storage part, the data storage first. The physical image (a reference only, never written back) is not compared. The
//             comparison is recorded (current-match-SESSION.json) and bound to this preparation session.
// When neither holds, the reason is given and the preparation makes one new backup in its session, as before.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace CcsBackup.Engine
{
    public static class Continuity
    {
        public const string Schema = "ccs-continuity/1", MatchSchema = "ccs-current-match/1";
        static readonly Regex TokenRe = new Regex("^[0-9a-f]{32}$");

        public static string FileOf(Settings s, string token) => Path.Combine(s.RecordsFolder, "continuity-" + token + ".json");
        public static string UsedOf(Settings s, string token) => Path.Combine(s.RecordsFolder, "continuity-" + token + ".used");
        public static string MatchFileOf(Settings s, string session) => Path.Combine(s.RecordsFolder, "current-match-" + session + ".json");

        /// <summary>After a complete, verified, restore-ready backup made in a real backup program whose next step goes on with it (a
        /// first-time setup): the continuity record on this PC, then the token in the backup program's RAM. Returns the token, or null when
        /// it could not be kept (the preparation then compares or backs up again; nothing else depends on it).</summary>
        public static string Keep(Settings s, RecoveryConsole con, BackupOutcome o)
        {
            var v = o?.Verification;
            if (s == null || con == null || con.Simulated || con.Profile != SessionProfile.Backup || !o.Ok || v == null || !v.Ok || !v.RestoreReady || string.IsNullOrEmpty(o.PrimaryPath) || v.Model == null) return null;
            var b = new byte[16]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            var token = Hex.Of(b);
            try
            {
                Directory.CreateDirectory(s.RecordsFolder);
                Durable.WriteAtomic(FileOf(s, token), Json.Write(new JObj
                {
                    { "schema", Schema }, { "token", token }, { "hwid", ConsoleIdentity.NormalizeHwid(v.Hwid) }, { "model", v.Model.Id }, { "simulated", false },
                    { "path", o.PrimaryPath }, { "copy", o.ArchivePath }, { "sha256", v.ArchiveSha256 }, { "bytes", v.Bytes }, { "completed_utc", v.Manifest?.S("completed_utc") },
                    { "backup_id", v.Manifest?.S("backup_id") }, { "made_session", con.SessionId }, { "made_utc", Record.Now() },
                }));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
            if (con.Carry(token)) return token;
            try { File.Delete(FileOf(s, token)); } catch (Exception) { }
            return null;
        }

        public sealed class Found
        {
            /// <summary>the backup bound as the current state (Proof "carried" or "matched"); null when it does not hold (Why says why)</summary>
            public BoundArchive Bound; public Verification Verification; public string Why;
        }

        /// <summary>The backup this preparation program was handed the token of (its identification's "carry"). null: it reports none (it
        /// was not started by a backup program's hand-over after a complete backup). Otherwise the bound backup, or why it cannot be used.</summary>
        /// <summary>scope (here and in Match): the caller's hold for the plan it is working out; a backup already checked under it is not
        /// read again (Evidence.Hold.Verify).</summary>
        public static Found Claim(Settings s, RecoveryConsole con, ConsoleIdentity id, string role, Func<bool> cancelled, Action<long, long> progress = null, Evidence.Hold scope = null)
        {
            var tok = id?.Get("carry");
            if (string.IsNullOrEmpty(tok)) return null;
            var e = new Found();
            if (!TokenRe.IsMatch(tok) || con.Simulated) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_unknown"); return e; }
            var d = Record.Load(FileOf(s, tok));
            if (d == null || d.S("schema") != Schema || d.S("token") != tok) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_unknown"); return e; }
            if (File.Exists(UsedOf(s, tok))) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_used"); return e; }
            if (!ConsoleIdentity.SameConsole(d.S("hwid"), id.Hwid) || d.S("model") != id.Model?.Id) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_other_console"); return e; }
            foreach (var p in new[] { d.S("path"), d.S("copy") }.Where(x => !string.IsNullOrEmpty(x) && File.Exists(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var v = scope != null ? scope.Verify(p, cancelled, progress) : Verifier.VerifyFile(p, null, cancelled, progress);
                if (v.Ok && v.ArchiveSha256 == d.S("sha256") && v.Bytes == d.L("bytes") && v.Manifest?.S("completed_utc") == d.S("completed_utc")
                    && ConsoleIdentity.SameConsole(v.Hwid, id.Hwid) && !v.Simulated && v.RestoreReady && v.Model != null && v.Model == id.Model)
                {
                    e.Verification = v; e.Bound = BoundArchive.From(role, p, v, con.SessionId); e.Bound.Proof = "carried"; e.Bound.ProofRef = tok;
                    return e;
                }
            }
            e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_backup_changed"); return e;
        }

        /// <summary>The newest complete, verified backup of this console, compared part for part with what the console reads now on its own
        /// (nothing is sent); the comparison is recorded for this session. Never decided by the backup's time or name.</summary>
        public static Found Match(Settings s, RecoveryConsole con, ConsoleIdentity id, List<PartitionEntry> parts, string role, EngineContext ctx, Evidence.Hold scope = null)
        {
            var e = new Found();
            var tag = id.ShortTag;
            var entries = History.List(s).Where(x => x.ConsoleTag == tag && x.Simulated == con.Simulated && (x.PrimaryPath != null || x.ArchivePath != null))
                                         .OrderByDescending(x => x.CreatedUtc ?? DateTime.MinValue).ToList();
            if (entries.Count == 0) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.match_none"); return e; }
            // the newest backup that verifies (its first readable copy); an older one never stands for the console when a newer one exists
            Verification v = null; string path = null;
            foreach (var x in entries)
            {
                foreach (var p in new[] { x.PrimaryPath, x.ArchivePath }.Where(q => q != null && File.Exists(q)))
                {
                    ctx.Say("match-verify", global::CcsBackup.L10n.Msg.T("workbench.continuity.verifying_backup"));
                    Action<long, long> said = (done, total) => ctx.Say("match-verify", global::CcsBackup.L10n.Msg.T("workbench.continuity.verifying_backup"), done, total);
                    var c = scope != null ? scope.Verify(p, ctx.Cancelled, said) : Verifier.VerifyFile(p, null, ctx.Cancelled, said);
                    if (c.Ok && ConsoleIdentity.SameConsole(c.Hwid, id.Hwid) && c.Simulated == con.Simulated) { v = c; path = p; break; }
                }
                if (v != null) break;
            }
            if (v == null) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.match_none"); return e; }
            if (!v.RestoreReady || v.Model == null || v.Model != id.Model) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.match_incomplete"); return e; }
            var rows = (v.Manifest?.A("members") ?? new List<object>()).OfType<Dictionary<string, object>>().Where(r => r.S("role") != "recovery" && r.S("target") != null).ToList();
            if (rows.Any(r => r.S("state") != null)) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.match_incomplete"); return e; }
            var by = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach (var r in rows) if (!by.ContainsKey(r.S("target"))) by[r.S("target")] = r;
            string Label(string t) => Units.TargetLabel(t, parts);
            Found Differs(string t) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.match_differs", "label", Label(t)); return e; }
            // the startup software and the spare slot: from the identification just made (nothing more is read)
            if (!by.TryGetValue("boot2", out var b2) || b2.S("console_md5") != id.ActiveMd5 || b2.L("console_bytes") != id.ActiveSize) return Differs("boot2");
            bool has68 = by.TryGetValue("boot2-68", out var b68);
            if (has68 != id.Slot68Valid || has68 && (b68.S("console_md5") != id.Slot68Md5 || b68.L("console_bytes") != id.Slot68Size)) return Differs("boot2-68");
            // every other part the backup holds, read again on the console: the data storage first (where play changes things)
            var dataDev = parts.FirstOrDefault(p => p.Label == "data" || p.Label == "rootfs_data")?.Device;
            var order = by.Keys.Where(t => t != "boot2" && t != "boot2-68" && t != "phy" && t != "nand").OrderBy(t => t == dataDev ? 0 : 1).ThenBy(t => t, StringComparer.Ordinal).ToList();
            foreach (var p in parts) if (!by.ContainsKey(p.Device)) return Differs(p.Device);   // a part the console has that the backup does not hold
            if (!by.ContainsKey("parttable") || !by.ContainsKey("boot0") || !by.ContainsKey("boot1")) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.match_incomplete"); return e; }
            long total = order.Sum(t => Math.Max(0, by[t].L("console_bytes"))), done = 0;
            var compared = new List<object>();
            foreach (var t in order)
            {
                if (ctx.Cancelled()) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3"); return e; }   // the caller stops (canceled)
                ctx.Say("match", global::CcsBackup.L10n.Msg.T("workbench.continuity.comparing", "label", Label(t)), done, total);
                var (md5, bytes, ok) = con.Digest(t);
                var want = by[t];
                compared.Add(new JObj { { "target", t }, { "console_md5", md5 }, { "console_bytes", bytes }, { "backup_md5", want.S("console_md5") }, { "backup_bytes", want.L("console_bytes") } });
                if (!ok || md5 != want.S("console_md5") || bytes != want.L("console_bytes")) return Differs(t);
                done += bytes;
            }
            ctx.Say("match", global::CcsBackup.L10n.Msg.T("workbench.continuity.compared"), total, total);
            try
            {
                Directory.CreateDirectory(s.RecordsFolder);
                Durable.WriteAtomic(MatchFileOf(s, con.SessionId), Json.Write(new JObj
                {
                    { "schema", MatchSchema }, { "session", con.SessionId }, { "hwid", ConsoleIdentity.NormalizeHwid(id.Hwid) }, { "model", id.Model?.Id }, { "simulated", con.Simulated },
                    { "path", path }, { "sha256", v.ArchiveSha256 }, { "bytes", v.Bytes }, { "completed_utc", v.Manifest?.S("completed_utc") },
                    { "startup", new JObj { { "active_md5", id.ActiveMd5 }, { "slot68", id.Slot68Valid ? id.Slot68Md5 : "absent" } } }, { "compared", compared },
                    { "not_compared", new List<object> { "phy", "nand" } }, { "at", Record.Now() },
                }));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { e.Why = global::CcsBackup.L10n.Msg.T("workbench.continuity.match_unrecorded", "error", ex.Message); return e; }
            e.Verification = v; e.Bound = BoundArchive.From(role, path, v, con.SessionId); e.Bound.Proof = "matched"; e.Bound.ProofRef = MatchFileOf(s, con.SessionId);
            return e;
        }

        /// <summary>Admission's check before the first write (Admission.Use): the bound evidence's own record still names exactly this backup
        /// and session; a carried token is marked used now, once (a used token refuses). null when it holds, otherwise the reason.</summary>
        public static string Use(Settings s, string proof, string proofRef, string path, string sha256, string session, string hwid)
        {
            if (proof == "carried")
            {
                if (proofRef == null || !TokenRe.IsMatch(proofRef)) return global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_unknown");
                var d = Record.Load(FileOf(s, proofRef));
                if (d == null || d.S("schema") != Schema || d.S("token") != proofRef || d.S("sha256") != sha256 || !ConsoleIdentity.SameConsole(d.S("hwid"), hwid)
                    || !string.Equals(d.S("path"), path, StringComparison.OrdinalIgnoreCase) && !string.Equals(d.S("copy"), path, StringComparison.OrdinalIgnoreCase)) return global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_unknown");
                try { using (new FileStream(UsedOf(s, proofRef), FileMode.CreateNew, FileAccess.Write, FileShare.None, 16, FileOptions.WriteThrough)) { } }
                catch (IOException) { return global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_used"); }
                catch (UnauthorizedAccessException ex) { return global::CcsBackup.L10n.Msg.T("workbench.continuity.match_unrecorded", "error", ex.Message); }
                return null;
            }
            if (proof == "matched")
            {
                var d = Record.Load(MatchFileOf(s, session));
                if (proofRef == null || !string.Equals(proofRef, MatchFileOf(s, session), StringComparison.OrdinalIgnoreCase) || d == null || d.S("schema") != MatchSchema || d.S("session") != session
                    || d.S("sha256") != sha256 || !string.Equals(d.S("path"), path, StringComparison.OrdinalIgnoreCase) || !ConsoleIdentity.SameConsole(d.S("hwid"), hwid)) return global::CcsBackup.L10n.Msg.T("workbench.continuity.match_record_changed");
                return null;
            }
            return global::CcsBackup.L10n.Msg.T("workbench.continuity.carry_unknown");
        }
    }
}
