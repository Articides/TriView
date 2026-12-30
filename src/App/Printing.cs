using System;
using System.Collections.Generic;
using System.IO;
using System.Printing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Xps;

namespace TriView.App
{
    /// <summary>
    /// Prints pages of a document on a thread of its own, so the window stays usable. Word pages and slides are sent as
    /// text and shapes, pages of PDF files as pictures in the resolution of the printer.
    /// </summary>
    sealed class Printing
    {
        readonly Session doc; readonly string server, queue, name; readonly byte[] ticket; readonly List<int> pages; readonly PageOrientation preset; readonly Dispatcher ui; volatile bool cancelled, handedOver; bool turnToFit; HashSet<int> before; uint[] spare;

        /// <summary>Number of the page being printed and of all pages, on the thread of the window.</summary>
        public event Action<int, int> Progress;
        /// <summary>All pages were handed over, only the printer is still busy.</summary>
        public event Action Waiting;
        /// <summary>Printing ended; the text says what went wrong, null means that all is well.</summary>
        public event Action<string> Ended;

        public Printing(Session doc, string name, string server, string queue, PrintTicket t, PageOrientation preset, List<int> pages)
        {
            this.doc = doc; this.name = name; this.server = server; this.queue = queue; this.preset = preset; this.pages = pages; ui = Dispatcher.CurrentDispatcher; using (MemoryStream m = t.GetXmlStream()) ticket = m.ToArray();
        }

        /// <summary>Shows the print dialog of Windows. Null when nothing is to be printed.</summary>
        public static Printing Ask(Session doc, string name, int current)
        {
            int n = doc.Sizes.Length; PageSize z = doc.Sizes[current]; PageOrientation preset = z.W > z.H * 1.01 ? PageOrientation.Landscape : PageOrientation.Portrait; var d = new PrintDialog { UserPageRangeEnabled = n > 1, CurrentPageEnabled = n > 1, MinPage = 1, MaxPage = (uint)n }; d.PageRange = new PageRange(1, n); d.PrintTicket.PageOrientation = preset;
            if (d.ShowDialog() != true || d.PrintQueue == null) return null; var pages = new List<int>(); if (d.PageRangeSelection == PageRangeSelection.CurrentPage) pages.Add(current); else if (d.PageRangeSelection == PageRangeSelection.UserPages) for (int i = Math.Max(1, d.PageRange.PageFrom); i <= Math.Min(n, d.PageRange.PageTo); i++) pages.Add(i - 1); else for (int i = 0; i < n; i++) pages.Add(i);
            return pages.Count == 0 ? null : new Printing(doc, name, d.PrintQueue.HostingPrintServer.Name, d.PrintQueue.Name, d.PrintTicket, preset, pages);
        }

        public void Start() { var t = new Thread(Run, 8 << 20) { IsBackground = false, Name = "Printing" }; t.SetApartmentState(ApartmentState.STA); t.Start(); }

        public void Cancel()
        {
            cancelled = true; if (!handedOver) return;
            ThreadPool.QueueUserWorkItem(delegate { try { using (PrintServer s = Server()) using (PrintQueue q = s.GetPrintQueue(queue)) Withdraw(q); } catch (Exception x) { Log.Write(x); } });
        }

        PrintServer Server() { return string.IsNullOrEmpty(server) ? new LocalPrintServer() : new PrintServer(server); }

        void Run()
        {
            string problem = null; VisualsToXpsDocument all = null;
            try
            {
                using (PrintServer s = Server()) using (PrintQueue q = s.GetPrintQueue(queue))
                {
                    var t = new PrintTicket(new MemoryStream(ticket)); turnToFit = t.PageOrientation == null || t.PageOrientation == preset; q.CurrentJobSettings.Description = name; before = Jobs(q); XpsDocumentWriter w = PrintQueue.CreateXpsDocumentWriter(q); all = (VisualsToXpsDocument)w.CreateVisualsCollator(t, t); all.BeginBatchWrite();
                    for (int i = 0; i < pages.Count; i++)
                    {
                        if (cancelled) break; int k = i; ui.BeginInvoke(new Action(delegate { if (Progress != null) Progress(k + 1, pages.Count); })); PrintTicket own = TicketFor(pages[i], t); Visual v = PageOf(pages[i], q, own); if (v == null) break; all.Write(v, own);
                    }
                    handedOver = true; spare = null; if (cancelled) Withdraw(q); else ui.BeginInvoke(new Action(delegate { if (Waiting != null) Waiting(); })); all.EndBatchWrite();
                }
            }
            catch (Exception x)
            {
                if (cancelled || x is PrintingCanceledException) { } else if (x is OutOfMemoryException) problem = "There is not enough memory to print this document."; else { Log.Write(x); problem = x is DocumentException ? x.Message : "The printer reported a problem. " + x.Message; }
            }
            Dispatcher own2 = Dispatcher.FromThread(Thread.CurrentThread); if (own2 != null) own2.InvokeShutdown(); ui.BeginInvoke(new Action(delegate { if (Ended != null) Ended(problem); }));
        }

