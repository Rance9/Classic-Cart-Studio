// Classic Cart Studio console transport worker tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// Test shells: ScriptedShell (records each command and its input; answers from a script), FakeSshSession (an ISshSession), and
// BusyboxShell (the console's own stock BusyBox 1.24.1 and hakchi's module functions under qemu-arm in WSL, in a disposable folder:
// console paths in a command are moved into the folder and moved back in what it prints) and EntryRootShell (a disposable stand-in for a
// prepared console's whole root, entered with chroot: the console's own programs at their own paths). None of them can reach a device.
using CcsWorker.Shell;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CcsWorker.Tests
{
    /// <summary>The size of every command the test shells were given, by the console operation that sent it (the public ConsoleOps method on
    /// the caller's stack): the longest, in UTF-8 bytes as sent, and how many. A run with CCS_COMMAND_SIZES=FILE writes them there.</summary>
    static class Sent
    {
        static readonly Dictionary<string, Tuple<int, int, string>> Longest = new Dictionary<string, Tuple<int, int, string>>();
        public static void Note(string command)
        {
            var op = new StackTrace().GetFrames().Select(f => f.GetMethod()).FirstOrDefault(m => m != null && m.DeclaringType == typeof(Ops.ConsoleOps) && m.IsPublic)?.Name ?? "(direct)";
            int size = Encoding.UTF8.GetByteCount(command);
            lock (Longest)
            {
                Longest.TryGetValue(op, out var was);
                Longest[op] = was == null ? Tuple.Create(size, 1, command) : Tuple.Create(Math.Max(size, was.Item1), was.Item2 + 1, size > was.Item1 ? command : was.Item3);
            }
        }
        public static void Write(string file)
        {
            lock (Longest)
                File.WriteAllText(file, Harness.Json.Serialize(Longest.OrderByDescending(kv => kv.Value.Item1).Select(kv => new Dictionary<string, object> { ["op"] = kv.Key, ["longest_bytes"] = kv.Value.Item1, ["commands"] = kv.Value.Item2, ["longest"] = kv.Value.Item3 }).ToList()), new UTF8Encoding(false));
        }
    }

    /// <summary>A synthetic installed CCS HOME copy's files as console paths (a player, its settings, game files named by their hash, covers and
    /// screenshots: the lengths an installed copy's paths have), and a console's answer to a hash command for them.</summary>
    static class HomeCopyPaths
    {
        public const string Copy = "/var/lib/ccs/pkg/4f0c2a9e6b1d8375.0000002a";
        public static List<string> Make(int n)
        {
            var fixedFiles = new[] { "bin/ccs-player-armv7", "session.json", "home/pack.json", "home/music/home.wav", "startup/startup.json", "config/controller-map.txt" };
            var l = fixedFiles.Select(f => Copy + "/" + f).ToList();
            for (int i = 0; l.Count < n; i++)
                l.Add(Copy + "/" + (i % 3 == 0 ? "roms/" + Ops.ConsoleOps.Sha(Encoding.ASCII.GetBytes("game " + i)) + ".nes" : i % 3 == 1 ? "home/covers/cover-" + i.ToString("D4") + ".ccsi" : "home/shots/shot-" + i.ToString("D4") + ".ccsi"));
            return l.Take(n).ToList();
        }
        /// <summary>the hash a test console holds for a path (the path's own SHA-256: every answer can be checked against its path)</summary>
        public static string HashOf(string p) => Ops.ConsoleOps.Sha(Encoding.UTF8.GetBytes(p));
        /// <summary>what the console prints for a hash command: one line per quoted path in its order, "- PATH" for a path in missing</summary>
        public static string Answer(string command, ICollection<string> missing) =>
            string.Concat(Regex.Matches(command, "'([^']+)'").Cast<Match>().Select(m => m.Groups[1].Value).Select(p => (missing != null && missing.Contains(p) ? "- " : HashOf(p) + "  ") + p + "\n"));
        public static List<string> Quoted(string command) => Regex.Matches(command, "'([^']+)'").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
        public static int Bytes(string command) => Encoding.UTF8.GetByteCount(command);
    }

    sealed class ScriptedShell : IConsoleShell
    {
        public readonly List<string> Commands = new List<string>();
        public readonly List<byte[]> Inputs = new List<byte[]>();
        public Func<string, byte[], Tuple<int, string, string>> Answer = (c, i) => Tuple.Create(0, "", "");
        public int ReadDelayMs;
        public string Kind => "scripted";
        public bool IsOnline => true;
        public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
        {
            Commands.Add(command); Sent.Note(command);
            var ms = new MemoryStream();
            if (stdin != null) { var b = new byte[65536]; int n; while ((n = stdin.Read(b, 0, b.Length)) > 0) { ms.Write(b, 0, n); if (ReadDelayMs > 0) Thread.Sleep(ReadDelayMs); } }
            Inputs.Add(ms.ToArray());
            var r = Answer(command, ms.ToArray());
            var o = Encoding.UTF8.GetBytes(r.Item2); stdout?.Write(o, 0, o.Length);
            var e = Encoding.UTF8.GetBytes(r.Item3); stderr?.Write(e, 0, e.Length);
            return r.Item1;
        }
        public void Disconnect() { }
        public void Dispose() { }
    }

    sealed class FakeSshSession : ISshSession
    {
        public bool Connected = true;
        public Func<string, byte[], Tuple<int, string, string>> Answer = (c, i) => Tuple.Create(0, "", "");
        public Exception Throw;
        public byte[] LastInput;
        public bool IsConnected => Connected;
        public int Run(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
        {
            if (Throw != null) { var t = Throw; Throw = null; throw t; }
            Sent.Note(command);
            var ms = new MemoryStream(); stdin?.CopyTo(ms); LastInput = ms.ToArray();
            var r = Answer(command, LastInput);
            var o = Encoding.UTF8.GetBytes(r.Item2); stdout?.Write(o, 0, o.Length);
            var e = Encoding.UTF8.GetBytes(r.Item3); stderr?.Write(e, 0, e.Length);
            return r.Item1;
        }
        public void Disconnect() { Connected = false; }
        public void Dispose() { Connected = false; }
    }

    sealed class BusyboxShell : IConsoleShell
    {
        // the console's paths inside the folder; '/proc' (the menu's process scan) reads the folder's proc/ (none there: nothing runs)
        static readonly Regex ConsolePath = new Regex("'(/var/lib|/tmp/ccs|/etc/init\\.d/S81clover-mcp|/var/version|/var/startmcp\\.flag|/media/hakchi|/var/squashfs|/proc/mounts|/proc(?=')|/dev/fb0|/sys/kernel/kexec_loaded|/sys/devices/sunxi_usb/usb_role|/etc/preinit|/tmp(?='))");
        readonly string scripts, work; int n; volatile bool disposed, lost;
        public readonly string Sim;
        public readonly List<string> Commands = new List<string>();
        /// <summary>more than this many bytes of command text ends the connection instead of running, as the console's SSH server does with a
        /// longer exec request (hakchi's Dropbear 2018.76: 9,000 bytes); every later command then finds it gone. 0: no limit</summary>
        public int ExecLimit;
        public string Kind => "busybox-fidelity";
        public bool IsOnline => !disposed && !lost;

        public static string Wsl(string win) => "/mnt/" + char.ToLowerInvariant(win[0]) + win.Substring(2).Replace('\\', '/');

        BusyboxShell(string scripts, string work, string sim) { this.scripts = scripts; this.work = work; Sim = sim; }

        /// <summary>A fresh disposable folder in WSL, or SkipException when WSL, qemu-arm or the extracted console files are not here.</summary>
        public static BusyboxShell Create()
        {
            var scripts = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fidelity");
            var work = Path.Combine(Environment.GetEnvironmentVariable("CCS_FIDELITY_WORK") ?? Path.Combine(Path.GetTempPath(), "ccs-fidelity-work"), Guid.NewGuid().ToString("N").Substring(0, 8));
            if (!File.Exists(Path.Combine(scripts, "setup.sh"))) throw new SkipException("fidelity scripts are missing");
            var r = Wsl(new[] { "bash", Wsl(Path.Combine(scripts, "setup.sh")) }, null, 300000);
            var sim = r.Item2.Trim().Split('\n').LastOrDefault()?.Trim();
            if (r.Item1 != 0 || sim == null || !sim.StartsWith("/tmp/ccsfid-")) throw new SkipException("WSL/qemu-arm/console files unavailable (" + (r.Item1 == 3 ? "unavailable" : r.Item3.Trim()) + ")");
            Directory.CreateDirectory(work);
            return new BusyboxShell(scripts, work, sim);
        }

        internal static Tuple<int, string, string> Wsl(string[] args, Stream stdin, int timeoutMs, Stream stdout = null)
        {
            var psi = new ProcessStartInfo("wsl.exe") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            psi.Arguments = "-d Ubuntu -- " + string.Join(" ", args.Select(a => a.Contains(" ") ? "\"" + a + "\"" : a));
            using (var p = Process.Start(psi))
            {
                var outBuf = new MemoryStream(); var errBuf = new MemoryStream();
                var to = new Thread(() => p.StandardOutput.BaseStream.CopyTo(outBuf)); var te = new Thread(() => p.StandardError.BaseStream.CopyTo(errBuf));
                to.Start(); te.Start();
                try { if (stdin != null) stdin.CopyTo(p.StandardInput.BaseStream); p.StandardInput.Close(); } catch (IOException) { }
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } throw new ShellTimeoutException("the fidelity command did not finish"); }
                to.Join(); te.Join();
                var err = Encoding.UTF8.GetString(errBuf.ToArray()).Replace("\0", "");
                err = string.Join("\n", err.Split('\n').Where(l => !l.Contains("wsl:") && !l.Contains(".wslconfig")));
                stdout?.Write(outBuf.ToArray(), 0, (int)outBuf.Length);
                return Tuple.Create(p.ExitCode, Encoding.UTF8.GetString(outBuf.ToArray()), err);
            }
        }

        public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
        {
            if (disposed) throw new ShellLostException("the fidelity folder is gone");
            if (lost) throw new ShellLostException("the stand-in's connection ended earlier");
            int size = Encoding.UTF8.GetByteCount(command);
            if (ExecLimit > 0 && size > ExecLimit) { lost = true; throw new ShellLostException("the stand-in's server ended the connection: a command of " + size + " bytes is past its " + ExecLimit + "-byte limit (An established connection was aborted by the server.)"); }
            lock (Commands) Commands.Add(command);   // (commands may run side by side: a request held on the console while another is tried)
            Sent.Note(command);
            var text = ConsolePath.Replace(command, m => "'" + Sim + m.Groups[1].Value);
            var file = Path.Combine(work, "cmd-" + System.Threading.Interlocked.Increment(ref n) + ".sh");
            File.WriteAllText(file, text + "\n", new UTF8Encoding(false));
            var raw = new MemoryStream();
            var r = Wsl(new[] { "bash", Wsl(Path.Combine(scripts, "run.sh")), Sim, Wsl(file) }, stdin, Math.Max(timeoutMs, 120000), raw);
            var o = Back(raw.ToArray());
            stdout?.Write(o, 0, o.Length);
            var e = Encoding.UTF8.GetBytes(r.Item3.Replace(Sim, "")); stderr?.Write(e, 0, e.Length);
            return r.Item1;
        }

        byte[] Back(byte[] b)   // the folder's prefix out of what the command printed (the console's own paths again)
        {
            var key = Encoding.ASCII.GetBytes(Sim); var o = new MemoryStream();
            for (int i = 0; i < b.Length; i++)
            {
                if (i + key.Length <= b.Length && b[i] == key[0] && key.Select((k, j) => b[i + j] == k).All(x => x)) { i += key.Length - 1; continue; }
                o.WriteByte(b[i]);
            }
            return o.ToArray();
        }

        /// <summary>A file inside the folder, by console path (test checks).</summary>
        public Tuple<int, string, string> Raw(string shellText) { var file = Path.Combine(work, "raw-" + System.Threading.Interlocked.Increment(ref n) + ".sh"); File.WriteAllText(file, shellText.Replace("$SIM", Sim) + "\n", new UTF8Encoding(false)); return Wsl(new[] { "bash", Wsl(Path.Combine(scripts, "run.sh")), Sim, Wsl(file) }, null, 120000); }

        public void Disconnect() { }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            Wsl(new[] { "bash", Wsl(Path.Combine(scripts, "teardown.sh")), Sim }, null, 60000);
            try { Directory.Delete(work, true); } catch { }
        }
    }

    /// <summary>A disposable stand-in for the root of a console prepared with hakchi (fidelity/entry-root.sh): the stock root, hakchi's root
    /// files, console functions and pinned hakchi.hmod, each command run by the console's own /bin/sh after chroot, in a private user,
    /// mount and PID namespace, its ARM programs through qemu-arm. The console's own paths stay as they are. SkipException when WSL, user
    /// namespaces or the console's files (CCS_H0_ROOTFS, CCS_H0_INITRAMFS, CCS_HAKCHI_BASEHMODS) are not here.</summary>
    sealed class EntryRootShell : IConsoleShell
    {
        readonly string script, work; int n; volatile bool disposed;
        public readonly string Root;
        public readonly List<string> Commands = new List<string>();
        public string Kind => "entry-root";
        public bool IsOnline => !disposed;
        EntryRootShell(string script, string work, string root) { this.script = script; this.work = work; Root = root; }

        public static EntryRootShell Create()
        {
            var script = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fidelity", "entry-root.sh");
            if (!File.Exists(script)) throw new SkipException("entry-root.sh is missing");
            var r = BusyboxShell.Wsl(new[] { "bash", BusyboxShell.Wsl(script), "setup" }, null, 600000);
            var root = r.Item2.Trim().Split('\n').LastOrDefault()?.Trim();
            if (r.Item1 != 0 || root == null || !root.StartsWith("/tmp/ccsent-", StringComparison.Ordinal)) throw new SkipException("the console root stand-in is unavailable (" + r.Item3.Trim() + ")");
            var work = Path.Combine(Environment.GetEnvironmentVariable("CCS_FIDELITY_WORK") ?? Path.Combine(Path.GetTempPath(), "ccs-fidelity-work"), "root-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(work);
            return new EntryRootShell(script, work, root);
        }

        public int Execute(string command, Stream stdin, Stream stdout, Stream stderr, int timeoutMs)
        {
            if (disposed) throw new ShellLostException("the console root stand-in is gone");
            lock (Commands) Commands.Add(command);
            Sent.Note(command);
            var file = Path.Combine(work, "cmd-" + Interlocked.Increment(ref n) + ".sh");
            File.WriteAllText(file, command + "\n", new UTF8Encoding(false));
            var raw = new MemoryStream();
            var r = BusyboxShell.Wsl(new[] { "bash", BusyboxShell.Wsl(script), "run", Root, BusyboxShell.Wsl(file) }, stdin, Math.Max(timeoutMs, 120000), raw);
            var o = raw.ToArray(); stdout?.Write(o, 0, o.Length);
            var e = Encoding.UTF8.GetBytes(r.Item3); stderr?.Write(e, 0, e.Length);
            if (r.Item1 == 124) throw new SkipException("the console root stand-in could not start its namespace (" + r.Item3.Trim() + ")");
            return r.Item1;
        }

        /// <summary>a test's own look inside the root (the host's bash, the root's folder as $ROOT)</summary>
        public string Host(string bash)
        {
            var file = Path.Combine(work, "host-" + Interlocked.Increment(ref n) + ".sh");
            File.WriteAllText(file, "ROOT='" + Root + "'\n" + bash + "\n", new UTF8Encoding(false));
            return BusyboxShell.Wsl(new[] { "bash", BusyboxShell.Wsl(file) }, null, 120000).Item2.Trim();
        }

        public void Disconnect() { }
        public void Dispose()
        {
            if (disposed) return; disposed = true;
            BusyboxShell.Wsl(new[] { "bash", BusyboxShell.Wsl(script), "teardown", Root }, null, 60000);
            try { Directory.Delete(work, true); } catch { }
        }
    }
}
