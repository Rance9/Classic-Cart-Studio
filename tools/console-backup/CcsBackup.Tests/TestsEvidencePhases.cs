// Classic Cart Studio console backup engine tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
//
// The two phases of a change that relies on backups, driven through the production functions with synthetic data only:
//   the plan phase      Admission.Admit, Continuity.Claim, Continuity.Match and Preparation.Prepare under one Evidence.Hold, in the
//                       order the worker's preparation runs them (WorkerHost.Prepare), and the worker itself up to its answer;
//   the confirmation    Preparation.Execute and Admission.Use under the confirmation's own Evidence.Hold.
// What is shown: in one phase each backup file is read completely once, whoever asks for it; a second copy stands for a damaged first
// one; a file changed, replaced or removed between the plan and the confirmation is found by the confirmation's own reading and
// refused before the simulated console is written and before anything is used up; and nothing read in the plan phase is accepted in
// the confirmation.
//
// The consoles are SimulatedConsole folders of the "modified-noorig" kind (a synthetic kernel; no file of a real console). Their
// backups are complete and restore-ready, and never a recovery baseline: only a genuine stock kernel makes one, and no check is
// loosened here to get past that. So, in the "evidence-phases" group:
//   - Admission.Admit admits a change of Classic Cart Studio's data (the data-only admission) and never a preparation;
//   - Preparation.Prepare is called with an admission made by this test, to see what it reads, and refuses by its own check of the
//     baseline; it never makes a plan;
//   - Preparation.Execute is given a plan made by this test (its digest from the engine's own function) and a ticket written by this
//     test in the engine's format: the plan's rechecks run as in production, and the admission's own check refuses at the baseline.
// The first backup carried into the preparation (Continuity.Keep, Claim) needs a console that is not flagged simulated and a program
// that keeps the token: a SimulatedConsole flagged real, behind a shell that keeps the token as the backup program's memory does.
//
// What a synthetic kernel cannot reach is in the "evidence-phases-stock" group: an admitted preparation, its plan, and the confirmation
// through to the first simulated write. It needs one genuine stock NES Classic kernel file (--kernel) and is skipped without it.
using CcsBackup.Archive;
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsBackup.Library;
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        /// <summary>what a backup program keeps in memory for the hand-over that follows (the continuity token); a restart clears it</summary>
        sealed class CarryMemory { public string Token; }

        /// <summary>a simulated console's shell with that memory: the backup program takes the token (ccsbr carry); the preparation program
        /// started by the hand-over (reports: true) names it in its identification, as the console programs do</summary>
        sealed class CarryShell : IConsoleShell
        {
            readonly IConsoleShell inner; readonly CarryMemory memory; readonly bool reports;
            public CarryShell(IConsoleShell inner, CarryMemory memory, bool reports) { this.inner = inner; this.memory = memory; this.reports = reports; }
            public string Kind => inner.Kind;
            public bool IsOnline => inner.IsOnline;
            public void Disconnect() => inner.Disconnect();
            public void Dispose() => inner.Dispose();
            static void Put(Stream s, string t) { var b = Encoding.UTF8.GetBytes(t); s.Write(b, 0, b.Length); }
            public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
            {
                var carry = RecoveryConsole.Helper + " carry ";
                if (command.StartsWith(carry, StringComparison.Ordinal)) { memory.Token = command.Substring(carry.Length).Trim(); Put(stdout, "result carry ok " + memory.Token + "\n"); return 0; }
                if (command == RecoveryConsole.Helper + " identify" && reports && memory.Token != null)
                {
                    var o = new MemoryStream(); int code = inner.Execute(command, stdin, o, stderr, timeoutMs);
                    var b = o.ToArray(); stdout.Write(b, 0, b.Length); if (code == 0) Put(stdout, "\ncarry=" + memory.Token + "\n");
                    return code;
                }
                return inner.Execute(command, stdin, stdout, stderr, timeoutMs);
            }
        }

        /// <summary>one byte in the middle of the file changed; a second call puts it back</summary>
        static void Flip(string file) { using (var f = new FileStream(file, FileMode.Open, FileAccess.ReadWrite)) { long at = f.Length / 2; f.Position = at; int x = f.ReadByte(); f.Position = at; f.WriteByte((byte)(x ^ 0x40)); } }
        /// <summary>what the simulated console logged of its writes (without the times)</summary>
        static List<string> LogOf(string console) { var f = Path.Combine(console, "writes.log"); return File.Exists(f) ? File.ReadAllLines(f).Select(l => l.Substring(l.IndexOf(' ') + 1)).ToList() : new List<string>(); }
        static bool Written(string console) => LogOf(console).Count > 0;
        /// <summary>the simulated console's storage: one digest over every file of it</summary>
        static string DevState(string console)
        {
            var sb = new StringBuilder();
            foreach (var f in Directory.GetFiles(Path.Combine(console, "dev")).OrderBy(x => x, StringComparer.Ordinal)) sb.Append(Path.GetFileName(f)).Append(' ').Append(Sha(f)).Append('\n');
            return Sha(Encoding.UTF8.GetBytes(sb.ToString()));
        }
        static string UsedFile(Settings s, string ticket) => Path.Combine(s.RecordsFolder, "admission-" + ticket + ".used");
        static void NoChangeNotes(Settings s) { if (Directory.Exists(s.RecordsFolder)) foreach (var h in Directory.GetFiles(s.RecordsFolder, "console-*-changes.json")) File.Delete(h); }
        static bool ChangeNoted(Settings s) => Directory.Exists(s.RecordsFolder) && Directory.GetFiles(s.RecordsFolder, "console-*-changes.json").Length > 0;
        static AdmissionResult MadeUp(string baseline) => new AdmissionResult { Ok = true, Code = "admitted", BaselinePath = baseline };

        /// <summary>a plan as Preparation.Prepare makes one for an original console (the four steps), made here because the engine makes
        /// none without a recovery baseline; its digest is the engine's own (Preparation.DigestOf)</summary>
        static PrepPlan PlanMadeHere(RecoveryConsole con, ConsoleIdentity id, BoundArchive baseline, BoundArchive current)
        {
            var p = new PrepPlan { Hwid = id.Hwid, ConsoleTag = id.ShortTag, Session = con.SessionId, State = "original", Text = "a plan made by the test", BaselineArchive = baseline, CurrentArchive = current };
            p.Steps.AddRange(Preparation.Order);
            p.Nonce = Hex.Of(Guid.NewGuid().ToByteArray()); p.ExpiresUtc = DateTime.UtcNow + RestoreEngine.ConfirmWindow;
            p.Digest = (string)typeof(Preparation).GetMethod("DigestOf", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { p });
            return p;
        }

        /// <summary>a preparation ticket in the engine's own format (Admission.Admit writes none for these backups), naming the baseline</summary>
        static string TicketMadeHere(Settings s, string hwid, bool simulated, string session, string baseline, Verification v)
        {
            var id = Guid.NewGuid().ToString("N");
            var t = new Dictionary<string, object>
            {
                { "schema", Admission.Schema }, { "ticket", id }, { "operation", "prepare" }, { "subject", Subj }, { "hwid", hwid }, { "simulated", simulated },
                { "issued_utc", Record.Now() }, { "expires_utc", (DateTime.UtcNow + Admission.Ttl).ToString("o", CultureInfo.InvariantCulture) }, { "policy", "recovery-baseline" },
                { "baseline", new Dictionary<string, object> { { "path", baseline }, { "sha256", v.ArchiveSha256 }, { "backup_id", v.Manifest?.S("backup_id") }, { "completed_utc", v.Manifest?.S("completed_utc") } } },
                { "current", null }, { "current_proof", "session-capture" }, { "session", session },
            };
            Directory.CreateDirectory(s.RecordsFolder);
            Durable.WriteAtomic(Path.Combine(s.RecordsFolder, "admission-" + id + ".json"), Json.Write(t));
            return id;
        }

        sealed class Confirmed
        {
            public PrepOutcome Outcome; public AdmissionResult Admission;
            /// <summary>how often the admission was asked, and the confirmation's hold when it was asked and when it had answered</summary>
            public int Asked, Passes = -1, Reused = -1, PassesAfter = -1, ReusedAfter = -1;
            public bool Refused => Outcome != null && Outcome.State == "refused";
        }

        /// <summary>the confirmation as the worker's preparation makes it: Preparation.Execute, its admission Admission.Use with this
        /// session's backup and the hold Execute hands over</summary>
        static Confirmed Confirm(Settings s, RecoveryConsole con, PrepPlan plan, EngineContext ctx, string ticket)
        {
            var c = new Confirmed();
            c.Outcome = Preparation.Execute(con, plan, plan.Digest, plan.Nonce, ctx, hold =>
            {
                c.Asked++; c.Passes = hold.Passes; c.Reused = hold.Reused;
                c.Admission = Admission.Use(s, ticket, "prepare", Subj, con.Hwid, ctx.Cancelled, con.Simulated, null, new SessionCapture(plan.CurrentBackup, plan.CurrentSha256, con.SessionId, plan.CurrentArchive?.Proof, plan.CurrentArchive?.ProofRef), hold);
                c.PassesAfter = hold.Passes; c.ReusedAfter = hold.Reused;
                return c.Admission;
            });
            return c;
        }

        static string Txt(string key) => global::CcsBackup.L10n.Msg.T(key);

        public static void EvidencePhases()
        {
            const string G = "evidence-phases ";
            var s = SettingsIn(NewDir("evidence-phases"), true);
            var c = Console_("modified-noorig", HwidA, Path.Combine(Fx, "data-modern.img"), SmallDataLayout);
            var b1 = Backup(c, s);
            Check(b1.Ok && b1.PrimaryPath != null && b1.ArchivePath != null && b1.Verification != null && b1.Verification.RestoreReady && !b1.Verification.RecoveryBaseline && b1.Verification.StateKind == "modified",
                G + "a backup of a simulated console with a synthetic kernel, in two copies: complete, restore-ready, and not a recovery baseline (" + b1.State + " " + b1.Problem + ")");
            if (!b1.Ok || b1.ArchivePath == null) return;
            Poke(c, "nandd", 4096, 7);   // the console changes, then its second backup: the newest one is the console as it is now
            var b2 = Backup(c, s);
            Check(b2.Ok && b2.ArchivePath != null && b2.Verification.ArchiveSha256 != b1.Verification.ArchiveSha256, G + "a second backup after a change on the console: another file with another SHA-256 (" + b2.State + " " + b2.Problem + ")");
            if (!b2.Ok || b2.ArchivePath == null) return;

            // ================= 1. a change of Classic Cart Studio's data, admitted in the plan phase and checked again at the confirmation
            var saved = Admission.CcsDataOf(b2.PrimaryPath, out var listWhy);
            Check(saved != null, G + "the newest backup's list of Classic Cart Studio's data can be read (" + (saved?.Count.ToString() ?? listWhy) + " entries)");
            if (saved == null) return;
            LiveTree Live() { var l = new LiveTree(); foreach (var kv in saved) l.Entries[kv.Key] = kv.Value; return l; }
            int writes = 0;   // the change the worker makes once admitted: counted here, never made

            AdmissionResult a; int pp, pr; bool heldFast = false;
            using (var scope = new Evidence.Hold())
            {
                a = Admission.Admit(s, HwidA, "install", "ep-1", null, true, null, false, scope);
                pp = scope.Passes; pr = scope.Reused;
                try { using (new FileStream(b2.PrimaryPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { } } catch (IOException) { heldFast = true; } catch (UnauthorizedAccessException) { heldFast = true; }
            }
            Check(a.Ok && a.DataOnly && a.CurrentPath == b2.PrimaryPath && pp == 2 && pr == 1,
                G + "plan phase, two backups: each file is read completely once, and the newest, asked for a second time, is answered from that reading (" + pp + " read, " + pr + " reused; " + a.Code + ")");
            Check(heldFast, G + "plan phase: while it lasts, the admitted backup cannot be opened for writing");
            AdmissionResult u; int cp, cr;
            using (var hold = Evidence.Hold.Open(a.CurrentPath)) { u = Admission.Use(s, a.TicketId, "install", "ep-1", HwidA, null, true, Live(), null, hold); cp = hold.Passes; cr = hold.Reused; }
            if (u.Ok) writes++;
            Check(u.Ok && cp == 1 && cr == 0 && File.Exists(UsedFile(s, a.TicketId)) && writes == 1,
                G + "confirmation, the file unchanged: the confirmation reads it completely itself (" + cp + " read, " + cr + " reused: nothing from the plan phase), then admits, and only then the change is made (" + u.Code + ")");

            // one admission, then the file changed, replaced and removed before the confirmation: refused each time, nothing used up
            NoChangeNotes(s);
            var planScope = new Evidence.Hold();
            var a2 = Admission.Admit(s, HwidA, "update", "ep-2", null, true, null, false, planScope);
            int planReads = planScope.Passes;
            planScope.Dispose();
            Check(a2.Ok && a2.CurrentPath == b2.PrimaryPath, G + "a second admission in a new plan phase (" + a2.Code + ")");
            AdmissionResult UseNow(Evidence.Hold h) { var r = Admission.Use(s, a2.TicketId, "update", "ep-2", HwidA, null, true, Live(), null, h); if (r.Ok) writes++; return r; }
            bool Untouched() => !File.Exists(UsedFile(s, a2.TicketId)) && !ChangeNoted(s) && writes == 1;

            Flip(b2.PrimaryPath);
            AdmissionResult uc; int ccp;
            using (var hold = Evidence.Hold.Open(a2.CurrentPath)) { uc = UseNow(hold); ccp = hold.Passes; }
            Check(!uc.Ok && uc.Code == "backup-changed" && ccp == 1 && Untouched(), G + "the file changed after the plan (one byte): the confirmation's own reading finds it and refuses; no change is made, the admission is not used up and no change is recorded (" + uc.Code + ")");
            var ended = UseNow(planScope);
            planScope.Dispose();   // (the file it opened for that reading)
            Check(!ended.Ok && planScope.Passes == planReads + 1 && Untouched(), G + "the plan phase's hold, already ended, handed to the confirmation: it keeps nothing, the file is read again and refused (" + ended.Code + ")");
            Flip(b2.PrimaryPath);

            File.Move(b2.PrimaryPath, b2.PrimaryPath + ".aside"); File.Move(b1.ArchivePath, b2.PrimaryPath);   // the older backup's second copy in its place
            AdmissionResult ur;
            using (var hold = Evidence.Hold.Open(a2.CurrentPath)) ur = UseNow(hold);
            Check(!ur.Ok && ur.Code == "backup-changed" && Untouched(), G + "the file replaced after the plan by another complete backup of the same console: refused (its SHA-256 is not the admitted one), nothing used up (" + ur.Code + ")");
            File.Move(b2.PrimaryPath, b1.ArchivePath);
            AdmissionResult ug; string openProblem;
            using (var hold = Evidence.Hold.Open(a2.CurrentPath)) { openProblem = hold.Problem; ug = UseNow(hold); }
            Check(!ug.Ok && openProblem != null && Untouched(), G + "the file removed after the plan: refused, nothing used up (" + ug.Code + ")");
            File.Move(b2.PrimaryPath + ".aside", b2.PrimaryPath);
            AdmissionResult uo; int ocp;
            using (var hold = Evidence.Hold.Open(a2.CurrentPath)) { uo = UseNow(hold); ocp = hold.Passes; }
            Check(uo.Ok && ocp == 1 && writes == 2 && File.Exists(UsedFile(s, a2.TicketId)), G + "the file as it was admitted again: the same admission is accepted after one complete reading (the refusals had used nothing up), then the change (" + uo.Code + ")");
            Check(!UseNow(null).Ok && writes == 2, G + "the same admission a second time: refused (used once)");

            // two evidence files of one backup: the first copy damaged, its second copy stands for it
            NoChangeNotes(s);
            Flip(b2.PrimaryPath);
            AdmissionResult a3; int dp, dr;
            using (var scope = new Evidence.Hold()) { a3 = Admission.Admit(s, HwidA, "update", "ep-3", null, true, null, false, scope); dp = scope.Passes; dr = scope.Reused; }
            Check(a3.Ok && a3.CurrentPath == b2.ArchivePath && dp == 4 && dr == 1,
                G + "plan phase, the newest backup's first copy damaged: its second copy is admitted; a check that failed is never kept (the damaged copy is read both times it is asked for), the good copy is read once (" + dp + " read, " + dr + " reused)");
            AdmissionResult u3; int d2p;
            using (var hold = Evidence.Hold.Open(a3.CurrentPath)) { u3 = Admission.Use(s, a3.TicketId, "update", "ep-3", HwidA, null, true, Live(), null, hold); d2p = hold.Passes; }
            Check(u3.Ok && d2p == 1 && u3.CurrentPath == b2.ArchivePath, G + "confirmation with the second copy: read completely once, admitted (" + u3.Code + ")");
            Flip(b2.PrimaryPath);
            NoChangeNotes(s);

            // ================= 2. the preparation's plan phase, in the worker's order, on the simulated console
            var con = RecoverySessions.OpenSimulated(c, ImageKind.Prepare); var ctx = Ctx(s, ImageKind.Prepare);
            var id = con.Identify(); var parts = Support.CheckForBackup(id, ctx.RecoveryImageId, "preparation");
            string devStart = DevState(c); int backupsStart = History.List(s).Count;
            var notBaseline = Txt("workbench.preparation.console_s_baseline_backup_no_longer");
            AdmissionResult adm; Continuity.Found m; PrepPlan planSame, planTwo; PrepOutcome refSame, refTwo; int p0, r0, p1, r1, p2, r2, p3, r3;
            using (var scope = new Evidence.Hold())
            {
                adm = Admission.Admit(s, id.Hwid, "prepare", Subj, ctx.Cancelled, con.Simulated, con.SessionId, false, scope, (d, t) => { });
                p0 = scope.Passes; r0 = scope.Reused;
                m = Continuity.Match(s, con, id, parts, "current-state backup", ctx, scope);
                p1 = scope.Passes; r1 = scope.Reused;
                (planSame, refSame) = Preparation.Prepare(con, ctx, MadeUp(b2.PrimaryPath), null, null, scope);   // one file is both baseline and current state
                p2 = scope.Passes; r2 = scope.Reused;
                (planTwo, refTwo) = Preparation.Prepare(con, ctx, MadeUp(b1.PrimaryPath), null, null, scope);   // two files: the older backup named as the baseline
                p3 = scope.Passes; r3 = scope.Reused;
            }
            Check(!adm.Ok && adm.Code == "backup-required" && adm.TicketId == null && p0 == 2 && r0 == 0 && !Directory.GetFiles(s.RecordsFolder, "admission-*.json").Any(f => (Record.Load(f)?.S("operation") ?? "") == "prepare"),
                G + "preparation, plan phase: the admission reads each of the console's backups completely once and refuses, because none holds the original software; no ticket is written (" + p0 + " read; " + adm.Code + ")");
            Check(m.Bound != null && m.Bound.Proof == "matched" && m.Bound.Path == b2.PrimaryPath && m.Bound.Session == con.SessionId && p1 == 2 && r1 == 1 && File.Exists(Continuity.MatchFileOf(s, con.SessionId)),
                G + "the comparison with the console under the same hold: the newest backup is not read again (" + p1 + " read, " + r1 + " reused), it equals the console part for part, and the comparison is recorded for this session (" + m.Why + ")");
            Check(planSame == null && refSame != null && refSame.State == "refused" && refSame.Problem == notBaseline && p2 == 2 && r2 == 2,
                G + "Preparation.Prepare with a made-up admission naming that one file as the baseline: nothing more is read (" + p2 + " read, " + r2 + " reused), and its own check refuses: not a recovery baseline; no plan (" + refSame?.Problem + ")");
            Check(planTwo == null && refTwo != null && refTwo.State == "refused" && refTwo.Problem == notBaseline && p3 == 2 && r3 == 4,
                G + "the same with the older backup named as the baseline (two evidence files): both answered from the readings already made (" + p3 + " read, " + r3 + " reused), refused the same way (" + refTwo?.Problem + ")");
            Check(History.List(s).Count == backupsStart && !Written(c) && DevState(c) == devStart, G + "the plan phase made no new backup and wrote nothing to the simulated console");

            // the worker itself (WorkerHost.Prepare), the same console and backups: its answer
            {
                var evs = WorkerUntilFinished(new JObj { { "cmd", "prepare-plan" }, { "console", "simulated" }, { "folder", c } }, s, ev => ev.S("event") == "result" ? new[] { new JObj { { "cmd", "quit" } } } : null);
                var res = evs.FirstOrDefault(e => e.S("event") == "result");
                Check(res != null && res.S("operation") == "prepare" && res.S("state") == "refused" && res.S("code") == "backup-required" && !evs.Any(e => e.S("event") == "prep-plan"),
                    G + "the worker's preparation on this console: it answers refused, backup-required, and shows no plan (" + (res?.S("state") ?? "no answer") + " " + res?.S("code") + ")");
                Check(History.List(s).Count == backupsStart && DevState(c) == devStart && !Written(c),
                    G + "the worker's refused preparation made no backup and changed nothing in the simulated console's storage");
            }

            // the console changed since its newest backup: no backup stands for it; asked first, then exactly one new backup
            Poke(c, "nandd", 8192, 9);
            var con2 = RecoverySessions.OpenSimulated(c, ImageKind.Prepare); var id2 = con2.Identify(); var parts2 = Support.CheckForBackup(id2, ctx.RecoveryImageId, "preparation");
            string asked = null; var ctxNo = Ctx(s, ImageKind.Prepare); ctxNo.AskSafety = why => { asked = why; return false; };
            Continuity.Found mm; PrepPlan planNo; PrepOutcome refNo; int np, nr;
            using (var scope = new Evidence.Hold())
            {
                mm = Continuity.Match(s, con2, id2, parts2, "current-state backup", ctxNo, scope);
                (planNo, refNo) = Preparation.Prepare(con2, ctxNo, MadeUp(b2.PrimaryPath), null, null, scope);
                np = scope.Passes; nr = scope.Reused;
            }
            Check(mm.Bound == null && mm.Why != null && !File.Exists(Continuity.MatchFileOf(s, con2.SessionId)), G + "the console changed since its newest backup: the comparison says so and records nothing (" + mm.Why + ")");
            Check(planNo == null && refNo != null && refNo.State == "canceled" && asked != null && np == 1 && nr == 1 && History.List(s).Count == backupsStart,
                G + "Preparation.Prepare then asks before a new backup; the answer no: canceled, no backup made, the newest backup read once in all (" + np + " read, " + nr + " reused)");
            var ctxYes = Ctx(s, ImageKind.Prepare); ctxYes.AskSafety = why => true;
            PrepPlan planNew; PrepOutcome refNew; int yp, yr;
            using (var scope = new Evidence.Hold()) { (planNew, refNew) = Preparation.Prepare(con2, ctxYes, MadeUp(b2.PrimaryPath), null, null, scope); yp = scope.Passes; yr = scope.Reused; }
            var entries = History.List(s).OrderByDescending(e => e.CreatedUtc ?? DateTime.MinValue).ToList();
            var b3 = entries.Count == backupsStart + 1 ? entries[0].PrimaryPath : null;
            Check(planNew == null && refNew != null && refNew.State == "refused" && refNew.Problem == notBaseline && b3 != null && yp == 1 && yr == 1,
                G + "the answer yes: exactly one new backup is made in this session, the named baseline is not read a second time (" + yp + " read, " + yr + " reused), and the baseline check refuses (" + refNew?.Problem + ")");
            Check(!Written(c), G + "nothing of this was written to the simulated console");
            if (b3 == null) return;

            // ================= 3. the confirmation (Preparation.Execute with its admission), plans made here
            string devD = DevState(c);
            bool NothingWritten() => !Written(c);
            var v3 = Verifier.VerifyFile(b3);
            var baseB2 = BoundArchive.From("baseline backup", b2.PrimaryPath, b2.Verification);
            var curB3 = BoundArchive.From("backup made just now", b3, v3, con2.SessionId);
            var planF = PlanMadeHere(con2, id2, baseB2, curB3);
            var tF = TicketMadeHere(s, id2.Hwid, true, con2.SessionId, b2.PrimaryPath, b2.Verification);
            var notBaselineUse = Txt("workbench.admission.backup_this_change_relies_on_is");
            var cf = Confirm(s, con2, planF, ctx, tF);
            Check(v3.Ok && cf.Refused && cf.Asked == 1 && cf.Passes == 2 && cf.Reused == 0 && cf.PassesAfter == 2 && cf.ReusedAfter == 1 && cf.Admission != null && !cf.Admission.Ok && cf.Admission.Text == notBaselineUse,
                G + "confirmation, two evidence files (a baseline, and the backup made in this session): each is read completely once under the confirmation's hold (" + cf.Passes + " read), the admission's check of the baseline uses that reading (" + cf.ReusedAfter + " reused) and refuses: not a recovery baseline (" + cf.Outcome?.Problem + ")");
            Check(NothingWritten() && planF.Nonce != null && cf.Outcome.RecordFile == null && !File.Exists(UsedFile(s, tF)), G + "that refusal came before the first step: nothing written to the simulated console, no preparation record, the confirmation and the ticket not used up");

            var con3 = RecoverySessions.OpenSimulated(c, ImageKind.Prepare); var id3 = con3.Identify(); var parts3 = Support.CheckForBackup(id3, ctx.RecoveryImageId, "preparation");
            var other = Confirm(s, con3, planF, ctx, tF);
            Check(other.Refused && other.Asked == 0 && NothingWritten(), G + "that plan confirmed in another connection of the console: refused before any backup is read (" + other.Outcome?.Problem + ")");
            Continuity.Found m3; int sp;
            using (var scope = new Evidence.Hold()) { m3 = Continuity.Match(s, con3, id3, parts3, "current-state backup", ctx, scope); sp = scope.Passes; }
            Check(m3.Bound != null && m3.Bound.Path == b3 && sp == 1, G + "a new connection's plan phase reads the newest backup completely (" + sp + " read) and finds it equal to the console (" + m3.Why + ")");
            if (m3.Bound == null) return;
            var planS = PlanMadeHere(con3, id3, BoundArchive.From("baseline backup", m3.Bound.Path, m3.Verification), m3.Bound);
            var tS = TicketMadeHere(s, id3.Hwid, true, con3.SessionId, m3.Bound.Path, m3.Verification);
            var cs = Confirm(s, con3, planS, ctx, tS);
            Check(cs.Refused && cs.Asked == 1 && cs.Passes == 1 && cs.Reused == 1 && cs.PassesAfter == 1 && cs.ReusedAfter == 2 && cs.Admission != null && cs.Admission.Text == notBaselineUse,
                G + "confirmation, one file as baseline and current state, read in the plan phase a moment ago: the confirmation reads it completely again, once (" + cs.Passes + " read), and every further check of it uses that reading (" + cs.ReusedAfter + " reused); refused at the baseline (" + cs.Outcome?.Problem + ")");

            Flip(b3);
            var cc = Confirm(s, con3, planS, ctx, tS);
            Check(cc.Refused && cc.Asked == 0 && NothingWritten() && planS.Nonce != null, G + "the backup changed between the plan and the confirmation (one byte): refused by the confirmation's own reading, before the admission is asked and before any write (" + cc.Outcome?.Problem + ")");
            Flip(b3);
            File.Move(b3, b3 + ".aside"); File.Move(b1.ArchivePath, b3);   // another complete backup of the same console in its place
            var crp = Confirm(s, con3, planS, ctx, tS);
            Check(crp.Refused && crp.Asked == 0 && NothingWritten(), G + "the backup replaced between the plan and the confirmation by another complete backup of the same console: refused, the admission not asked (" + crp.Outcome?.Problem + ")");
            var vr = Verifier.VerifyFile(b3); var keptBase = planS.BaselineArchive; var keptCur = planS.CurrentArchive;
            planS.BaselineArchive = BoundArchive.From("baseline backup", b3, vr);
            planS.CurrentArchive = BoundArchive.From(keptCur.Role, b3, vr, con3.SessionId); planS.CurrentArchive.Proof = keptCur.Proof; planS.CurrentArchive.ProofRef = keptCur.ProofRef;
            var ce = Confirm(s, con3, planS, ctx, tS);
            Check(vr.Ok && ce.Refused && ce.Asked == 0 && ce.Outcome.Problem == Txt("workbench.preparation.confirmation_does_not_match_the_reviewed") && NothingWritten(),
                G + "the plan's own description rewritten to fit the replacement: refused, it is no longer the plan that was confirmed (" + ce.Outcome?.Problem + ")");
            planS.BaselineArchive = keptBase; planS.CurrentArchive = keptCur;
            File.Move(b3, b1.ArchivePath);
            var cg = Confirm(s, con3, planS, ctx, tS);
            Check(cg.Refused && cg.Asked == 0 && NothingWritten(), G + "the backup removed between the plan and the confirmation: refused, the admission not asked (" + cg.Outcome?.Problem + ")");
            File.Move(b3 + ".aside", b3);
            var ca = Confirm(s, con3, planS, ctx, tS);
            Check(ca.Refused && ca.Asked == 1 && ca.Passes == 1 && planS.Nonce != null && !File.Exists(UsedFile(s, tS)), G + "the backup as it was reviewed again: the plan's rechecks pass after one complete reading and the admission is asked (none of the refusals had used anything up)");
            Check(NothingWritten() && DevState(c) == devD, G + "after every confirmation above the simulated console's storage is byte for byte as it was, and no write was logged");

            // ================= 4. the first backup of a first-time setup, carried into the preparation by its one-time token
            var sr = SettingsIn(NewDir("evidence-phases-first"), false);
            var cr2 = Console_("modified-noorig", HwidB, Path.Combine(Fx, "data-modern.img"), SmallDataLayout);
            var memory = new CarryMemory();
            SimulatedConsole.Boot(cr2, RecoveryImages.IdOf(ImageKind.Backup).id, SessionProfile.Backup);
            var bcon = new RecoveryConsole(new CarryShell(new SimulatedConsole(cr2), memory, false), SessionProfile.Backup, false);
            var first = CaptureEngine.Run(bcon, Ctx(sr));
            var token = first.Ok ? Continuity.Keep(sr, bcon, first) : null;
            Check(first.Ok && token != null && memory.Token == token && !first.Verification.Simulated, G + "a first backup in a backup program, and its one-time token kept on this PC and in the program's memory (" + first.State + " " + first.Problem + ")");
            if (token == null) return;
            SimulatedConsole.Boot(cr2, RecoveryImages.IdOf(ImageKind.Prepare).id, SessionProfile.Prepare);   // the hand-over: the preparation program, started with the token
            var pcon = new RecoveryConsole(new CarryShell(new SimulatedConsole(cr2), memory, true), SessionProfile.Prepare, false);
            var pctx = Ctx(sr, ImageKind.Prepare); var pid = pcon.Identify();
            string devFirst = DevState(cr2);
            AdmissionResult admC; Continuity.Found ev; PrepPlan planC0; PrepOutcome refC0; int fp0, fr0, fp1, fr1, fp2, fr2;
            using (var scope = new Evidence.Hold())
            {
                admC = Admission.Admit(sr, pid.Hwid, "prepare", Subj, pctx.Cancelled, pcon.Simulated, pcon.SessionId, false, scope, (d, t) => { });
                fp0 = scope.Passes; fr0 = scope.Reused;
                ev = Continuity.Claim(sr, pcon, pid, "first backup", pctx.Cancelled, null, scope);
                fp1 = scope.Passes; fr1 = scope.Reused;
                (planC0, refC0) = Preparation.Prepare(pcon, pctx, MadeUp(first.PrimaryPath), null, null, scope);
                fp2 = scope.Passes; fr2 = scope.Reused;
            }
            Check(pid.Get("carry") == token && !admC.Ok && admC.Code == "backup-required" && fp0 == 1 && ev != null && ev.Bound != null && ev.Bound.Proof == "carried" && ev.Bound.ProofRef == token && ev.Bound.Path == first.PrimaryPath && fp1 == 1 && fr1 == 1,
                G + "first-time setup, plan phase: the admission reads the first backup completely once; the carried token then binds that backup as the console's current state without a second reading (" + fp1 + " read, " + fr1 + " reused; " + ev?.Why + ")");
            Check(planC0 == null && refC0 != null && refC0.Problem == notBaseline && fp2 == 1 && fr2 == 2 && History.List(sr).Count == 1 && !Written(cr2),
                G + "Preparation.Prepare with a made-up admission for it: the one file is both baseline and current state, nothing more is read (" + fp2 + " read, " + fr2 + " reused), no second backup is made, and the baseline check refuses (" + refC0?.Problem + ")");
            if (ev?.Bound == null) return;
            var planC = PlanMadeHere(pcon, pid, BoundArchive.From("baseline backup", ev.Bound.Path, ev.Verification), ev.Bound);
            var tC = TicketMadeHere(sr, pid.Hwid, false, pcon.SessionId, ev.Bound.Path, ev.Verification);
            var c1 = Confirm(sr, pcon, planC, pctx, tC);
            Check(c1.Refused && c1.Asked == 1 && c1.Passes == 1 && c1.Reused == 1 && c1.Admission != null && c1.Admission.Text == notBaselineUse && !File.Exists(Continuity.UsedOf(sr, token)) && !Written(cr2),
                G + "first-time setup, confirmation: the file is read completely again, once (" + c1.Passes + " read), the admission refuses at the baseline, the token is not used up and nothing is written (" + c1.Outcome?.Problem + ")");
            memory.Token = null;   // a restart clears the program's memory
            var c2 = Confirm(sr, pcon, planC, pctx, tC);
            var gone = Continuity.Claim(sr, pcon, pcon.Identify(), "first backup", null);
            Check(c2.Refused && c2.Asked == 0 && c2.Outcome.Problem == Txt("workbench.continuity.carry_lost") && gone == null, G + "the program no longer reports the token (a restart): the confirmation is refused before any backup is read, and a new plan phase finds nothing carried (" + c2.Outcome?.Problem + ")");
            memory.Token = token;
            Flip(first.PrimaryPath);
            Continuity.Found evChanged; int xp;
            using (var scope = new Evidence.Hold()) { evChanged = Continuity.Claim(sr, pcon, pcon.Identify(), "first backup", null, null, scope); xp = scope.Passes; }
            Check(evChanged != null && evChanged.Bound == null && evChanged.Why == Txt("workbench.continuity.carry_backup_changed") && xp == 1, G + "the first backup changed after it was made: the token does not bind it (" + evChanged?.Why + ")");
            Flip(first.PrimaryPath);
            var once = Continuity.Use(sr, "carried", token, first.PrimaryPath, first.Verification.ArchiveSha256, pcon.SessionId, pid.Hwid);
            var twice = Continuity.Use(sr, "carried", token, first.PrimaryPath, first.Verification.ArchiveSha256, pcon.SessionId, pid.Hwid);
            var after = Continuity.Claim(sr, pcon, pcon.Identify(), "first backup", null);
            Check(once == null && twice == Txt("workbench.continuity.carry_used") && after != null && after.Bound == null && after.Why == Txt("workbench.continuity.carry_used"), G + "the token is used once: a second use and a later plan phase are refused (" + twice + ")");
            Check(DevState(cr2) == devFirst && !Written(cr2), G + "the first-time setup's console storage is byte for byte as it was, and no write was logged");
        }

        /// <summary>The same two phases with a genuine stock kernel (--kernel): the admission admits, the plan is made, a backup changed
        /// after the plan is refused before any write, and the unchanged one goes through to the simulated steps. Skipped without the
        /// kernel file; the kernel is read locally and never copied anywhere.</summary>
        public static void EvidencePhasesStock()
        {
            const string G = "evidence-phases-stock ";
            StockKernel();   // skipped here without a genuine stock NES Classic kernel file
            var s = SettingsIn(NewDir("evidence-phases-stock"), false);
            var c = Console_("stock");
            var b = Backup(c, s);
            Check(b.Ok && b.Verification != null && b.Verification.RecoveryBaseline, G + "a backup of a simulated console with the genuine stock kernel: a recovery baseline (" + b.State + " " + b.Problem + ")");
            if (!b.Ok) return;
            var con = RecoverySessions.OpenSimulated(c, ImageKind.Prepare); var ctx = Ctx(s, ImageKind.Prepare); var id = con.Identify();
            AdmissionResult adm; PrepPlan plan = null; PrepOutcome refused = null; int pp, pr;
            using (var scope = new Evidence.Hold())
            {
                adm = Admission.Admit(s, id.Hwid, "prepare", Subj, ctx.Cancelled, con.Simulated, con.SessionId, false, scope, (d, t) => { });
                if (adm.Ok) (plan, refused) = Preparation.Prepare(con, ctx, adm, null, null, scope);
                pp = scope.Passes; pr = scope.Reused;
            }
            Check(adm.Ok && plan != null && plan.Refusal == null && plan.State == "original" && plan.Steps.SequenceEqual(Preparation.Order) && plan.CurrentArchive?.Proof == "matched" && plan.CurrentBackup == b.PrimaryPath && plan.BaselineBackup == b.PrimaryPath && pp == 1 && pr >= 1 && History.List(s).Count == 1,
                G + "plan phase: admitted, the one backup compared with the console and bound as baseline and current state, read completely once (" + pp + " read, " + pr + " reused), no second backup, the four steps planned (" + (refused?.Problem ?? adm.Text) + ")");
            if (plan == null || plan.Refusal != null) return;
            Flip(b.PrimaryPath);
            var changed = Confirm(s, con, plan, ctx, adm.TicketId);
            Check(changed.Refused && changed.Asked == 0 && !Written(c) && plan.Nonce != null && !File.Exists(UsedFile(s, adm.TicketId)), G + "the backup changed between the plan and the confirmation: refused before the admission is asked; nothing written, nothing used up (" + changed.Outcome?.Problem + ")");
            Flip(b.PrimaryPath);
            var done = Confirm(s, con, plan, ctx, adm.TicketId);
            var log = LogOf(c);
            Check(done.Outcome.State == "prepared" && done.Asked == 1 && done.Passes == 1 && done.PassesAfter == 1 && done.Admission != null && done.Admission.Ok && File.Exists(UsedFile(s, adm.TicketId)) && log.SequenceEqual(new[] { "prep files", "prep uboot", "prep slot68", "prep kernel" }),
                G + "the backup as reviewed: read completely once at the confirmation (" + done.Passes + " read), admitted by the admission's own check under the same hold, and only then the four simulated steps, once each (" + done.Outcome.Problem + "; " + string.Join(", ", log) + ")");
        }
    }
}
