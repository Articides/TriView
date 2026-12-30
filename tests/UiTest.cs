using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TriView.App;

namespace TriView.Tests
{
    static partial class Tool
    {
        /// <summary>Opens files in the real window, outside of the screen, and saves pictures of it: ui outprefix file...</summary>
        static int Ui(string[] a)
        {
            string folder = Path.Combine(Path.GetTempPath(), "triview_ui"); Settings.Folder = folder; SystemFonts.Start(); int bad = 0; Dialogs.Answer = delegate(string t, string m, string[] c) { Console.WriteLine("  dialog: " + t + " / " + m.Replace("\n", " ")); return c.Length - 1; }; var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += delegate(object o, DispatcherUnhandledExceptionEventArgs e) { Console.WriteLine("  FAILED " + e.Exception); bad++; e.Handled = true; }; Look.Start(app.Resources); var w = new MainWindow { WindowStartupLocation = WindowStartupLocation.Manual, Left = -5000, Top = 0, Width = 1200, Height = 780, ShowActivated = false, ShowInTaskbar = false }; w.Show(); Wait(delegate { return false; }, 300); Snap(w, a[1] + "_start.png");
            for (int i = 2; i < a.Length; i++)
            {
                var s = Stopwatch.StartNew(); w.Open(a[i]); DocumentPane p = w.Active; bool ok = Wait(delegate { return p.State == PaneState.Failed || p.View != null && p.View.IsSharp; }, 20000); Console.WriteLine(Path.GetFileName(a[i]) + ": " + p.State + (ok ? "" : " NOT SHARP") + " after " + s.ElapsedMilliseconds + " ms"); if (!ok || p.State != PaneState.Ready) { bad++; continue; }
                Wait(delegate { return false; }, 500); Snap(w, a[1] + "_" + (i - 1) + ".png"); foreach (string c in new[] { "next", "zoom-in", "rotate", "pairs", "fit-width", "fit-page", "sidebar", "sidebar", "theme" }) { w.Do(c); if (!Wait(delegate { return p.View.IsSharp; }, 15000)) { Console.WriteLine("  " + c + " NOT SHARP"); bad++; } }
                p.ShowFind("the"); Wait(delegate { return !p.Finder.Busy && p.View.IsSharp; }, 15000); Console.WriteLine("  found " + p.Finder.Count + ", place " + p.Finder.Index + ", page " + (p.View.Current + 1)); Snap(w, a[1] + "_" + (i - 1) + "b.png"); p.HideFind(); w.Do("theme");
            }
            w.Close(); Console.WriteLine(bad == 0 ? "window: all fine" : "window: " + bad + " problems"); return bad == 0 ? 0 : 1;
        }

        static bool Wait(Func<bool> until, int ms)
        {
            var s = Stopwatch.StartNew(); while (s.ElapsedMilliseconds < ms) { if (until()) return true; var f = new DispatcherFrame(); var t = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Background, delegate { f.Continue = false; }, Dispatcher.CurrentDispatcher); Dispatcher.PushFrame(f); t.Stop(); } return until();
        }

        static void Snap(Window w, string file) { var c = (FrameworkElement)w.Content; var b = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32); b.Render(c); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (FileStream f = File.Create(file)) e.Save(f); }
    }
}
