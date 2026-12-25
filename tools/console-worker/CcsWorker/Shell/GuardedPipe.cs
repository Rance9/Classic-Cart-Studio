// Classic Cart Studio console transport worker. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Every native call of a USB link, bounded from outside the call. A transfer through the USB driver is made by the driver library on the
// calling thread and may not return (a request Windows does not complete, an abort that waits for it); a timeout given to the call itself
// is then no limit. Here each direction of the link has its own thread that makes the calls (a lane), and the caller waits for the
// lane's answer for at most the call's own timeout plus a grace. A call that does not answer in that time marks the whole link stuck:
// that call and every later one end with TransportStuckException (an IOException), so the connection is reported lost with its reason,
// and nothing more is sent on it. The call itself goes on in its lane until Windows ends it; UsbCalls counts it, so the program can say
// that a request is still pending in Windows (and is not taken as having ended) until it does.
// Opening the device is bounded the same way (Open). Releasing a link whose lane is stuck does not free what the pending call uses:
// the device is released only once no call of it is outstanding (when the call ends later, its lane releases it then).
using System;
using System.Threading;

namespace CcsWorker.Shell
{
    /// <summary>a native USB call did not return within its bound: the link is not used again, and the call is still pending in Windows</summary>
    public sealed class TransportStuckException : System.IO.IOException
    {
        public readonly string Call;
        public TransportStuckException(string call)
            : base(global::CcsBackup.L10n.Msg.T("workbench.guarded_pipe.stuck", "call", call)) { Call = call; }
    }

    /// <summary>the native USB calls of this program that were made through GuardedPipe and have not returned yet (Windows has not
    /// ended them); the call found stuck most recently; and the last one that completed with data, for the operation's record</summary>
    public static class UsbCalls
    {
        static int outstanding;
        static volatile string stuck, lastDone;
        public static int Outstanding => Volatile.Read(ref outstanding);
        public static string Stuck => stuck;
        public static string LastDone => lastDone;
        internal static void Begin() => Interlocked.Increment(ref outstanding);
        internal static void End(string call, bool data) { Interlocked.Decrement(ref outstanding); if (data) lastDone = call; }
        internal static void MarkStuck(string call) => stuck = call;
        /// <summary>waits up to ms for every pending call to return (the worker before it exits); true when none is left</summary>
        public static bool Drain(int ms)
        {
            var until = Environment.TickCount + ms;
            while (Outstanding > 0) { if (until - Environment.TickCount <= 0) return false; Thread.Sleep(20); }
            return true;
        }
    }

    public sealed class GuardedPipe : IBulkPipe
    {
        /// <summary>the grace beyond a call's own timeout before it counts as stuck, and the bounds of opening and releasing the device
        /// (tests make them short)</summary>
        internal static int ReadGraceMs = 10000, WriteGraceMs = 10000, OpenMs = 30000, ReleaseMs = 10000;
        /// <summary>a write may repeat its transfer (LibUsbBulkPipe: at most ten more tries 100 ms apart): its bound covers them all</summary>
        internal static int WriteBound(int timeoutMs) => 12 * (Math.Max(0, timeoutMs) + 300) + WriteGraceMs;

        /// <summary>one thread that makes one direction's calls, one at a time</summary>
        sealed class Lane
        {
            readonly Thread thread; readonly object gate = new object(); readonly Action idle;
            Func<int> work; string call; int result; Exception error; bool hasWork, done, quit;
            volatile bool busy, late;
            /// <summary>a call is in the native layer (also after its caller stopped waiting for it)</summary>
            public bool Busy => busy;
            public Lane(string name, Action idle) { this.idle = idle; thread = new Thread(Loop) { IsBackground = true, Name = name }; thread.Start(); }

            void Loop()
            {
                while (true)
                {
                    Func<int> w; string c;
                    lock (gate) { while (!hasWork && !quit) Monitor.Wait(gate); if (!hasWork) return; w = work; c = call; hasWork = false; }
                    int r = 0; Exception e = null;
                    try { r = w(); } catch (Exception ex) { e = ex; }
                    UsbCalls.End(c, e == null && r > 0);
                    lock (gate) { result = r; error = e; done = true; busy = false; Monitor.PulseAll(gate); }
                    try { idle(); } catch { }
                }
            }

            /// <summary>the call's result, or TransportStuckException when it did not answer in boundMs (the lane stays busy with it and
            /// takes no other call)</summary>
            public int Call(string what, Func<int> w, int boundMs)
            {
                lock (gate)
                {
                    if (quit) throw new System.IO.IOException(global::CcsBackup.L10n.Msg.T("workbench.guarded_pipe.closed"));
                    if (busy || late) throw new TransportStuckException(what);
                    work = w; call = what; hasWork = true; done = false; busy = true; UsbCalls.Begin(); Monitor.PulseAll(gate);
                    var until = Environment.TickCount + boundMs;
                    while (!done)
                    {
                        int left = until - Environment.TickCount;
                        if (left <= 0 || !Monitor.Wait(gate, left))
                            if (!done) { late = true; UsbCalls.MarkStuck(what); throw new TransportStuckException(what); }
                    }
                    if (error != null) { var e = error; error = null; System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e).Throw(); }
                    return result;
                }
            }

