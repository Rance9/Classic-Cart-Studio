// Classic Cart Studio console transport worker. GPL-3.0-or-later.
// Derived from Hakchi2 CE 3.9.3 Clovershell/ClovershellConnection.cs and Clovershell/ExecConnection.cs (commit 25bfcfd; GPL-3.0;
// clusterrr and the Hakchi2 CE / Team Shinkansen authors): the frame format (command, argument, 16-bit length, data), the command codes,
// kill-all and drain at connect, PING/PONG, EXEC_NEW_REQ matched by command text, 8 KiB stdin frames with the flow-status back-off, the
// empty stdin frame as end of input, EXEC_RESULT as the exit code.
// Modified by Rance9, 2026: the USB device is behind IBulkPipe (opened only by RealTransports, Gate G1); a byte-stream packet parser in
// place of LibUsbDotNet's DataReceived event; no telnet shell listener and no background reconnect; a silent command is told apart from
// a silent console by a ping (timeout versus connection lost); the command on a timeout is killed (EXEC_KILL); stdin is bounded by
// the flow reports the reader has applied (at most 64 KiB sent since the last one: past that the sender asks for a report and waits for
// it, where upstream backs off only once a report has arrived, so a late reader let it send everything); a wait (for a report, or for
// a full queue to drain) never gives up and sends more: a console that stops reporting or draining is ended by the command's silence
// timeout, measured from the last data actually sent; the sender stops when the command ends for any reason (result, timeout or lost
// connection). A command's end is marked at the device boundary (under the write lock, the same step that writes its EXEC_KILL), and
// every frame for one command (data, end of input, status request, the end of input after a read error) is written only if the command
// is still live when the lock is taken: a read, pause or lock wait that completes after the end writes nothing, so nothing reaches a
// stopped command or a later command the console gives the same id.
// Changes of 2026-12-24, Copyright (C) 2026 Rance9, GPL-3.0-or-later: silence is measured on a monotonic clock; the write lock is taken
// within a bound (WriteLockMs: a write that holds it longer is a stuck link, reported lost, never waited for without end); a command's
// wait can be ended from outside (IStoppableShell: the command is ended on the console as a silence timeout ends it, and the reason is
// ShellStoppedException); a connection lost because a USB call did not return carries that call (ShellLostException.Stuck); a link that
// fails while it opens is released; Dispose ends the reader first and releases the device after it (GuardedPipe releases it only once no
// call of it is pending: Released says whether that has happened); a command ended from outside gives up the write lock after
// StopLockMs (a write that holds it longer does not return: the connection is given up); a request with an admission check is sent
// only if that check, asked while it waits for the write lock and again under that lock at the moment of sending, gives no reason (a
// cancel or a limit that arrives while it waits sends nothing); a kept request is never ended from here once sent (no EXEC_KILL for a
// stop or for its silence).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace CcsWorker.Shell
{
    public sealed class ClovershellShell : IStoppableShell
    {
        internal enum Cmd : byte
        {
            PING = 0, PONG = 1, SHELL_NEW_REQ = 2, SHELL_NEW_RESP = 3, SHELL_IN = 4, SHELL_OUT = 5, SHELL_CLOSED = 6, SHELL_KILL = 7, SHELL_KILL_ALL = 8,
            EXEC_NEW_REQ = 9, EXEC_NEW_RESP = 10, EXEC_PID = 11, EXEC_STDIN = 12, EXEC_STDOUT = 13, EXEC_STDERR = 14, EXEC_RESULT = 15, EXEC_KILL = 16,
            EXEC_KILL_ALL = 17, EXEC_STDIN_FLOW_STAT = 18, EXEC_STDIN_FLOW_STAT_REQ = 19
        }
        public const int MaxPayload = 0xFFFF;   // the frame's 16-bit length
        const int StdinChunk = 8 * 1024;
        internal const int MaxUnreported = 64 * 1024;   // stdin sent since the last flow report the reader applied; past it the sender waits for one
        /// <summary>the longest wait for the write lock: a write holds it at most its own bounded transfer (GuardedPipe), so a longer wait
        /// is a stuck link (tests make it short)</summary>
        internal static int WriteLockMs = 40000;
        /// <summary>the longest wait for the write lock when a command's wait is ended from outside (a cancel or a limit): a write that
        /// holds it longer does not return, and the connection is then given up (the command is over either way; nothing more is sent)</summary>
        internal static int StopLockMs = 2000;
        static long Now => Stopwatch.GetTimestamp();
        static double MsSince(long t) => (Stopwatch.GetTimestamp() - t) * 1000.0 / Stopwatch.Frequency;

        sealed class Exec
        {
            public readonly string Command; public readonly Stream Stdin, Stdout, Stderr;
            public volatile int Id = -1; public volatile bool Finished; public int Result; public volatile int StdinQueue;
            long lastData = Now; public long LastData { get => Interlocked.Read(ref lastData); set => Interlocked.Exchange(ref lastData, value); }
            public volatile Exception StdinError; public volatile bool StdinDone;
            public volatile bool Ended;   // set under writeLock (End): stopped, or Execute has returned or thrown; no frame for it follows
            public readonly object Flow = new object(); public int Unreported;   // Unreported under Flow; a flow report sets it to 0 and wakes the sender
            public Exec(string c, Stream i, Stream o, Stream e) { Command = c; Stdin = i; Stdout = o; Stderr = e; }
        }

        readonly IBulkPipe pipe;
        readonly object writeLock = new object();
        readonly List<Exec> pending = new List<Exec>();
        readonly Exec[] execs = new Exec[256];
        readonly Thread reader;
        volatile bool online, closing;
        volatile byte[] lastPong;
        volatile string lostWhy;
        volatile Exception lostCause;
        int dropped;   // command frames not written because their command had ended (tests wait on it instead of sleeping)
        internal int DroppedFrames => Volatile.Read(ref dropped);
        internal Action BeforeCommandWrite;   // tests only: called before a command frame waits for the write lock

        public string Kind => "clovershell";
        public bool IsOnline => online;
        /// <summary>the USB call that did not return (the link was lost because of it, and it may still be pending in Windows), or null</summary>
        public string Stuck => (pipe as GuardedPipe)?.Stuck ?? (lostCause as TransportStuckException)?.Call;
        /// <summary>after Disconnect: whether the device has been released (a pending USB call keeps it until Windows ends that call)</summary>
        public bool Released => !(pipe is GuardedPipe g) || g.Released;

        public ClovershellShell(IBulkPipe pipe)
        {
            this.pipe = pipe ?? throw new ArgumentNullException(nameof(pipe));
            online = true;
            try
            {
                Write(Cmd.SHELL_KILL_ALL, 0, null, 0, 0);   // upstream: kill all other sessions and drop all output
                Write(Cmd.EXEC_KILL_ALL, 0, null, 0, 0);
                var drain = new byte[65536];
                for (int i = 0; i < 256 && pipe.Read(drain, 0, drain.Length, 50) > 0; i++) { }
                reader = new Thread(ReadLoop) { IsBackground = true, Name = "clovershell reader" };
                reader.Start();
            }
            catch (Exception ex)
            {
                Dispose();   // the device is released (once no call of it is pending)
                if (ex is ShellException) throw;
                throw new ShellLostException(global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.console_s_usb_connection_ended", "error", ex.Message), ex);
            }
            if (Ping(1500) < 0) { var why = lostWhy; var cause = lostCause; Dispose(); throw new ShellLostException(why ?? global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.clovershell_did_not_answer_a_ping"), cause); }
        }

        void Lose(string why, Exception cause = null) { if (lostWhy == null) { lostWhy = why; lostCause = cause; } online = false; }
        ShellLostException Lost(string fallbackKey) => new ShellLostException(lostWhy ?? global::CcsBackup.L10n.Msg.T(fallbackKey), lostCause);

        // the write lock, taken within WriteLockMs; a longer wait is a link whose write does not return: lost, with that as its cause
        void TakeWriteLock() { if (!Monitor.TryEnter(writeLock, WriteLockMs)) LockStuck(); }
        void LockStuck()
        {
            var stuck = new TransportStuckException("write");
            Lose(global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.writing_to_the_console_failed", "error", stuck.Message), stuck);
            throw Lost("workbench.clovershell_shell.clovershell_is_offline");
        }

        void ReadLoop()
        {
            var buf = new byte[65536]; var acc = new byte[4 * 65536]; int n = 0;
            try
            {
                while (!closing)
                {
                    int got = pipe.Read(buf, 0, buf.Length, 100);
                    if (got <= 0) continue;
                    if (n + got > acc.Length) Array.Resize(ref acc, Math.Max(acc.Length * 2, n + got));
                    Buffer.BlockCopy(buf, 0, acc, n, got); n += got;
                    int pos = 0;
                    while (n - pos >= 4)
                    {
                        int len = acc[pos + 2] | acc[pos + 3] << 8;
                        if (n - pos < 4 + len) break;
                        Proceed((Cmd)acc[pos], acc[pos + 1], acc, pos + 4, len);
                        pos += 4 + len;
                    }
                    if (pos > 0) { Buffer.BlockCopy(acc, pos, acc, 0, n - pos); n -= pos; }
                }
            }
            catch (Exception ex) { if (!closing) Lose(global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.console_s_usb_connection_ended", "error", ex.Message), ex); }
        }

        void Proceed(Cmd cmd, byte arg, byte[] data, int pos, int len)
        {
            Exec c;
            switch (cmd)
            {
                case Cmd.PONG:
                    var p = new byte[len]; Buffer.BlockCopy(data, pos, p, 0, len); lastPong = p; break;
                case Cmd.EXEC_NEW_RESP:
                    var text = Encoding.UTF8.GetString(data, pos, len);
                    lock (pending)
                    {
                        c = pending.LastOrDefault(x => x.Command == text && x.Id < 0);
                        if (c == null) break;
                        pending.Remove(c); execs[arg] = c; c.Id = arg;
                    }
                    break;
                case Cmd.EXEC_STDOUT:
                    c = execs[arg]; if (c == null) break;
                    c.Stdout?.Write(data, pos, len); c.LastData = Now; break;
                case Cmd.EXEC_STDERR:
                    c = execs[arg]; if (c == null) break;
                    c.Stderr?.Write(data, pos, len); c.LastData = Now; break;
                case Cmd.EXEC_RESULT:
                    c = execs[arg]; if (c == null || len < 1) break;
                    c.Result = data[pos]; c.Finished = true; break;
                case Cmd.EXEC_STDIN_FLOW_STAT:
                    c = execs[arg]; if (c == null || len < 8) break;
                    lock (c.Flow) { c.StdinQueue = data[pos] | data[pos + 1] << 8 | data[pos + 2] << 16 | data[pos + 3] << 24; c.Unreported = 0; Monitor.PulseAll(c.Flow); }
                    break;
            }
        }

        void Write(Cmd cmd, byte arg, byte[] data, int pos, int len)
        {
            if (!online) throw Lost("workbench.clovershell_shell.clovershell_is_offline");
            if (len > MaxPayload) throw new ArgumentException("a clovershell frame carries at most 65,535 bytes");
            var b = new byte[len + 4];
            b[0] = (byte)cmd; b[1] = arg; b[2] = (byte)(len & 0xFF); b[3] = (byte)(len >> 8 & 0xFF);
            if (len > 0) Buffer.BlockCopy(data, pos, b, 4, len);
            TakeWriteLock();
            try { pipe.Write(b, 0, b.Length, 1000); }
            catch (Exception ex) { Lose(global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.writing_to_the_console_failed", "error", ex.Message), ex); throw new ShellLostException(lostWhy, ex); }
            finally { Monitor.Exit(writeLock); }
        }

        // A frame for one command, written only if the command is still live when the write lock is taken (End marks the end under the
        // same lock), so a read, pause or lock wait that completes after the end sends nothing; false when it was not written.
        bool WriteFor(Exec c, Cmd cmd, byte[] data, int pos, int len)
        {
            BeforeCommandWrite?.Invoke();
            TakeWriteLock();
            try
            {
                if (c.Ended || c.Finished || c.Id < 0 || execs[c.Id] != c) { Interlocked.Increment(ref dropped); return false; }
                Write(cmd, (byte)c.Id, data, pos, len);
                return true;
            }
            finally { Monitor.Exit(writeLock); }
        }

        // Ends a command at the device boundary: from here on WriteFor writes nothing for it; with kill, EXEC_KILL is its last frame.
        void End(Exec c, bool kill, int lockMs = -1)
        {
            try
            {
                if (c.Ended) return;   // (its end is already marked: nothing more is written for it)
                if (!online) { c.Ended = true; return; }   // (the link is lost: nothing can be written for it, and nothing is waited for)
                // (never accepted: no id, so nothing can be written for it and no input sender exists; a request stopped while it waited
                // for the write lock must not wait for that lock again here)
                if (c.Id < 0) { c.Ended = true; return; }
                if (!Monitor.TryEnter(writeLock, lockMs < 0 ? WriteLockMs : lockMs)) { c.Ended = true; LockStuck(); }   // (the command is over either way)
                try
                {
                    if (c.Ended) return;
                    c.Ended = true;
                    if (kill && c.Id >= 0) Write(Cmd.EXEC_KILL, (byte)c.Id, null, 0, 0);
                }
                finally { Monitor.Exit(writeLock); }
            }
            finally { lock (c.Flow) Monitor.PulseAll(c.Flow); }   // a sender waiting for a report stops now
        }

        /// <summary>Round trip in milliseconds, or -1 when the console does not answer.</summary>
        public int Ping(int timeoutMs = 1000)
        {
            var data = new byte[4]; new Random().NextBytes(data); lastPong = null;
            var t0 = Now;
            try { Write(Cmd.PING, 0, data, 0, 4); } catch (ShellLostException) { return -1; }
            while (MsSince(t0) < timeoutMs)
            {
                var p = lastPong;
                if (p != null && p.SequenceEqual(data)) return (int)MsSince(t0);
                if (!online) return -1;
                Thread.Sleep(5);
            }
            return -1;
        }

        public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs) => Execute(command, stdin, stdout, stderr, timeoutMs, null, null, false);

        /// <summary>Execute, whose wait also ends when stop gives a reason: the command is ended on the console (EXEC_KILL, as a silence
        /// timeout ends it) and ShellStoppedException carries the reason. stop is asked about every 5 ms while the command runs, and as
        /// its admission check before it is sent (a reason then: nothing is sent).</summary>
        public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs, Func<string> stop) => Execute(command, stdin, stdout, stderr, timeoutMs, stop, stop, false);

        /// <summary>the longest single wait for the write lock while a request with an admission check waits for it (the check is asked
        /// between two)</summary>
        const int AdmitSliceMs = 10;
        /// <summary>tests only: called before a request with an admission check waits for the write lock</summary>
        internal Action BeforeAdmission;

        /// <summary>Execute with its admission check (IStoppableShell): admit is asked while the request waits for the write lock (every
        /// AdmitSliceMs; the wait is bounded by WriteLockMs as every write's) and once more under that lock immediately before
        /// EXEC_NEW_REQ is written: a reason means nothing is written (ShellStoppedException, Sent false). keep: once sent, the command
        /// is never ended from here (stop is not asked, and its silence past timeoutMs is ShellTimeoutException without EXEC_KILL)</summary>
        public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs, Func<string> stop, Func<string> admit, bool keep)
        {
            if (keep) stop = null;
            if (!online) throw Lost("workbench.clovershell_shell.clovershell_is_offline");
            var text = Encoding.UTF8.GetBytes(command);
            if (text.Length > MaxPayload) throw new ArgumentException("the command is longer than one clovershell frame");
            var c = new Exec(command, stdin, stdout, stderr);
            lock (pending) pending.Add(c);
            Thread stdinThread = null;
            try
            {
                if (admit == null) Write(Cmd.EXEC_NEW_REQ, 0, text, 0, text.Length);
                else Admit(admit, text);
                var t0 = Now;
                while (c.Id < 0)
                {
                    Thread.Sleep(5);
                    if (!online) throw Lost("workbench.clovershell_shell.clovershell_went_offline");
                    if (MsSince(t0) > 2500) throw new ShellTimeoutException(global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.console_did_not_accept_the_command"), "accept");
                    var early = stop?.Invoke(); if (early != null) throw Stopped(early);   // (not accepted yet: a later acceptance finds nothing waiting)
                }
                c.LastData = Now;
                if (stdin != null) { stdinThread = new Thread(() => StdinLoop(c)) { IsBackground = true, Name = "clovershell stdin" }; stdinThread.Start(); }
                while (!c.Finished)
                {
                    Thread.Sleep(5);
                    if (!online) throw Lost("workbench.clovershell_shell.clovershell_went_offline");
                    if (c.StdinError is ShellLostException le) throw le;
                    var why = c.Finished ? null : stop?.Invoke();
                    if (why != null) { try { End(c, kill: true, StopLockMs); } catch (ShellLostException) { } throw Stopped(why); }
                    if (timeoutMs > 0 && !c.Finished && MsSince(c.LastData) > timeoutMs)
                    {
                        if (Ping(1000) < 0) { Lose(global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.console_stopped_answering")); throw Lost("workbench.clovershell_shell.console_stopped_answering"); }
                        try { End(c, kill: !keep); } catch (ShellLostException) { }   // (a kept command: nothing is sent to it, it is only no longer waited for)
                        throw new ShellTimeoutException(global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.command_was_silent_for_longer_than", "timeout_ms", timeoutMs.ToString()), "silence");
                    }
                }
                stdinThread?.Join(2000);
                if (c.StdinError != null) throw new ShellException(global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.reading_the_command_s_input_failed", "error", c.StdinError.Message), c.StdinError);
                return c.Result;
            }
            finally
            {
                End(c, kill: false);   // before the id is released, so a send still in progress cannot reach a command reusing it
                lock (pending) { pending.Remove(c); if (c.Id >= 0 && execs[c.Id] == c) execs[c.Id] = null; }
            }
        }

        static ShellStoppedException Stopped(string why, bool sent = true) => new ShellStoppedException(why, global::CcsBackup.L10n.Msg.T("workbench.clovershell_shell.stopped", "reason", why), sent);

        /// <summary>EXEC_NEW_REQ, written only if admit gives no reason at the moment it is written: asked between short waits for the
        /// write lock (a cancel or a limit while another write holds it) and once more with the lock held. Monitor is reentrant, so
        /// Write takes the same lock again inside it</summary>
        void Admit(Func<string> admit, byte[] text)
        {
            BeforeAdmission?.Invoke();
            var w0 = Now;
            while (!Monitor.TryEnter(writeLock, AdmitSliceMs))
            {
                var why = admit(); if (why != null) throw Stopped(why, false);
                if (!online) throw Lost("workbench.clovershell_shell.clovershell_is_offline");
                if (MsSince(w0) > WriteLockMs) LockStuck();
            }
            try
            {
                var why = admit(); if (why != null) throw Stopped(why, false);
                Write(Cmd.EXEC_NEW_REQ, 0, text, 0, text.Length);
            }
            finally { Monitor.Exit(writeLock); }
        }

        bool Sending(Exec c) => online && !c.Finished && !c.Ended;

        void StdinLoop(Exec c)
        {
            try
            {
                var buffer = new byte[StdinChunk];
                while (Sending(c))
                {
                    int l = c.Stdin.Read(buffer, 0, buffer.Length);   // may return after the command ended: WriteFor then sends nothing
                    if (l <= 0) break;
                    if (!WriteFor(c, Cmd.EXEC_STDIN, buffer, 0, l)) return;
                    c.LastData = Now;
                    bool behind; lock (c.Flow) { c.Unreported += l; behind = c.Unreported >= MaxUnreported; }
                    if (behind && !AwaitReport(c)) return;
                    if (c.StdinQueue > 32 * 1024)
                    {
                        while (c.StdinQueue > 16 * 1024)   // nothing more until the queue drains (upstream's 50 ms polling)
                        {
                            Thread.Sleep(50);
                            if (!WriteFor(c, Cmd.EXEC_STDIN_FLOW_STAT_REQ, null, 0, 0)) return;   // ended during the pause: not even a status request
                        }
                        c.LastData = Now;   // the queue drained: progress again
                    }
                }
                if (!WriteFor(c, Cmd.EXEC_STDIN, null, 0, 0)) return;   // end of input
                if (c.StdinQueue > 0) { Thread.Sleep(50); WriteFor(c, Cmd.EXEC_STDIN_FLOW_STAT_REQ, null, 0, 0); }
                c.StdinDone = true;
            }
            catch (Exception ex)
            {
                c.StdinError = ex;
                if (!(ex is ShellLostException)) try { WriteFor(c, Cmd.EXEC_STDIN, null, 0, 0); } catch (ShellLostException) { }   // end the input so a live command ends
            }
        }

        // More than MaxUnreported has been sent since the last flow report the reader applied (the reports are late, or the console sends
        // them only when asked): ask for one and wait until the reader applies one (it wakes this at once; the request is repeated every
        // 50 ms, upstream's polling pace). Never gives up to send more: true once a report is applied; false when the command ended (End
        // wakes it; Execute's silence timeout ends a console that never reports); a lost connection throws.
        bool AwaitReport(Exec c)
        {
            while (true)
            {
                if (!WriteFor(c, Cmd.EXEC_STDIN_FLOW_STAT_REQ, null, 0, 0)) return false;
                lock (c.Flow) { if (c.Unreported < MaxUnreported || (Monitor.Wait(c.Flow, 50) && c.Unreported < MaxUnreported)) return true; }
            }
        }

        public void Disconnect() { Dispose(); }

        /// <summary>the longest wait for the reader to end before the device is released (its read is bounded: GuardedPipe)</summary>
        internal static int ReaderJoinMs = 12000;

        /// <summary>ends the connection: the reader first (it ends after its current read), then no write in progress (the write lock),
        /// then the device is released. A USB call that is still pending keeps the device until Windows ends it (Released).</summary>
        public void Dispose()
        {
            if (closing) return;
            closing = true; online = false; if (lostWhy == null) lostWhy = "disconnected";
            if (reader != null && Thread.CurrentThread != reader) reader.Join(ReaderJoinMs);
            // (a write in progress: GuardedPipe itself releases the device only once no call of it is pending, so it is not waited for here)
            bool locked = Monitor.TryEnter(writeLock, pipe is GuardedPipe ? 0 : WriteLockMs);
            try { pipe.Dispose(); } catch { }
            finally { if (locked) Monitor.Exit(writeLock); }
        }
    }
}
