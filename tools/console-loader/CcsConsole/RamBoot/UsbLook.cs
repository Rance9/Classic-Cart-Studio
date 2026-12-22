// Classic Cart Studio console engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// One look at the console's USB identity (1F3A:EFE8) before a console program is sent: which mode the single device shows. The boot ROM's
// recovery mode (FEL) and its USB update mode share that identity with the console link of a program already running in the console's
// memory (a Classic Cart Studio or hakchi console program's clovershell), so only the device's endpoints tell them apart. The device is
// opened only to read its endpoints and closed again; nothing is sent to it.
using CcsConsole.Usb;
using System;

namespace CcsConsole.RamBoot
{
    /// <summary>what one look found: no device; more than one; recovery mode (FEL); the USB update mode; a console program's link (a
    /// program already running in the console's memory); or a device that showed none of these (Why says what)</summary>
    public enum UsbSeen { None, Several, Fel, Update, Shell, Other }

    public static class UsbLook
    {
        /// <summary>lists the devices with the console's USB identity; with exactly one, opens it only to read which endpoints it shows, then
        /// closes it. location: its place on this PC's USB (null when Windows does not say); why: the transport's reason when it is not FEL</summary>
        public static UsbSeen Look(IUsbDeviceList devices, Func<IFelUsb> transport, out string location, out string why)
        {
            location = null; why = null;
            var l = FelDiscovery.FindFel(devices);
            if (l.Count == 0) return UsbSeen.None;
            if (l.Count > 1) return UsbSeen.Several;
            location = l[0].Location;
            var u = transport();
            try
            {
                if (u.Open(FelDiscovery.FelVid, FelDiscovery.FelPid, out why)) { why = null; return UsbSeen.Fel; }
                return u.Found == FelUsbMode.Update ? UsbSeen.Update : u.Found == FelUsbMode.Shell ? UsbSeen.Shell : UsbSeen.Other;
            }
            catch (Exception ex) { why = ex.Message; return UsbSeen.Other; }
            finally { try { u.Close(); } catch (Exception) { } }
        }
    }
}
