// Classic Cart Studio console backup and restore window. Copyright (C) 2026 Rance9. GPL-3.0-or-later.
// The window's taskbar and Alt-Tab icon, as Classic Cart Studio's main window sets it (tools/desktop/ClassicCartStudio/Native.cs,
// ApplyTaskbarIcon): the running executable's own icon (ApplicationIcon = workbench.ico), given to Windows as two frames of the icon file,
// each at the size Windows draws it. The big icon is the taskbar button's picture, which the taskbar scales to 24 px at 100 % (48 px at
// 200 %) whatever it is given, and which Alt+Tab reduces to the small size; the small icon is the title-bar size. Both sizes follow the
// system DPI. Without this, WPF hands Windows the one frame a BitmapImage keeps of the icon (its smallest), which the taskbar draws tiny on
// a high-DPI screen. The Workbench's executables carry workbench.ico (the wrench); Classic Cart Studio's carries app.ico (the cartridge).
// The big icon comes from workbench-taskbar.ico (embedded in this library; tools/publish/make_icon.py), whose frames are all shaded:
// workbench.ico's own 24 px frame is the flat title-bar picture at 150 %, and gave the taskbar button at 100 % the flat picture. The icon
// is made from that file's frame for this size (not loaded from the executable's icon resource), so the frame Windows gets is the one
// chosen here.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CcsBackup.Ui
{
    static class WindowIcon
    {
        const int WM_SETICON = 0x0080, SM_CXSMICON = 49, IMAGE_ICON = 1, APP_ICON_ID = 32512, HOST_ICON_ID = 1, TASKBAR_PICTURE = 24;
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")] static extern IntPtr LoadImage(IntPtr hinst, IntPtr name, int type, int cx, int cy, int flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(IntPtr name);
        [DllImport("user32.dll")] static extern IntPtr CreateIconFromResourceEx(byte[] bits, uint size, bool icon, uint version, int cx, int cy, uint flags);
        static IntPtr icon, iconSmall;

        /// <summary>the taskbar picture from an icon file's bytes: the frame of exactly px pixels, or else the smallest larger one (the
        /// largest when none is), at its own size; IntPtr.Zero when the file holds none that can be read</summary>
        internal static IntPtr IconFromFile(byte[] ico, int px)
        {
            try
            {
                if (ico == null || ico.Length < 6 || BitConverter.ToUInt16(ico, 0) != 0 || BitConverter.ToUInt16(ico, 2) != 1) return IntPtr.Zero;
                int n = BitConverter.ToUInt16(ico, 4), pick = -1, pickW = 0, top = -1, topW = 0;
                for (int i = 0; i < n && 6 + 16 * i + 16 <= ico.Length; i++)
                {
                    int w = ico[6 + 16 * i]; if (w == 0) w = 256;
                    if (w > topW) { top = i; topW = w; }
                    if (w >= px && (pick < 0 || w < pickW)) { pick = i; pickW = w; }
                }
                if (pick < 0) { pick = top; pickW = topW; }
                if (pick < 0) return IntPtr.Zero;
                int size = BitConverter.ToInt32(ico, 6 + 16 * pick + 8), off = BitConverter.ToInt32(ico, 6 + 16 * pick + 12);
                if (size <= 0 || off < 0 || off + size > ico.Length) return IntPtr.Zero;
                var bits = new byte[size]; Buffer.BlockCopy(ico, off, bits, 0, size);
                return CreateIconFromResourceEx(bits, (uint)size, true, 0x00030000, pickW, pickW, 0);
            }
            catch { return IntPtr.Zero; }
        }

        static byte[] taskbarIco;
        static byte[] TaskbarIco()
        {
            if (taskbarIco != null) return taskbarIco;
            try
            {
                using (var s = typeof(WindowIcon).Assembly.GetManifestResourceStream("workbench-taskbar.ico"))
                {
                    if (s == null) return null;
                    var m = new System.IO.MemoryStream(); s.CopyTo(m); return taskbarIco = m.ToArray();
                }
            }
            catch { return null; }
        }

        // the executable's icon (workbench.ico): a .NET executable keeps it as resource 32512; the single-file CCS-Console-Workbench.exe (the
        // native host, native-host/build_host.sh) keeps the same workbench.ico as resource 1. Without the second, that window fell back to
        // WPF's smallest frame, drawn tiny on a high-DPI taskbar.
        static IntPtr Frame(IntPtr mod, int size)
        {
            var i = LoadImage(mod, (IntPtr)APP_ICON_ID, IMAGE_ICON, size, size, 0);
            return i != IntPtr.Zero ? i : LoadImage(mod, (IntPtr)HOST_ICON_ID, IMAGE_ICON, size, size, 0);
        }

        public static void Apply(Window w)
        {
            try
            {
                var h = new WindowInteropHelper(w).Handle; if (h == IntPtr.Zero) return;
                uint dpi = GetDpiForSystem(); if (dpi == 0) dpi = 96;
                int small = GetSystemMetricsForDpi(SM_CXSMICON, dpi), big = (int)((TASKBAR_PICTURE * dpi + 48) / 96); if (small <= 0) return;
                var mod = GetModuleHandle(IntPtr.Zero);
                var s = Frame(mod, small); if (s == IntPtr.Zero) return;
                var b = IconFromFile(TaskbarIco(), big);
                if (b == IntPtr.Zero) b = Frame(mod, big);
                SendMessage(h, WM_SETICON, (IntPtr)1, b != IntPtr.Zero ? b : s); SendMessage(h, WM_SETICON, (IntPtr)0, s);
                if (icon != IntPtr.Zero) DestroyIcon(icon); if (iconSmall != IntPtr.Zero) DestroyIcon(iconSmall);
                icon = b; iconSmall = s;
            }
            catch { }
        }
    }
}
