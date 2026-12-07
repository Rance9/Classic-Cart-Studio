// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// This PC's view of the console's USB connection, read only: SetupDiGetClassDevs over the USB enumerator (every device instance with one of
// the console's identities, present or not, and the interfaces under it), their properties (parent, the product string the device reports,
// service, bound INF, provider, class), CM_Get_DevNode_Status (started, problem code, waiting for a restart), the driver key's NetCfgInstanceId
// opened with KEY_READ (it opens, never creates), Windows' list of network adapters, GetTickCount64 (when Windows last started) and, when
// asked, one TCP connection attempt to the console's own address (port 22) that is closed at once. No elevation; nothing is changed.
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;

namespace CcsBackup.Driver
{
    public sealed class WindowsConnectionReader : IConnectionReader
    {
        public string Kind => "windows";
        public int ProbeTimeoutMs = 1500;

        public ConnSnapshot Read(bool probe)
        {
            var s = new ConnSnapshot { TakenUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), BootUtc = (DateTime.UtcNow - TimeSpan.FromMilliseconds(GetTickCount64())).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") };
            var set = SetupDiGetClassDevsW(IntPtr.Zero, "USB", IntPtr.Zero, DIGCF_ALLCLASSES);
            if (set == INVALID_HANDLE) throw new InvalidOperationException("the device list could not be read (error " + Marshal.GetLastWin32Error() + ")");
            try
            {
                for (int i = 0; i < 100000; i++)
                {
                    var data = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                    if (!SetupDiEnumDeviceInfo(set, i, ref data)) break;
                    var ids = MultiSz(set, ref data, SPDRP_HARDWAREID);
                    if (!ids.Any(h => UsbId.Matches(h, ConsoleUsb.RndisVid, ConsoleUsb.RndisPid) || UsbId.Matches(h, ConsoleUsb.FelVid, ConsoleUsb.FelPid))) continue;
                    var n = new ConnNode { InstanceId = InstanceId(set, ref data), HardwareIds = ids, ParentId = Prop(set, ref data, DevParent) ?? "", Product = (Prop(set, ref data, BusReportedDesc) ?? "").Trim(),   // hakchi writes "classic" with a line ending
                        Service = Sz(set, ref data, SPDRP_SERVICE) ?? "", InfPath = Prop(set, ref data, DriverInfPath) ?? "", Provider = Prop(set, ref data, DriverProvider) ?? "",
                        ClassGuid = (Sz(set, ref data, SPDRP_CLASSGUID) ?? "").ToUpperInvariant() };
                    if (CM_Get_DevNode_Status(out var status, out var problem, data.DevInst, 0) == CR_SUCCESS)
                    {
                        n.Present = true; n.Started = (status & DN_STARTED) != 0;
                        n.ProblemCode = (status & DN_HAS_PROBLEM) != 0 ? (int)problem : 0;
                        n.NeedsRestart = (status & DN_NEED_RESTART) != 0 || problem == CM_PROB_NEED_RESTART && (status & DN_HAS_PROBLEM) != 0;
                    }
                    n.AdapterId = NetCfgInstanceId(set, ref data);
                    s.Nodes.Add(n);
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }

            var wanted = new HashSet<string>(s.Nodes.Where(x => x.AdapterId != "").Select(x => x.AdapterId), StringComparer.OrdinalIgnoreCase);
            if (wanted.Count > 0)
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (!wanted.Contains(ni.Id)) continue;
                    var a = new ConnAdapter { Id = ni.Id, Name = ni.Name, Up = ni.OperationalStatus == OperationalStatus.Up };
                    try
                    {
                        var ip = ni.GetIPProperties();
                        a.Ipv4 = ip.UnicastAddresses.Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork).Select(u => u.Address.ToString()).ToList();
                        a.IfIndex = ip.GetIPv4Properties()?.Index ?? 0;
                    }
                    catch (NetworkInformationException) { }
                    s.Adapters.Add(a);
                }
            if (probe && s.Adapters.Any(a => a.Up && a.LinkLocal)) s.ConsoleAnswers = Answers(ConsoleUsb.ConsoleAddress, 22, ProbeTimeoutMs);
            return s;
        }

