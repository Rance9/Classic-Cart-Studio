// Classic Cart Studio console transport worker. GPL-3.0-or-later.
// Derived from Hakchi2 CE 3.9.3 SshClient/SshClientWrapper.cs (commit 25bfcfd; GPL-3.0): Connect (SshClient, root, empty password,
// port 22) and Execute (CreateCommand, CommandTimeout, BeginExecute with the output streams, SendData, EndExecute, ExitStatus).
// Modified by Rance9, 2026: constructed only by RealTransports.Open (Gate G1); the input is sent in chunks; SSH.NET exceptions become
// typed shell failures; and the command's end is taken from the pinned SSH.NET (Libraries/SSH.NET, SshCommand.cs) as it really is:
//   - EndExecute reads the stream it was given for the output (its Result: a StreamReader over all of it, as text) and Dispose closes
//     both streams. The library is therefore given this file's own pass-through streams, never the caller's: each block goes on to
//     the caller as it arrives, nothing is kept or decoded here, and the caller's streams are only ever written.
//   - EndExecute sends the end of input (EOF) itself, first thing: nothing else here sends one. When the console has already closed
//     the command's channel (the command ended first), that EOF cannot be sent and EndExecute throws although the command is
//     complete: its output and exit status were delivered before the close, and are used.
//   - ExitStatus stays as it was when the console reports none (a command stopped by a signal): such a command is never a success.
using Renci.SshNet;
using Renci.SshNet.Common;
using System;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace CcsWorker.Shell
{
    /// <summary>The command's channel closed and the console reported no exit status (the command was stopped by a signal, or its end
    /// was not reported): what it did is unknown. Not a lost connection and not a timeout.</summary>
    public sealed class ShellNoExitStatusException : Exception { }

    internal sealed class SshNetSession : ISshSession
    {
        const int NoExitStatus = int.MinValue;   // no command exits with it (an exit status is 0 to 255)
        const int ClosingGraceMs = 1000;         // for the library to finish closing a channel the console closed (its own ChannelCloseTimeout)
        static readonly PropertyInfo ExitStatus = typeof(SshCommand).GetProperty("ExitStatus", BindingFlags.Instance | BindingFlags.Public);

        readonly SshClient client;

        internal SshNetSession(string host, int port)
        {
            client = new SshClient(host, port, "root", "");
            client.Connect();
        }

        public bool IsConnected => client.IsConnected;

        public int Run(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
        {
            try
            {
                using (var o = new PassThrough(stdout)) using (var e = new PassThrough(stderr))
                using (var cmd = client.CreateCommand(command))
                {
                    // SSH.NET's timeout covers the whole command (clovershell's is silence): its input is allowed 100 KB/s on top
                    long size = 0; if (stdin != null) try { size = stdin.Length; } catch (NotSupportedException) { }
                    if (timeoutMs > 0) cmd.CommandTimeout = TimeSpan.FromMilliseconds(timeoutMs + size / 100);
                    if (ExitStatus == null || !ExitStatus.CanWrite) throw new MissingMemberException(typeof(SshCommand).FullName, "ExitStatus");   // (nothing is run)
                    ExitStatus.SetValue(cmd, NoExitStatus, null);
                    var r = cmd.BeginExecute(null, null, o, e);
                    if (stdin != null)
                    {
                        // a command that has ended reads no more input: sending stops, and a wait for room in the console's window
                        // that ran out because it ended is not a timeout
                        var buf = new byte[65536]; int n;
                        try { while (!r.IsCompleted && (n = stdin.Read(buf, 0, buf.Length)) > 0) cmd.SendData(buf, 0, n); }
                        catch (SshOperationTimeoutException) when (r.IsCompleted) { }
                    }
                    try { cmd.EndExecute(r); }
                    catch (InvalidOperationException ex) when (ex.GetType() == typeof(InvalidOperationException) && client.IsConnected &&(r.IsCompleted || r.AsyncWaitHandle.WaitOne(ClosingGraceMs))) { }
                    var failed = o.Failed ?? e.Failed;
                    if (failed != null) ExceptionDispatchInfo.Capture(failed).Throw();   // the caller's stream refused a block: its own failure, never a shortened output
                    if (cmd.ExitStatus == NoExitStatus) throw new ShellNoExitStatusException();
                    return cmd.ExitStatus;
                }
            }
            catch (SshOperationTimeoutException ex) { throw new ShellTimeoutException(global::CcsBackup.L10n.Msg.T("workbench.ssh_net_session.ssh_command_timed_out", "error", ex.Message)); }
            catch (SshConnectionException ex) { throw new ShellLostException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ssh_connection_ended", "error", ex.Message), ex); }
            catch (SocketException ex) { throw new ShellLostException(global::CcsBackup.L10n.Msg.T("workbench.engine_shared.ssh_connection_ended", "error", ex.Message), ex); }
        }

        public void Disconnect() { if (client.IsConnected) client.Disconnect(); }
        public void Dispose() { client.Dispose(); }

        /// <summary>What SSH.NET writes a command's output to: every block is passed on to the caller's stream at once (the caller keeps
        /// its own bound), nothing is held, so a read finds the end at once, and closing it leaves the caller's stream open. After the
        /// first failure of the caller's stream, or once closed, nothing more is passed on.</summary>
        sealed class PassThrough : Stream
        {
            readonly Stream to; readonly object gate = new object(); bool closed;
            public Exception Failed;
            public PassThrough(Stream to) { this.to = to; }
            public override void Write(byte[] b, int o, int c)
            {
                lock (gate) { if (closed || Failed != null || to == null) return; try { to.Write(b, o, c); } catch (Exception ex) { Failed = ex; } }
            }
            public override void Flush()
            {
                lock (gate) { if (closed || Failed != null || to == null) return; try { to.Flush(); } catch (Exception ex) { Failed = ex; } }
            }
            public override int Read(byte[] b, int o, int c) => 0;
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => true;
            public override long Length => 0; public override long Position { get => 0; set => throw new NotSupportedException(); }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { lock (gate) closed = true; base.Dispose(disposing); }
        }
    }
}
