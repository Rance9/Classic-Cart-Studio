// Classic Cart Studio console backup and restore engine tests: the hold a recovery session asks the console for before every step that
// changes it (RecoveryConsole's hold; ram/ccsbr hold: the console keeps itself on until the change is done, whatever its POWER switch
// does meanwhile). A step is sent only after this session's console program granted the hold with status 0 and the one line
// "result hold ok"; a refusal, another answer or none, an answer that does not come in time and a connection that fails each stop
// before the step is sent, with what happened as the reason; "the console was switched off" is reported only when the console said so.
// The answer is read whole: the words with a space, a tab, an empty line, a carriage return or another line added, or without their
// line ending, are a different answer. The end of a session (RecoveryConsole.Finish; ram/ccsbr finish) is read the same way: a
// restart is reported only on status 0 with the one line "restarting".
// GPL-3.0-or-later. The console here is an instrumented stand-in for the console link: every command the engine sends is recorded and
// answered from a script. No console, no USB device; the two worker runs use a simulated console folder on the PC.
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsBackup.Library;
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        /// <summary>one scripted answer: the status with what the console program prints, or the failure of the link itself</summary>
        sealed class HoldAnswer
        {
            public string Name; public int Status; public string Out = "", Err = ""; public Func<Exception> Fails;
            public static HoldAnswer Says(string name, int status, string stdout, string stderr = "") => new HoldAnswer { Name = name, Status = status, Out = stdout, Err = stderr };
            public static HoldAnswer Throws(string name, Func<Exception> f) => new HoldAnswer { Name = name, Fails = f };
            public static readonly HoldAnswer Granted = Says("granted", 0, "result hold ok\n");
        }

        /// <summary>the console link as the engine sees it: records every command; "ccsbr hold" takes the next scripted answer (granted
        /// when none is left); a step that changes the console is counted and answered as done unless OnChange answers it</summary>
        sealed class HoldShell : IConsoleShell
        {
            public const string Hw = "0461aaaa 88180000 1e670000 6c118000";
            public readonly List<string> Commands = new List<string>(), Changes = new List<string>();
            public readonly Queue<HoldAnswer> Holds = new Queue<HoldAnswer>();
            public Func<string, HoldAnswer> OnChange;
            public HoldAnswer ReleaseAnswer = HoldAnswer.Says("released", 0, "result release ok\n");
            public HoldAnswer FinishAnswer = HoldAnswer.Says("restarting", 0, "restarting\n");
            public bool Online = true;
            public string Kind => "stand-in"; public bool IsOnline => Online;
            public int Count(string verb) => Commands.Count(c => c == RecoveryConsole.Helper + " " + verb);
            static void Put(Stream s, string t) { if (s == null || string.IsNullOrEmpty(t)) return; var b = Encoding.UTF8.GetBytes(t); s.Write(b, 0, b.Length); }
            static int Give(HoldAnswer a, Stream stdout, Stream stderr) { if (a.Fails != null) throw a.Fails(); Put(stdout, a.Out); Put(stderr, a.Err); return a.Status; }
            static bool IsChange(string c) => c.StartsWith(RecoveryConsole.Helper + " write ", StringComparison.Ordinal) || c.StartsWith("/ccs/bin/ccsprep ", StringComparison.Ordinal) && !c.StartsWith("/ccs/bin/ccsprep mstate", StringComparison.Ordinal)
                || c.StartsWith("/ccs/bin/ccsrescue ", StringComparison.Ordinal) && c != "/ccs/bin/ccsrescue diag" || c.StartsWith("/ccs/bin/ccsfiles put ", StringComparison.Ordinal) || c.StartsWith("/ccs/bin/ccsfiles del ", StringComparison.Ordinal)
                || c.StartsWith("/ccs/bin/ccsdev ", StringComparison.Ordinal) && c != "/ccs/bin/ccsdev sinfo" || c.StartsWith(RecoveryConsole.CommunityHelper + " c", StringComparison.Ordinal) && !c.StartsWith(RecoveryConsole.CommunityHelper + " cstate", StringComparison.Ordinal) && !c.StartsWith(RecoveryConsole.CommunityHelper + " cverify", StringComparison.Ordinal);
            /// <summary>what the console program prints for a step that went well</summary>
            static string Done(string[] p)
            {
                if (p[0] == RecoveryConsole.Helper) return "began " + p[2] + "\nresult " + p[2] + " ok " + p[4] + " " + p[3] + "\n";
                if (p[0] == "/ccs/bin/ccsfiles") return "began " + p[1] + "\nresult " + p[1] + " ok " + (p[1] == "put" ? p[p.Length - 2] : "absent") + "\n";
                if (p[0] == "/ccs/bin/ccsdev" && p[1] == "sburn") return "began sburn\nresult sburn ok " + p[3] + "\n";
                return "began " + p[1] + "\nresult " + p[1] + " ok\n";
            }
            public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
            {
                Commands.Add(command);
                if (!Online) throw new ShellLostException("the stand-in link is gone");
                if (command == RecoveryConsole.Helper + " identify") { Put(stdout, "ccsbr=1\nimage=stand-in\nprofile=stand-in\nhwid=" + Hw + "\nboard=dp-nes\nregion=USA\nend=1\n"); return 0; }
                if (command == RecoveryConsole.Helper + " hold") return Give(Holds.Count > 0 ? Holds.Dequeue() : HoldAnswer.Granted, stdout, stderr);
                if (command == RecoveryConsole.Helper + " release") return Give(ReleaseAnswer, stdout, stderr);
                if (command == RecoveryConsole.Helper + " finish") return Give(FinishAnswer, stdout, stderr);
                if (command == RecoveryConsole.Helper + " power") { Put(stdout, "watching 359\n"); return 0; }
                if (command.StartsWith(RecoveryConsole.Helper + " card ", StringComparison.Ordinal)) return 0;
                if (IsChange(command))
                {
                    Changes.Add(command);
                    if (stdin != null) { var buf = new byte[65536]; while (stdin.Read(buf, 0, buf.Length) > 0) { } }
                    var a = OnChange?.Invoke(command);
                    if (a != null) return Give(a, stdout, stderr);
                    Put(stdout, Done(command.Split(' '))); return 0;
                }
                Put(stderr, "stand-in: not answered\n"); return 127;
            }
            public void Disconnect() { Online = false; }
            public void Dispose() { }
        }

        /// <summary>one way the engine changes a console: the session it needs, what its authority must admit, and the request itself</summary>
        sealed class HoldPath
        {
            public string Name, Target; public SessionProfile Profile; public Func<RecoveryConsole, WriteAuthority, WriteResult> Run;
        }

        static HoldPath[] HoldPaths()
        {
            string m1 = new string('a', 32), m2 = new string('b', 32), sha = new string('c', 64);
            var bytes = Encoding.ASCII.GetBytes("stand-in bytes"); string md5;
            using (var h = System.Security.Cryptography.MD5.Create()) md5 = Hex.Of(h.ComputeHash(bytes));
            return new[]
            {
                new HoldPath { Name = "restore (ccsbr write)", Profile = SessionProfile.Restore, Target = "nandb", Run = (c, a) => c.Write("nandb", new MemoryStream(bytes, false), bytes.Length, md5, a) },
                new HoldPath { Name = "preparation (ccsprep)", Profile = SessionProfile.Prepare, Target = "files", Run = (c, a) => c.PrepStep("files", a) },
                new HoldPath { Name = "rescue (ccsrescue)", Profile = SessionProfile.Rescue, Target = "burn1", Run = (c, a) => c.RescueStep("burn1", a, new[] { m1, m2 }) },
                new HoldPath { Name = "file change (ccsfiles)", Profile = SessionProfile.Files, Target = "del:ccs/data/stand-in.sav", Run = (c, a) => c.FileStep("del", "user", "ccs/data/stand-in.sav", null, sha, null, a) },
                new HoldPath { Name = "developer startup software (ccsdev kburn)", Profile = SessionProfile.Files, Target = "kburn", Run = (c, a) => c.DevStep("kburn", a, new[] { m1, m2 }) },
                new HoldPath { Name = "developer system part (ccsdev sburn)", Profile = SessionProfile.Files, Target = "sburn", Run = (c, a) => c.DevSystemStep("sburn", a, new[] { m1, sha }, null, 0) },
                new HoldPath { Name = "community (ccscomm)", Profile = SessionProfile.Prepare, Target = "cforget", Run = (c, a) => c.CommunityStep("cforget", a, new[] { "stand-in-mod" }) },
            };
        }

        static (HoldShell shell, RecoveryConsole con) HoldSession(SessionProfile profile, params HoldAnswer[] holds)
        {
            var shell = new HoldShell(); foreach (var h in holds) shell.Holds.Enqueue(h);
            var con = new RecoveryConsole(shell, profile, false); con.Identify(); return (shell, con);
        }
        static WriteAuthority HoldAuthority(params string[] targets) => new WriteAuthority(new string('d', 64), HoldShell.Hw, targets, () => true, "stand-in boundary");
        /// <summary>a message of the engine under test; an engine without it has no such text to give</summary>
        static string HoldText(string key, params object[] args) { try { return global::CcsBackup.L10n.Msg.T(key, args); } catch (KeyNotFoundException) { return "(this engine has no message " + key + ")"; } }
        /// <summary>a granted hold as it stands a minute later (the engine asks again after a minute; the test does not wait for it)</summary>
        static void HoldAged(RecoveryConsole con)
        {
            var f = typeof(RecoveryConsole).GetField("heldUtc", BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new InvalidOperationException("RecoveryConsole keeps no heldUtc");
            f.SetValue(con, DateTime.UtcNow.AddSeconds(-61));
        }
        static string Short(string s) => s == null ? "none" : s.Length > 110 ? s.Substring(0, 110) + "..." : s;

        public static void PowerHold()
        {
            string off = ConsolePowerOffException.Text;
            const string Lead = "workbench.recovery_console.";
            string Refused(string answer, int code) => HoldText(Lead + "hold_refused", "answer", answer, "code", code.ToString());
            string NoWords(int code) => HoldText(Lead + "hold_no_words", "code", code.ToString());
            string NoAnswer(string error) => HoldText(Lead + "hold_no_answer", "error", error);
            string Cut(string answer) => HoldText(Lead + "answer_cut", "answer", answer);

            // what a hold request can come back with that does not grant it, and the reason each must be reported with
            var failures = new (HoldAnswer answer, string reason, bool switchedOff)[]
            {
                (HoldAnswer.Says("the console program refuses (status 15, 'result hold refused ram')", 15, "result hold refused ram\n"), Refused("result hold refused ram", 15), false),
                (HoldAnswer.Says("the console program ends with status 1 and no words", 1, ""), NoWords(1), false),
                (HoldAnswer.Says("status 0 with no words", 0, ""), NoWords(0), false),
                (HoldAnswer.Says("status 0 with other words ('result hold okay')", 0, "result hold okay\n"), Refused("result hold okay", 0), false),
                (HoldAnswer.Says("status 0 with the words in capitals", 0, "RESULT HOLD OK\n"), Refused("RESULT HOLD OK", 0), false),
                (HoldAnswer.Says("status 0 with the words and a refusal after them", 0, "result hold ok\nresult hold refused ram\n"), Refused("result hold ok / result hold refused ram", 0), false),
                (HoldAnswer.Says("status 0 with 'result hold ok power-off'", 0, "result hold ok power-off\n"), Refused("result hold ok power-off", 0), false),
                (HoldAnswer.Says("the right words with status 2", 2, "result hold ok\n"), Refused("result hold ok", 2), false),
                (HoldAnswer.Says("status 0 with a space before the words", 0, " result hold ok\n"), Refused("\" result hold ok\"", 0), false),
                (HoldAnswer.Says("status 0 with a space after the words", 0, "result hold ok \n"), Refused("\"result hold ok \"", 0), false),
                (HoldAnswer.Says("status 0 with a tab after the words", 0, "result hold ok\t\n"), Refused("result hold ok\\t", 0), false),
                (HoldAnswer.Says("status 0 with two spaces between the words", 0, "result  hold ok\n"), Refused("result  hold ok", 0), false),
                (HoldAnswer.Says("status 0 with an empty line before the words", 0, "\nresult hold ok\n"), Refused("\" / result hold ok\"", 0), false),
                (HoldAnswer.Says("status 0 with an empty line after the words", 0, "result hold ok\n\n"), Refused("\"result hold ok / \"", 0), false),
                (HoldAnswer.Says("status 0 with a carriage return before the line feed", 0, "result hold ok\r\n"), Refused("result hold ok\\r", 0), false),
                (HoldAnswer.Says("status 0 with the words and no line ending", 0, "result hold ok"), Refused(Cut("result hold ok"), 0), false),
                (HoldAnswer.Says("status 0 with the words twice", 0, "result hold ok\nresult hold ok\n"), Refused("result hold ok / result hold ok", 0), false),
                (HoldAnswer.Says("status 0 with a line of other text before the words", 0, "ccs: note\nresult hold ok\n"), Refused("ccs: note / result hold ok", 0), false),
                (HoldAnswer.Says("another program's answer (status 127)", 127, "", "sh: /ccs/bin/ccsbr: not found\n"), NoWords(127), false),
                (HoldAnswer.Says("status 75 without the console's words for switched off", 75, "result hold refused\n"), Refused("result hold refused", 75), false),
                (HoldAnswer.Throws("no answer in time", () => new ShellTimeoutException("no answer from the console for 10 seconds")), NoAnswer("no answer from the console for 10 seconds"), false),
                (HoldAnswer.Throws("the connection is lost", () => new ShellLostException("the connection to the console ended")), NoAnswer("the connection to the console ended"), false),
                (HoldAnswer.Says("POWER OFF: 'result hold refused power-off' with status 75", 75, "result hold refused power-off\n", "ccs: the console was switched off\n"), off, true),
                (HoldAnswer.Says("POWER OFF: status 75 with the console's words on its error output alone", 75, "", "ccsbr: the console was switched off\n"), off, true),
            };

            // every way the engine changes a console, with every such answer to the hold before the step
            foreach (var p in HoldPaths())
                foreach (var f in failures)
                {
                    var (shell, con) = HoldSession(p.Profile, f.answer); var auth = HoldAuthority(p.Target);
                    WriteResult r = null; string threw = null;
                    try { r = p.Run(con, auth); } catch (Exception ex) { threw = ex.GetType().Name; }
                    int sent = shell.Changes.Count; bool again = false;
                    try { p.Run(con, auth); } catch (InvalidOperationException) { again = true; }   // the same operation asks for another step: refused, nothing sent
                    Check(threw == null && r != null && !r.Ok && !r.Began && sent == 0 && shell.Changes.Count == 0 && auth.Revoked && again && r.Problem == f.reason && con.PowerOff == f.switchedOff && shell.Count("hold") == 1,
                        "power-hold " + p.Name + ", " + f.answer.Name + ": no step is sent, this one and the next are refused, the reason is what happened" + (f.switchedOff ? " (the console was switched off)" : ", not a power-off")
                        + " (steps sent " + shell.Changes.Count + "; " + (threw ?? (r == null ? "no result" : (r.Ok ? "ok" : "refused") + (r.Began ? ", began" : ""))) + "; reason: " + Short(r?.Problem) + "; switched off reported: " + con.PowerOff + ")");
                }

            // the hold is granted: the step goes, later steps within a minute ask nothing again, and the end of the operation releases it once
            foreach (var p in HoldPaths())
            {
                var (shell, con) = HoldSession(p.Profile); var auth = HoldAuthority(p.Target);
                var r1 = p.Run(con, auth); var r2 = p.Run(con, auth); bool offAfter = con.Release();
                Check(r1.Ok && r2.Ok && shell.Changes.Count == 2 && shell.Count("hold") == 1 && shell.Count("release") == 1 && !offAfter && !con.PowerOff && !auth.Revoked
                      && shell.Commands.IndexOf(RecoveryConsole.Helper + " hold") < shell.Commands.IndexOf(shell.Changes[0]),
                    "power-hold " + p.Name + ", the hold is granted: the hold is asked first, both steps are sent and succeed, one hold and one release (" + shell.Changes.Count + " steps, " + shell.Count("hold") + " hold, " + shell.Count("release") + " release)");
            }

            // a granted hold that is asked again after a minute and is not granted again: the earlier grant does not carry the next step
            foreach (var f in failures)
            {
                var (shell, con) = HoldSession(SessionProfile.Prepare, HoldAnswer.Granted, f.answer); var auth = HoldAuthority("files", "uboot");
                var r1 = con.PrepStep("files", auth); HoldAged(con);
                var r2 = con.PrepStep("uboot", auth);
                // a later operation in the same session starts from nothing: the console is asked again, and a grant then carries its step
                var auth2 = HoldAuthority("kernel"); WriteResult r3 = null; if (!f.switchedOff) r3 = con.PrepStep("kernel", auth2);
                Check(r1.Ok && !r2.Ok && !r2.Began && r2.Problem == f.reason && con.PowerOff == f.switchedOff && auth.Revoked
                      && shell.Changes.SequenceEqual(f.switchedOff ? new[] { "/ccs/bin/ccsprep files" } : new[] { "/ccs/bin/ccsprep files", "/ccs/bin/ccsprep kernel" })
                      && shell.Count("hold") == (f.switchedOff ? 2 : 3) && (f.switchedOff || r3.Ok),
                    "power-hold failed refresh, " + f.answer.Name + ": the step before it stays done, the next step is not sent, and the hold is asked anew afterwards (sent: " + string.Join(", ", shell.Changes.Select(c => c.Substring(c.LastIndexOf(' ') + 1)))
                    + "; holds asked " + shell.Count("hold") + "; reason: " + Short(r2.Problem) + ")");
            }

            // the link fails during a step: that step is reported as possibly begun, and nothing granted before it is relied on afterwards
            {
                var (shell, con) = HoldSession(SessionProfile.Prepare); var auth = HoldAuthority("files");
                shell.OnChange = c => HoldAnswer.Throws("lost", () => new ShellLostException("the connection to the console ended"));
                var r1 = con.PrepStep("files", auth);
                shell.OnChange = null; shell.Holds.Enqueue(HoldAnswer.Says("refuses", 15, "result hold refused ram\n"));
                var auth2 = HoldAuthority("uboot"); var r2 = con.PrepStep("uboot", auth2);
                Check(!r1.Ok && r1.Began && !r2.Ok && !r2.Began && shell.Changes.Count == 1 && shell.Count("hold") == 2 && r2.Problem == Refused("result hold refused ram", 15) && !con.PowerOff,
                    "power-hold after a link failure during a step: the console is asked again before the next step, and its refusal stops that step unsent (steps sent " + shell.Changes.Count + ", holds asked " + shell.Count("hold") + "; reason: " + Short(r2.Problem) + ")");
            }
            // the link is gone while a grant is still fresh: the grant is not used
            {
                var (shell, con) = HoldSession(SessionProfile.Prepare); var auth = HoldAuthority("files", "uboot");
                var r1 = con.PrepStep("files", auth); shell.Online = false;
                var r2 = con.PrepStep("uboot", auth);
                Check(r1.Ok && !r2.Ok && !r2.Began && shell.Changes.Count == 1 && r2.Problem == NoAnswer("the stand-in link is gone") && !con.PowerOff,
                    "power-hold with the link gone within the minute: the earlier grant is not used, nothing is sent, the reason is the lost link (steps sent " + shell.Changes.Count + "; reason: " + Short(r2.Problem) + ")");
            }

            // the POWER switch is turned off during an operation whose hold was granted: its steps go on, and the release says so
            {
                var (shell, con) = HoldSession(SessionProfile.Prepare); var auth = HoldAuthority("files", "uboot", "kernel");
                shell.ReleaseAnswer = HoldAnswer.Says("released, switched off meanwhile", 0, "result release ok power-off\n");
                var r1 = con.PrepStep("files", auth); HoldAged(con); var r2 = con.PrepStep("uboot", auth); var r3 = con.PrepStep("kernel", auth);
                bool before = con.PowerOff, offAfter = con.Release();
                Check(r1.Ok && r2.Ok && r3.Ok && shell.Changes.Count == 3 && shell.Count("hold") == 2 && !before && offAfter && con.PowerOff && shell.Count("release") == 1,
                    "power-hold switched off during a held operation: every step still goes and succeeds, and only the release reports the power-off (" + shell.Changes.Count + " steps, switched off before the release: " + before + ", after: " + offAfter + ")");
            }
            // the console refuses the step itself because it was switched off (status 75 with its own words): reported as that, nothing begun
            {
                var (shell, con) = HoldSession(SessionProfile.Prepare); var auth = HoldAuthority("files", "uboot");
                shell.OnChange = c => HoldAnswer.Says("switched off", 75, "result files refused power-off\n", "ccs: the console was switched off\n");
                var r1 = con.PrepStep("files", auth); bool again = false;
                try { con.PrepStep("uboot", auth); } catch (InvalidOperationException) { again = true; }
                Check(!r1.Ok && !r1.Began && r1.Problem == off && con.PowerOff && auth.Revoked && again && shell.Changes.Count == 1,
                    "power-hold a step the console refuses as switched off: reported as the console being switched off, not begun, nothing after it (reason: " + Short(r1.Problem) + "; switched off reported: " + con.PowerOff + ")");
            }
            // status 75 from a step without the console's words is an ordinary failure
            {
                var (shell, con) = HoldSession(SessionProfile.Prepare); var auth = HoldAuthority("files");
                shell.OnChange = c => HoldAnswer.Says("failed", 75, "began files\nresult files failed copy\n");
                var r1 = con.PrepStep("files", auth);
                Check(!r1.Ok && r1.Began && r1.Problem == "failed copy" && !con.PowerOff, "power-hold a step that fails with status 75 but not the console's words: an ordinary failure, not a power-off (reason: " + Short(r1.Problem) + "; switched off reported: " + con.PowerOff + ")");
            }

            // the release: sent whenever a hold was asked for (its answer may have been lost with the hold set), never otherwise, and only
            // the console's exact words with status 0 report a power-off
            {
                var (shell, con) = HoldSession(SessionProfile.Prepare, HoldAnswer.Throws("no answer in time", () => new ShellTimeoutException("no answer from the console for 10 seconds")));
                var auth = HoldAuthority("files"); con.PrepStep("files", auth); bool o1 = con.Release();
                var (shell2, con2) = HoldSession(SessionProfile.Prepare); bool o2 = con2.Release();
                Check(shell.Count("release") == 1 && !o1 && shell.Changes.Count == 0 && shell2.Count("release") == 0 && !o2,
                    "power-hold release: sent after a hold whose answer never came, not sent when no hold was asked (" + shell.Count("release") + " and " + shell2.Count("release") + ")");
                foreach (var (ans, want) in new[] { (HoldAnswer.Says("'result release ok'", 0, "result release ok\n"), false), (HoldAnswer.Says("'result release ok power-off' with status 0", 0, "result release ok power-off\n"), true),
                                                    (HoldAnswer.Says("'result release ok power-off' with status 1", 1, "result release ok power-off\n"), false), (HoldAnswer.Says("other words that contain it", 0, "no result release ok power-off here\n"), false),
                                                    (HoldAnswer.Throws("no answer", () => new ShellTimeoutException("no answer from the console for 10 seconds")), false) })
                {
                    var (s3, c3) = HoldSession(SessionProfile.Prepare); s3.ReleaseAnswer = ans; c3.PrepStep("files", HoldAuthority("files")); bool o3 = c3.Release();
                    Check(o3 == want && c3.PowerOff == want, "power-hold release answered with " + ans.Name + ": " + (want ? "the console was switched off" : "no power-off is reported") + " (" + o3 + ")");
                }
            }

            // the end of a session: a restart is reported only on status 0 with exactly the one line "restarting"; anything else reports
            // none, "switched off" only on the console's own words, and a refusal only on the console's own exact words. What the person
            // is told (RestartOutcome) is one instruction that is safe either way, with the console's answer kept apart as the detail
            {
                const string Out = "workbench.restart_outcome.";
                string Said(string answer, int code) => HoldText(Lead + "finish_said", "answer", answer, "code", code.ToString());
                string Lost(string error) => HoldText(Lead + "finish_no_answer", "error", error);
                string Wordless(int code) => HoldText(Lead + "finish_no_words", "code", code.ToString());
                string working = HoldText(Out + "text_working"), guard = HoldText(Out + "text_guard"), unknown = HoldText(Out + "text_unknown");
                var ends = new (HoldAnswer answer, bool restarting, string code, string detail, bool switchedOff)[]
                {
                    (HoldAnswer.Says("'restarting' with status 0", 0, "restarting\n"), true, null, null, false),
                    (HoldAnswer.Says("'result finish refused working' with status 16", 16, "result finish refused working\n"), false, "working", Said("result finish refused working", 16), false),
                    (HoldAnswer.Says("'result finish refused power-guard' with status 17", 17, "result finish refused power-guard\n"), false, "guard", Said("result finish refused power-guard", 17), false),
                    (HoldAnswer.Says("'result finish refused ram' with status 15", 15, "result finish refused ram\n"), false, "other", Said("result finish refused ram", 15), false),
                    (HoldAnswer.Says("'restarting' with status 16", 16, "restarting\n"), false, "other", Said("restarting", 16), false),
                    (HoldAnswer.Says("'result finish refused working' with status 0", 0, "result finish refused working\n"), false, "other", Said("result finish refused working", 0), false),
                    (HoldAnswer.Says("'result finish refused working' without a line ending (status 16)", 16, "result finish refused working"), false, "other", Said(Cut("result finish refused working"), 16), false),
                    (HoldAnswer.Says("'restarting' with a space after it", 0, "restarting \n"), false, "other", Said("\"restarting \"", 0), false),
                    (HoldAnswer.Says("'restarting' after an empty line", 0, "\nrestarting\n"), false, "other", Said("\" / restarting\"", 0), false),
                    (HoldAnswer.Says("'restarting' with an empty line after it", 0, "restarting\n\n"), false, "other", Said("\"restarting / \"", 0), false),
                    (HoldAnswer.Says("'restarting' with a carriage return", 0, "restarting\r\n"), false, "other", Said("restarting\\r", 0), false),
                    (HoldAnswer.Says("'restarting' without a line ending", 0, "restarting"), false, "other", Said(Cut("restarting"), 0), false),
                    (HoldAnswer.Says("'restarting' and a refusal after it", 0, "restarting\nresult finish refused working\n"), false, "other", Said("restarting / result finish refused working", 0), false),
                    (HoldAnswer.Says("status 0 with no words", 0, ""), false, "other", Wordless(0), false),
                    (HoldAnswer.Says("another program's answer (status 127)", 127, "", "sh: /ccs/bin/ccsbr: not found\n"), false, "other", Wordless(127), false),
                    (HoldAnswer.Says("status 75 without the console's words for switched off", 75, "restarting\n"), false, "other", Said("restarting", 75), false),
                    (HoldAnswer.Throws("no answer in time", () => new ShellTimeoutException("no answer from the console for 10 seconds")), false, "no-answer", Lost("no answer from the console for 10 seconds"), false),
                    (HoldAnswer.Throws("the connection is lost", () => new ShellLostException("the connection to the console ended")), false, "no-answer", Lost("the connection to the console ended"), false),
                    (HoldAnswer.Says("POWER OFF: 'result finish power-off' with status 75", 75, "result finish power-off\n"), false, null, null, true),
                };
                foreach (var e in ends)
                {
                    var (shell, con) = HoldSession(SessionProfile.Prepare); shell.FinishAnswer = e.answer;
                    bool r = con.Finish();
                    Check(r == e.restarting && con.FinishCode == e.code && con.FinishDetail == e.detail && con.PowerOff == e.switchedOff && shell.Count("finish") == 1 && shell.Changes.Count == 0,
                        "power-hold the end of a session answered with " + e.answer.Name + ": " + (e.restarting ? "the restart is reported" : e.switchedOff ? "no restart is reported; the console said it was switched off" : "no restart is reported, and not a power-off; the console's answer is kept as the detail")
                        + " (restart reported: " + r + "; kind: " + (con.FinishCode ?? "none") + "; detail: " + Short(con.FinishDetail) + "; switched off reported: " + con.PowerOff + ")");
                    // what the person is told for that answer
                    var o = RestartOutcome.After(con, r);
                    string kind = e.restarting ? RestartOutcome.Restarting : e.switchedOff ? RestartOutcome.Off : e.code == "working" || e.code == "guard" ? RestartOutcome.Deferred : RestartOutcome.Unknown;
                    string text = e.restarting ? HoldText(Out + "text_restarting") : e.switchedOff ? ConsolePowerOffException.Text : e.code == "working" ? working : e.code == "guard" ? guard : unknown;
                    bool open = kind == RestartOutcome.Deferred || kind == RestartOutcome.Unknown;
                    Check(o.Kind == kind && o.Text == text && o.Detail == e.detail && o.Again == (kind == RestartOutcome.Deferred) && o.Next == (kind == RestartOutcome.Deferred ? "again" : open ? "look" : null)
                          && o.Confirmed == !open && (!open || SafeWords(o.Text, o.NextNote, o.LeaveNote)),
                        "restart-result the console answered with " + e.answer.Name + ": " + (kind == RestartOutcome.Restarting ? "a confirmed restart" : kind == RestartOutcome.Off ? "the console turns itself off" : kind == RestartOutcome.Deferred ? "the restart is deferred (an explicit refusal): one safe instruction, and it can be asked again while the session is open" : "the restart is unconfirmed: one safe instruction, nothing to ask again")
                        + " (" + o.Kind + "; " + Short(o.Text) + "; next: " + (o.Next ?? "none") + ")");
                }
                RestartResultSelection();
                // a hold that was granted is not relied on after the end of the session was asked for, whatever its answer
                {
                    var (shell, con) = HoldSession(SessionProfile.Prepare); var auth = HoldAuthority("files", "uboot");
                    shell.FinishAnswer = HoldAnswer.Says("refused working", 16, "result finish refused working\n");
                    var r1 = con.PrepStep("files", auth); bool fin = con.Finish(); var r2 = con.PrepStep("uboot", auth);
                    Check(r1.Ok && !fin && r2.Ok && shell.Count("hold") == 2 && shell.Commands.LastIndexOf(RecoveryConsole.Helper + " hold") > shell.Commands.IndexOf(RecoveryConsole.Helper + " finish"),
                        "power-hold after the end of a session was asked for and refused: the hold granted before it is not used, the console is asked again before the next step (holds asked " + shell.Count("hold") + ")");
                }
            }

            PowerHoldWorker();
        }

        /// <summary>the whole way through the worker, on a simulated console whose hold answer is set (faults.json "hold"): what the window is told</summary>
        static void PowerHoldWorker()
        {
            var s = SettingsIn(NewDir("power-hold"), false);
            foreach (var (name, status, answer, switchedOff) in new[] { ("refuses (status 15, 'result hold refused ram')", 15, "result hold refused ram\n", false), ("says it was switched off (status 75, 'result hold refused power-off')", 75, "result hold refused power-off\n", true) })
            {
                var c = SmallNoOrig(); SetInstalled(c, Methods.Mod, Methods.Nucleus); SetStart(c, "native never on default 10");
                File.WriteAllText(Path.Combine(c, "faults.json"), Json.Write(new JObj { { "hold", new JObj { { "status", status }, { "answer", answer } } } }));
                var evs = WorkerUntilFinished(new JObj { { "cmd", "method-plan" }, { "console", "simulated" }, { "folder", c }, { "choose", true } }, s, ev =>
                    ev.S("event") == "addon-state" ? new[] { Target("method-target", Choice(true, "direct", "ccs-home")) }
                    : ev.S("event") == "method-plan" ? new[] { Confirm("method-confirm", ev.O("plan")) }
                    : ev.S("event") == "result" ? new[] { new JObj { { "cmd", "quit" } } }
                    : null);
                var res = evs.LastOrDefault(e => e.S("event") == "result"); var w = Writes(c); string problem = res?.S("problem") ?? "";
                string reason = switchedOff ? ConsolePowerOffException.Text : HoldText("workbench.recovery_console.hold_refused", "answer", answer.Trim(), "code", status.ToString());
                Check(res != null && res.S("state") == "stopped" && !w.Any(x => x.StartsWith("nstart", StringComparison.Ordinal)) && StartIn(c) == "native never on default 10" && problem.Contains(reason)
                      && res.B("power_off") == switchedOff && evs.Any(e => e.S("event") == "power-off") == switchedOff && (switchedOff || !problem.Contains(ConsolePowerOffException.Text)),
                    "power-hold through the worker, the console " + name + ": the confirmed change is not written, the result gives the reason, and a power-off is reported " + (switchedOff ? "because the console said so" : "nowhere")
                    + " (state " + (res?.S("state") ?? "none") + "; writes: " + (w.Count == 0 ? "none" : string.Join(", ", w)) + "; power_off " + (res != null && res.B("power_off")) + "; " + Short(problem) + ")");
                if (res != null) Gone(res.S("protective"));
                GoneConsole(c);
            }

            // the end of the session through the worker (faults.json "finish"): what the window is told after a backup when the console
            // does not confirm the restart. An explicit refusal keeps the session open ("again"); anything else ends it
            string lead = "workbench.recovery_console.", ro = "workbench.restart_outcome.";
            foreach (var (name, status, answer, outcome, code, text, detail, switchedOff) in new[] {
                ("refuses because a step is still under way (status 16)", 16, "result finish refused working\n", "deferred", "working", HoldText(ro + "text_working"), HoldText(lead + "finish_said", "answer", "result finish refused working", "code", "16"), false),
                ("cannot establish that no step is under way (status 17)", 17, "result finish refused power-guard\n", "deferred", "guard", HoldText(ro + "text_guard"), HoldText(lead + "finish_said", "answer", "result finish refused power-guard", "code", "17"), false),
                ("answers 'restarting' with a space after it", 0, "restarting \n", "unknown", "other", HoldText(ro + "text_unknown"), HoldText(lead + "finish_said", "answer", "\"restarting \"", "code", "0"), false),
                ("says it was switched off (status 75, 'result finish power-off')", 75, "result finish power-off\n", "off", null, ConsolePowerOffException.Text, null, true) })
            {
                var c = SmallNoOrig();
                File.WriteAllText(Path.Combine(c, "faults.json"), Json.Write(new JObj { { "finish", new JObj { { "status", status }, { "answer", answer } } } }));
                bool asked = false;
                var evs = WorkerUntilFinished(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", c } }, s, ev =>
                    !asked && ev.S("event") == "result" ? Fn(() => { asked = true; return new[] { new JObj { { "cmd", "finish" } } }; }) : null);
                var res = evs.LastOrDefault(e => e.S("event") == "result"); var fin = evs.LastOrDefault(e => e.S("event") == "finished");
                Check(res != null && (res.S("state") == "complete" || res.S("state") == "complete-one-copy") && fin != null && !fin.B("restarting") && fin.S("outcome") == outcome && fin.S("problem") == text && fin.S("code") == code
                      && fin.S("detail") == detail && fin.B("again") == (outcome == "deferred") && fin.B("power_off") == switchedOff && Writes(c).Count(x => x.StartsWith("finish", StringComparison.Ordinal)) == 1,
                    "power-hold the end of a session through the worker, the console " + name + ": the backup stays reported as complete, no restart is reported, the outcome is " + outcome + (switchedOff ? " (the console's switch-off)" : " with the one safe instruction, the console's answer as the detail, and no power-off") + "; asked once"
                    + " (backup " + (res?.S("state") ?? "none") + "; restarting " + (fin != null && fin.B("restarting")) + "; outcome " + (fin?.S("outcome") ?? "none") + "; kind " + (fin?.S("code") ?? "none") + "; again " + (fin != null && fin.B("again")) + "; power_off " + (fin != null && fin.B("power_off")) + "; " + Short(fin?.S("problem")) + "; " + Short(fin?.S("detail")) + ")");
                GoneConsole(c); GoneBackups(s);
            }

            // a refused restart keeps the session: asked again by the person (never by the worker), the console decides again and restarts
            {
                var c = SmallNoOrig(); string faults = Path.Combine(c, "faults.json");
                File.WriteAllText(faults, Json.Write(new JObj { { "finish", new JObj { { "status", 16 }, { "answer", "result finish refused working\n" } } } }));
                bool asked = false; int afterFirst = -1;
                var evs = WorkerUntilFinished(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", c } }, s, ev =>
                    !asked && ev.S("event") == "result" ? Fn(() => { asked = true; return new[] { new JObj { { "cmd", "finish" } } }; })
                    : ev.S("event") == "finished" ? Fn(() => { System.Threading.Thread.Sleep(1500); afterFirst = Writes(c).Count(x => x.StartsWith("finish", StringComparison.Ordinal)); File.WriteAllText(faults, "{}"); return new[] { new JObj { { "cmd", "finish" } } }; })
                    : null, 2);
                var fins = evs.Where(e => e.S("event") == "finished").ToList(); var w = Writes(c).Where(x => x.StartsWith("finish", StringComparison.Ordinal)).ToList();
                Check(fins.Count == 2 && fins[0].S("outcome") == "deferred" && fins[0].B("again") && !fins[0].B("restarting") && afterFirst == 1 && fins[1].B("restarting") && fins[1].S("outcome") == "restarting"
                      && w.Count == 2 && w[0].StartsWith("finish (answered", StringComparison.Ordinal) && w[1] == "finish (restart)",
                    "restart-result a refused restart through the worker: the session stays open and nothing is asked again by itself (requests after 1.5 s: " + afterFirst + "); asked again by the person, the console restarts (" + string.Join(", ", w)
                    + "; " + string.Join(", ", fins.Select(f => f.S("outcome"))) + ")");
                GoneConsole(c); GoneBackups(s);
            }

            // a completed task of which no restart is asked: its result stands, and nothing about a restart is reported
            {
                var c = SmallNoOrig();
                var evs = WorkerUntilFinished(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", c } }, s, ev => ev.S("event") == "result" ? new[] { new JObj { { "cmd", "quit" } } } : null);
                var res = evs.LastOrDefault(e => e.S("event") == "result");
                Check(res != null && (res.S("state") == "complete" || res.S("state") == "complete-one-copy") && !evs.Any(e => e.S("event") == "finished") && !Writes(c).Any(x => x.StartsWith("finish", StringComparison.Ordinal)),
                    "restart-result a completed backup with no restart asked: its result is reported, nothing is said about a restart and none is asked of the console (" + (res?.S("state") ?? "none") + ")");
                GoneConsole(c); GoneBackups(s);
            }
        }

        /// <summary>no instruction after a refused or unconfirmed restart says to switch the console off, to unplug it, or to wait a set time</summary>
        static bool SafeWords(params string[] texts) =>
            texts.All(t => t != null && !new[] { "switch", "unplug", "power", "minute", "second", "wait", " off" }.Any(w => t.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0));

        /// <summary>the Workbench window's result page after Restart the Console, as RestartOutcome selects it from the worker's event or
        /// from the worker's end: heading, the one instruction, the detail, and what is offered next</summary>
        static void RestartResultSelection()
        {
            const string Out = "workbench.restart_outcome.";
            string deferred = HoldText(Out + "heading_deferred"), unconfirmed = HoldText(Out + "heading_unknown"), off = HoldText(Out + "heading_off"), restarting = HoldText(Out + "heading_restarting");
            Dictionary<string, object> Ev(params object[] kv) { var j = new JObj { { "event", "finished" } }; for (int i = 0; i < kv.Length; i += 2) j.Set((string)kv[i], kv[i + 1]); return Json.Parse(Json.Write(j)); }
            var cases = new (string name, RestartOutcome o, string kind, string heading, string text, string next, string detail)[]
            {
                ("a confirmed restart", RestartOutcome.FromEvent(Ev("restarting", true, "outcome", "restarting")), RestartOutcome.Restarting, restarting, HoldText(Out + "text_restarting"), null, null),
                ("a confirmed POWER OFF", RestartOutcome.FromEvent(Ev("restarting", false, "outcome", "off", "power_off", true, "problem", ConsolePowerOffException.Text)), RestartOutcome.Off, off, ConsolePowerOffException.Text, null, null),
                ("a task still finishing (working), session open", RestartOutcome.FromEvent(Ev("restarting", false, "outcome", "deferred", "code", "working", "again", true, "detail", "d")), RestartOutcome.Deferred, deferred, HoldText(Out + "text_working"), "again", "d"),
                ("the console could not check (guard), session open", RestartOutcome.FromEvent(Ev("restarting", false, "outcome", "deferred", "code", "guard", "again", true, "detail", "d")), RestartOutcome.Deferred, deferred, HoldText(Out + "text_guard"), "again", "d"),
                ("a task still finishing (working), session ended", RestartOutcome.FromEvent(Ev("restarting", false, "outcome", "deferred", "code", "working", "again", false)), RestartOutcome.Deferred, deferred, HoldText(Out + "text_working"), "look", null),
                ("an unexpected answer", RestartOutcome.FromEvent(Ev("restarting", false, "outcome", "unknown", "code", "other", "detail", "d")), RestartOutcome.Unknown, unconfirmed, HoldText(Out + "text_unknown"), "look", "d"),
                ("a lost answer", RestartOutcome.FromEvent(Ev("restarting", false, "outcome", "unknown", "code", "no-answer", "again", true)), RestartOutcome.Unknown, unconfirmed, HoldText(Out + "text_unknown"), "look", null),
                ("an event with no outcome or kind", RestartOutcome.FromEvent(Ev("restarting", false)), RestartOutcome.Unknown, unconfirmed, HoldText(Out + "text_unknown"), "look", null),
                ("the worker ended without an answer", RestartOutcome.WithoutAnswer(false), RestartOutcome.Unknown, unconfirmed, HoldText(Out + "text_unknown"), "look", HoldText(Out + "detail_ended")),
                ("the worker ended without an answer after it said POWER OFF", RestartOutcome.WithoutAnswer(true), RestartOutcome.Off, off, ConsolePowerOffException.Text, null, null),
                ("Restart chosen after the session had ended", RestartOutcome.NotSent(false), RestartOutcome.Unknown, unconfirmed, HoldText(Out + "text_unknown"), "look", HoldText(Out + "detail_not_sent")),
                ("a refused restart whose session then ended", RestartOutcome.FromEvent(Ev("restarting", false, "outcome", "deferred", "code", "guard", "again", true, "detail", "d")).SessionEnded(), RestartOutcome.Deferred, deferred, HoldText(Out + "text_guard"), "look", "d"),
            };
            foreach (var x in cases)
            {
                bool open = x.kind == RestartOutcome.Deferred || x.kind == RestartOutcome.Unknown;
                Check(x.o.Kind == x.kind && x.o.Heading == x.heading && x.o.Text == x.text && x.o.Next == x.next && x.o.Detail == x.detail && x.o.Again == (x.next == "again")
                      && (x.o.NextNote != null) == open && (x.o.LeaveNote != null) == open && (!open || SafeWords(x.o.Text, x.o.NextNote, x.o.LeaveNote)),
                    "restart-result the Workbench page for " + x.name + ": \"" + x.o.Heading + "\", " + (open ? "the one safe instruction, " + (x.next == "again" ? "Try Restart Again" : "Check the Connection") + " and Done" : "as the console confirmed it")
                    + " (" + x.o.Kind + "; " + Short(x.o.Text) + "; next: " + (x.o.Next ?? "none") + ")");
            }
            var seen = new[] { RestartOutcome.Seen(CcsBackup.Driver.ConsoleMode.Normal), RestartOutcome.Seen(CcsBackup.Driver.ConsoleMode.Recovery), RestartOutcome.Seen(CcsBackup.Driver.ConsoleMode.Several), RestartOutcome.Seen(CcsBackup.Driver.ConsoleMode.None), RestartOutcome.Seen(null) };
            Check(seen.Distinct().Count() == 5 && SafeWords(seen), "restart-result what Check the Connection found is said as a fact, with no step to take (" + string.Join(" | ", seen) + ")");
        }
    }
}
