// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The controlled worker: the same executable as the window (the Utility, or Classic Cart Studio), started with --backup-worker, runs ONE
// console operation and reports to the window over its standard input and output (one JSON object per line). It is a separate process so
// that the window closing, hanging or crashing does not end an operation at an unsafe point:
//   - the window closes normally: it asks first, then sends "cancel"; the worker stops at the next safe boundary (a backup at once: it
//     only reads; a restore after the part being written has been written and read back) and reports where it stopped;
//   - the window ends without asking (crash, Task Manager): the worker sees its input end and does the same as for "cancel";
//   - the worker itself ends (crash, Task Manager): nothing it was writing on the PC is ever trusted afterwards (CaptureEngine's order),
//     and a console read by a backup was never written.
// It is not a service and leaves nothing running: it exits when its operation has ended. It takes the console lock for the operation.
//   requests  {"cmd":"backup","console":"real"|"simulated","folder":…}      {"cmd":"restore-prepare","backup":…,"console":…,"folder":…}
//             {"cmd":"restore-confirm","digest":…,"nonce":…}   {"cmd":"cancel"}   {"cmd":"finish"} (restart the console)   {"cmd":"quit"}
//             "backup" and "prepare-plan" also take "expect_console" (a console key, ConsoleNameBook.KeyOf) and "expect_model" (a model ID):
//             the console the window already checked; any other console is refused before anything is made or read (state "wrong-console").
//             "backup" also takes "entry":"auto": Back Up Console's automatic start on a prepared console in its normal mode, before the
//             backup (WorkerHostEntry.cs); without it the console is expected in its boot ROM's USB mode (the manual start)
//             A request for a real console first waits (RecoverySessions.AwaitEntry) for the console in its boot ROM's USB mode and says what
//             it sees: {"event":"usb-wait","mode":…,"text":…}; a console program still running there is restarted only when it is this PC's
//             backup program on the expected console. {"cmd":"setup-backups"}: the first backups already made, for Set Up This Console
//             (no console, no console lock; WorkerHostSetup.cs)
//             {"cmd":"consoles"}, {"cmd":"console-rename",…}, {"cmd":"console-forget",…}: Manage Consoles (no console, no console lock;
//             WorkerHostConsoles.cs)
//             The console's POWER switch (ram/ccs-power): while the session waits for the person it asks the console program, and a
//             console that was switched off ends the wait as "cancel" does. {"event":"power-off","text":…} says so once; the "result",
//             "error" or "finished" that follows carries "power_off":true (a restart asked for then turns the console off instead)
//             {"event":"power-watch","state":…,"words":…,"available":"yes"|"no"|"unknown"|"pending"|"none","image":…[,"reason",
//             "line","source","text","detail"]}: what the console program says about the switch, whenever it changes (from its identity and
//             from each time it is asked): the window shows "text" while the switch cannot be used or could not be checked. It
//             reports only; it never means the console was switched off
//             {"event":"finished","restarting":true,"outcome":"restarting"} only when the console program confirmed the restart.
//             Otherwise "restarting":false with "outcome" (RestartOutcome.cs): "off" (its POWER switch is off: it turns itself off),
//             "deferred" (the console program refused in its own words; "code" "working": a step that changes the console is still
//             under way on it, or "guard": it could not establish that none is; nothing was restarted or interrupted) or "unknown"
//             ("code" "other" or "no-answer": nothing establishes whether it restarted). For "deferred" and "unknown", "problem" is the
//             one instruction that is safe either way, "detail" the console's own answer and status or the error, and "again":true says
//             the session stays open (only after "deferred"): "finish" may be sent again, which is a new request
//             {"cmd":"identify"}: Install on Console's first-time setup identifies the console in recovery mode (the backup program, or the
//             preparation program found running) and reports it, reading nothing else ({"event":"result","operation":"identify",…}:
//             WorkerHostIdentity.cs); "finish" or "quit" afterwards as for a backup
//             "resume":true (any console request): the window left this PC's console program running for this step of a first-time setup,
//             so a program found running is looked at at once (RecoverySessions.ResumeSettleMs). A "prepare-plan" with "expect_console"
//             that finds this PC's backup program running on that console has it start the preparation program in RAM in its place (one
//             start in recovery mode for the first backup and the preparation; usb-wait modes "handoff", then "handoff-failed" when the
//             preparation program did not answer in time or the hand-over was refused: the manual start in recovery mode is the way on)
//             "carry":true ("backup", Install on Console's first backup): after a complete, verified, restore-ready backup the backup program
//             keeps a one-time continuity token for the hand-over that follows (Engine/Continuity.cs; the result says "carried"). A
//             "prepare-plan" uses, as the console's current state, that backup when the preparation program reports its token, else the
//             newest backup the console matches part for part; otherwise it makes one new backup, and with "safety":"ask" it first says why
//             ({"event":"safety-ask","reason":…}) and waits for {"cmd":"safety-go"} or {"cmd":"safety-cancel"}
//             --no-second-copy on the command line: this operation saves no additional copy (the saved settings are not changed)
//             {"cmd":"prepare-plan","mod":true|false,"nucleus":"none"|"direct"|"chooser","start":"native"|"ccs-home",…} then "prepare-confirm";
//             with "choose":true instead of the add-ons, the worker first reports the console's own ({"event":"addon-state",…}: what it has and
//             starts now) and waits for {"cmd":"prepare-target"|"method-target","mod":…,"nucleus":…,"start":…,"auto":…,"countdown":…,"at_start":…,"update":…,"auto_shutdown":…} (the add-on pages)
//             {"cmd":"return-plan",…} then "return-confirm"
//             (CCS Console Workbench: the same functions in the standalone and in Classic Cart Studio, from the same engine and console programs)
//             {"cmd":"method-plan","mod":…,"nucleus":…,"start":…} then {"cmd":"method-confirm","digest":…,"nonce":…}: the add-ons the console
//             should have (Console Restore: added and removed through hakchi's transfer folder, the start set in CCS Nucleus; MethodEngine)
//             (both also take "home": CCS Mod's CCS HOME package folder; default: the one this build carries)
//             {"cmd":"firmware-plan","op":"add","file":LOCAL .hsqs,"label":…,"id":… (optional)} or {"cmd":"firmware-plan","op":"remove","id":…}
//             then {"cmd":"firmware-confirm","digest":…,"nonce":…} (Console Composer's Browse for Firmware: a CCS Nucleus choice; FirmwareEngine)
//             {"cmd":"rescue",…} then {"cmd":"rescue-choose","backup":…,"stages":[…],"ack":…} then "rescue-confirm" (Console Rescue)
//             {"cmd":"files","scope":"user"|"dev",…} then any of {"cmd":"restore-point","backup":…} {"cmd":"stat","path":…}
//             {"cmd":"files-plan","changes":[{"op":"put","path":…,"from":LOCAL FILE}|{"op":"del","path":…}]} {"cmd":"files-confirm",…}
//             {"cmd":"update-restore-point"} {"cmd":"end"} (Expert Mode / Developer Mode, one connection, under its session restore point)
//             Developer Mode in that connection also: {"cmd":"kernel-plan","from":LOCAL IMAGE} then "kernel-confirm"; {"cmd":"system-plan",
//             "from":LOCAL .hsqs} then {"cmd":"system-confirm","digest":…,"nonce":…} (DeveloperEngine, DeveloperSystem)
//             {"cmd":"test-boot","class":"own-startup"|"image","image":LOCAL IMAGE (class image),"backup":RESTORE POINT,…} then
//             {"cmd":"test-boot-confirm","digest":…,"nonce":…} (Developer Mode's test boot: the console in its USB boot mode; TestBootEngine)
//             {"cmd":"home-design","action":"apply","design":COMPILED DESIGN FOLDER,"pack":HOME PACKAGE FOLDER (optional: else from the backup),
//              "renderer":ccs-sim-core.exe (optional: the native host's own renderer when hosted)} or {"cmd":"home-design","action":"revert",
//              "to":"previous"|"defaults"} (+ "console","folder"), then {"cmd":"home-design-confirm","digest":…,"nonce":…} (HOME Designer,
//              strict policy; DesignApplyEngine)
//             {"cmd":"community",…} then "community-change" and "community-confirm" (Community Mods: WorkerHostCommunity.cs)
//             {"cmd":"storage-list"} {"cmd":"storage-check",…} {"cmd":"storage-backup",…} (USB drives and SD cards connected to this PC, without
//             a console: WorkerHostStorage.cs)
//             {"cmd":"sega-pictures","op":"remove"} or {"cmd":"sega-pictures","op":"put-back","record":REMOVAL RECORD} then
//             {"cmd":"sega-pictures-confirm","digest":…,"nonce":…} (the Sega Mini menu pictures clean-up, strict policy; SegaCleanup)
//   events    {"event":"progress",…} {"event":"plan","plan":{…}} {"event":"prep-plan","plan":{…}} {"event":"addon-state",…} {"event":"method-plan","plan":{…}} {"event":"firmware-plan","plan":{…}} {"event":"home-design-plan","plan":{…}}
//             {"event":"kernel-plan",…} {"event":"system-plan",…} {"event":"test-boot-plan","plan":{…}}
//             {"event":"result",…} {"event":"error","text":…}
//             {"event":"stage","stage":…,"state":"begin"|"progress"|"done"|"timeout"|"cancel","elapsed_ms":…,"quiet_ms":…[,"done","total"]}:
//             the automatic part of opening a session (RecoverySessions.AwaitEntry, StageClock); a wait that stopped there is
//             {"event":"result","state":"stalled","code":"stalled"|"usb-stuck"|"handoff-unknown","stage":…,"problem":…,"detail":…}. A result, error or
//             finished event carries "io_pending":N while N native USB calls of this worker have not returned (Windows still has them);
//             the worker's last line is {"event":"exiting","io_pending":N} (N > 0: Windows has not ended a USB request, so the process
//             may stay until it does)
//             {"event":"console",…} (the checked identity, before anything is read) and Back Up Console's {"event":"backup-name",…}:
//             WorkerHostIdentity.cs
using CcsBackup.Device;
using CcsBackup.Library;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CcsBackup.Engine
{
    public static partial class WorkerHost   // (Community Mods' request: WorkerHostCommunity.cs)
    {
        public const string Flag = "--backup-worker";
        /// <summary>the installed Workbench's workers carry this (InstalledLaunch.WorkerFlag, the same text)</summary>
        public const string InstalledFlag = "--installed";

        /// <summary>how a window writes its requests to the worker: UTF-8 without a byte-order mark, one "\n" line per request, whatever the
        /// window's console or ANSI code page (Process.StandardInput would use that code page, which cannot carry every folder name)</summary>
        public static StreamWriter RequestWriter(Stream workerInput) => new StreamWriter(workerInput, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        public static string RequestLine(JObj request) => Json.Write(request).Replace("\n", " ").Trim();

        public static int Run(string[] args, string entry, string toolName, string toolVersion)
        {
            var input = Console.OpenStandardInput(); var output = Console.OpenStandardOutput();
            var settingsPath = Arg(args, "--settings");
            // the standalone Workbench's in-memory preferences come as arguments (no settings file, no AppData)
            Func<Settings> load = args.Contains("--primary-folder") ? (Func<Settings>)(() => Settings.Portable(Arg(args, "--primary-folder"), Arg(args, "--archive-folder"))) : () => Settings.Load(settingsPath);
            if (args.Contains("--portable")) ConsoleLock.WriteInfo = false;
            if (args.Contains("--no-second-copy")) load = WithoutSecondCopy(load);
            installed = args.Contains(InstalledFlag);   // Classic Cart Studio's installation (its own console worker beside it: the automatic start)
            try { selfExe = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; } catch { selfExe = null; }
            return new Session(input, output, entry, toolName, toolVersion, load).Run();
        }

        /// <summary>--no-second-copy: this one operation without the additional copy (the person chose so for it). The settings are only read:
        /// the copy in memory can never be saved, so the saved preference stays as it is.</summary>
        internal static Func<Settings> WithoutSecondCopy(Func<Settings> load) => () => { var s = load(); s.ArchiveFolder = null; s.InMemory = true; return s; };

        /// <summary>the same worker on given streams (the tests' in-process requests)</summary>
        internal static int RunOn(Stream input, Stream output, string entry, string toolName, string toolVersion, string settingsPath) => new Session(input, output, entry, toolName, toolVersion, () => Settings.Load(settingsPath)).Run();

        static string Arg(string[] a, string k) { int i = Array.IndexOf(a, k); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        /// <summary>tests only: how a {"console":"simulated"} request's console is opened in place of RecoverySessions.OpenSimulated
        /// (null: that); a real request is never opened this way</summary>
        internal static Func<string, ImageKind, RecoveryConsole> SimulatedOpen;
        /// <summary>tests only: a {"console":"real"} request's console is refused here, before any USB device is listed, with this function's text (it is asked at that moment)</summary>
        internal static Func<string> RealOpenRefused;
        /// <summary>where a worker's diagnostic lines go: its standard error (Classic Cart Studio keeps it as console\backup-worker.log
        /// and copies what matters into its own log; a Workbench window reads it and shows the same facts on its page). One line per
        /// fact, with the time: what the console program says about the POWER switch ("power-watch") and how long each phase of the
        /// operation and each wait for the person took ("timing"; PhaseClock.cs). Never a console's identity, a person's name or a folder.</summary>
        internal static Action<string> DiagnosticSink = line => { try { Console.Error.WriteLine(line); Console.Error.Flush(); } catch { } };
        internal static void Diagnostic(string fact) { try { DiagnosticSink?.Invoke(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture) + " " + fact); } catch { } }

        sealed partial class Session
        {
            readonly Stream inS, outS; readonly string entry, toolName, toolVersion; readonly Func<Settings> loadSettings;
            readonly BlockingCollection<Dictionary<string, object>> queue = new BlockingCollection<Dictionary<string, object>>();
            readonly object outLock = new object();
            volatile bool cancel, uiGone, quitAsked;   // quitAsked: the window asked this session to end (a loop may have taken that request itself)
            public Session(Stream i, Stream o, string entry, string toolName, string toolVersion, Func<Settings> loadSettings) { inS = i; outS = o; this.entry = entry; this.toolName = toolName; this.toolVersion = toolVersion; this.loadSettings = loadSettings; }

            void Send(JObj ev)
            {
                // the console was switched off (its POWER switch; RecoveryConsole.PowerOff): what ends then says so ("power_off"), and a
                // result that only says it stopped also gives that reason, so the window never shows it as a lost connection
                var kind = ev["event"] as string; var con = current;
                Mark(kind, ev);
                if (con != null && con.PowerOff && (kind == "result" || kind == "error" || kind == "finished"))
                {
                    ev.Set("power_off", true);
                    var st = ev["state"] as string; var p = ev["problem"] as string; var why = ConsolePowerOffException.Text;
                    if (kind == "result" && (st == "canceled" || st == "stopped" || st == "refused" || st == "failed") && (p == null || !p.Contains(why))) ev.Set("problem", p == null ? why : why + " " + p);
                    if (kind == "finished" && p == null) ev.Set("problem", why);
                }
                if (kind == "result" || kind == "error" || kind == "finished") { var n = CcsWorker.Shell.UsbCalls.Outstanding; if (n > 0) ev.Set("io_pending", n); }
                var b = Encoding.UTF8.GetBytes(Json.Write(ev).Replace("\n", " ").Trim() + "\n"); lock (outLock) { try { outS.Write(b, 0, b.Length); outS.Flush(); } catch { uiGone = true; cancel = true; } }
            }

            /// <summary>this session's timing lines in the diagnostic output (PhaseClock.cs): a phase ends when the next begins, when the
            /// person is asked (an event that waits for an answer, or the console's own steps), and with the operation</summary>
            readonly PhaseClock phases = new PhaseClock(line => Diagnostic(line));
            static long Amount(object o) => o is long l ? l : o is int i ? i : 0;
            void Mark(string kind, JObj ev)
            {
                if (kind == "result" || kind == "error" || kind == "finished") { phases.End(); return; }
                var w = PhaseClock.OfEvent(kind, ev["phase"] as string, ev["act"] is bool act && act);
                if (w != null) phases.At(w, Amount(ev["done"]), Amount(ev["total"]));
            }

            /// <summary>the restart the window asked for, as it is told the answer ("finished"; RestartOutcome.cs): a confirmed restart, a
            /// console that turns itself off because its POWER switch is off ("power_off", added by Send; a console already known to be
            /// switched off is not asked again), an explicit refusal by the console program (nothing was restarted or interrupted), or an
            /// outcome nothing establishes. Returns true when the session stays open: only after an explicit refusal, so that the person
            /// can ask again. That is a new request the console decides by itself; nothing here asks twice.</summary>
            bool AnswerFinish(RecoveryConsole con)
            {
                var o = con.PowerOff ? RestartOutcome.Of(false, true, null, null, false) : RestartOutcome.After(con, con.Finish());
                Send(o.ToEvent()); return o.Again;
            }

            /// <summary>the console this session's operation runs on (its POWER switch is asked about while the session waits for the person)</summary>
            RecoveryConsole current; bool toldOff;
            void TellOff() { if (toldOff) return; toldOff = true; Send(new JObj { { "event", "power-off" }, { "text", ConsolePowerOffException.Text } }); }
            /// <summary>while the session waits for the person: a console that was switched off ends the wait as Cancel does (nothing was
            /// changed), and the window is told why ("power-off"; the result that follows says "power_off" too)</summary>
            void WatchSwitch() { var con = current; if (con == null) return; var off = con.SwitchedOff(); TellWatch(); if (!off) return; TellOff(); cancel = true; }

            /// <summary>What the console program says about the console's POWER switch, passed on whenever it changes ("power-watch"):
            /// its own words ("words": "watching 359 table", "unsupported conflict", "off-deferred 359 table"…; RecoveryConsole.Power),
            /// whether the switch can turn the console off right now ("available": yes, no, unknown, pending, none; PowerWatch.Available)
            /// and, while it matters, the one sentence for the person ("text"), with the words for Technical details ("detail": for an
            /// answer that did not come, its cause, PowerWatch.Causes). Each change is also one line of this worker's diagnostic output
            /// (Diagnostic), with the console program's image and nothing that names a console, a person or a folder; for an answer that
            /// did not come, that line alone also says how long the request took ("after=<ms>ms", PowerWatch.AskMs). It reports; it
            /// decides nothing ("power-off" alone says the console turns itself off).</summary>
            string toldWatch; readonly object watchLock = new object();
            void TellWatch()
            {
                var con = current; if (con == null) return;
                var p = con.Power; if (p.State == PowerWatch.NotAsked) return;
                var now = DateTime.UtcNow; var avail = p.Available(now); var key = p.Words + "|" + avail;
                lock (watchLock) { if (key == toldWatch) return; toldWatch = key; }
                var ev = new JObj { { "event", "power-watch" }, { "state", p.State }, { "available", avail }, { "words", p.Words } };
                if (p.Reason != null) ev.Set("reason", p.Reason);
                if (p.Line != null) ev.Set("line", p.Line.Value);
                if (p.Source != null) ev.Set("source", p.Source);
                if (con.Image != null) ev.Set("image", con.Image);
                var text = p.Sentence(now); if (text != null) { ev.Set("text", text); ev.Set("detail", p.Detail); }
                Send(ev);
                Diagnostic("power-watch " + (con.Image ?? "-") + " " + p.Words + " available=" + avail + (p.AskMs != null ? " after=" + p.AskMs.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "ms" : ""));
            }

            /// <summary>how long the worker waits, before it ends, for native USB calls that are still pending to return (each is bounded
            /// from outside, so this is only the last one's remainder)</summary>
            internal static int ExitDrainMs = 15000;

            public int Run()
            {
                new Thread(ReadLoop) { IsBackground = true, Name = "window requests" }.Start();
                var first = queue.Take();
                if (first == null) { Exiting(null, 0); return 0; }
                phases.Operation(first.S("cmd")); phasesOp = first.S("cmd");
                // one console session on this PC at a time, across programs (WorkerSessions): an earlier worker still running is waited
                // for, then this one refuses before it looks at the USB; it never stops the other program
                if (first.S("console") == "real")
                {
                    var earlier = WorkerSessions.AwaitOthers(() => cancel);
                    if (earlier != null)
                    {
                        var inv = System.Globalization.CultureInfo.InvariantCulture;
                        var ev = new JObj { { "event", "result" }, { "operation", first.S("cmd") == "prepare-plan" ? "prepare" : first.S("cmd") }, { "state", cancel ? "canceled" : "previous-running" }, { "code", "previous-running" },
                            { "problem", global::CcsBackup.L10n.Msg.T(cancel ? "workbench.worker_sessions.canceled_waiting" : "workbench.worker_sessions.earlier_running") },
                            { "detail", global::CcsBackup.L10n.Msg.T("workbench.worker_sessions.earlier_detail", "op", earlier.Op ?? "-", "pid", earlier.Pid.ToString(inv), "pending", Math.Max(earlier.IoPending, 0).ToString(inv)) } };
                        Send(ev);
                        Diagnostic("op " + (PhaseClock.Word(first.S("cmd")) ?? "-") + " waited for an earlier worker: still running (pending=" + Math.Max(earlier.IoPending, 0).ToString(inv) + ")");
                        Exiting(PhaseClock.Word(first.S("cmd")), 4);
                        return 4;
                    }
                    WorkerSessions.Claim(PhaseClock.Word(first.S("cmd")));
                }
                int code;
                try { code = Dispatch(first); }
                catch (ConsolePowerOffException ex) { Send(new JObj { { "event", "error" }, { "text", ex.Message }, { "power_off", true } }); code = 1; }   // the console was switched off
                catch (Exception ex) { Send(new JObj { { "event", "error" }, { "text", ex.GetType().Name + ": " + ex.Message } }); code = 1; }
                try { carriedFile?.Dispose(); } catch { }   // (the backup kept open for the preparation that follows: Backup)
                Exiting(PhaseClock.Word(first.S("cmd")), code);
                return code;
            }

            /// <summary>the worker's last report: whether a native USB call of it is still pending in Windows (then the process may stay
            /// until Windows ends it, and the window does not take it as ended), on the window's output and in the diagnostic output</summary>
            void Exiting(string op, int code)
            {
                var drained = CcsWorker.Shell.UsbCalls.Drain(ExitDrainMs);
                var n = CcsWorker.Shell.UsbCalls.Outstanding;
                WorkerSessions.Release(drained ? 0 : n);   // (kept, with the count, while Windows still has a USB call of this worker)
                var ev = new JObj { { "event", "exiting" }, { "code", code }, { "io_pending", drained ? 0 : n } };
                if (!drained && CcsWorker.Shell.UsbCalls.Stuck != null) ev.Set("stuck", CcsWorker.Shell.UsbCalls.Stuck);
                Send(ev);
                Diagnostic("op " + (op ?? "-") + " end code=" + code.ToString(System.Globalization.CultureInfo.InvariantCulture) + " io_pending=" + (drained ? 0 : n).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " last=" + (PhaseClock.Word(CcsWorker.Shell.UsbCalls.LastDone) ?? "-") + (drained ? "" : " stuck=" + (PhaseClock.Word(CcsWorker.Shell.UsbCalls.Stuck) ?? "-")));
            }

            /// <summary>the automatic stages of opening a session, to the window ("stage") and to the diagnostic output (one line each)</summary>
            void TellStage(StageClock.Report r)
            {
                var ev = new JObj { { "event", "stage" }, { "stage", r.Stage }, { "state", r.State }, { "elapsed_ms", r.ElapsedMs }, { "quiet_ms", r.QuietMs } };
                if (r.Total > 0) { ev.Set("done", r.Done); ev.Set("total", r.Total); }
                if (r.Last != null) ev.Set("last", r.Last);
                Send(ev);
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                Diagnostic("stage " + (PhaseClock.Word(phasesOp) ?? "-") + " " + (PhaseClock.Word(r.Stage) ?? "-") + " " + r.State + " " + (r.StageMs / 1000.0).ToString("0.0", inv) + "s quiet "
                    + (r.QuietMs / 1000.0).ToString("0.0", inv) + "s" + (r.Total > 0 ? " " + r.Done.ToString(inv) + "/" + r.Total.ToString(inv) : "") + " all " + (r.ElapsedMs / 1000.0).ToString("0.0", inv) + "s");
            }
            string phasesOp;

            void ReadLoop()
            {
                var r = new StreamReader(inS, new UTF8Encoding(false)); string line;
                try
                {
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length > 100000) continue;
                        Dictionary<string, object> d; try { d = Json.Parse(line); } catch { continue; }
                        if (d.S("cmd") == "cancel") { cancel = true; continue; }
                        if (d.S("cmd") == "quit") quitAsked = true;
                        queue.Add(d);
                    }
                }
                catch { }
                uiGone = true; cancel = true; queue.Add(null);   // the window has gone: stop at the next safe boundary
            }

            EngineContext Ctx(RecoveryConsole con, ImageKind kind, string folder)
            {
                var (id, sha) = RecoveryImages.IdOf(kind);
                var ctx = new EngineContext
                {
                    Settings = loadSettings(), Entry = entry, ToolName = toolName, ToolVersion = toolVersion, RecoveryImageId = id, RecoveryImageSha256 = sha,
                    Cancelled = () => cancel, Identified = SendIdentity,   // the console's checked identity to the window at once (WorkerHostIdentity.cs)
                };
                long lastSent = 0;
                ctx.Progress = p =>
                {
                    phases.At(p.Phase, p.Done, p.Total);   // (the timing lines count every amount; the window is told at most five times a second)
                    var now = Environment.TickCount;
                    if (p.Total > 0 && p.Done < p.Total && now - lastSent < 200) return;
                    lastSent = now;
                    Send(new JObj { { "event", "progress" }, { "phase", p.Phase }, { "text", p.Text }, { "done", p.Done }, { "total", p.Total } });
                };
                if (con.Simulated && folder != null)
                {
                    // the tests' deterministic termination points: only ever for a simulated console (faults.json crash_at)
                    var f = Path.Combine(folder, "faults.json");
                    var crashAt = File.Exists(f) ? Json.Parse(File.ReadAllText(f)).S("crash_at") : null;
                    if (crashAt != null) ctx.Boundary = b => { if (b == crashAt) Environment.FailFast("injected termination at " + b); };
                }
                return ctx;
            }

            // expectKey/expectModel: the console the window already checked (Dispatch); a console program found still running on the USB is
            // asked to restart only when it is this PC's backup image on that console (RecoverySessions.AwaitEntry). The wait's USB state goes
            // to the window as "usb-wait" (mode: none, fel, update, shell, shell-other, restart-held, restarting, restarted, running, several, other,
            // handoff, handoff-failed, connecting; "act": the person has something to do now, RecoverySessions.NeedsPerson; "detail": the
            // technical reason a hand-over did not start, when there is one)
            RecoveryConsole Open(Dictionary<string, object> req, ImageKind kind, out string folder, string expectKey = null, string expectModel = null)
            {
                folder = null;
                if (req.S("console") == "simulated") { folder = req.S("folder"); return SimulatedOpen?.Invoke(folder, kind) ?? RecoverySessions.OpenSimulated(folder, kind); }
                if (RealOpenRefused != null) throw new ConsoleRefusedException("tests", RealOpenRefused());
                return RecoverySessions.OpenReal(kind, t => Send(new JObj { { "event", "progress" }, { "phase", "connect" }, { "text", t } }), () => cancel,
                    expectKey, expectModel, (mode, text, detail) => Send(detail == null ? new JObj { { "event", "usb-wait" }, { "mode", mode }, { "text", text }, { "act", RecoverySessions.NeedsPerson(mode) } }
                                                                               : new JObj { { "event", "usb-wait" }, { "mode", mode }, { "text", text }, { "act", RecoverySessions.NeedsPerson(mode) }, { "detail", detail } }),
                    resume: req.B("resume"), alsoPreparation: req.S("cmd") == "identify", stages: TellStage);
            }

            // the add-ons a request names: mod (true/false), nucleus (none, direct, chooser), start (native, ccs-home, or the console's own
            // default kept), auto (menu, last or wait), countdown (seconds), at_start (the chooser shows at start); null: none named
            static AddonChoice AddonsOf(Dictionary<string, object> req) => req.S("nucleus") == null && !req.B("mod") ? null : AddonChoice.FromJson(req);

            int Dispatch(Dictionary<string, object> req)
            {
                var cmd = req.S("cmd");
                if (IsStorageCmd(cmd)) return StorageOp(req);   // USB drives and SD cards on this PC: no console, no console lock (WorkerHostStorage.cs)
                if (IsConsolesCmd(cmd)) return ConsolesOp(req);   // Manage Consoles: the names list and backup records only, no console, no console lock (WorkerHostConsoles.cs)
                if (IsSetupCmd(cmd)) return SetupBackupsOp();   // the first backups already made, for Set Up This Console: no console, no console lock (WorkerHostSetup.cs)
                if (cmd != "backup" && cmd != "identify" && cmd != "restore-prepare" && cmd != "prepare-plan" && cmd != "return-plan" && cmd != "method-plan" && cmd != "firmware-plan" && cmd != "rescue" && cmd != "files" && cmd != "browse" && cmd != "compose" && cmd != "home-design" && cmd != "test-boot" && cmd != "community" && cmd != "sega-pictures") { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.unknown_request") } }); return 2; }
                var addons = AddonsOf(req);
                if ((cmd == "prepare-plan" || cmd == "method-plan") && (cmd == "method-plan" && addons == null && !req.B("choose") || addons != null && (addons.Problem() != null || req.B("choose")) || req.ContainsKey("policy") || req.ContainsKey("mod_start") || req.ContainsKey("op") || req.ContainsKey("method")))
                { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.unknown_add_on_request") } }); return 2; }   // the add-ons only as mod/nucleus/start/auto or "choose"
                if (cmd == "firmware-plan" && req.S("op") != "add" && req.S("op") != "remove") { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.unknown_system_image_request") } }); return 2; }
                if (cmd == "files" && req.S("scope") != "user" && req.S("scope") != "dev") { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.unknown_file_mode") } }); return 2; }
                if (cmd == "sega-pictures" && !(req.S("op") == "remove" && req.S("record") == null || req.S("op") == "put-back" && !string.IsNullOrEmpty(req.S("record")))) { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.unknown_picture_request") } }); return 2; }
                // a request that names a game system, console model, provider or capability this version does not support stops here,
                // before the console lock or any console session; one that names none is the NES Classic, as always
                var target = CcsBackup.Compose.Capabilities.CheckRequest(req);
                if (!target.Ok) { Send(new JObj { { "event", "result" }, { "state", "unavailable" }, { "code", target.Code }, { "problem", target.Text } }); return 4; }
                // the console this operation is for, when the window has already checked one (Classic Cart Studio's Install on Console):
                // its key and model; another console, or one without an identity, is refused before anything is made or read
                var expectKey = req.S("expect_console"); var expectModel = req.S("expect_model");
                if ((expectKey != null || expectModel != null) && (cmd != "backup" && cmd != "prepare-plan" || !ConsoleNameBook.IsKey(expectKey) || expectModel != null && ConsoleModels.ById(expectModel) == null))
                { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.unknown_request") } }); return 2; }
                // Back Up Console's automatic start (WorkerHostEntry.cs): before the console lock, which the console worker holds while it runs
                var entry = req.S("entry");
                if (entry != null && (entry != "auto" || cmd != "backup")) { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.unknown_request") } }); return 2; }
                bool handedOff = false;
                if (entry == "auto")
                {
                    if (!ConsoleLockFree()) { Send(new JObj { { "event", "result" }, { "state", "busy" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.window_shared.console_already_use_window_another_ccs_console") } }); return 3; }
                    var eo = AutoEntry(expectKey, expectModel, req.S("console") == "simulated");
                    if (eo.Done) return eo.Code;
                    handedOff = true; expectKey = expectKey ?? eo.Key; expectModel = expectModel ?? eo.Model;
                }
                using (var lk = ConsoleLock.TryAcquire(toolName, cmd, out var busy))
                {
                    if (lk == null) { Send(new JObj { { "event", "result" }, { "state", "busy" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.worker_host.another_console_operation_is_running_in", "busy", busy) } }); return 3; }
                    if (cmd == "test-boot") return TestBootOp(req);   // no console program runs: the console stays in its boot ROM's USB mode
                    var kind = RecoverySessions.KindOf(cmd);
                    RecoveryConsole con;
                    try { con = handedOff ? Handoff(req) : Open(req, kind, out var folder0, expectKey, expectModel); }
                    catch (GateClosedException ex) { Send(new JObj { { "event", "result" }, { "state", "unavailable" }, { "problem", ex.Message } }); return 4; }
                    catch (ConsoleRefusedException ex) when (handedOff)
                    {
                        // the console was restarting into the backup program and did not come back as it in time (or came back as another): turning
                        // it off is safe, nothing on its storage was changed. The automatic start's record says so (WorkerHostEntry.cs)
                        EntryRestart(false, ex.Code);
                        var details = new List<object> { global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.tech_restart", "seconds", RecoverySessions.HandoffWaitMs / 1000), global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.tech_problem", "text", ex.Message) };
                        Send(new JObj { { "event", "result" }, { "operation", "backup" }, { "state", "handoff-failed" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.handoff_failed", "seconds", RecoverySessions.HandoffWaitMs / 1000) }, { "detail", ex.Message }, { "details", details } });
                        return 4;
                    }
                    catch (ConsoleRefusedException ex) when (ex.Code == "stalled" || ex.Code == "usb-stuck" || ex.Code == "handoff-unknown")
                    {
                        // the automatic part stopped at a stage (StageClock), a USB call did not return, or a hand-over step's outcome is not
                        // known ("handoff-unknown": its answer did not come; what was confirmed and what is not known are the detail):
                        // nothing on the console's storage was written, nothing more was asked of the console program found, and nothing is
                        // retried here
                        var stalled = new JObj { { "event", "result" }, { "operation", cmd == "prepare-plan" ? "prepare" : cmd }, { "state", "stalled" }, { "code", ex.Code }, { "problem", ex.Message } };
                        if (ex.Stage != null) stalled.Set("stage", ex.Stage);
                        if (ex.Detail != null) stalled.Set("detail", ex.Detail);
                        Send(stalled); return 4;
                    }
                    catch (ConsoleRefusedException ex)
                    {
                        var refused = new JObj { { "event", "result" }, { "state", "refused" }, { "problem", ex.Message } };
                        if (ex.Code == "restart-held") refused.Set("code", ex.Code);   // (the wait's one request to end a console program stood refused or not confirmed)
                        Send(refused); return 4;
                    }
                    catch (OperationCanceledException ex)
                    {
                        // (canceled while the wait's one request to end a console program stood refused or not confirmed: its own words)
                        if (handedOff) EntryRestart(false, "canceled");
                        var canceled = new JObj { { "event", "result" }, { "state", "canceled" }, { "problem", ex is RecoverySessions.EntryHeldCanceledException ? ex.Message : handedOff ? global::CcsBackup.L10n.Msg.T("workbench.worker_host_entry.canceled_after_restart") : global::CcsBackup.L10n.Msg.T("workbench.worker_host.canceled_before_the_console_answered_nothing") } };
                        if (ex is RecoverySessions.EntryHeldCanceledException) canceled.Set("code", "restart-held");
                        Send(canceled); return 0;
                    }
                    if (handedOff) EntryRestart(true, null);
                    current = con; con.PowerNoted = _ => TellWatch(); TellWatch();   // what the console program said about its POWER switch when it was identified, and every change after it
                    var folder = req.S("console") == "simulated" ? req.S("folder") : null;
                    var ctx = Ctx(con, kind, folder);
                    ctx.ExpectedConsoleKey = expectKey; ctx.ExpectedModel = expectModel;
                    if (cmd == "backup" && req.S("name") == "ask") ctx.NameBackup = AskBackupName;   // Back Up Console's backup name (WorkerHostIdentity.cs)
                    if (cmd == "backup") return Backup(con, ctx, req.B("carry"));
                    if (cmd == "identify") return IdentifyOp(con, ctx);   // Install on Console's first-time setup (WorkerHostIdentity.cs)
                    if (cmd == "prepare-plan") return Prepare(con, ctx, req, addons);
                    if (cmd == "return-plan") return Return(con, ctx);
                    if (cmd == "method-plan") return Method(con, ctx, req, addons);
                    if (cmd == "firmware-plan") return Firmware(con, ctx, req.S("op"), req.S("id"), req.S("label"), req.S("file"));
                    if (cmd == "rescue") return Rescue(con, ctx);
                    if (cmd == "compose") return Compose(con, ctx, req);
                    if (cmd == "sega-pictures") return SegaPicturesOp(con, ctx, req.S("op"), req.S("record"));
                    if (cmd == "home-design") return HomeDesignOp(con, ctx, req);
                    if (cmd == "community") return Community(con, ctx, req);
                    if (cmd == "browse") return Browse(con, ctx);
                    if (cmd == "files") return Files(con, ctx, req.S("scope"));
                    return Restore(con, ctx, req.S("backup"), req.A("only")?.OfType<string>().ToList());
                }
            }

            // Console Browser: the check-up, then (when the window asks) bounded reads of the data storage for the live views; reads only
            int Browse(RecoveryConsole con, EngineContext ctx)
            {
                var c0 = ConsoleBrowser.Checkup(con, ctx.RecoveryImageId, ctx.Cancelled, SendIdentity);
                Send(new JObj { { "event", "checkup" }, { "state", c0.Problem == null ? "checked" : "partial" }, { "checkup", c0.ToJson() } });
                if (c0.Problem != null || c0.DataDevice == null || c0.PartBytes == null) { Send(new JObj { { "event", "result" }, { "operation", "browse" }, { "state", "partial" }, { "checkup", c0.ToJson() } }); AfterOperation(con); return 0; }
                long size = c0.PartBytes.Value; DateTime idle = DateTime.UtcNow.AddHours(2); bool restart = false;
                while (!cancel && DateTime.UtcNow < idle)
                {
                    WatchSwitch();
                    if (!queue.TryTake(out var c, 500)) continue;
                    if (c == null || c.S("cmd") == "quit" || c.S("cmd") == "end") break;
                    if (c.S("cmd") == "finish") { restart = true; break; }   // the check-up page's Restart the Console: the session ends, then the console restarts normally (nothing written)
                    if (c.S("cmd") != "range") { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.console_browser_only_reads") } }); continue; }
                    idle = DateTime.UtcNow.AddHours(2);
                    long off = c.L("offset"); long len = c.L("length");
                    if (off < 0 || len <= 0 || len > RecoveryConsole.RangeMax || off + len > size || off % 4096 != 0 || len % 4096 != 0)
                    { Send(new JObj { { "event", "range-data" }, { "id", c.S("id") }, { "ok", false }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.worker_host.read_outside_the_data_storage_was") } }); continue; }
                    var ms = new MemoryStream(); var rr = con.ReadRange(c0.DataDevice, off, (int)len, ms, ctx.Cancelled);
                    Send(rr.Ok ? new JObj { { "event", "range-data" }, { "id", c.S("id") }, { "ok", true }, { "data", Convert.ToBase64String(ms.ToArray()) } }
                               : new JObj { { "event", "range-data" }, { "id", c.S("id") }, { "ok", false }, { "problem", rr.Problem } });
                }
                Send(new JObj { { "event", "result" }, { "operation", "browse" }, { "state", "checked" }, { "checkup", c0.ToJson() } });
                if (restart && !AnswerFinish(con)) { con.Disconnect(); return 0; }   // (an explicit refusal keeps the session, as after any operation)
                AfterOperation(con); return 0;
            }

            // carry: the next first-time setup step goes on with this backup program (Install on Console): after a complete, verified,
            // restore-ready backup, its one-time continuity token is kept on this PC and in the program's RAM (Engine/Continuity.cs)
            // Also with carry: the verified backup's file is kept open, for reading only, until this program ends (carriedFile), and its
            // record ("verified": Evidence.CarryRecord) is in the result, so that Classic Cart Studio can keep it open the same way before
            // this program ends and the preparation's worker can use its one complete check (Evidence.Hold.Seed). A backup that is not that
            // same file when it has its final name, or one whose record cannot be made, is reported without a record: the preparation then
            // checks it completely.
            FileStream carriedFile; JObj carriedRecord;
            void KeepVerified(FileStream f, string path, Archive.Verification v)
            {
                FileStream strict = null;
                try
                {
                    // the same file, now without letting it be renamed or deleted either; the first opening is let go
                    strict = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.None);
                    var a = Evidence.FileId.Of(f); var b = Evidence.FileId.Of(strict);
                    var rec = a != null && b != null && a.Same(b, true) ? Evidence.CarryRecord(strict, path, v) : null;
                    if (rec == null) { strict.Dispose(); return; }
                    carriedFile?.Dispose(); carriedFile = strict; carriedRecord = rec; strict = null;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { strict?.Dispose(); }
                finally { f.Dispose(); }
            }

            int Backup(RecoveryConsole con, EngineContext ctx, bool carry = false)
            {
                if (carry) ctx.KeepVerified = KeepVerified;
                var o = CaptureEngine.Run(con, ctx);
                bool carried = carry && o.Ok && Continuity.Keep(ctx.Settings, con, o) != null;
                Send(new JObj
                {
                    { "event", "result" }, { "operation", "backup" }, { "state", o.State }, { "problem", o.Problem }, { "id", o.Id }, { "primary", o.PrimaryPath }, { "archive", o.ArchivePath },
                    { "partial", o.PartialPath }, { "copy_problem", o.CopyProblem }, { "two_copies", o.TwoCopies }, { "same_disk", o.SameDisk }, { "bytes", o.Bytes }, { "simulated", o.Simulated },
                    { "console_tag", o.Identity?.ShortTag }, { "console_key", ConsoleNameBook.KeyOf(o.Identity?.Hwid) }, { "state_text", o.Classification?.Text }, { "recovery_baseline", o.Verification?.RecoveryBaseline ?? false },
                    { "inventory", o.Inventory?.Summary }, { "external", o.Inventory?.ExternalNotes }, { "carried", carried }, { "ui_gone", uiGone },
                    { "verified", carried && carriedRecord != null && string.Equals(carriedRecord["path"] as string, Path.GetFullPath(o.PrimaryPath), StringComparison.OrdinalIgnoreCase) ? new List<object> { carriedRecord } : null },
                });
                if (carriedRecord != null) Diagnostic("checks backup kept=1");
                AfterOperation(con);
                return o.Ok ? 0 : 1;
            }

            int Restore(RecoveryConsole con, EngineContext ctx, string backup, List<string> only)
            {
                var (plan, refused) = only == null ? RestoreEngine.Prepare(con, backup, ctx) : RestoreEngine.Prepare(con, backup, ctx, new HashSet<string>(only));
                if (refused != null) { Send(new JObj { { "event", "result" }, { "operation", "restore" }, { "state", refused.State }, { "problem", refused.Problem }, { "protective", refused.Protective?.PrimaryPath } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "plan" }, { "plan", plan.ToJson() } });
                if (!plan.Writable) { Send(new JObj { { "event", "result" }, { "operation", "restore" }, { "state", plan.Refusals.Count > 0 ? "refused" : "nothing-to-do" }, { "problem", plan.Refusals.FirstOrDefault() }, { "protective", plan.ProtectivePath } }); AfterOperation(con); return plan.Refusals.Count > 0 ? 1 : 0; }
                // wait for the window's confirmation (or cancel / the window ending)
                Dictionary<string, object> c = null;
                while (!cancel && DateTime.UtcNow < plan.ExpiresUtc) { WatchSwitch(); if (queue.TryTake(out c, 500)) { if (c == null || c.S("cmd") == "restore-confirm" || c.S("cmd") == "quit") break; } }
                if (c == null || c.S("cmd") != "restore-confirm")
                {
                    Send(new JObj { { "event", "result" }, { "operation", "restore" }, { "state", "canceled" }, { "problem", cancel ? global::CcsBackup.L10n.Msg.T("workbench.worker_host.canceled_before_anything_was_written_the") : global::CcsBackup.L10n.Msg.T("workbench.worker_host.restore_was_not_confirmed_within_10") }, { "protective", plan.ProtectivePath } });
                    AfterOperation(con); return 0;
                }
                var o = RestoreEngine.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj
                {
                    { "event", "result" }, { "operation", "restore" }, { "state", o.State }, { "problem", o.Problem }, { "written", o.Written }, { "partial", o.Partial }, { "verified", o.Verified },
                    { "protective", plan.ProtectivePath }, { "record", o.RecordFile }, { "ui_gone", uiGone },
                });
                AfterOperation(con);
                return o.Ok ? 0 : 1;
            }

            /// <summary>CCS HOME's package for CCS Mod: the one this build carries, unless the window names a package folder ("home"); null
            /// home and a problem when the named one cannot be used</summary>
            static (HomePackage home, string problem) HomeOf(Dictionary<string, object> req, AddonChoice addons)
            {
                if (req.S("home") == null || addons == null || !addons.Mod) return (null, null);
                try { return (HomePackage.Folder(req.S("home"), HomePackage.ModLayout), null); }
                catch (Exception ex) when (ex is HomePackageException || ex is IOException || ex is UnauthorizedAccessException) { return (null, global::CcsBackup.L10n.Msg.T("workbench.worker_host.home_package_cannot_be_used", "error", ex.Message)); }
            }

            /// <summary>the add-on pages ("choose"): the console's own add-ons reported, then the person's choice, which must be a valid one
            /// (null: canceled, the window gone or ten minutes without an answer)</summary>
            AddonChoice Choose(string operation, string situation, ConsoleIdentity id, MethodState st, out string problem)
            {
                problem = null;
                Send(MethodEngine.StateEvent(operation, situation, id, st));
                var c = Next(DateTime.UtcNow + RestoreEngine.ConfirmWindow, operation + "-target");
                if (c == null || c.S("cmd") != operation + "-target") return null;
                var a = AddonChoice.FromJson(c);
                problem = a.Problem(); return a;
            }

            /// <summary>what a preparation's admission is for (Admission.Admit when it is planned, Admission.Use when it is confirmed)</summary>
            const string PrepSubject = "ccs-prepare/hakchi-" + Preparation.PinnedHakchiVersion;

            int Prepare(RecoveryConsole con, EngineContext ctx, Dictionary<string, object> req, AddonChoice addons)
            {
                var id = con.Identify();
                var wrong = CaptureEngine.WrongConsole(ctx, id);
                if (wrong != null) { Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", "wrong-console" }, { "problem", wrong }, { "console_tag", id.ShortTag } }); AfterOperation(con); return 1; }
                // while the plan is worked out, reviewed and confirmed, each backup it relies on is kept open and read completely once
                // (Evidence.Hold): the admission's check, the plan's own and the confirmation's are of the same unchanged file (the
                // confirmation checks that it is still the same file: Evidence.Hold.Intact). Released when the operation ends, before the
                // session's end is awaited.
                var scope = new Evidence.Hold();
                try
                {
                    // Install on Console's first backup, checked completely by the worker that made it and kept open since (Evidence.Hold.Seed):
                    // its check stands when the file is that same file, unchanged; any other file is checked here as before
                    var carried = scope.Seed(req.A("verified")?.OfType<Dictionary<string, object>>());
                    var checking = global::CcsBackup.L10n.Msg.T("workbench.engine_shared.checking_the_backup_file");
                    ctx.Say("validate", carried > 0 ? global::CcsBackup.L10n.Msg.T("workbench.preparation.backups_still_held") : checking);   // (a file that is read says so with its amounts)
                    var adm = Admission.Admit(ctx.Settings, id.Hwid, "prepare", PrepSubject, ctx.Cancelled, con.Simulated, con.SessionId, false, scope, (d, t) => ctx.Say("validate", checking, d, t));
                    if (!adm.Ok) { Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", "refused" }, { "code", adm.Code }, { "problem", adm.Text } }); PrepEnd(con, scope, false); return 1; }
                    return Admitted(con, ctx, req, addons, id, adm, scope);
                }
                finally { scope.Dispose(); }
            }

            /// <summary>the admitted preparation (Prepare): its add-ons when they are chosen here, its plan, and what came of it. The
            /// engine's tests call it with an admission they made, as they call Preparation.Prepare: Admission.Admit never admits a
            /// preparation of a synthetic console, and nothing here or in the confirmation is loosened for that.</summary>
            int Admitted(RecoveryConsole con, EngineContext ctx, Dictionary<string, object> req, AddonChoice addons, ConsoleIdentity id, AdmissionResult adm, Evidence.Hold scope)
            {
                if (req.B("choose"))
                {   // read only: hakchi's version and packages on the data storage, and whether the startup software is the original
                    var ms = con.PrepState(); var cls = Support.Classify(id);
                    var situation = ms.Ok && ms.Hakchi == Preparation.PinnedHakchiVersion ? "hakchi" : ms.Ok && ms.Hakchi == "none" && cls.ActiveIsStock && (!id.Slot68Valid || Preparation.ReturnedToOriginal(id, cls)) ? "original" : "other";
                    addons = Choose("prepare", situation, id, ms.Ok ? ms : null, out var why);
                    // (no add-ons chosen: Cancel, the choice's time ran out, or the window asked to end: nothing was changed)
                    if (addons == null) { Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") } }); PrepEnd(con, scope, true); return 0; }
                    if (why != null) { Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", "refused" }, { "problem", why } }); PrepEnd(con, scope, false); return 1; }
                }
                var (home, hp) = HomeOf(req, addons);
                if (hp != null) { Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", "refused" }, { "problem", hp } }); PrepEnd(con, scope, false); return 1; }
                // "safety": "ask": Install on Console asks before a new backup is made because no earlier one stands for the console now
                if (req.S("safety") == "ask") ctx.AskSafety = why =>
                {
                    Send(new JObj { { "event", "safety-ask" }, { "reason", why } });
                    var a = Next(DateTime.UtcNow + RestoreEngine.ConfirmWindow, "safety-go", "safety-cancel");
                    return a != null && a.S("cmd") == "safety-go";
                };
                var (plan, refused) = Preparation.Prepare(con, ctx, adm, addons, home, scope);
                // (canceled: before the safety backup was asked for, or it was declined; nothing was changed and none was made)
                if (refused != null) { Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", refused.State }, { "problem", refused.Problem } }); PrepEnd(con, scope, refused.State == "canceled"); return refused.State == "canceled" ? 0 : 1; }
                return Reviewed(con, ctx, plan, adm, scope);
            }

            /// <summary>the plan shown to the person, its confirmation awaited and, once confirmed, carried out (Admitted). The engine's
            /// tests call it with a plan they made, as they call Preparation.Execute (no synthetic console gets one); its confirmation
            /// still checks everything it checks in production.</summary>
            int Reviewed(RecoveryConsole con, EngineContext ctx, PrepPlan plan, AdmissionResult adm, Evidence.Hold scope)
            {
                Send(new JObj { { "event", "prep-plan" }, { "plan", plan.ToJson() } });
                if (plan.Refusal != null) { Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", "refused" }, { "problem", plan.Refusal } }); PrepEnd(con, scope, false); return 1; }
                Dictionary<string, object> c = null;
                while (!cancel && DateTime.UtcNow < plan.ExpiresUtc) { WatchSwitch(); if (queue.TryTake(out c, 500)) { if (c == null || c.S("cmd") == "prepare-confirm" || c.S("cmd") == "quit") break; } }
                // not confirmed: Cancel, the plan's time ran out, the console was switched off, or the window asked to end or has gone.
                // Nothing was changed and nothing is left to decide
                if (c == null || c.S("cmd") != "prepare-confirm") { Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") } }); PrepEnd(con, scope, true); return 0; }
                // the admission is checked inside Execute, under the evidence hold and after the plan's own checks (a refused
                // confirmation does not use it up)
                var o = Preparation.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx,
                    hold => Admission.Use(ctx.Settings, adm.TicketId, "prepare", PrepSubject, con.Hwid, ctx.Cancelled, con.Simulated, null, new SessionCapture(plan.CurrentBackup, plan.CurrentSha256, con.SessionId, plan.CurrentArchive?.Proof, plan.CurrentArchive?.ProofRef), hold), scope);
                Send(new JObj { { "event", "result" }, { "operation", "prepare" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "auto_shutdown", o.Done.Contains("ashut") ? plan.AutoShutdown?.Text : null }, { "ui_gone", uiGone } });
                PrepEnd(con, scope, false); return o.Ok ? 0 : 1;
            }

            /// <summary>how a preparation ends, on every way: one diagnostic line with the complete checks it made, answered again and
            /// took from the backup's own worker; the backups it held are let go; then the session's end (AfterOperation). settled: it
            /// was canceled before its confirmation and nothing is left to decide (AfterOperation's own rule)</summary>
            void PrepEnd(RecoveryConsole con, Evidence.Hold scope, bool settled)
            {
                Diagnostic("checks prepare passes=" + scope.Passes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " reused=" + scope.Reused.ToString(System.Globalization.CultureInfo.InvariantCulture) + " carried=" + scope.Carried.ToString(System.Globalization.CultureInfo.InvariantCulture));
                scope.Dispose(); AfterOperation(con, settled);
            }

            // Console Restore: the add-ons changed (MethodEngine; hakchi applies them at the next start)
            int Method(RecoveryConsole con, EngineContext ctx, Dictionary<string, object> req, AddonChoice addons)
            {
                if (req.B("choose"))
                {
                    var (st, id, why0) = MethodEngine.Current(con, ctx);
                    if (why0 != null) { Send(new JObj { { "event", "result" }, { "operation", "method" }, { "state", "refused" }, { "problem", why0 } }); AfterOperation(con); return 1; }
                    addons = Choose("method", "hakchi", id, st, out var why);
                    if (addons == null) { Send(new JObj { { "event", "result" }, { "operation", "method" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") } }); AfterOperation(con); return 0; }
                    if (why != null) { Send(new JObj { { "event", "result" }, { "operation", "method" }, { "state", "refused" }, { "problem", why } }); AfterOperation(con); return 1; }
                }
                var (home, hp) = HomeOf(req, addons);
                if (hp != null) { Send(new JObj { { "event", "result" }, { "operation", "method" }, { "state", "refused" }, { "problem", hp } }); AfterOperation(con); return 1; }
                var (plan, refused) = MethodEngine.Prepare(con, ctx, addons, home);
                if (refused != null) { Send(new JObj { { "event", "result" }, { "operation", "method" }, { "state", refused.State }, { "problem", refused.Problem } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "method-plan" }, { "plan", plan.ToJson() } });
                Dictionary<string, object> c = null;
                while (!cancel && DateTime.UtcNow < plan.ExpiresUtc) { WatchSwitch(); if (queue.TryTake(out c, 500)) { if (c == null || c.S("cmd") == "method-confirm" || c.S("cmd") == "quit") break; } }
                if (c == null || c.S("cmd") != "method-confirm") { Send(new JObj { { "event", "result" }, { "operation", "method" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") }, { "protective", plan.ProtectivePath } }); AfterOperation(con); return 0; }
                var o = MethodEngine.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj { { "event", "result" }, { "operation", "method" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "protective", plan.ProtectivePath }, { "applies", o.Ok ? global::CcsBackup.L10n.Msg.T("workbench.engine_shared.at_the_console_s_next_normal_start") : null }, { "auto_shutdown", o.Done.Contains("ashut") ? plan.AutoShutdown?.Text : null }, { "ui_gone", uiGone } });
                AfterOperation(con); return o.Ok ? 0 : 1;
            }

            // Console Composer's Browse for Firmware: an owner's system image added as a CCS Nucleus choice, or one removed (FirmwareEngine)
            int Firmware(RecoveryConsole con, EngineContext ctx, string op, string id, string label, string file)
            {
                var (plan, refused) = FirmwareEngine.Prepare(con, ctx, op, id, label, file);
                if (refused != null) { Send(new JObj { { "event", "result" }, { "operation", "firmware" }, { "state", refused.State }, { "problem", refused.Problem } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "firmware-plan" }, { "plan", plan.ToJson() } });
                Dictionary<string, object> c = null;
                while (!cancel && DateTime.UtcNow < plan.ExpiresUtc) { WatchSwitch(); if (queue.TryTake(out c, 500)) { if (c == null || c.S("cmd") == "firmware-confirm" || c.S("cmd") == "quit") break; } }
                if (c == null || c.S("cmd") != "firmware-confirm") { Send(new JObj { { "event", "result" }, { "operation", "firmware" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") }, { "protective", plan.ProtectivePath } }); AfterOperation(con); return 0; }
                var o = FirmwareEngine.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj { { "event", "result" }, { "operation", "firmware" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "protective", plan.ProtectivePath }, { "id", plan.Id }, { "ui_gone", uiGone } });
                AfterOperation(con); return o.Ok ? 0 : 1;
            }

            int Return(RecoveryConsole con, EngineContext ctx)
            {
                var (plan, refused) = ReturnEngine.Prepare(con, ctx);
                if (refused != null) { Send(new JObj { { "event", "result" }, { "operation", "return" }, { "state", refused.State }, { "problem", refused.Problem } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "return-plan" }, { "plan", plan.ToJson() } });
                Dictionary<string, object> c = null;
                while (!cancel && DateTime.UtcNow < plan.ExpiresUtc) { WatchSwitch(); if (queue.TryTake(out c, 500)) { if (c == null || c.S("cmd") == "return-confirm" || c.S("cmd") == "quit") break; } }
                if (c == null || c.S("cmd") != "return-confirm") { Send(new JObj { { "event", "result" }, { "operation", "return" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") }, { "protective", plan.ProtectivePath } }); AfterOperation(con); return 0; }
                var o = ReturnEngine.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj { { "event", "result" }, { "operation", "return" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "snapshot", plan.Snapshot }, { "protective", plan.ProtectivePath }, { "ui_gone", uiGone } });
                AfterOperation(con); return o.Ok ? 0 : 1;
            }

            Dictionary<string, object> Next(DateTime until, params string[] cmds)
            {
                Dictionary<string, object> c = null;
                while (!cancel && DateTime.UtcNow < until) { WatchSwitch(); if (queue.TryTake(out c, 500)) { if (c == null || c.S("cmd") == "quit" || cmds.Contains(c.S("cmd"))) return c; } }
                return null;
            }

            int Rescue(RecoveryConsole con, EngineContext ctx)
            {
                RescueDiagnosis dg; ConsoleIdentity id;
                try { id = con.Identify(); dg = RescueEngine.Diagnose(con); }
                catch (ConsoleRefusedException ex) { Send(new JObj { { "event", "result" }, { "operation", "rescue" }, { "state", "refused" }, { "problem", ex.Message } }); AfterOperation(con); return 1; }
                var blocked = RescueEngine.Blocked(dg);   // no repair is offered when the driver did not answer or the two readers disagree
                if (blocked != null) { Send(new JObj { { "event", "result" }, { "operation", "rescue" }, { "state", "refused" }, { "problem", blocked }, { "diagnosis", dg.ToJson() } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "rescue-diagnosis" }, { "console_tag", id.ShortTag }, { "diagnosis", dg.ToJson() }, { "text", dg.Text }, { "damaged", dg.DamagedStages.Cast<object>().ToList() }, { "unreadable", dg.DamagedStages.Where(dg.Unreadable).Cast<object>().ToList() }, { "acknowledgment", dg.DamagedStages.Count > 0 ? RescueEngine.AcknowledgmentFor(dg.DamagedStages, dg) : null } });
                var ch = Next(DateTime.UtcNow + RestoreEngine.ConfirmWindow, "rescue-choose");
                if (ch == null || ch.S("cmd") != "rescue-choose") { Send(new JObj { { "event", "result" }, { "operation", "rescue" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") } }); AfterOperation(con); return 0; }
                var stages = (ch.A("stages") ?? new List<object>()).OfType<string>().ToList();
                var (plan, refused) = RescueEngine.Prepare(con, ctx, ch.S("backup"), stages, ch.S("ack"));
                if (refused != null) { Send(new JObj { { "event", "result" }, { "operation", "rescue" }, { "state", refused.State }, { "problem", refused.Problem } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "rescue-plan" }, { "plan", plan.ToJson() } });
                if (plan.Refusal != null) { Send(new JObj { { "event", "result" }, { "operation", "rescue" }, { "state", "nothing-to-do" }, { "problem", plan.Refusal } }); AfterOperation(con); return 0; }
                var c = Next(plan.ExpiresUtc, "rescue-confirm");
                if (c == null || c.S("cmd") != "rescue-confirm") { Send(new JObj { { "event", "result" }, { "operation", "rescue" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") }, { "protective", plan.ProtectiveArchive?.Path } }); AfterOperation(con); return 0; }
                var o = RescueEngine.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj { { "event", "result" }, { "operation", "rescue" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "protective", plan.ProtectiveArchive?.Path }, { "ui_gone", uiGone } });
                AfterOperation(con); return o.Ok ? 0 : 1;
            }

            /// <summary>Console Composer: one reviewed composition (strict policy: a backup of the console in this session first)</summary>
            int Compose(RecoveryConsole con, EngineContext ctx, Dictionary<string, object> req)
            {
                if (req.S("kind") == "package") return ComposePackage(con, ctx, req.S("package"));
                var items = (req.A("items") ?? new List<object>()).OfType<Dictionary<string, object>>().Select(x => new ComposeItem { SourceBackup = x.S("source"), SourcePath = x.S("path"), TargetPath = x.S("target") }).ToList();
                var (plan, why) = ComposerEngine.Plan(con, ctx, req.S("kind"), items);
                if (plan == null) { Send(new JObj { { "event", "result" }, { "operation", "compose" }, { "state", "refused" }, { "problem", why } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "compose-plan" }, { "plan", plan.ToJson() } });
                if (plan.Refusal != null) { Send(new JObj { { "event", "result" }, { "operation", "compose" }, { "state", "nothing-to-do" }, { "problem", plan.Refusal } }); AfterOperation(con); return 0; }
                var c = Next(plan.ExpiresUtc, "compose-confirm");
                if (c == null || c.S("cmd") != "compose-confirm") { Send(new JObj { { "event", "result" }, { "operation", "compose" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") } }); AfterOperation(con); return 0; }
                var o = ComposerEngine.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj { { "event", "result" }, { "operation", "compose" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "ui_gone", uiGone } });
                AfterOperation(con); return o.Ok ? 0 : 1;
            }

            /// <summary>the Sega Mini menu pictures clean-up: one reviewed removal or put back (strict policy: a backup in this session first)</summary>
            int SegaPicturesOp(RecoveryConsole con, EngineContext ctx, string op, string record)
            {
                var (plan, why) = op == "remove" ? SegaCleanup.PlanRemove(con, ctx) : SegaCleanup.PlanPutBack(con, ctx, record);
                if (plan == null) { Send(new JObj { { "event", "result" }, { "operation", "sega-pictures" }, { "op", op }, { "state", "refused" }, { "problem", why } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "sega-pictures-plan" }, { "plan", plan.ToJson() } });
                if (plan.Refusal != null) { Send(new JObj { { "event", "result" }, { "operation", "sega-pictures" }, { "op", op }, { "state", "nothing-to-do" }, { "problem", plan.Refusal } }); AfterOperation(con); return 0; }
                var c = Next(plan.ExpiresUtc, "sega-pictures-confirm");
                if (c == null || c.S("cmd") != "sega-pictures-confirm") { Send(new JObj { { "event", "result" }, { "operation", "sega-pictures" }, { "op", op }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") } }); AfterOperation(con); return 0; }
                var o = SegaCleanup.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj { { "event", "result" }, { "operation", "sega-pictures" }, { "op", op }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "ui_gone", uiGone } });
                AfterOperation(con); return o.Ok ? 0 : 1;
            }

            // Console Composer: a private restore package applied to the console it names (strict policy, like a composition from backups)
            int ComposePackage(RecoveryConsole con, EngineContext ctx, string package)
            {
                var (plan, why) = PackageComposer.Plan(con, ctx, package);
                if (plan == null) { Send(new JObj { { "event", "result" }, { "operation", "compose" }, { "state", "refused" }, { "problem", why } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "compose-plan" }, { "plan", plan.ToJson() } });
                if (plan.Refusal != null) { Send(new JObj { { "event", "result" }, { "operation", "compose" }, { "state", "nothing-to-do" }, { "problem", plan.Refusal } }); AfterOperation(con); return 0; }
                var c = Next(plan.ExpiresUtc, "compose-confirm");
                if (c == null || c.S("cmd") != "compose-confirm") { Send(new JObj { { "event", "result" }, { "operation", "compose" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") } }); AfterOperation(con); return 0; }
                var o = PackageComposer.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj { { "event", "result" }, { "operation", "compose" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "ui_gone", uiGone } });
                AfterOperation(con); return o.Ok ? 0 : 1;
            }

            /// <summary>HOME Designer: apply one compiled design, or Revert Design (strict policy: a backup of the console in this session first; the
            /// render check on the console's own HOME package before anything is admitted)</summary>
            int HomeDesignOp(RecoveryConsole con, EngineContext ctx, Dictionary<string, object> req)
            {
                DesignApplyPlan plan; string why;
                if (req.S("action") == "revert") (plan, why) = DesignApplyEngine.PlanRevert(con, ctx, req.S("to"));
                else if (req.S("action") == "apply")
                {
                    CcsBackup.Compose.CompiledDesign d = null; why = null;
                    try { d = CcsBackup.Compose.CompiledDesign.Read(req.S("design") ?? ""); } catch (CcsBackup.Compose.ComposeException ex) { why = ex.Message; } catch (IOException ex) { why = ex.Message; }
                    (plan, why) = d == null ? (null, why) : DesignApplyEngine.PlanApply(con, ctx, d, CcsBackup.Compose.HomeRenderers.Find(req.S("renderer")), req.S("pack"));
                }
                else { plan = null; why = global::CcsBackup.L10n.Msg.T("workbench.worker_host.unknown_home_design_action"); }
                if (plan == null) { Send(new JObj { { "event", "result" }, { "operation", "home-design" }, { "state", "refused" }, { "problem", why } }); AfterOperation(con); return 1; }
                Send(new JObj { { "event", "home-design-plan" }, { "plan", plan.ToJson() } });
                if (plan.Refusal != null) { Send(new JObj { { "event", "result" }, { "operation", "home-design" }, { "state", "nothing-to-do" }, { "problem", plan.Refusal } }); AfterOperation(con); return 0; }
                var c = Next(plan.ExpiresUtc, "home-design-confirm");
                if (c == null || c.S("cmd") != "home-design-confirm") { Send(new JObj { { "event", "result" }, { "operation", "home-design" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.nothing_was_changed_3") } }); AfterOperation(con); return 0; }
                var o = DesignApplyEngine.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx);
                Send(new JObj { { "event", "result" }, { "operation", "home-design" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "protective", plan.Protective?.Path }, { "ui_gone", uiGone } });
                AfterOperation(con); return o.Ok ? 0 : 1;
            }

            /// <summary>one Expert Mode / Developer Mode connection: a restore point first, then any number of reviewed change sets (no full
            /// backup per change), until the window ends the session</summary>
            int Files(RecoveryConsole con, EngineContext ctx, string scope)
            {
                // the console model operation the session's restore point protects (ConsoleModel.Refusal): Developer Mode's or Expert Mode's
                string Mode(string sc) => sc == "dev" ? "developer" : "files";
                SessionRestorePoint rp = null; FilePlan plan = null; KernelPlan kplan = null; SystemPlan splan = null; int rc = 0;
                Send(new JObj { { "event", "files-ready" }, { "scope", scope }, { "notice", SessionRestorePoint.NoticeText } });
                while (true)
                {
                    var c = Next(DateTime.UtcNow.AddHours(4), "restore-point", "stat", "files-plan", "files-confirm", "update-restore-point", "kernel-plan", "kernel-confirm", "system-plan", "system-confirm", "end");
                    if (c == null || c.S("cmd") == "quit" || c.S("cmd") == "end") break;
                    try
                    {
                        switch (c.S("cmd"))
                        {
                            case "restore-point":
                                { var (p, why) = RestorePoints.Establish(con, c.S("backup"), ctx.Cancelled, Mode(scope)); if (p != null) rp = p; Send(new JObj { { "event", "restore-point" }, { "ok", p != null }, { "problem", why }, { "point", rp?.ToJson() }, { "banner", rp?.Banner } }); break; }
                            case "update-restore-point":
                                { var (p, why) = RestorePoints.Update(con, ctx, rp, Mode(scope)); rp = p ?? rp; Send(new JObj { { "event", "restore-point" }, { "ok", why == null }, { "problem", why }, { "point", rp?.ToJson() }, { "banner", rp?.Banner } }); break; }
                            case "stat":
                                { var (st, n) = con.FileStat(scope, c.S("path")); Send(new JObj { { "event", "stat" }, { "path", c.S("path") }, { "state", st }, { "bytes", n } }); break; }
                            case "files-plan":
                                {
                                    var changes = new List<FileChange>();
                                    foreach (var x in (c.A("changes") ?? new List<object>()).OfType<Dictionary<string, object>>())
                                        changes.Add(x.S("op") == "del" ? FileChange.Delete(x.S("path")) : FileChange.Put(x.S("path"), File.ReadAllBytes(x.S("from"))));
                                    string why; (plan, why) = FilesEngine.Plan(con, rp, scope, changes, ctx.Cancelled);
                                    Send(plan == null ? new JObj { { "event", "files-plan" }, { "ok", false }, { "problem", why } } : new JObj { { "event", "files-plan" }, { "ok", true }, { "plan", plan.ToJson() } });
                                    break;
                                }
                            case "kernel-plan":
                                {
                                    if (scope != "dev") { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.only_developer_mode_changes_the_startup") } }); break; }
                                    string why; (kplan, why) = DeveloperEngine.PlanKernel(con, rp, File.ReadAllBytes(c.S("from")), ctx.Cancelled);
                                    Send(kplan == null ? new JObj { { "event", "kernel-plan" }, { "ok", false }, { "problem", why } } : new JObj { { "event", "kernel-plan" }, { "ok", true }, { "plan", kplan.ToJson() } });
                                    break;
                                }
                            case "kernel-confirm":
                                {
                                    var o = DeveloperEngine.FlashKernel(con, kplan, c.S("digest"), c.S("nonce"), ctx); kplan = null; rc = o.Ok ? rc : 1;
                                    Send(new JObj { { "event", "files-result" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "banner", rp?.Banner } });
                                    break;
                                }
                            case "system-plan":
                                {
                                    if (scope != "dev") { Send(new JObj { { "event", "error" }, { "text", global::CcsBackup.L10n.Msg.T("workbench.worker_host.only_developer_mode_changes_the_system") } }); break; }
                                    var fi = new FileInfo(c.S("from") ?? ""); string why;
                                    if (!fi.Exists || fi.Length > DeveloperSystem.MaxImageBytes) { splan = null; why = global::CcsBackup.L10n.Msg.T("workbench.worker_host.choose_a_system_image_file_squashfs", "size", Units.Gb(DeveloperSystem.MaxImageBytes)); }
                                    else (splan, why) = DeveloperSystem.Plan(con, rp, File.ReadAllBytes(fi.FullName), fi.Name, ctx.Cancelled);
                                    Send(splan == null ? new JObj { { "event", "system-plan" }, { "ok", false }, { "problem", why } } : new JObj { { "event", "system-plan" }, { "ok", true }, { "plan", splan.ToJson() } });
                                    break;
                                }
                            case "system-confirm":
                                {
                                    var o = DeveloperSystem.Flash(con, splan, c.S("digest"), c.S("nonce"), ctx); splan = null; rc = o.Ok ? rc : 1;
                                    Send(new JObj { { "event", "files-result" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "banner", rp?.Banner } });
                                    break;
                                }
                            case "files-confirm":
                                {
                                    var o = FilesEngine.Execute(con, plan, c.S("digest"), c.S("nonce"), ctx); plan = null; rc = o.Ok ? rc : 1;
                                    Send(new JObj { { "event", "files-result" }, { "state", o.State }, { "problem", o.Problem }, { "done", o.Done }, { "record", o.RecordFile }, { "banner", rp?.Banner } });
                                    break;
                                }
                        }
                    }
                    catch (Exception ex) when (ex is ConsoleRefusedException || ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException)
                    { Send(new JObj { { "event", "error" }, { "text", ex.Message } }); }
                }
                Send(new JObj { { "event", "result" }, { "operation", "files" }, { "state", "ended" }, { "ui_gone", uiGone } });
                AfterOperation(con); return rc;
            }

            /// <summary>Developer Mode's test boot: the console in its boot ROM's USB mode (no console program runs), its hardware id read, a
            /// restore point of that console checked, the reviewed plan, one confirmation, the image sent to its memory once (TestBootEngine).
            /// Nothing follows it on this connection: the image runs the console.</summary>
            int TestBootOp(Dictionary<string, object> req)
            {
                ITestBootTarget t;
                try { t = req.S("console") == "simulated" ? DeveloperTestBoot.OpenSimulated(req.S("folder")) : DeveloperTestBoot.OpenReal(m => Send(new JObj { { "event", "progress" }, { "phase", "connect" }, { "text", m } }), () => cancel); }
                catch (GateClosedException ex) { Send(new JObj { { "event", "result" }, { "operation", "test-boot" }, { "state", "unavailable" }, { "problem", ex.Message } }); return 4; }
                catch (ConsoleRefusedException ex) { Send(new JObj { { "event", "result" }, { "operation", "test-boot" }, { "state", "refused" }, { "problem", ex.Message } }); return 4; }
                catch (OperationCanceledException) { Send(new JObj { { "event", "result" }, { "operation", "test-boot" }, { "state", "canceled" }, { "problem", global::CcsBackup.L10n.Msg.T("workbench.worker_host.nothing_was_sent_to_the_console") } }); return 0; }
                using (t)
                {
                    var ctx = new EngineContext { Settings = loadSettings(), Entry = entry, ToolName = toolName, ToolVersion = toolVersion, Cancelled = () => cancel };
                    ctx.Progress = p => Send(new JObj { { "event", "progress" }, { "phase", p.Phase }, { "text", p.Text }, { "done", p.Done }, { "total", p.Total } });
                    JObj Result(string state, string problem, string record = null) => new JObj { { "event", "result" }, { "operation", "test-boot" }, { "state", state }, { "problem", problem }, { "record", record }, { "ui_gone", uiGone } };
                    ctx.Say("check", global::CcsBackup.L10n.Msg.T("workbench.worker_host.checking_the_restore_point"));
                    var (rp, why) = TestBootEngine.Point(t, req.S("backup"), ctx.Cancelled);
                    if (rp == null) { Send(Result("refused", why)); return 1; }
                    byte[] img = null; string origin = null;
                    if (req.S("class") == TestBootEngine.ImageFile)
                    {
                        var fi = new FileInfo(req.S("image") ?? "");
                        if (!fi.Exists || fi.Length > 64L * 1024 * 1024) { Send(Result("refused", global::CcsBackup.L10n.Msg.T("workbench.engine_shared.choose_a_startup_image_file_an", "size", Units.Gb(64L * 1024 * 1024)))); return 1; }
                        img = File.ReadAllBytes(fi.FullName); origin = fi.Name;
                    }
                    var (plan, pwhy) = TestBootEngine.Plan(t, rp, req.S("class"), img, origin, ctx.Cancelled);
                    if (plan == null) { Send(Result("refused", pwhy)); return 1; }
                    Send(new JObj { { "event", "test-boot-plan" }, { "plan", plan.ToJson() } });
                    var c = Next(plan.ExpiresUtc, "test-boot-confirm");
                    if (c == null || c.S("cmd") != "test-boot-confirm") { Send(Result("canceled", global::CcsBackup.L10n.Msg.T("workbench.worker_host.nothing_was_sent_to_the_console"))); return 0; }
                    var o = TestBootEngine.Execute(t, plan, c.S("digest"), c.S("nonce"), ctx);
                    Send(Result(o.State, o.Problem, o.RecordFile)); return o.Ok ? 0 : 1;
                }
            }

            /// <summary>no other console operation holds the console lock now (an answer that cannot be read: held)</summary>
            static bool ConsoleLockFree() { try { return !ConsoleLock.IsBusy(); } catch { return false; } }

            /// <summary>the window may ask to restart the console into its normal start; nothing else follows an operation. The operation's
            /// last step is done, so its hold on the console's POWER switch ends first; a console that was switched off (then, or while the
            /// session waits here) turns itself off: the window is told ("power-off"), and a restart asked for answers "power_off" instead,
            /// also one that was asked just as the switch was noticed. After an explicit refusal of the restart the session waits on, so
            /// the person can ask again; any other answer ends it.
            /// settled: the operation was canceled before its confirmation and nothing is left to decide (a preparation: Admitted,
            /// Reviewed). Its result has been sent; the session then ends here at once, whether or not the window has closed its input
            /// yet: no wait for the person, no further request to the console (no POWER question, no restart). A console already known to
            /// be switched off is said to be, from what is known (nothing is asked for it). Only a restart the window asked for before
            /// the result is still answered, as after any operation.</summary>
            void AfterOperation(RecoveryConsole con, bool settled = false)
            {
                if (con.Release()) TellOff();
                if (uiGone || quitAsked) { con.Disconnect(); return; }   // the window has gone, or asked to end the session: it ends now
                Dictionary<string, object> c;
                if (settled)
                {
                    var asked = false;
                    while (queue.TryTake(out c, 0)) { if (c == null || c.S("cmd") == "quit") break; if (c.S("cmd") == "finish") { asked = true; break; } }
                    if (!asked)
                    {
                        if (con.PowerOff) TellOff();
                        Diagnostic("op " + (PhaseClock.Word(phasesOp) ?? "-") + " canceled before its confirmation: the session ends, nothing more is asked of the console");
                        con.Disconnect(); return;
                    }
                    if (!AnswerFinish(con)) { con.Disconnect(); return; }
                }
                var until = DateTime.UtcNow.AddMilliseconds(600000);
                while (DateTime.UtcNow < until)
                {
                    var off = con.SwitchedOff(); TellWatch();
                    if (off)
                    {
                        TellOff();
                        while (queue.TryTake(out c, 0)) { if (c == null || c.S("cmd") == "quit") break; if (c.S("cmd") == "finish") { AnswerFinish(con); break; } }
                        break;
                    }
                    if (!queue.TryTake(out c, 500)) continue;
                    until = DateTime.UtcNow.AddMilliseconds(600000);
                    if (c == null || c.S("cmd") == "quit") break;
                    if (c.S("cmd") == "finish" && !AnswerFinish(con)) break;
                }
                con.Disconnect();
            }
        }
    }
}