        /// <summary>Numbers of this document's jobs that wait at the printer.</summary>
        HashSet<int> Jobs(PrintQueue q) { var r = new HashSet<int>(); q.Refresh(); foreach (PrintSystemJobInfo j in q.GetPrintJobInfoCollection()) if (j.Name == name) r.Add(j.JobIdentifier); return r; }

        /// <summary>Takes back what was sent to the printer so far.</summary>
        void Withdraw(PrintQueue q) { foreach (int id in Jobs(q)) if (!before.Contains(id)) using (PrintSystemJobInfo j = q.GetJob(id)) j.Cancel(); }

        /// <summary>Wide pages go on paper lying on its side, unless something else was chosen in the dialog. Every page needs these settings: printers do not take the orientation from those of the whole job.</summary>
        PrintTicket TicketFor(int page, PrintTicket all) { PrintTicket t = all.Clone(); if (turnToFit) { PageSize z = doc.Sizes[page]; t.PageOrientation = z.W > z.H * 1.01 ? PageOrientation.Landscape : PageOrientation.Portrait; } return t; }

        Visual PageOf(int page, PrintQueue q, PrintTicket t)
        {
            PageSize z = doc.Sizes[page]; PrintCapabilities c = q.GetPrintCapabilities(t); bool side = t.PageOrientation == PageOrientation.Landscape || t.PageOrientation == PageOrientation.ReverseLandscape; double paperW = c.OrientedPageMediaWidth ?? 0, paperH = c.OrientedPageMediaHeight ?? 0; if (paperW <= 0 || paperH <= 0) { paperW = side ? 1122.5 : 793.7; paperH = side ? 793.7 : 1122.5; }
            var area = new Rect(0, 0, paperW, paperH); PageImageableArea a = c.PageImageableArea; if (a != null && a.ExtentWidth > 0 && a.ExtentHeight > 0) area = Rect.Intersect(area, new Rect(a.OriginWidth, a.OriginHeight, a.ExtentWidth, a.ExtentHeight)); if (area.IsEmpty || area.Width < 10 || area.Height < 10) area = new Rect(0, 0, paperW, paperH);
            double k, x, y; Place(doc.Kind, z, paperW, paperH, area, out k, out x, out y); var v = new DrawingVisual();
            if (doc.Kind != "PDF")
            {
                Drawing g = Wait(delegate(Document d, Job j) { return doc.DrawingOf(d, page); }); if (g == null) return null;
                using (DrawingContext dc = v.RenderOpen()) { dc.PushTransform(new MatrixTransform(k, 0, 0, k, x, y)); dc.PushClip(new RectangleGeometry(new Rect(0, 0, z.W, z.H))); dc.DrawDrawing(ForPrinter(g)); } return v;
            }
            // Dots of the picture are dots of the printer, or an even number of them.
            double dots = t.PageResolution != null && t.PageResolution.X > 0 ? t.PageResolution.X.Value : 600; while (dots > 720) dots /= 2; if (dots < 150) dots = 150; double dot = 96 / dots; x = Math.Round(x / dot) * dot; y = Math.Round(y / dot) * dot; List<PrintTile> tiles = PrintTile.Of(this, page, (int)Math.Round(z.W * k / dot), (int)Math.Round(z.H * k / dot)); if (tiles == null) return null;
            using (DrawingContext dc = v.RenderOpen()) foreach (PrintTile p in tiles) dc.DrawImage(p.Image, new Rect(x + p.Area.X * dot, y + p.Area.Y * dot, p.Area.Width * dot, p.Area.Height * dot)); return v;
        }

