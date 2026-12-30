using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TriView
{
    /// <summary>Shadows, glows, reflections and soft edges around a finished piece of a drawing.</summary>
    static class Effects
    {
        /// <summary>
        /// Wraps a node into the effects of an a:effectLst element. Everything is in the shape's own space;
        /// <paramref name="turn"/> is the linear part of the transform from there to the page, needed for
        /// shadows that keep their direction when the shape is turned.
        /// </summary>
        public static Node Apply(Node n, Rect box, Styled list, Mat turn)
        {
            if (list == null || list.E == null || list.E.Kids.Count == 0 || n == null) return n;
            n = new Once(n); El soft = list.E.K("a:softEdge"), shadow = list.E.K("a:outerShdw") ?? list.E.K("a:prstShdw"), glow = list.E.K("a:glow"), inner = list.E.K("a:innerShdw"), refl = list.E.K("a:reflection"); var g = new Group(); Node body = n;
            if (soft != null) { double r = Num.Length(soft.A("rad"), Num.Emu, 0); if (r > 0.2) body = new SoftNode(n, box, r); }
            if (shadow != null && soft == null || shadow != null)
            {
                double blur = Num.Length(shadow.A("blurRad"), Num.Emu, 0), dist = Num.Length(shadow.A("dist"), Num.Emu, 0), dir = shadow.Dbl("dir", 0) / 60000 * Math.PI / 180, sx = Picture.Fraction(shadow.A("sx"), 1), sy = Picture.Fraction(shadow.A("sy"), 1), kx = Math.Tan(shadow.Dbl("kx", 0) / 60000 * Math.PI / 180), ky = Math.Tan(shadow.Dbl("ky", 0) / 60000 * Math.PI / 180);
                double dx = dist * Math.Cos(dir), dy = dist * Math.Sin(dir); Mat inv;
                if (!shadow.Bool("rotWithShape", true) && new Mat(turn.A, turn.B, turn.C, turn.D, 0, 0).Invert(out inv)) { double x = inv.X(dx, dy), y = inv.Y(dx, dy); dx = x; dy = y; }
                // Scaling and skewing keep one point of the frame in its place.
                string a = shadow.A("algn", "b"); double ax = a == "tl" || a == "l" || a == "bl" ? box.Left : a == "tr" || a == "r" || a == "br" ? box.Right : box.X + box.Width / 2, ay = a == "tl" || a == "t" || a == "tr" ? box.Top : a == "bl" || a == "b" || a == "br" ? box.Bottom : box.Y + box.Height / 2;
                Mat m = Mat.Translate(-ax, -ay).Mul(new Mat(sx, ky, kx, sy, 0, 0)).Mul(Mat.Translate(ax + dx, ay + dy));
                var h = new Group { M = m }; h.Add(new ShadeNode(body, box, OfficeColor.Of(shadow, list.C, Color.FromArgb(100, 0, 0, 0)), blur * 0.5, 0)); g.Add(h);
            }
            if (glow != null) { double r = Num.Length(glow.A("rad"), Num.Emu, 0); if (r > 0.2) g.Add(new ShadeNode(body, box, OfficeColor.Of(glow, list.C, Colors.Gold), r * 0.35, r * 0.55)); }
            if (refl != null)
            {
                double sy = Picture.Fraction(refl.A("sy"), 1), dist = Num.Length(refl.A("dist"), Num.Emu, 0), a0 = Picture.Fraction(refl.A("stA"), 1), a1 = Picture.Fraction(refl.A("endA"), 0), p0 = Picture.Fraction(refl.A("stPos"), 0), p1 = Picture.Fraction(refl.A("endPos"), 1);
                if (sy < 0)
                {
                    var k = new GradientStopCollection { new GradientStop(Color.FromArgb(A(a0), 0, 0, 0), p0), new GradientStop(Color.FromArgb(A(a1), 0, 0, 0), Math.Max(p0, p1)) }; if (p1 < 1) k.Add(new GradientStop(Color.FromArgb(A(a1), 0, 0, 0), 1));
                    var b = new LinearGradientBrush(k, new Point(0, box.Bottom), new Point(0, box.Top)) { MappingMode = BrushMappingMode.Absolute }; b.Freeze();
                    var h = new Group { M = new Mat(1, 0, 0, -1, 0, 2 * box.Bottom + dist), Mask = b, HasText = false }; h.Add(new Silent(body)); g.Add(h);
                }
            }
            g.Add(body);
            if (inner != null)
            {
                double blur = Num.Length(inner.A("blurRad"), Num.Emu, 0), dist = Num.Length(inner.A("dist"), Num.Emu, 0), dir = inner.Dbl("dir", 0) / 60000 * Math.PI / 180;
                g.Add(new InnerNode(body, box, OfficeColor.Of(inner, list.C, Color.FromArgb(100, 0, 0, 0)), blur * 0.5, dist * Math.Cos(dir), dist * Math.Sin(dir)));
            }
            return g.Kids.Count == 1 ? g.Kids[0] : g;
        }

        static byte A(double v) { return (byte)Math.Round(255 * Math.Max(0, Math.Min(1, v))); }

        /// <summary>
        /// Remembers what it draws, because every effect needs the piece once more. Without this, groups with
        /// shadows inside of groups with shadows would double the work with every level.
        /// </summary>
        sealed class Once : Node
        {
            readonly Node n; Drawing d; public Once(Node n) { this.n = n; }
            public override void Draw(DrawingContext dc) { if (d == null) d = Group.Record(n); dc.DrawDrawing(d); }
            public override void Collect(Mat m, TextPage text, List<LinkArea> links) { n.Collect(m, text, links); }
        }

        /// <summary>Draws without reporting text or links a second time.</summary>
        sealed class Silent : Node { readonly Node n; public Silent(Node n) { this.n = n; } public override void Draw(DrawingContext dc) { n.Draw(dc); } }

        // ------------------------------------------------------------------ pictures of silhouettes

        /// <summary>Opacity of a node on a pixel grid.</summary>
        sealed class Silhouette { public int W, H; public byte[] A; public Rect Area; public double Scale; }

        static Silhouette Trace(Node n, Rect box, double margin)
        {
            Rect area = box; Drawing d = Group.Record(n); Rect b = d.Bounds; if (b.IsEmpty) return null;
            // Things far outside of the shape, such as long callout pointers, belong to it too.
            area.Union(new Rect(Math.Max(b.X, box.X - box.Width * 2 - 400), Math.Max(b.Y, box.Y - box.Height * 2 - 400), Math.Min(b.Width, box.Width * 5 + 800), Math.Min(b.Height, box.Height * 5 + 800))); area.Inflate(margin, margin);
            if (area.Width < 0.5 || area.Height < 0.5 || double.IsNaN(area.Width) || double.IsInfinity(area.Width)) return null;
            double s = Math.Min(1.5, Math.Sqrt(1.0e6 / (area.Width * area.Height))); int w = Math.Max(1, (int)Math.Ceiling(area.Width * s)), h = Math.Max(1, (int)Math.Ceiling(area.Height * s));
            if (w > 6000 || h > 6000) { s *= 6000.0 / Math.Max(w, h); w = Math.Max(1, (int)(area.Width * s)); h = Math.Max(1, (int)(area.Height * s)); }
            var v = new DrawingVisual(); using (DrawingContext dc = v.RenderOpen()) { dc.PushTransform(new MatrixTransform(s, 0, 0, s, -area.X * s, -area.Y * s)); dc.DrawDrawing(d); dc.Pop(); }
            var t = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); t.Render(v); var px = new byte[w * h * 4]; t.CopyPixels(px, w * 4, 0);
            var a = new byte[w * h]; for (int i = 0; i < a.Length; i++) a[i] = px[4 * i + 3];
            return new Silhouette { W = w, H = h, A = a, Area = new Rect(area.X, area.Y, w / s, h / s), Scale = s };
        }

        /// <summary>Three passes of a moving average come very close to a Gaussian blur.</summary>
        static void Blur(byte[] a, int w, int h, double sigma)
        {
            if (sigma < 0.2) return; int size = Math.Max(1, (int)Math.Round(Math.Sqrt(4 * sigma * sigma + 1))); if (size % 2 == 0) size++; int r = size / 2; if (r == 0) return;
            var line = new byte[Math.Max(w, h)];
            for (int pass = 0; pass < 3; pass++)
            {
                for (int y = 0; y < h; y++) Mean(a, y * w, 1, w, r, line);
                for (int x = 0; x < w; x++) Mean(a, x, w, h, r, line);
            }
        }

        static void Mean(byte[] a, int at, int step, int n, int r, byte[] line)
        {
            for (int i = 0; i < n; i++) line[i] = a[at + i * step];
            int sum = 0, size = 2 * r + 1; for (int i = 0; i < Math.Min(n, r); i++) sum += line[i];
            for (int i = 0; i < n; i++)
            {
                if (i + r < n) sum += line[i + r]; if (i - r - 1 >= 0) sum -= line[i - r - 1];
                a[at + i * step] = (byte)((sum + r) / size);
            }
        }

        /// <summary>Makes the silhouette fatter (positive) or thinner by a number of pixels.</summary>
        static void Grow(byte[] a, int w, int h, double by)
        {
            int r = (int)Math.Round(Math.Abs(by)); if (r == 0) return; bool more = by > 0; if (!more) for (int i = 0; i < a.Length; i++) a[i] = (byte)(255 - a[i]);
            // A blur followed by a steep curve moves the edge and keeps corners round.
            double sigma = r * 0.6; Blur(a, w, h, sigma); for (int i = 0; i < a.Length; i++) a[i] = (byte)Math.Min(255, Math.Max(0, (a[i] - 10) * 9));
            if (!more) for (int i = 0; i < a.Length; i++) a[i] = (byte)(255 - a[i]);
        }

        /// <summary>Lets the opacity rise from the edge of the silhouette to a depth of r pixels.</summary>
        static void Fade(byte[] a, int w, int h, double r)
        {
            // Squared distances to the outside, first along the columns, then along the rows.
            double far = r * r * 4 + 4; var d = new double[w * h]; int m = Math.Max(w, h) + 2; var f = new double[m]; var v = new int[m]; var z = new double[m + 1];
            for (int x = 0; x < w; x++)
            {
                double last = 1; for (int y = 0; y < h; y++) { last = a[y * w + x] < 64 ? 0 : last + 1; d[y * w + x] = Math.Min(far, last * last); } last = 1; for (int y = h - 1; y >= 0; y--) { last = a[y * w + x] < 64 ? 0 : last + 1; d[y * w + x] = Math.Min(d[y * w + x], last * last); }
            }
            for (int y = 0; y < h; y++)
            {
                f[0] = 0; f[w + 1] = 0; for (int x = 0; x < w; x++) f[x + 1] = d[y * w + x]; int k = 0; v[0] = 0; z[0] = double.NegativeInfinity; z[1] = double.PositiveInfinity;
                for (int q = 1; q < w + 2; q++) { double s; while ((s = (f[q] + (double)q * q - f[v[k]] - (double)v[k] * v[k]) / (2.0 * (q - v[k]))) <= z[k]) k--; k++; v[k] = q; z[k] = s; z[k + 1] = double.PositiveInfinity; }
                k = 0; for (int q = 1; q <= w; q++) { while (z[k + 1] < q) k++; double g = (q - v[k]) * (double)(q - v[k]) + f[v[k]], t = Math.Min(1, Math.Max(0, (Math.Sqrt(g) - 1) / r)); a[y * w + q - 1] = (byte)(255 * t * t * (3 - 2 * t)); }
            }
        }

        static BitmapSource Tint(Silhouette s, Color c)
        {
            var px = new byte[s.W * s.H * 4]; for (int i = 0; i < s.A.Length; i++) { int a = s.A[i] * c.A / 255; px[4 * i] = (byte)(c.B * a / 255); px[4 * i + 1] = (byte)(c.G * a / 255); px[4 * i + 2] = (byte)(c.R * a / 255); px[4 * i + 3] = (byte)a; }
            BitmapSource b = BitmapSource.Create(s.W, s.H, 96, 96, PixelFormats.Pbgra32, null, px, s.W * 4); b.Freeze(); return b;
        }

        /// <summary>The blurred silhouette of another node in one colour.</summary>
        sealed class ShadeNode : Node
        {
            readonly Node of; readonly Rect box; readonly Color c; readonly double sigma, grow; WeakReference made; Rect area;
            public ShadeNode(Node of, Rect box, Color c, double sigma, double grow) { this.of = of; this.box = box; this.c = c; this.sigma = sigma; this.grow = grow; }
            public override void Draw(DrawingContext dc)
            {
                if (c.A == 0) return; var b = made == null ? null : made.Target as BitmapSource;
                if (b == null)
                {
                    Silhouette s = Trace(of, box, 3 * sigma + grow + 2); if (s == null) return;
                    if (grow > 0) Grow(s.A, s.W, s.H, grow * s.Scale); Blur(s.A, s.W, s.H, sigma * s.Scale); b = Tint(s, c); area = s.Area; made = new WeakReference(b);
                }
                dc.DrawImage(b, area);
            }
        }

        sealed class InnerNode : Node
        {
            readonly Node of; readonly Rect box; readonly Color c; readonly double sigma, dx, dy;
            public InnerNode(Node of, Rect box, Color c, double sigma, double dx, double dy) { this.of = of; this.box = box; this.c = c; this.sigma = sigma; this.dx = dx; this.dy = dy; }
            public override void Draw(DrawingContext dc)
            {
                Silhouette s = Trace(of, box, 3 * sigma + Math.Max(Math.Abs(dx), Math.Abs(dy)) + 2); if (s == null) return; var inv = new byte[s.A.Length]; int ox = (int)Math.Round(dx * s.Scale), oy = (int)Math.Round(dy * s.Scale);
                for (int y = 0; y < s.H; y++) for (int x = 0; x < s.W; x++) { int u = x - ox, v = y - oy; inv[y * s.W + x] = u < 0 || v < 0 || u >= s.W || v >= s.H ? (byte)255 : (byte)(255 - s.A[v * s.W + u]); }
                Blur(inv, s.W, s.H, sigma * s.Scale); for (int i = 0; i < inv.Length; i++) s.A[i] = (byte)(inv[i] * s.A[i] / 255); dc.DrawImage(Tint(s, c), s.Area);
            }
        }

        /// <summary>Fades the content out towards its edges.</summary>
        sealed class SoftNode : Node
        {
            readonly Node of; readonly Rect box; readonly double r;
            public SoftNode(Node of, Rect box, double r) { this.of = of; this.box = box; this.r = r; }
            public override void Collect(Mat m, TextPage text, List<LinkArea> links) { of.Collect(m, text, links); }
            public override void Draw(DrawingContext dc)
            {
                Silhouette s = Trace(of, box, 2); if (s == null) { of.Draw(dc); return; }
                Fade(s.A, s.W, s.H, Math.Max(1, r * s.Scale)); var b = new ImageBrush(Tint(s, Colors.Black)) { ViewportUnits = BrushMappingMode.Absolute, Viewport = s.Area, Stretch = Stretch.Fill }; b.Freeze();
                dc.PushOpacityMask(b); of.Draw(dc); dc.Pop();
            }
        }
    }
}
