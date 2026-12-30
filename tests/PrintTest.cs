using System;
using System.Collections.Generic;
using System.IO;
using System.Printing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using TriView.App;

namespace TriView.Tests
{
    static partial class Tool
    {
        /// <summary>Prints a file into a PDF or XPS file with the printers that are part of Windows: print in out.pdf [cancel]. Real printers are never used.</summary>
        static int Print(string file, string target, bool cancel, int most = 1000)
        {
            string printer = target.EndsWith("xps") ? "Microsoft XPS Document Writer" : "Microsoft Print to PDF"; Settings.Folder = Path.Combine(Path.GetTempPath(), "triview_ui"); SystemFonts.Start(); if (File.Exists(target)) File.Delete(target); target = Path.GetFullPath(target); string failed = null; bool ready = false, ended = false; var s = new Session(Path.GetFullPath(file), Dispatcher.CurrentDispatcher, delegate { return null; }); s.Ready += delegate { ready = true; }; s.Failed += delegate(string m, bool l) { failed = m; }; Wait(delegate { return ready || failed != null; }, 20000); if (!ready) { Console.WriteLine("not opened: " + failed); return 1; }
            var q = new LocalPrintServer().GetPrintQueue(printer); PrintTicket t = q.DefaultPrintTicket.Clone(); PageSize z = s.Sizes[0]; t.PageOrientation = z.W > z.H * 1.01 ? PageOrientation.Landscape : PageOrientation.Portrait; if (target.EndsWith("xps")) { t.CopyCount = 3; t.Duplexing = Duplexing.TwoSidedLongEdge; t.PageMediaSize = new PageMediaSize(PageMediaSizeName.ISOA4); } Console.WriteLine("resolution " + (t.PageResolution == null ? "?" : t.PageResolution.X + "") + ", paper " + (t.PageMediaSize == null ? "?" : t.PageMediaSize.PageMediaSizeName + " " + t.PageMediaSize.Width + "x" + t.PageMediaSize.Height));
            var pages = new List<int>(); for (int i = 0; i < Math.Min(most, s.Sizes.Length); i++) pages.Add(i); var p = new Printing(s, Path.GetFileName(file), null, printer, t, t.PageOrientation.Value, pages); string problem = null; var clock = System.Diagnostics.Stopwatch.StartNew(); long sent = 0; p.Progress += delegate(int i, int n) { sent = clock.ElapsedMilliseconds; if (cancel && i >= 2) p.Cancel(); }; p.Ended += delegate(string m) { problem = m; ended = true; };
            var typist = new Thread(delegate() { TypeName(target); }) { IsBackground = true }; typist.Start(); p.Start(); bool ok = Wait(delegate { return ended; }, 25000); Console.WriteLine("ended: " + ok + ", problem: " + (problem ?? "none") + ", after " + clock.ElapsedMilliseconds + " ms, last page begun at " + sent + " ms"); s.Close(); for (int i = 0; i < 40 && !(File.Exists(target) && new FileInfo(target).Length > 0); i++) Thread.Sleep(100); Thread.Sleep(500); Console.WriteLine(File.Exists(target) ? "file: " + new FileInfo(target).Length + " bytes" : "no file"); if (!ok) Environment.Exit(3); return problem == null ? 0 : 1;
        }

        /// <summary>Lists the picture tiles of a page: tiles file page dots-per-inch</summary>
        static int Tiles(string file, int page, double dpi)
        {
            uint[] spare = null; SystemFonts.Start(); var d = (Pdf.PdfDocument)Opener.Open(File.ReadAllBytes(file), null, null, null); PageSize z = d.GetPageSize(page); int w = (int)Math.Round(z.W * dpi / 96), h = (int)Math.Round(z.H * dpi / 96); Console.WriteLine("page " + z.W + "x" + z.H + ", dots " + w + "x" + h); for (int y = 0; y < h; y += 2048) foreach (Printing.PrintTile t in Printing.PrintTile.Part(d, page, w, h, y, delegate { return false; }, ref spare)) Console.WriteLine("  " + t.Area + " picture " + t.Image.PixelWidth + "x" + t.Image.PixelHeight + " " + t.Image.Format); return 0;
        }