        /// <summary>
        /// Expresses a few things in another way, because the PDF printer of Windows gets them wrong: shapes filled with a
        /// picture lose their outline, and of a pattern like dash and dot it only takes the first dash.
        /// </summary>
        public static Drawing ForPrinter(Drawing d)
        {
            var g = d as DrawingGroup;
            if (g != null)
            {
                DrawingGroup n = null; for (int i = 0; i < g.Children.Count; i++) { Drawing c = g.Children[i], r = ForPrinter(c); if (r == c) continue; if (n == null) { n = new DrawingGroup { ClipGeometry = g.ClipGeometry, Opacity = g.Opacity, OpacityMask = g.OpacityMask, Transform = g.Transform, GuidelineSet = g.GuidelineSet }; foreach (Drawing x in g.Children) n.Children.Add(x); } n.Children[i] = r; } return n ?? g;
            }
            var s = d as GeometryDrawing; if (s == null || s.Geometry == null) return d; Pen pen = s.Pen; var picture = s.Brush as ImageBrush; var all = new DrawingGroup();
            bool cut = picture != null && picture.TileMode == TileMode.None && picture.ViewportUnits == BrushMappingMode.Absolute && !(s.Geometry is RectangleGeometry && s.Geometry.Bounds == picture.Viewport), dots = pen != null && pen.Brush != null && pen.DashStyle != null && pen.DashStyle.Dashes != null && (pen.DashStyle.Dashes.Count > 2 || pen.DashStyle.Dashes.Count == 2 && pen.DashStyle.Dashes[0] < 0.01); if (!cut && !dots) return d;
            if (cut) { var part = new DrawingGroup { ClipGeometry = s.Geometry }; part.Children.Add(new GeometryDrawing(picture, null, new RectangleGeometry(picture.Viewport, 0, 0, picture.Transform))); all.Children.Add(part); } else if (s.Brush != null) all.Children.Add(new GeometryDrawing(s.Brush, null, s.Geometry));
            if (dots) all.Children.Add(new GeometryDrawing(pen.Brush, null, s.Geometry.GetWidenedPathGeometry(pen, 0.01, ToleranceType.Absolute))); else if (pen != null) all.Children.Add(new GeometryDrawing(null, pen, s.Geometry)); return all;
        }

        /// <summary>Where a page goes on the paper, and how large. A page made for this paper keeps its size.</summary>
        public static void Place(string kind, PageSize z, double paperW, double paperH, Rect area, out double k, out double x, out double y)
        {
            k = 1; x = y = 0; if (kind != "PowerPoint" && Math.Abs(z.W - paperW) < 8 && Math.Abs(z.H - paperH) < 8) return; k = Math.Min(area.Width / z.W, area.Height / z.H); if (kind != "PowerPoint") k = Math.Min(1, k); x = area.X + (area.Width - z.W * k) / 2; y = area.Y + (area.Height - z.H * k) / 2;
        }

        /// <summary>Has the document's own thread do something and waits for it. Null when printing was cancelled.</summary>
        T Wait<T>(Func<Document, Job, T> work) where T : class
        {
            T r = null; Exception wrong = null; var ready = new ManualResetEvent(false); var job = new Job(this, new object(), Job.Words, delegate(Document d, Job j) { try { r = work(d, j); } catch (Exception x) { wrong = x; } ready.Set(); }); doc.Post(job);
            while (!ready.WaitOne(100)) if (cancelled || doc.IsClosed) { cancelled = true; job.Cancel(); return null; } if (wrong is OperationCanceledException) return null; if (wrong != null) throw new DocumentException("Page could not be prepared for printing.", wrong); return r;
        }

        /// <summary>
        /// A piece of a page as the printer gets it. Empty pieces are left out. Black text becomes black dots, which keeps
        /// its edges sharp. Photos get half the resolution: printers mix their colours from dots anyway, and it saves a lot of data.
        /// </summary>
        public sealed class PrintTile
        {
            const int Size = 512, Band = 2048, Lap = 2; public BitmapSource Image; public Int32Rect Area; byte[] data; PixelFormat format; int line, wide, high;

            public static List<PrintTile> Of(Printing p, int page, int w, int h)
            {
                w = Math.Max(1, w); h = Math.Max(1, h); var all = new List<PrintTile>();
                for (int y = 0; y < h; y += Band) { int top = y; List<PrintTile> some = p.Wait(delegate(Document d, Job j) { return Part((Pdf.PdfDocument)d, page, w, h, top, j.IsCancelled, ref p.spare); }); if (some == null) return null; all.AddRange(some); }
                return all;
            }

