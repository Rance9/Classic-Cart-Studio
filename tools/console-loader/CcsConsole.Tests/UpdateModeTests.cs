// Classic Cart Studio console engine tests. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The console's boot ROM in its USB update mode (the same USB identity, endpoints IN 0x81 / OUT 0x02) instead of FEL: the bounded switch to
// FEL inside the task (FelEntry), through both routes that send a program to the console's memory, RamBootLoader (a recovery session's
// console programs) and TestBootSession (Developer Mode's test boot). Only simulated devices and a simulated USB list: no USB device of
// this PC is listed or opened.
using CcsConsole.RamBoot;
using CcsConsole.Usb;
using FelLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace CcsConsole.Tests
{
    static class UpdateModeTests
    {
        static string T(string key, params object[] a) => global::CcsConsole.L10n.Msg.T(key, a);

        sealed class Run
        {
            public RamBootResult R; public SimulatedFelDevice Dev; public SimulatedBus Bus; public List<string> Said = new List<string>(); public int Calls; public long Ms;
            public bool Nothing => Dev.Downloads.Count == 0 && Dev.Executed.Count == 0;
            public bool Released => Dev.Log.Count > 0 && (Dev.Log.Last() == "close" || Dev.Log.Last() == "close update" || Dev.Log.Last().StartsWith("open refused", StringComparison.Ordinal));
        }

        /// <summary>RamBootLoader on a simulated console that starts in its update mode (setup changes the device and the list)</summary>
        static Run Boot(RamImage img, Action<SimulatedFelDevice, SimulatedBus> setup = null, int deadlineMs = 3000, Func<bool> cancelled = null)
        {
            var x = new Run { Dev = new SimulatedFelDevice { UpdateMode = true } }; x.Bus = new SimulatedBus { Device = x.Dev };
            setup?.Invoke(x.Dev, x.Bus);
            var loader = new RamBootLoader(x.Bus, () => { x.Calls++; return x.Dev; }) { DramInitSleepMs = 0, UpdateModeDeadlineMs = deadlineMs, UpdateModePollMs = 20, Cancelled = cancelled };
            loader.Progress += p => { if (p.Message != null) x.Said.Add(p.Message); };
            var sw = Stopwatch.StartNew(); x.R = loader.Boot(img); x.Ms = sw.ElapsedMilliseconds;
            return x;
        }

        static bool Before(List<string> log, params string[] order)
        {
            int at = -1;
            foreach (var o in order) { int k = log.IndexOf(o, at + 1); if (k < 0) return false; at = k; }
            return true;
        }

        public static void All(RamImage img, Action<bool, string> Check)
        {
            // 8a. the switch works: probe, enter FEL, the device lets go, comes back in FEL mode on the same port, the board checked, then the program
            {
                var x = Boot(img);
                Check(x.R.Error == null && x.R.Transferred && x.R.BootCommandSent, "update mode: probe, enter FEL, back in FEL mode, then the program is sent (" + (x.R.Error ?? "no error") + ")");
                Check(x.R.UpdateMode && !x.R.UpdateModeFailed && !x.R.Canceled, "update mode: the result says the console was found in its update mode and switched");
                Check(x.Dev.UpdateQuestions.SequenceEqual(new byte[] { 0, 2 }) && x.Dev.Switches == 1, "update mode: exactly the probe (0) then enter FEL (2), never the exit question (1)");
                Check(x.Dev.Violations.Count == 0, "update mode: every question well formed and nothing out of order " + string.Join("; ", x.Dev.Violations));
                Check(Before(x.Dev.Log, "open refused: update mode", "open update", "update question 0", "update question 2", "close update", "open", "verify", "run 0x00002000"),
                    "update mode: refused in FEL first, opened on the update endpoints, asked, let go, opened again in FEL and its board verified before anything runs: " + string.Join(", ", x.Dev.Log.Take(10)));
                Check(x.Said.Contains(T("workbench.updatemode.progress_found")) && x.Said.Contains(T("workbench.updatemode.progress_waiting", "seconds", 3)) && x.Said.Contains(T("workbench.updatemode.progress_back")),
                    "update mode: progress says it was found, how long it waits and that the console is back in recovery mode");
                Check(x.R.Details.Contains(T("workbench.updatemode.detail_probe", "reply", "usb_update_probe_ok")) && x.R.Details.Contains(T("workbench.updatemode.detail_enter", "reply", "usb_update_efex")) && x.R.Details.Contains(T("workbench.updatemode.detail_left")),
                    "update mode: Technical details carry both answers and that the device left the USB list and came back");
                Check(x.Dev.BootCommand == "boota 47400000" && x.Dev.Executed.SequenceEqual(new uint[] { 0x2000, 0x47000000 }), "update mode: the same RAM boot follows (fes1, the image, boota 47400000)");
            }
            // 8b. faults in the probe's answer: refused, never asked to switch, nothing sent
            foreach (var (fault, reply, key) in new[] { ("signature", (string)null, "workbench.updatemode.status_signature"), ("tag", null, "workbench.updatemode.status_tag"), ("status", null, "workbench.updatemode.status_error"),
                (null, "usb_update_probe_no", "workbench.updatemode.reply_wrong"), ("short", null, "workbench.updatemode.answer_short"), ("silent", null, "workbench.updatemode.no_answer"), ("unwritable", null, "workbench.updatemode.question_not_sent") })
            {
                var x = Boot(img, (d, b) => { d.ProbeFault = fault; if (reply != null) d.ProbeReply = reply; });
                var head = T("workbench.updatemode.probe_failed", "problem", "").TrimEnd();
                Check(x.R.Error != null && x.R.Error.StartsWith(head, StringComparison.Ordinal) && x.R.UpdateModeFailed && x.R.FailedAt == RamBootStage.Open
                    && !x.Dev.UpdateQuestions.Contains(2) && x.Dev.Switches == 0 && x.Nothing && x.Released,
                    $"update mode, probe answer {fault ?? "text " + reply}: refused before the switch, nothing sent, USB released ({x.R.Error})");
                Check(x.R.Error != null && Expect(key, x.R.Error), $"update mode, probe answer {fault ?? "text " + reply}: the reason names what was wrong");
            }
            // 8c. the probe succeeds but the enter-FEL answer is wrong or missing: a failure with its reason, never success (even when the device switched anyway)
            foreach (var (fault, reply, key, switches) in new[] { ("signature", (string)null, "workbench.updatemode.status_signature", true), ("tag", null, "workbench.updatemode.status_tag", true), ("status", null, "workbench.updatemode.status_error", false),
                (null, "usb_update_efex_no", "workbench.updatemode.reply_wrong", true), ("short", null, "workbench.updatemode.answer_short", true), ("silent", null, "workbench.updatemode.no_answer", false), ("unwritable", null, "workbench.updatemode.question_not_sent", false) })
            {
                var x = Boot(img, (d, b) => { d.EnterFault = fault; if (reply != null) d.EnterReply = reply; d.SwitchOnEnter = switches; });
                var head = T("workbench.updatemode.enter_failed", "problem", "").TrimEnd();
                Check(x.R.Error != null && x.R.Error.StartsWith(head, StringComparison.Ordinal) && x.R.UpdateModeFailed && !x.R.Transferred && !x.R.BootCommandSent && x.Nothing && x.Released && Expect(key, x.R.Error),
                    $"update mode, probe ok but enter-FEL answer {fault ?? "text " + reply}{(switches ? " (the device switched anyway)" : "")}: a failure, nothing sent ({x.R.Error})");
                Check(x.Dev.Opens == 1, $"update mode, enter-FEL answer {fault ?? "text " + reply}: not opened again in FEL after the failed answer");
            }
            // 8d. the device never comes back: the wait ends at its deadline
            {
                var x = Boot(img, (d, b) => d.NeverReturns = true, deadlineMs: 600);
                Check(x.R.Error == T("workbench.updatemode.not_back", "seconds", 1) && x.R.UpdateModeFailed && x.Nothing, "update mode, never back: refused with the wait's reason (" + x.R.Error + ")");
                Check(x.Ms >= 550 && x.Ms < 3000, $"update mode, never back: the wait is bounded by its deadline ({x.Ms} ms for 600 ms)");
                var y = Boot(img, (d, b) => d.StaysInUpdate = true, deadlineMs: 600);
                Check(y.R.Error == T("workbench.updatemode.still_update", "seconds", 1) && y.Dev.UpdateQuestions.SequenceEqual(new byte[] { 0, 2 }) && y.Nothing && y.Ms < 3000,
                    $"update mode, still in update mode at the deadline: refused, asked only once ({y.R.Error}; {y.Ms} ms)");
            }
            // 8e. one physical console: a second device with the identity at any look is refused
            {
                var x = Boot(img, (d, b) => b.Others.Add(new UsbDeviceEntry { Vid = 0x1F3A, Pid = 0xEFE8, Name = "second" }));
                Check(x.R.FailedAt == RamBootStage.Discover && x.Calls == 0 && x.Dev.UpdateOpens == 0, "update mode, two devices from the start: refused at discovery, nothing opened (" + x.R.Error + ")");
                x = Boot(img, (d, b) => b.SecondFromLook = 2);
                Check(x.R.Error == T("workbench.updatemode.another_device") && x.Dev.UpdateQuestions.Count == 0 && x.Dev.Switches == 0 && x.Nothing, "update mode, a second device before the questions: refused, nothing asked (" + x.R.Error + ")");
                x = Boot(img, (d, b) => b.SecondFromLook = 5);
                Check(x.R.Error == T("workbench.updatemode.another_device") && x.Dev.Switches == 1 && x.Nothing, "update mode, a second device beside the console that came back: refused, nothing sent (" + x.R.Error + ")");
                x = Boot(img, (d, b) => { d.NeverReturns = true; b.SecondFromLook = 3; });
                Check(x.R.Error == T("workbench.updatemode.other_port") && x.Dev.Opens == 1 && x.Nothing, "update mode, the console gone and another device on another port in its place: refused, never opened (" + x.R.Error + ")");
                x = Boot(img, (d, b) => { d.AbsentAfterSwitch = 0; b.SecondFromLook = 4; });
                Check(x.R.Error == T("workbench.updatemode.another_device") && x.Nothing, "update mode, a second device just after the console came back: refused, nothing sent (" + x.R.Error + ")");
                x = Boot(img, (d, b) => d.PortAfterSwitch = "PCIROOT(0)#USB(5)");
                Check(x.R.Error == T("workbench.updatemode.other_port") && x.Nothing, "update mode, the device that came back is on another port: refused (" + x.R.Error + ")");
                x = Boot(img, (d, b) => d.Port = null);
                Check(x.R.Error == null && x.R.BootCommandSent, "update mode, Windows names no port: the single-device checks and the board check alone admit it (" + (x.R.Error ?? "no error") + ")");
                Check(FelEntry.SamePlace(null, "a") && FelEntry.SamePlace("A", "a") && !FelEntry.SamePlace("a", null) && !FelEntry.SamePlace("a", "b"), "same port: nothing to compare without a first port; a named port must be named again, the same");
            }
            // 8f. the board after the switch is checked as always
            {
                var x = Boot(img, (d, b) => d.BoardAfterSwitch = 0x00165100);
                var want = string.Format(T("workbench.fel.board_id_0x_0_x8_is", "open_brace", "{", "close_brace", "}"), 0x00165100u, Fel.ExpectedBoard);
                Check(x.R.Error == want && x.R.UpdateModeFailed && x.Nothing && x.Dev.Opens == 2 && x.Released, "update mode, another board after the switch: refused at once by the board check, never asked again (" + x.R.Error + ")");
            }
            // 8g. cancellation: before the questions, between them, and during the wait
            {
                bool stop = false;
                var x = Boot(img, (d, b) => b.OnLook = n => { if (n >= 4) stop = true; d.NeverReturns = true; }, deadlineMs: 20000, cancelled: () => stop);
                Check(x.R.Canceled && !x.R.UpdateModeFailed && x.R.Error == T("workbench.updatemode.canceled") && x.Nothing && x.Ms < 3000, $"update mode, canceled during the wait: stops within the poll, nothing sent ({x.Ms} ms of a 20 s wait)");
                stop = true;
                x = Boot(img, cancelled: () => stop);
                Check(x.R.Canceled && x.Dev.UpdateOpens == 0 && x.Dev.Opens == 0 && x.Nothing, "canceled before the connection opens: nothing opened or sent");
                int asks = 0;
                x = Boot(img, (d, b) => { }, cancelled: () => ++asks >= 3);
                Check(x.R.Canceled && x.Dev.UpdateQuestions.Count == 1 && x.Dev.Switches == 0 && x.Released, "update mode, canceled after the probe: enter FEL is not asked, USB released");
            }
            // 8h. a console in FEL mode is unchanged: no question, the existing route
            {
                var x = Boot(img, (d, b) => d.UpdateMode = false);
                Check(x.R.Error == null && !x.R.UpdateMode && x.Dev.UpdateOpens == 0 && x.Dev.UpdateQuestions.Count == 0 && x.R.Details.Count == 0, "FEL mode: opened directly, no update-mode question");
                x = Boot(img, (d, b) => { d.UpdateMode = false; d.OpenSucceeds = false; });
                Check(x.R.Error == x.Dev.OpenRefusal && !x.R.UpdateMode && x.Dev.UpdateOpens == 0, "other endpoints (neither mode): refused as before, no update-mode question (" + x.R.Error + ")");
            }
            // 9. Developer Mode's test boot over the same switch (TestBootSession)
            {
                SimulatedFelDevice d = null;
                TestBootSession Open(Action<SimulatedFelDevice, SimulatedBus> setup, out string why, out FelEntryResult entry, Func<bool> cancelled = null, int deadlineMs = 3000)
                {
                    d = new SimulatedFelDevice { UpdateMode = true }; d.Poke(0x01c23800, new byte[] { 1, 0, 0, 0, 2, 0, 0, 0, 3, 0, 0, 0, 4, 0, 0, 0 });
                    var bus = new SimulatedBus { Device = d }; setup?.Invoke(d, bus); var dev = d;
                    return TestBootSession.Open(bus, () => dev, img.Fes1, img.UbootSd, new FelEntryOptions { DeadlineMs = deadlineMs, PollMs = 20, Cancelled = cancelled }, out why, out entry);
                }
                using (var s = Open(null, out var why, out var e))
                {
                    Check(s != null && why == null && e.Ok && e.UpdateMode && s.Entry == e && s.Sid == "00000001 00000002 00000003 00000004" && d.UpdateQuestions.SequenceEqual(new byte[] { 0, 2 }) && d.Violations.Count == 0,
                        "test boot, update mode: switched, opened in FEL, board checked and SID read (" + (why ?? s?.Sid) + ")");
                    Check(d.Downloads.Count == 0 && d.Executed.Count == 0, "test boot, update mode: nothing written to the console's memory before the plan's confirmation");
                }
                var s2 = Open((x, b) => x.EnterFault = "status", out var why2, out var e2);
                Check(s2 == null && e2.UpdateMode && !e2.Ok && why2.StartsWith(T("workbench.updatemode.enter_failed", "problem", "").TrimEnd(), StringComparison.Ordinal) && d.Downloads.Count == 0, "test boot, probe ok but enter FEL not confirmed: refused with its reason (" + why2 + ")");
                s2 = Open((x, b) => x.NeverReturns = true, out why2, out e2, deadlineMs: 500);
                Check(s2 == null && why2 == T("workbench.updatemode.not_back", "seconds", 1), "test boot, never back: refused at the deadline (" + why2 + ")");
                s2 = Open((x, b) => b.SecondFromLook = 5, out why2, out e2);
                Check(s2 == null && why2 == T("workbench.updatemode.another_device"), "test boot, a second device during the wait: refused (" + why2 + ")");
                s2 = Open((x, b) => x.BoardAfterSwitch = 0x00165100, out why2, out e2);
                Check(s2 == null && why2 != null && why2.Contains("00165100"), "test boot, another board after the switch: refused (" + why2 + ")");
                bool stop = false;
                s2 = Open((x, b) => { x.NeverReturns = true; b.OnLook = n => stop = n >= 3; }, out why2, out e2, () => stop, 20000);
                Check(s2 == null && e2.Canceled, "test boot, canceled during the wait: no session, canceled");
            }
        }

        /// <summary>the reason carries the inner problem the key describes (its text before the first placeholder)</summary>
        static bool Expect(string key, string error)
        {
            var en = global::CcsConsole.L10n.Msg.T(key);
            int k = en.IndexOf('{'); var head = k < 0 ? en : en.Substring(0, k);
            return head.Length > 0 && error.Contains(head);
        }
    }
}
