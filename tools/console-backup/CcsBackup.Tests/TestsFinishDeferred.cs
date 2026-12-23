// Classic Cart Studio console backup and restore engine tests: the window's "restart the console" (finish) while an operation still runs.
// The worker takes it only after the operation has ended (WorkerHost.AfterOperation): a backup's read and a reviewed write both finish,
// are checked and reported first, and the restart is the console's last action. GPL-3.0-or-later. Simulated consoles only.
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsBackup.Library;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        /// <summary>the worker in this process; answer gives the lines to send for each event (none: null); until the restart was answered
        /// (finishes: that many times; answer is also asked for each answer before the last), an error, or the worker ended</summary>
        static List<Dictionary<string, object>> WorkerUntilFinished(JObj request, Settings s, Func<Dictionary<string, object>, JObj[]> answer, int finishes = 1)
        {
            for (int attempt = 0; ; attempt++)
            {
                var input = new QueueStream(); var output = new QueueStream(); var enc = new UTF8Encoding(false);
                var th = new System.Threading.Thread(() => { try { WorkerHost.RunOn(input, output, "tests", "CcsBackup.Tests", "test", s.Path); } finally { output.End(); } }) { IsBackground = true }; th.Start();
                void Line(JObj j) { var b = enc.GetBytes(WorkerHost.RequestLine(j) + "\n"); input.Write(b, 0, b.Length); }
                Line(request);
                var evs = new List<Dictionary<string, object>>(); string line; var rd = new StreamReader(output, enc);
                while ((line = rd.ReadLine()) != null)
                {
                    Dictionary<string, object> ev; try { ev = Json.Parse(line); } catch (FormatException) { continue; }
                    evs.Add(ev);
                    if ((ev.S("event") == "finished" && evs.Count(e => e.S("event") == "finished") >= finishes) || ev.S("event") == "error" || ev.S("state") == "busy") break;
                    foreach (var a in answer(ev) ?? new JObj[0]) Line(a);
                }
                input.End(); th.Join(120000);
                if (evs.LastOrDefault()?.S("state") != "busy" || attempt >= 90) return evs;
                System.Threading.Thread.Sleep(2000);
            }
        }

        /// <summary>a small prepared console without Nintendo's original startup software in its spare slot (no captured kernel is needed)</summary>
        static string SmallNoOrig()
        {
            var c = Console_("modified-noorig", HwidA, Path.Combine(Fx, "data-modern.img"), SmallDataLayout);
            File.WriteAllText(Path.Combine(c, "prepared-files.txt"), "hakchi v1.0.4-126 files installed (simulated)\n"); return c;
        }

        public static void FinishDeferred()
        {
            var s = SettingsIn(NewDir("finish-deferred"), false);
            var finish = new JObj { { "cmd", "finish" } };
            int Index(List<Dictionary<string, object>> evs, Func<Dictionary<string, object>, bool> f) => evs.FindIndex(e => f(e));

            // a reviewed write: Console Restore's add-on change, confirmed, with the restart asked in the same moment (before anything is written)
            {
                var c = SmallNoOrig(); SetInstalled(c, Methods.Mod, Methods.Nucleus); SetStart(c, "native never on default 10");
                int writesWhenAsked = -1;
                var evs = WorkerUntilFinished(new JObj { { "cmd", "method-plan" }, { "console", "simulated" }, { "folder", c }, { "choose", true } }, s, ev =>
                    ev.S("event") == "addon-state" ? new[] { Target("method-target", Choice(true, "direct", "ccs-home")) }
                    : ev.S("event") == "method-plan" ? Fn(() => { writesWhenAsked = Writes(c).Count; return new[] { Confirm("method-confirm", ev.O("plan")), finish }; })
                    : null);
                int ir = Index(evs, e => e.S("event") == "result"), iff = Index(evs, e => e.S("event") == "finished");
                var w = Writes(c);
                Check(writesWhenAsked == 0 && ir >= 0 && evs[ir].S("state") == "scheduled" && iff > ir && evs[iff].B("restarting")
                      && w.SequenceEqual(new[] { "nstart ccs-home never on default 10", "finish (restart)" }) && StartIn(c) == "ccs-home never on default 10",
                      "a restart asked while a reviewed write runs waits for it: the write is made and read back, its result is reported, then the console restarts (" + string.Join(", ", w) + "; "
                      + string.Join(", ", evs.Where(e => e.S("event") != "progress").Select(e => e.S("event") + (e.S("state") != null ? ":" + e.S("state") : ""))) + ")");
                if (ir >= 0) Gone(evs[ir].S("protective"));
                GoneConsole(c);
            }
            // a backup's read: the restart asked at its first progress waits until the backup is complete and checked; nothing is written
            {
                var c = SmallNoOrig(); bool asked = false;
                var evs = WorkerUntilFinished(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", c } }, s, ev =>
                    !asked && ev.S("event") == "progress" ? Fn(() => { asked = true; return new[] { finish }; }) : null);
                int ir = Index(evs, e => e.S("event") == "result"), iff = Index(evs, e => e.S("event") == "finished");
                var w = Writes(c);
                Check(asked && ir >= 0 && (evs[ir].S("state") == "complete" || evs[ir].S("state") == "complete-one-copy") && iff > ir && evs[iff].B("restarting")
                      && Index(evs, e => e.S("event") == "progress") < ir && w.SequenceEqual(new[] { "finish (restart)" }),
                      "a restart asked while a backup reads waits for it: the backup is completed and checked, reported, then the console restarts; nothing written (" + (ir >= 0 ? evs[ir].S("state") : "no result") + "; " + string.Join(", ", w) + ")");
                GoneConsole(c); GoneBackups(s);
            }
        }
    }
}
