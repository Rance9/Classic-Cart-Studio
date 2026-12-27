// Classic Cart Studio console backup engine tests: a preparation canceled before its confirmation ends its session at once.
// Copyright (C) 2026 Rance9. GPL-3.0-or-later. Simulated consoles only.
//
// The worker's preparation (WorkerHost.Prepare) shows the add-on choice, may ask before a safety backup, and shows the plan. Each can
// end without a confirmation: Cancel, the plan's time ran out, the safety backup declined, the console switched off. The result then
// says nothing was changed, and nothing is left to decide, so the session ends at once (AfterOperation, settled): it does not wait for
// the window to close its input, and it asks the console nothing more (no POWER question, no restart). A restart the window asked for
// before the result is still answered, and a confirmed plan is still followed by the usual wait for the person.
//
// Driven through the worker's own code from the add-on choice on (Admitted) and from the plan on (Reviewed), on a simulated console
// behind a shell that records every request. Admission.Admit never admits a preparation of a synthetic console (no genuine stock
// kernel), so the admission and the plan are made by the test, as in the "evidence-phases" group; nothing in the worker is loosened for
// that. The moment the result is sent, the console program's last POWER answer is made 2.1 seconds old, so a POWER question would be
// due then, and the window's input ends only seconds later, as when its program closes the input late.
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsBackup.Library;
using CcsWorker.Shell;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        /// <summary>what one session did, in order: each request to the console ("console ccsbr power"), each event to the window
        /// ("event result canceled") and the local disconnection ("disconnect")</summary>
        sealed class SessionTrace
        {
            readonly List<string> lines = new List<string>(); readonly object gate = new object();
            public void Add(string l) { lock (gate) lines.Add(l); }
            public List<string> Lines { get { lock (gate) return lines.ToList(); } }
            /// <summary>everything after the first result</summary>
            public List<string> AfterResult() { var l = Lines; int i = l.FindIndex(x => x.StartsWith("event result", StringComparison.Ordinal)); return i < 0 ? new List<string>() : l.Skip(i + 1).ToList(); }
            /// <summary>the requests to the console after the first result</summary>
            public List<string> AskedAfterResult() => AfterResult().Where(x => x.StartsWith("console ", StringComparison.Ordinal)).ToList();
        }

        /// <summary>a simulated console's shell that records every request. Its POWER answer is a console's that watches the switch's
        /// line ("watching 359 table"), or, once Off is set, the console program's own "switched off" (status 75)</summary>
        sealed class TracedShell : IConsoleShell
        {
            readonly IConsoleShell inner; readonly SessionTrace trace; public volatile bool Off;
            public TracedShell(IConsoleShell inner, SessionTrace trace) { this.inner = inner; this.trace = trace; }
            public string Kind => inner.Kind;
            public bool IsOnline => inner.IsOnline;
            public void Disconnect() { trace.Add("disconnect"); inner.Disconnect(); }
            public void Dispose() => inner.Dispose();
            static void Put(Stream s, string t) { var b = Encoding.UTF8.GetBytes(t); s.Write(b, 0, b.Length); }
            public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
            {
                var helper = RecoveryConsole.Helper + " ";
                trace.Add("console " + (command.StartsWith(helper, StringComparison.Ordinal) ? "ccsbr " + command.Substring(helper.Length) : command));
                if (command == RecoveryConsole.Helper + " power")
                {
                    if (Off) { Put(stderr, "the console was switched off\n"); return RecoveryConsole.PowerOffStatus; }
                    Put(stdout, "watching 359 table\n"); return 0;
                }
                return inner.Execute(command, stdin, stdout, stderr, timeoutMs);
            }
        }

        /// <summary>the worker's output to the window: one event per line, each into the trace and to the test's own handler, which
        /// runs before the worker goes on</summary>
        sealed class EventSink : Stream
        {
            readonly SessionTrace trace; readonly Action<Dictionary<string, object>> onEvent; readonly MemoryStream partial = new MemoryStream();
            public readonly List<Dictionary<string, object>> Events = new List<Dictionary<string, object>>();
            public EventSink(SessionTrace trace, Action<Dictionary<string, object>> onEvent) { this.trace = trace; this.onEvent = onEvent; }
            public override void Write(byte[] b, int o, int c)
            {
                for (int i = o; i < o + c; i++)
                {
                    if (b[i] != (byte)'\n') { partial.WriteByte(b[i]); continue; }
                    var line = Encoding.UTF8.GetString(partial.ToArray()); partial.SetLength(0);
                    Dictionary<string, object> ev; try { ev = Json.Parse(line); } catch (FormatException) { continue; }
                    lock (Events) Events.Add(ev);
                    trace.Add("event " + ev.S("event") + (ev.S("state") != null ? " " + ev.S("state") : ""));
                    onEvent?.Invoke(ev);
                }
            }
            public List<Dictionary<string, object>> Of(string kind) { lock (Events) return Events.Where(e => e.S("event") == kind).ToList(); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { } public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
            public override long Seek(long o, SeekOrigin k) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException();
        }

        /// <summary>one worker session in this process, on a simulated console opened as the worker opens it and identified; its
        /// preparation is run from the add-on choice on (Admitted) or from the plan on (Reviewed)</summary>
        sealed class PrepSession
        {
            static readonly Type T = typeof(WorkerHost).GetNestedType("Session", BindingFlags.NonPublic);
            const BindingFlags I = BindingFlags.NonPublic | BindingFlags.Instance;
            public readonly SessionTrace Trace = new SessionTrace(); public readonly EventSink Output; public readonly QueueStream Input = new QueueStream();
            public readonly object Session; public readonly RecoveryConsole Con; public readonly TracedShell Shell; public readonly EngineContext Ctx; public readonly ConsoleIdentity Id;
            readonly Thread reader; readonly UTF8Encoding enc = new UTF8Encoding(false); int ended;
            public readonly Stopwatch Clock = Stopwatch.StartNew();
            /// <summary>when (Clock) the first result was sent, the window's input ended and the operation returned (-1: not yet)</summary>
            public long ResultAt = -1, EofAt = -1, ReturnedAt = -1;
            /// <summary>the window's answers to an event (none: null); what it sends just as the result is sent, before the worker goes on
            /// (AtResult); how long after the result its input ends (EofAfterResultMs)</summary>
            public Func<Dictionary<string, object>, JObj[]> Answer; public JObj AtResult; public int EofAfterResultMs = 3000;

            public PrepSession(string folder, Settings s)
            {
                Output = new EventSink(Trace, OnEvent);
                SimulatedConsole.Boot(folder, RecoveryImages.IdOf(ImageKind.Prepare).id, RecoveryImages.ProfileOf(ImageKind.Prepare));
                Shell = new TracedShell(new SimulatedConsole(folder), Trace);
                Con = new RecoveryConsole(Shell, RecoveryImages.ProfileOf(ImageKind.Prepare), true);
                Session = T.GetConstructors()[0].Invoke(new object[] { Input, Output, "tests", "CcsBackup.Tests", "test", (Func<Settings>)(() => s) });
                T.GetField("current", I).SetValue(Session, Con);
                T.GetField("phasesOp", I).SetValue(Session, "prepare-plan");
                Ctx = (EngineContext)T.GetMethod("Ctx", I).Invoke(Session, new object[] { Con, ImageKind.Prepare, folder });
                Id = Con.Identify();
                reader = new Thread(() => { try { T.GetMethod("ReadLoop", I).Invoke(Session, null); } catch (TargetInvocationException) { } }) { IsBackground = true, Name = "test window requests" };
                reader.Start();
            }

            void Line(JObj j) { var b = enc.GetBytes(WorkerHost.RequestLine(j) + "\n"); Input.Write(b, 0, b.Length); }
            BlockingCollection<Dictionary<string, object>> Queue => (BlockingCollection<Dictionary<string, object>>)T.GetField("queue", I).GetValue(Session);

            void OnEvent(Dictionary<string, object> ev)
            {
                if (ev.S("event") == "result" && ResultAt < 0)
                {
                    ResultAt = Clock.ElapsedMilliseconds;
                    typeof(RecoveryConsole).GetField("askedUtc", I).SetValue(Con, DateTime.UtcNow.AddMilliseconds(-2100));   // a POWER question is due now
                    if (AtResult != null)
                    {   // the window's request reaches the session's queue before the worker goes on
                        int before = Queue.Count; Line(AtResult);
                        var until = Clock.ElapsedMilliseconds + 5000; while (Queue.Count <= before && Clock.ElapsedMilliseconds < until) Thread.Sleep(5);
                    }
                    var after = EofAfterResultMs;
                    new Thread(() => { Thread.Sleep(after); EndInput(); }) { IsBackground = true }.Start();
                }
                var a = Answer?.Invoke(ev); if (a != null) foreach (var j in a) Line(j);
            }

            void EndInput() { if (Interlocked.Exchange(ref ended, 1) == 1) return; EofAt = Clock.ElapsedMilliseconds; Trace.Add("input ended"); Input.End(); }

            /// <summary>one of the preparation's own methods; returns its exit code (the exception it raised, if any, is passed on)</summary>
            public int Run(string method, params object[] args)
            {
                try { return (int)T.GetMethod(method, I).Invoke(Session, args); }
                catch (TargetInvocationException ex) { throw new Exception(method + ": " + ex.InnerException?.GetType().Name + ": " + ex.InnerException?.Message, ex.InnerException); }
                finally { ReturnedAt = Clock.ElapsedMilliseconds; Trace.Add("returned"); }
            }

            /// <summary>the worker's last report, as its Run makes it once the operation has returned; then the window's input ends</summary>
            public void Exiting(int code) { T.GetMethod("Exiting", I).Invoke(Session, new object[] { "prepare", code }); EndInput(); reader.Join(5000); }

            public Dictionary<string, object> Result => Output.Of("result").FirstOrDefault();
            public string Shown => string.Join(" | ", Trace.Lines);
        }

        static bool OpenForWriting(string file)
        {
            try { using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } return true; }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }

        /// <summary>the plan made by the test (PlanMadeHere) with another end of its confirmation window; its digest is the engine's own again</summary>
        static PrepPlan ExpiringIn(PrepPlan p, int ms)
        {
            p.ExpiresUtc = DateTime.UtcNow.AddMilliseconds(ms);
            p.Digest = (string)typeof(Preparation).GetMethod("DigestOf", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { p });
            return p;
        }

        public static void CanceledEnd()
        {
            const string G = "canceled-end ";
            var s = SettingsIn(NewDir("canceled-end"), true);
            var c = Console_("modified-noorig", HwidA, Path.Combine(Fx, "data-modern.img"), SmallDataLayout);
            var b = Backup(c, s);
            Check(b.Ok && b.PrimaryPath != null && b.Verification != null, G + "a backup of the simulated console (" + b.State + " " + b.Problem + ")");
            if (!b.Ok || b.PrimaryPath == null) return;
            var nothing = Txt("workbench.engine_shared.nothing_was_changed_3");
            var dev = DevState(c);   // the simulated console's storage (its write log also lists a restart it was asked for)
            var lines = new List<string>(); var keepSink = WorkerHost.DiagnosticSink;
            WorkerHost.DiagnosticSink = l => { lock (lines) lines.Add(l); };
            List<string> Diag() { lock (lines) return lines.ToList(); }
            try
            {
                PrepPlan PlanFor(PrepSession r) => PlanMadeHere(r.Con, r.Id, BoundArchive.From("baseline backup", b.PrimaryPath, b.Verification), BoundArchive.From("backup made just now", b.PrimaryPath, b.Verification, r.Con.SessionId));
                // the same for every way the preparation ends before its confirmation: the result, then no request to the console, the
                // session disconnected at once, without waiting for the window's input to end, then the worker's last report
                void Settled(PrepSession r, int rc, string how, string state = "canceled")
                {
                    var res = r.Result; var asked = r.Trace.AskedAfterResult(); var after = r.Trace.AfterResult();
                    Console.WriteLine("     trace (" + how + "): " + r.Shown);
                    Check(rc == 0 && res != null && res.S("operation") == "prepare" && res.S("state") == state && (res.S("problem") ?? "").Contains(nothing),
                        G + how + ": the result says canceled, nothing was changed (" + res?.S("state") + ": " + res?.S("problem") + ")");
                    Check(asked.Count == 0, G + how + ": after the result, no request to the console (" + (asked.Count == 0 ? "none" : string.Join(", ", asked)) + ")");
                    Check(after.FirstOrDefault() == "disconnect" && r.EofAt < 0 && r.ReturnedAt - r.ResultAt < 1500,
                        G + how + ": the session disconnects right after the result, before the window's input ended (" + (r.ReturnedAt - r.ResultAt) + " ms; " + string.Join(", ", after) + ")");
                    r.Exiting(rc);
                    var ex = r.Output.Of("exiting").FirstOrDefault(); var tail = r.Trace.AfterResult();
                    Check(ex != null && ex.L("io_pending") == 0 && tail.Count(x => x.StartsWith("console ", StringComparison.Ordinal)) == 0 && tail.IndexOf("event exiting") > tail.IndexOf("disconnect"),
                        G + how + ": then the worker's last report, still with nothing asked of the console (" + string.Join(", ", tail) + ")");
                }

                // 1. Cancel while the plan waits for its confirmation
                {
                    var r = new PrepSession(c, s); var plan = PlanFor(r);
                    r.Answer = ev => ev.S("event") == "prep-plan" ? new[] { new JObj { { "cmd", "cancel" } } } : null;
                    var scope = Evidence.Hold.Open(b.PrimaryPath);
                    bool heldWhileShown = !OpenForWriting(b.PrimaryPath);
                    int before = Diag().Count;
                    var rc = r.Run("Reviewed", r.Con, r.Ctx, plan, MadeUp(b.PrimaryPath), scope);
                    var d = Diag().Skip(before).ToList();
                    Check(r.Output.Of("prep-plan").Count == 1 && r.Trace.Lines.IndexOf("console ccsbr power") >= 0 && r.Trace.Lines.IndexOf("console ccsbr power") < r.Trace.Lines.IndexOf("event result canceled"),
                        G + "the plan is shown and, while it waits, the console's POWER switch is asked about as before");
                    Settled(r, rc, "Cancel at the plan");
                    Check(heldWhileShown && OpenForWriting(b.PrimaryPath), G + "the backup the plan relied on is held while the plan is shown and let go when it ends");
                    Check(d.Any(l => l.Contains(" checks prepare passes=")) && d.Any(l => l.Contains(" op prepare-plan canceled before its confirmation: the session ends, nothing more is asked of the console")),
                        G + "the diagnostic output says how the preparation ended (" + string.Join(" / ", d.Select(l => l.Substring(25))) + ")");
                }

                // 2. the plan's time ran out (no answer)
                {
                    var r = new PrepSession(c, s); var plan = ExpiringIn(PlanFor(r), 1500);
                    var rc = r.Run("Reviewed", r.Con, r.Ctx, plan, MadeUp(b.PrimaryPath), new Evidence.Hold());
                    Settled(r, rc, "the plan's time ran out");
                }

                // 3. the console switched off while the plan waits: the window is told once, and the result says so
                {
                    var r = new PrepSession(c, s); var plan = PlanFor(r); r.Shell.Off = true;
                    var rc = r.Run("Reviewed", r.Con, r.Ctx, plan, MadeUp(b.PrimaryPath), new Evidence.Hold());
                    var res = r.Result;
                    Check(r.Con.PowerOff && r.Output.Of("power-off").Count == 1 && res != null && res.B("power_off") && (res.S("problem") ?? "").Contains(ConsolePowerOffException.Text),
                        G + "switched off at the plan: one power-off event, and the result gives that reason (" + res?.S("problem") + ")");
                    Settled(r, rc, "switched off at the plan");
                }

                // 4. a restart the window asked for just as the canceled result was sent: answered, and nothing else is asked
                {
                    var r = new PrepSession(c, s); var plan = PlanFor(r);
                    r.Answer = ev => ev.S("event") == "prep-plan" ? new[] { new JObj { { "cmd", "cancel" } } } : null;
                    r.AtResult = new JObj { { "cmd", "finish" } };
                    var rc = r.Run("Reviewed", r.Con, r.Ctx, plan, MadeUp(b.PrimaryPath), new Evidence.Hold());
                    var asked = r.Trace.AskedAfterResult(); var fin = r.Output.Of("finished").FirstOrDefault();
                    Console.WriteLine("     trace (restart asked with the result): " + r.Shown);
                    Check(rc == 0 && r.Result?.S("state") == "canceled" && asked.SequenceEqual(new[] { "console ccsbr finish" }) && fin != null && fin.B("restarting") && r.EofAt < 0,
                        G + "a restart asked as the canceled result was sent: exactly one request, the restart, answered (" + string.Join(", ", asked) + "; restarting=" + fin?.B("restarting") + ")");
                    r.Exiting(rc);
                }

                // 5. a confirmed plan: refused by its admission before any write, then the usual wait for the person, unchanged
                {
                    var r = new PrepSession(c, s); var plan = PlanFor(r);
                    r.Answer = ev => ev.S("event") == "prep-plan" ? new[] { new JObj { { "cmd", "prepare-confirm" }, { "digest", ev.O("plan").S("digest") }, { "nonce", ev.O("plan").S("nonce") } } } : null;
                    var logged = LogOf(c);
                    var rc = r.Run("Reviewed", r.Con, r.Ctx, plan, MadeUp(b.PrimaryPath), new Evidence.Hold());
                    var res = r.Result; var asked = r.Trace.AskedAfterResult();
                    Console.WriteLine("     trace (confirmed): " + r.Shown);
                    Check(rc == 1 && res != null && res.S("state") == "refused" && LogOf(c).SequenceEqual(logged) && DevState(c) == dev, G + "a confirmed plan whose admission is refused: refused before any write (" + res?.S("problem") + ")");
                    Check(r.EofAt > 0 && r.ReturnedAt >= r.EofAt && asked.Count >= 1 && asked.All(x => x == "console ccsbr power"),
                        G + "after a confirmation the session waits for the window as before, and asks about the POWER switch meanwhile (" + string.Join(", ", asked) + "; ended " + (r.ReturnedAt - r.ResultAt) + " ms after the result)");
                    r.Exiting(rc);
                }

                // 6. the add-on choice canceled (Install on Console's own add-on pages)
                {
                    var r = new PrepSession(c, s);
                    r.Answer = ev => ev.S("event") == "addon-state" ? new[] { new JObj { { "cmd", "cancel" } } } : null;
                    var rc = r.Run("Admitted", r.Con, r.Ctx, new Dictionary<string, object> { { "choose", true } }, null, r.Id, MadeUp(b.PrimaryPath), new Evidence.Hold());
                    Check(r.Output.Of("addon-state").Count == 1, G + "the add-on choice is shown");
                    Settled(r, rc, "the add-on choice canceled");
                }

                // 7. the safety backup declined: the console changed since its newest backup, so none stands for it, and the window says no
                {
                    Poke(c, "nandd", 8192, 9); dev = DevState(c);
                    int count = History.List(s).Count;
                    var r = new PrepSession(c, s);
                    r.Answer = ev => ev.S("event") == "safety-ask" ? new[] { new JObj { { "cmd", "safety-cancel" } } } : null;
                    var rc = r.Run("Admitted", r.Con, r.Ctx, new Dictionary<string, object> { { "safety", "ask" } }, null, r.Id, MadeUp(b.PrimaryPath), new Evidence.Hold());
                    Check(r.Output.Of("safety-ask").Count == 1 && History.List(s).Count == count, G + "the safety backup is asked for and declined: none is made");
                    Settled(r, rc, "the safety backup declined");
                }
                Check(DevState(c) == dev && LogOf(c).SequenceEqual(new[] { "finish (restart)" }), G + "nothing of this was written to the simulated console's storage; its log has only the one restart asked for (" + string.Join(", ", LogOf(c)) + ")");
            }
            finally { WorkerHost.DiagnosticSink = keepSink; }
            GoneConsole(c); GoneBackups(s);
        }
    }
}
