// Classic Cart Studio console transport worker. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Derived from Hakchi2 CE 3.9.3 ISystemShell.cs (25bfcfd; GPL-3.0): the one shell call everything uses, with streams and a timeout.
// Modified by Rance9, 2026: only Execute/IsOnline/Disconnect/Kind remain; failures are typed (timeout, connection lost).
// Changes of 2026-12-24, Copyright (C) 2026 Rance9, GPL-3.0-or-later: a shell that can end a command it is waiting for (IStoppableShell,
// ShellStoppedException); a lost connection says whether a USB request of it is still pending in Windows (ShellLostException.Stuck);
// a request is admitted only when, at the moment it would be sent, nothing says it must not be (its admission check, asked while it
// waits for the right to send and again just before it is sent; ShellStoppedException.Sent says it was never sent); a request can be
// kept (never ended from here once sent, also not when it is silent).
using System;
using System.IO;

namespace CcsWorker.Shell
{
    public interface IConsoleShell : IDisposable
    {
        string Kind { get; }
        bool IsOnline { get; }
        /// <summary>Runs one shell command; returns its exit code. timeoutMs: the longest silence allowed (0: none).</summary>
        int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs);
        void Disconnect();
    }

    /// <summary>a shell whose wait for a command can be ended from outside: stop is asked while the command runs (often); when it gives
    /// a reason, the command is ended on the console (the same way a silence timeout ends it) and ShellStoppedException carries the
    /// reason. Only for a command that changes nothing that matters when it is ended part way (a read, or a file into the console's RAM)</summary>
    public interface IStoppableShell : IConsoleShell
    {
        int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs, Func<string> stop);
        /// <summary>Execute with an admission check: admit is asked while the request waits for the right to send and once more at the
        /// moment it would be sent (under the same lock as the send); when it gives a reason the request is not sent at all and
        /// ShellStoppedException (Sent false) carries the reason. stop, as above, once it was sent (null: it is not ended from outside).
        /// keep: once sent, the request is never ended from here: not by a stop and not when it is silent past timeoutMs (the silence
        /// is reported as ShellTimeoutException, and nothing is sent to it)</summary>
        int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs, Func<string> stop, Func<string> admit, bool keep);
    }

    public class ShellException : Exception { public ShellException(string m) : base(m) { } public ShellException(string m, Exception inner) : base(m, inner) { } }
    /// <summary>a command that did not finish in time. Kind says which wait ran out, when the shell knows it: "accept" (the console did
    /// not take the request), "silence" (it took it, and then said nothing for longer than the command's limit); null otherwise</summary>
    public sealed class ShellTimeoutException : ShellException
    {
        public readonly string Kind;
        public ShellTimeoutException(string m, string kind = null) : base(m) { Kind = kind; }
    }
    public sealed class ShellLostException : ShellException
    {
        public ShellLostException(string m) : base(m) { }
        public ShellLostException(string m, Exception inner) : base(m, inner) { }
        /// <summary>the USB call that did not return when the connection was lost (it may still be pending in Windows), or null</summary>
        public string Stuck { get { for (var e = InnerException; e != null; e = e.InnerException) if (e is TransportStuckException t) return t.Call; return null; } }
    }
    /// <summary>the wait for a command was ended from outside (IStoppableShell): Reason is what ended it ("cancel", "deadline", ...)</summary>
    public sealed class ShellStoppedException : ShellException
    {
        public readonly string Reason;
        /// <summary>false: the request was never sent (its admission check gave the reason); true: it was sent and its wait was ended</summary>
        public readonly bool Sent;
        public ShellStoppedException(string reason, string m, bool sent = true) : base(m) { Reason = reason; Sent = sent; }
    }
}
