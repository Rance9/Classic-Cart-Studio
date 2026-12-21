// Classic Cart Studio console backup and restore engine tests: a console whose boot ROM shows its USB update mode instead of FEL, through
// both of the engine's FEL routes: a recovery session's console program (RecoverySessions.SendImage, the FEL step of OpenReal) and Developer
// Mode's test boot (DeveloperTestBoot.OpenOver, the connection of OpenReal). GPL-3.0-or-later. Only the simulated FEL device and a simulated
// USB list (CcsConsole.Tests SimulatedFelDevice, SimulatedBus): no USB device of this PC is listed or opened, and OpenReal is never called.
using CcsBackup.Device;
using CcsBackup.Engine;
using CcsConsole.RamBoot;
using CcsConsole.Tests;
using CcsConsole.Usb;
using FelLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using static CcsBackup.Tests.Program;

namespace CcsBackup.Tests
{
    static partial class Tests
    {
        public static void FelUpdate()
        {
            string Tc(string key, params object[] a) => global::CcsConsole.L10n.Msg.T(key, a);
            string Tb(string key, params object[] a) => global::CcsBackup.L10n.Msg.T(key, a);
            var image = RecoveryImages.Load(ImageKind.Backup);
            const string Steps = "hold RESET, switch POWER on and keep holding RESET for about 5 seconds";

            // ---- a recovery session's console program (RecoverySessions.SendImage)
            (RamBootResult r, Exception ex, SimulatedFelDevice dev, List<string> said, long ms) Send(Action<SimulatedFelDevice, SimulatedBus> setup, Func<bool> cancelled = null, int deadlineMs = 3000)
            {
                var dev = new SimulatedFelDevice { UpdateMode = true }; var bus = new SimulatedBus { Device = dev }; setup?.Invoke(dev, bus);
                var loader = new RamBootLoader(bus, () => dev) { DramInitSleepMs = 0, UpdateModeDeadlineMs = deadlineMs, UpdateModePollMs = 20 };
                var said = new List<string>(); var sw = Stopwatch.StartNew();
                try { return (RecoverySessions.SendImage(image, loader, said.Add, cancelled), null, dev, said, sw.ElapsedMilliseconds); }
                catch (Exception e) { return (null, e, dev, said, sw.ElapsedMilliseconds); }
            }
            {
                var x = Send(null);
                Check(x.ex == null && x.r.BootCommandSent && x.r.UpdateMode && x.dev.UpdateQuestions.SequenceEqual(new byte[] { 0, 2 }) && x.dev.BootCommand == "boota 47400000" && x.dev.Violations.Count == 0,
                    "session: a console in its USB update mode is switched to FEL inside the task and the console program is sent (" + x.ex?.Message + ")");
                Check(x.said.Contains(Tc("workbench.updatemode.progress_found")) && x.said.Contains(Tc("workbench.updatemode.progress_back")) && x.said.Contains(Tc("workbench.updatemode.detail_enter", "reply", "usb_update_efex")),
                    "session: the progress the window and Install on Console show says what happened, with the answers for Technical details");
            }
            foreach (var (what, setup, inner) in new (string, Action<SimulatedFelDevice, SimulatedBus>, string)[]
            {
                ("the probe's answer is wrong", (d, b) => d.ProbeFault = "status", "workbench.updatemode.probe_failed"),
                ("the probe succeeds but enter FEL is not confirmed", (d, b) => d.EnterReply = "usb_update_other", "workbench.updatemode.enter_failed"),
                ("the console never comes back", (d, b) => d.NeverReturns = true, "workbench.updatemode.not_back"),
                ("a second device appears during the wait", (d, b) => b.SecondFromLook = 5, "workbench.updatemode.another_device"),
                ("the console comes back on another port", (d, b) => d.PortAfterSwitch = "PCIROOT(0)#USB(9)", "workbench.updatemode.other_port"),
                ("another board comes back", (d, b) => d.BoardAfterSwitch = 0x00123400, null),
            })
            {
                var x = Send(setup, deadlineMs: 600);
                var rex = x.ex as ConsoleRefusedException;
                var head = inner == null ? null : Tc(inner, "problem", "", "seconds", 1).Split('{')[0].TrimEnd(':', ' ');
                Check(rex != null && rex.Code == "update-mode" && rex.Message.StartsWith(Tb("workbench.updatemode.session_refused", "reason", "").Split('(')[0], StringComparison.Ordinal)
                    && rex.Message.Contains(Steps) && rex.Message.Contains("Nothing was read or written.") && (head == null || rex.Message.Contains(head))
                    && x.dev.Downloads.Count == 0 && x.dev.Executed.Count == 0 && x.ms < 3000,
                    "session, " + what + ": refused with its reason and the recovery-mode steps, nothing sent (" + x.ex?.Message + ")");
            }
            {
                bool stop = false;
                var x = Send((d, b) => { d.NeverReturns = true; b.OnLook = n => stop = n >= 4; }, () => stop, 20000);
                Check(x.ex is OperationCanceledException && x.dev.Downloads.Count == 0 && x.ms < 3000, "session, canceled during the wait: the task's own cancel, nothing sent (" + x.ms + " ms of a 20 s wait)");
                var y = Send((d, b) => { d.UpdateMode = false; d.Board = 0x00123400; });
                var rex = y.ex as ConsoleRefusedException;
                Check(rex != null && rex.Code == "fel" && rex.Message.Contains("00123400") && y.dev.UpdateOpens == 0, "session, a console in FEL mode with another board: refused as before, no update-mode question (" + y.ex?.Message + ")");
                var z = Send((d, b) => b.Others.Add(new UsbDeviceEntry { Vid = 0x1F3A, Pid = 0xEFE8, Name = "second" }));
                rex = z.ex as ConsoleRefusedException;
                Check(rex != null && rex.Code == "fel" && z.dev.UpdateOpens == 0 && z.dev.Opens == 0, "session, two devices with the console's USB identity: refused before anything is opened (" + z.ex?.Message + ")");
            }

            // ---- Developer Mode's test boot (DeveloperTestBoot.OpenOver)
            var sid = new byte[] { 0x61, 0xaa, 0x61, 0x04, 0x00, 0x00, 0x18, 0x88, 0x00, 0x00, 0x67, 0x1e, 0x00, 0x80, 0x11, 0x6c };
            (ITestBootTarget t, Exception ex, SimulatedFelDevice dev, List<string> said) Open(Action<SimulatedFelDevice, SimulatedBus> setup, Func<bool> cancelled = null, int deadlineMs = 3000)
            {
                var dev = new SimulatedFelDevice { UpdateMode = true }; dev.Poke(Fel.sid_base, sid); var bus = new SimulatedBus { Device = dev }; setup?.Invoke(dev, bus);
                var said = new List<string>();
                try { return (DeveloperTestBoot.OpenOver(bus, () => dev, new FelEntryOptions { Say = said.Add, Cancelled = cancelled, DeadlineMs = deadlineMs, PollMs = 20 }), null, dev, said); }
                catch (Exception e) { return (null, e, dev, said); }
            }
            {
                var x = Open(null);
                using (x.t)
                    Check(x.ex == null && x.t != null && !x.t.Simulated && x.t.ReadSid() == "0461aa61 88180000 1e670000 6c118000" && x.dev.UpdateQuestions.SequenceEqual(new byte[] { 0, 2 })
                        && x.dev.Downloads.Count == 0 && x.dev.Executed.Count == 0 && x.said.Contains(Tc("workbench.updatemode.progress_found")),
                        "test boot: a console in its USB update mode is switched to FEL, its board checked and SID read, nothing written (" + x.ex?.Message + ")");
                var y = Open((d, b) => d.EnterFault = "tag");
                var rex = y.ex as ConsoleRefusedException;
                Check(rex != null && rex.Code == "update-mode" && rex.Message.Contains(Tc("workbench.updatemode.enter_failed", "problem", "").TrimEnd()) && rex.Message.Contains(Steps) && rex.Message.Contains("Nothing was sent.")
                    && y.dev.Downloads.Count == 0, "test boot, the probe succeeds but enter FEL is not confirmed: refused with its reason and the steps, nothing sent (" + y.ex?.Message + ")");
                var z = Open((d, b) => d.NeverReturns = true, deadlineMs: 500);
                rex = z.ex as ConsoleRefusedException;
                Check(rex != null && rex.Code == "update-mode" && rex.Message.Contains(Tc("workbench.updatemode.not_back", "seconds", 1)), "test boot, never back: refused at the deadline (" + z.ex?.Message + ")");
                bool stop = false;
                var c = Open((d, b) => { d.NeverReturns = true; b.OnLook = n => stop = n >= 3; }, () => stop, 20000);
                Check(c.ex is OperationCanceledException && c.dev.Downloads.Count == 0, "test boot, canceled during the wait: the task's own cancel, nothing sent");
                var f = Open((d, b) => { d.UpdateMode = false; d.Board = 0x00123400; });
                rex = f.ex as ConsoleRefusedException;
                Check(rex != null && rex.Code == "fel" && rex.Message.Contains("00123400") && f.dev.UpdateOpens == 0, "test boot, a console in FEL mode with another board: refused as before (" + f.ex?.Message + ")");
            }
        }
    }
}
