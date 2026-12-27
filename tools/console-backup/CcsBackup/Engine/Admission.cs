// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The backup prerequisite for Classic Cart Studio's maintenance writes (preparing a console, installing, updating, repairing or removing
// its HOME, recovering an attempt). Used in two places with this one implementation: the app's backend asks for an admission before it
// starts a maintenance run (the console worker's --admit-backup mode), and the console worker checks the admission again itself before
// its first write command (Use). There is no setting, environment variable, request field or "continue anyway" that skips it.
//   Admit   finds this console's backups and VERIFIES them from scratch (Verifier): the oldest one that passes, is not simulated, names
//           this exact console and is a recovery baseline (the original kernel present and placed) is the baseline. The admission is a
//           single-use ticket for exactly one operation, subject and console, valid for 10 minutes, written to the records folder.
//   Use     the worker's own check right before writing: the ticket exists, matches the operation, subject and the console identity
//           the worker has just read, has not expired and has not been used; it names a complete baseline (and the current-state
//           evidence its operation needs), and every one of those backup files is verified again from scratch; only then is it marked
//           used (a new file, created exclusively), so it can never admit a second run. A ticket's text is never itself evidence: a
//           missing, empty, mistyped or contradictory baseline or current entry refuses the change before any write is allowed.
// Current state (NeedsCurrent: an operation that can replace or remove things made after a backup) is proven for the operation itself,
// never by a backup's age or Classic Cart Studio's own change history (normal play and other programs write without it):
//   HOME removal with data, recovery (the console worker; it writes only under /var/lib/ccs): the newest verified backup's file list for
//           Classic Cart Studio's data area (/var/lib/ccs, inventory "/ccs") must equal what the worker reads on the console right then,
//           on the same connection that will write (LiveTree): every folder, every file's SHA-256, every link. A save made since, a file
//           added or removed, a list that could not be read: refused ("back up again"), nothing written.
//   preparation (a recovery session): a complete backup captured in that same session just before (SessionCapture), bound to the
//           ticket's session; the console runs nothing else meanwhile, and a reconnection is a new session. Or a backup made before the
//           session that the session itself proved current (Engine/Continuity.cs): the first-time setup's backup carried into it by its
//           one-time token (marked used here, once, before the first write), or the newest backup compared part for part on the console
//           in this session; its own record must still name exactly this backup and session. Such a backup can also be the baseline.
//   sending saves ("save-sync": cartridge saves of Classic Cart Studio's game player written to the console's shared saves folder, one
//           reviewed set): every console file the set can replace is copied to this computer first, and the ticket names each copy
//           (path, SHA-256, size: KEPT SAVES); Admit and Use each read every copy again from scratch and it must be exactly the file the
//           set expects to replace. The set itself (each save folder, the file it expects there or none, the new file) is the ticket's
//           subject (SaveSet.Digest), so the worker's save-write is admitted only for exactly that set. A data-only ticket of this kind
//           still verifies the newest backup again, but compares no data list: a save made since is what the set replaces, and its copy
//           on this computer is the protection. A save-sync ticket admits nothing else. An installation or update that also sends
//           reviewed saves carries the same set in its own ticket (bound by its digest, "saves_digest", beside the plan it admits) with the
//           same kept copies; no other ticket admits a save write.
// The change history (NoteChange) is kept as a record and an early hint only: a recorded change newer than every backup refuses early;
// no history, or one that cannot be read, proves nothing either way.
// Ages are reported as they are: a sound original baseline does not expire, and it is never said to include saves made after it.
// DATA-ONLY admission, a separate type: a console already running a Hakchi setup whose backups hold no
// original Nintendo material (no recovery baseline) can still have Classic Cart Studio's DATA added, updated, repaired or removed with
// its NEWEST backup alone when that backup verifies from scratch as complete (restore-ready) for this exact console in its modified
// state, AND the console's data area still equals that backup at the moment of writing (LiveTree, read by the worker on the same
// connection). It never admits preparation; the firmware, bootloader, Console Rescue and return-to-original policies are other engines
// and never read these tickets. The ticket says which type it is (policy); its text names what is not possible without the original
// material: returning the console to Nintendo's original software.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace CcsBackup.Engine
{
    public sealed class AdmissionResult
    {
        public bool Ok, DataOnly; public string Code, Text, TicketId, TicketFile; public string BaselinePath, CurrentPath; public DateTime? BaselineUtc, CurrentUtc;
        /// <summary>a save-sync admission: the reviewed set, by save folder (SaveSet)</summary>
        public Dictionary<string, SaveSet.Item> Saves;
        public JObj ToJson() => new JObj { { "ok", Ok }, { "code", Code }, { "text", Text }, { "data_only", DataOnly }, { "ticket", TicketId }, { "baseline", BaselinePath }, { "baseline_utc", BaselineUtc?.ToString("o", CultureInfo.InvariantCulture) }, { "current", CurrentPath }, { "current_utc", CurrentUtc?.ToString("o", CultureInfo.InvariantCulture) } };
    }

    /// <summary>What the console worker read on the console just now for Classic Cart Studio's data area, in the backup inventory's
    /// terms: path ("/ccs/...") -> "d", "f:SHA-256", "l:target" or "o"; Problem when it could not be read completely.</summary>
    public sealed class LiveTree
    {
        public readonly Dictionary<string, string> Entries = new Dictionary<string, string>(StringComparer.Ordinal);
        public string Problem;
        public static LiveTree Unreadable(string why) => new LiveTree { Problem = why };
    }

    /// <summary>The backup that stands for the console's current state in the preparation session (Preparation.Prepare): one captured in
    /// that session just before the plan, or (Proof) one made before it that the session proved current: "carried" (the first-time setup's
    /// backup, by its one-time token, ProofRef) or "matched" (compared part for part on the console, ProofRef its record). Engine/Continuity.cs</summary>
    public sealed class SessionCapture
    {
        public readonly string Path, Sha256, Session, Proof, ProofRef;
        public SessionCapture(string path, string sha256, string session, string proof = null, string proofRef = null) { Path = path; Sha256 = sha256; Session = session; Proof = proof; ProofRef = proofRef; }
    }

    /// <summary>One reviewed set of cartridge saves to send (the "save-sync" admission): for each save folder (KEY, the game's content
    /// SHA-256) the file the set expects there now (its SHA-256, or none) and the new file; for each file it can replace, its copy on this
    /// computer (Kept), read again from scratch wherever the set is checked.</summary>
    public static class SaveSet
    {
        public sealed class Item { public string Key, Expect, New, KeptPath; public long NewSize, ExpectSize; }
        public const int Max = 500;
        static readonly Regex Key = new Regex("^[0-9a-f]{64}$");
        /// <summary>the set's digest (the ticket's subject): one line per save folder, sorted, "KEY EXPECT NEW NEWSIZE" (EXPECT "absent"
        /// when the set expects no file there), SHA-256 of the lines in UTF-8</summary>
        public static string Digest(IEnumerable<Item> items)
        {
            var text = string.Concat(items.OrderBy(i => i.Key, StringComparer.Ordinal).Select(i => i.Key + " " + (i.Expect ?? "absent") + " " + i.New + " " + i.NewSize.ToString(CultureInfo.InvariantCulture) + "\n"));
            using (var h = System.Security.Cryptography.SHA256.Create()) return Hex.Of(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(text)));
        }
        /// <summary>the set from its JSON form ([{key, expect|null, expect_size, new, new_size, kept: {path, sha256, size}|null}]); null when
        /// anything is missing, repeated or malformed</summary>
        public static List<Item> Parse(List<object> list)
        {
            if (list == null || list.Count == 0 || list.Count > Max) return null;
            var out_ = new List<Item>(); var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var o in list)
            {
                if (!(o is Dictionary<string, object> d)) return null;
                var key = d.S("key"); var exp = d.S("expect"); var nw = d.S("new"); var kept = d.O("kept");
                if (key == null || !Key.IsMatch(key) || !seen.Add(key) || nw == null || !Key.IsMatch(nw) || exp != null && !Key.IsMatch(exp)) return null;
                if (!Long(d, "new_size", out var ns) || ns < 1 || ns > (1 << 20)) return null;
                var it = new Item { Key = key, Expect = exp, New = nw, NewSize = ns };
                if (exp != null)
                {   // a file it replaces: its copy on this computer, the same bytes
                    if (kept == null || !Long(d, "expect_size", out var es) || es < 0 || es > (1 << 20) || kept.S("sha256") != exp || !Long(kept, "size", out var ks) || ks != es) return null;
                    var kp = kept.S("path"); if (string.IsNullOrEmpty(kp) || !Path.IsPathRooted(kp)) return null;
                    it.ExpectSize = es; it.KeptPath = kp;
                }
                else if (kept != null) return null;
                out_.Add(it);
            }
            return out_;
        }
        static bool Long(Dictionary<string, object> d, string k, out long v)
        {
            v = 0; if (d == null || !d.TryGetValue(k, out var o) || o == null) return false;
            if (o is int i) { v = i; return true; } if (o is long l) { v = l; return true; } if (o is decimal m && m == Math.Floor(m)) { v = (long)m; return true; }
            if (o is double db && db == Math.Floor(db) && Math.Abs(db) < 1e15) { v = (long)db; return true; }
            return false;
        }
        public static List<object> ToJson(IEnumerable<Item> items) => items.Select(i => (object)new JObj
        {
            { "key", i.Key }, { "expect", i.Expect }, { "expect_size", i.Expect != null ? (object)i.ExpectSize : null }, { "new", i.New }, { "new_size", i.NewSize },
            { "kept", i.Expect != null ? (object)new JObj { { "path", i.KeptPath }, { "sha256", i.Expect }, { "size", i.ExpectSize } } : null },
        }).ToList();
        /// <summary>null when every file the set can replace has its copy on this computer, read now from scratch: exactly its bytes
        /// (size and SHA-256); otherwise which one is not, in plain words</summary>
        public static string KeptProblem(IEnumerable<Item> items, Func<bool> cancelled = null)
        {
            foreach (var i in items.Where(x => x.Expect != null))
            {
                if (cancelled != null && cancelled()) return global::CcsBackup.L10n.Msg.T("workbench.admission.kept_save_check_canceled");
                if (!File.Exists(i.KeptPath)) return global::CcsBackup.L10n.Msg.T("workbench.admission.kept_save_missing");
                var (sha, bytes) = Durable.HashFile(i.KeptPath, cancelled);
                if (bytes != i.ExpectSize || sha != i.Expect) return global::CcsBackup.L10n.Msg.T("workbench.admission.kept_save_changed");
            }
            return null;
        }
    }

    public static class Admission
    {
        public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);
        public const string Schema = "ccs-maintenance-admission/2";
        public const string CcsRoot = "/ccs";   // the data partition is /var/lib on the console: /var/lib/ccs, everything the HOME worker can write
        public static readonly string[] Operations = { "prepare", "install", "update", "repair", "uninstall", "uninstall-data", "recover", "save-sync" };
        /// <summary>operations that can replace or remove content created after the baseline (saves, other programs' files)</summary>
        public static bool NeedsCurrent(string op) => op == "prepare" || op == "uninstall-data" || op == "recover";
        /// <summary>the operations whose current state the console worker proves on the console (LiveTree); preparation's is a capture</summary>
        public static bool NeedsLiveTree(string op) => op == "uninstall-data" || op == "recover";
        /// <summary>the operations a data-only admission can admit: Classic Cart Studio's data only (never "prepare")</summary>
        public static readonly string[] DataOnlyOperations = { "install", "update", "repair", "uninstall", "uninstall-data", "recover", "save-sync" };
        /// <summary>whether the worker reads the console's data list before its first write: every data operation but sending saves (a
        /// data-only ticket needs it; Use decides which tickets compare it; a save-sync ticket's protection is its kept saves)</summary>
        public static bool MayNeedLiveTree(string op) => DataOnlyOperations.Contains(op) && op != "save-sync";
        /// <summary>the operations whose ticket can carry a reviewed set of saves to send: sending saves itself, and an installation or
        /// update that also sends them</summary>
        public static bool SendsSaves(string op) => op == "save-sync" || op == "install" || op == "update";
        /// <summary>whether this console's backup history records a verified backup holding its original Nintendo material (a recovery
        /// baseline). A review uses it to say, before anything proceeds, that returning to Nintendo's original software is unavailable; the
        /// operations themselves check their evidence from scratch, never from this record.</summary>
        public static bool HasRecordedOriginal(Settings s, string consoleTag) => !string.IsNullOrEmpty(consoleTag) && History.List(s).Any(e => e.ConsoleTag == consoleTag && e.RecoveryBaseline && e.Status == BackupStatus.Verified);
        public static string OriginalUnavailableTitle => global::CcsBackup.L10n.Msg.T("workbench.admission.returning_to_nintendo_s_original_software");
        public static string OriginalUnavailableText => global::CcsBackup.L10n.Msg.T("workbench.admission.workbench_can_back_up_your_current");

        static string ChangesFile(Settings s, string tag) => Path.Combine(s.RecordsFolder, "console-" + tag + "-changes.json");
        static readonly Regex TicketRe = new Regex("^[0-9a-f]{32}$"), ShaRe = new Regex("^[0-9a-f]{64}$");

        /// <summary>records that a maintenance write began on this console (before its first write): a record and an early hint only</summary>
        public static void NoteChange(Settings s, string hwid, string op)
        {
            var tag = ConsoleIdentity.HwidTag(hwid); var f = ChangesFile(s, tag);
            var d = File.Exists(f) ? Record.Load(f) : null; var list = d?.A("changes") ?? new List<object>();
            list.Add(new JObj { { "operation", op }, { "at", Record.Now() } });
            Durable.WriteAtomic(f, Json.Write(new JObj { { "schema", "ccs-console-changes/1" }, { "console_tag", tag }, { "changes", list.Skip(Math.Max(0, list.Count - 200)).ToList() } }));
        }

        /// <summary>the newest recorded change: null when there is no history or it cannot be read (neither proves "no change")</summary>
        static DateTime? LastChange(Settings s, string tag)
        {
            var d = Record.Load(ChangesFile(s, tag)); if (d == null) return null;
            DateTime? best = null;
            foreach (var c in (d.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>())
                if (DateTime.TryParse(c.S("at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) && (best == null || t > best)) best = t;
            return best;
        }

        static bool Utc(string s, out DateTime t) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t);
        static string When(DateTime? t) => t?.ToLocalTime().ToString("MMMM d, yyyy h:mm tt", CultureInfo.GetCultureInfo("en-US"));
        static JObj Ref(string path, Verification v, DateTime? when) => new JObj { { "path", path }, { "sha256", v.ArchiveSha256 }, { "backup_id", v.Manifest?.S("backup_id") }, { "completed_utc", when?.ToString("o", CultureInfo.InvariantCulture) } };

        /// <summary>session: the recovery session preparation runs in (its current state is captured there; null for the HOME worker's operations)</summary>
        /// <summary>preview: the same checks and the same answer (which type, its text), but no ticket is written (a review shows it before
        /// anything proceeds; the change itself always asks again)</summary>
        /// <summary>scope: a hold that lasts while the caller works out its plan; each backup checked here is kept open by it and its
        /// check is the one the plan's later steps get for the same file (Evidence.Hold.Verify). progress: bytes read so far and in all,
        /// while a backup is checked.</summary>
        /// <summary>saves: the reviewed set of saves to send (SaveSet): required for save-sync (its digest is the subject), allowed for an
        /// installation or update that also sends them (its digest is kept beside the plan), refused for every other operation</summary>
        public static AdmissionResult Admit(Settings s, string hwid, string op, string subject, Func<bool> cancelled = null, bool simulatedConsole = false, string session = null, bool preview = false, Evidence.Hold scope = null, Action<long, long> progress = null, List<SaveSet.Item> saves = null)
        {
            var r = new AdmissionResult();
            if (!Operations.Contains(op)) return Refuse(r, "bad-operation", global::CcsBackup.L10n.Msg.T("workbench.admission.unknown_maintenance_operation"));
            if (op == "save-sync" && saves == null || saves != null && !SendsSaves(op)) return Refuse(r, "bad-operation", global::CcsBackup.L10n.Msg.T("workbench.admission.save_set_required"));
            if (saves != null)
            {
                if (op == "save-sync" && SaveSet.Digest(saves) != (subject ?? "")) return Refuse(r, "admission-mismatch", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_was_made_for_a"));
                var kp = SaveSet.KeptProblem(saves, cancelled); if (kp != null) return Refuse(r, "kept-save", kp);
            }
            if (string.IsNullOrEmpty(hwid)) return Refuse(r, "no-console", global::CcsBackup.L10n.Msg.T("workbench.admission.check_the_console_first"));
            if (op == "prepare" && string.IsNullOrEmpty(session)) return Refuse(r, "bad-operation", global::CcsBackup.L10n.Msg.T("workbench.admission.preparation_is_admitted_only_inside_its"));
            var tag = ConsoleIdentity.HwidTag(hwid);
            var candidates = History.List(s).Where(e => e.ConsoleTag == tag && e.Simulated == simulatedConsole && (e.PrimaryPath != null || e.ArchivePath != null)).ToList();
            if (candidates.Count == 0) return Refuse(r, "backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.back_up_this_console_first_back"));
            Verification baseline = null, current = null; string bPath = null, cPath = null; DateTime? bWhen = null, cWhen = null;
            Verification Check(HistoryEntry e, out string path, out DateTime when)
            {
                path = null; when = DateTime.MinValue;
                foreach (var p in new[] { e.PrimaryPath, e.ArchivePath }.Where(x => x != null && File.Exists(x)))
                {
                    var v = scope != null ? scope.Verify(p, cancelled, progress) : Verifier.VerifyFile(p, null, cancelled, progress);
                    if (!v.Ok || v.Simulated != simulatedConsole || !ConsoleIdentity.SameConsole(v.Hwid, hwid)) continue;
                    Utc(v.Manifest.S("completed_utc"), out when);
                    path = p; return v;
                }
                return null;
            }
            // the baseline: the OLDEST backup that verifies as a complete recovery baseline (the console's original state, kept immutable)
            foreach (var e in candidates.OrderBy(x => x.CreatedUtc ?? DateTime.MaxValue))
            {
                var v = Check(e, out var p, out var w);
                if (v != null && v.RecoveryBaseline) { baseline = v; bPath = p; bWhen = w; break; }
            }
            bool dataOnly = false;
            if (baseline == null)
            {
                if (!DataOnlyOperations.Contains(op)) return Refuse(r, "backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.none_of_this_console_s_backups"));
                // data-only: only the NEWEST backup can stand for the console now (an older one says nothing about later changes)
                var newest = candidates.OrderByDescending(x => x.CreatedUtc ?? DateTime.MinValue).First();
                var v = Check(newest, out var p, out var w);
                if (v == null || !v.RestoreReady || v.StateKind != "modified")
                    return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.this_console_s_backups_hold_no"));
                current = v; cPath = p; cWhen = w; dataOnly = true;
                var last0 = LastChange(s, tag);   // an early hint only
                if (last0 != null && cWhen != null && last0.Value > cWhen.Value) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.classic_cart_studio_changed_this_console"));
            }
            // the current state's backup for the HOME worker's removal and recovery: the NEWEST verified backup; whether it still matches
            // the console is checked on the console when the worker is about to write (Use, LiveTree)
            if (NeedsLiveTree(op) && !dataOnly)
            {
                foreach (var e in candidates.OrderByDescending(x => x.CreatedUtc ?? DateTime.MinValue))
                {
                    var v = Check(e, out var p, out var w);
                    if (v != null) { current = v; cPath = p; cWhen = w; break; }
                }
                if (current == null) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.this_change_can_replace_or_remove"));
                var last = LastChange(s, tag);   // an early hint only (no history proves nothing)
                if (last != null && cWhen != null && last.Value > cWhen.Value) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.classic_cart_studio_changed_this_console"));
            }
            r.Ok = true; r.Code = dataOnly ? "admitted-data-only" : "admitted"; r.DataOnly = dataOnly; r.BaselinePath = bPath; r.BaselineUtc = bWhen; r.CurrentPath = cPath; r.CurrentUtc = cWhen;
            if (preview)
            {
                r.Text = dataOnly ? OriginalUnavailableTitle + ": " + OriginalUnavailableText : global::CcsBackup.L10n.Msg.T("workbench.admission.your_backups_include_this_console_s");
                return r;
            }
            r.TicketId = Guid.NewGuid().ToString("N");
            r.TicketFile = Path.Combine(s.RecordsFolder, "admission-" + r.TicketId + ".json");
            var ticket = new JObj
            {
                { "schema", Schema }, { "ticket", r.TicketId }, { "operation", op }, { "subject", subject ?? "" }, { "hwid", hwid }, { "simulated", simulatedConsole },
                { "issued_utc", Record.Now() }, { "expires_utc", (DateTime.UtcNow + Ttl).ToString("o", CultureInfo.InvariantCulture) },
                { "policy", dataOnly ? "data-only-current" : "recovery-baseline" },
                { "baseline", dataOnly ? null : (object)Ref(bPath, baseline, bWhen) },
                { "current", NeedsLiveTree(op) || dataOnly ? (object)Ref(cPath, current, cWhen) : null },
                { "current_proof", op == "prepare" ? "session-capture" : op == "save-sync" ? "kept-saves" : NeedsLiveTree(op) || dataOnly ? "console-data-list" : "not-needed" },
                { "session", op == "prepare" ? session : null },
                { "saves", saves != null ? (object)SaveSet.ToJson(saves) : null },
                { "saves_digest", saves != null ? SaveSet.Digest(saves) : null },
            };
            Durable.WriteAtomic(r.TicketFile, Json.Write(ticket));
            if (dataOnly) { r.Text = global::CcsBackup.L10n.Msg.T("workbench.admission.admitted_with_your_complete_backup_of", "when", When(cWhen), "original_unavailable_title", OriginalUnavailableTitle, "original_unavailable_text", OriginalUnavailableText); return r; }
            r.Text = global::CcsBackup.L10n.Msg.T("workbench.admission.admitted_with_the_verified_backup_of", "form", (cPath != null ? "yes" : "no" + "_" + (op == "prepare" ? "yes" : "no")), "when", When(bWhen), "when_2", (cPath != null) ? (object)(When(cWhen)) : null);
            return r;
        }

        /// <summary>The worker's check before its first write, without current-state evidence: enough for install, update, repair and
        /// keep-data removal; an operation that needs the console's current state is refused (no proof was given).</summary>
        public static AdmissionResult Use(Settings s, string ticketId, string op, string subject, string freshHwid, Func<bool> cancelled = null, bool simulatedConsole = false)
            => Use(s, ticketId, op, subject, freshHwid, cancelled, simulatedConsole, null, null);

        /// <summary>The worker's check before its first write. freshHwid: the identity the worker has just read from the console; live: what
        /// the console worker read in Classic Cart Studio's data area just now (HOME removal with data, recovery); capture: the backup made
        /// in the preparation session (preparation). hold: the caller's hold on the backups its plan names (Evidence.Hold); a backup it
        /// keeps open is checked completely once under it, and this check compares that one result with the ticket's own entries.</summary>
        public static AdmissionResult Use(Settings s, string ticketId, string op, string subject, string freshHwid, Func<bool> cancelled, bool simulatedConsole, LiveTree live, SessionCapture capture, Evidence.Hold hold = null)
        {
            var r = new AdmissionResult();
            if (string.IsNullOrEmpty(ticketId) || !TicketRe.IsMatch(ticketId)) return Refuse(r, "backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.no_backup_admission_was_given_for"));
            var f = Path.Combine(s.RecordsFolder, "admission-" + ticketId + ".json"); var d = Record.Load(f);
            if (d == null || d.S("ticket") != ticketId) return Refuse(r, "backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_was_not_found"));
            if (d.S("schema") != Schema) return Refuse(r, "backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_was_made_by_an"));
            if (d.S("operation") != op || (d.S("subject") ?? "") != (subject ?? "")) return Refuse(r, "admission-mismatch", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_was_made_for_a"));
            if (!ConsoleIdentity.SameConsole(d.S("hwid"), freshHwid)) return Refuse(r, "wrong-console", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_was_made_for_a_different_console"));
            if (!Utc(d.S("expires_utc"), out var exp) || DateTime.UtcNow > exp || !Utc(d.S("issued_utc"), out var issued) || issued > DateTime.UtcNow.AddMinutes(1) || exp - issued > Ttl + TimeSpan.FromMinutes(1))
                return Refuse(r, "admission-expired", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_is_more_than_10"));
            var used = Path.Combine(s.RecordsFolder, "admission-" + ticketId + ".used");
            if (File.Exists(used)) return Refuse(r, "admission-used", global::CcsBackup.L10n.Msg.T("workbench.admission.this_backup_admission_was_already_used"));
            if (!(d.TryGetValue("simulated", out var sim) && sim is bool sb && sb == simulatedConsole)) return Refuse(r, "backup-changed", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_does_not_say_whether"));
            // the ticket's type: a recovery baseline (required for every change, complete, verified again from scratch) or data-only
            var policy = d.S("policy") ?? "recovery-baseline";
            if (policy != "recovery-baseline" && policy != "data-only-current") return Refuse(r, "backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_is_of_an_unknown"));
            bool dataOnly = policy == "data-only-current";
            if (dataOnly && !DataOnlyOperations.Contains(op)) return Refuse(r, "backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.data_only_admission_cannot_admit_this"));
            Verification bv = null; string bPath = null; DateTime? bWhen = null;
            if (!dataOnly)
            {
                string bWhy; (bv, bPath, bWhen, bWhy) = Reverify(d, "baseline", freshHwid, simulatedConsole, cancelled, hold);
                if (bWhy != null) return Refuse(r, bv == null && bPath == null ? "backup-required" : "backup-changed", bWhy);
                if (!bv.RecoveryBaseline) return Refuse(r, "backup-changed", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_this_change_relies_on_is"));
            }
            else if (d.TryGetValue("baseline", out var bo) && bo != null) return Refuse(r, "backup-changed", global::CcsBackup.L10n.Msg.T("workbench.admission.data_only_admission_names_a_baseline"));
            string cPath = null; DateTime? cWhen = null; List<SaveSet.Item> saveSet = null;
            if (d.TryGetValue("saves", out var so) && so != null)
            {   // the reviewed set (the subject of a save-sync ticket; beside the plan in an installation's), and every file it can replace
                // kept on this computer, read again now
                if (!SendsSaves(op)) return Refuse(r, "admission-mismatch", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_was_made_for_a"));
                saveSet = SaveSet.Parse(d.A("saves"));
                if (saveSet == null || SaveSet.Digest(saveSet) != (op == "save-sync" ? subject ?? "" : d.S("saves_digest"))) return Refuse(r, "admission-mismatch", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_was_made_for_a"));
                var kp = SaveSet.KeptProblem(saveSet, cancelled); if (kp != null) return Refuse(r, "kept-save", kp);
            }
            else if (op == "save-sync") return Refuse(r, "admission-mismatch", global::CcsBackup.L10n.Msg.T("workbench.admission.save_set_required"));
            if (op == "save-sync")
            {
                if (d.S("current_proof") != "kept-saves") return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_does_not_say_how"));
                if (dataOnly)
                {
                    var (cv, cp, cw, cWhy) = Reverify(d, "current", freshHwid, simulatedConsole, cancelled, hold);
                    if (cWhy != null) return Refuse(r, cv == null && cp == null ? "current-backup-required" : "backup-changed", cWhy.Replace("baseline", "current-state"));
                    if (!cv.RestoreReady || cv.StateKind != "modified") return Refuse(r, "backup-changed", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_this_data_only_change_relies"));
                    cPath = cp; cWhen = cw;
                }
            }
            else if (NeedsLiveTree(op) || dataOnly)
            {
                if (d.S("current_proof") != "console-data-list") return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_does_not_say_how"));
                var (cv, cp, cw, cWhy) = Reverify(d, "current", freshHwid, simulatedConsole, cancelled, hold);
                if (cWhy != null) return Refuse(r, cv == null && cp == null ? "current-backup-required" : "backup-changed", cWhy.Replace("baseline", "current-state"));
                if (dataOnly && (!cv.RestoreReady || cv.StateKind != "modified")) return Refuse(r, "backup-changed", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_this_data_only_change_relies"));
                if (live == null) return Refuse(r, "current-unchecked", global::CcsBackup.L10n.Msg.T("workbench.admission.console_s_classic_cart_studio_data"));
                if (live.Problem != null) return Refuse(r, "current-unchecked", global::CcsBackup.L10n.Msg.T("workbench.admission.console_s_classic_cart_studio_data_could_not", "problem", live.Problem));
                var why = SameCcsData(cp, live);
                if (why != null) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.console_changed_since_your_newest_backup", "why", why));
                cPath = cp; cWhen = cw;
            }
            else if (op == "prepare")
            {
                if (d.S("current_proof") != "session-capture" || string.IsNullOrEmpty(d.S("session"))) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.preparation_admission_does_not_name_its"));
                if (capture == null || capture.Session != d.S("session")) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.console_s_current_state_was_not"));
                bool proven = capture.Proof == "carried" || capture.Proof == "matched";   // made before this session, proved current in it
                if (capture.Proof != null && !proven) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_of_the_console_s_current"));
                if (string.IsNullOrEmpty(capture.Path) || !proven && capture.Path == bPath || !ShaRe.IsMatch(capture.Sha256 ?? "")) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_of_the_console_s_current"));
                var cv = hold != null ? hold.Verify(capture.Path, cancelled) : Verifier.VerifyFile(capture.Path, null, cancelled);
                if (!cv.Ok || cv.ArchiveSha256 != capture.Sha256 || !ConsoleIdentity.SameConsole(cv.Hwid, freshHwid) || cv.Simulated != simulatedConsole || proven && !cv.RestoreReady) return Refuse(r, "backup-changed", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_of_the_console_s_current_state_is"));
                if (!Utc(cv.Manifest.S("completed_utc"), out var cw) || !proven && cw < issued.AddSeconds(-1)) return Refuse(r, "current-backup-required", global::CcsBackup.L10n.Msg.T("workbench.admission.backup_of_the_console_s_current_state_was"));
                if (proven)
                {   // its own record still names exactly this backup and session; a carried token is marked used now, once
                    var pw = Continuity.Use(s, capture.Proof, capture.ProofRef, capture.Path, capture.Sha256, capture.Session, freshHwid);
                    if (pw != null) return Refuse(r, "current-backup-required", pw);
                }
                cPath = capture.Path; cWhen = cw;
            }
            try { using (new FileStream(used, FileMode.CreateNew, FileAccess.Write, FileShare.None, 16, FileOptions.WriteThrough)) { } }
            catch (IOException) { return Refuse(r, "admission-used", global::CcsBackup.L10n.Msg.T("workbench.admission.this_backup_admission_was_already_used")); }
            NoteChange(s, freshHwid, op);
            r.Ok = true; r.Code = dataOnly ? "admitted-data-only" : "admitted"; r.DataOnly = dataOnly; r.TicketId = ticketId; r.BaselinePath = bPath; r.BaselineUtc = bWhen; r.CurrentPath = cPath; r.CurrentUtc = cWhen;
            if (saveSet != null) r.Saves = saveSet.ToDictionary(x => x.Key, StringComparer.Ordinal);
            r.Text = global::CcsBackup.L10n.Msg.T("workbench.admission.backup_prerequisite_was_checked_again_by");
            return r;
        }

        /// <summary>one required backup entry of a ticket, complete and verified again: (verification, path, completed, null) or a reason</summary>
        static (Verification v, string path, DateTime? when, string why) Reverify(Dictionary<string, object> d, string key, string hwid, bool simulated, Func<bool> cancelled, Evidence.Hold hold = null)
        {
            var name = key == "baseline" ? "baseline" : "current-state";
            if (!d.TryGetValue(key, out var o) || !(o is Dictionary<string, object> b)) return (null, null, null, global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_does_not_name_a", "name", name));
            var path = b.TryGetValue("path", out var po) ? po as string : null; var sha = b.TryGetValue("sha256", out var so) ? so as string : null; var at = b.TryGetValue("completed_utc", out var ao) ? ao as string : null;
            if (string.IsNullOrEmpty(path) || !System.IO.Path.IsPathRooted(path) || sha == null || !ShaRe.IsMatch(sha) || at == null || !Utc(at, out var named))
                return (null, null, null, global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_s_entry_is_incomplete", "name", name));
            if (!File.Exists(path)) return (null, path, null, global::CcsBackup.L10n.Msg.T("workbench.admission.backup_this_change_relies_on_is_missing_nothing", "name", name));
            var v = hold != null ? hold.Verify(path, cancelled) : Verifier.VerifyFile(path, null, cancelled);
            if (!v.Ok || v.ArchiveSha256 != sha || !ConsoleIdentity.SameConsole(v.Hwid, hwid) || v.Simulated != simulated) return (v, path, null, global::CcsBackup.L10n.Msg.T("workbench.admission.backup_this_change_relies_on_is_missing_changed", "name", name));
            if (!Utc(v.Manifest.S("completed_utc"), out var made) || Math.Abs((made - named).TotalSeconds) > 1) return (v, path, null, global::CcsBackup.L10n.Msg.T("workbench.admission.backup_admission_s_entry_does_not", "name", name));
            return (v, path, made, null);
        }

        /// <summary>null when the backup's list of /ccs equals the live list exactly; otherwise the first difference, in plain words</summary>
        public static string SameCcsData(string backup, LiveTree live)
        {
            if (live.Problem != null) return global::CcsBackup.L10n.Msg.T("workbench.admission.its_classic_cart_studio_data_could", "problem", live.Problem);
            var saved = CcsDataOf(backup, out var problem);
            if (saved == null) return global::CcsBackup.L10n.Msg.T("workbench.admission.backup_s_file_list_could_not", "form", (problem != null ? "yes" : "no"), "problem", (problem != null) ? (object)(problem) : null);
            foreach (var kv in live.Entries.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                if (!saved.TryGetValue(kv.Key, out var was)) return "/var/lib" + kv.Key + " was added";
                if (was != kv.Value) return "/var/lib" + kv.Key + " is different";
            }
            foreach (var kv in saved.OrderBy(x => x.Key, StringComparer.Ordinal)) if (!live.Entries.ContainsKey(kv.Key)) return "/var/lib" + kv.Key + " was removed";
            return null;
        }

        /// <summary>a backup's inventory entries for Classic Cart Studio's data area: path -> "d", "f:SHA-256", "l:target", "o" (null: unreadable)</summary>
        public static Dictionary<string, string> CcsDataOf(string backup, out string problem)
        {
            problem = null;
            try
            {
                using (var z = ZipReader.Open(backup, BackupFormat.Allowed))
                {
                    var e = z.Find(BackupFormat.InventoryName); if (e == null) { problem = global::CcsBackup.L10n.Msg.T("workbench.admission.no_file_list"); return null; }
                    Dictionary<string, object> d; using (var st = z.OpenMember(e)) using (var rd = new StreamReader(st)) d = Json.Parse(rd.ReadToEnd());
                    if (d.O("summary")?.TryGetValue("readable", out var ro) == true && ro is bool rb && !rb) { problem = global::CcsBackup.L10n.Msg.T("workbench.admission.data_storage_was_not_readable_as"); return null; }
                    var map = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (var x in (d.A("entries") ?? new List<object>()).OfType<Dictionary<string, object>>())
                    {
                        var p = x.S("path"); if (p == null || !(p == CcsRoot || p.StartsWith(CcsRoot + "/", StringComparison.Ordinal))) continue;
                        var t = x.S("type");
                        map[p] = t == "d" ? "d" : t == "l" ? "l:" + (x.S("target") ?? "") : t == "f" ? "f:" + (x.S("sha256") ?? "?") : "o";
                    }
                    return map;
                }
            }
            catch (Exception ex) { problem = ex.Message; return null; }
        }

        static AdmissionResult Refuse(AdmissionResult r, string code, string text) { r.Ok = false; r.Code = code; r.Text = text; return r; }
    }
}
