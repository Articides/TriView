using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TriView.App
{
    /// <summary>How the size of the pages follows the size of the window.</summary>
    enum Fit { Auto, Width, Page, Free }

    /// <summary>A position between two characters of the document.</summary>
    struct Spot
    {
        public int Page, Pos;
        public Spot(int page, int pos) { Page = page; Pos = pos; }
        public static bool operator <(Spot a, Spot b) { return a.Page < b.Page || a.Page == b.Page && a.Pos < b.Pos; }
        public static bool operator >(Spot a, Spot b) { return b < a; }
    }

    /// <summary>Something that was searched for and found.</summary>
    sealed class Hit { public int Page, From, To; public Rect Box; }

    /// <summary>Shows the pages of a document below each other: scrolling, zooming, selecting text, following links.</summary>
    sealed class PageView : FrameworkElement
    {
        public const double MinZoom = 0.1, MaxZoom = 10;
        const double Gap = 12, Edge = 16;
        const int MaxWhole = 8 << 20, MaxDraft = 2 << 20;       // pixels of a picture of a whole page; bigger pages are painted in parts
        const long Budget = 300L << 20;                         // bytes of pictures to keep

        /// <summary>A picture of a page or of a part of it.</summary>
        sealed class Shot
        {
            public BitmapSource Image; public int Page, W, H, Turn; public Int32Rect Part; public string Problem;
            public long Bytes { get { return Image == null ? 0 : 4L * Image.PixelWidth * Image.PixelHeight; } }
            public bool IsWhole { get { return Part.Width == W && Part.Height == H; } }
        }

        /// <summary>A page on the screen: the paper, a picture of any size, the sharp picture, and what is marked.</summary>
        sealed class Leaf : ContainerVisual
        {
            public readonly int Page; public readonly DrawingVisual Paper = new DrawingVisual(), Draft = new DrawingVisual(), Sharp = new DrawingVisual(), Marks = new DrawingVisual();
            public Leaf(int page) { Page = page; Children.Add(Paper); Children.Add(Draft); Children.Add(Sharp); Children.Add(Marks); RenderOptions.SetBitmapScalingMode(Draft, BitmapScalingMode.Linear); RenderOptions.SetBitmapScalingMode(Sharp, BitmapScalingMode.NearestNeighbor); }
        }

        readonly Session doc; readonly VisualCollection kids; readonly Dictionary<int, Leaf> leaves = new Dictionary<int, Leaf>();
        readonly Dictionary<int, Shot> whole = new Dictionary<int, Shot>(), detail = new Dictionary<int, Shot>(); readonly List<Shot> done = new List<Shot>(); readonly Dictionary<int, PageWords> words = new Dictionary<int, PageWords>();
        Rect[] place = new Rect[0]; double[] rowTop = new double[0], rowHigh = new double[0];
        double zoom = 1, left, top, dpi = 1, extentW, extentH; Fit fit = Fit.Auto; int turn, current, goal = -1; bool pairs, laid, asked;

        /// <summary>Position, zoom or layout changed.</summary>
        public event Action Moved;
        /// <summary>Another page is the current one.</summary>
        public event Action Turned;
        public event Action<LinkTarget> Followed; public event Action<LinkArea> Hovered; public event Action Selected;
        /// <summary>A small picture to show until the page is painted, or null.</summary>
        public Func<int, ImageSource> Preview;

        public PageView(Session doc)
        {
            this.doc = doc; kids = new VisualCollection(this); Focusable = true; FocusVisualStyle = null; ClipToBounds = true; UseLayoutRounding = true; SnapsToDevicePixels = true; InputMethod.SetIsInputMethodEnabled(this, false);
            pull = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Input, delegate { Pull(); }, Dispatcher); pull.Stop();
        }

        public Session Doc { get { return doc; } }
        public double Zoom { get { return zoom; } }
        public Fit Fit { get { return fit; } }
        public int Turn { get { return turn; } }
        public bool Pairs { get { return pairs; } }
        public int Current { get { return current; } }
        public int PageCount { get { return doc.Sizes.Length; } }
        public double OffsetX { get { return left; } }
        public double OffsetY { get { return top; } }
        public double ExtentWidth { get { return extentW; } }
        public double ExtentHeight { get { return extentH; } }

        protected override int VisualChildrenCount { get { return kids.Count; } }
        protected override Visual GetVisualChild(int i) { return kids[i]; }
        protected override HitTestResult HitTestCore(PointHitTestParameters p) { return new PointHitTestResult(this, p.HitPoint); }
        protected override Size MeasureOverride(Size s) { return new Size(double.IsInfinity(s.Width) ? 400 : s.Width, double.IsInfinity(s.Height) ? 400 : s.Height); }
        protected override void OnRender(DrawingContext dc) { dc.DrawRectangle(Look.Brush("Canvas"), null, new Rect(RenderSize)); }

        /// <summary>The colours of the program changed.</summary>
        public void Recolor() { InvalidateVisual(); foreach (Leaf f in leaves.Values) { DrawPaper(f); DrawMarks(f); } }

        // ------------------------------------------------------------------ layout

        double Snap(double v) { return Math.Round(v * dpi) / dpi; }
        static double Within(double v, double a, double b) { return v < a || double.IsNaN(v) ? a : v > b ? b : v; }
        int Per { get { return pairs ? 2 : 1; } }

        void Lay()
        {
            int n = doc.Sizes.Length, rows = (n + Per - 1) / Per; double vw = ActualWidth, vh = ActualHeight, gap = Snap(Gap), edge = Snap(Edge), widest = 0; place = new Rect[n]; rowTop = new double[rows]; rowHigh = new double[rows]; var wide = new double[rows];
            for (int i = 0; i < n; i++)
            {
                PageSize z = doc.Turned(i, turn); double w = Math.Max(1, Math.Round(z.W * zoom * dpi)) / dpi, h = Math.Max(1, Math.Round(z.H * zoom * dpi)) / dpi; int r = i / Per;
                place[i] = new Rect(0, 0, w, h); wide[r] += w + (i % Per > 0 ? gap : 0); rowHigh[r] = Math.Max(rowHigh[r], h); widest = Math.Max(widest, wide[r]);
            }
            double total = 2 * edge - gap; foreach (double h in rowHigh) total += h + gap; extentW = Math.Max(vw, widest + 2 * edge); extentH = Math.Max(vh, total);
            double y = edge + Snap(Math.Max(0, (vh - total) / 2));
            for (int r = 0; r < rows; r++)
            {
                rowTop[r] = y; double x = Snap((extentW - wide[r]) / 2); for (int i = r * Per; i < Math.Min(n, (r + 1) * Per); i++) { Rect p = place[i]; place[i] = new Rect(x, y + Snap((rowHigh[r] - p.Height) / 2), p.Width, p.Height); x += p.Width + gap; } y += rowHigh[r] + gap;
            }
            laid = true;
        }

        /// <summary>The zoom that makes the pages fit into the window.</summary>
        public double ZoomFor(Fit f)
        {
            if (f == Fit.Free) return zoom; double w = 1, h = 1; int n = doc.Sizes.Length;
            for (int r = 0; r < n; r += Per) { double rw = 0; for (int i = r; i < Math.Min(n, r + Per); i++) { PageSize z = doc.Turned(i, turn); rw += z.W; h = Math.Max(h, z.H); } w = Math.Max(w, rw); }
            double byWidth = Math.Max(40, ActualWidth - 2 * Edge - (pairs ? Gap : 0)) / w, byPage = Math.Min(byWidth, Math.Max(40, ActualHeight - 2 * Edge) / h);
            return Within(f == Fit.Width ? byWidth : f == Fit.Page || w > h ? byPage : Math.Min(byWidth, 1.25), MinZoom, MaxZoom);
        }

        /// <summary>Changes the layout while the point of the document at a point of the window stays where it is.</summary>
        void Rearrange(Point at, Action change)
        {
            int i = 0; double rx = 0.5, ry = 0, ox = 0, oy = 0; bool keep = laid && place.Length > 0; Halt();
            if (keep) { i = PageAt(at); Rect r = place[i]; double x = at.X + left - r.X, y = at.Y + top - r.Y; rx = Within(x / r.Width, 0, 1); ry = Within(y / r.Height, 0, 1); ox = x - rx * r.Width; oy = y - ry * r.Height; }
            change(); if (fit != Fit.Free) zoom = ZoomFor(fit); Lay();
            if (keep) { Rect r = place[i]; left = r.X + rx * r.Width + ox - at.X; top = r.Y + ry * r.Height + oy - at.Y; } Clamp(); Arrange(true);
        }

        void Clamp() { left = Snap(Within(left, 0, Math.Max(0, extentW - ActualWidth))); top = Snap(Within(top, 0, Math.Max(0, extentH - ActualHeight))); }

        protected override void OnRenderSizeChanged(SizeChangedInfo e)
        {
            base.OnRenderSizeChanged(e); if (ActualWidth < 1 || ActualHeight < 1) return; bool first = !laid; dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; Rearrange(new Point(ActualWidth / 2, 0), delegate { }); if (first && begin != null) { Action b = begin; begin = null; b(); }
        }

        protected override void OnDpiChanged(DpiScale was, DpiScale now) { base.OnDpiChanged(was, now); dpi = now.DpiScaleX; if (laid) Rearrange(new Point(ActualWidth / 2, 0), delegate { }); }

        Action begin;
        /// <summary>Runs an action once the size of the view is known.</summary>
        public void Begin(Action a) { if (laid) a(); else begin = a; }

        public void SetZoom(double z, Point at) { z = Within(z, MinZoom, MaxZoom); if (z == zoom && fit == Fit.Free) return; Rearrange(at, delegate { zoom = z; fit = Fit.Free; }); }
        public void SetZoom(double z) { SetZoom(z, new Point(ActualWidth / 2, ActualHeight / 3)); }
        public void SetFit(Fit f) { int p = current; Rearrange(new Point(ActualWidth / 2, 0), delegate { fit = f; }); if (f == Fit.Page) GoTo(p); }
        public void SetTurn(int t) { int p = current; Rearrange(new Point(ActualWidth / 2, 0), delegate { turn = t & 3; }); GoTo(p); }
        public void SetPairs(bool on) { int p = current; Rearrange(new Point(ActualWidth / 2, 0), delegate { pairs = on; }); GoTo(p); }

        static readonly double[] steps = { 0.1, 0.25, 0.33, 0.5, 0.67, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5, 6, 8, 10 };
        public void ZoomIn() { foreach (double s in steps) if (s > zoom * 1.01) { SetZoom(s); return; } }
        public void ZoomOut() { for (int i = steps.Length - 1; i >= 0; i--) if (steps[i] < zoom * 0.99) { SetZoom(steps[i]); return; } }

        // ------------------------------------------------------------------ position

        void Seen(out int first, out int last)
        {
            int n = place.Length; first = 0; last = -1; if (n == 0) return; int a = RowAt(top), b = RowAt(top + ActualHeight); first = a * Per; last = Math.Min(n - 1, (b + 1) * Per - 1);
            while (first < last && place[first].Bottom <= top) first++; while (last > first && place[last].Y >= top + ActualHeight) last--;
        }

        /// <summary>The last row that begins at or above a height.</summary>
        int RowAt(double y) { int a = 0, b = rowTop.Length - 1; while (a < b) { int m = (a + b + 1) / 2; if (rowTop[m] <= y) a = m; else b = m - 1; } return Math.Max(0, a); }

        /// <summary>The page at a point of the view, or the closest one.</summary>
        int PageAt(Point p)
        {
            double x = p.X + left, y = p.Y + top, best = double.MaxValue; int r = RowAt(y), found = 0;
            for (int i = Math.Max(0, (r - 1) * Per); i < Math.Min(place.Length, (r + 2) * Per); i++) { Rect q = place[i]; double dx = x < q.X ? q.X - x : x > q.Right ? x - q.Right : 0, dy = y < q.Y ? q.Y - y : y > q.Bottom ? y - q.Bottom : 0, d = dx * dx + dy * dy; if (d < best) { best = d; found = i; } }
            return found;
        }

        void Locate()
        {
            int a, b; Seen(out a, out b); double best = 0; int c = Math.Min(current, Math.Max(0, place.Length - 1));
            for (int i = a; i <= b; i++) { Rect r = place[i]; double v = (Math.Min(r.Bottom, top + ActualHeight) - Math.Max(r.Y, top)) / Math.Max(1, Math.Min(r.Height, ActualHeight)); if (v > best + 0.01) { best = v; c = i; } }
            if (goal >= a && goal <= b) c = goal; if (c != current) { current = c; if (Turned != null) Turned(); }
        }

        void MoveTo(double x, double y, bool byHand) { if (byHand) goal = -1; left = x; top = y; Clamp(); Arrange(false); }

        /// <summary>Scrolls at once, as for dragging the scroll bar.</summary>
        public void ScrollTo(double x, double y) { Halt(); MoveTo(x, y, true); }
        public void ScrollBy(double dx, double dy) { Halt(); MoveTo(left + dx, top + dy, true); }

        /// <summary>Goes to the top of a page, or to a height on it given in the page's own measure.</summary>
        public void GoTo(int page, double y = double.NaN, double x = double.NaN)
        {
            if (place.Length == 0) return; Halt(); page = Math.Max(0, Math.Min(place.Length - 1, page)); goal = page; Rect r = place[page]; double to = r.Y - Snap(Edge), at = left;
            if (r.Height + 2 * Edge < ActualHeight && !double.IsNaN(y)) y = double.NaN;      // the page is in view as a whole
            if (!double.IsNaN(y)) { Point p = Map(page).Transform(new Point(double.IsNaN(x) ? 0 : x, y)); if ((turn & 1) == 0) to = r.Y + p.Y - 24; if (extentW > ActualWidth + 1 && !double.IsNaN(x)) at = r.X + p.X - 24; }
            MoveTo(at, to, false); Locate();
        }

        /// <summary>Goes a number of pages, or rows of pages, forward or back.</summary>
        public void Step(int by) { int p = (current / Per + by) * Per; GoTo(p < 0 ? 0 : p); }

        /// <summary>Where the reader is: a page, and how much of it is above the window.</summary>
        public void GetPosition(out int page, out double offset) { page = PageAt(new Point(ActualWidth / 2, Edge)); offset = place.Length == 0 ? 0 : (top + Edge - place[page].Y) / place[page].Height; if (Math.Abs(offset) < 0.002) offset = 0; }
        public void SetPosition(int page, double offset) { if (place.Length == 0) return; Halt(); page = Math.Max(0, Math.Min(place.Length - 1, page)); goal = offset == 0 ? page : -1; MoveTo(left, place[page].Y - Snap(Edge) + offset * place[page].Height, false); Locate(); }

        public void SetLook(double z, Fit f, int turned, bool two) { Rearrange(new Point(ActualWidth / 2, 0), delegate { zoom = Within(z, MinZoom, MaxZoom); fit = f; turn = turned & 3; pairs = two; }); }

        /// <summary>Brings an area of a page into view if it is not.</summary>
        public void Reveal(int page, Rect box)
        {
            if (page >= place.Length) return; Rect b = Map(page).TransformBounds(box), r = place[page]; b.Offset(r.X, r.Y); double x = left, y = top; Halt();
            if (b.Y < top + 40 || b.Bottom > top + ActualHeight - 40) y = b.Y + b.Height / 2 - ActualHeight * 0.4; if (b.X < left + 10 || b.Right > left + ActualWidth - 10) x = b.X + b.Width / 2 - ActualWidth / 2; goal = page; MoveTo(x, y, false);
        }

        // Smooth scrolling: the view follows its aim a little faster the further it is behind.

        double aim, smooth; bool gliding; TimeSpan frame;

        public void Glide(double by)
        {
            if (!SystemParameters.ClientAreaAnimation) { ScrollBy(0, by); return; }
            if (!gliding) { gliding = true; smooth = aim = top; frame = TimeSpan.Zero; CompositionTarget.Rendering += Frame; } aim = Within(aim + by, 0, Math.Max(0, extentH - ActualHeight));
        }

        void Frame(object o, EventArgs e)
        {
            TimeSpan now = ((RenderingEventArgs)e).RenderingTime; if (now == frame) return; double dt = frame == TimeSpan.Zero ? 1 / 60.0 : Within((now - frame).TotalSeconds, 0.001, 0.1); frame = now;
            smooth += (aim - smooth) * (1 - Math.Exp(-dt * 17)); bool end = Math.Abs(aim - smooth) < 0.6; if (end) { smooth = aim; Halt(); } MoveTo(left, smooth, true);
        }

        void Halt() { if (gliding) { gliding = false; CompositionTarget.Rendering -= Frame; } }

        // ------------------------------------------------------------------ pages on the screen

        void Arrange(bool redraw)
        {
            int a, b; Seen(out a, out b); var gone = new List<int>(); foreach (int i in leaves.Keys) if (i < a || i > b) gone.Add(i);
            foreach (int i in gone) { kids.Remove(leaves[i]); leaves.Remove(i); }
            for (int i = a; i <= b; i++)
            {
                Leaf f; bool fresh = !leaves.TryGetValue(i, out f); if (fresh) { leaves[i] = f = new Leaf(i); kids.Add(f); } f.Offset = new Vector(place[i].X - left, place[i].Y - top); if (fresh || redraw) { DrawPaper(f); DrawImages(f); DrawMarks(f); }
            }
            Locate(); RequestSoon(); if (Moved != null) Moved();
        }

        void DrawPaper(Leaf f)
        {
            Rect r = place[f.Page]; double u = 1 / dpi, w = r.Width, h = r.Height; Brush s = Look.Brush("Shadow");
            using (DrawingContext dc = f.Paper.RenderOpen()) { for (int i = 1; i <= 3; i++) dc.DrawRoundedRectangle(s, null, new Rect(-i * u, (1 - i) * u, w + 2 * i * u, h + 2 * i * u), i * u, i * u); dc.DrawRectangle(Look.Brush("PageEdge"), null, new Rect(-u, -u, w + 2 * u, h + 2 * u)); dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h)); }
        }

        void Pixels(int page, out int w, out int h) { Rect r = place[page]; w = Math.Max(1, (int)Math.Round(r.Width * dpi)); h = Math.Max(1, (int)Math.Round(r.Height * dpi)); }

        void DrawImages(Leaf f)
        {
            Rect r = place[f.Page]; int w, h; Pixels(f.Page, out w, out h); Shot s, t; whole.TryGetValue(f.Page, out s); detail.TryGetValue(f.Page, out t); bool exact = s != null && s.Image != null && s.W == w && s.H == h && s.Turn == turn;
            using (DrawingContext dc = f.Draft.RenderOpen())
            {
                if (s == null) { ImageSource p = Preview == null ? null : Preview(f.Page); if (p != null) DrawTurned(dc, p, turn, r); }
                else if (s.Problem != null) { var ft = new FormattedText(s.Problem, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 14, Brushes.Gray, dpi) { MaxTextWidth = Math.Max(20, r.Width - 20), TextAlignment = TextAlignment.Center }; dc.DrawText(ft, new Point(10, Math.Max(0, r.Height / 2 - ft.Height / 2))); }
                else if (!exact) DrawTurned(dc, s.Image, turn - s.Turn, r);
            }
            using (DrawingContext dc = f.Sharp.RenderOpen())
            {
                if (exact) dc.DrawImage(s.Image, new Rect(0, 0, r.Width, r.Height));
                else if (t != null && t.Image != null && t.W == w && t.H == h && t.Turn == turn) dc.DrawImage(t.Image, new Rect(t.Part.X / dpi, t.Part.Y / dpi, t.Part.Width / dpi, t.Part.Height / dpi));
            }
        }

        /// <summary>Draws a picture that was made for another turn of the page.</summary>
        static void DrawTurned(DrawingContext dc, ImageSource image, int by, Rect r)
        {
            bool side = (by & 1) != 0; double w = side ? r.Height : r.Width, h = side ? r.Width : r.Height; Mat m = Session.View(new PageSize(w, h), by, r.Width, r.Height); dc.PushTransform(new MatrixTransform(m.A, m.B, m.C, m.D, m.E, m.F)); dc.DrawImage(image, new Rect(0, 0, w, h)); dc.Pop();
        }

        Int32Rect SeenPart(int page, int w, int h)
        {
            Rect r = place[page], v = Rect.Intersect(new Rect(left, top, ActualWidth, ActualHeight), r); if (v.IsEmpty || v.Width <= 0 || v.Height <= 0) return Int32Rect.Empty;
            int x0 = Math.Max(0, (int)Math.Floor((v.X - r.X) * dpi)), y0 = Math.Max(0, (int)Math.Floor((v.Y - r.Y) * dpi)), x1 = Math.Min(w, (int)Math.Ceiling((v.Right - r.X) * dpi)), y1 = Math.Min(h, (int)Math.Ceiling((v.Bottom - r.Y) * dpi)); return x1 > x0 && y1 > y0 ? new Int32Rect(x0, y0, x1 - x0, y1 - y0) : Int32Rect.Empty;
        }

        static bool Covers(Int32Rect a, Int32Rect b) { return a.X <= b.X && a.Y <= b.Y && a.X + a.Width >= b.X + b.Width && a.Y + a.Height >= b.Y + b.Height; }

        /// <summary>Whether everything in view is painted at its final sharpness.</summary>
        public bool IsSharp
        {
            get
            {
                if (!laid) return false; Drain(); int a, b; Seen(out a, out b); for (int i = a; i <= b; i++) { var l = new List<Job>(); Want(i, 0, false, l); if (l.Count > 0) return false; if (!words.ContainsKey(i)) return false; } return !asked;
            }
        }

        void Want(int page, int priority, bool ahead, List<Job> jobs)
        {
            int w, h; Pixels(page, out w, out h); Shot s, t; whole.TryGetValue(page, out s);
            if ((long)w * h <= MaxWhole) { if (s == null || s.W != w || s.H != h || s.Turn != turn) jobs.Add(Paint(page, w, h, new Int32Rect(0, 0, w, h), priority)); return; }
            if (s == null || s.Turn != turn) { double k = Math.Sqrt(MaxDraft / ((double)w * h)); int dw = Math.Max(1, (int)(w * k)), dh = Math.Max(1, (int)(h * k)); jobs.Add(Paint(page, dw, dh, new Int32Rect(0, 0, dw, dh), priority)); }
            if (ahead) return; Int32Rect v = SeenPart(page, w, h); if (v.IsEmpty || detail.TryGetValue(page, out t) && t.W == w && t.H == h && t.Turn == turn && Covers(t.Part, v)) return;
            int mx = Math.Max(128, v.Width * 3 / 10), my = Math.Max(128, v.Height * 3 / 10), x0 = Math.Max(0, v.X - mx), y0 = Math.Max(0, v.Y - my), x1 = Math.Min(w, v.X + v.Width + mx), y1 = Math.Min(h, v.Y + v.Height + my); jobs.Add(Paint(page, w, h, new Int32Rect(x0, y0, x1 - x0, y1 - y0), priority + 1));
        }

        Job Paint(int page, int w, int h, Int32Rect part, int priority)
        {
            int t = turn; string key = page + ":" + w + "x" + h + ":" + t + ":" + part;
            return new Job(this, key, priority, delegate(Document d, Job j)
            {
                var s = new Shot { Page = page, W = w, H = h, Turn = t, Part = part };
                try { s.Image = doc.Paint(d, page, t, w, h, part, j.IsCancelled); }
                catch (OperationCanceledException) { return; }
                catch (OutOfMemoryException) { GC.Collect(); s.Problem = "There is not enough memory to show this page."; }
                catch (Exception x) { Log.Write(x); s.Problem = "This page is damaged and cannot be shown."; }
                j.Give(delegate { lock (done) done.Add(s); Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Drain)); });
            });
        }

        void RequestSoon() { if (asked) return; asked = true; Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Request)); }

        bool hidden;

        /// <summary>
        /// Another file is in front. What was in view stays, so that it is there at once when somebody comes back; the other pictures
        /// go, or many open files would fill the memory. Returns the number of bytes.
        /// </summary>
        public long Hide()
        {
            if (hidden) return 0; hidden = true; doc.Replace(this, new List<Job>()); long sum = 0; var far = new List<int>();
            foreach (var x in whole) if (!leaves.ContainsKey(x.Key)) { far.Add(x.Key); sum += x.Value.Bytes; } foreach (int i in far) whole.Remove(i); return sum;
        }

        public void Unhide() { if (!hidden) return; hidden = false; RequestSoon(); }

        void Request()
        {
            asked = false; if (doc.IsClosed || !laid || hidden) return; Drain(); var jobs = new List<Job>(); int a, b, n = place.Length; Seen(out a, out b); for (int i = a; i <= b; i++) Want(i, Job.Page, false, jobs);
            for (int i = a; i <= b; i++) if (!words.ContainsKey(i)) jobs.Add(Read(i, Job.Words)); foreach (int i in new[] { b + 1, a - 1, b + 2 }) if (i >= 0 && i < n && b >= a) Want(i, Job.Ahead, true, jobs);
            var old = new List<int>(); foreach (int i in detail.Keys) if (i < a || i > b) old.Add(i); foreach (int i in old) detail.Remove(i); doc.Replace(this, jobs);
        }

        Job Read(int page, int priority)
        {
            return new Job(this, "words " + page, priority, delegate(Document d, Job j) { PageWords w = Session.WordsOf(d, page); j.Give(delegate { Dispatcher.BeginInvoke(new Action(delegate { Keep(page, w); })); }); });
        }

        void Keep(int page, PageWords w)
        {
            if (words.ContainsKey(page)) return; if (words.Count > 400) { var far = new List<int>(words.Keys); far.Sort(delegate(int x, int y) { return Math.Abs(y - current).CompareTo(Math.Abs(x - current)); }); for (int i = 0; i < 200; i++) words.Remove(far[i]); }
            words[page] = w; Leaf f; if (leaves.TryGetValue(page, out f)) DrawMarks(f); if (IsMouseOver && !IsMouseCaptured) Hover(Mouse.GetPosition(this));
        }

        /// <summary>Takes over the pictures that are ready.</summary>
        void Drain()
        {
            Shot[] l; lock (done) { if (done.Count == 0) return; l = done.ToArray(); done.Clear(); } if (doc.IsClosed) return;
            foreach (Shot s in l)
            {
                int w, h; Pixels(s.Page, out w, out h); bool exact = s.W == w && s.H == h && s.Turn == turn; Shot was;
                if (!s.IsWhole) { if (!exact) continue; detail[s.Page] = s; } else { if (!exact && whole.TryGetValue(s.Page, out was) && was.Turn == turn && (was.W == w || was.W >= s.W)) continue; whole[s.Page] = s; if (exact) detail.Remove(s.Page); }
                Leaf f; if (leaves.TryGetValue(s.Page, out f)) DrawImages(f);
            }
            long sum = 0; foreach (Shot s in whole.Values) sum += s.Bytes; foreach (Shot s in detail.Values) sum += s.Bytes;
            while (sum > Budget) { int far = -1; foreach (int i in whole.Keys) if (!leaves.ContainsKey(i) && (far < 0 || Math.Abs(i - current) > Math.Abs(far - current))) far = i; if (far < 0) break; sum -= whole[far].Bytes; whole.Remove(far); }
        }

        // ------------------------------------------------------------------ marks: selected text and what was found

        /// <summary>Everything that was found, by page.</summary>
        public Dictionary<int, List<Hit>> Hits; public Hit Chosen;

        public void ShowMarks() { foreach (Leaf f in leaves.Values) DrawMarks(f); }

        /// <summary>From the page's own measure to its place on the screen, relative to the corner of the page.</summary>
        Matrix2 Map(int page) { Rect r = place[page]; return new Matrix2(Session.View(doc.Sizes[page], turn, r.Width, r.Height)); }

        struct Matrix2
        {
            readonly Mat m; public Matrix2(Mat m) { this.m = m; }
            public Point Transform(Point p) { return new Point(m.X(p.X, p.Y), m.Y(p.X, p.Y)); }
            public Rect TransformBounds(Rect r) { double a, b, c, d; m.Bounds(r.Left, r.Top, r.Right, r.Bottom, out a, out b, out c, out d); return new Rect(a, b, c - a, d - b); }
            public Point Back(Point p) { Mat i; return m.Invert(out i) ? new Point(i.X(p.X, p.Y), i.Y(p.X, p.Y)) : new Point(); }
        }

        void DrawMarks(Leaf f)
        {
            using (DrawingContext dc = f.Marks.RenderOpen())
            {
                PageWords w; if (!words.TryGetValue(f.Page, out w)) return; Matrix2 m = Map(f.Page); List<Hit> l;
                if (Hits != null && Hits.TryGetValue(f.Page, out l)) foreach (Hit h in l) Fill(dc, m, w.Text.Quads(h.From, h.To), Look.Brush(h == Chosen ? "MarkNow" : "Mark"));
                Spot a, b; if (Selection(out a, out b) && f.Page >= a.Page && f.Page <= b.Page) Fill(dc, m, w.Text.Quads(f.Page == a.Page ? a.Pos : 0, f.Page == b.Page ? b.Pos : int.MaxValue), Look.Brush("MarkText"));
            }
        }

        static void Fill(DrawingContext dc, Matrix2 m, List<Quad> quads, Brush brush)
        {
            if (quads.Count == 0) return; var g = new StreamGeometry { FillRule = FillRule.Nonzero };
            using (StreamGeometryContext c = g.Open())
                for (int i = 0; i < quads.Count; i++)
                {
                    Quad q = quads[i]; if (i + 1 < quads.Count) Join(ref q, quads[i + 1]);
                    c.BeginFigure(m.Transform(new Point(q.X0, q.Y0)), true, true); c.LineTo(m.Transform(new Point(q.X1, q.Y1)), false, false); c.LineTo(m.Transform(new Point(q.X2, q.Y2)), false, false); c.LineTo(m.Transform(new Point(q.X3, q.Y3)), false, false);
                }
            g.Freeze(); dc.DrawGeometry(brush, null, g);
        }

        /// <summary>Closes the gap to the next word of the same line.</summary>
        static void Join(ref Quad q, Quad n)
        {
            double dx = q.X1 - q.X0, dy = q.Y1 - q.Y0, w = Math.Sqrt(dx * dx + dy * dy), high = Math.Sqrt((q.X3 - q.X0) * (q.X3 - q.X0) + (q.Y3 - q.Y0) * (q.Y3 - q.Y0)); if (w < 1e-6 || high < 1e-6) return; dx /= w; dy /= w;
            double gx = n.X3 - q.X2, gy = n.Y3 - q.Y2, along = gx * dx + gy * dy, off = Math.Abs(-gx * dy + gy * dx); if (along <= 0 || along > high * 1.5 || off > high * 0.3) return; q.X1 += dx * along; q.Y1 += dy * along; q.X2 += dx * along; q.Y2 += dy * along;
        }

        // ------------------------------------------------------------------ selecting text

        Spot from0, from1, to0, to1; bool hasSelection, selecting; int unit; Point pressed; LinkArea pressedLink; readonly DispatcherTimer pull;

        /// <summary>The selected text, from the first to the last character.</summary>
        public bool Selection(out Spot a, out Spot b) { a = from0 < to0 ? from0 : to0; b = from1 > to1 ? from1 : to1; return hasSelection && a < b; }
        public bool HasSelection { get { Spot a, b; return Selection(out a, out b); } }

        public void ClearSelection() { if (!hasSelection) return; hasSelection = false; ShowMarks(); if (Selected != null) Selected(); }
        public void SelectAll() { hasSelection = true; from0 = from1 = new Spot(0, 0); to0 = to1 = new Spot(PageCount - 1, int.MaxValue); ShowMarks(); if (Selected != null) Selected(); }

        Point ToPage(int page, Point p) { Rect r = place[page]; return Map(page).Back(new Point(p.X + left - r.X, p.Y + top - r.Y)); }

        bool SpotAt(Point p, out Spot s, out bool inside)
        {
            s = new Spot(); inside = false; if (place.Length == 0) return false; int i = PageAt(p); PageWords w; if (!words.TryGetValue(i, out w)) return false;
            Point q = ToPage(i, p); int pos = w.Text.HitTest(q.X, q.Y, out inside); s = new Spot(i, Math.Max(0, pos)); return true;
        }

        void Span(Spot s, out Spot a, out Spot b)
        {
            a = b = s; PageWords w; if (unit < 2 || !words.TryGetValue(s.Page, out w)) return; int x, y; if (unit == 2) w.Text.Word(s.Pos, out x, out y); else w.Text.Line(s.Pos, out x, out y); a = new Spot(s.Page, x); b = new Spot(s.Page, y);
        }

        void Extend(Point p) { Spot s; bool inside; if (!SpotAt(p, out s, out inside)) return; Span(s, out to0, out to1); hasSelection = true; ShowMarks(); }

        LinkArea LinkAt(Point p)
        {
            if (place.Length == 0) return null; int i = PageAt(p); Rect r = place[i]; if (!r.Contains(p.X + left, p.Y + top)) return null; PageWords w; if (!words.TryGetValue(i, out w)) return null;
            Point q = ToPage(i, p); for (int k = w.Links.Count - 1; k >= 0; k--) { LinkArea l = w.Links[k]; if (q.X >= l.X && q.X <= l.X + l.W && q.Y >= l.Y && q.Y <= l.Y + l.H) return l; } return null;
        }

        /// <summary>The link under the mouse, or null.</summary>
        public LinkArea LinkUnderMouse() { return IsMouseOver ? LinkAt(Mouse.GetPosition(this)) : null; }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e); Focus(); Halt(); e.Handled = true; Point p = e.GetPosition(this); Press(p, e.ClickCount, (Keyboard.Modifiers & ModifierKeys.Shift) != 0); if (pressedLink != null || selecting) CaptureMouse();
        }

        /// <summary>The left button goes down: on a link nothing happens before it goes up again.</summary>
        public void Press(Point p, int clicks, bool extend)
        {
            pressed = p; pressedLink = clicks == 1 && !extend ? LinkAt(p) : null; if (pressedLink != null) return; Spot s; bool inside; if (!SpotAt(p, out s, out inside)) { ClearSelection(); return; }
            selecting = true; if (extend && hasSelection) { Span(s, out to0, out to1); ShowMarks(); return; }
            unit = clicks < 2 ? 1 : clicks == 2 ? 2 : 3; if (unit > 1 && !inside) unit = 1; Span(s, out from0, out from1); to0 = from0; to1 = from1; hasSelection = true; ShowMarks(); if (Selected != null) Selected();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); Point p = e.GetPosition(this);
            if (IsMouseCaptured && panning) { MoveTo(panLeft - (p.X - pressed.X), panTop - (p.Y - pressed.Y), true); return; } if (!IsMouseCaptured) { Hover(p); return; } Drag(p);
        }

        /// <summary>The mouse moves while the left button is down.</summary>
        public void Drag(Point p)
        {
            if (pressedLink != null) { if ((p - pressed).Length < 5) return; pressedLink = null; Spot s; bool inside; if (!SpotAt(pressed, out s, out inside)) return; selecting = true; unit = 1; from0 = from1 = to0 = to1 = s; hasSelection = true; }
            if (!selecting) return; Extend(p); bool outside = p.Y < 0 || p.Y > ActualHeight || p.X < 0 && extentW > ActualWidth || p.X > ActualWidth && extentW > ActualWidth; if (outside && !pull.IsEnabled) pull.Start(); else if (!outside) pull.Stop();
        }

        /// <summary>Scrolls while text is being selected beyond the edge of the window.</summary>
        void Pull()
        {
            if (!IsMouseCaptured || !selecting) { pull.Stop(); return; } Point p = Mouse.GetPosition(this); double dy = p.Y < 0 ? p.Y : p.Y > ActualHeight ? p.Y - ActualHeight : 0, dx = p.X < 0 ? p.X : p.X > ActualWidth ? p.X - ActualWidth : 0; if (dx == 0 && dy == 0) { pull.Stop(); return; } MoveTo(left + dx * 0.4, top + Within(dy * 0.6, -200, 200), true); Extend(p);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { base.OnMouseLeftButtonUp(e); if (panning) return; Point p = e.GetPosition(this); e.Handled = true; Release(p); if (IsMouseCaptured) ReleaseMouseCapture(); }

        /// <summary>The left button goes up.</summary>
        public void Release(Point p)
        {
            pull.Stop(); LinkArea l = pressedLink; pressedLink = null; if (l != null) { ClearSelection(); if (LinkAt(p) == l && Followed != null) Followed(l.Target); return; }
            if (!selecting) return; selecting = false; if (!HasSelection) hasSelection = false; if (Selected != null) Selected();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); pull.Stop(); selecting = false; pressedLink = null; if (panning) { panning = false; Cursor = Cursors.Arrow; } }

        bool panning; double panLeft, panTop;

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e); if (e.ChangedButton == MouseButton.Right) Focus(); if (e.ChangedButton != MouseButton.Middle || IsMouseCaptured) return;
            Halt(); panning = true; pressed = e.GetPosition(this); panLeft = left; panTop = top; Cursor = Cursors.SizeAll; CaptureMouse(); e.Handled = true;
        }

        protected override void OnMouseUp(MouseButtonEventArgs e) { base.OnMouseUp(e); if (e.ChangedButton == MouseButton.Middle && panning) { ReleaseMouseCapture(); e.Handled = true; } }

        LinkArea hovered;

        void Hover(Point p)
        {
            LinkArea l = LinkAt(p); Spot s; bool inside = false; if (l == null) SpotAt(p, out s, out inside); Cursor want = l != null ? Cursors.Hand : inside ? Cursors.IBeam : Cursors.Arrow; if (Cursor != want) Cursor = want; if (l != hovered) { hovered = l; if (Hovered != null) Hovered(l); }
        }

        protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); if (hovered != null) { hovered = null; if (Hovered != null) Hovered(null); } }

        /// <summary>Collects the selected text in the background.</summary>
        public void GetSelectedText(Action<string> done)
        {
            Spot a, b; if (!Selection(out a, out b)) return;
            doc.Ask(null, "copy", Job.Page - 1, delegate(Document d, Job j)
            {
                var s = new StringBuilder(); for (int i = a.Page; i <= b.Page && !j.Cancelled; i++) { string t; try { t = d.GetText(i).Substring(i == a.Page ? a.Pos : 0, i == b.Page ? b.Pos : int.MaxValue); } catch (DocumentException) { continue; } if (s.Length > 0 && t.Length > 0) s.Append(Environment.NewLine); s.Append(t); } return s.ToString();
            }, done);
        }

        // ------------------------------------------------------------------ wheel and keys

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e); e.Handled = true; ModifierKeys k = Keyboard.Modifiers; if ((k & ModifierKeys.Control) != 0) { SetZoom(zoom * Math.Pow(1.0015, e.Delta), e.GetPosition(this)); return; }
            if ((k & ModifierKeys.Shift) != 0) { ScrollBy(-e.Delta, 0); return; } int lines = SystemParameters.WheelScrollLines; double by = -e.Delta / 120.0 * (lines < 0 ? ActualHeight - 40 : lines * 36);
            // A touchpad sends many small steps and needs no smoothing.
            if (Math.Abs(e.Delta) < 120) ScrollBy(0, by); else Glide(by);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e); ModifierKeys k = Keyboard.Modifiers; if (e.Handled || (k & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return; bool ctrl = (k & ModifierKeys.Control) != 0, shift = (k & ModifierKeys.Shift) != 0; e.Handled = Press(e.Key, ctrl, shift);
        }

        /// <summary>Handles the keys that move around in the document.</summary>
        public bool Press(Key key, bool ctrl, bool shift)
        {
            // When a page fills the window, the keys go from page to page.
            bool wide = extentW > ActualWidth + 1; double most = Math.Max(60, ActualHeight - 48), high = rowHigh.Length == 0 ? 0 : rowHigh[Math.Min(rowHigh.Length - 1, current / Per)] + 2 * Edge; bool single = high <= ActualHeight + 1 && high > ActualHeight * 0.6, slides = single && doc.Kind == "PowerPoint";
            switch (key)
            {
                case Key.Home: GoTo(0); return true;
                case Key.End: Halt(); MoveTo(left, extentH, true); return true;
                case Key.PageDown: if (ctrl || single) Step(1); else Glide(most); return true;
                case Key.PageUp: if (ctrl || single) Step(-1); else Glide(-most); return true;
                case Key.Space: if (ctrl) return false; if (single) Step(shift ? -1 : 1); else Glide(shift ? -most : most); return true;
                case Key.Down: if (ctrl) return false; if (slides) Step(1); else Glide(56); return true;
                case Key.Up: if (ctrl) return false; if (slides) Step(-1); else Glide(-56); return true;
                case Key.Right: if (ctrl) return false; if (wide) ScrollBy(56, 0); else Step(1); return true;
                case Key.Left: if (ctrl) return false; if (wide) ScrollBy(-56, 0); else Step(-1); return true;
            }
            return false;
        }
    }
}
