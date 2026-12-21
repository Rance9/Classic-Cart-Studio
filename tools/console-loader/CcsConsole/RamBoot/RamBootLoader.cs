// Classic Cart Studio console engine: the RAM boot (a validated RAM image sent to a console in FEL mode and started there).
// This project's RAM-boot orchestration, derived from the FEL memboot sequence of Hakchi2 CE 3.9.3 by Team Shinkansen
// (https://github.com/TeamShinkansen/Hakchi2-CE), commit 25bfcfd04b8ed12f7d513dc87c2a0f7096d38ebc, file Tasks/MembootTasks.cs,
// WaitForFelOrMembootableShell and MembootFel: open the FEL device, verify board 0x00166700, run fes1 (DRAM init), write the boot
// image at 0x47400000 in 65,536-byte FEL_DOWNLOAD chunks, then write u-boot at 0x47000000 with bootcmd="boota 47400000" and run it.
// Pinned source: https://github.com/TeamShinkansen/Hakchi2-CE/blob/25bfcfd04b8ed12f7d513dc87c2a0f7096d38ebc/Tasks/MembootTasks.cs
// That sequence is licensed under the GNU General Public License version 3, the LICENSE of that repository at that commit (the file
// itself carries no copyright notice); Classic Cart Studio does not change its terms.
// Changes for Classic Cart Studio, Copyright (C) 2026 Rance9, GPL-3.0-or-later (provenance and change notice added 2026-11-22):
//   - the sequence runs in this project's own RamBootLoader, outside Hakchi2 CE's task and window framework: the USB device list
//     and the transport are given to it, it reports named stages and progress, and it never throws (a failure comes back in
//     RamBootResult with the stage it stopped at);
//   - the console is found only by its FEL identity (USB 1F3A:EFE8) and exactly one such device must be connected; there is no
//     waiting window and no shell path (WaitForFelOrMembootableShell's shell and SD-card checks are not used);
//   - fes1, u-boot and the boot image come from a RAM image already validated by RamImage.Load, instead of Hakchi2 CE's resources
//     and hakchi package; MembootFel's kernel-size adjustment and its kernel command-line edit are not done here;
//   - the boot command is fixed (RamImage.BootCommand), and the result says that sending it does not prove the console booted.
//   - (2026-12-20) the FEL connection is opened through FelEntry: a console whose boot ROM shows its USB update mode instead of FEL is
//     asked to switch, within a bounded wait that can be canceled (Cancelled, UpdateModeDeadlineMs); see FelEntry.cs for its source.
// Nothing else is sent.
using CcsConsole.Usb;
using FelLib;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CcsConsole.RamBoot
{
    public enum RamBootStage { Discover, Open, DramInit, Transfer, BootCommand, Done, Failed }

    public sealed class RamBootProgress
    {
        public RamBootStage Stage; public string Message; public long Done, Total;
        public double Percent => Total > 0 ? 100.0 * Done / Total : 0;
    }

    public sealed class RamBootResult
    {
        public bool Transferred, BootCommandSent; public string Error; public RamBootStage FailedAt; public string Device;
        public TimeSpan Elapsed;
        /// <summary>UpdateMode: the console was found in its USB update mode (FelEntry); UpdateModeFailed: and its switch to FEL did not work.
        /// Canceled: the person canceled before anything was sent.</summary>
        public bool UpdateMode, UpdateModeFailed, Canceled;
        /// <summary>what the connection's steps found, for Technical details</summary>
        public readonly List<string> Details = new List<string>();
        public static string NotProof => global::CcsConsole.L10n.Msg.T("workbench.ram_boot_loader.image_is_in_the_console_s");
    }

    public static class FelDiscovery
    {
        public const ushort FelVid = 0x1F3A, FelPid = 0xEFE8;
        /// <summary>exactly the console's boot ROM identity; anything else (a phone, a hub, another gadget) is ignored</summary>
        public static List<UsbDeviceEntry> FindFel(IUsbDeviceList list) => list.Devices().Where(d => d.Vid == FelVid && d.Pid == FelPid).ToList();
    }

    public sealed class RamBootLoader
    {
        readonly IUsbDeviceList devices; readonly Func<IFelUsb> transport;
        public event Action<RamBootProgress> Progress;
        public int DramInitSleepMs = 2000;
        /// <summary>true when the person canceled the task (asked while the connection opens, before anything is sent)</summary>
        public Func<bool> Cancelled;
        /// <summary>the bounded wait for a console in its USB update mode to come back in FEL mode (FelEntryOptions)</summary>
        public int UpdateModeDeadlineMs = FelEntryOptions.DefaultDeadlineMs, UpdateModePollMs = FelEntryOptions.DefaultPollMs;
        public RamBootLoader(IUsbDeviceList devices, Func<IFelUsb> transport) { this.devices = devices; this.transport = transport; }

        void Report(RamBootStage s, string m, long done = 0, long total = 0) => Progress?.Invoke(new RamBootProgress { Stage = s, Message = m, Done = done, Total = total });

        /// <summary>the image must already be validated (RamImage.Load). Never throws: errors come back in the result.</summary>
        public RamBootResult Boot(RamImage image)
        {
            var res = new RamBootResult(); var t0 = DateTime.UtcNow; var stage = RamBootStage.Discover;
            try
            {
                Report(stage, global::CcsConsole.L10n.Msg.T("workbench.ram_boot_loader.looking_for_the_console_in_fel"));
                var fel = FelDiscovery.FindFel(devices);
                if (fel.Count == 0) return Fail(res, stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.no_console_in_fel_mode_was"), t0);
                if (fel.Count > 1) return Fail(res, stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.more_than_one_device_in_fel"), t0);
                res.Device = fel[0].ToString();
                stage = RamBootStage.Open; Report(stage, global::CcsConsole.L10n.Msg.T("workbench.ram_boot_loader.opening", "res", res.Device));
                using (var usb = transport())
                using (var f = new Fel(usb) { Fes1Bin = image.Fes1, UBootBin = image.UbootSd, DramInitSleepMs = DramInitSleepMs })
                {
                    var entry = FelEntry.Open(devices, fel[0], usb, f, new FelEntryOptions
                    {
                        DeadlineMs = UpdateModeDeadlineMs, PollMs = UpdateModePollMs, Cancelled = Cancelled, Say = m => Report(RamBootStage.Open, m),
                    });
                    res.UpdateMode = entry.UpdateMode; res.UpdateModeFailed = entry.UpdateMode && !entry.Ok && !entry.Canceled; res.Canceled = entry.Canceled; res.Details.AddRange(entry.Details);
                    if (!entry.Ok) return Fail(res, stage, entry.Error, t0);
                    if (entry.Device != null) res.Device = entry.Device.ToString();
                    if (f.UbootCommandOffset < 0) return Fail(res, stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.u_boot_has_no_bootcmd_variable"), t0);
                    stage = RamBootStage.DramInit; Report(stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.initializing_the_console_s_memory_fes1"));
                    f.InitDram(true);
                    Report(stage, f.DramWasResident ? global::CcsConsole.L10n.Msg.T("workbench.ram_boot_loader.memory_was_already_initialized") : global::CcsConsole.L10n.Msg.T("workbench.ram_boot_loader.memory_initialized"));
                    stage = RamBootStage.Transfer; long total = image.Image.Length, done = 0;
                    Report(stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.transferring_the_image_to_ram_at"), 0, total);
                    f.WriteMemory(Fel.transfer_base_m, image.Image, (a, c) => { done = Math.Min(total, done + Fel.MaxBulkSize); Report(RamBootStage.Transfer, null, done, total); });
                    res.Transferred = true;
                    stage = RamBootStage.BootCommand; Report(stage, global::CcsConsole.L10n.Msg.T("workbench.engine_shared.starting_the_image", "boot_command", RamImage.BootCommand));
                    f.RunUbootCmd(RamImage.BootCommand);
                    res.BootCommandSent = true;
                }
                res.Elapsed = DateTime.UtcNow - t0; Report(RamBootStage.Done, RamBootResult.NotProof);
                return res;
            }
            catch (Exception ex) { return Fail(res, stage, ex.Message, t0); }
        }

        RamBootResult Fail(RamBootResult r, RamBootStage s, string why, DateTime t0)
        {
            r.Error = why; r.FailedAt = s; r.Elapsed = DateTime.UtcNow - t0; Report(RamBootStage.Failed, why); return r;
        }
    }
}