            /// <summary>The pieces of one band of a page that has w by h dots as a whole. Pieces overlap a little, so that no gaps can show between them.</summary>
            public static List<PrintTile> Part(Pdf.PdfDocument d, int page, int w, int h, int top, Func<bool> cancelled, ref uint[] spare)
            {
                int high = Math.Min(Band + Lap, h - top); Surface s = d.Render(page, Session.View(d.GetPageSize(page), 0, w, h), 0, top, w, high, cancelled, true, spare); spare = s.P; var all = new List<PrintTile>();
                for (int y = 0; y < high && y < Band; y += Size) for (int x = 0; x < w; x += Size) all.Add(new PrintTile { Area = new Int32Rect(x, y, Math.Min(Size + Lap, w - x), Math.Min(Size + Lap, high - y)) });
                Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, delegate(PrintTile t) { t.Fill(s.P, w); });
                var r = new List<PrintTile>(); foreach (PrintTile t in all) if (t.Finish()) { t.Area.Y += top; r.Add(t); } return r;
            }

            /// <summary>Turns a part of a picture into the form that prints best. All pieces keep their full size, so that lines go on straight from one to the next.</summary>
            public void Fill(uint[] px, int stride)
            {
                int x0 = Area.X, y0 = Area.Y, w = Area.Width, h = Area.Height, tone = 0, same = 0, faint = 0; bool empty = true, colour = false;
                for (int y = 0; y < h; y++)
                {
                    int o = (y0 + y) * stride + x0; uint last = 0xFFFFFF; for (int x = 0; x < w; x++)
                    {
                        uint c = px[o + x] & 0xFFFFFF; if (c == last) same++; last = c; if (c == 0xFFFFFF) continue; empty = false; if (c == 0) continue; int R = (int)(c >> 16), G = (int)(c >> 8 & 255), B = (int)(c & 255); if (Math.Abs(R - G) > 3 || Math.Abs(G - B) > 3) { colour = true; continue; }
                        // Soft dots without a dark one next to them belong to very fine lines. They would vanish without grey.
                        if (G >= 128 && G < 235 && !HasDark(px, stride, x0 + x, y0 + y)) faint++;
                        // Grey with grey on all sides is a tone, not the soft edge of a black letter.
                        if (x > 0 && y > 0 && x < w - 1 && y < h - 1 && Tone(c) && Tone(px[o + x - 1]) && Tone(px[o + x + 1]) && Tone(px[o + x - stride]) && Tone(px[o + x + stride])) tone++;
                    }
                }
                if (empty) return; bool photo = same < w * (long)h * 3 / 4;
                if (!colour && tone < 12 && faint < 4)
                {
                    line = (w + 7) / 8; wide = w; high = h; format = PixelFormats.BlackWhite; var bits = new byte[line * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if ((px[(y0 + y) * stride + x0 + x] >> 8 & 255) >= 128) bits[y * line + (x >> 3)] |= (byte)(128 >> (x & 7)); data = bits;
                }
                else
                {
                    int k = photo ? 2 : 1, hw = (w + k - 1) / k, hh = (h + k - 1) / k, bpp = colour ? 3 : 1; line = (hw * bpp + 3) & ~3; var d = new byte[line * hh];
                    for (int y = 0; y < hh; y++) for (int x = 0; x < hw; x++)
                    {
                        int R = 0, G = 0, B = 0, n = 0; for (int v = 0; v < k; v++) for (int u = 0; u < k; u++) { int xx = x * k + u, yy = y * k + v; if (xx >= w || yy >= h) continue; uint c = px[(y0 + yy) * stride + x0 + xx]; R += (int)(c >> 16 & 255); G += (int)(c >> 8 & 255); B += (int)(c & 255); n++; }
                        int o = y * line + x * bpp; if (colour) { d[o] = (byte)((B + n / 2) / n); d[o + 1] = (byte)((G + n / 2) / n); d[o + 2] = (byte)((R + n / 2) / n); } else d[o] = (byte)((G + n / 2) / n);
                    }
                    data = d; format = colour ? PixelFormats.Bgr24 : PixelFormats.Gray8; wide = hw; high = hh; Area.Width = hw * k; Area.Height = hh * k;
                }
            }

            /// <summary>Makes the picture on the thread that works for the document. False when the piece is empty.</summary>
            public bool Finish() { if (data == null) return false; Image = BitmapSource.Create(wide, high, 96, 96, format, null, data, line); Image.Freeze(); data = null; return true; }

            static bool HasDark(uint[] px, int stride, int x, int y)
            {
                int high = px.Length / stride; for (int v = Math.Max(0, y - 1); v <= Math.Min(high - 1, y + 1); v++) for (int u = Math.Max(0, x - 1); u <= Math.Min(stride - 1, x + 1); u++) if ((px[v * stride + u] >> 8 & 255) < 128) return true; return false;
            }

            /// <summary>Neither black nor white.</summary>
            static bool Tone(uint c) { uint g = c >> 8 & 255; return g > 6 && g < 0xFC; }
        }
    }
}
