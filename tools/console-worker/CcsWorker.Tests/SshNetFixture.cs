// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// A scripted SSH server end for the worker's real SSH session (SshNetSession) and the pinned SSH.NET's own command and channel code.
// Nothing here opens a socket or reaches a device: an SshClient that is never connected is given, in place of its network session, a
// stand-in that carries the SSH connection protocol's messages (RFC 4254) as their real bytes between the library and ServerEnd below.
// SshClient.CreateCommand, SshCommand (BeginExecute, SendData, EndExecute, Result, ExitStatus, Dispose), ChannelSession and Channel
// run as the worker ships them; key exchange, encryption and the socket are the only parts absent. The server end answers each
// command from the test's script in the order a server sends: output, error output, exit-status (or exit-signal, or neither), EOF,
// CLOSE. It models message order and flow control, not a particular server program.
using CcsWorker.Shell;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Messages;
using Renci.SshNet.Messages.Connection;
using Renci.SshNet.Messages.Transport;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;

namespace CcsWorker.Tests
{
    /// <summary>What the scripted server does with one command.</summary>
    sealed class SshReply
    {
        public byte[] Out = new byte[0], Err = new byte[0];
        /// <summary>the output, made from the input the command read (a write that prints the hash of what it stored)</summary>
        public Func<byte[], byte[]> OutFor;
        /// <summary>the exit-status sent; null: none</summary>
        public int? Exit = 0;
        /// <summary>an exit-signal of this name is sent in place of an exit status (the command was stopped by a signal)</summary>
        public string Signal;
        /// <summary>false: the command reads its input to the end and ends after the client's end of input (the usual order).
        /// true: it ends at once, reading no input, and its channel is closed before the client goes on.</summary>
        public bool EndsFirst;
        /// <summary>the command ends when its first input arrives and reads no more (a write that fails part way): the client's
        /// remaining input finds the server's window shut</summary>
        public bool EndsAtFirstInput;
        /// <summary>the command reads its input and never ends</summary>
        public bool Hang;
        /// <summary>the connection ends after half of the output</summary>
        public bool Drop;
        public int Packet = 16384;
        public static SshReply Text(string o, int exit = 0, string e = "") => new SshReply { Out = Encoding.UTF8.GetBytes(o), Err = Encoding.UTF8.GetBytes(e), Exit = exit };
    }

    sealed class SshServerEnd : IDisposable
    {
        public Func<string, SshReply> Script = c => new SshReply();
        /// <summary>what the server grants for the client's input: its window and its largest packet</summary>
        public uint Window = 24576, Packet = 32768;
        /// <summary>more than this many bytes of command text in an exec request ends the whole connection, as the Dropbear in hakchi's image
        /// (2018.76) does: it reads the command with buf_getstring, which exits on "String too long" past 9,000 bytes. 0: no limit</summary>
        public int ExecLimit;
        public readonly List<string> Wire = new List<string>();        // every message, in order: "C EXEC", "S DATA 16", "C EOF", ...
        public readonly List<string> Commands = new List<string>();
        public readonly List<string> Violations = new List<string>();  // messages a server would end the connection for
        public byte[] LastInput = new byte[0];
        public Exception ServerFault;
        public readonly SshClient Client;
        public readonly ISshSession Session;

        const uint ServerChannel = 7;
        readonly object transparent; readonly Type waitResult;
        readonly Dictionary<string, Delegate> handlers = new Dictionary<string, Delegate>();
        readonly SemaphoreLight semaphore = new SemaphoreLight(10);
        readonly ManualResetEvent exceptionHandle = new ManualResetEvent(false), listenerCompleted = new ManualResetEvent(false);
        readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        readonly object idle = new object(); int pending;
        readonly Thread thread;
        volatile bool connected = true, settle; Exception exception; uint nextChannel;
        // the one command channel
        uint clientChannel; SshReply plan; MemoryStream input; bool reading, serverClosed, clientClosed, open;

