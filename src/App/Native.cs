using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TriView.App
{
    /// <summary>The few things that need Windows itself.</summary>
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int Size; public RECT Monitor, Work; public uint Flags; }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int what, ref int value, int size);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int process);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("shell32.dll")] static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string id);
        [DllImport("shell32.dll")] static extern void SHChangeNotify(int id, uint flags, IntPtr a, IntPtr b);
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);

        /// <summary>Lets a window cover its whole screen, task bar included.</summary>
        public static void CoverScreen(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).Handle; var i = new MONITORINFO { Size = Marshal.SizeOf(typeof(MONITORINFO)) }; if (h == IntPtr.Zero || !GetMonitorInfo(MonitorFromWindow(h, 2), ref i)) return;
            SetWindowPos(h, IntPtr.Zero, i.Monitor.L, i.Monitor.T, i.Monitor.R - i.Monitor.L, i.Monitor.B - i.Monitor.T, 0x0020 | 0x0040);       // frame changed, show
        }

        /// <summary>Moves a window to the screen of another one, before it is shown.</summary>
        public static void SameScreen(Window w, Window other)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle(), o = new WindowInteropHelper(other).Handle; var i = new MONITORINFO { Size = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (o != IntPtr.Zero && GetMonitorInfo(MonitorFromWindow(o, 2), ref i)) SetWindowPos(h, IntPtr.Zero, i.Monitor.L, i.Monitor.T, i.Monitor.R - i.Monitor.L, i.Monitor.B - i.Monitor.T, 0x0004 | 0x0010);
        }

        /// <summary>Gives the title bar the dark or the light colours of Windows.</summary>
        public static void DarkTitle(Window w, bool dark)
        {
            IntPtr h = new WindowInteropHelper(w).Handle; if (h == IntPtr.Zero) return; int v = dark ? 1 : 0;
            // This setting had another number before version 2004 of Windows 10.
            if (DwmSetWindowAttribute(h, 20, ref v, 4) != 0) DwmSetWindowAttribute(h, 19, ref v, 4);
            // Windows 11 can paint the bar in the green of the tab strip; older versions ignore this.
            int green = Colour("Strip"), words = Colour("StripText"); DwmSetWindowAttribute(h, 35, ref green, 4); DwmSetWindowAttribute(h, 36, ref words, 4);
            // Windows paints the bar again only when the window seems to gain or lose the focus.
            if (w.IsVisible) { bool on = w.IsActive; SendMessage(h, 0x86, (IntPtr)(on ? 0 : 1), IntPtr.Zero); SendMessage(h, 0x86, (IntPtr)(on ? 1 : 0), IntPtr.Zero); }
        }

        static int Colour(string name) { System.Windows.Media.Color c = ((System.Windows.Media.SolidColorBrush)Look.Brush(name)).Color; return c.R | c.G << 8 | c.B << 16; }

        public static void ToFront(Window w) { IntPtr h = new WindowInteropHelper(w).Handle; if (h != IntPtr.Zero) SetForegroundWindow(h); }

        /// <summary>Gives the program a group of its own in the task bar.</summary>
        public static void NameProcess(string id) { try { SetCurrentProcessExplicitAppUserModelID(id); } catch (EntryPointNotFoundException) { } }

        /// <summary>Tells the Explorer that file types changed.</summary>
        public static void TellExplorer() { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); }

        /// <summary>Keeps the screen on during a presentation.</summary>
        public static void KeepAwake(bool on) { SetThreadExecutionState(on ? 0x80000003u : 0x80000000u); }
    }
}
