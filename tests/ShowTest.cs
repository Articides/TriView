using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TriView.App;

namespace TriView.Tests
{
    static partial class Tool
    {
        static int wrong; static readonly List<string> said = new List<string>();
        static void Check(string what, bool ok) { if (ok) return; wrong++; Console.WriteLine("  WRONG: " + what); }

        /// <summary>Starts the program's window outside of the screen, with settings of its own.</summary>
        static MainWindow StartWindow(string folder)
        {
            folder = Path.Combine(Path.GetTempPath(), folder); if (Directory.Exists(folder)) foreach (string f in Directory.GetFiles(folder)) File.Delete(f); Settings.Folder = folder; SystemFonts.Start(); Settings.Recent.Clear(); Dialogs.Answer = delegate(string t, string m, string[] c) { said.Add(t + " / " + m.Replace("\n", " ")); return c.Length - 1; }; var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += delegate(object o, DispatcherUnhandledExceptionEventArgs e) { Console.WriteLine("  FAILED " + e.Exception); wrong++; e.Handled = true; }; Look.Start(app.Resources); var w = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, Width = 1200, Height = 780, ShowActivated = false, ShowInTaskbar = false }; app.MainWindow = w; w.Show(); return w;
        }

        static DocumentPane OpenAndWait(MainWindow w, string file) { w.Open(file); DocumentPane p = w.Active; Check(Path.GetFileName(file) + " opens", Wait(delegate { return p.State == PaneState.Failed || p.View != null && p.View.IsSharp; }, 20000) && p.State == PaneState.Ready); return p; }