        public SshServerEnd(int sessionTimeoutMs = 5000)
        {
            Client = new SshClient("127.0.0.1", 22, "root", "");   // never connected: its session is the stand-in below
            Client.ConnectionInfo.Timeout = TimeSpan.FromMilliseconds(sessionTimeoutMs);
            var iface = typeof(SshClient).Assembly.GetType("Renci.SshNet.ISession", true);
            waitResult = typeof(SshClient).Assembly.GetType("Renci.SshNet.WaitResult", true);
            transparent = new Stand(iface, this).GetTransparentProxy();
            typeof(BaseClient).GetProperty("Session", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(Client, transparent, null);
            // the worker's own session class around that client (its constructor connects to a console: not run)
            var s = FormatterServices.GetUninitializedObject(typeof(SshNetSession));
            typeof(SshNetSession).GetField("client", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(s, Client);
            Session = (ISshSession)s;
            thread = new Thread(Loop) { IsBackground = true, Name = "scripted SSH server end" }; thread.Start();
        }

        public int Count(string wire) { lock (Wire) return Wire.Count(w => w == wire || w.StartsWith(wire + " ", StringComparison.Ordinal)); }
        public string WireText() { lock (Wire) return string.Join(", ", Wire); }

        // ---------------------------------------------------------------- the server's one thread (the client's message listener)
        void Post(Action a) { lock (idle) pending++; try { queue.Add(a); } catch (InvalidOperationException) { lock (idle) { pending--; Monitor.PulseAll(idle); } } }
        void Loop()
        {
            foreach (var a in queue.GetConsumingEnumerable())
            {
                try { a(); } catch (Exception ex) { ServerFault = ServerFault ?? ex; }
                lock (idle) { pending--; Monitor.PulseAll(idle); }
            }
        }
        void WaitIdle() { lock (idle) { var until = DateTime.UtcNow.AddSeconds(10); while (pending > 0 && DateTime.UtcNow < until) Monitor.Wait(idle, 200); } }
        void Log(string w) { lock (Wire) Wire.Add(w); }

        // ---------------------------------------------------------------- client to server: the message's own bytes
        void FromClient(byte[] p)
        {
            var r = new Rd(p); byte type = r.Byte();
            switch (type)
            {
                case 90:
                {
                    var kind = r.Str(); clientChannel = r.U32(); r.U32(); r.U32();
                    Log("C OPEN " + kind);
                    plan = null; input = new MemoryStream(); reading = false; serverClosed = clientClosed = false; open = true;
                    ToClient<ChannelOpenConfirmationMessage>("ChannelOpenConfirmationReceived", new Wr(91).U32(clientChannel).U32(ServerChannel).U32(Window).U32(Packet), "S OPEN-CONFIRMATION");
                    break;
                }
                case 98:
                {
                    Recipient(r, "REQUEST"); var name = r.Str(); bool reply = r.Bool();
                    if (name != "exec") { Log("C REQUEST " + name); if (reply) ToClient<ChannelFailureMessage>("ChannelFailureReceived", new Wr(100).U32(clientChannel), "S FAILURE"); break; }
                    var text = r.Bin(); var command = Encoding.UTF8.GetString(text); lock (Commands) Commands.Add(command);
                    if (ExecLimit > 0 && text.Length > ExecLimit) { Log("C EXEC " + text.Length + " bytes, past the server's limit"); DropConnection(); break; }
                    Log("C EXEC");
                    plan = Script(command) ?? new SshReply(); settle = plan.EndsFirst;
                    if (reply) ToClient<ChannelSuccessMessage>("ChannelSuccessReceived", new Wr(99).U32(clientChannel), "S SUCCESS");
                    if (plan.EndsFirst) Finish(); else reading = true;
                    break;
                }
                case 94:
                {
                    Recipient(r, "DATA"); var d = r.Bin(); Log("C DATA " + d.Length);
                    if (reading && plan.EndsAtFirstInput) { input.Write(d, 0, d.Length); reading = false; Finish(); }
                    else if (reading) { input.Write(d, 0, d.Length); ToClient<ChannelWindowAdjustMessage>("ChannelWindowAdjustReceived", new Wr(93).U32(clientChannel).U32((uint)d.Length), "S WINDOW-ADJUST"); }
                    break;
                }
                case 96:
                    Recipient(r, "EOF"); Log("C EOF");
                    if (reading && !plan.Hang) { reading = false; Finish(); }
                    break;
                case 97:
                    Recipient(r, "CLOSE"); Log("C CLOSE"); clientClosed = true;
                    if (!serverClosed) { serverClosed = true; ToClient<ChannelCloseMessage>("ChannelCloseReceived", new Wr(97).U32(clientChannel), "S CLOSE"); }
                    open = false;
                    break;
                case 93: Recipient(r, "WINDOW-ADJUST"); Log("C WINDOW-ADJUST"); break;
                case 99: Recipient(r, "SUCCESS"); Log("C SUCCESS"); break;
                case 100: Recipient(r, "FAILURE"); Log("C FAILURE"); break;
                default: Log("C MESSAGE " + type); Violations.Add("message " + type + " is not part of a command"); break;
            }
        }

        void Recipient(Rd r, string what)
        {
            uint ch = r.U32();
            if (ch != ServerChannel) Violations.Add(what + " for channel " + ch + ", not the server's " + ServerChannel);
            else if (!open) Violations.Add(what + " for a channel that is closed");
            else if (clientClosed) Violations.Add(what + " after the client's CLOSE");
        }

        void Finish()
        {
            LastInput = input.ToArray();
            var o = plan.OutFor != null ? plan.OutFor(LastInput) : plan.Out;
            int size = Math.Max(1, plan.Packet), stop = plan.Drop ? o.Length / 2 : o.Length;
            for (int at = 0; at < stop; at += size)
                ToClient<ChannelDataMessage>("ChannelDataReceived", new Wr(94).U32(clientChannel).Bin(o, at, Math.Min(size, stop - at)), "S DATA " + Math.Min(size, stop - at));
            if (plan.Drop) { DropConnection(); return; }
            for (int at = 0; at < plan.Err.Length; at += size)
                ToClient<ChannelExtendedDataMessage>("ChannelExtendedDataReceived", new Wr(95).U32(clientChannel).U32(1).Bin(plan.Err, at, Math.Min(size, plan.Err.Length - at)), "S EXTENDED-DATA " + Math.Min(size, plan.Err.Length - at));
            if (plan.Signal != null)
                ToClient<ChannelRequestMessage>("ChannelRequestReceived", new Wr(98).U32(clientChannel).Str("exit-signal").Bool(false).Str(plan.Signal).Bool(false).Str("").Str(""), "S EXIT-SIGNAL");
            else if (plan.Exit != null)
                ToClient<ChannelRequestMessage>("ChannelRequestReceived", new Wr(98).U32(clientChannel).Str("exit-status").Bool(false).U32((uint)plan.Exit.Value), "S EXIT-STATUS " + plan.Exit.Value);
            ToClient<ChannelEofMessage>("ChannelEofReceived", new Wr(96).U32(clientChannel), "S EOF");
            serverClosed = true;
            ToClient<ChannelCloseMessage>("ChannelCloseReceived", new Wr(97).U32(clientChannel), "S CLOSE");
        }

        void DropConnection()
        {
            Log("S (connection ended)"); connected = false;
            exception = new SshConnectionException("An established connection was aborted by the server.", DisconnectReason.ConnectionLost);
            exceptionHandle.Set();
            Raise("ErrorOccured", new ExceptionEventArgs(exception)); Raise("Disconnected", EventArgs.Empty);
        }

        // ---------------------------------------------------------------- server to client: parsed by the library from the bytes
        void ToClient<M>(string evt, Wr w, string log) where M : Message, new()
        {
            var p = w.Bytes(); Log(log);
            var m = new M(); m.Load(p, 1, p.Length - 1);
            Raise(evt, new MessageEventArgs<M>(m));
        }

        void Raise(string evt, object args)
        {
            Delegate d; lock (handlers) handlers.TryGetValue(evt, out d);
            try { d?.DynamicInvoke(transparent, args); } catch (TargetInvocationException ex) { ServerFault = ServerFault ?? ex.InnerException; }
        }

        // ---------------------------------------------------------------- the session the library sees
        object Call(IMethodCallMessage c, out object[] outArgs)
        {
            var a = c.Args; outArgs = null; var n = c.MethodName;
            if (n.StartsWith("add_", StringComparison.Ordinal)) { lock (handlers) { handlers.TryGetValue(n.Substring(4), out var d); handlers[n.Substring(4)] = Delegate.Combine(d, (Delegate)a[0]); } return null; }
            if (n.StartsWith("remove_", StringComparison.Ordinal)) { lock (handlers) { handlers.TryGetValue(n.Substring(7), out var d); handlers[n.Substring(7)] = Delegate.Remove(d, (Delegate)a[0]); } return null; }
            switch (n)
            {
                case "get_ConnectionInfo": return Client.ConnectionInfo;
                case "get_IsConnected": return connected;
                case "get_SessionSemaphore": return semaphore;
                case "get_MessageListenerCompleted": return listenerCompleted;
                case "CreateChannelSession":
                    return Activator.CreateInstance(typeof(SshClient).Assembly.GetType("Renci.SshNet.Channels.ChannelSession", true), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                                                    new object[] { transparent, nextChannel++, (uint)0x7FFFFFFF, (uint)(64 * 1024) }, null);   // Session.CreateChannelSession's own values
                case "SendMessage": Send((Message)a[0]); return null;
                case "TrySendMessage": try { Send((Message)a[0]); return true; } catch (SshException) { return false; }
                case "WaitOnHandle": Wait((WaitHandle)a[0], a.Length > 1 ? (TimeSpan)a[1] : Client.ConnectionInfo.Timeout); return null;
                case "TryWait":
                {
                    int i = WaitHandle.WaitAny(new[] { exceptionHandle, listenerCompleted, (WaitHandle)a[0] }, (TimeSpan)a[1]);
                    if (a.Length > 2) { outArgs = (object[])a.Clone(); outArgs[2] = i == 0 && !(exception is SshConnectionException) ? exception : null; }
                    return Enum.ToObject(waitResult, i == 2 ? 1 : i == WaitHandle.WaitTimeout ? 2 : i == 1 || exception is SshConnectionException ? 3 : 4);
                }
                case "GetHashCode": return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
                case "Equals": return ReferenceEquals(a[0], transparent);
                case "ToString": return "scripted session";
            }
            var mi = c.MethodBase as MethodInfo;   // Connect, Disconnect, OnDisconnecting, RegisterMessage, UnRegisterMessage, Dispose: nothing to do
            return mi != null && mi.ReturnType.IsValueType && mi.ReturnType != typeof(void) ? Activator.CreateInstance(mi.ReturnType) : null;
        }

        void Send(Message m)
        {
            if (!connected) throw new SshConnectionException("Client not connected.");
            var p = m.GetBytes(); Post(() => FromClient(p));
        }

        void Wait(WaitHandle h, TimeSpan timeout)   // Session.WaitOnHandle
        {
            int i = WaitHandle.WaitAny(new[] { exceptionHandle, listenerCompleted, h }, timeout);
            if (i == 0) throw exception;
            if (i == 1) throw new SshConnectionException("Client not connected.");
            if (i == WaitHandle.WaitTimeout) throw new SshOperationTimeoutException("Session operation has timed out");
            // a command scripted to end first: the client goes on only when the server has sent everything, its CLOSE included
            if (settle && Thread.CurrentThread != thread) WaitIdle();
        }

        public void Dispose() { queue.CompleteAdding(); thread.Join(5000); try { Client.Dispose(); } catch { } }

        sealed class Stand : RealProxy
        {
            readonly SshServerEnd end;
            public Stand(Type iface, SshServerEnd end) : base(iface) { this.end = end; }
            public override IMessage Invoke(IMessage msg)
            {
                var c = (IMethodCallMessage)msg;
                try { var r = end.Call(c, out var outs); return new ReturnMessage(r, outs, outs?.Length ?? 0, c.LogicalCallContext, c); }
                catch (Exception ex) { return new ReturnMessage(ex, c); }
            }
        }

        sealed class Rd
        {
            readonly byte[] b; int at;
            public Rd(byte[] b) { this.b = b; }
            public byte Byte() => b[at++];
            public bool Bool() => b[at++] != 0;
            public uint U32() { uint v = (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]); at += 4; return v; }
            public byte[] Bin() { int n = (int)U32(); var d = new byte[n]; Buffer.BlockCopy(b, at, d, 0, n); at += n; return d; }
            public string Str() => Encoding.UTF8.GetString(Bin());
        }

        sealed class Wr
        {
            readonly MemoryStream m = new MemoryStream();
            public Wr(byte type) { m.WriteByte(type); }
            public Wr U32(uint v) { m.WriteByte((byte)(v >> 24)); m.WriteByte((byte)(v >> 16)); m.WriteByte((byte)(v >> 8)); m.WriteByte((byte)v); return this; }
            public Wr Bool(bool v) { m.WriteByte((byte)(v ? 1 : 0)); return this; }
            public Wr Bin(byte[] d, int at, int n) { U32((uint)n); m.Write(d, at, n); return this; }
            public Wr Str(string s) { var d = Encoding.UTF8.GetBytes(s); return Bin(d, 0, d.Length); }
            public byte[] Bytes() => m.ToArray();
        }
    }
}
