// Classic Cart Studio console engine: opening the console's FEL connection for a RAM boot, in both routes that send a program to the
// console's memory (RamBootLoader: the console programs of a recovery session; TestBootSession: Developer Mode's test boot).
// When the console's boot ROM shows its USB update mode instead of recovery mode (FEL; the same USB identity 1F3A:EFE8 with the IN 0x81 /
// OUT 0x02 endpoints), this asks it to switch, inside the task the person already started: the update mode's probe, then its enter-FEL
// question (FelLib/UsbUpdate.cs), the device let go, and a bounded wait for the same single device to come back in FEL mode, where the
// existing board check (Fel.Open) and each route's own identity checks follow before anything is sent.
// The sequence follows Hakchi2 CE commit 643d35df60c805603d89c6ec02bdaf59a98ba9ec, file hakchi_gui/WaitingFelForm.cs,
// AttemptUpdateHandshake and timer_Tick (open in the update mode, probe, enter FEL, close, wait for the FEL device):
// https://github.com/TeamShinkansen/Hakchi2-CE/blob/643d35df60c805603d89c6ec02bdaf59a98ba9ec/hakchi_gui/WaitingFelForm.cs
// That file is licensed under the GNU General Public License version 3, the LICENSE of that repository at that commit (the file itself
// carries no copyright notice); Classic Cart Studio does not change its terms.
// Changes for Classic Cart Studio, Copyright (C) 2026 Rance9, GPL-3.0-or-later (2026-12-20):
//   - the wait is bounded (FelEntryOptions.DeadlineMs overall, short polls) and cancellation is honored at every step; upstream waits
//     without a limit for any device with the identity;
//   - a probe that succeeds followed by an enter-FEL question that fails or is not confirmed, or a device that does not come back in FEL
//     mode, is a failure with its own reason; upstream reports success when only the probe succeeded;
//   - exactly one device with the console's USB identity at every look, before, during and after the switch; when Windows names the USB
//     port (UsbDeviceEntry.Location, IFelUsb.Location), the device that comes back must be on the port of the device that was asked;
//   - the device that comes back is opened only with the FEL endpoints and must pass Fel.Open's board check (0x00166700); a device in FEL
//     mode that fails it is refused at once, never asked again;
//   - no window and no debug output: progress and every reason are plain words for the routes' own progress and refusals.
// Nothing is written to the console's storage, no driver is changed and nothing is kept on this PC; the device is let go on every path.
using CcsConsole.Usb;
using FelLib;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace CcsConsole.RamBoot
{
    /// <summary>how one FEL connection is opened: the bounded wait after the update mode's switch, and who may cancel it</summary>
    public sealed class FelEntryOptions
    {
        public const int DefaultDeadlineMs = 20000, DefaultPollMs = 250;
        /// <summary>the whole wait, from the enter-FEL answer, for the device to come back in FEL mode</summary>
        public int DeadlineMs = DefaultDeadlineMs;
        /// <summary>the time between two looks at this PC's USB devices</summary>
        public int PollMs = DefaultPollMs;
        /// <summary>true when the person canceled the task; asked before every step and during every pause</summary>
        public Func<bool> Cancelled;
        /// <summary>progress in plain words</summary>
        public Action<string> Say;
    }

    public sealed class FelEntryResult
    {
        /// <summary>Ok: the connection is open in FEL mode and its board checked. UpdateMode: the console was found in its USB update mode
        /// (whether or not the switch worked). Canceled: the person canceled before the connection was open.</summary>
        public bool Ok, UpdateMode, Canceled;
        public string Error;
        /// <summary>the device as listed (after a switch, as it came back)</summary>
        public UsbDeviceEntry Device;
        /// <summary>what each step found, for Technical details</summary>
        public readonly List<string> Details = new List<string>();
    }

    public static class FelEntry
    {
        /// <summary>opens usb (through fel, whose Open makes the board check) on the single listed device found. When it shows the USB
        /// update mode, asks it to switch to FEL and waits (bounded) for the same single device to come back in FEL mode, then opens it
        /// the same way. Never throws: a refusal, a failure or a cancellation comes back in the result with usb closed.</summary>
        public static FelEntryResult Open(IUsbDeviceList devices, UsbDeviceEntry found, IFelUsb usb, Fel fel, FelEntryOptions o)
        {
            o = o ?? new FelEntryOptions();
            var r = new FelEntryResult { Device = found };
            try
            {
                if (Canceled(o)) return Cancel(r, usb);
                if (fel.Open(out var why)) { r.Ok = true; return r; }
                if (usb.Found != FelUsbMode.Update) { r.Error = why; return r; }
                r.UpdateMode = true; r.Details.Add(why);
                o.Say?.Invoke(global::CcsConsole.L10n.Msg.T("workbench.updatemode.progress_found"));
                // 1. the update mode, opened on its own endpoints: the same single device, on the same port
                if (!usb.OpenUpdate(FelDiscovery.FelVid, FelDiscovery.FelPid, out why)) return Fail(r, usb, global::CcsConsole.L10n.Msg.T("workbench.updatemode.not_opened", "why", why));
                var place = found?.Location ?? usb.Location;
                if (!SamePlace(found?.Location, usb.Location)) return Fail(r, usb, global::CcsConsole.L10n.Msg.T("workbench.updatemode.other_port"));
                var now = FelDiscovery.FindFel(devices);
                if (now.Count != 1) return Fail(r, usb, now.Count == 0 ? global::CcsConsole.L10n.Msg.T("workbench.updatemode.gone_before_switch") : global::CcsConsole.L10n.Msg.T("workbench.updatemode.another_device"));
                if (Canceled(o)) return Cancel(r, usb);
                var probe = UsbUpdate.Ask(usb, UsbUpdateQuestion.Probe);
                if (!probe.Ok) return Fail(r, usb, global::CcsConsole.L10n.Msg.T("workbench.updatemode.probe_failed", "problem", probe.Problem));
                r.Details.Add(global::CcsConsole.L10n.Msg.T("workbench.updatemode.detail_probe", "reply", probe.Reply));
                if (Canceled(o)) return Cancel(r, usb);
                var enter = UsbUpdate.Ask(usb, UsbUpdateQuestion.EnterFel);
                usb.Close();   // the console switches only once this PC lets go of it
                if (!enter.Ok) return Fail(r, usb, global::CcsConsole.L10n.Msg.T("workbench.updatemode.enter_failed", "problem", enter.Problem));
                r.Details.Add(global::CcsConsole.L10n.Msg.T("workbench.updatemode.detail_enter", "reply", enter.Reply));
                int seconds = (Math.Max(0, o.DeadlineMs) + 999) / 1000;
                o.Say?.Invoke(global::CcsConsole.L10n.Msg.T("workbench.updatemode.progress_waiting", "seconds", seconds));
                // 2. the bounded wait for the same single device in FEL mode
                var sw = Stopwatch.StartNew(); bool seenGone = false, stillUpdate = false; string last = null;
                while (true)
                {
                    if (!Pause(o, sw)) return Cancel(r, usb);
                    if (sw.ElapsedMilliseconds >= o.DeadlineMs) break;
                    var list = FelDiscovery.FindFel(devices);
                    if (list.Count > 1) return Fail(r, usb, global::CcsConsole.L10n.Msg.T("workbench.updatemode.another_device"));
                    if (list.Count == 0) { seenGone = true; continue; }
                    if (!SamePlace(place, list[0].Location)) return Fail(r, usb, global::CcsConsole.L10n.Msg.T("workbench.updatemode.other_port"));
                    if (fel.Open(out why))
                    {
                        if (!SamePlace(place, usb.Location)) return Fail(r, usb, global::CcsConsole.L10n.Msg.T("workbench.updatemode.other_port"));
                        var after = FelDiscovery.FindFel(devices);
                        if (after.Count != 1) return Fail(r, usb, global::CcsConsole.L10n.Msg.T("workbench.updatemode.another_device"));
                        r.Ok = true; r.Device = list[0];
                        if (seenGone) r.Details.Add(global::CcsConsole.L10n.Msg.T("workbench.updatemode.detail_left"));
                        r.Details.Add(global::CcsConsole.L10n.Msg.T("workbench.updatemode.detail_back", "ms", sw.ElapsedMilliseconds));
                        o.Say?.Invoke(global::CcsConsole.L10n.Msg.T("workbench.updatemode.progress_back"));
                        return r;
                    }
                    if (usb.Found == FelUsbMode.Fel) return Fail(r, usb, why);   // FEL mode, refused (another board, no answer): never asked again
                    stillUpdate = usb.Found == FelUsbMode.Update; last = why;
                }
                if (last != null) r.Details.Add(last);
                return Fail(r, usb, stillUpdate ? global::CcsConsole.L10n.Msg.T("workbench.updatemode.still_update", "seconds", seconds)
                    : global::CcsConsole.L10n.Msg.T("workbench.updatemode.not_back", "seconds", seconds));
            }
            catch (Exception ex) { return Fail(r, usb, r.UpdateMode ? global::CcsConsole.L10n.Msg.T("workbench.updatemode.switch_error", "error", ex.Message) : ex.Message); }
        }

        /// <summary>the same USB port: nothing to compare when the first look had no port; a port that was named must be named again, the same</summary>
        public static bool SamePlace(string expected, string now) => expected == null || now != null && string.Equals(expected, now, StringComparison.OrdinalIgnoreCase);

        static bool Canceled(FelEntryOptions o) { try { return o.Cancelled != null && o.Cancelled(); } catch (Exception) { return true; } }

        /// <summary>waits one poll interval in short steps (never past the deadline); false when the person canceled</summary>
        static bool Pause(FelEntryOptions o, Stopwatch sw)
        {
            var until = Math.Min(sw.ElapsedMilliseconds + Math.Max(1, o.PollMs), (long)o.DeadlineMs);
            while (true)
            {
                if (Canceled(o)) return false;
                var left = until - sw.ElapsedMilliseconds;
                if (left <= 0) return true;
                Thread.Sleep((int)Math.Min(50, left));
            }
        }

        static FelEntryResult Fail(FelEntryResult r, IFelUsb usb, string why)
        {
            try { usb.Close(); } catch (Exception) { }
            r.Ok = false; r.Error = why; return r;
        }

        static FelEntryResult Cancel(FelEntryResult r, IFelUsb usb)
        {
            try { usb.Close(); } catch (Exception) { }
            r.Ok = false; r.Canceled = true; r.Error = global::CcsConsole.L10n.Msg.T("workbench.updatemode.canceled"); return r;
        }
    }
}