        /// <summary>Whether everything on a page is still there after it was cut into tiles: kept file dots-per-inch [page]</summary>
        static int Kept(string file, double dpi, int only)
        {
            uint[] spare = null; SystemFonts.Start(); var d = (Pdf.PdfDocument)Opener.Open(File.ReadAllBytes(file), null, null, null); int bad = 0; var clock = new System.Diagnostics.Stopwatch(); int count = 0; long bytes = 0;
            for (int page = 0; page < d.PageCount; page++)
            {
                if (only > 0 && page != only - 1) continue; PageSize z = d.GetPageSize(page); int w = (int)Math.Round(z.W * dpi / 96), h = (int)Math.Round(z.H * dpi / 96); var have = new uint[w * h]; for (int i = 0; i < have.Length; i++) have[i] = 0xFFFFFF; int one = 0, grey = 0, colour = 0; clock.Start(); var all = new List<Printing.PrintTile>(); for (int y = 0; y < h; y += 2048) all.AddRange(Printing.PrintTile.Part(d, page, w, h, y, delegate { return false; }, ref spare)); clock.Stop(); count++;
                foreach (Printing.PrintTile t in all)
                {
                    var c = new System.Windows.Media.Imaging.FormatConvertedBitmap(t.Image, System.Windows.Media.PixelFormats.Bgr32, null, 0); int iw = c.PixelWidth, ih = c.PixelHeight, k = Math.Max(1, (int)Math.Round((double)t.Area.Width / iw)); var px = new uint[iw * ih]; c.CopyPixels(px, iw * 4, 0); bytes += (t.Image.Format.BitsPerPixel * iw + 7) / 8 * ih; if (t.Image.Format == System.Windows.Media.PixelFormats.BlackWhite) one++; else if (t.Image.Format == System.Windows.Media.PixelFormats.Gray8) grey++; else colour++;
                    for (int y = 0; y < ih * k; y++) for (int x = 0; x < iw * k; x++) { int X = t.Area.X + x, Y = t.Area.Y + y; if (X < w && Y < h) have[Y * w + X] = px[y / k * iw + x / k] & 0xFFFFFF; }
                }
                Surface want = d.Render(page, Session.View(z, 0, w, h), 0, 0, w, h, null, true); int lost = 0, extra = 0, lx = 0, ly = 0;
                for (int y = 1; y < h - 1; y++) for (int x = 1; x < w - 1; x++)
                {
                    int o = y * w + x, a = Ink(want.P[o]), b = Ink(have[o]); if (a > 36 && b < a / 3) { int m = 0; for (int v = -1; v <= 1; v++) for (int u = -1; u <= 1; u++) m = Math.Max(m, Ink(have[o + v * w + u])); if (m < a / 2) { if (lost++ == 0) { lx = x; ly = y; } } }
                    if (b > 36 && a < b / 3) { int m = 0; for (int v = -1; v <= 1; v++) for (int u = -1; u <= 1; u++) m = Math.Max(m, Ink(want.P[o + v * w + u])); if (m < b / 3) extra++; }
                }
                if (lost + extra > 0) bad++; Console.WriteLine("  page " + (page + 1) + ": " + one + " black, " + grey + " grey, " + colour + " colour tiles; lost dots " + lost + (lost > 0 ? " first at " + lx + "," + ly : "") + ", extra dots " + extra);
            }
            Console.WriteLine(Path.GetFileName(file) + ": " + clock.ElapsedMilliseconds / Math.Max(1, count) + " ms and " + bytes / 1024 / Math.Max(1, count) + " KB for each page"); return bad;
        }

        /// <summary>How dark a dot is, whatever its colour.</summary>
        static int Ink(uint c) { return 255 - (int)Math.Min(c & 255, Math.Min(c >> 8 & 255, c >> 16 & 255)); }

