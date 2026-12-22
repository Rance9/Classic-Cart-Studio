// Classic Cart Studio console engine: the USB transport of the FEL loader (CcsConsole.Usb.IFelUsb over LibUsbDotNet).
// Derived in part from FelLib by Team Shinkansen (https://github.com/TeamShinkansen/FelLib), commit
// e28ddfed0e2dea29279fb37fa379329329fa6cca, file FelLib/Fel.cs: the USB-device opening, configuration, interface claiming and
// endpoint selection of Fel.Open, and the endpoint reads and writes of its Close, WriteToUSB and ReadFromUSB.
// Pinned source: https://github.com/TeamShinkansen/FelLib/blob/e28ddfed0e2dea29279fb37fa379329329fa6cca/FelLib/Fel.cs
// The USB update mode's endpoints (IN 0x81, OUT 0x02) follow FelLib commit 3f118ca2881537215f0bd9a011aa8b1c0a0eeea7, file
// FelLib/Fel.cs, Fel.OpenBurn: https://github.com/TeamShinkansen/FelLib/blob/3f118ca2881537215f0bd9a011aa8b1c0a0eeea7/FelLib/Fel.cs
// Those portions are licensed under the GNU General Public License version 3, the LICENSE of that repository at those commits (the file
// itself carries no copyright notice); Classic Cart Studio does not change their terms.
// Changes for Classic Cart Studio, Copyright (C) 2026 Rance9, GPL-3.0-or-later (provenance and change notice added 2026-11-22):
//   - the device opening and endpoint check implement IFelUsb, so the FEL protocol (FelLib/Fel.cs here) can also run against a
//     simulated device;
//   - Open takes the device's VID and PID and, when it fails (no device, unexpected endpoints, a USB error), closes the device and
//     returns the reason in plain words; the debug output and the endpoints' maximum packet sizes are not kept;
//   - the board check (VerifyDevice, board 0x00166700) is not part of opening the device: FelLib/Fel.cs here does it after Open;
//   - Close also releases interface 0 of a whole USB device;
//   - Write and Read are single transfers with the caller's timeout (the loop over a whole buffer stays in FelLib/Fel.cs here);
//   - LibUsbDeviceList (the devices LibUsbDotNet can see) is this project's own.
// Changes of 2026-12-20, Copyright (C) 2026 Rance9, GPL-3.0-or-later:
//   - Open recognizes the USB update mode's endpoints (IN 0x81, OUT 0x02; FelLib 3f118ca2's OpenBurn) and refuses them with their own
//     reason instead of "unexpected endpoints"; Found says which mode the device showed;
//   - OpenUpdate opens the device only in that mode (upstream's Open with isFel false), for FelLib/UsbUpdate.cs here; it never sends
//     anything by itself;
//   - Location (and LibUsbDeviceList's entries) carry the device's place on this PC's USB as Windows' device properties name it
//     (LocationPaths and LocationInformation), or null when Windows does not say.
// Changes of 2026-12-21, Copyright (C) 2026 Rance9, GPL-3.0-or-later:
//   - Open recognizes the console link of a program already running in the console's memory (IN 0x81, OUT 0x01: the clovershell link
//     of a Classic Cart Studio or hakchi console program) and refuses it with its own reason; Found says Shell. Nothing is sent to it.
// LibUsbDotNet 2.2.29 (LGPL-3.0) is the same transport Hakchi2 CE uses; on Windows it reaches the console through the
// WinUSB driver already installed for the FEL device (libwdi "Nintendo Classic", USB\VID_1F3A&PID_EFE8).
using LibUsbDotNet;
using LibUsbDotNet.Main;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CcsConsole.Usb
{
    public sealed class LibUsbFelUsb : IFelUsb
    {
        UsbDevice device;
        UsbEndpointReader epReader;
        UsbEndpointWriter epWriter;
        public const int FelIn = 0x82, FelOut = 0x01, UpdateIn = 0x81, UpdateOut = 0x02, ShellIn = 0x81, ShellOut = 0x01;

        public FelUsbMode Found { get; private set; }
        public string Location { get; private set; }

        public bool Open(ushort vid, ushort pid, out string why) => OpenAs(vid, pid, FelUsbMode.Fel, out why);
        public bool OpenUpdate(ushort vid, ushort pid, out string why) => OpenAs(vid, pid, FelUsbMode.Update, out why);

        bool OpenAs(ushort vid, ushort pid, FelUsbMode want, out string why)
        {
            Close(); Found = FelUsbMode.None; Location = null;
            try
            {
                device = UsbDevice.OpenUsbDevice(new UsbDeviceFinder(vid, pid));
                if (device == null) { why = string.Format(global::CcsConsole.L10n.Msg.T("workbench.lib_usb_fel_usb.no_usb_device_0_x4_1", "open_brace", "{", "close_brace", "}"), vid, pid); return false; }
                Location = LocationOf(device.UsbRegistryInfo);
                var whole = device as IUsbDevice;   // libusb-win32 / libusb: select the configuration and claim the interface; WinUSB: already an interface
                if (!ReferenceEquals(whole, null)) { whole.SetConfiguration(1); whole.ClaimInterface(0); }
                int inEndp = -1, outEndp = -1;
                foreach (var config in device.Configs)
                    foreach (var iface in config.InterfaceInfoList)
                        foreach (var endp in iface.EndpointInfoList)
                            if ((endp.Descriptor.EndpointID & 0x80) != 0) inEndp = endp.Descriptor.EndpointID; else outEndp = endp.Descriptor.EndpointID;
                Found = ModeOf(inEndp, outEndp);
                if (Found != want)
                {
                    why = Found == FelUsbMode.Shell ? global::CcsConsole.L10n.Msg.T("workbench.updatemode.transport_shell_endpoints")
                        : Found == FelUsbMode.Update ? global::CcsConsole.L10n.Msg.T("workbench.updatemode.transport_update_endpoints")
                        : Found == FelUsbMode.Fel ? global::CcsConsole.L10n.Msg.T("workbench.updatemode.transport_fel_not_update")
                        : string.Format(global::CcsConsole.L10n.Msg.T("workbench.lib_usb_fel_usb.unexpected_endpoints_in_0x_0_x2", "open_brace", "{", "close_brace", "}"), inEndp, outEndp);
                    Close(); return false;
                }
                epReader = device.OpenEndpointReader((ReadEndpointID)inEndp, 65536);
                epWriter = device.OpenEndpointWriter((WriteEndpointID)outEndp);
                why = null; return true;
            }
            catch (Exception ex) { why = global::CcsConsole.L10n.Msg.T("workbench.lib_usb_fel_usb.usb_error", "error", ex.Message); Close(); return false; }
        }

        /// <summary>the mode a pair of endpoints shows: FEL, the USB update mode, a console program's link, or none of them</summary>
        public static FelUsbMode ModeOf(int inEndp, int outEndp) => inEndp == FelIn && outEndp == FelOut ? FelUsbMode.Fel
            : inEndp == UpdateIn && outEndp == UpdateOut ? FelUsbMode.Update : inEndp == ShellIn && outEndp == ShellOut ? FelUsbMode.Shell : FelUsbMode.None;

        /// <summary>the device's place on this PC's USB as Windows' device properties name it (SPDRP LocationPaths, then LocationInformation),
        /// or null when Windows gives neither; reads properties already listed, opens nothing</summary>
        internal static string LocationOf(UsbRegistry r)
        {
            try
            {
                var p = r?.DeviceProperties; if (p == null) return null;
                string Text(string k) => p.TryGetValue(k, out var v) ? (v is string[] a ? string.Join(";", a.Where(x => !string.IsNullOrWhiteSpace(x))) : (v as string)?.Trim()) : null;
                var parts = new[] { Text("LocationPaths"), Text("LocationInformation") }.Where(x => !string.IsNullOrEmpty(x)).ToList();
                return parts.Count == 0 ? null : string.Join(" | ", parts);
            }
            catch (Exception) { return null; }
        }

        public void Close()
        {
            epReader?.Dispose(); epReader = null;
            epWriter?.Dispose(); epWriter = null;
            if (device != null)
            {
                var whole = device as IUsbDevice;
                try { if (!ReferenceEquals(whole, null)) whole.ReleaseInterface(0); } catch { }
                device.Close(); device = null;
            }
        }

        public int Write(byte[] buffer, int offset, int count, int timeoutMs)
        {
            int l; epWriter.Write(buffer, offset, count, timeoutMs, out l); return l;
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            int l; var r = epReader.Read(buffer, offset, count, timeoutMs, out l);
            if (r != ErrorCode.Ok) throw new Exception(global::CcsConsole.L10n.Msg.T("workbench.lib_usb_fel_usb.usb_read_error", "value", r));
            return l;
        }

        public void Dispose() { Close(); }
    }

    /// <summary>the devices LibUsbDotNet can see through installed USB drivers (WinUSB, libusb-win32, libusbK)</summary>
    public sealed class LibUsbDeviceList : IUsbDeviceList
    {
        public IEnumerable<UsbDeviceEntry> Devices()
        {
            var list = new List<UsbDeviceEntry>();
            foreach (UsbRegistry r in UsbDevice.AllDevices)
                list.Add(new UsbDeviceEntry { Vid = (ushort)r.Vid, Pid = (ushort)r.Pid, Name = r.FullName, Path = r.SymbolicName, Location = LibUsbFelUsb.LocationOf(r) });
            return list;
        }
    }
}
