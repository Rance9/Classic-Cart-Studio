// Classic Cart Studio console backup and restore engine tests: the simulated console's rename of what it has just written, while another
// program briefly holds a file there (as an indexer or a malware scanner does on a slower USB drive). GPL-3.0-or-later.
using CcsBackup.Device;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static class FreshMoveTests
    {
        // a file in src held open WITHOUT delete sharing (Windows then refuses to move it or its folder) for holdMs, then let go
        static Thread Hold(string file, int holdMs, ManualResetEventSlim opened)
        {
            var t = new Thread(() => { using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) { opened.Set(); Thread.Sleep(holdMs); } }) { IsBackground = true };
            t.Start(); opened.Wait(5000); return t;
        }

        static string Fresh(string name)
        {
            var d = Path.Combine(Work, "fresh-move", name); if (Directory.Exists(d)) Directory.Delete(d, true);
            Directory.CreateDirectory(Path.Combine(d, "staging", "pkg", "art"));
            File.WriteAllBytes(Path.Combine(d, "staging", "pkg", "art", "0.png"), new byte[180000]); File.WriteAllText(Path.Combine(d, "staging", "pkg", "session.json"), "{\"x\":1}");
            return d;
        }

        public static void Run()
        {
            // 1. a folder whose file is held for 1.5 s: the move waits and then happens, everything in it intact
            var d = Fresh("folder"); var held = Path.Combine(d, "staging", "pkg", "art", "0.png"); var to = Path.Combine(d, "home", "copy");
            Directory.CreateDirectory(Path.Combine(d, "home"));
            bool refusedFirst; try { using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read)) Directory.Move(Path.Combine(d, "staging", "pkg"), to); refusedFirst = false; } catch (IOException) { refusedFirst = true; }
            Check(refusedFirst && Directory.Exists(Path.Combine(d, "staging", "pkg")) && !Directory.Exists(to), "fresh move: Windows refuses to move a folder while a file in it is held (the condition the simulator meets on a slow drive)");
            var t = Hold(held, 1500, new ManualResetEventSlim()); var sw = Stopwatch.StartNew();
            Exception err = null; try { SimulatedConsole.MoveFresh(Path.Combine(d, "staging", "pkg"), to, true); } catch (Exception e) { err = e; }
            t.Join();
            Check(err == null && sw.ElapsedMilliseconds >= 1000 && !Directory.Exists(Path.Combine(d, "staging", "pkg")) && new FileInfo(Path.Combine(to, "art", "0.png")).Length == 180000 && File.ReadAllText(Path.Combine(to, "session.json")) == "{\"x\":1}",
                  "fresh move: a folder held for a moment is moved once it is let go, its files intact (" + sw.ElapsedMilliseconds + " ms)");
            // 2. the same for one file
            d = Fresh("file"); var f = Path.Combine(d, "staging", "pkg", "session.json"); var fto = Path.Combine(d, "moved.json");
            t = Hold(f, 1200, new ManualResetEventSlim()); err = null; try { SimulatedConsole.MoveFresh(f, fto, false); } catch (Exception e) { err = e; }
            t.Join();
            Check(err == null && !File.Exists(f) && File.ReadAllText(fto) == "{\"x\":1}", "fresh move: a file held for a moment is moved once it is let go");
            // 3. a hold that lasts: the error it always was, after the bounded wait, nothing moved
            d = Fresh("lasting"); held = Path.Combine(d, "staging", "pkg", "art", "0.png"); to = Path.Combine(d, "home", "copy"); Directory.CreateDirectory(Path.Combine(d, "home"));
            t = Hold(held, 14000, new ManualResetEventSlim()); sw = Stopwatch.StartNew(); err = null;
            try { SimulatedConsole.MoveFresh(Path.Combine(d, "staging", "pkg"), to, true); } catch (Exception e) { err = e; }
            var took = sw.ElapsedMilliseconds; t.Join();
            Check(err is IOException && took >= 9000 && took < 13500 && Directory.Exists(Path.Combine(d, "staging", "pkg")) && !Directory.Exists(to),
                  "fresh move: a hold that lasts ends in the same refusal after a bounded wait, nothing moved (" + took + " ms)");
            // 4. a destination that already exists is never waited for: refused at once
            d = Fresh("exists"); to = Path.Combine(d, "home", "copy"); Directory.CreateDirectory(to); sw = Stopwatch.StartNew(); err = null;
            try { SimulatedConsole.MoveFresh(Path.Combine(d, "staging", "pkg"), to, true); } catch (Exception e) { err = e; }
            Check(err is IOException && sw.ElapsedMilliseconds < 1000 && Directory.Exists(Path.Combine(d, "staging", "pkg")), "fresh move: a destination already there is refused at once, the source kept");
            // 5. a source that is not there: refused at once
            sw = Stopwatch.StartNew(); err = null;
            try { SimulatedConsole.MoveFresh(Path.Combine(d, "nothing"), Path.Combine(d, "elsewhere"), true); } catch (Exception e) { err = e; }
            Check(err != null && sw.ElapsedMilliseconds < 1000, "fresh move: a source that is not there is refused at once");
        }
    }
}