        /// <summary>Runs through a slideshow: show outprefix file</summary>
        static int Show(string prefix, string file)
        {
            MainWindow w = StartWindow("triview_show"); DocumentPane p = OpenAndWait(w, file); if (p.View == null) return 1; int n = p.Doc.Sizes.Length, first = Array.IndexOf(p.Doc.Hidden, false), last = Array.LastIndexOf(p.Doc.Hidden, false), shown = 0; foreach (bool h in p.Doc.Hidden) if (!h) shown++;
            var s = new Slideshow(w, p, false) { Left = -5000, Top = 0, Width = 1024, Height = 576, ShowActivated = false, ShowInTaskbar = false }; s.Show(); Check("first slide appears", Wait(delegate { return s.IsSharp; }, 10000)); s.Press(Key.Home); Check("Home", s.Page == first); int seen = 1; long slowest = 0; Snap(s, prefix + "_1.png");
            while (true) { var t = Stopwatch.StartNew(); s.Next(); if (s.IsOver) break; Check("slide " + (s.Page + 1) + " appears", Wait(delegate { return s.IsSharp; }, 10000)); slowest = Math.Max(slowest, t.ElapsedMilliseconds); Check("hidden slide " + (s.Page + 1) + " is left out", !p.Doc.Hidden[s.Page]); if (++seen <= 6) Snap(s, prefix + "_" + seen + ".png"); if (seen > n) break; }
            Check("every slide once: " + seen + " of " + shown, seen == shown); Wait(delegate { return false; }, 100); Snap(s, prefix + "_end.png"); s.Previous(); Check("back from the end", !s.IsOver && s.Page == last); Console.WriteLine(Path.GetFileName(file) + ": " + seen + " slides shown, slowest change " + slowest + " ms");
            s.Press(Key.Home); s.Press(Key.B); int at = s.Page; Wait(delegate { return false; }, 60); Snap(s, prefix + "_black.png"); s.Press(Key.Right); Check("key takes the black cover away and stays", s.Page == at); if (shown > 2) { s.Press(Key.D3); s.Press(Key.Enter); Check("3 and Enter", s.Page == 2); s.Press(Key.Left); Check("left", s.Page < 2); s.Press(Key.End); Check("End", s.Page == last); }
            Check("unknown key", !s.Press(Key.Q)); bool closed = false; s.Closed += delegate { closed = true; }; s.Press(Key.Escape); Check("Esc closes", closed); w.Close(); Console.WriteLine(wrong == 0 ? "slideshow: all fine" : "slideshow: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }

        [StructLayout(LayoutKind.Sequential)] struct Box4 { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box4 r);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

        static string Place(Window w) { Box4 r; GetWindowRect(new System.Windows.Interop.WindowInteropHelper(w).Handle, out r); return r.L + "," + r.T + " " + (r.R - r.L) + "x" + (r.B - r.T); }

        /// <summary>Slideshow and full screen in their real size. Run it on a desktop of its own: cover file</summary>
        static int Cover(string file)
        {
            MainWindow w = StartWindow("triview_cover"); w.Left = 100; w.Top = 60; w.Width = 1000; w.Height = 640; DocumentPane p = OpenAndWait(w, file); if (p.View == null) return 1; string all = "0,0 " + GetSystemMetrics(0) + "x" + GetSystemMetrics(1), was = Place(w); Console.WriteLine("  screen " + all + ", window " + was);
            w.Do("present"); Slideshow s = w.Presenting; Check("slideshow starts", s != null && Wait(delegate { return s.IsSharp; }, 5000)); Console.WriteLine("  slideshow " + Place(s) + ", content " + s.ActualWidth + "x" + s.ActualHeight); Check("slideshow covers the screen", Place(s) == all); s.Press(Key.Next); s.Press(Key.Escape); Wait(delegate { return w.Presenting == null; }, 1000); Check("slideshow ended, the page is kept", w.Presenting == null && p.View.Current == Math.Min(1, p.View.PageCount - 1)); Check("window unchanged after it", Place(w) == was);
            foreach (WindowState st in new[] { WindowState.Normal, WindowState.Maximized })
            {
                w.WindowState = st; Wait(delegate { return false; }, 200); string old = Place(w); w.Do("full"); Wait(delegate { return p.View.IsSharp; }, 3000); Wait(delegate { return false; }, 200); Console.WriteLine("  " + st + ": " + old + ", full screen " + Place(w) + ", pages " + p.View.ActualWidth + "x" + p.View.ActualHeight); Check("full screen from " + st, Place(w) == all);
                w.Do("full"); Wait(delegate { return p.View.IsSharp; }, 3000); Wait(delegate { return false; }, 200); Check("back to " + st + ": " + Place(w), Place(w) == old && w.WindowState == st);
            }
            w.WindowState = WindowState.Minimized; Wait(delegate { return false; }, 200); w.ComeForward(); Wait(delegate { return w.WindowState != WindowState.Minimized; }, 2000); Check("comes back from the task bar", w.WindowState == WindowState.Maximized); w.Close(); Settings.Window = Rect.Empty; Settings.Maximized = false; Settings.Load(); Console.WriteLine("  remembered: " + Settings.Window + (Settings.Maximized ? ", maximized" : "")); Check("remembers the window", Settings.Maximized && Math.Abs(Settings.Window.Width - 1000) < 1 && Math.Abs(Settings.Window.Left - 100) < 1);
            Console.WriteLine(wrong == 0 ? "cover: all fine" : "cover: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }

        /// <summary>Menus, history, properties and full screen: menus file</summary>
        static int Menus(string file)
        {
            MainWindow w = StartWindow("triview_menus"); ContextMenu m = w.MakeMenu(); int off = 0; foreach (object o in m.Items) { var i = o as MenuItem; if (i != null && !i.IsEnabled) off++; } Console.WriteLine("  without a file: " + m.Items.Count + " entries, " + off + " switched off"); DocumentPane p = OpenAndWait(w, file); if (p.View == null) return 1; m = w.MakeMenu(); foreach (object o in m.Items) { var i = o as MenuItem; if (i != null) Check("“" + i.Header + "” is on", i.IsEnabled); }
            int n = p.View.PageCount; if (n > 1) { p.Jump(new LinkTarget { Page = 1 }); p.Jump(new LinkTarget { Page = 1 }); Check("jump", p.View.Current == 1); p.GoBack(); Check("back after going to the same place twice", p.View.Current == 0 && !p.CanGoBack); p.GoForth(); Check("forward", p.View.Current == 1 && !p.CanGoForth); }
            said.Clear(); w.Do("facts"); Check("properties", Wait(delegate { return said.Count > 0; }, 5000)); foreach (string s in said) Console.WriteLine("  " + s); said.Clear(); w.Do("about"); foreach (string s in said) Console.WriteLine("  " + s);
            w.Do("rotate-back"); Check("turned left", p.View.Turn == 3 && Wait(delegate { return p.View.IsSharp; }, 5000)); w.Do("rotate"); Check("turned back", p.View.Turn == 0); w.Do("reload"); Check("read again", Wait(delegate { return p.State == PaneState.Ready && p.View != null && p.View.IsSharp; }, 10000)); w.Do("close"); Check("closed", w.Active == null); Wait(delegate { return false; }, 100); w.Close(); Console.WriteLine(wrong == 0 ? "menus: all fine" : "menus: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }
    }
}