        /// <summary>one TCP connection attempt, closed at once (no data sent)</summary>
        static bool Answers(string host, int port, int timeoutMs)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    var t = c.ConnectAsync(host, port);
                    return t.Wait(timeoutMs) && c.Connected;
                }
            }
            catch { return false; }
        }

        // ------------------------------------------------------------------ helpers (queries only)
        static string InstanceId(IntPtr set, ref SP_DEVINFO_DATA data) { var sb = new StringBuilder(512); return SetupDiGetDeviceInstanceIdW(set, ref data, sb, sb.Capacity, out _) ? sb.ToString() : ""; }

        static byte[] RegProp(IntPtr set, ref SP_DEVINFO_DATA data, int prop)
        {
            var buf = new byte[2048];
            if (SetupDiGetDeviceRegistryPropertyW(set, ref data, prop, out _, buf, buf.Length, out var need)) return Trim(buf, need);
            if (need <= buf.Length || need > 65536) return null;
            buf = new byte[need];
            return SetupDiGetDeviceRegistryPropertyW(set, ref data, prop, out _, buf, buf.Length, out need) ? Trim(buf, need) : null;
        }
        static byte[] Trim(byte[] b, int n) { var r = new byte[Math.Max(0, Math.Min(n, b.Length))]; Array.Copy(b, r, r.Length); return r; }
        static List<string> MultiSz(IntPtr set, ref SP_DEVINFO_DATA data, int prop) { var b = RegProp(set, ref data, prop); return b == null ? new List<string>() : Encoding.Unicode.GetString(b).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries).ToList(); }
        static string Sz(IntPtr set, ref SP_DEVINFO_DATA data, int prop) { var b = RegProp(set, ref data, prop); return b == null ? null : Encoding.Unicode.GetString(b).TrimEnd('\0'); }

        static string Prop(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
        {
            var buf = new byte[1024];
            if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out var type, buf, buf.Length, out var need, 0))
            {
                if (need <= buf.Length || need > 65536) return null;
                buf = new byte[need];
                if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out type, buf, buf.Length, out need, 0)) return null;
            }
            return type == DEVPROP_TYPE_STRING ? Encoding.Unicode.GetString(buf, 0, Math.Min(need, buf.Length)).TrimEnd('\0') : null;
        }

        static string NetCfgInstanceId(IntPtr set, ref SP_DEVINFO_DATA data)
        {
            var h = SetupDiOpenDevRegKey(set, ref data, DICS_FLAG_GLOBAL, 0, DIREG_DRV, KEY_READ);   // the driver key; opened, never created
            if (h == INVALID_HANDLE || h == IntPtr.Zero) return "";
            using (var k = RegistryKey.FromHandle(new SafeRegistryHandle(h, true)))
                return k.GetValue("NetCfgInstanceId") is string g && Guid.TryParse(g, out var gg) ? gg.ToString("B").ToUpperInvariant() : "";
        }

        // ------------------------------------------------------------------ declarations
        [StructLayout(LayoutKind.Sequential)] struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)] struct DEVPROPKEY { public Guid fmtid; public uint pid; public DEVPROPKEY(string g, uint p) { fmtid = new Guid(g); pid = p; } }
        static readonly DEVPROPKEY DriverInfPath = new DEVPROPKEY("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 5), DriverProvider = new DEVPROPKEY("a8b865dd-2e3d-4094-ad97-e593a70c75d6", 9),
            DevParent = new DEVPROPKEY("4340a6c5-93fa-4706-972c-7b648008a5a7", 8), BusReportedDesc = new DEVPROPKEY("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4);
        const int DIGCF_ALLCLASSES = 0x4, SPDRP_HARDWAREID = 0x1, SPDRP_SERVICE = 0x4, SPDRP_CLASSGUID = 0x8, DICS_FLAG_GLOBAL = 1, DIREG_DRV = 2, KEY_READ = 0x20019;
        const uint DEVPROP_TYPE_STRING = 0x12, DN_STARTED = 0x8, DN_NEED_RESTART = 0x100, DN_HAS_PROBLEM = 0x400, CM_PROB_NEED_RESTART = 14;
        const int CR_SUCCESS = 0;
        static readonly IntPtr INVALID_HANDLE = new IntPtr(-1);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr SetupDiGetClassDevsW(IntPtr classGuid, string enumerator, IntPtr parent, int flags);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiEnumDeviceInfo(IntPtr set, int index, ref SP_DEVINFO_DATA data);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstanceIdW(IntPtr set, ref SP_DEVINFO_DATA data, StringBuilder id, int size, out int need);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr set, ref SP_DEVINFO_DATA data, int prop, out int regType, byte[] buf, int size, out int need);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDevicePropertyW(IntPtr set, ref SP_DEVINFO_DATA data, ref DEVPROPKEY key, out uint type, byte[] buf, int size, out int need, int flags);
        [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiOpenDevRegKey(IntPtr set, ref SP_DEVINFO_DATA data, int scope, int profile, int keyType, int access);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint devInst, int flags);
        [DllImport("kernel32.dll")] static extern ulong GetTickCount64();
    }
}
