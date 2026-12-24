// The worker's timing lines (Engine/PhaseClock.cs): how long each phase of an operation and each wait for the person took, in the
// worker's diagnostic output. PC only: a clock the test sets, and one backup of a stand-in console through the worker.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using CcsBackup.Engine;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        public static void PhaseClockGroup()
        {
            // ---- the clock by itself ----
            {
                long t = 0; var lines = new List<string>(); var c = new PhaseClock(lines.Add, () => t);
                c.Operation("backup"); c.At("identify"); t += 240; c.At("read", 10, 1000); t += 700; c.At("read", 400, 1000); t += 800; c.At("read", 1000, 1000);
                c.At("verify"); t += 260; c.End(); c.End();
                Check(string.Join(" | ", lines) == "timing backup identify 0.2s | timing backup read 1.5s 1000/1000 | timing backup verify 0.3s",
                    "phase-clock: a phase ends when the next begins or the operation ends, once, with its time and its last amount (" + string.Join(" | ", lines) + ")");

                lines.Clear(); c.Operation("prepare"); c.At("plan"); t += 1000; c.At(PhaseClock.OfEvent("prep-plan", null, false)); t += 42000; c.At("recheck", 0, 0); t += 3100; c.End();
                Check(string.Join(" | ", lines) == "timing prepare plan 1.0s | timing prepare wait-prep-plan 42.0s | timing prepare recheck 3.1s",
                    "phase-clock: the wait for the person's answer to a plan is its own line, apart from the phases before and after it (" + string.Join(" | ", lines) + ")");

                lines.Clear(); c.Operation("D:\\Backups\\someone\\backup"); c.At("read", 5, 10); c.At("Read this: D:\\Backups\\someone"); c.At("a b"); c.At(new string('a', 41)); c.At(null); c.At("read", 99, 10); t += 100; c.End();
                Check(lines.Count == 1 && lines[0] == "timing - read 0.1s 10/10",
                    "phase-clock: only the engine's own words are kept (lower-case letters, digits, hyphens): a path or a sentence is neither an operation nor a phase, and an amount never passes its whole (" + string.Join(" | ", lines) + ")");

                lines.Clear(); c.Operation("backup"); c.At("read"); t += 100; c.Operation("restore"); c.End();
                Check(lines.Count == 1 && lines[0] == "timing backup read 0.1s", "phase-clock: a new operation ends the phase of the one before, under that one's name (" + string.Join(" | ", lines) + ")");

                var thrown = new PhaseClock(_ => throw new IOException("no output")); thrown.Operation("backup"); thrown.At("read"); bool quiet = true;
                try { thrown.End(); thrown.At("verify"); thrown.End(); } catch { quiet = false; }
                Check(quiet, "phase-clock: an output that cannot be written never stops the operation");
            }

            // ---- which events begin a phase ----
            Check(PhaseClock.OfEvent("progress", "read", false) == "read" && PhaseClock.OfEvent("progress", "Read", false) == null && PhaseClock.OfEvent("progress", null, false) == null
                  && PhaseClock.OfEvent("usb-wait", null, true) == "wait-console" && PhaseClock.OfEvent("usb-wait", null, false) == "connect"
                  && PhaseClock.OfEvent("prep-plan", null, false) == "wait-prep-plan" && PhaseClock.OfEvent("plan", null, false) == "wait-plan" && PhaseClock.OfEvent("safety-ask", null, false) == "wait-safety-ask"
                  && PhaseClock.OfEvent("power-watch", null, false) == null && PhaseClock.OfEvent("console", null, false) == null && PhaseClock.OfEvent("result", null, false) == null && PhaseClock.OfEvent(null, null, false) == null,
                "phase-clock: a progress event begins the engine's phase, a wait for the console or for the person's answer begins a wait, and no other event begins anything");

            // ---- through the worker: one backup of a stand-in console ----
            var s = SettingsIn(NewDir("phase-clock"), true); var keep = WorkerHost.DiagnosticSink; var diag = new List<string>(); var cdir = SmallNoOrig();
            try
            {
                WorkerHost.DiagnosticSink = l => { lock (diag) diag.Add(l); };
                bool asked = false;
                var evs = WorkerUntilFinished(new JObj { { "cmd", "backup" }, { "console", "simulated" }, { "folder", cdir } }, s, ev =>
                {
                    if (ev.S("event") == "result" && !asked) { asked = true; return new[] { new JObj { { "cmd", "finish" } } }; }
                    return null;
                });
                List<string> all; lock (diag) all = diag.ToList();
                var timing = all.Where(l => l.Contains(" timing ")).ToList(); var res = evs.LastOrDefault(e => e.S("event") == "result");
                var said = evs.Where(e => e.S("event") == "progress").Select(e => e.S("phase")).Where(p => PhaseClock.Word(p) != null).Distinct().ToList();
                var timed = timing.Select(l => l.Split(' ')).Where(w => w.Length >= 5).Select(w => w[3]).ToList();
                var form = new Regex("^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9:.]{12}Z timing backup [a-z0-9-]{1,40} [0-9]{1,6}\\.[0-9]s( [0-9]{1,15}/[0-9]{1,15})?$");
                bool counted = timing.Any(l => Regex.IsMatch(l, " timing backup read [0-9.]+s ([0-9]+)/\\1$")) && timing.Any(l => Regex.IsMatch(l, " timing backup verify [0-9.]+s ([0-9]+)/\\1$"));
                bool clean = !all.Any(l => l.IndexOf(HwidA.Replace(" ", ""), StringComparison.OrdinalIgnoreCase) >= 0 || l.Contains(HwidA) || l.Contains(cdir) || l.Contains(s.PrimaryFolder) || l.Contains(":\\"));
                Check(res != null && (res.S("state") == "complete" || res.S("state") == "complete-one-copy") && timing.Count > 0 && timing.All(l => form.IsMatch(l)) && said.Count > 0 && said.All(timed.Contains)
                      && counted && clean,
                    "phase-clock through the worker: a backup's every phase is one timing line (its name, its time, and the whole amount for the phases that count one), with no identity of the console and no folder ("
                    + timing.Count + " lines: " + string.Join(", ", timing.Select(l => string.Join(" ", l.Split(' ').Skip(3)))) + "; phases said: " + string.Join(", ", said) + "; backup " + (res?.S("state") ?? "none") + ")");
            }
            finally { WorkerHost.DiagnosticSink = keep; GoneConsole(cdir); GoneBackups(s); }
        }
    }
}
