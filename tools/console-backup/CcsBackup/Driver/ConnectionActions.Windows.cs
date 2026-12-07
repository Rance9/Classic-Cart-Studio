// Classic Cart Studio console backup and restore engine. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The real system functions of the connection repair (ConnectionActions.cs), used only inside the administrator step and only through Open,
// right after the DriverChanges boundary check (Gate.cs, open in this version):
//   BindCompatible     SetupDiOpenDeviceInfo on the one instance, SetupDiBuildDriverInfoList(SPDIT_COMPATDRIVER) (the drivers Windows itself
//                      lists for that device), the chosen one selected and installed on that instance with newdev DiInstallDevice (flags 0)
//   ChangeState        DIF_PROPERTYCHANGE with DICS_ENABLE or DICS_PROPCHANGE on that instance (global scope); Windows' own "needs restart"
//                      flags are returned, never acted on
//   AutomaticAddress   netsh interface ipv4 set address <index> source=dhcp on that one adapter (no window; nothing else is changed)
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace CcsBackup.Driver
{
    public sealed class WindowsConnectionApi : ISystemConnectionApi
    {
        WindowsConnectionApi() { }
        internal static ISystemConnectionApi Open()
        {
            if (!Gate.DriverChanges) throw new GateClosedException(Gate.DriverText, "the connection repair");
            return new WindowsConnectionApi();
        }

        public bool Elevated { get { using (var id = System.Security.Principal.WindowsIdentity.GetCurrent()) return new System.Security.Principal.WindowsPrincipal(id).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator); } }
        public string NotNative => WindowsSystemDriverApi.NativeProblem();

        public ConnNode Node(string instanceId) => new WindowsConnectionReader().Read(false).Nodes.FirstOrDefault(n => PinnedDriver.Eq(n.InstanceId, instanceId));
        public int AdapterIndex(string instanceId)
        {
            var s = new WindowsConnectionReader().Read(false); var n = s.Nodes.FirstOrDefault(x => PinnedDriver.Eq(x.InstanceId, instanceId));
            return (s.AdapterOf(n) ?? (n == null ? null : s.ChildrenOf(n).Select(s.AdapterOf).FirstOrDefault(a => a != null)))?.IfIndex ?? 0;
        }

        public SystemResult BindCompatible(string instanceId, Func<CompatibleDriver, bool> choose, out CompatibleDriver chosen)
        {
            chosen = null;
            var set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == INVALID) return SystemResult.Failed(Marshal.GetLastWin32Error());
            try
            {
                var dev = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                if (!SetupDiOpenDeviceInfoW(set, instanceId, IntPtr.Zero, 0, ref dev)) return SystemResult.Failed(Marshal.GetLastWin32Error());
                if (!SetupDiBuildDriverInfoList(set, ref dev, SPDIT_COMPATDRIVER)) return SystemResult.Failed(Marshal.GetLastWin32Error());
                try
                {
                    int best = -1, bestPref = -1; CompatibleDriver bestDriver = null;
                    for (int i = 0; i < 1000; i++)
                    {
                        var drv = new SP_DRVINFO_DATA_V2 { cbSize = Marshal.SizeOf(typeof(SP_DRVINFO_DATA_V2)) };
                        if (!SetupDiEnumDriverInfoW(set, ref dev, SPDIT_COMPATDRIVER, i, ref drv)) break;
                        var c = new CompatibleDriver { Description = drv.Description ?? "", Provider = drv.ProviderName ?? "", InfName = InfName(set, ref dev, ref drv) };
                        if (!choose(c)) continue;
                        var pref = ConnectionActionHost.Preference(c);
                        if (pref > bestPref) { best = i; bestPref = pref; bestDriver = c; }
                    }
                    if (best < 0) return SystemResult.Failed(ConnectionExit.NoMicrosoftDriver);
                    var sel = new SP_DRVINFO_DATA_V2 { cbSize = Marshal.SizeOf(typeof(SP_DRVINFO_DATA_V2)) };
                    if (!SetupDiEnumDriverInfoW(set, ref dev, SPDIT_COMPATDRIVER, best, ref sel)) return SystemResult.Failed(Marshal.GetLastWin32Error());
                    chosen = bestDriver;
                    if (!SetupDiSetSelectedDriverW(set, ref dev, ref sel)) return SystemResult.Failed(Marshal.GetLastWin32Error());
                    if (!DiInstallDevice(IntPtr.Zero, set, ref dev, ref sel, 0, out var reboot)) return SystemResult.Failed(Marshal.GetLastWin32Error());
                    return SystemResult.Done(reboot);
                }
                finally { SetupDiDestroyDriverInfoList(set, ref dev, SPDIT_COMPATDRIVER); }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        static string InfName(IntPtr set, ref SP_DEVINFO_DATA dev, ref SP_DRVINFO_DATA_V2 drv)
        {
            // SP_DRVINFO_DETAIL_DATA_W: cbSize is the fixed part (1584 bytes for a 64-bit program, which is the only kind that changes drivers here)
            const int fixedSize = 1584, infOffset = 544, infChars = 260;
            var buf = Marshal.AllocHGlobal(16384);
            try
            {
                Marshal.WriteInt32(buf, fixedSize);
                if (!SetupDiGetDriverInfoDetailW(set, ref dev, ref drv, buf, 16384, out _)) return "";
                var path = Marshal.PtrToStringUni(buf + infOffset, infChars) ?? "";
                var z = path.IndexOf('\0'); if (z >= 0) path = path.Substring(0, z);
                return System.IO.Path.GetFileName(path);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        public SystemResult ChangeState(string instanceId, StateChange change)
        {
            var set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == INVALID) return SystemResult.Failed(Marshal.GetLastWin32Error());
            try
            {
                var dev = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
                if (!SetupDiOpenDeviceInfoW(set, instanceId, IntPtr.Zero, 0, ref dev)) return SystemResult.Failed(Marshal.GetLastWin32Error());
                var p = new SP_PROPCHANGE_PARAMS { Header = new SP_CLASSINSTALL_HEADER { cbSize = Marshal.SizeOf(typeof(SP_CLASSINSTALL_HEADER)), InstallFunction = DIF_PROPERTYCHANGE },
                    StateChange = (int)change, Scope = DICS_FLAG_GLOBAL, HwProfile = 0 };
                if (!SetupDiSetClassInstallParamsW(set, ref dev, ref p, Marshal.SizeOf(typeof(SP_PROPCHANGE_PARAMS)))) return SystemResult.Failed(Marshal.GetLastWin32Error());
                if (!SetupDiCallClassInstaller(DIF_PROPERTYCHANGE, set, ref dev)) return SystemResult.Failed(Marshal.GetLastWin32Error());
                var ip = new SP_DEVINSTALL_PARAMS_W { cbSize = Marshal.SizeOf(typeof(SP_DEVINSTALL_PARAMS_W)) };
                bool restart = SetupDiGetDeviceInstallParamsW(set, ref dev, ref ip) && (ip.Flags & (DI_NEEDREBOOT | DI_NEEDRESTART)) != 0;
                return SystemResult.Done(restart);
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        public SystemResult AutomaticAddress(int ifIndex)
        {
            if (ifIndex <= 0) return SystemResult.Failed(ConnectionExit.BadRequest);
            var netsh = System.IO.Path.Combine(Environment.SystemDirectory, "netsh.exe");
            var psi = new ProcessStartInfo(netsh, "interface ipv4 set address name=" + ifIndex.ToString(System.Globalization.CultureInfo.InvariantCulture) + " source=dhcp")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var p = Process.Start(psi))
            {
                p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
                if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } return SystemResult.Failed(ConnectionExit.Unexpected); }
                return p.ExitCode == 0 ? SystemResult.Done(false) : SystemResult.Failed(p.ExitCode);
            }
        }

        // ------------------------------------------------------------------ declarations
        [StructLayout(LayoutKind.Sequential)] struct SP_DEVINFO_DATA { public int cbSize; public Guid ClassGuid; public uint DevInst; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SP_DRVINFO_DATA_V2
        {
            public int cbSize; public uint DriverType; public UIntPtr Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string MfgName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string ProviderName;
            public long DriverDate; public ulong DriverVersion;
        }
        [StructLayout(LayoutKind.Sequential)] struct SP_CLASSINSTALL_HEADER { public int cbSize; public int InstallFunction; }
        [StructLayout(LayoutKind.Sequential)] struct SP_PROPCHANGE_PARAMS { public SP_CLASSINSTALL_HEADER Header; public int StateChange; public int Scope; public int HwProfile; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SP_DEVINSTALL_PARAMS_W
        {
            public int cbSize; public int Flags; public int FlagsEx; public IntPtr hwndParent; public IntPtr InstallMsgHandler; public IntPtr InstallMsgHandlerContext; public IntPtr FileQueue;
            public UIntPtr ClassInstallReserved; public int Reserved; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DriverPath;
        }
        const int SPDIT_COMPATDRIVER = 2, DIF_PROPERTYCHANGE = 0x12, DICS_FLAG_GLOBAL = 1, DI_NEEDRESTART = 0x80, DI_NEEDREBOOT = 0x100;
        static readonly IntPtr INVALID = new IntPtr(-1);

        [DllImport("setupapi.dll", SetLastError = true)] static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwnd);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string instanceId, IntPtr hwnd, int flags, ref SP_DEVINFO_DATA data);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiBuildDriverInfoList(IntPtr set, ref SP_DEVINFO_DATA data, int type);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiDestroyDriverInfoList(IntPtr set, ref SP_DEVINFO_DATA data, int type);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiEnumDriverInfoW(IntPtr set, ref SP_DEVINFO_DATA data, int type, int index, ref SP_DRVINFO_DATA_V2 drv);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDriverInfoDetailW(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DRVINFO_DATA_V2 drv, IntPtr detail, int size, out int need);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetSelectedDriverW(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DRVINFO_DATA_V2 drv);
        [DllImport("newdev.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool DiInstallDevice(IntPtr hwnd, IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DRVINFO_DATA_V2 drv, int flags, [MarshalAs(UnmanagedType.Bool)] out bool needReboot);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiSetClassInstallParamsW(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_PROPCHANGE_PARAMS p, int size);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiCallClassInstaller(int function, IntPtr set, ref SP_DEVINFO_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool SetupDiGetDeviceInstallParamsW(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DEVINSTALL_PARAMS_W p);
    }
}
