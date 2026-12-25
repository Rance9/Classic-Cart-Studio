// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// A USB link whose native calls do not return (GuardedPipe, ClovershellShell): a write the driver never completes, an open that never
// returns, a command whose wait is ended from outside (a cancel or a limit), with and without a write that does not return, and a
// second request while such a write holds the link. Every wait is bounded, the device is released only once no call of it is pending,
// and nothing more is sent on a link that was given up. Only the simulated clovershell device; no USB device of this PC is opened.
using CcsWorker.Shell;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CcsWorker.Tests
{
    /// <summary>a link in front of the simulated device whose writes can be held (a transfer Windows does not complete): the first
    /// write, or the given stdin frame, waits until Unblocked is set</summary>
    sealed class StallPipe : IBulkPipe
    {
        readonly IBulkPipe inner; int stdinFrames;
        public volatile bool BlockWrites; public int BlockAtStdinFrame = -1;
        public readonly ManualResetEventSlim Unblocked = new ManualResetEventSlim(false), WriteHeld = new ManualResetEventSlim(false);
        public volatile bool Disposed;
        public StallPipe(IBulkPipe i) { inner = i; }
        public int Read(byte[] b, int o, int c, int t) => inner.Read(b, o, c, t);
        public void Write(byte[] b, int o, int c, int t)
        {
            bool hold = BlockWrites || c > 4 && b[o] == 12 && Interlocked.Increment(ref stdinFrames) == BlockAtStdinFrame;
            if (hold) { WriteHeld.Set(); Unblocked.Wait(); }
            inner.Write(b, o, c, t);
        }
        public void Dispose() { Disposed = true; inner.Dispose(); }
    }

    static class TransportStallTests
    {
        static bool Within(Func<bool> f, int ms) => SpinWait.SpinUntil(f, ms);
        static Tuple<int, byte[], byte[]> R(int code, string o) => Tuple.Create(code, Encoding.UTF8.GetBytes(o), new byte[0]);

        /// <summary>the transport's limits made short for one test, and put back after it (the stuck mark too)</summary>
        static void Short(Action a)
        {
            int rg = GuardedPipe.ReadGraceMs, wg = GuardedPipe.WriteGraceMs, om = GuardedPipe.OpenMs, rm = GuardedPipe.ReleaseMs;
            int wl = ClovershellShell.WriteLockMs, sl = ClovershellShell.StopLockMs, rj = ClovershellShell.ReaderJoinMs;
            GuardedPipe.ReadGraceMs = 300; GuardedPipe.WriteGraceMs = 200; GuardedPipe.OpenMs = 300; GuardedPipe.ReleaseMs = 300;
            ClovershellShell.WriteLockMs = 600; ClovershellShell.StopLockMs = 300; ClovershellShell.ReaderJoinMs = 2000;
            try { a(); }
            finally
            {
                GuardedPipe.ReadGraceMs = rg; GuardedPipe.WriteGraceMs = wg; GuardedPipe.OpenMs = om; GuardedPipe.ReleaseMs = rm;
                ClovershellShell.WriteLockMs = wl; ClovershellShell.StopLockMs = sl; ClovershellShell.ReaderJoinMs = rj;
                UsbCalls.MarkStuck(null);
            }
        }

        public static void Register()
        {
            T.Add("transport", "a write the driver never completes: stuck within its bound, every later call refused, the device kept until the call ends", () => Short(() =>
            {
                var sim = new SimClovershellDevice(); var p = new StallPipe(sim) { BlockWrites = true };
                int before = UsbCalls.Outstanding;
                var g = GuardedPipe.Over(p);
                var sw = Stopwatch.StartNew(); Exception err = null;
                try { g.Write(new byte[] { 0, 0, 0, 0 }, 0, 4, 0); } catch (Exception ex) { err = ex; }
                long ms = sw.ElapsedMilliseconds;
                T.True(err is TransportStuckException ts && ts.Call == "write", "the write ended as stuck (" + err?.GetType().Name + ")");
                T.True(ms >= GuardedPipe.WriteBound(0) - 100 && ms < GuardedPipe.WriteBound(0) + 3000, "within its bound (" + ms + " ms)");
                T.Eq("write", g.Stuck, "the link is marked stuck at the write");
                T.Eq(before + 1, UsbCalls.Outstanding, "the call is still counted as pending in Windows");
                sw.Restart();
                T.True(Throws<TransportStuckException>(() => g.Write(new byte[4], 0, 4, 0)) && Throws<TransportStuckException>(() => g.Read(new byte[4], 0, 4, 10)) && sw.ElapsedMilliseconds < 200,
                    "a later write and a later read are refused at once, nothing more is sent");
                sw.Restart(); g.Dispose();
                T.True(sw.ElapsedMilliseconds < 2000 && !g.Released && !p.Disposed, "closing it returns, and the device is not released while the call is pending");
                p.Unblocked.Set();
                T.True(Within(() => g.Released && p.Disposed && UsbCalls.Outstanding == before, 3000), "once the call returns, the device is released and nothing is pending");
            }));

            T.Add("transport", "an open that never returns: stuck within its bound; the device opened late is released by its own thread", () => Short(() =>
            {
                var go = new ManualResetEventSlim(false); StallPipe opened = null; int before = UsbCalls.Outstanding;
                var sw = Stopwatch.StartNew(); Exception err = null;
                try { GuardedPipe.Open(() => { go.Wait(); return opened = new StallPipe(new SimClovershellDevice()); }); } catch (Exception ex) { err = ex; }
                T.True(err is TransportStuckException ts && ts.Call == "open" && sw.ElapsedMilliseconds < 2000, "the open ended as stuck within its bound (" + sw.ElapsedMilliseconds + " ms)");
                T.Eq(before + 1, UsbCalls.Outstanding, "the open is still counted as pending");
                go.Set();
                T.True(Within(() => opened != null && opened.Disposed && UsbCalls.Outstanding == before, 3000), "the device that opened after the bound is released, and nothing is pending");
            }));

            T.Add("transport", "a command ended from outside while it waits: ended on the console at once, the reason carried, the link still usable", () => Short(() =>
            {
                var hold = new ManualResetEventSlim(false);
                var d = new SimClovershellDevice(); d.Handler = (c, i) => { if (c == "wait") hold.Wait(10000); return R(0, "ok\n"); };
                using (var s = new ClovershellShell(GuardedPipe.Over(d)))
                {
                    var sw = Stopwatch.StartNew(); Exception err = null;
                    try { s.Execute("wait", null, new MemoryStream(), new MemoryStream(), 600000, () => sw.ElapsedMilliseconds > 300 ? "cancel" : null); } catch (Exception ex) { err = ex; }
                    long ms = sw.ElapsedMilliseconds;
                    T.True(err is ShellStoppedException st && st.Reason == "cancel", "stopped with the reason (" + err?.GetType().Name + ")");
                    T.True(ms < 1500, "at once (" + ms + " ms)");
                    T.True(Within(() => d.Killed.Count == 1, 2000), "the command was ended on the console (EXEC_KILL)");
                    T.True(s.IsOnline, "the link is still usable");
                    var o = new MemoryStream();
                    T.Eq(0, s.Execute("next", null, o, new MemoryStream(), 5000), "the next command runs");
                    T.Eq("ok\n", Encoding.UTF8.GetString(o.ToArray()), "and answers");
                    hold.Set();
                }
            }));

            T.Add("transport", "a command ended from outside while its input's write does not return: the reason within the stop's bound, the link given up, the device kept until the call ends", () => Short(() =>
            {
                var d = new SimClovershellDevice(); d.Handler = (c, i) => { i(); return R(0, "ok\n"); };
                var p = new StallPipe(d) { BlockAtStdinFrame = 3 }; int before = UsbCalls.Outstanding;
                var data = new byte[200 * 1000]; new Random(7).NextBytes(data);
                var s = new ClovershellShell(GuardedPipe.Over(p));
                string stop = null; var sw = Stopwatch.StartNew(); Exception err = null; long ms = 0;
                var th = new Thread(() =>
                {
                    try { s.Execute("cat > /tmp/x", new MemoryStream(data), new MemoryStream(), new MemoryStream(), 600000, () => stop); } catch (Exception ex) { err = ex; }
                    ms = sw.ElapsedMilliseconds;
                }) { IsBackground = true };
                th.Start();
                T.True(p.WriteHeld.Wait(5000), "the third input frame's write is held");
                sw.Restart(); stop = "stalled";
                T.True(th.Join(5000), "the command's wait ended");
                T.True(err is ShellStoppedException st && st.Reason == "stalled", "with its reason (" + err?.GetType().Name + ": " + err?.Message + ")");
                T.True(ms < ClovershellShell.StopLockMs + 1500, "within the stop's bound for the write lock (" + ms + " ms)");
                T.True(!s.IsOnline && s.Stuck == "write", "the link is given up, and says which call did not return (" + s.Stuck + ")");
                T.True(Throws<ShellLostException>(() => s.Execute("next", null, new MemoryStream(), new MemoryStream(), 5000)), "nothing more is sent on it");
                sw.Restart(); s.Dispose();
                T.True(sw.ElapsedMilliseconds < 4000 && !s.Released && !p.Disposed, "closing it returns (" + sw.ElapsedMilliseconds + " ms), the device kept while the write is pending");
                T.True(UsbCalls.Outstanding >= before + 1, "the write is counted as pending");
                p.Unblocked.Set();
                T.True(Within(() => s.Released && p.Disposed && UsbCalls.Outstanding == before, 5000), "once the write returns, the device is released and nothing is pending");
                T.True(!d.Started.Any(x => x.Item2 == "next"), "the console never got another command");
            }));

            T.Add("transport", "a second request while a write does not return: refused as a lost link within the write lock's bound, naming the write", () => Short(() =>
            {
                var d = new SimClovershellDevice(); d.Handler = (c, i) => { i(); return R(0, "ok\n"); };
                var p = new StallPipe(d) { BlockAtStdinFrame = 2 };
                var data = new byte[100 * 1000];
                var s = new ClovershellShell(GuardedPipe.Over(p));
                Exception first = null;
                var th = new Thread(() => { try { s.Execute("cat > /tmp/y", new MemoryStream(data), new MemoryStream(), new MemoryStream(), 600000); } catch (Exception ex) { first = ex; } }) { IsBackground = true };
                th.Start();
                T.True(p.WriteHeld.Wait(5000), "the input's write is held");
                var sw = Stopwatch.StartNew(); Exception second = null;
                try { s.Execute("id", null, new MemoryStream(), new MemoryStream(), 5000); } catch (Exception ex) { second = ex; }
                long ms = sw.ElapsedMilliseconds;
                T.True(second is ShellLostException sl && sl.Stuck == "write", "the second request is refused as a lost link naming the write (" + second?.GetType().Name + ")");
                T.True(ms < ClovershellShell.WriteLockMs + 1500, "within the write lock's bound (" + ms + " ms)");
                T.True(th.Join(5000) && first is ShellLostException, "the first request ends as lost too (" + first?.GetType().Name + ")");
                s.Dispose(); p.Unblocked.Set();
                T.True(Within(() => s.Released, 5000), "the device is released once the write returns");
            }));

            T.Add("transport", "a request with an admission check that waits for the write lock: a cancel while it waits sends nothing, at once", () => Short(() =>
            {
                // (the write holding the lock is slow, not stuck: within its bounds the link stays up while the request waits)
                GuardedPipe.WriteGraceMs = 5000; ClovershellShell.WriteLockMs = 5000;
                var d = new SimClovershellDevice(); d.Handler = (c, i) => { i(); return R(0, "ok\n"); };
                var p = new StallPipe(d) { BlockAtStdinFrame = 2 };
                var s = new ClovershellShell(GuardedPipe.Over(p));
                var th = new Thread(() => { try { s.Execute("cat > /tmp/z", new MemoryStream(new byte[100 * 1000]), new MemoryStream(), new MemoryStream(), 600000); } catch { } }) { IsBackground = true };
                th.Start();
                T.True(p.WriteHeld.Wait(5000), "another request's write holds the write lock");
                bool waiting = false; s.BeforeAdmission = () => waiting = true;
                var sw = Stopwatch.StartNew(); Exception err = null;
                try { s.Execute("next", null, new MemoryStream(), new MemoryStream(), 5000, null, () => sw.ElapsedMilliseconds > 150 ? "cancel" : null, true); } catch (Exception ex) { err = ex; }
                long ms = sw.ElapsedMilliseconds;
                T.True(waiting && err is ShellStoppedException st && st.Reason == "cancel" && !st.Sent, "stopped while it waited, said as not sent (" + err?.GetType().Name + ": " + err?.Message + ")");
                T.True(ms >= 140 && ms < 1000, "as soon as the cancel came, long before the write lock's bound (" + ms + " ms)");
                T.True(s.IsOnline, "the link is still up: only the stopped request was given up");
                T.Eq(1, d.Frames().Count(f => f.Item1 == 9), "the console got one command request only: the request that held the lock");
                s.Dispose(); p.Unblocked.Set();
                T.True(Within(() => s.Released, 5000), "the device is released once the held write returns");
                T.True(!d.Started.Any(x => x.Item2 == "next"), "the console never got the stopped command");
            }));

            T.Add("transport", "a request with an admission check that gives a reason under the write lock: nothing is sent, and the link stays usable", () => Short(() =>
            {
                var d = new SimClovershellDevice(); d.Handler = (c, i) => R(0, "ok\n");
                using (var s = new ClovershellShell(GuardedPipe.Over(d)))
                {
                    Exception err = null;
                    try { s.Execute("start", null, new MemoryStream(), new MemoryStream(), 5000, null, () => "deadline", true); } catch (Exception ex) { err = ex; }
                    T.True(err is ShellStoppedException st && st.Reason == "deadline" && !st.Sent, "refused with the limit's reason, said as not sent (" + err?.GetType().Name + ": " + err?.Message + ")");
                    T.Eq(0, d.Frames().Count(f => f.Item1 == 9), "no command request reached the console");
                    var o = new MemoryStream();
                    T.Eq(0, s.Execute("next", null, o, new MemoryStream(), 5000), "the next command runs");
                    T.Eq("ok\n", Encoding.UTF8.GetString(o.ToArray()), "and answers");
                }
            }));

            T.Add("transport", "a kept request is never ended from here: its silence ends the wait without EXEC_KILL, and a stop is not asked once it is sent", () => Short(() =>
            {
                var hold = new ManualResetEventSlim(false);
                var d = new SimClovershellDevice(); d.Handler = (c, i) => { if (c == "start") hold.Wait(10000); return R(0, "ok\n"); };
                using (var s = new ClovershellShell(GuardedPipe.Over(d)))
                {
                    var sw = Stopwatch.StartNew(); Exception err = null; int asked = 0;
                    try { s.Execute("start", null, new MemoryStream(), new MemoryStream(), 400, null, () => { asked++; return sw.ElapsedMilliseconds > 100 ? "cancel" : null; }, true); } catch (Exception ex) { err = ex; }
                    long ms = sw.ElapsedMilliseconds;
                    T.True(err is ShellTimeoutException, "its silence ends the wait as a timeout, not as a stop (" + err?.GetType().Name + ")");
                    T.True(ms >= 380 && asked == 1, "the stop was asked once, as its admission, and not while it ran (" + ms + " ms, asked " + asked + ")");
                    T.Eq(0, d.Killed.Count, "nothing ended it on the console (no EXEC_KILL)");
                    T.True(s.IsOnline, "the link is still usable");
                    // control: the same silence of a request that is not kept ends it on the console, as before
                    Exception err2 = null;
                    try { s.Execute("start", null, new MemoryStream(), new MemoryStream(), 400); } catch (Exception ex) { err2 = ex; }
                    T.True(err2 is ShellTimeoutException && Within(() => d.Killed.Count == 1, 2000), "a request that is not kept is ended on the console after its silence (EXEC_KILL)");
                    hold.Set();
                }
            }));
        }

        static bool Throws<E>(Action a) where E : Exception { try { a(); return false; } catch (E) { return true; } catch { return false; } }
    }
}
