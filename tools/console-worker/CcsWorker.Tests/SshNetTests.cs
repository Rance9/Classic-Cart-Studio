// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The worker's real SSH session (SshNetSession) on the pinned SSH.NET's own command and channel code, against a scripted server end
// (SshNetFixture.cs: no socket, no device). FakeSshSession (SshTests.cs) replaces the library; these tests run it: what the library
// does with the streams it is given when a command ends, and how a command's end reaches the worker.
using CcsWorker.Ops;
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace CcsWorker.Tests
{
    static class SshNetTests
    {
        /// <summary>A stream that can only be written, as the worker's own bounded streams are; it records what was done to it.</summary>
        sealed class WatchedSink : Stream
        {
            readonly MemoryStream kept = new MemoryStream(); int writes;
            public int Reads, FailAtWrite = -1; public bool Closed;
            public byte[] Bytes { get { lock (kept) return kept.ToArray(); } }
            public override void Write(byte[] b, int o, int c) { lock (kept) { if (writes++ == FailAtWrite) throw new IOException("the sink failed"); kept.Write(b, o, c); } }
            public override int Read(byte[] b, int o, int c) { Reads++; throw new NotSupportedException(); }
            public override bool CanRead => false; public override bool CanSeek => false; public override bool CanWrite => true;
            public override long Length { get { lock (kept) return kept.Length; } }
            public override long Position { get => Length; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            protected override void Dispose(bool disposing) { Closed = true; base.Dispose(disposing); }
        }

        static byte[] Pattern(int n, int seed) { var b = new byte[n]; for (int i = 0; i < n; i++) b[i] = (byte)(i * 31 + seed + (i >> 8)); return b; }
        static byte[] U(string s) => Encoding.UTF8.GetBytes(s);
        static Dictionary<string, object> A(params object[] kv) { var d = new Dictionary<string, object>(); for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1]; return d; }
        static void Clean(SshServerEnd end) { T.True(end.ServerFault == null, "the scripted server end worked: " + end.ServerFault); T.Eq("", string.Join("; ", end.Violations), "no message a server would end the connection for"); }

        /// <summary>A synthetic console's answers to identification (the commands ConsoleOps.Identify sends).</summary>
        static SshReply Identification(string c)
        {
            if (c == "hakchi ismdPartitioning") return SshReply.Text("", 1);
            if (c.Contains("cf_memboot")) return SshReply.Text("", 1);
            if (c == "hakchi hwid") return SshReply.Text("01 23 45 67 89 ab cd ef\n");
            if (c == "cat /proc/sys/kernel/osrelease") return SshReply.Text("3.4.113.29\n");
            if (c.StartsWith("[ -f /var/version ]", StringComparison.Ordinal)) return SshReply.Text("yes\n");
            if (c.StartsWith("source /var/version", StringComparison.Ordinal)) return SshReply.Text("1.0.2 3.4.113.29 v1.0.4-126\n");
            if (c.StartsWith("hakchi eval", StringComparison.Ordinal)) return SshReply.Text("nes-usa\n");
            if (c == "hakchi currentFirmware") return SshReply.Text("_nand_\n");
            if (c == "cat /etc/clover/boardtype") return SshReply.Text("dp-nes\n");
            if (c == "cat /etc/clover/REGION") return SshReply.Text("USA\n");
            if (c.Contains("/proc/mounts")) return SshReply.Text("/dev/mapper/root-crypt ext4\n");
            return SshReply.Text("", 127, "not scripted: " + c + "\n");
        }

        public static void Register()
        {
            T.Add("ssh", "SSH.NET's own command code: output, error output and exit status reach write-only streams as sent, bytes unchanged; the streams are neither read nor closed", () =>
            {
                using (var end = new SshServerEnd()) using (var sh = new SshShell(end.Session))
                {
                    var raw = new byte[] { (byte)'o', (byte)'k', 0, 0xFF, 0xFE, 0x80, 0xC3, (byte)'\n' };   // not text: nothing may decode it
                    end.Script = c => c == "one" ? new SshReply { Out = raw, Err = U("note\n") } : SshReply.Text("refused\n", 7, "why\n");
                    var o = new WatchedSink(); var e = new WatchedSink();
                    T.Eq(0, sh.Execute("one", null, o, e, 5000), "exit status 0");
                    T.True(T.Same(raw, o.Bytes), "the output's bytes: " + BitConverter.ToString(o.Bytes)); T.Eq("note\n", Encoding.UTF8.GetString(e.Bytes), "the error output");
                    var o2 = new WatchedSink(); var e2 = new WatchedSink();
                    T.Eq(7, sh.Execute("two", null, o2, e2, 5000), "exit status 7, on the same session");
                    T.Eq("refused\n", Encoding.UTF8.GetString(o2.Bytes), "its output"); T.Eq("why\n", Encoding.UTF8.GetString(e2.Bytes), "its error output");
                    foreach (var s in new[] { o, e, o2, e2 }) T.True(!s.Closed && s.Reads == 0, "a caller's stream is written only: never read, never closed");
                    T.Eq(2, end.Count("C EOF"), "one end of input for each command: " + end.WireText());
                    T.True(sh.IsOnline, "the session stays connected"); Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code, through the worker: identify reads a console whose answers are not empty", () =>
            {
                using (var end = new SshServerEnd { Script = Identification }) using (var h = new Harness(new SshShell(end.Session)))
                {
                    var e = h.Call("identify");
                    T.Eq("result", e["event"] as string, "identify answered: " + Harness.Json.Serialize(e));
                    var r = Harness.Res(e);
                    T.Eq("0123456789abcdef", r["hwid"] as string, "hwid"); T.Eq("3.4.113.29", r["kernel"] as string, "kernel"); T.Eq("nes-usa", r["system"] as string, "system");
                    T.Eq("dp-nes", r["board"] as string, "board"); T.Eq("USA", r["region"] as string, "region"); T.Eq("/dev/mapper/root-crypt ext4", r["data_mount"] as string, "data mount");
                    T.Eq(true, (bool)r["can_interact"], "can interact"); T.Eq(false, (bool)r["custom_firmware"], "custom firmware"); T.Eq(false, (bool)r["minimal_memboot"], "memboot");
                    T.True(end.Commands.Count >= 11 && !end.Commands.Any(c => Identification(c).Exit == 127), "every command was one the script knows: " + string.Join(" | ", end.Commands));
                    Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code, through the worker: put sends the whole file past the server's window, ends the input once, and gets the console's own hash back", () =>
            {
                var data = Pattern(200000, 7); const string path = "/var/lib/ccs/x.bin";
                using (var end = new SshServerEnd()) using (var h = new Harness(new SshShell(end.Session)))
                {
                    end.Script = c => c.Contains("cat > \"$p\"") ? new SshReply { OutFor = got => U(ConsoleOps.Sha(got) + "  " + path + "\n") } : SshReply.Text("");
                    var e = h.Call("put", A("path", path, "mode", "0644", "sha256", ConsoleOps.Sha(data), "b64", Convert.ToBase64String(data)));
                    T.Eq("result", e["event"] as string, "put answered: " + Harness.Json.Serialize(e));
                    var r = Harness.Res(e);
                    T.Eq(true, (bool)r["match"], "the hash the console printed is the file's"); T.Eq(ConsoleOps.Sha(data), r["sha256"] as string, "sha256"); T.Eq(200000L, Convert.ToInt64(r["bytes"]), "bytes");
                    T.True(T.Same(data, end.LastInput), "the server end received the file's bytes, all of them, unchanged (" + end.LastInput.Length + ")");
                    T.Eq(2, end.Commands.Count, "the check before writing, then the write"); T.Eq(2, end.Count("C EOF"), "the input of each command was ended once");
                    T.True(end.Count("S WINDOW-ADJUST") > 4, "the file is larger than the server's window: it was sent as the window was opened");
                    Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code, through the worker: a refusal's exit status and error text arrive (control: no output)", () =>
            {
                using (var end = new SshServerEnd()) using (var h = new Harness(new SshShell(end.Session)))
                {
                    end.Script = c => SshReply.Text("", 3, "exists\n");
                    var e = h.Call("put", A("path", "/var/lib/ccs/x.bin", "mode", "0644", "sha256", ConsoleOps.Sha(new byte[4]), "b64", Convert.ToBase64String(new byte[4])));
                    T.Eq("exists", Harness.Err(e), "the check before writing said the file exists"); T.Eq(1, end.Commands.Count, "nothing was written after the refusal");
                    Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code: output past the caller's bound is counted and dropped; what is kept is the first bytes, unchanged", () =>
            {
                using (var end = new SshServerEnd()) using (var sh = new SshShell(end.Session))
                {
                    var big = Pattern(300000, 3); var err = Pattern(20000, 5);
                    end.Script = c => new SshReply { Out = big, Err = err, Exit = 0 };
                    var o = new BoundedStream(1000); var e = new BoundedStream(8192);   // as ConsoleOps.Exec makes them
                    T.Eq(0, sh.Execute("big", null, o, e, 5000), "exit status");
                    T.True(T.Same(big.Take(1000).ToArray(), o.ToArray()) && o.Overflow && o.Total == 300000, "output: the first 1000 of 300000 bytes kept, the rest counted (" + o.ToArray().Length + ", " + o.Total + ")");
                    T.True(T.Same(err.Take(8192).ToArray(), e.ToArray()) && e.Overflow && e.Total == 20000, "error output: the first 8192 of 20000 bytes kept (" + e.ToArray().Length + ", " + e.Total + ")");
                    var o2 = new BoundedStream(1 << 20); var e2 = new BoundedStream(8192);
                    T.Eq(0, sh.Execute("big", null, o2, e2, 5000), "exit status, under the bound");
                    T.True(T.Same(big, o2.ToArray()) && !o2.Overflow, "under the bound the whole output is kept, unchanged");
                    Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code: a command that ended before the client's end of input still gives its output and exit status", () =>
            {
                using (var end = new SshServerEnd()) using (var sh = new SshShell(end.Session))
                {
                    end.Script = c => new SshReply { Out = U("quick\n"), Err = U("e\n"), Exit = c == "a" ? 0 : 4, EndsFirst = true };
                    var o = new BoundedStream(4096); var e = new BoundedStream(4096);
                    T.Eq(0, sh.Execute("a", null, o, e, 5000), "exit status 0"); T.Eq("quick\n", Encoding.UTF8.GetString(o.ToArray()), "output"); T.Eq("e\n", Encoding.UTF8.GetString(e.ToArray()), "error output");
                    T.Eq(4, sh.Execute("b", null, new BoundedStream(4096), new BoundedStream(4096), 5000), "exit status 4");
                    T.Eq(0, end.Count("C EOF"), "nothing was sent to a channel the server had closed: " + end.WireText());
                    T.True(sh.IsOnline, "the session stays connected"); Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code: a command that ends without reading its input gives its exit status and error text, not a timeout", () =>
            {
                using (var end = new SshServerEnd(700)) using (var sh = new SshShell(end.Session))
                {
                    end.Script = c => new SshReply { Err = U("refused\n"), Exit = 5, EndsFirst = c == "small", EndsAtFirstInput = c == "large" };
                    var e = new BoundedStream(4096);
                    T.Eq(5, sh.Execute("small", new MemoryStream(Pattern(100, 1)), new BoundedStream(4096), e, 5000), "input smaller than the server's window: exit status 5");
                    T.Eq("refused\n", Encoding.UTF8.GetString(e.ToArray()), "its error text");
                    var e2 = new BoundedStream(4096);
                    T.Eq(5, sh.Execute("large", new MemoryStream(Pattern(200000, 2)), new BoundedStream(4096), e2, 5000), "it ended part way through input larger than the server's window: exit status 5");
                    T.Eq("refused\n", Encoding.UTF8.GetString(e2.ToArray()), "its error text");
                    T.True(end.LastInput.Length > 0 && end.LastInput.Length <= 24576, "the client waited for room in a window the ended command never opened again (" + end.LastInput.Length + " bytes had been sent)");
                    T.True(sh.IsOnline, "the session stays connected"); Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code: a command that ended without an exit status is never a success, and not a lost connection", () =>
            {
                foreach (var partial in new[] { "", "partial" })
                foreach (var signal in new[] { "KILL", null })
                    using (var end = new SshServerEnd()) using (var sh = new SshShell(end.Session))
                    {
                        end.Script = c => new SshReply { Out = U(partial), Exit = null, Signal = signal };
                        Exception got = null; int code = -1;
                        try { code = sh.Execute("x", null, new BoundedStream(4096), new BoundedStream(4096), 5000); } catch (Exception ex) { got = ex; }
                        var how = (signal != null ? "stopped by a signal" : "closed with no exit status") + (partial.Length > 0 ? ", after part of its output" : "");
                        T.True(got != null, "a command " + how + " was reported as exit status " + code);
                        T.Eq("ShellNoExitStatusException", got.GetType().Name, how + ": the failure's own type");
                        T.True(!(got is ShellLostException) && !(got is ShellTimeoutException) && sh.IsOnline, how + ": the connection is not called lost or slow");
                        Clean(end);
                    }
                using (var end = new SshServerEnd()) using (var h = new Harness(new SshShell(end.Session)))
                {
                    end.Script = c => c == "hakchi hwid" ? new SshReply { Out = U("01 23"), Exit = null, Signal = "KILL" } : c.StartsWith("p=", StringComparison.Ordinal) ? SshReply.Text("dir\n") : Identification(c);
                    var e = h.Call("identify");
                    T.Eq("worker-error", Harness.Err(e), "through the worker: identify fails"); T.True((e["text"] as string).Contains("ShellNoExitStatusException"), "and its text names the failure: " + e["text"]);
                    T.Eq("result", h.Call("stat", A("path", "/var/lib/ccs"))["event"] as string, "the session is still usable");
                }
            });

            T.Add("ssh", "SSH.NET's own command code: a silent command is a timeout and the session stays connected (control)", () =>
            {
                using (var end = new SshServerEnd()) using (var sh = new SshShell(end.Session))
                {
                    end.Script = c => c == "slow" ? new SshReply { Hang = true } : SshReply.Text("", 0, "after\n");
                    T.Throws<ShellTimeoutException>(() => sh.Execute("slow", null, new BoundedStream(4096), new BoundedStream(4096), 300), "timeout");
                    T.True(sh.IsOnline, "still online");
                    var e = new BoundedStream(4096);
                    T.Eq(0, sh.Execute("next", null, new BoundedStream(4096), e, 5000), "the next command runs"); T.Eq("after\n", Encoding.UTF8.GetString(e.ToArray()), "its error output");
                    Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code: the connection ending in the middle of a command is a lost connection (control)", () =>
            {
                using (var end = new SshServerEnd()) using (var sh = new SshShell(end.Session))
                {
                    end.Script = c => new SshReply { Out = Pattern(1000, 9), Drop = true };
                    T.Throws<ShellLostException>(() => sh.Execute("x", null, new BoundedStream(4096), new BoundedStream(4096), 5000), "lost");
                    T.True(!sh.IsOnline, "offline");
                    T.Throws<ShellLostException>(() => sh.Execute("y", null, new BoundedStream(4096), new BoundedStream(4096), 5000), "and every later command");
                }
            });

            T.Add("ssh", "SSH.NET's own command code and a server that ends the connection past 9,000 bytes of command (hakchi's Dropbear): one hash command for an installed CCS HOME copy's 238 files ends it; the worker's own stay under it and every file is answered", () =>
            {
                var paths = HomeCopyPaths.Make(238); var one = ConsoleOps.HashCommand(paths); int oneBytes = HomeCopyPaths.Bytes(one);
                T.True(oneBytes > 9000, "one command for all 238 files: " + oneBytes + " bytes");
                using (var end = new SshServerEnd { ExecLimit = 9000 }) using (var sh = new SshShell(end.Session))
                {
                    var ex = T.Throws<ShellLostException>(() => sh.Execute(one, null, new BoundedStream(1 << 20), new BoundedStream(8192), 20000), "the one long command");
                    T.True(ex.Message.Contains("An established connection was aborted by the server."), "the lost connection the console's server makes: " + ex.Message);
                    T.True(!sh.IsOnline, "offline"); T.Eq(1, end.Count("C EXEC"), "the request was sent once");
                }
                using (var end = new SshServerEnd { ExecLimit = 9000 }) using (var sh = new SshShell(end.Session))
                {
                    var missing = new HashSet<string>(paths.Where((p, i) => i % 9 == 4));
                    end.Script = c => SshReply.Text(HomeCopyPaths.Answer(c, missing));
                    var hs = (Dictionary<string, object>)new ConsoleOps(sh, null).Sha256(paths.Cast<object>().ToList())["hashes"];
                    T.Eq(238, hs.Count, "every file answered");
                    foreach (var p in paths) T.Eq(missing.Contains(p) ? null : HomeCopyPaths.HashOf(p), hs[p] as string, p);
                    List<string> sent; lock (end.Commands) sent = end.Commands.ToList();
                    T.True(sent.Count >= 3 && sent.All(c => HomeCopyPaths.Bytes(c) <= ConsoleOps.MaxCommandBytes), "each command within the bound: " + string.Join(", ", sent.Select(HomeCopyPaths.Bytes)));
                    T.True(sent.SelectMany(HomeCopyPaths.Quoted).SequenceEqual(paths), "every file asked once, in order");
                    T.True(sh.IsOnline, "still connected"); Clean(end);
                }
            });

            T.Add("ssh", "SSH.NET's own command code: a stream that fails while output arrives fails the command (the output is not kept as if whole)", () =>
            {
                using (var end = new SshServerEnd()) using (var sh = new SshShell(end.Session))
                {
                    end.Script = c => new SshReply { Out = Pattern(3000, 4), Packet = 1000 };
                    var o = new WatchedSink { FailAtWrite = 1 };
                    var ex = T.Throws<IOException>(() => sh.Execute("x", null, o, new BoundedStream(4096), 5000), "the stream's own failure");
                    T.Eq("the sink failed", ex.Message, "unchanged"); T.Eq(1000, o.Bytes.Length, "nothing was written after the failure (no gap inside what was kept)");
                    T.True(sh.IsOnline, "the session stays connected"); Clean(end);
                }
            });
        }
    }
}
