// Classic Cart Studio console backup and restore engine tests: the automatic part of opening a session when a console program is found
// running (RecoverySessions.AwaitEntry, StageClock): first-time setup's hand-over from the backup program to the preparation program in
// RAM, with slow genuine progress, a transfer that stops moving, a cancel during it, the overall deadline, an identify that never
// answers, a USB call that does not return inside the transfer and in a look at the USB, and the old program still answering after the
// hand-over; a cancel or a limit at the boundary between two steps and while a step waits for the right to send (nothing of the next
// step is sent), and a step whose answer does not come, is lost, empty or not the console program's own (its outcome is not known:
// no restart, no second start, nothing more that changes the console), against the console program's own refusals (the one restart
// request, as before, only for exactly one of its answers and only while nothing says to stop: a cancel or a limit as the refusal
// arrives, or while the restart request waits for the right to send, sends nothing; an answer with anything added, left out or
// contradicting it is not known). Limits are made short here and put back. GPL-3.0-or-later. Only the simulated FEL device and USB list (CcsConsole.Tests)
// and a stand-in console link: no USB device of this PC is listed or opened, and OpenReal is never called.
using CcsBackup.Device;
using CcsBackup.Library;
using CcsConsole.Tests;
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        /// <summary>a console program's link that can be slow, stop moving, or never answer until it is ended from outside (as the
        /// clovershell link ends a command): identify, the hand-over's two files (read from the request's input, checked by SHA-256 as
        /// the console does), the start, and finish. A command is sent (and recorded, with whether it was given a way to be ended from
        /// outside and whether it is kept) only when its admission check gives no reason at the moment it would be sent; one named by
        /// HoldSend waits for the right to send until SendAllowed is set, asking that check meanwhile, as the clovershell link does
        /// while another write holds its lock. Hooks: after identify's answer, after the image's answer, as the start is sent; the image
        /// silent past its limit; the start's answer silent, lost, empty, or given (StartAnswer, StartStatus)</summary>
        sealed class StallShell : IStoppableShell
        {
            public string Image, Hwid, Board = "dp-shvc", Region = "USA";
            public bool BlockIdentify, StuckInImage; public long BlockImageAt = -1; public int ChunkBytes = 4096, ChunkDelayMs;
            public Action OnHandoff, AfterIdentify, AfterImage, OnStartSent; public readonly ManualResetEventSlim Blocking = new ManualResetEventSlim(false);
            public bool TransferTimeout, StartTimeout, StartLost, StartEmpty; public string StartAnswer, ImageAnswer, LoaderAnswer; public int StartStatus, ImageStatus, LoaderStatus;
            public string HoldSend; public readonly ManualResetEventSlim SendHeld = new ManualResetEventSlim(false), SendAllowed = new ManualResetEventSlim(false);
            public readonly List<(string command, bool stoppable, bool kept)> Commands = new List<(string, bool, bool)>();
            public string Kind => "stand-in"; public bool IsOnline => true;
            public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs) => Execute(command, stdin, stdout, stderr, timeoutMs, null, null, false);
            public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs, Func<string> stop) => Execute(command, stdin, stdout, stderr, timeoutMs, stop, stop, false);
            public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs, Func<string> stop, Func<string> admit, bool keep)
            {
                if (keep) stop = null;
                if (HoldSend != null && command.StartsWith(RecoveryConsole.Helper + " " + HoldSend, StringComparison.Ordinal))
                {
                    SendHeld.Set(); var w = Stopwatch.StartNew();
                    while (!SendAllowed.Wait(5)) { var why0 = admit?.Invoke(); if (why0 != null) throw new ShellStoppedException(why0, "not sent (" + why0 + ")", false); if (w.ElapsedMilliseconds > 20000) throw new IOException("the stand-in held the send 20 s"); }
                }
                var why1 = admit?.Invoke(); if (why1 != null) throw new ShellStoppedException(why1, "not sent (" + why1 + ")", false);
                lock (Commands) Commands.Add((command, stop != null, keep));
                void Say(string t) { var b = Encoding.UTF8.GetBytes(t); stdout.Write(b, 0, b.Length); }
                // a request that does not answer until it is ended from outside (never longer than 20 s here)
                void Block()
                {
                    Blocking.Set(); var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 20000) { var why = stop?.Invoke(); if (why != null) throw new ShellStoppedException(why, "stopped (" + why + ")"); Thread.Sleep(5); }
                    throw new IOException("the stand-in waited 20 s");
                }
                var h = RecoveryConsole.Helper + " ";
                if (command == h + "identify")
                {
                    if (BlockIdentify) Block();
                    try { Say("ccsbr=1\nimage=" + Image + "\nprofile=" + (Image == RecoveryImages.IdOf(ImageKind.Prepare).id ? "prepare" : "backup") + "\nhwid=" + Hwid + "\nboard=" + Board + "\nregion=" + Region + "\nend=1\n"); return 0; }
                    finally { AfterIdentify?.Invoke(); }
                }
                if (command.StartsWith(h + "hstage ", StringComparison.Ordinal))
                {
                    bool image = command.StartsWith(h + "hstage image ", StringComparison.Ordinal);
                    if (image && TransferTimeout) throw new ShellTimeoutException("the command was silent for longer than its limit (made up)");
                    var got = new MemoryStream(); var buf = new byte[ChunkBytes]; int n;
                    while ((n = stdin.Read(buf, 0, buf.Length)) > 0)
                    {
                        got.Write(buf, 0, n);
                        if (image && BlockImageAt >= 0 && got.Length >= BlockImageAt)
                        {
                            if (StuckInImage) throw new ShellLostException("the link was lost (made up)", new TransportStuckException("write"));
                            Block();
                        }
                        if (ChunkDelayMs > 0) Thread.Sleep(ChunkDelayMs);
                        // as the clovershell link does while it sends a request's input: asked between pieces whether to end it
                        var whyNot = stop?.Invoke(); if (whyNot != null) throw new ShellStoppedException(whyNot, "stopped (" + whyNot + ")");
                    }
                    var sha = string.Concat(SHA256.Create().ComputeHash(got.ToArray()).Select(b => b.ToString("x2")));
                    if (image && ImageAnswer != null) { Say(ImageAnswer + "\n"); AfterImage?.Invoke(); return ImageStatus; }
                    if (!image && LoaderAnswer != null) { Say(LoaderAnswer + "\n"); return LoaderStatus; }
                    Say("result hstage ok " + sha + " " + got.Length + "\n"); if (image) AfterImage?.Invoke(); return 0;
                }
                if (command.StartsWith(h + "handoff ", StringComparison.Ordinal))
                {
                    OnStartSent?.Invoke();
                    if (StartTimeout) throw new ShellTimeoutException("the command was silent for longer than its limit (made up)");
                    if (StartLost) throw new ShellLostException("the console's USB connection ended (made up)");
                    if (StartEmpty) return 0;
                    if (StartAnswer != null) { Say(StartAnswer + "\n"); return StartStatus; }
                    Say("result handoff ok\n"); OnHandoff?.Invoke(); return 0;
                }
                if (command == h + "finish") { Say("restarting\n"); return 0; }
                return 127;
            }
            public void Disconnect() { }
            public void Dispose() { }
            public int Count(string verb) { lock (Commands) return Commands.Count(c => c.command.StartsWith(RecoveryConsole.Helper + " " + verb, StringComparison.Ordinal)); }
        }

        public static void EntryStall()
        {
            const string G = "entry-stall: ";
            string Tb(string key, params object[] a) => global::CcsBackup.L10n.Msg.T(key, a);
            var backupId = RecoveryImages.IdOf(ImageKind.Backup).id; var prepareId = RecoveryImages.IdOf(ImageKind.Prepare).id;
            const string Hw = "11111111 22222222 33333333 44444444";
            var key = ConsoleNameBook.KeyOf(Hw);
            var rnd = new Random(11); var image = new byte[256 * 1024]; rnd.NextBytes(image); var loader = new byte[20 * 1024]; rnd.NextBytes(loader);
            var imageSha = string.Concat(SHA256.Create().ComputeHash(image).Select(b => b.ToString("x2")));
            Func<(byte[], string, byte[])> inputs = () => (image, imageSha, loader);
            // a pattern for a technical detail whose numbers vary: the text with its stage, and any numbers and step names
            Regex Pattern(string key0, string stage) => new Regex("^" + Regex.Escape(Tb(key0, "stage", stage, "quiet", "\u0001", "elapsed", "\u0002", "last", "\u0003"))
                .Replace("\u0001", "[0-9]+").Replace("\u0002", "[0-9]+").Replace("\u0003", "[a-z-]+") + "$");

            int keepDeadline = StageClock.DeadlineMs, kc = StageClock.ConnectMs, ki = StageClock.IdentifyMs, ks = StageClock.StagingMs, kst = StageClock.StartMs, kr = StageClock.RecognizeMs, kl = RecoverySessions.LookMs;
            void Limits(int stall, int deadline) { StageClock.ConnectMs = StageClock.IdentifyMs = StageClock.StagingMs = StageClock.StartMs = StageClock.RecognizeMs = stall; StageClock.DeadlineMs = deadline; }
            try
            {
                (RecoveryConsole con, Exception ex, List<string> modes, List<StageClock.Report> reports, StallShell shell, SimulatedFelDevice dev, long ms) Run(
                    Action<SimulatedFelDevice, SimulatedBus, StallShell> setup, Func<bool> cancelled = null, int waitMs = 20000, bool withHandoff = true)
                {
                    var dev = new SimulatedFelDevice { ShellMode = true }; var bus = new SimulatedBus { Device = dev };
                    var shell = new StallShell { Image = backupId, Hwid = Hw };
                    setup?.Invoke(dev, bus, shell);
                    var modes = new List<string>(); var reports = new List<StageClock.Report>(); var sw = Stopwatch.StartNew();
                    try
                    {
                        var con = RecoverySessions.AwaitEntry(ImageKind.Prepare, prepareId, key, "snes-classic-edition", bus, () => dev,
                            () => new RecoveryConsole(shell, SessionProfile.Backup, false), null, (m, t, d) => modes.Add(m), cancelled, waitMs, 50, 100,
                            handoff: withHandoff ? inputs : null, stages: r => { lock (reports) reports.Add(r); });
                        return (con, null, modes, reports, shell, dev, sw.ElapsedMilliseconds);
                    }
                    catch (Exception e) { return (null, e, modes, reports, shell, dev, sw.ElapsedMilliseconds); }
                }
                string Steps(List<StageClock.Report> r) { lock (r) return string.Join(" ", r.Where(x => x.State != "progress").Select(x => x.Stage + ":" + x.State)); }
                // after the hand-over, the backup program's link goes for a few looks and the preparation program's link comes
                Action<SimulatedFelDevice, SimulatedBus, StallShell> Healthy(int gapLooks) => (d, b, s) =>
                {
                    int at = -1;
                    s.OnHandoff = () => { at = b.Looks; };
                    b.OnLook = n => { if (at >= 0 && n == at + 1) b.Device = null; if (at >= 0 && n == at + 1 + gapLooks) { s.Image = prepareId; b.Device = d; } };
                };

                // ---- slow genuine progress: every limit is short, the transfer is slow but moves; the hand-over completes
                Limits(400, 30000);
                {
                    var x = Run((d, b, s) => { Healthy(10)(d, b, s); s.ChunkDelayMs = 30; });   // 64 pieces of the image, 30 ms each: about 2 s
                    var prog = x.reports.Where(r => r.Stage == "stage-image" && r.State == "progress").ToList();
                    Check(x.con != null && x.ex == null && x.modes.Last() == "running" && x.shell.Count("hstage loader") == 1 && x.shell.Count("hstage image") == 1 && x.shell.Count("handoff") == 1
                          && x.shell.Count("finish") == 0 && x.dev.Downloads.Count == 0 && x.dev.Executed.Count == 0,
                        G + "a slow transfer that keeps moving completes the hand-over: each step once, no restart asked, nothing sent over FEL (" + string.Join(" ", x.modes) + "; " + x.ms + " ms; " + x.ex?.Message + ")");
                    Check(Steps(x.reports) == "connect:begin connect:done identify:begin identify:done stage-loader:begin stage-loader:done stage-image:begin stage-image:done start:begin start:done reconnect:begin reconnect:done recognize:begin recognize:done",
                        G + "each automatic stage begins and completes in order, and the clock stops when the session is ready (" + Steps(x.reports) + ")");
                    Check(prog.Count >= 2 && prog.Last().Done == image.Length && prog.Last().Total == image.Length && prog.Zip(prog.Skip(1), (a, c) => c.Done >= a.Done).All(v => v),
                        G + "the image's progress is reported in bytes that moved, at most about once a second and when it completes (" + prog.Count + " reports, last " + prog.LastOrDefault()?.Done + " of " + image.Length + ")");
                    Check(x.reports.All(r => r.Stage != null && Regex.IsMatch(r.Stage, "^[a-z-]+$")) && x.ms > 2 * 400,
                        G + "the reports name stages and amounts only, and the whole transfer took longer than one stall limit without stopping (" + x.ms + " ms)");
                    Check(x.shell.Commands.Where(c => c.command.Contains(" identify") || c.command.Contains(" hstage ")).All(c => c.stoppable)
                          && x.shell.Commands.Where(c => c.command.Contains(" handoff ")).All(c => !c.stoppable && c.kept),
                        G + "only the reads and the transfer into RAM can be ended from outside; the start is kept: never interrupted, also not when it is silent");
                }

                // ---- a transfer that stops moving: stopped at its stage after its stall limit, nothing more asked of the console
                Limits(400, 30000);
                {
                    var x = Run((d, b, s) => s.BlockImageAt = 64 * 1024);
                    var rex = x.ex as ConsoleRefusedException;
                    Check(rex != null && rex.Code == "stalled" && rex.Stage == "stage-image" && rex.Message == Tb("workbench.sessions.transition_stalled", "stage", "stage-image")
                          && Pattern("workbench.sessions.transition_stalled_detail", "stage-image").IsMatch(rex.Detail ?? ""),
                        G + "a transfer that stops moving ends as stalled at its stage, with what was waited for and how long (" + rex?.Code + "/" + rex?.Stage + "; " + rex?.Detail + ")");
                    Check(x.shell.Count("handoff") == 0 && x.shell.Count("finish") == 0 && x.ms < 400 + 3000 && Steps(x.reports).EndsWith("stage-image:begin stage-image:timeout"),
                        G + "after it nothing was started and nothing more was asked (no restart, no second transfer), within the limit (" + x.ms + " ms; " + Steps(x.reports) + ")");
                }

                // ---- one cancel while the transfer is stopped: the wait itself ends at once
                Limits(60000, 300000);
                {
                    bool cancel = false; StallShell sh = null; long canceledAt = -1; var sw = Stopwatch.StartNew();
                    var waiter = new Thread(() => { while (sh == null) Thread.Sleep(5); if (sh.Blocking.Wait(20000)) { Thread.Sleep(150); canceledAt = sw.ElapsedMilliseconds; cancel = true; } }) { IsBackground = true };
                    waiter.Start();
                    var x = Run((d, b, s) => { s.BlockImageAt = 64 * 1024; sh = s; }, () => cancel);
                    long after = sw.ElapsedMilliseconds - canceledAt;
                    Check(x.ex is OperationCanceledException && !(x.ex is RecoverySessions.EntryHeldCanceledException) && canceledAt >= 0 && after < 1000
                          && x.shell.Count("handoff") == 0 && x.shell.Count("finish") == 0 && Steps(x.reports).EndsWith("stage-image:cancel"),
                        G + "one cancel during a transfer that stopped moving ends the wait at once (" + after + " ms after it), as a cancel, with nothing more asked of the console ("
                        + x.ex?.GetType().Name + "; " + Steps(x.reports) + ")");
                }

                // ---- the overall deadline: genuine progress throughout, but the whole transition is bounded
                Limits(400, 1200);
                {
                    var x = Run((d, b, s) => s.ChunkDelayMs = 40);   // about 2.6 s for the image alone
                    var rex = x.ex as ConsoleRefusedException;
                    Check(rex != null && rex.Code == "stalled" && rex.Stage == "stage-image" && Pattern("workbench.sessions.transition_deadline_detail", "stage-image").IsMatch(rex.Detail ?? "")
                          && x.shell.Count("handoff") == 0 && x.ms < 1200 + 2000,
                        G + "progress that never stops is still bounded by the overall deadline, said as that (" + rex?.Detail + "; " + x.ms + " ms)");
                }

                // ---- an identify that never answers (the first request to the program found)
                Limits(400, 30000);
                {
                    var x = Run((d, b, s) => s.BlockIdentify = true);
                    var rex = x.ex as ConsoleRefusedException;
                    Check(rex != null && rex.Code == "stalled" && rex.Stage == "identify" && x.shell.Count("hstage") == 0 && x.shell.Count("finish") == 0 && x.ms < 400 + 3000,
                        G + "an identify that never answers ends as stalled at identify; no transfer, no restart asked (" + rex?.Stage + "; " + x.ms + " ms)");
                }

                // ---- a USB call that does not return inside the transfer
                Limits(400, 30000);
                {
                    var x = Run((d, b, s) => { s.BlockImageAt = 16 * 1024; s.StuckInImage = true; });
                    var rex = x.ex as ConsoleRefusedException;
                    Check(rex != null && rex.Code == "usb-stuck" && rex.Stage == "stage-image" && rex.Message == Tb("workbench.sessions.transition_usb_stuck")
                          && rex.Detail == Tb("workbench.sessions.transition_usb_stuck_detail", "stage", "stage-image", "call", "write") && x.shell.Count("finish") == 0 && x.shell.Count("handoff") == 0,
                        G + "a USB write that does not return during the transfer ends the wait as usb-stuck, naming the stage and the call; nothing more asked (" + rex?.Code + "; " + rex?.Detail + ")");
                }

                // ---- a look at the USB that does not return
                Limits(400, 30000);
                {
                    var keepLook = RecoverySessions.LookMs; RecoverySessions.LookMs = 300;
                    var release = new ManualResetEventSlim(false); int before = UsbCalls.Outstanding;
                    try
                    {
                        var x = Run((d, b, s) => b.OnLook = n => { if (n == 1) release.Wait(20000); });
                        var rex = x.ex as ConsoleRefusedException;
                        Check(rex != null && rex.Code == "usb-stuck" && rex.Detail == Tb("workbench.sessions.transition_usb_stuck_detail", "stage", "look", "call", "look") && x.ms < 300 + 3000
                              && UsbCalls.Outstanding == before + 1 && UsbCalls.Stuck == "look",
                            G + "a look at the USB that does not return ends the wait within its bound, and the call is counted as still pending (" + rex?.Detail + "; " + x.ms + " ms)");
                        release.Set();
                        Check(UsbCalls.Drain(3000) || UsbCalls.Outstanding == before, G + "once Windows returns the look, nothing is pending");
                    }
                    finally { release.Set(); RecoverySessions.LookMs = keepLook; UsbCalls.MarkStuck(null); }
                }

                // ---- the old program still answering after the hand-over (a stale link): bounded by the deadline, nothing asked again
                Limits(400, 2500);
                {
                    var x = Run((d, b, s) => { });   // after the start the backup program's link stays and still says it is the backup program
                    var rex = x.ex as ConsoleRefusedException;
                    Check(rex != null && rex.Code == "stalled" && rex.Stage == "reconnect" && Pattern("workbench.sessions.transition_deadline_detail", "reconnect").IsMatch(rex.Detail ?? "")
                          && x.shell.Count("handoff") == 1 && x.shell.Count("hstage image") == 1 && x.shell.Count("finish") == 0 && x.modes.Contains("handoff") && x.ms < 2500 + 3000,
                        G + "the old program's link still answering after the start: the wait stays at reconnect, asks for no second start or restart, and ends at the deadline ("
                        + rex?.Stage + "; " + string.Join(" ", x.modes) + "; " + x.ms + " ms)");
                }

                // ---- the boundary between two steps and the wait for the right to send: a cancel, the person's window gone or a limit
                // reached there is honored before anything of the next step is sent (each line SEQ: case | outcome | the commands the
                // console got, in order | what was said)
                string Seq(StallShell sh) { lock (sh.Commands) return string.Join(" ", sh.Commands.Select(c => c.command.Substring(RecoveryConsole.Helper.Length + 1).Split(' ')[0])); }
                string Outcome((RecoveryConsole con, Exception ex, List<string> modes, List<StageClock.Report> reports, StallShell shell, SimulatedFelDevice dev, long ms) x)
                    => x.ex == null ? (x.con != null ? "connected" : "fel") : x.ex is ConsoleRefusedException r0 ? r0.Code + "@" + r0.Stage : x.ex.GetType().Name;
                void Show(string name, (RecoveryConsole con, Exception ex, List<string> modes, List<StageClock.Report> reports, StallShell shell, SimulatedFelDevice dev, long ms) x)
                    => Console.WriteLine("SEQ " + name + " | " + Outcome(x) + " | " + Seq(x.shell) + " | " + string.Join(" ", x.modes) + " | " + x.ms + " ms");
                // the console takes the start even though its answer is lost: the backup program's link goes and the preparation program's comes
                Action<SimulatedFelDevice, SimulatedBus, StallShell> TakenAnyway(int gapLooks) => (d, b, s) =>
                {
                    int at = -1;
                    s.OnStartSent = () => { at = b.Looks; };
                    b.OnLook = n => { if (at >= 0 && n == at + 1) b.Device = null; if (at >= 0 && n == at + 1 + gapLooks) { s.Image = prepareId; b.Device = d; } };
                };

                Limits(2000, 30000);
                {
                    var x = Run(Healthy(1), null, 5000); Show("normal", x);
                    Check(x.con != null && x.ex == null && Seq(x.shell) == "identify hstage hstage handoff identify" && x.shell.Count("handoff") == 1 && x.shell.Count("finish") == 0,
                        G + "a normal hand-over: each step once, the start once, then the preparation program identified on the same console (" + Seq(x.shell) + ")");
                }
                Limits(2000, 30000);
                {
                    var x = Run((d, b, s) => { s.BlockImageAt = 4096; s.StuckInImage = true; }, null, 1120); Show("transport-stuck-control", x);
                    Check(x.ex is ConsoleRefusedException r && r.Code == "usb-stuck" && Seq(x.shell) == "identify hstage hstage",
                        G + "a USB call that does not return during the image still ends at the image, nothing more sent (" + Seq(x.shell) + ")");
                }
                Limits(2000, 30000);
                {
                    bool stop = false;
                    var x = Run((d, b, s) => s.AfterIdentify = () => stop = true, () => stop, 1120); Show("stop-after-identity", x);
                    Check(x.ex is OperationCanceledException && Seq(x.shell) == "identify" && Steps(x.reports).EndsWith("identify:cancel"),
                        G + "a cancel as the identity arrives ends at identify: the loader is never sent (" + Seq(x.shell) + "; " + Steps(x.reports) + ")");
                }
                Limits(2000, 30000);
                {
                    bool stop = false;
                    var x = Run((d, b, s) => s.AfterImage = () => stop = true, () => stop, 1120); Show("stop-after-image", x);
                    Check(x.ex is OperationCanceledException && Seq(x.shell) == "identify hstage hstage" && x.shell.Count("handoff") == 0 && x.shell.Count("finish") == 0 && Steps(x.reports).EndsWith("stage-image:cancel"),
                        G + "a cancel as the image's answer arrives ends at the second hstage: the start is never sent (" + Seq(x.shell) + "; " + Steps(x.reports) + ")");
                }
                Limits(2000, 400);
                {
                    var x = Run((d, b, s) => s.AfterImage = () => Thread.Sleep(560), null, 1120); Show("over-after-image", x);
                    var r = x.ex as ConsoleRefusedException;
                    Check(r != null && r.Code == "stalled" && r.Stage == "stage-image" && Pattern("workbench.sessions.transition_deadline_detail", "stage-image").IsMatch(r.Detail ?? "")
                          && Seq(x.shell) == "identify hstage hstage" && x.shell.Count("finish") == 0,
                        G + "the overall limit crossed during the image's answer ends at the second hstage, said at the stage it was reached in: the start is never sent (" + Seq(x.shell) + "; " + r?.Stage + ")");
                }
                Limits(2000, 30000);
                {
                    StallShell sh = null; bool stop = false; long at = -1; var sw = Stopwatch.StartNew();
                    var t = new Thread(() => { while (sh == null) Thread.Sleep(2); if (sh.SendHeld.Wait(10000)) { Thread.Sleep(100); at = sw.ElapsedMilliseconds; stop = true; } }) { IsBackground = true }; t.Start();
                    var x = Run((d, b, s) => { s.HoldSend = "handoff"; sh = s; }, () => stop, 5000); Show("stop-while-waiting-to-send-start", x);
                    long after = sw.ElapsedMilliseconds - at;
                    Check(x.ex is OperationCanceledException && Seq(x.shell) == "identify hstage hstage" && x.shell.Count("handoff") == 0 && at >= 0 && after < 500,
                        G + "a cancel while the start waits for the right to send: the start is never sent, at once (" + after + " ms; " + Seq(x.shell) + ")");
                }
                Limits(2000, 30000);
                {
                    StallShell sh = null; bool stop = false;
                    var t = new Thread(() => { while (sh == null) Thread.Sleep(2); if (sh.SendHeld.Wait(10000)) { Thread.Sleep(100); stop = true; } }) { IsBackground = true }; t.Start();
                    var x = Run((d, b, s) => { s.HoldSend = "hstage image"; sh = s; }, () => stop, 5000); Show("stop-while-waiting-to-send-image", x);
                    Check(x.ex is OperationCanceledException && Seq(x.shell) == "identify hstage" && x.shell.Count("finish") == 0,
                        G + "a cancel while the image waits for the right to send: the image is never sent (" + Seq(x.shell) + ")");
                }
                Limits(2000, 600);
                {
                    StallShell sh = null;
                    var t = new Thread(() => { while (sh == null) Thread.Sleep(2); if (sh.SendHeld.Wait(10000)) { Thread.Sleep(900); sh.SendAllowed.Set(); } }) { IsBackground = true }; t.Start();
                    var x = Run((d, b, s) => { s.HoldSend = "handoff"; sh = s; }, null, 5000); Show("over-while-waiting-to-send-start", x);
                    var r = x.ex as ConsoleRefusedException;
                    Check(r != null && r.Code == "stalled" && r.Stage == "stage-image" && Pattern("workbench.sessions.transition_deadline_detail", "stage-image").IsMatch(r.Detail ?? "")
                          && Seq(x.shell) == "identify hstage hstage" && x.shell.Count("handoff") == 0,
                        G + "the overall limit reached while the start waits for the right to send: the start is never sent once the right comes, and the stop is said at the image, not as an unanswered start ("
                        + Seq(x.shell) + "; " + r?.Code + "@" + r?.Stage + ")");
                }

                // ---- a step whose answer does not come, is lost, empty or not one the console program gives: its outcome is not known.
                // No restart request, no second start, no other file; only identify after an unknown start
                foreach (var probe in new[] { "timeout-image", "timeout-start", "lost-start", "empty-start", "unexpected-start", "wrong-status-start", "odd-image" })
                {
                    Limits(2000, 30000);
                    var x = Run((d, b, s) =>
                    {
                        s.TransferTimeout = probe == "timeout-image"; s.StartTimeout = probe == "timeout-start"; s.StartLost = probe == "lost-start"; s.StartEmpty = probe == "empty-start";
                        if (probe == "unexpected-start") { s.StartAnswer = "result handoff maybe"; s.StartStatus = 0; }
                        if (probe == "wrong-status-start") { s.StartAnswer = "result handoff refused not-loaded"; s.StartStatus = 0; }   // a refusal's words with another status: not the program's own
                        if (probe == "odd-image") { s.ImageAnswer = "result hstage refused received-mismatch"; s.ImageStatus = 1; }
                    }, null, 1500);
                    Show(probe, x);
                    var r = x.ex as ConsoleRefusedException; bool atImage = probe.EndsWith("-image");
                    Check(r != null && r.Code == "handoff-unknown" && r.Stage == (atImage ? "stage-image" : "start") && r.Message == Tb("workbench.sessions.handoff_unknown", "step", atImage ? "image" : "start")
                          && (r.Detail ?? "").StartsWith(Tb("workbench.sessions.handoff_unknown_last", "last", atImage ? "loader" : "image") + " " + Tb("workbench.sessions.handoff_unknown_open", "step", atImage ? "image" : "start"), StringComparison.Ordinal)
                          && Seq(x.shell) == (atImage ? "identify hstage hstage" : "identify hstage hstage handoff") && x.shell.Count("finish") == 0 && !x.modes.Contains("handoff-failed") && !x.modes.Contains("restarting"),
                        G + probe + ": the outcome is not known, said with what was confirmed last and what is not known; no restart request and nothing more that changes the console ("
                        + Seq(x.shell) + "; " + r?.Code + "@" + r?.Stage + "; " + string.Join(" ", x.modes) + ")");
                }
                Limits(2000, 30000);
                {
                    // after a lost start the backup program's link goes and comes back still as the backup program: looked at (identify) only
                    var x = Run((d, b, s) => { s.StartLost = true; int at = -1; s.OnStartSent = () => at = b.Looks; b.OnLook = n => { if (at >= 0 && n == at + 1) b.Device = null; if (at >= 0 && n == at + 4) b.Device = d; }; }, null, 2500);
                    Show("lost-start-old-program-again", x);
                    var r = x.ex as ConsoleRefusedException;
                    Check(r != null && r.Code == "handoff-unknown" && Seq(x.shell) == "identify hstage hstage handoff identify" && x.shell.Count("finish") == 0 && (r.Detail ?? "").Contains(Tb("workbench.sessions.handoff_unknown_seen", "seen", "backup")),
                        G + "after an unknown start, the backup program answering again is only identified and said; it is not taken as a refusal, nothing is sent again (" + Seq(x.shell) + ")");
                }
                Limits(2000, 30000);
                {
                    var x = Run((d, b, s) => { TakenAnyway(2)(d, b, s); s.StartLost = true; }, null, 5000); Show("lost-start-taken", x);
                    Check(x.con != null && x.ex == null && Seq(x.shell) == "identify hstage hstage handoff identify" && x.shell.Count("handoff") == 1 && x.shell.Count("finish") == 0,
                        G + "a start whose answer was lost but which the console took: found by identify alone, the start once (" + Seq(x.shell) + ")");
                }
                Limits(2000, 30000);
                {
                    var x = Run((d, b, s) => { s.StartLost = true; int at = -1; s.OnStartSent = () => at = b.Looks; b.OnLook = n => { if (at >= 0 && n == at + 1) { d.ShellMode = false; } }; }, null, 1500);
                    Show("lost-start-recovery-mode-seen", x);
                    var r = x.ex as ConsoleRefusedException;
                    Check(x.con == null && r != null && r.Code == "handoff-unknown" && !x.modes.Contains("fel") && x.dev.Downloads.Count == 0 && x.shell.Count("finish") == 0,
                        G + "after an unknown start, recovery mode on the USB is not taken as the way on: no image is sent (" + string.Join(" ", x.modes) + ")");
                }
                Limits(2000, 30000);
                {
                    bool stop = false;
                    var x = Run((d, b, s) => { s.StartLost = true; s.OnStartSent = () => new Thread(() => { Thread.Sleep(200); stop = true; }) { IsBackground = true }.Start(); }, () => stop, 5000);
                    Show("lost-start-then-cancel", x);
                    var r = x.ex as ConsoleRefusedException;
                    Check(r != null && r.Code == "handoff-unknown" && Seq(x.shell) == "identify hstage hstage handoff" && x.shell.Count("finish") == 0,
                        G + "a cancel after an unknown start keeps the outcome not known (never a plain cancel that says nothing changed); nothing more sent (" + Outcome(x) + ")");
                }

                // ---- the console program's own refusal (one of its refusal lines with its own status): it still runs, unchanged, so the
                // one restart request and the manual start follow, as before
                foreach (var probe in new[] { "refused-start", "refused-image" })
                {
                    Limits(2000, 30000);
                    var x = Run((d, b, s) =>
                    {
                        if (probe == "refused-start") { s.StartAnswer = "result handoff refused not-loaded"; s.StartStatus = 17; }
                        else { s.ImageAnswer = "result hstage refused invalid-boot-image"; s.ImageStatus = 16; }
                    }, null, 1500);
                    Show(probe, x);
                    Check(Seq(x.shell) == (probe == "refused-start" ? "identify hstage hstage handoff finish" : "identify hstage hstage finish") && x.modes.Contains("handoff-failed") && x.shell.Count("finish") == 1,
                        G + probe + ": the console program's own refusal: the one restart request, then the manual start (" + Seq(x.shell) + "; " + string.Join(" ", x.modes) + ")");
                }

                // ---- the one automatic request to end the program found (finish, which can restart the console) is sent only for exactly
                // one of the console program's own refusals and only while nothing says to stop: checked once the refusal is in, and by
                // the link under its write lock at the moment it would be sent. A stop there sends nothing and leaves nothing standing;
                // an answer with anything added, left out or contradicting it is not known (no restart request)
                foreach (var probe in new[] { "single-refusal-control", "cancel-during-refused-start", "cancel-during-refused-image", "expiry-during-refused-start", "ambiguous-start", "extra-words",
                    "cancel-before-successful-start-reply", "refusal-then-ok", "ok-extra-words", "image-ok-then-line", "loader-ok-wrong-digest" })
                {
                    Limits(3000, probe.StartsWith("expiry", StringComparison.Ordinal) ? 500 : 30000);
                    bool stop = false;
                    var x = Run((d, b, s) =>
                    {
                        s.StartStatus = 17; s.StartAnswer = "result handoff refused not-loaded";
                        if (probe == "cancel-during-refused-start") s.OnStartSent = () => stop = true;
                        if (probe == "cancel-during-refused-image") { s.ImageAnswer = "result hstage refused invalid-boot-image"; s.ImageStatus = 16; s.AfterImage = () => stop = true; }
                        if (probe == "expiry-during-refused-start") s.OnStartSent = () => Thread.Sleep(680);
                        if (probe == "ambiguous-start") s.StartAnswer = "result handoff ok\nresult handoff refused not-loaded";
                        if (probe == "extra-words") s.StartAnswer = "result handoff refused not-loaded extra unexpected reply";
                        if (probe == "cancel-before-successful-start-reply") { s.StartAnswer = "result handoff ok"; s.StartStatus = 0; s.OnStartSent = () => stop = true; }
                        if (probe == "refusal-then-ok") s.StartAnswer = "result handoff refused not-loaded\nresult handoff ok";
                        if (probe == "ok-extra-words") { s.StartAnswer = "result handoff ok extra"; s.StartStatus = 0; }
                        if (probe == "image-ok-then-line") { s.ImageAnswer = "result hstage ok " + imageSha + " " + image.Length + "\nresult hstage refused received-mismatch " + imageSha + " " + image.Length; s.ImageStatus = 0; }
                        if (probe == "loader-ok-wrong-digest") { s.LoaderAnswer = "result hstage ok " + new string('0', 64) + " " + loader.Length; s.LoaderStatus = 0; }
                    }, () => stop, 1250);
                    Show(probe, x);
                    var r = x.ex as ConsoleRefusedException;
                    int want = probe == "single-refusal-control" ? 1 : 0;
                    bool shape = probe == "single-refusal-control" ? Seq(x.shell) == "identify hstage hstage handoff finish" && x.modes.Contains("handoff-failed")
                        : probe == "cancel-during-refused-start" ? x.ex is OperationCanceledException && !(x.ex is RecoverySessions.EntryHeldCanceledException) && Seq(x.shell) == "identify hstage hstage handoff" && Steps(x.reports).EndsWith("start:cancel")
                        : probe == "cancel-during-refused-image" ? x.ex is OperationCanceledException && !(x.ex is RecoverySessions.EntryHeldCanceledException) && Seq(x.shell) == "identify hstage hstage" && Steps(x.reports).EndsWith("stage-image:cancel")
                        : probe == "expiry-during-refused-start" ? r != null && r.Code == "stalled" && r.Stage == "start" && Pattern("workbench.sessions.transition_deadline_detail", "start").IsMatch(r.Detail ?? "") && Seq(x.shell) == "identify hstage hstage handoff"
                        : probe == "cancel-before-successful-start-reply" ? x.ex is OperationCanceledException && Seq(x.shell) == "identify hstage hstage handoff"
                        : probe == "image-ok-then-line" ? r != null && r.Code == "handoff-unknown" && r.Stage == "stage-image" && Seq(x.shell) == "identify hstage hstage"
                        : probe == "loader-ok-wrong-digest" ? r != null && r.Code == "handoff-unknown" && r.Stage == "stage-loader" && Seq(x.shell) == "identify hstage"
                        : r != null && r.Code == "handoff-unknown" && r.Stage == "start" && Seq(x.shell).StartsWith("identify hstage hstage handoff", StringComparison.Ordinal) && !Seq(x.shell).Contains("finish") && !x.modes.Contains("handoff-failed");
                    Check(x.shell.Count("finish") == want && x.shell.Count("handoff") <= 1 && shape && x.dev.Downloads.Count == 0,
                        G + probe + ": " + want + " restart request(s), the outcome said as what happened (" + Seq(x.shell) + "; " + Outcome(x) + "; " + Steps(x.reports) + ")");
                }
                // a stop while the automatic finish waits for the link's write lock (another request holds it): the finish is never sent,
                // nothing stands, and the stop is said with its own reason at the stage of the refusal
                foreach (var probe in new[] { "cancel-while-finish-waits-to-send", "expiry-while-finish-waits-to-send" })
                {
                    bool expiry = probe.StartsWith("expiry", StringComparison.Ordinal);
                    Limits(3000, expiry ? 700 : 30000);
                    StallShell sh = null; bool stop = false; long at = -1; var sw = Stopwatch.StartNew();
                    var t = new Thread(() => { while (sh == null) Thread.Sleep(2); if (sh.SendHeld.Wait(10000)) { Thread.Sleep(expiry ? 900 : 100); at = sw.ElapsedMilliseconds; if (expiry) sh.SendAllowed.Set(); else stop = true; } }) { IsBackground = true }; t.Start();
                    var x = Run((d, b, s) => { s.StartStatus = 17; s.StartAnswer = "result handoff refused not-loaded"; s.HoldSend = "finish"; sh = s; }, () => stop, 5000);
                    Show(probe, x);
                    long after = sw.ElapsedMilliseconds - at;
                    var r = x.ex as ConsoleRefusedException;
                    bool shape = expiry ? r != null && r.Code == "stalled" && r.Stage == "start" && Pattern("workbench.sessions.transition_deadline_detail", "start").IsMatch(r.Detail ?? "")
                        : x.ex is OperationCanceledException && !(x.ex is RecoverySessions.EntryHeldCanceledException) && after < 500 && Steps(x.reports).EndsWith("start:cancel");
                    // (the finish was held at the link's write lock: the stand-in's send was waiting when the stop came)
                    Check(sh.SendHeld.IsSet && (expiry || at >= 0) && x.shell.Count("finish") == 0 && Seq(x.shell) == "identify hstage hstage handoff" && !x.modes.Contains("restart-held") && !x.modes.Contains("handoff-failed") && shape,
                        G + probe + ": the finish waiting for the right to send is never sent, nothing stands (" + Seq(x.shell) + "; " + Outcome(x) + "; " + after + " ms; " + Steps(x.reports) + ")");
                }
                // the console program's own refusals whose lines carry what varies (what the console received; the loader's own messages,
                // up to 160 bytes after the one space, also none): each a refusal, the one restart request as before. One byte more is not
                foreach (var probe in new[] { "received-mismatch-fields", "load-diagnostic", "load-diagnostic-empty", "load-diagnostic-160", "load-diagnostic-161" })
                {
                    Limits(3000, 30000);
                    var x = Run((d, b, s) =>
                    {
                        if (probe == "received-mismatch-fields") { s.ImageAnswer = "result hstage refused received-mismatch " + new string('a', 64) + " 1234"; s.ImageStatus = 15; return; }
                        s.StartStatus = 17;
                        s.StartAnswer = "result handoff refused load " + (probe == "load-diagnostic" ? "kexec_load failed: Invalid argument Cannot load zImage " : probe == "load-diagnostic-empty" ? ""
                            : new string('x', probe == "load-diagnostic-160" ? 160 : 161));
                    }, null, 1500);
                    Show(probe, x);
                    bool refusal = probe != "load-diagnostic-161";
                    var r = x.ex as ConsoleRefusedException;
                    Check(refusal ? x.shell.Count("finish") == 1 && x.modes.Contains("handoff-failed") && Seq(x.shell).EndsWith(" finish", StringComparison.Ordinal)
                        : x.shell.Count("finish") == 0 && r != null && r.Code == "handoff-unknown" && r.Stage == "start",
                        G + probe + ": " + (refusal ? "the console program's own refusal with its fields: the one restart request" : "160 bytes of messages at most: not the program's own answer, no restart request")
                        + " (" + Seq(x.shell) + "; " + Outcome(x) + ")");
                }
                // ---- the program found running is this PC's backup program and this request has no hand-over: its one request to end
                // it, only while nothing says to stop (as identify answers; while the finish waits for the right to send). Control: sent once
                foreach (var probe in new[] { "earlier-program-control", "earlier-program-cancel-after-identify", "earlier-program-cancel-while-finish-waits" })
                {
                    Limits(3000, 30000);
                    StallShell sh = null; bool stop = false;
                    if (probe == "earlier-program-cancel-while-finish-waits")
                        new Thread(() => { while (sh == null) Thread.Sleep(2); if (sh.SendHeld.Wait(10000)) { Thread.Sleep(100); stop = true; } }) { IsBackground = true }.Start();
                    var x = Run((d, b, s) =>
                    {
                        sh = s;
                        if (probe == "earlier-program-cancel-after-identify") s.AfterIdentify = () => stop = true;
                        if (probe == "earlier-program-cancel-while-finish-waits") s.HoldSend = "finish";
                    }, () => stop, 1500, withHandoff: false);
                    Show(probe, x);
                    bool control = probe == "earlier-program-control";
                    Check(control ? x.shell.Count("finish") == 1 && Seq(x.shell) == "identify finish" && x.modes.Contains("restarting")
                        : x.shell.Count("finish") == 0 && Seq(x.shell) == "identify" && x.ex is OperationCanceledException && !(x.ex is RecoverySessions.EntryHeldCanceledException) && Steps(x.reports).EndsWith("identify:cancel"),
                        G + probe + ": " + (control ? "the one request to end it" : "a stop before the finish is sent: nothing is sent and nothing stands") + " (" + Seq(x.shell) + "; " + Outcome(x) + "; " + string.Join(" ", x.modes) + ")");
                }

                // ---- the person's time is not counted: the clock does not run before a console program is found
                Limits(300, 3000);
                {
                    var away = Stopwatch.StartNew();
                    var x = Run((d, b, s) => { b.Device = null; bool shown = false; b.OnLook = n => { if (!shown && away.ElapsedMilliseconds > 3500) { shown = true; b.Device = d; Healthy(3)(d, b, s); } }; });
                    Check(x.con != null && x.ex == null && x.ms > 3500 && x.shell.Count("handoff") == 1,
                        G + "time with no console on the USB (the person's part) is not counted against the automatic limits (" + x.ms + " ms; " + x.ex?.Message + ")");
                }
            }
            finally
            {
                StageClock.DeadlineMs = keepDeadline; StageClock.ConnectMs = kc; StageClock.IdentifyMs = ki; StageClock.StagingMs = ks; StageClock.StartMs = kst; StageClock.RecognizeMs = kr;
                RecoverySessions.LookMs = kl;
            }
        }
    }
}