        /// <summary>What shows on the screen and what on paper: paper file</summary>
        static int Paper(string file)
        {
            var d = (Pdf.PdfDocument)Opener.Open(File.ReadAllBytes(file), null, null, null); PageSize z = d.GetPageSize(0); int w = (int)Math.Round(z.W), h = (int)Math.Round(z.H); double k = 96 / 72.0; string[] what = { "layer: screen only", "layer: paper only", "layer: off", "layer: on", "stamp: both", "stamp: screen only", "stamp: paper only", "stamp: hidden" }; bool[] screen = { true, false, false, true, true, true, false, false }, paper = { false, true, false, true, true, false, true, false }; Surface a = d.Render(0, Mat.Identity, 0, 0, w, h, null), b = d.Render(0, Mat.Identity, 0, 0, w, h, null, true);
            for (int i = 0; i < 8; i++) { int x = (int)((25 + i % 4 * 50) * k), y = (int)((i < 4 ? 75 : 25) * k), o = y * w + x; bool s = Ink(a.P[o]) > 40, p = Ink(b.P[o]) > 40; Check(what[i] + ": screen " + s + ", paper " + p, s == screen[i] && p == paper[i]); }
            Console.WriteLine("paper: " + (wrong == 0 ? "all fine" : wrong + " problems")); return wrong;
        }

