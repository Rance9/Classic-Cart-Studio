// Windows 11 chrome details for the custom title bar: dark system frame, rounded corners, and Snap Layouts on our own maximize
// button (Windows shows the layout flyout when the hit test reports HTMAXBUTTON). Everything degrades silently on older Windows.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ClassicCartStudio
{
    internal static class Native
    {
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_BORDER_COLOR = 34;
        const int DWMWCP_ROUND = 2;
        public const int WM_NCCALCSIZE = 0x0083, WM_NCHITTEST = 0x0084, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2, WM_NCMOUSELEAVE = 0x02A2;
        public const int HTCLIENT = 1, HTMAXBUTTON = 9;

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        public static void ApplyDarkChrome(Window w, uint borderColorBgr)
        {
            try
            {
                var h = new WindowInteropHelper(w).Handle; if (h == IntPtr.Zero) return;
                int on = 1; DwmSetWindowAttribute(h, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
                int round = DWMWCP_ROUND; DwmSetWindowAttribute(h, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
                int color = unchecked((int)borderColorBgr); DwmSetWindowAttribute(h, DWMWA_BORDER_COLOR, ref color, sizeof(int));
            }
            catch { }
        }

        // maximize must fill the monitor's work area exactly (WindowChrome would otherwise overshoot by the resize border)
        public const int WM_GETMINMAXINFO = 0x0024;
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] public struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)] public class MONITORINFO { public int cbSize = Marshal.SizeOf(typeof(MONITORINFO)); public RECT rcMonitor, rcWork; public int dwFlags; }
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMonitor, [In, Out] MONITORINFO info);
        public static bool FillMinMax(IntPtr hwnd, IntPtr lParam, double minW, double minH)
        {
            try
            {
                var mon = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */); if (mon == IntPtr.Zero) return false;
                var mi = new MONITORINFO(); if (!GetMonitorInfo(mon, mi)) return false;
                var mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                mmi.ptMaxPosition.x = mi.rcWork.left - mi.rcMonitor.left; mmi.ptMaxPosition.y = mi.rcWork.top - mi.rcMonitor.top;
                mmi.ptMaxSize.x = mi.rcWork.right - mi.rcWork.left; mmi.ptMaxSize.y = mi.rcWork.bottom - mi.rcWork.top;
                mmi.ptMinTrackSize.x = (int)minW; mmi.ptMinTrackSize.y = (int)minH;
                Marshal.StructureToPtr(mmi, lParam, true); return true;
            }
            catch { return false; }
        }

        // how far the maximized frame extends past the monitor's work area (WindowChrome keeps the resize border outside): per side, in physical px
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        public static RECT MaximizedOvershoot(IntPtr hwnd)
        {
            var o = new RECT();
            try
            {
                RECT f; if (!GetWindowRect(hwnd, out f)) return o;   // the real window rect: WindowChrome keeps the invisible resize border outside the screen when maximized
                var mon = MonitorFromWindow(hwnd, 2); var mi = new MONITORINFO(); if (mon == IntPtr.Zero || !GetMonitorInfo(mon, mi)) return o;
                o.left = Math.Max(0, mi.rcWork.left - f.left); o.top = Math.Max(0, mi.rcWork.top - f.top); o.right = Math.Max(0, f.right - mi.rcWork.right); o.bottom = Math.Max(0, f.bottom - mi.rcWork.bottom);
            }
            catch { }
            return o;
        }

        // The window's two icons, each a frame drawn for the size Windows draws it, so nothing is resampled:
        // - the big icon is the taskbar button's picture. The taskbar scales whatever big icon a window has to its picture size, 24 px at
        //   100 % (48 px at 200 %): WPF's own big icon (SM_CXICON, 64 px at 200 %) came out reduced and rough, and the small-icon frame
        //   (32 px at 200 %) enlarged and soft. Alt+Tab draws the same icon reduced to the small size. It comes from app-taskbar.ico
        //   (embedded; tools/publish/make_icon.py), whose frames are all shaded: app.ico's own 24 px frame is the flat title-bar picture
        //   at 150 %, and gave the taskbar button at 100 % the flat picture where Setup's has the shaded one. The icon is made from that
        //   file's frame for this size (not loaded from this program's icon resource), so the frame Windows gets is the one chosen here.
        // - the small icon (SM_CXSMICON, 16 px at 100 %) is for the places Windows draws a window's picture at title-bar size: app.ico's.
        // Both files hold a frame for their size at every scale from 100 to 200 %. The sizes follow the system DPI (the main display's
        // taskbar), not the window's monitor: a window on a 100 % screen would otherwise get a 24 px picture, enlarged on a 200 % taskbar.
        const int WM_SETICON = 0x0080, SM_CXSMICON = 49, IMAGE_ICON = 1, APP_ICON_ID = 32512, TASKBAR_PICTURE = 24;
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetDpiForSystem();
        [DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("user32.dll")] static extern IntPtr LoadImage(IntPtr hinst, IntPtr name, int type, int cx, int cy, int flags);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
        [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandle(IntPtr name);
        [DllImport("user32.dll")] static extern IntPtr CreateIconFromResourceEx(byte[] bits, uint size, bool icon, uint version, int cx, int cy, uint flags);
        static IntPtr appIcon, appIconSmall;

        /// <summary>the taskbar picture from an icon file's bytes: the frame of exactly px pixels, or else the smallest larger one (the
        /// largest when none is), at its own size; IntPtr.Zero when the file holds none that can be read</summary>
        public static IntPtr IconFromFile(byte[] ico, int px)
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
                using (var s = typeof(Native).Assembly.GetManifestResourceStream("app-taskbar.ico"))
                {
                    if (s == null) return null;
                    var m = new System.IO.MemoryStream(); s.CopyTo(m); return taskbarIco = m.ToArray();
                }
            }
            catch { return null; }
        }
        public static void ApplyTaskbarIcon(Window w)
        {
            try
            {
                var h = new WindowInteropHelper(w).Handle; if (h == IntPtr.Zero) return;
                uint dpi = GetDpiForSystem(); if (dpi == 0) dpi = 96;
                int small = GetSystemMetricsForDpi(SM_CXSMICON, dpi), big = (int)((TASKBAR_PICTURE * dpi + 48) / 96); if (small <= 0) return;
                var module = GetModuleHandle(IntPtr.Zero);   // the exe's icon (ApplicationIcon = app.ico)
                var s = LoadImage(module, (IntPtr)APP_ICON_ID, IMAGE_ICON, small, small, 0); if (s == IntPtr.Zero) return;
                var b = IconFromFile(TaskbarIco(), big);
                if (b == IntPtr.Zero) b = LoadImage(module, (IntPtr)APP_ICON_ID, IMAGE_ICON, big, big, 0);
                SendMessage(h, WM_SETICON, (IntPtr)1, b != IntPtr.Zero ? b : s); SendMessage(h, WM_SETICON, (IntPtr)0, s);
                if (appIcon != IntPtr.Zero) DestroyIcon(appIcon); if (appIconSmall != IntPtr.Zero) DestroyIcon(appIconSmall);
                appIcon = b; appIconSmall = s;
            }
            catch { }
        }

        // Custom title bar without WindowChrome (it left the system caption in place on current Windows 11 builds): Windows keeps
        // its invisible resize frame on the left, right and bottom; only the caption is removed (the top of the client area is the
        // top of the window). Maximized, the top is moved down by the frame thickness so nothing is hidden above the screen.
        [StructLayout(LayoutKind.Sequential)] struct NCCALCSIZE_PARAMS { public RECT r0, r1, r2; public IntPtr pos; }
        [DllImport("user32.dll")] static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
        public const int HTCAPTION = 2, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
        public static void CalcClientWithoutCaption(IntPtr hwnd, IntPtr lParam)
        {
            var p = (NCCALCSIZE_PARAMS)Marshal.PtrToStructure(lParam, typeof(NCCALCSIZE_PARAMS)); int top = p.r0.top, left = p.r0.left;
            DefWindowProc(hwnd, WM_NCCALCSIZE, (IntPtr)1, lParam);
            p = (NCCALCSIZE_PARAMS)Marshal.PtrToStructure(lParam, typeof(NCCALCSIZE_PARAMS));
            p.r0.top = top;
            if (IsZoomed(hwnd))
            {   // maximized: exactly the monitor's work area, whatever the window overhangs
                var mi = new MONITORINFO(); var mon = MonitorFromWindow(hwnd, 2);
                if (mon != IntPtr.Zero && GetMonitorInfo(mon, mi))
                {
                    p.r0.left = Math.Max(p.r0.left, mi.rcWork.left); p.r0.top = Math.Max(top, mi.rcWork.top);
                    p.r0.right = Math.Min(p.r0.right, mi.rcWork.right); p.r0.bottom = Math.Min(p.r0.bottom, mi.rcWork.bottom);
                }
            }
            Marshal.StructureToPtr(p, lParam, false);
        }
        public static int DefaultHitTest(IntPtr hwnd, IntPtr lParam) { return DefWindowProc(hwnd, WM_NCHITTEST, IntPtr.Zero, lParam).ToInt32(); }

        public static int GetX(IntPtr lParam) { return (short)(lParam.ToInt64() & 0xFFFF); }
        public static int GetY(IntPtr lParam) { return (short)((lParam.ToInt64() >> 16) & 0xFFFF); }
    }
}
