// Classic Cart Studio console transport worker. GPL-3.0-or-later.
// Derived from Hakchi2 CE 3.9.3 Clovershell/ClovershellConnection.cs (commit 25bfcfd; GPL-3.0): the device search by VID 0x1F3A /
// PID 0xEFE8, configuration 1 and interface 0, the endpoint check (in 0x81, out 0x01), the 64 KiB reader, the write with up to ten
// retries 100 ms apart. LibUsbDotNet 2.2.29 (LGPL-3.0), the copy Hakchi2 CE 3.9.3 embeds.
// Modified by Rance9, 2026: constructed by the console worker's RealTransports.Open (Gate G1 closed in code: never in this version) and by
// CCS Console Workbench's read session (CcsBackup RecoverySessions.OpenReal, behind CcsBackup.Gate.ConsoleSessions, for its backup image);
// reads and writes through IBulkPipe; a missing or unexpected device is an exception, never a silent retry loop.
// Changes of 2026-12-24, Copyright (C) 2026 Rance9, GPL-3.0-or-later: a transfer that reports success without moving a byte counts as a
// try that made no progress (the write loop no longer repeats it without end); a device that fails after it was opened (its
// configuration, its interface, its endpoints) is released before the error is passed on; callers reach it through GuardedPipe, which
// bounds every call from outside.
using LibUsbDotNet;
using LibUsbDotNet.Main;
using System.IO;
using System.Threading;

namespace CcsWorker.Shell
{
    internal sealed class LibUsbBulkPipe : IBulkPipe
    {
        const ushort Vid = 0x1F3A, Pid = 0xEFE8;
        UsbDevice device; UsbEndpointReader epReader; UsbEndpointWriter epWriter;

        internal LibUsbBulkPipe()
        {
            foreach (UsbRegistry reg in UsbDevice.AllDevices)
                if (reg.Vid == Vid && reg.Pid == Pid) { reg.Open(out device); break; }
            if (device == null) throw new ShellLostException(global::CcsBackup.L10n.Msg.T("workbench.lib_usb_bulk_pipe.no_clovershell_device_usb_1f3a_efe8"));
            try
            {
                var whole = device as IUsbDevice;
                if (!ReferenceEquals(whole, null)) { whole.SetConfiguration(1); whole.ClaimInterface(0); }
                int inEndp = -1, outEndp = -1;
                foreach (var config in device.Configs)
                    foreach (var iface in config.InterfaceInfoList)
                        foreach (var endp in iface.EndpointInfoList)
                            if ((endp.Descriptor.EndpointID & 0x80) != 0) inEndp = endp.Descriptor.EndpointID; else outEndp = endp.Descriptor.EndpointID;
                if (inEndp != 0x81 || outEndp != 0x01) throw new ShellLostException(global::CcsBackup.L10n.Msg.T("workbench.lib_usb_bulk_pipe.usb_device_is_not_clovershell_unexpected"));
                epReader = device.OpenEndpointReader((ReadEndpointID)inEndp, 65536);
                epWriter = device.OpenEndpointWriter((WriteEndpointID)outEndp);
            }
            catch { Dispose(); throw; }
        }

        public int Read(byte[] buffer, int offset, int count, int timeoutMs)
        {
            int l; var r = epReader.Read(buffer, offset, count, timeoutMs, out l);
            if (r == ErrorCode.Ok || r == ErrorCode.IoTimedOut) return l;
            throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.lib_usb_bulk_pipe.usb_read", "value", r));
        }

        public void Write(byte[] buffer, int offset, int count, int timeoutMs)
            => WriteAll((b, o, c, t) => { int l; var r = epWriter.Write(b, o, c, t, out l); return (r == ErrorCode.Ok, l); }, buffer, offset, count, timeoutMs);

        /// <summary>the write loop: a transfer that fails, or that succeeds without moving a byte, is a try without progress; after ten
        /// more such tries (100 ms apart) the write fails, so it always ends</summary>
        internal static void WriteAll(System.Func<byte[], int, int, int, (bool ok, int moved)> transfer, byte[] buffer, int offset, int count, int timeoutMs)
        {
            int repeats = 0;
            while (count > 0)
            {
                var (ok, l) = transfer(buffer, offset, count, timeoutMs);
                if (l < 0 || l > count) l = 0;
                offset += l; count -= l;
                if (!ok || l == 0) { if (++repeats > 10) break; Thread.Sleep(100); }
            }
            if (count > 0) throw new IOException(global::CcsBackup.L10n.Msg.T("workbench.lib_usb_bulk_pipe.usb_write_error"));
        }

        public void Dispose()
        {
            try { epReader?.Dispose(); } catch { }
            epReader = null;
            try { epWriter?.Dispose(); } catch { }
            epWriter = null;
            if (device != null)
            {
                var whole = device as IUsbDevice;
                try { if (!ReferenceEquals(whole, null)) whole.ReleaseInterface(0); } catch { }
                try { device.Close(); } catch { }
                device = null;
            }
        }
    }
}
