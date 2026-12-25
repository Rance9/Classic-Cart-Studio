// Classic Cart Studio console backup and restore engine tests: one console session on this PC at a time, across programs
// (Engine/WorkerSessions.cs). A worker keeps a record of itself while it runs; a new worker waits for an earlier one that is still running,
// then refuses before it looks at the USB; a cancel or the window's going ends that wait; records of processes that have ended (or whose
// number another process now has) are removed; a worker that ends with a USB call still pending leaves its record with the count.
// The "earlier worker" here is a small program this test starts itself and ends itself. A real request is refused by this process before
// any USB device is listed (WorkerHost.RealOpenRefused), and this group never opens a console. GPL-3.0-or-later.
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        public static void WorkerSessionsGroup()
        {
            const string G = "worker-sessions: ";
            var keepDir = WorkerSessions.Dir; var keepWait = WorkerSessions.WaitMs; var keepPoll = WorkerSessions.PollMs;
            var keepRefused = WorkerHost.RealOpenRefused; var keepSink = WorkerHost.DiagnosticSink;
            var dir = NewDir("worker-sessions"); var diag = new List<string>();
            Process child = null;
            try
            {
                WorkerSessions.Dir = dir; WorkerSessions.WaitMs = 600; WorkerSessions.PollMs = 50;
                WorkerHost.DiagnosticSink = l => { lock (diag) diag.Add(l.Substring(l.IndexOf(' ') + 1)); };
                int self = Process.GetCurrentProcess().Id;
                string Own() => Path.Combine(dir, self.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json");
                Dictionary<string, object> Rec(string p) { try { return Json.Parse(File.ReadAllText(p)); } catch { return null; } }
                bool? recordAtOpen = null;
                WorkerHost.RealOpenRefused = () => { recordAtOpen = File.Exists(Own()); return "no real console is opened in this process"; };

                // ---- this worker's own record
                Check(WorkerSessions.Claim("backup") && File.Exists(Own()), G + "a worker's record is made in the records folder");
                var own = Rec(Own());
                Check(own != null && own.L("pid") == self && own.L("created") == WorkerSessions.Created(self) && own.L("created") != 0 && own.S("op") == "backup" && own.L("io_pending") == 0
                      && own.Keys.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(new[] { "created", "io_pending", "op", "pid" }),
                    G + "the record holds the process number, its start time, the operation's word and the pending count, and nothing else");
                Check(WorkerSessions.Running() == null && File.Exists(Own()), G + "a worker never takes its own record as an earlier one");
                WorkerSessions.Release(3);
                own = Rec(Own());
                Check(own != null && own.L("io_pending") == 3 && own.S("op") == "backup", G + "a worker that ends with USB calls still pending keeps its record, with how many (" + own?.L("io_pending") + ")");
                WorkerSessions.Release(0);
                Check(!File.Exists(Own()), G + "a worker that ends with nothing pending removes its record");
                WorkerSessions.Claim("Some Thing / C:\\folder"); own = Rec(Own());
                Check(own?.S("op") == "other", G + "an operation name that is not a plain word is recorded as \"other\" (" + own?.S("op") + ")");
                WorkerSessions.Release(0);

                // ---- records of processes that have ended, or whose number another process now has
                var ended = Process.Start(new ProcessStartInfo("cmd.exe", "/c exit 0") { UseShellExecute = false, CreateNoWindow = true });
                ended.WaitForExit(); int endedPid = ended.Id; ended.Dispose();
                var endedRec = Path.Combine(dir, endedPid + ".json");
                File.WriteAllText(endedRec, Json.Write(new JObj { { "pid", endedPid }, { "created", 1L }, { "op", "backup" }, { "io_pending", 0 } }));
                // the small program: the system's own ping of this PC, for two minutes at most (it needs no input and no network)
                child = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "PING.EXE"), "-n 120 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
                long childCreated = 0;
                for (int i = 0; i < 40 && childCreated == 0; i++) { childCreated = WorkerSessions.Created(child.Id); if (childCreated == 0) System.Threading.Thread.Sleep(50); }
                var childRec = Path.Combine(dir, child.Id + ".json");
                Check(childCreated != 0 && !child.HasExited, G + "the test's own small program is running (" + child.Id + ")");
                File.WriteAllText(childRec, Json.Write(new JObj { { "pid", child.Id }, { "created", childCreated + 1 }, { "op", "prepare" }, { "io_pending", 0 } }));
                var none = WorkerSessions.Running();
                Check(none == null && !File.Exists(endedRec) && !File.Exists(childRec),
                    G + "a record of a process that has ended, and one whose number another process now has (another start time), are both removed and not taken as running");
                Check(childCreated != 0 && WorkerSessions.Alive(child.Id, childCreated) && !WorkerSessions.Alive(child.Id, childCreated + 1) && !WorkerSessions.Alive(endedPid, 0),
                    G + "a running process is alive only with its own start time; an ended one is not alive");

                // ---- an earlier worker still running (this test's own small program, with its record)
                File.WriteAllText(childRec, Json.Write(new JObj { { "pid", child.Id }, { "created", childCreated }, { "op", "prepare" }, { "io_pending", 2 } }));
                var e = WorkerSessions.Running();
                Check(e != null && e.Pid == child.Id && e.Op == "prepare" && e.IoPending == 2, G + "an earlier worker that is still running is found, with its operation and pending count");
                var sw = Stopwatch.StartNew(); var w = WorkerSessions.AwaitOthers(null); long waited = sw.ElapsedMilliseconds;
                Check(w != null && w.Pid == child.Id && waited >= 550 && waited < 5000, G + "a new worker waits its full time for the earlier one, then says it is still running (" + waited + " ms)");
                sw.Restart(); w = WorkerSessions.AwaitOthers(() => true); waited = sw.ElapsedMilliseconds;
                Check(w != null && waited < 300, G + "a cancel ends that wait at once (" + waited + " ms)");

                // the worker itself: a real request while the earlier one runs is refused before anything on the USB is looked at
                lock (diag) diag.Clear();
                var evs = SessionsWorker(new JObj { { "cmd", "backup" }, { "console", "real" } }, null, 0);
                var res = evs.FirstOrDefault(x => x.S("event") == "result"); var ex = evs.FirstOrDefault(x => x.S("event") == "exiting");
                Check(res != null && res.S("state") == "previous-running" && res.S("code") == "previous-running" && res.S("operation") == "backup" && res.S("problem") == Txt("workbench.worker_sessions.earlier_running")
                      && res.S("detail") == global::CcsBackup.L10n.Msg.T("workbench.worker_sessions.earlier_detail", "op", "prepare", "pid", child.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), "pending", "2")
                      && ex != null && ex.L("code") == 4 && ex.L("io_pending") == 0,
                    G + "the worker with a real request while an earlier worker runs: refused as previous-running with the earlier one's operation, number and pending count, and ends (" + res?.S("state") + ", exit " + ex?.L("code") + ")");
                Check(!evs.Any(x => x.S("event") == "progress" || x.S("event") == "usb-wait" || x.S("event") == "stage") && !File.Exists(Own()) && recordAtOpen == null,
                    G + "nothing was looked at on the USB and the refused worker made no record of its own (" + string.Join(", ", evs.Select(x => x.S("event"))) + ")");
                string D(string start) { lock (diag) return diag.LastOrDefault(l => l.StartsWith(start, StringComparison.Ordinal)); }
                Check(D("op backup waited") == "op backup waited for an earlier worker: still running (pending=2)" && D("op backup end") != null && D("op backup end").StartsWith("op backup end code=4 io_pending=0", StringComparison.Ordinal),
                    G + "its diagnostic output says it waited and ended, with the pending count only (" + D("op backup waited") + "; " + D("op backup end") + ")");

                // a cancel while it waits, and the window's going while it waits, end the wait at once
                WorkerSessions.WaitMs = 20000;
                sw.Restart(); evs = SessionsWorker(new JObj { { "cmd", "backup" }, { "console", "real" } }, new JObj { { "cmd", "cancel" } }, 300); waited = sw.ElapsedMilliseconds;
                res = evs.FirstOrDefault(x => x.S("event") == "result");
                Check(res != null && res.S("state") == "canceled" && res.S("code") == "previous-running" && res.S("problem") == Txt("workbench.worker_sessions.canceled_waiting") && waited < 5000,
                    G + "one cancel while the worker waits for the earlier one ends the wait and says so (" + res?.S("state") + ", " + waited + " ms)");
                sw.Restart(); evs = SessionsWorker(new JObj { { "cmd", "backup" }, { "console", "real" } }, null, 300, endInput: true); waited = sw.ElapsedMilliseconds;
                res = evs.FirstOrDefault(x => x.S("event") == "result");
                Check(res != null && res.S("state") == "canceled" && waited < 5000 && evs.Any(x => x.S("event") == "exiting"),
                    G + "the window's going (its connection closed) while the worker waits ends the wait the same way, and the worker ends (" + res?.S("state") + ", " + waited + " ms)");
                WorkerSessions.WaitMs = 600;

                // ---- the earlier worker ends (this test ends its own program): the next worker goes on, with its own record while it runs
                try { child.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                child.WaitForExit(10000);
                Check(child.HasExited && WorkerSessions.Running() == null && !File.Exists(childRec), G + "once the earlier worker's process has ended, its record is removed and nothing is running");
                recordAtOpen = null;
                evs = SessionsWorker(new JObj { { "cmd", "backup" }, { "console", "real" } }, null, 0);
                res = evs.FirstOrDefault(x => x.S("event") == "result");
                Check(res != null && res.S("state") == "refused" && res.S("problem") == "no real console is opened in this process" && recordAtOpen == true && !File.Exists(Own()),
                    G + "with nothing earlier running, the worker goes on to open the console (refused here, before the USB), holds its record while it runs and removes it when it ends ("
                    + res?.S("state") + ", record when it opened the console " + recordAtOpen + ")");
                // a simulated request does not use the records at all
                evs = SessionsWorker(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", Path.Combine(dir, "no-such-console") } }, null, 0);
                Check(!Directory.GetFiles(dir, "*.json").Any(), G + "a simulated request leaves no record");
            }
            finally
            {
                try { if (child != null && !child.HasExited) { child.Kill(); child.WaitForExit(10000); } } catch { }
                child?.Dispose();
                WorkerSessions.Dir = keepDir; WorkerSessions.WaitMs = keepWait; WorkerSessions.PollMs = keepPoll;
                WorkerHost.RealOpenRefused = keepRefused; WorkerHost.DiagnosticSink = keepSink;
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        /// <summary>the worker in this process with one request; after afterMs, the second line (when given) is sent, or the window's
        /// connection is closed (endInput); all its events until it ends</summary>
        static List<Dictionary<string, object>> SessionsWorker(JObj request, JObj then, int afterMs, bool endInput = false, Action<Dictionary<string, object>> onEvent = null)
        {
            var input = new QueueStream(); var output = new QueueStream(); var enc = new UTF8Encoding(false);
            var s = SettingsIn(NewDir("worker-sessions-settings"), false);
            var th = new System.Threading.Thread(() => { try { WorkerHost.RunOn(input, output, "tests", "CcsBackup.Tests", "test", s.Path); } finally { output.End(); } }) { IsBackground = true }; th.Start();
            void Line(JObj j) { var b = enc.GetBytes(WorkerHost.RequestLine(j) + "\n"); input.Write(b, 0, b.Length); }
            Line(request);
            if (then != null || endInput)
                new System.Threading.Thread(() => { System.Threading.Thread.Sleep(afterMs); if (then != null) Line(then); if (endInput) input.End(); }) { IsBackground = true }.Start();
            var evs = new List<Dictionary<string, object>>(); string line; var rd = new StreamReader(output, enc);
            while ((line = rd.ReadLine()) != null)
            {
                Dictionary<string, object> ev; try { ev = Json.Parse(line); } catch (FormatException) { continue; }
                evs.Add(ev); onEvent?.Invoke(ev);
                if (ev.S("event") == "result" && !endInput && then == null) Line(new JObj { { "cmd", "quit" } });
            }
            if (!endInput) input.End();
            th.Join(60000);
            return evs;
        }
    }
}
