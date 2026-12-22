// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// One look at the console's USB mode as a command of this program (no window; one JSON object on standard output), for Classic Cart Studio's
// Install on Console, which shows on its Console step whether the console connected over USB is in recovery mode, in its USB update mode
// or still running a console program (the three share one USB identity: CcsConsole.RamBoot.UsbLook). The device is opened only to read its
// endpoints and closed again; nothing is sent to it. Never while a console operation holds the console lock (its worker has the device).
//   --usb-look      {"seen": "none" | "several" | "fel" | "update" | "shell" | "other" | "busy", "why": the transport's reason or null}
using CcsConsole.RamBoot;
using CcsConsole.Usb;
using System;
using System.Linq;

namespace CcsBackup.Driver
{
    public static class UsbLookCli
    {
        public const string Flag = "--usb-look";
        public static bool Handles(string[] args) => args.Contains(Flag);

        public static int Run()
        {
            string seen, why = null;
            bool busy;
            try { busy = CcsBackup.Engine.ConsoleLock.IsBusy(); } catch (Exception) { busy = true; }
            if (busy) seen = "busy";
            else
            {
                try { seen = UsbLook.Look(new LibUsbDeviceList(), () => new LibUsbFelUsb(), out _, out why).ToString().ToLowerInvariant(); }
                catch (Exception ex) { seen = "other"; why = ex.Message; }
            }
            Console.Out.Write(Json.Write(new JObj { { "seen", seen }, { "why", why } })); Console.Out.Flush();
            return 0;
        }
    }
}
