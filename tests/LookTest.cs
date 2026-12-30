using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TriView.App;

namespace TriView.Tests
{
    static partial class Tool
    {
        static void Shoot(FrameworkElement c, string file)
        {
            c.UpdateLayout(); int w = Math.Max(1, (int)Math.Ceiling(c.ActualWidth)), h = Math.Max(1, (int)Math.Ceiling(c.ActualHeight)); var v = new DrawingVisual(); using (DrawingContext dc = v.RenderOpen()) dc.DrawRectangle(Look.Brush("Canvas"), null, new Rect(0, 0, w, h)); var b = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); b.Render(v); b.Render(c); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (FileStream f = File.Create(file)) e.Save(f);
        }

        static void Pause(int ms) { Wait(delegate { return false; }, ms); }

        /// <summary>Takes a picture of a dialog as soon as it is there, and closes it.</summary>
        static void ShootDialog(string file, Action open)
        {
            var known = new List<Window>(); foreach (Window w in Application.Current.Windows) known.Add(w); int tries = 0; var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) }; t.Tick += delegate { if (++tries < 2) return; foreach (Window w in Application.Current.Windows) if (!known.Contains(w) && w.IsLoaded) { t.Stop(); Shoot((FrameworkElement)w.Content, file); w.Close(); return; } if (tries > 20) { t.Stop(); Check("dialog appears for " + Path.GetFileName(file), false); } }; t.Start(); open(); t.Stop();
        }

        static void ShootMenu(ContextMenu m, FrameworkElement at, string file, int sub)
        {
            m.PlacementTarget = at; m.Placement = PlacementMode.Relative; m.HorizontalOffset = 640; m.VerticalOffset = 60; m.IsOpen = true; Pause(150); Shoot(m, file + ".png"); if (sub >= 0) { int k = 0; foreach (object o in m.Items) { var i = o as MenuItem; if (i == null || !i.HasItems) continue; if (k++ != sub) continue; i.IsSubmenuOpen = true; Pause(150); var p = i.Template.FindName("PART_Popup", i) as Popup; Shoot((FrameworkElement)p.Child, file + "_sub.png"); } } m.IsOpen = false; Pause(50);
        }

        /// <summary>Pictures of all parts of the window: look outprefix word pptx pdf locked.pdf broken</summary>
        static int LookAt(string[] a)
        {
            string o = a[1]; MainWindow w = StartWindow("triview_look"); w.Left = 60; w.Top = 40; w.Width = 1180; w.Height = 760; Dialogs.Answer = null; Dialogs.AnswerPassword = null; Pause(100); Shoot((FrameworkElement)w.Content, o + "_start0.png"); string mode = "light";
            for (int round = 0; round < 2; round++)
            {
                Settings.Theme = mode; Look.Refresh(); string u = o + "_" + mode; DocumentPane d = OpenAndWait(w, a[2]), s = OpenAndWait(w, a[3]); Wait(delegate { return s.HasNotes; }, 3000); s.ShowNotes(true); Pause(400); Shoot((FrameworkElement)w.Content, u + "_slides.png"); ShootMenu(w.MakeMenu(), w, u + "_menu", 1); s.ShowNotes(false);
                DocumentPane p = OpenAndWait(w, a[4]); Wait(delegate { return p.HasOutline; }, 3000); p.ShowSide(true); p.ShowFind("page"); Wait(delegate { return !p.Finder.Busy && p.View.IsSharp; }, 5000); Pause(200); Shoot((FrameworkElement)w.Content, u + "_find.png"); p.HideFind(); p.ShowSide(false); if (round == 0) foreach (int n in new[] { 880, 700, 560 }) { w.Width = n; Pause(500); Shoot((FrameworkElement)w.Content, u + "_wide" + n + ".png"); if (n < 880) { w.Activate(s); Pause(300); Shoot((FrameworkElement)w.Content, u + "_wide" + n + "_slides.png"); w.Activate(p); } } w.Width = 1180; Pause(300);
                if (round == 0) { ShootDialog(u + "_password.png", delegate { w.Open(a[5]); DocumentPane l = w.Active; Wait(delegate { return l.State != PaneState.Loading; }, 6000); }); Pause(150); Shoot((FrameworkElement)w.Content, u + "_locked.png"); w.Do("close"); w.Open(a[6]); DocumentPane b = w.Active; Wait(delegate { return b.State == PaneState.Failed; }, 5000); Pause(150); Shoot((FrameworkElement)w.Content, u + "_failed.png"); w.Do("close"); }
                w.Activate(d); ShootDialog(u + "_facts.png", delegate { d.ShowFacts(); Pause(1500); }); ShootDialog(u + "_openwith.png", delegate { OpenWith.Offer(w); }); ShootDialog(u + "_about.png", delegate { w.Do("about"); }); foreach (DocumentPane x in new[] { d, s, p }) { w.Activate(x); w.Do("close"); } Pause(150); Shoot((FrameworkElement)w.Content, u + "_start.png"); mode = "dark";
            }
            w.Close(); Console.WriteLine(wrong == 0 ? "look: all fine" : "look: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }
    }
}
