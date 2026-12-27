// Classic Cart Studio console backup and restore engine tests: what a recovery program says about the console's POWER switch, as this PC
// keeps it and passes it on (Device/PowerWatch.cs; RecoveryConsole.Power; the worker's "power-watch" event and its diagnostic line).
// The console program's words are read whole and kept as said; a console program that could not be asked, or answered as something
// else, is "unknown" and never "switched off"; a switch the program does not watch is said to the person while the program runs.
// GPL-3.0-or-later. The console here is a stand-in for the console link that answers from a script, and a simulated console folder on
// the PC for the worker runs. No console, no USB device.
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
using System.Text.RegularExpressions;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        /// <summary>the console link: identify answers with the given "power" line (null: a program without one), "ccsbr power" with the
        /// next scripted answer (the last one again when none is left)</summary>
        sealed class WatchShell : IConsoleShell
        {
            public string PowerLine; public readonly Queue<HoldAnswer> Powers = new Queue<HoldAnswer>(); HoldAnswer last = HoldAnswer.Says("watching", 0, "watching 359 table\n");
            public int Asked;
            public string Kind => "stand-in"; public bool IsOnline => true;
            static void Put(Stream s, string t) { if (s == null || string.IsNullOrEmpty(t)) return; var b = Encoding.UTF8.GetBytes(t); s.Write(b, 0, b.Length); }
            public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
            {
                if (command == RecoveryConsole.Helper + " identify")
                { Put(stdout, "ccsbr=1\nimage=ccs-prepare/1/0123456789abcdef\nprofile=prepare\nhwid=" + HoldShell.Hw + "\nboard=dp-shvc\nregion=USA\n" + (PowerLine == null ? "" : "power=" + PowerLine + "\n") + "end=1\n"); return 0; }
                if (command == RecoveryConsole.Helper + " power")
                {
                    Asked++; if (Powers.Count > 0) last = Powers.Dequeue();
                    if (last.Fails != null) throw last.Fails();
                    Put(stdout, last.Out); Put(stderr, last.Err); return last.Status;
                }
                Put(stderr, "stand-in: not answered\n"); return 127;
            }
            public void Disconnect() { }
            public void Dispose() { }
        }

        /// <summary>the next "was the console switched off?" is asked at once (the engine asks at most every two seconds)</summary>
        static bool AskSwitch(RecoveryConsole con)
        {
            typeof(RecoveryConsole).GetField("askedUtc", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(con, DateTime.MinValue);
            return con.SwitchedOff();
        }

        public static void PowerWatchGroup()
        {
            string pw = "workbench.power_watch.";
            string unavailable = HoldText(pw + "unavailable"), notChecked = HoldText(pw + "not_checked"), deferred = HoldText(pw + "deferred");
            Check(unavailable.Length > 20 && notChecked.Length > 20 && deferred.Length > 20 && new[] { unavailable, notChecked, deferred }.Distinct().Count() == 3
                  && !new[] { unavailable, notChecked }.Any(t => Regex.IsMatch(t, "unplug|disconnect|power cycle|off and on|switched off", RegexOptions.IgnoreCase)),
                "power-watch the three sentences exist, differ, and the two about a switch that cannot be used name no unplugging, no switching off and on and no switch-off (" + unavailable + " / " + notChecked + " / " + deferred + ")");

            // ---- the console program's words, read whole ----
            var later = TimeSpan.FromSeconds(PowerWatch.SettleSeconds + 1);
            foreach (var (said, state, reason, line, source, now, settled, sentence) in new (string, string, string, int?, string, string, string, string)[]
            {
                ("watching 359 table", "watching", null, 359, "table", "yes", "yes", null),
                ("watching 359 config", "watching", null, 359, "config", "yes", "yes", null),
                ("watching 359", "watching", null, 359, null, "yes", "yes", null),   // an earlier program's form
                ("waiting 359 table", "waiting", null, 359, "table", "pending", "no", unavailable),   // said once the line has not read "on" for the settle time
                ("starting", "starting", null, null, null, "pending", "no", unavailable),
                ("off-requested 359 table", "off-requested", null, 359, "table", "yes", "yes", null),
                ("off-deferred 359 table", "off-deferred", null, 359, "table", "yes", "yes", deferred),
                ("off 359 table", "off", null, 359, "table", "yes", "yes", null),
                // the switch's request stands while its line gives no readings: still the request, with the reason
                ("off-requested no-reading 359 table", "off-requested", "no-reading", 359, "table", "yes", "yes", null),
                ("off-deferred no-reading 359 table", "off-deferred", "no-reading", 359, "table", "yes", "yes", deferred),
                ("off no-reading 359 table", "off", "no-reading", 359, "table", "yes", "yes", null),
                ("unsupported no-line", "unsupported", "no-line", null, null, "no", "no", unavailable),   // the recorded case's words
                ("unsupported no-config-files", "unsupported", "no-config-files", null, null, "no", "no", unavailable),
                ("unsupported config-unread", "unsupported", "config-unread", null, null, "no", "no", unavailable),
                ("unsupported no-config-line", "unsupported", "no-config-line", null, null, "no", "no", unavailable),
                ("unsupported config-not-input", "unsupported", "config-not-input", null, null, "no", "no", unavailable),
                ("unsupported no-key-table", "unsupported", "no-key-table", null, null, "no", "no", unavailable),
                ("unsupported no-power-key", "unsupported", "no-power-key", null, null, "no", "no", unavailable),
                ("unsupported other-kernel", "unsupported", "other-kernel", null, null, "no", "no", unavailable),
                ("unsupported conflict", "unsupported", "conflict", null, null, "no", "no", unavailable),
                ("unsupported no-gpio-files", "unsupported", "no-gpio-files", null, null, "no", "no", unavailable),
                ("unsupported no-chip", "unsupported", "no-chip", null, null, "no", "no", unavailable),
                ("unsupported line-in-use", "unsupported", "line-in-use", null, null, "no", "no", unavailable),   // the line has another owner: not touched
                ("unsupported no-reading", "unsupported", "no-reading", null, null, "no", "no", unavailable),   // the line stopped giving a level
                ("unsupported not-an-input", "unsupported", "not-an-input", null, null, "no", "no", unavailable),
                ("unsupported no-lock", "unsupported", "no-lock", null, null, "no", "no", unavailable),
                ("unsupported no-ram", "unsupported", "no-ram", null, null, "no", "no", unavailable),
                ("failed power-stayed-on", "failed", "power-stayed-on", null, null, "no", "no", unavailable),
                ("failed no-lock", "failed", "no-lock", null, null, "no", "no", unavailable),
                ("unsupported", "unsupported", "not-running", null, null, "no", "no", unavailable),   // no state at all
                ("", "unsupported", "not-running", null, null, "no", "no", unavailable),
                ("unsupported simulated", "unsupported", "simulated", null, null, "none", "none", null),   // a stand-in console on this PC
                // not the console program's own sentences: never read as one of them
                ("watching", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("watching x table", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("watching 359 table extra", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("watching 359 table\nwatching 359 table", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("WATCHING 359 table", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("off", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("off-deferred", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("watching no-reading 359 table", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("waiting no-reading 359 table", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("off-requested no-reading", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("off-requested 359 table no-reading", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("off-requested no-line 359 table", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("unsupported No Line", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("result hold ok", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
                ("the console was switched off", "unknown", "unrecognized", null, null, "unknown", "unknown", notChecked),
            })
            {
                var p = PowerWatch.Parse(said + (said.Length > 0 && !said.Contains("\n") ? "\n" : ""));
                Check(p.State == state && p.Reason == reason && p.Line == line && p.Source == source && p.Available(p.SinceUtc) == now && p.Available(p.SinceUtc + later) == settled
                      && p.Sentence(p.SinceUtc + later) == sentence && (now != "pending" || p.Sentence(p.SinceUtc) == null) && p.Detail == HoldText(pw + "tech", "words", p.Words),
                    "power-watch \"" + said.Replace("\n", " / ") + "\" is read as " + state + (reason != null ? " " + reason : "") + (line != null ? ", line " + line : "") + (source != null ? ", " + source : "") + ": usable " + now + ", " + settled + " after " + (PowerWatch.SettleSeconds + 1) + " s; "
                    + (sentence == null ? "nothing is said" : "said: " + Short(sentence)) + " (got " + p.Words + "; " + p.Available(p.SinceUtc) + ", " + p.Available(p.SinceUtc + later) + ")");
            }
            {
                var a = PowerWatch.Parse("watching 359 table"); var r = a.Requested(); var n = PowerWatch.None.Requested(); var k = PowerWatch.NotKnown("no-answer");
                var u = PowerWatch.Parse("off-deferred no-reading 359 table").Requested();
                Check(r.State == PowerWatch.OffRequested && r.Line == 359 && r.Source == "table" && n.State == PowerWatch.OffRequested && n.Line == null && PowerWatch.Parse("off 359 table").Requested().State == PowerWatch.Off
                      && u.Words == "off-requested no-reading 359 table" && PowerWatch.Parse("off-requested no-reading 359 table").Requested().Words == "off-requested no-reading 359 table" && r.Reason == null
                      && k.State == PowerWatch.Unknown && k.Words == "unknown no-answer" && k.Available(k.SinceUtc + later) == "unknown" && PowerWatch.None.Available(DateTime.UtcNow) == "pending" && PowerWatch.None.Sentence(DateTime.UtcNow) == null,
                    "power-watch a console's own \"switched off\" keeps the line it named (and that its line gives no readings, when the program said so); \"could not be asked\" is unknown, never off and never usable; nothing asked yet says nothing (" + r.Words + "; " + u.Words + "; " + n.Words + "; " + k.Words + ")");
            }

            // ---- kept by the session as the console said it ----
            {
                var sh = new WatchShell { PowerLine = "unsupported no-line" }; var con = new RecoveryConsole(sh, SessionProfile.Prepare, false); var noted = new List<string>();
                con.PowerNoted = p => noted.Add(p.Words);
                var id = con.Identify(); con.Identify();
                Check(con.Power.Words == "unsupported no-line" && con.Image == "ccs-prepare/1/0123456789abcdef" && noted.Count == 1 && !con.PowerOff && con.Power.Available(DateTime.UtcNow) == "no",
                    "power-watch the recorded case: the preparation program's identity says \"unsupported no-line\"; the session keeps it with the program's image, tells it once (the same words again are no change), and nothing is switched off (" + con.Power.Words + "; told " + noted.Count + ")");
                var other = con.Running(SessionProfile.Backup);
                Check(other.Power.Words == "unsupported no-line" && other.Image == con.Image, "power-watch the same connection under the running program's own profile keeps what the program said (" + other.Power.Words + ")");
                sh.PowerLine = "watching 359 table"; con.Identify();
                Check(con.Power.Words == "watching 359 table" && noted.Count == 2 && noted[1] == "watching 359 table", "power-watch a later identity with other words is a change, told once (" + string.Join(" > ", noted) + ")");
            }
            {
                var sh = new WatchShell { PowerLine = null }; var con = new RecoveryConsole(sh, SessionProfile.Backup, false); con.Identify();
                var sh2 = new WatchShell { PowerLine = "" }; var con2 = new RecoveryConsole(sh2, SessionProfile.Backup, false); con2.Identify();
                Check(con.Power.State == PowerWatch.NotAsked && con2.Power.Words == "unsupported not-running",
                    "power-watch an identity without a POWER line says nothing about the switch; an empty one means the watcher never said anything (" + con.Power.Words + "; " + con2.Power.Words + ")");
            }
            {
                var sh = new WatchShell(); var con = new RecoveryConsole(sh, SessionProfile.Prepare, false); var noted = new List<string>(); con.PowerNoted = p => noted.Add(p.Words);
                sh.Powers.Enqueue(HoldAnswer.Says("starting", 0, "starting\n"));
                sh.Powers.Enqueue(HoldAnswer.Says("waiting", 0, "waiting 359 table\n"));
                sh.Powers.Enqueue(HoldAnswer.Says("watching", 0, "watching 359 table\n"));
                sh.Powers.Enqueue(HoldAnswer.Says("watching again", 0, "watching 359 table\n"));
                sh.Powers.Enqueue(HoldAnswer.Says("deferred", 0, "off-deferred 359 table\n"));
                sh.Powers.Enqueue(HoldAnswer.Says("another status", 3, "watching 359 table\n"));
                sh.Powers.Enqueue(HoldAnswer.Says("other words", 0, "busy\n"));
                var offs = new List<bool>(); for (int i = 0; i < 7; i++) offs.Add(AskSwitch(con));
                Check(offs.All(o => !o) && !con.PowerOff && string.Join(" > ", noted) == "starting > waiting 359 table > watching 359 table > off-deferred 359 table > unknown status > unknown unrecognized" && sh.Asked == 7,
                    "power-watch while the PC waits: each answer is kept as said and told when it changes; a power-off that waits for a step, an answer with another status and other words are never \"switched off\" (" + string.Join(" > ", noted) + "; asked " + sh.Asked + ")");
                sh.Powers.Enqueue(HoldAnswer.Says("switched off", RecoveryConsole.PowerOffStatus, "", "ccsbr: the console was switched off\n"));
                bool off = AskSwitch(con);
                Check(off && con.PowerOff && con.Power.State == PowerWatch.OffRequested && noted.Last() == "off-requested", "power-watch the console's own \"switched off\" (status 75 with its words) is the one answer that says so (" + noted.Last() + ")");
            }
            {
                var sh = new WatchShell(); var con = new RecoveryConsole(sh, SessionProfile.Prepare, false); var noted = new List<string>(); con.PowerNoted = p => noted.Add(p.Words);
                sh.Powers.Enqueue(HoldAnswer.Says("watching", 0, "watching 359 table\n"));
                sh.Powers.Enqueue(HoldAnswer.Throws("the link fails", () => new ShellLostException("the stand-in link is gone")));
                bool a = AskSwitch(con), b = AskSwitch(con), c = AskSwitch(con);
                Check(!a && !b && !c && !con.PowerOff && con.Power.Words == "unknown no-answer lost" && con.Power.Available(DateTime.UtcNow.AddMinutes(5)) == "unknown" && con.Power.Sentence(DateTime.UtcNow) == notChecked && sh.Asked == 2
                      && string.Join(" > ", noted) == "watching 359 table > unknown no-answer lost" && con.Power.AskMs != null && con.Power.AskMs.Value >= 0 && con.Power.AskMs.Value < 5000,
                    "power-watch a connection that does not answer: the switch is \"not checked\", never \"switched off\", and the console is not asked again (" + string.Join(" > ", noted) + "; asked " + sh.Asked + ")");
            }

            // ---- why a status check got no answer: which wait ended it, kept once; still only "unknown" ----
            {
                var cases = new (string name, Exception ex, string stuck, string cause)[]
                {
                    ("the console did not take the request", new ShellTimeoutException("not taken (made up)", "accept"), null, "timeout-accept"),
                    ("it took it and then said nothing", new ShellTimeoutException("silent (made up)", "silence"), null, "timeout-silent"),
                    ("a limit ran out, which one is not said", new ShellTimeoutException("slow (made up)"), null, "timeout"),
                    ("the connection ended", new ShellLostException("the stand-in link is gone"), null, "lost"),
                    ("the connection ended on a USB call that did not return", new ShellLostException("gone", new TransportStuckException("read")), null, "io-pending"),
                    ("a limit ran out while a USB call of this PC had not returned", new ShellTimeoutException("not taken (made up)", "accept"), "read", "io-pending"),
                    ("a read error", new IOException("made up"), null, "other"),
                };
                foreach (var (name, ex, stuck, cause) in cases)
                {
                    var got = PowerWatch.CauseOf(ex, stuck); var w = PowerWatch.NoAnswer(got, 1234);
                    Check(got == cause && w.State == PowerWatch.Unknown && w.Reason == "no-answer" && w.Cause == cause && w.AskMs == 1234 && w.Words == "unknown no-answer " + cause
                          && w.Available(w.SinceUtc.AddMinutes(5)) == "unknown" && w.Sentence(w.SinceUtc) == notChecked && w.Line == null && w.State != PowerWatch.Off,
                        "power-watch no answer because " + name + ": kept as \"" + cause + "\", still only unknown (got " + got + "; " + w.Words + ")");
                }
                var odd = PowerWatch.NoAnswer("made-up", -5); var big = PowerWatch.NoAnswer("lost", 5000000000L);
                Check(odd.Cause == "other" && odd.AskMs == 0 && big.AskMs == 999999 && PowerWatch.NotKnown("no-answer").Cause == null && PowerWatch.Parse("watching 359 table").Cause == null && PowerWatch.Parse("watching 359 table").AskMs == null,
                    "power-watch a cause is one of the known words and its time is bounded; the console program's own words carry neither (" + odd.Words + " " + odd.AskMs + "; " + big.AskMs + ")");
                foreach (var (name, ex, stuck, cause) in cases.Where(k => k.stuck == null))
                {
                    var sh = new WatchShell(); var con = new RecoveryConsole(sh, SessionProfile.Prepare, false); var noted = new List<string>(); con.PowerNoted = p => noted.Add(p.Words);
                    sh.Powers.Enqueue(HoldAnswer.Says("watching", 0, "watching 359 table\n"));
                    var thrown = ex; sh.Powers.Enqueue(HoldAnswer.Throws(name, () => thrown));
                    bool a = AskSwitch(con), b = AskSwitch(con), c = AskSwitch(con);
                    Check(!a && !b && !c && !con.PowerOff && sh.Asked == 2 && string.Join(" > ", noted) == "watching 359 table > unknown no-answer " + cause && con.Power.Sentence(DateTime.UtcNow) == notChecked,
                        "power-watch the session, no answer because " + name + ": asked once, not again, never switched off (" + string.Join(" > ", noted) + "; asked " + sh.Asked + ")");
                }
            }

            // ---- through the worker: the window is told, and each change is one diagnostic line ----
            var s = SettingsIn(NewDir("power-watch"), false);
            var keep = WorkerHost.DiagnosticSink;
            try
            {
                foreach (var (name, fault, words, available, text) in new (string, JObj, string, string, string)[]
                {
                    ("says \"unsupported no-line\" (the recorded case)", new JObj { { "status", 0 }, { "answer", "unsupported no-line\n" } }, "unsupported no-line", "no", unavailable),
                    ("says \"unsupported conflict\"", new JObj { { "status", 0 }, { "answer", "unsupported conflict\n" } }, "unsupported conflict", "no", unavailable),
                    ("watches the switch", new JObj { { "status", 0 }, { "answer", "watching 359 table\n" } }, "watching 359 table", "yes", null),
                    ("defers a power-off until a step is done", new JObj { { "status", 0 }, { "answer", "off-deferred 359 table\n" } }, "off-deferred 359 table", "yes", deferred),
                    ("answers with another status", new JObj { { "status", 9 }, { "answer", "watching 359 table\n" } }, "unknown status", "unknown", notChecked),
                    ("is a stand-in on this PC (no switch)", null, "unsupported simulated", "none", null),
                })
                {
                    var c = SmallNoOrig(); var lines = new List<string>();
                    if (fault != null) File.WriteAllText(Path.Combine(c, "faults.json"), Json.Write(new JObj { { "power", fault } }));
                    WorkerHost.DiagnosticSink = l => { lock (lines) lines.Add(l); };
                    bool result = false, asked = false;
                    var evs = WorkerUntilFinished(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", c } }, s, ev =>
                    {
                        if (ev.S("event") == "result") result = true;
                        if (result && !asked && ev.S("event") == "power-watch") { asked = true; return new[] { new JObj { { "cmd", "finish" } } }; }
                        return null;
                    });
                    var res = evs.LastOrDefault(e => e.S("event") == "result"); var fin = evs.LastOrDefault(e => e.S("event") == "finished");
                    var w = evs.Where(e => e.S("event") == "power-watch").ToList(); var first = w.FirstOrDefault(); List<string> diag; lock (lines) diag = lines.Where(l => l.Contains(" power-watch ")).ToList();   // (the worker's timing lines are another fact: TestsPhaseClock.cs)
                    string detail = text == null ? null : HoldText(pw + "tech", "words", words);
                    bool lineOk = diag.Count == w.Count && diag.Count > 0 && Regex.IsMatch(diag[0], "^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]{12}Z power-watch [a-z0-9/-]{3,60} " + Regex.Escape(words) + " available=" + available + "$")
                                  && !diag.Any(l => l.IndexOf(HwidA.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) >= 0 || l.Contains(HwidA) || l.Contains(c) || l.Contains(":\\"));
                    Check(res != null && (res.S("state") == "complete" || res.S("state") == "complete-one-copy") && w.Count == 1 && first.S("words") == words && first.S("available") == available && first.S("text") == text && first.S("detail") == detail
                          && !string.IsNullOrEmpty(first.S("image")) && !evs.Any(e => e.S("event") == "power-off") && !res.B("power_off") && fin != null && fin.B("restarting") && !fin.B("power_off") && lineOk,
                        "power-watch through the worker, a console program that " + name + ": the window is told once (" + words + ", usable " + available + (text == null ? ", nothing to say" : ", with the sentence and the program's words as its detail")
                        + "), nothing is reported as switched off, the restart is asked as usual, and the change is one diagnostic line without the console's identity or a folder"
                        + " (events " + w.Count + ": " + (first?.S("words") ?? "none") + " " + (first?.S("available") ?? "") + "; text " + Short(first?.S("text")) + "; lines " + diag.Count + ": " + Short(diag.FirstOrDefault()) + "; backup " + (res?.S("state") ?? "none") + "; restarting " + (fin != null && fin.B("restarting")) + ")");
                    GoneConsole(c); GoneBackups(s);
                }
            }
            finally { WorkerHost.DiagnosticSink = keep; }
            try
            {
                foreach (var (fails, cause) in new[] { ("accept", "timeout-accept"), ("silence", "timeout-silent"), ("lost", "lost") })
                {
                    var c = SmallNoOrig(); var lines = new List<string>();
                    File.WriteAllText(Path.Combine(c, "faults.json"), Json.Write(new JObj { { "power", new JObj { { "fails", fails } } } }));
                    WorkerHost.DiagnosticSink = l => { lock (lines) lines.Add(l); };
                    bool result = false, asked = false;
                    var evs = WorkerUntilFinished(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", c } }, s, ev =>
                    {
                        if (ev.S("event") == "result") result = true;
                        if (result && !asked && ev.S("event") == "power-watch") { asked = true; return new[] { new JObj { { "cmd", "finish" } } }; }
                        return null;
                    });
                    var w = evs.Where(e => e.S("event") == "power-watch").ToList(); var first = w.FirstOrDefault(); var fin = evs.LastOrDefault(e => e.S("event") == "finished");
                    List<string> diag; lock (lines) diag = lines.Where(l => l.Contains(" power-watch ")).ToList();
                    var words = "unknown no-answer " + cause;
                    bool lineOk = diag.Count == 1 && Regex.IsMatch(diag[0], "^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]{12}Z power-watch [a-z0-9/-]{3,60} " + Regex.Escape(words) + " available=unknown after=[0-9]{1,6}ms$")
                                  && !diag.Any(l => l.Contains(c) || l.Contains(":\\"));
                    Check(w.Count == 1 && first.S("words") == words && first.S("available") == "unknown" && first.S("text") == notChecked && first.S("detail") == HoldText(pw + "tech", "words", words)
                          && !evs.Any(e => e.S("event") == "power-off") && fin != null && !fin.B("power_off") && lineOk,
                        "power-watch through the worker, a status check that gets no answer (" + fails + "): the window is told once (" + words + ", not checked), nothing is switched off, and its one diagnostic line says the cause and how long it took"
                        + " (events " + w.Count + ": " + (first?.S("words") ?? "none") + "; lines " + diag.Count + ": " + Short(diag.FirstOrDefault()) + ")");
                    GoneConsole(c); GoneBackups(s);
                }
            }
            finally { WorkerHost.DiagnosticSink = keep; }
        }
    }
}