        /// <summary>Compares a printed file with what it was printed from: printcheck original printed.pdf [pictures]</summary>
        static int PrintCheck(string file, string printed, string pictures)
        {
            SystemFonts.Start(); Document a = Opener.Open(File.ReadAllBytes(file), null, null, null); var b = (Pdf.PdfDocument)Opener.Open(File.ReadAllBytes(printed), null, null, null); Check("number of pages: " + b.PageCount + " of " + a.PageCount, a.PageCount == b.PageCount); double worstAll = 0; int worstPage = 0; var s = new Session("x", Dispatcher.CurrentDispatcher, null);
            for (int i = 0; i < Math.Min(a.PageCount, b.PageCount); i++)
            {
                PageSize z = a.GetPageSize(i), paper = b.GetPageSize(i); int w = (int)Math.Round(paper.W), h = (int)Math.Round(paper.H); double k, x, y; Printing.Place(a.Kind, z, paper.W, paper.H, new Rect(0, 0, paper.W, paper.H), out k, out x, out y); Surface have = b.Render(i, Mat.Identity, 0, 0, w, h, null); uint[] want; var pdf = a as Pdf.PdfDocument;
                if (pdf != null) { Surface f = pdf.Render(i, new Mat(k, 0, 0, k, x, y), 0, 0, w, h, null, true); want = f.P; for (int v = 0; v < h; v++) for (int u = 0; u < w; u++) if (u < Math.Round(x) || v < Math.Round(y) || u >= Math.Round(x + z.W * k) || v >= Math.Round(y + z.H * k)) want[v * w + u] = 0xFFFFFFFF; }
                else { var v = new System.Windows.Media.DrawingVisual(); using (var dc = v.RenderOpen()) { dc.DrawRectangle(System.Windows.Media.Brushes.White, null, new Rect(0, 0, w, h)); dc.PushTransform(new System.Windows.Media.MatrixTransform(k, 0, 0, k, x, y)); dc.PushClip(new System.Windows.Media.RectangleGeometry(new Rect(0, 0, z.W, z.H))); dc.DrawDrawing(a.GetDrawing(i)); } var r = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); r.Render(v); want = new uint[w * h]; r.CopyPixels(want, w * 4, 0); }
                // Averages of small squares, so that only what somebody could see counts.
                const int n = 8; var many = new List<int[]>(); double worst = 0; int wx = 0, wy = 0; for (int v = 0; v + n <= h; v += n) for (int u = 0; u + n <= w; u += n) for (int c = 0; c < 24; c += 8) { int d = 0; for (int q = 0; q < n; q++) for (int p = 0; p < n; p++) { int o = (v + q) * w + u + p; d += (int)(want[o] >> c & 255) - (int)(have.P[o] >> c & 255); } double e = Math.Abs(d) / (double)(n * n); if (e > 40 && (many.Count == 0 || many.TrueForAll(delegate(int[] o) { return Math.Abs(o[0] - u) + Math.Abs(o[1] - v) > 40; }))) many.Add(new[] { u, v }); if (e > worst) { worst = e; wx = u; wy = v; } }
                if (worst > worstAll) { worstAll = worst; worstPage = i; } if (worst > 24) Console.WriteLine("  page " + (i + 1) + ": differs by " + worst.ToString("0") + " of 255 at " + wx + "," + wy + (many.Count > 1 ? "; also at " + string.Join(" ", many.ConvertAll(delegate(int[] o) { return o[0] + "," + o[1]; }).GetRange(0, Math.Min(12, many.Count))) : ""));
                if (pictures != null && i < 6) { var all = new uint[w * 2 * h]; for (int v = 0; v < h; v++) for (int u = 0; u < w; u++) { all[v * w * 2 + u] = want[v * w + u] | 0xFF000000; all[v * w * 2 + w + u] = have.P[v * w + u] | 0xFF000000; } var m = System.Windows.Media.Imaging.BitmapSource.Create(w * 2, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, all, w * 8); var e = new System.Windows.Media.Imaging.PngBitmapEncoder(); e.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(m)); using (FileStream f = File.Create(pictures + "_" + (i + 1) + ".png")) e.Save(f); }
            }
            s.Close(); Console.WriteLine(Path.GetFileName(file) + ": " + b.PageCount + " pages, biggest difference " + worstAll.ToString("0") + " of 255 on page " + (worstPage + 1)); return wrong == 0 && worstAll <= 24 ? 0 : 1;
        }

        static T FindIn<T>(DependencyObject o, Func<T, bool> fits) where T : DependencyObject
        {
            var t = o as T; if (t != null && fits(t)) return t; int n = o is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetChildrenCount(o) : 0; for (int i = 0; i < n; i++) { T r = FindIn(System.Windows.Media.VisualTreeHelper.GetChild(o, i), fits); if (r != null) return r; } return null;
        }

        static string NoticeIn(DocumentPane p) { var t = FindIn<System.Windows.Controls.TextBlock>(p, delegate(System.Windows.Controls.TextBlock b) { return b.IsVisible && (b.Text.StartsWith("Preparing to print") || b.Text.StartsWith("Printing page") || b.Text.StartsWith("Waiting for the printer") || b.Text.StartsWith("Stopping")); }); return t == null ? null : t.Text; }

        static int Waiting(string name) { int n = 0; using (var s = new LocalPrintServer()) using (PrintQueue q = s.GetPrintQueue("Microsoft Print to PDF")) { q.Refresh(); foreach (PrintSystemJobInfo j in q.GetPrintJobInfoCollection()) if (j.Name == name) n++; } return n; }

        /// <summary>Printing from the window: how far it is, cancelling, closing the file meanwhile, giving up in the dialogs. printwin file out.pdf pages</summary>
        static int PrintWin(string file, string target, int pages)
        {
            MainWindow w = StartWindow("triview_printwin"); DocumentPane p = OpenAndWait(w, file); int answer = 1; var asked = new List<string>(); Dialogs.Answer = delegate(string t, string m, string[] c) { asked.Add(t + " / " + m); return answer; }; target = Path.GetFullPath(target); string name = Path.GetFileName(file);
            Func<string, bool, Printing> begin = delegate(string to, bool save) { if (File.Exists(to)) File.Delete(to); PrintQueue q = new LocalPrintServer().GetPrintQueue("Microsoft Print to PDF"); PrintTicket t = q.DefaultPrintTicket.Clone(); t.PageOrientation = PageOrientation.Portrait; var l = new List<int>(); for (int i = 0; i < Math.Min(pages, p.Doc.Sizes.Length); i++) l.Add(i); var r = new Printing(p.Doc, name, null, "Microsoft Print to PDF", t, PageOrientation.Portrait, l); new Thread(delegate() { if (save) TypeName(to); else GiveUp(); }) { IsBackground = true }.Start(); return r; };

            // To the end, while the window goes on working.
            var seen = new List<string>(); var clock = System.Diagnostics.Stopwatch.StartNew(); long first = 0, last = 0; var times = new List<string>(); Printing a = begin(target, true); a.Progress += delegate(int i, int n) { times.Add(clock.ElapsedMilliseconds.ToString()); if (i == 2) first = clock.ElapsedMilliseconds; if (i == n) last = clock.ElapsedMilliseconds; }; p.Print(a); Check("is printing", p.IsPrinting); Check("says that it prepares: " + NoticeIn(p), Wait(delegate { return NoticeIn(p) != null; }, 1000));
            int turn = 0; long pause = Stall(delegate { string s = NoticeIn(p); if (s != null && !seen.Contains(s)) seen.Add(s); if (turn++ % 20 == 0) p.View.GoTo(turn / 20 % p.Doc.Sizes.Length); return !p.IsPrinting; }, 60000); Check("printing ends", !p.IsPrinting); Check("the notice goes away", NoticeIn(p) == null); Check("nothing was asked", asked.Count == 0); Wait(delegate { return File.Exists(target) && new FileInfo(target).Length > 0; }, 5000);
            Console.WriteLine("  " + pages + " pages in " + clock.ElapsedMilliseconds + " ms, " + (last - first) / Math.Max(1, pages - 2) + " ms each; longest pause of the window " + pause + " ms; notices: " + string.Join(" | ", seen.GetRange(0, Math.Min(3, seen.Count))) + " … " + seen[seen.Count - 1] + "; pages began at " + string.Join(" ", times));

            // Closing the file meanwhile: first not, then yes.
            string other = target.Replace(".pdf", "_2.pdf"); p.Print(begin(other, true)); Check("second print runs", Wait(delegate { string s = NoticeIn(p); return s != null && s.StartsWith("Printing page 3"); }, 20000)); w.Do("close"); Check("asked before closing", asked.Count == 1 && asked[0].Contains("Printing is not finished")); Check("stays open", w.Active == p && p.IsPrinting); w.Do("print"); Check("printing twice is refused", asked.Count == 2);
            answer = 0; w.Do("close"); Check("asked again", asked.Count == 3); Check("closed", w.Active == null); Check("no longer printing", Wait(delegate { return !p.IsPrinting; }, 8000)); Check("no message", asked.Count == 3); Check("no job is left", Wait(delegate { return Waiting(name) == 0; }, 8000)); Console.WriteLine("  closing while printing: file of " + (File.Exists(other) ? new FileInfo(other).Length : -1) + " bytes");

            // The button in the notice.
            answer = 1; asked.Clear(); p = OpenAndWait(w, file); p.Print(begin(other, true)); Check("third print runs", Wait(delegate { string s = NoticeIn(p); return s != null && s.StartsWith("Printing page 2"); }, 20000)); var cancel = FindIn<System.Windows.Controls.Button>(p, delegate(System.Windows.Controls.Button b) { return b.IsVisible && (b.Content as string == "Cancel" || FindIn<System.Windows.Controls.TextBlock>(b, delegate(System.Windows.Controls.TextBlock x) { return x.Text == "Cancel"; }) != null); });
            Check("has a button to cancel", cancel != null); if (cancel != null) cancel.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Check("says that it stops: " + NoticeIn(p), NoticeIn(p) == "Stopping…" || !p.IsPrinting); Check("stops", Wait(delegate { return !p.IsPrinting; }, 8000)); Check("no message", asked.Count == 0); Check("notice is gone", NoticeIn(p) == null); Check("no job is left", Wait(delegate { return Waiting(name) == 0; }, 8000));

            // Cancelling when all pages were handed over and only the printer is busy.
            Printing late = begin(other, true); p.Print(late); Check("waits for the printer", Wait(delegate { string n = NoticeIn(p); return n != null && n.StartsWith("Waiting for the printer"); }, 30000)); clock.Restart(); late.Cancel(); Check("stops", Wait(delegate { return !p.IsPrinting; }, 20000)); Check("no message", asked.Count == 0); Check("no job is left", Wait(delegate { return Waiting(name) == 0; }, 8000)); Console.WriteLine("  cancelled at the very end: stops after " + clock.ElapsedMilliseconds + " ms, file of " + (File.Exists(other) ? new FileInfo(other).Length : -1) + " bytes");

            // Giving up where the PDF printer asks for a file name.
            p.Print(begin(other, false)); Check("giving up ends it", Wait(delegate { return !p.IsPrinting; }, 15000)); Check("without a message: " + string.Join("; ", asked), asked.Count == 0); Check("no job is left", Wait(delegate { return Waiting(name) == 0; }, 8000)); Console.WriteLine("  gave up in the dialog of the printer");

            // The dialog of Windows. It is only opened and closed again: nothing is printed.
            new Thread(delegate() { GiveUp(); }) { IsBackground = true }.Start(); clock.Restart(); p.Print(); Check("nothing is printed", !p.IsPrinting); Check("no message: " + string.Join("; ", asked), asked.Count == 0); Console.WriteLine("  print dialog: opened and closed again after " + clock.ElapsedMilliseconds + " ms"); w.Do("close"); w.Close(); Console.WriteLine("printwin: " + (wrong == 0 ? "all fine" : wrong + " problems")); return wrong;
        }

        /// <summary>Presses Cancel in the next dialog of this process.</summary>
        static void GiveUp()
        {
            uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            for (int i = 0; i < 300; i++)
            {
                Thread.Sleep(50); IntPtr dialog = IntPtr.Zero; EnumWindows(delegate(IntPtr h, IntPtr l) { uint p; GetWindowThreadProcessId(h, out p); if (p == me && IsWindowVisible(h) && Is(h, "#32770")) dialog = h; return dialog == IntPtr.Zero; }, IntPtr.Zero); if (dialog == IntPtr.Zero) continue; Thread.Sleep(500); var s = new StringBuilder(200); GetWindowText(dialog, s, 200); Console.WriteLine("  dialog “" + s + "” is cancelled"); PostMessage(dialog, 0x0111, (IntPtr)2, IntPtr.Zero); return;
            }
            Console.WriteLine("no dialog appeared");
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        delegate bool EachWindow(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow p, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EachWindow p, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] static extern int GetDlgCtrlID(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, string l);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);

        static bool Is(IntPtr h, string name) { var s = new StringBuilder(100); GetClassName(h, s, 100); return s.ToString() == name; }

        /// <summary>Fills in the dialog of the PDF printer, which belongs to this process.</summary>
        static void TypeName(string target)
        {
            uint me = (uint)System.Diagnostics.Process.GetCurrentProcess().Id;
            for (int i = 0; i < 200; i++)
            {
                Thread.Sleep(50); IntPtr dialog = IntPtr.Zero, box = IntPtr.Zero, save = IntPtr.Zero; EnumWindows(delegate(IntPtr h, IntPtr l) { uint p; GetWindowThreadProcessId(h, out p); if (p == me && IsWindowVisible(h) && Is(h, "#32770")) dialog = h; return dialog == IntPtr.Zero; }, IntPtr.Zero); if (dialog == IntPtr.Zero) continue;
                Thread.Sleep(250); EnumChildWindows(dialog, delegate(IntPtr h, IntPtr l) { if (box == IntPtr.Zero && Is(h, "Edit") && GetDlgCtrlID(h) == 1001) box = h; if (save == IntPtr.Zero && Is(h, "Button") && GetDlgCtrlID(h) == 1) save = h; return true; }, IntPtr.Zero); if (box == IntPtr.Zero || save == IntPtr.Zero) { Console.WriteLine("dialog without box or button"); continue; }
                SendMessage(box, 0x000C, IntPtr.Zero, target); Thread.Sleep(100); PostMessage(save, 0x00F5, IntPtr.Zero, IntPtr.Zero); return;
            }
            Console.WriteLine("no dialog appeared");
        }
    }
}