            public void Quit() { lock (gate) { quit = true; Monitor.PulseAll(gate); } }
        }

        readonly IBulkPipe inner;
        readonly Lane readLane, writeLane;
        volatile string stuck;
        volatile bool closing;
        int releasing;
        readonly ManualResetEventSlim releasedEvent = new ManualResetEventSlim(false);
        /// <summary>a call of this link that did not answer in time (null while none did): the link is not used again</summary>
        public string Stuck => stuck;
        /// <summary>true once the device was released; false while a pending call keeps it (it is released when that call returns)</summary>
        public bool Released => releasedEvent.IsSet;

        GuardedPipe(IBulkPipe inner)
        {
            this.inner = inner;
            readLane = new Lane("usb read", Idle); writeLane = new Lane("usb write", Idle);
        }

        /// <summary>opens a device (open: the transport's own constructor, for example new LibUsbBulkPipe()) within OpenMs. A device
        /// that opens after the bound is released by the thread that opened it, and TransportStuckException is thrown here</summary>
        public static GuardedPipe Open(Func<IBulkPipe> open)
        {
            IBulkPipe got = null; Exception err = null; bool late = false, done = false; var gate = new object();
            UsbCalls.Begin();
            var t = new Thread(() =>
            {
                IBulkPipe p = null; Exception e = null;
                try { p = open(); } catch (Exception ex) { e = ex; }
                bool release;
                lock (gate) { got = p; err = e; done = true; release = late; Monitor.PulseAll(gate); }
                if (release && p != null) { try { p.Dispose(); } catch { } }
                UsbCalls.End("open", false);
            }) { IsBackground = true, Name = "usb open" };
            t.Start();
            lock (gate)
            {
                var until = Environment.TickCount + OpenMs;
                while (!done)
                {
                    int left = until - Environment.TickCount;
                    if (left <= 0 || !Monitor.Wait(gate, left))
                        if (!done) { late = true; UsbCalls.MarkStuck("open"); throw new TransportStuckException("open"); }
                }
            }
            if (err != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(err).Throw();
            return new GuardedPipe(got);
        }

        /// <summary>tests: a pipe already opened</summary>
        internal static GuardedPipe Over(IBulkPipe inner) => new GuardedPipe(inner);

        int Guard(Lane lane, string what, Func<int> call, int boundMs)
        {
            var s = stuck; if (s != null) throw new TransportStuckException(s);
            if (closing) throw new System.IO.IOException(global::CcsBackup.L10n.Msg.T("workbench.guarded_pipe.closed"));
            try { return lane.Call(what, call, boundMs); }
            catch (TransportStuckException) { if (stuck == null) stuck = what; throw; }
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
            => Guard(readLane, "read", () => inner.Read(buffer, offset, count, timeoutMs), Math.Max(0, timeoutMs) + ReadGraceMs);

        public void Write(byte[] buffer, int offset, int count, int timeoutMs)
            => Guard(writeLane, "write", () => { inner.Write(buffer, offset, count, timeoutMs); return count; }, WriteBound(timeoutMs));

        // the device is released once closing and no call of it is pending, by whichever thread sees that first (Dispose, or the lane
        // whose late call returns); exactly once
        void Idle() { if (closing) TryRelease(); }
        void TryRelease()
        {
            if (readLane.Busy || writeLane.Busy) return;
            if (Interlocked.Exchange(ref releasing, 1) != 0) return;
            readLane.Quit(); writeLane.Quit();
            UsbCalls.Begin();
            var t = new Thread(() => { try { inner.Dispose(); } catch { } finally { releasedEvent.Set(); UsbCalls.End("release", false); } }) { IsBackground = true, Name = "usb release" };
            t.Start();
        }

        /// <summary>releases the device once no call of it is pending: at once when none is (waiting at most ReleaseMs for the release
        /// itself); otherwise when the last pending call returns (Released stays false until then). Never frees what a pending call uses.</summary>
        public void Dispose()
        {
            if (closing) return;
            closing = true;
            // a call that is still in time (a read with its short timeout) answers on its own: wait for it within its bound
            var until = Environment.TickCount + ReleaseMs;
            while ((readLane.Busy || writeLane.Busy) && stuck == null && until - Environment.TickCount > 0) Thread.Sleep(5);
            TryRelease();
            if (Volatile.Read(ref releasing) == 1 && !releasedEvent.Wait(Math.Max(0, until - Environment.TickCount) + 1000))
            { if (stuck == null) stuck = "release"; UsbCalls.MarkStuck("release"); }
        }

        /// <summary>waits up to ms for the device to be released (a pending call may keep it); true once it is</summary>
        public bool AwaitRelease(int ms) => releasedEvent.Wait(ms);
    }
}
