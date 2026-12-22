// Classic Cart Studio console engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
using System;
using System.Collections.Generic;

namespace CcsConsole.Usb
{
    /// <summary>which mode a device with the console's boot ROM USB identity (USB 1F3A:EFE8) showed when it was opened: recovery mode
    /// (FEL: IN endpoint 0x82, OUT endpoint 0x01), the USB update mode (IN 0x81, OUT 0x02), the console link of a program already running
    /// in the console's memory (Shell: IN 0x81, OUT 0x01, the clovershell link of a Classic Cart Studio or hakchi console program, which
    /// uses the same USB identity), or none of them (no device, other endpoints, a USB error)</summary>
    public enum FelUsbMode { None, Fel, Update, Shell }

    /// <summary>The bulk transport the FEL protocol runs on (one claimed device, IN endpoint 0x82, OUT endpoint 0x01).</summary>
    public interface IFelUsb : IDisposable
    {
        /// <summary>opens the device with this VID/PID and checks it has exactly the FEL endpoints; why explains a refusal (Found says whether
        /// the device showed the USB update mode's endpoints instead)</summary>
        bool Open(ushort vid, ushort pid, out string why);
        /// <summary>opens the device with this VID/PID only when it shows exactly the USB update mode's endpoints (IN 0x81, OUT 0x02), the
        /// only mode the update mode's questions (FelLib.UsbUpdate) are sent in; why explains a refusal</summary>
        bool OpenUpdate(ushort vid, ushort pid, out string why);
        /// <summary>what the last Open or OpenUpdate found (kept after Close)</summary>
        FelUsbMode Found { get; }
        /// <summary>the place on this PC's USB of the device the last Open or OpenUpdate opened (its port, as Windows names it), or null when
        /// Windows does not say (kept after Close)</summary>
        string Location { get; }
        void Close();
        /// <summary>returns the number of bytes written (0 = nothing could be written)</summary>
        int Write(byte[] buffer, int offset, int count, int timeoutMs);
        /// <summary>returns the number of bytes read; throws on a transport error</summary>
        int Read(byte[] buffer, int offset, int count, int timeoutMs);
    }

    /// <summary>a USB device as Windows lists it (no device is opened to list it)</summary>
    public sealed class UsbDeviceEntry
    {
        public ushort Vid, Pid;
        public string Name, Path;
        /// <summary>its place on this PC's USB (its port, as Windows names it), or null when Windows does not say</summary>
        public string Location;
        public override string ToString() => string.Format("{0:X4}:{1:X4} {2}", Vid, Pid, Name);
    }

    public interface IUsbDeviceList { IEnumerable<UsbDeviceEntry> Devices(); }
}
