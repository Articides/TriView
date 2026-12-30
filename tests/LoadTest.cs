using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using TriView.App;

namespace TriView.Tests
{
    static partial class Tool
    {
        static long Memory() { using (Process p = Process.GetCurrentProcess()) return p.PrivateMemorySize64 >> 20; }

        /// <summary>Lets the window work and returns the longest time in which it did not react.</summary>
        static long Stall(Func<bool> until, int ms)
        {
            var s = Stopwatch.StartNew(); long worst = 0, last = 0; while (s.ElapsedMilliseconds < ms && !until()) { var f = new DispatcherFrame(); Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { f.Continue = false; })); Dispatcher.PushFrame(f); long now = s.ElapsedMilliseconds; worst = Math.Max(worst, now - last); last = now; System.Threading.Thread.Sleep(1); } return worst;
        }

        /// <summary>A hidden file gives its memory back and is there again at once: tabs file1 file2</summary>
        static int Tabs(string first, string second)
        {
            MainWindow w = StartWindow("triview_tabs"); DocumentPane p = OpenAndWait(w, first); PageView v = p.View; long start = Memory(); for (int i = 0; i < Math.Min(v.PageCount, 60); i++) { v.GoTo(i); Check("page " + (i + 1), Wait(delegate { return v.IsSharp; }, 5000)); }
            v.GoTo(20); Wait(delegate { return v.IsSharp; }, 5000); Pause(300); long full = Memory(); DocumentPane q = OpenAndWait(w, second); Check("the second file is in front", w.Active == q && !v.IsVisible); Pause(4000); long hidden = Memory(); var s = Stopwatch.StartNew(); w.Do("tab"); Check("the first file is in front again", w.Active == p); Pause(1); bool atOnce = v.IsSharp; Check("sharp again", Wait(delegate { return v.IsSharp; }, 5000)); long back = s.ElapsedMilliseconds; Pause(1500);
            s.Restart(); v.Step(1); Check("the next page was prepared", Wait(delegate { return v.IsSharp; }, 5000)); Console.WriteLine("  memory " + start + " MB, after 60 pages " + full + " MB, hidden " + hidden + " MB; back in front after " + back + " ms" + (atOnce ? " (at once)" : "") + ", next page after " + s.ElapsedMilliseconds + " ms"); Check("gives memory back", full - hidden > (full - start) / 2);
            // Switching to and fro quickly must not lose anything.
            var rnd = new Random(5); for (int i = 0; i < 60; i++) { w.Do("tab"); if (rnd.Next(3) == 0) w.Active.View.GoTo(rnd.Next(w.Active.View.PageCount)); Pause(rnd.Next(40)); } PageView a = w.Active.View; Check("sharp after switching to and fro", Wait(delegate { return a.IsSharp; }, 5000)); w.Do("tab"); a = w.Active.View; Check("the other one too", Wait(delegate { return a.IsSharp; }, 5000));
            Console.WriteLine(wrong == 0 ? "tabs: all fine" : "tabs: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }

        /// <summary>Changes the view hundreds of times and measures how long it takes to be sharp again: churn file seconds seed</summary>
        static int Churn(string file, int seconds, int seed)
        {
            MainWindow w = StartWindow("triview_churn" + seed); DocumentPane p = OpenAndWait(w, file); PageView v = p.View; var rnd = new Random(seed); var all = Stopwatch.StartNew(); var s = new Stopwatch(); var times = new List<long>(); int stuck = 0;
            while (all.Elapsed.TotalSeconds < seconds)
            {
                string what = "";
                for (int k = 1 + rnd.Next(3); k > 0; k--)
                    switch (rnd.Next(6))
                    {
                        case 0: { bool on = rnd.Next(2) == 0; v.SetPairs(on); what += " pairs " + on; break; }
                        case 1: { int t = rnd.Next(4); v.SetTurn(t); what += " turn " + t; break; }
                        case 2: { double z = new[] { 0.3, 0.7, 1, 1.6, 4 }[rnd.Next(5)]; v.SetZoom(z); what += " zoom " + z; break; }
                        case 3: { Fit f = rnd.Next(2) == 0 ? Fit.Width : Fit.Page; v.SetFit(f); what += " fit " + f; break; }
                        case 4: { int y = rnd.Next(-900, 900); v.ScrollBy(0, y); what += " scroll " + y; break; }
                        default: { int g = rnd.Next(v.PageCount); v.GoTo(g); what += " page " + (g + 1); break; }
                    }
                if (rnd.Next(2) == 0) Pause(rnd.Next(60)); s.Restart(); long last = 0, still = 0; int turns = 0; bool ok = Wait(delegate { long now = s.ElapsedMilliseconds; still = Math.Max(still, now - last); last = now; turns++; return v.IsSharp; }, 8000); times.Add(s.ElapsedMilliseconds);
                if (ok && s.ElapsedMilliseconds > 1000) Console.WriteLine("  slow, " + s.ElapsedMilliseconds + " ms after" + what + " (at " + all.ElapsedMilliseconds + " ms; the window looked " + turns + " times, at most " + still + " ms apart)");
                if (!ok) { stuck++; v.ScrollBy(0, 1); s.Restart(); Console.WriteLine("  STUCK after" + what + "; a small push " + (Wait(delegate { return v.IsSharp; }, 8000) ? "helped after " + s.ElapsedMilliseconds + " ms" : "did not help")); }
                Pause(rnd.Next(80));                       // time to prepare the neighbours
            }
            times.Sort(); Console.WriteLine(Path.GetFileName(file) + ", seed " + seed + ": " + times.Count + " changes; sharp again after " + times[times.Count / 2] + " ms (half of them), " + times[times.Count * 95 / 100] + " ms (95 %), " + times[times.Count - 1] + " ms (slowest), stuck " + stuck); return stuck;
        }

        /// <summary>A document with many pages: long file word</summary>
        static int Long(string file, string word)
        {
            MainWindow w = StartWindow("triview_long"); var s = Stopwatch.StartNew(); DocumentPane p = OpenAndWait(w, file); PageView v = p.View; Console.WriteLine("  " + v.PageCount + " pages, sharp after " + s.ElapsedMilliseconds + " ms"); Pause(300); long worst = 0;
            for (int i = 0; i < 150; i++) { v.ScrollBy(0, 400); worst = Math.Max(worst, Stall(delegate { return false; }, 10)); } Console.WriteLine("  scrolling 60,000 dots: longest pause of the window " + worst + " ms"); Check("scrolling is smooth", worst < 120); s.Restart(); Check("sharp after scrolling", Wait(delegate { return v.IsSharp; }, 5000)); Console.WriteLine("  sharp again after " + s.ElapsedMilliseconds + " ms");
            foreach (int page in new[] { v.PageCount - 1, 0, v.PageCount / 2 }) { s.Restart(); v.GoTo(page); Check("page " + (page + 1), Wait(delegate { return v.IsSharp; }, 5000)); Console.WriteLine("  jump to page " + (page + 1) + ": " + s.ElapsedMilliseconds + " ms"); }
            s.Restart(); p.ShowFind(word); worst = Stall(delegate { return !p.Finder.Busy && p.Finder.Count > 0; }, 20000); Console.WriteLine("  “" + word + "”: " + p.Finder.Count + " places in " + s.ElapsedMilliseconds + " ms, longest pause " + worst + " ms"); Check("search does not block", worst < 200 && !p.Finder.Busy); int at = p.Finder.Index; p.FindStep(1); Pause(50); Check("next place", p.Finder.Index == at + 1); p.HideFind(); for (int i = 0; i < 40; i++) { v.GoTo(i * 7 % v.PageCount); Pause(15); } Check("sharp", Wait(delegate { return v.IsSharp; }, 5000)); Console.WriteLine("  memory " + Memory() + " MB"); Check("memory", Memory() < 1500); w.Close(); Console.WriteLine(wrong == 0 ? "long: all fine" : "long: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }

        static void OpenAll(MainWindow w, string[] files, List<WeakReference> panes) { foreach (string f in files) { w.Open(f); panes.Add(new WeakReference(w.Active)); } }
        static int Loading(List<WeakReference> panes, PaneState s) { int n = 0; foreach (WeakReference r in panes) { var p = r.Target as DocumentPane; if (p != null && p.State == s) n++; } return n; }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern void GetCurrentThreadStackLimits(out IntPtr low, out IntPtr high);

        /// <summary>How much of the current thread's stack was used at most: what was never touched is still zero.</summary>
        static unsafe long Touched() { IntPtr low, high; GetCurrentThreadStackLimits(out low, out high); long* p = (long*)low + 4096, end = (long*)high; while (p < end && *p == 0) p++; return (byte*)end - (byte*)p; }

        /// <summary>Opens and paints files on a thread with a small stack: stack kilobytes file... (the program ends at once when it is too small)</summary>
        static int Stack(string[] a)
        {
            SystemFonts.Start(); int kb = int.Parse(a[1]), bad = 0; var files = new List<string>(); for (int i = 2; i < a.Length; i++) if (Directory.Exists(a[i])) files.AddRange(Directory.GetFiles(a[i])); else files.Add(a[i]);
            foreach (string file in files)
            {
                string f = file, said = "?"; var clock = Stopwatch.StartNew(); var t = new System.Threading.Thread(delegate()
                {
                    try
                    {
                        using (Document d = Opener.Open(File.ReadAllBytes(f), null, null, null))
                        {
                            int n = 0; for (int p = 0; p < Math.Min(2, d.PageCount); p++)
                            {
                                PageSize z = d.GetPageSize(p); n += d.GetText(p).Text.Length; d.GetLinks(p); var pdf = d as Pdf.PdfDocument; if (pdf != null) { pdf.Render(p, Mat.Identity, 0, 0, (int)z.W, (int)z.H, null); continue; }
                                System.Windows.Media.Drawing g = d.GetDrawing(p); g = TriView.App.Printing.ForPrinter(g); var v = new System.Windows.Media.DrawingVisual(); using (var dc = v.RenderOpen()) dc.DrawDrawing(g); var r = new System.Windows.Media.Imaging.RenderTargetBitmap(Math.Max(1, (int)z.W), Math.Max(1, (int)z.H), 96, 96, System.Windows.Media.PixelFormats.Pbgra32); r.Render(v);
                            }
                            int k = 0; if (d.Outline != null) k = d.Outline.Count; said = d.PageCount + " pages, " + n + " letters, " + k + " headings";
                        }
                    }
                    catch (Exception x) { said = "refused: " + x.GetType().Name + " " + x.Message; if (!(x is DocumentException)) bad++; }
                    IntPtr low, high; GetCurrentThreadStackLimits(out low, out high); said += "; stack " + (((long)high - (long)low) >> 10) + " KB, used " + (Touched() >> 10) + " KB";
                }, kb << 10); t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start(); if (!t.Join(20000)) { said = "TOO SLOW"; bad++; Console.WriteLine("  " + Path.GetFileName(f) + ": " + said); Environment.Exit(4); } Console.WriteLine("  " + Path.GetFileName(f) + ": " + said + ", " + clock.ElapsedMilliseconds + " ms");
            }
            return bad;
        }

        /// <summary>Many files at once, closed again: many folder...</summary>
        static int Many(string[] a)
        {
            MainWindow w = StartWindow("triview_many"); Dialogs.AnswerPassword = delegate { return null; }; var files = new List<string>(); for (int i = 1; i < a.Length; i++) foreach (string f in Directory.GetFiles(a[i])) if (Look.KindOf(f) != "") files.Add(f); var panes = new List<WeakReference>(); long before = Memory(); var s = Stopwatch.StartNew(); OpenAll(w, files.ToArray(), panes); long worst = Stall(delegate { return Loading(panes, PaneState.Loading) == 0; }, 25000);
            Console.WriteLine("  " + files.Count + " files: " + Loading(panes, PaneState.Ready) + " open, " + Loading(panes, PaneState.Failed) + " not, " + s.ElapsedMilliseconds + " ms, longest pause " + worst + " ms, memory " + before + " -> " + Memory() + " MB"); foreach (WeakReference r in panes) { var p = r.Target as DocumentPane; if (p != null && p.State != PaneState.Ready) Console.WriteLine("    not open: " + p.Name); }
            long most = 0; for (int i = 0; i < files.Count; i++) { var t = Stopwatch.StartNew(); w.Do("tab"); most = Math.Max(most, t.ElapsedMilliseconds); Pause(20); } Console.WriteLine("  first look at a tab: at most " + most + " ms, memory " + Memory() + " MB"); DocumentPane last = w.Active; Check("the active one is sharp", Wait(delegate { return last.State == PaneState.Failed || last.View != null && last.View.IsSharp; }, 8000)); last = null; CloseAll(w); int alive = 0;
            // Windows Presentation Foundation notes what was under the mouse or had the focus, and forgets it with the next file.
            w.Open(files[0]); Pause(500); w.Do("close"); for (int i = 0; i < 30; i++) { Pause(100); GC.Collect(); GC.WaitForPendingFinalizers(); alive = 0; foreach (WeakReference r in panes) if (r.IsAlive) alive++; if (alive == 0) break; }
            Console.WriteLine("  closed: " + alive + " still in memory, " + Memory() + " MB, " + Process.GetCurrentProcess().Threads.Count + " threads"); Check("closed files leave the memory", alive == 0); w.Close(); Console.WriteLine(wrong == 0 ? "many: all fine" : "many: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }

        static void CloseAll(MainWindow w) { while (w.Active != null) w.Do("close"); }
    }
}
