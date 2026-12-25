// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// One console session on this PC at a time, across programs (Classic Cart Studio's workers, the Workbench's, a window that closed and
// one opened again). Each worker that opens a real console keeps a small record of itself while it runs, in this user's temporary
// folder: its process number, when that process started, and the operation's name. A new worker first waits for an earlier one that is
// still running to end (WaitMs; a cancel ends the wait), then refuses before it looks at the USB. It never stops another program.
// A worker that ends while one of its native USB calls is still pending in Windows leaves its record, with how many are pending: its
// process stays until Windows ends the call, and until then the console's USB connection may not be usable from this PC. A record of a
// process that has ended, or whose number another process now has (a different start time), is removed by the next worker that looks.
// Records hold numbers and an operation's name only: never a console's identity, a person's name or a folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace CcsBackup.Engine
{
    internal static class WorkerSessions
    {
        /// <summary>where the records are (tests give their own folder)</summary>
        internal static string Dir = Environment.GetEnvironmentVariable("CCS_SESSION_RECORDS") ?? Path.Combine(Path.GetTempPath(), "ccs-console-sessions");
        /// <summary>how long a new worker waits for an earlier one to end before it refuses</summary>
        internal static int WaitMs = 30000, PollMs = 250;

        public sealed class Earlier { public int Pid; public string Op; public long IoPending; }

        static string mine;

        /// <summary>this worker's own record, made before it looks at the USB (false: it could not be written; the worker goes on, and the
        /// cross-program check is then only as good as the other workers' records)</summary>
        public static bool Claim(string op)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var self = System.Diagnostics.Process.GetCurrentProcess();
                var path = Path.Combine(Dir, self.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".json");
                Write(path, self.Id, Created(self.Id), op, 0);
                mine = path; return true;
            }
            catch { return false; }
        }

        /// <summary>the worker ends: its record goes, unless USB calls of it are still pending in Windows (then it says how many)</summary>
        public static void Release(long ioPending)
        {
            var p = mine; if (p == null) return;
            try
            {
                if (ioPending <= 0) { File.Delete(p); mine = null; return; }
                var d = Json.Parse(File.ReadAllText(p));
                Write(p, (int)d.L("pid"), d.L("created"), d.S("op"), ioPending);
            }
            catch { }
        }

        static void Write(string path, int pid, long created, string op, long pending)
        {
            var o = new JObj { { "pid", pid }, { "created", created }, { "op", Word(op) }, { "io_pending", pending } };
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, Json.Write(o));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        static string Word(string op) => op == null ? "-" : op.Length <= 30 && System.Text.RegularExpressions.Regex.IsMatch(op, "^[a-z-]+$") ? op : "other";

        /// <summary>an earlier worker that is still running (its record names a process that has not ended, with the same start time), or
        /// null. Records of processes that have ended are removed on the way</summary>
        public static Earlier Running()
        {
            string[] files;
            try { files = Directory.GetFiles(Dir, "*.json"); } catch { return null; }
            int self = System.Diagnostics.Process.GetCurrentProcess().Id;
            foreach (var f in files)
            {
                Dictionary<string, object> d;
                try { d = Json.Parse(File.ReadAllText(f)); } catch { continue; }   // (being written: the next look reads it)
                var pid = (int)d.L("pid");
                if (pid == self || pid <= 0) continue;
                if (!Alive(pid, d.L("created"))) { try { File.Delete(f); } catch { } continue; }
                return new Earlier { Pid = pid, Op = d.S("op"), IoPending = d.L("io_pending") };
            }
            return null;
        }

        /// <summary>waits for every earlier running worker to end: null when none is left, otherwise the one still running after WaitMs
        /// (or when cancelled says so: then the caller reports a cancel)</summary>
        public static Earlier AwaitOthers(Func<bool> cancelled)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                var e = Running();
                if (e == null) return null;
                if (sw.ElapsedMilliseconds >= WaitMs || cancelled != null && cancelled()) return e;
                System.Threading.Thread.Sleep(PollMs);
            }
        }

        // ---- the process itself: has it ended (its process object signaled), and is it the one the record names (its start time)
        const uint Synchronize = 0x00100000, QueryLimited = 0x1000, WaitTimeout = 0x102;
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);

        /// <summary>when the process started (FILETIME), 0 when that cannot be read</summary>
        internal static long Created(int pid)
        {
            var h = OpenProcess(QueryLimited, false, pid);
            if (h == IntPtr.Zero) return 0;
            try { return GetProcessTimes(h, out var c, out _, out _, out _) ? c : 0; } finally { CloseHandle(h); }
        }

        /// <summary>the process named by pid has not ended and started at created. A process Windows has not finished ending (a thread
        /// still in a pending USB call) has not ended. One that cannot be opened has ended, unless access is what is refused (then it is
        /// taken as running: never as gone)</summary>
        internal static bool Alive(int pid, long created)
        {
            var h = OpenProcess(Synchronize | QueryLimited, false, pid);
            if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5;   // ERROR_ACCESS_DENIED: some other user's process with that number
            try
            {
                if (WaitForSingleObject(h, 0) != WaitTimeout) return false;
                if (created != 0 && GetProcessTimes(h, out var c, out _, out _, out _) && c != created) return false;   // the number is another process's now
                return true;
            }
            finally { CloseHandle(h); }
        }
    }
}
