using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gdi = System.Drawing;

namespace TriView
{
    /// <summary>An element that describes formatting, with everything needed to understand it.</summary>
    sealed class Styled
    {
        public readonly El E; public readonly ColorContext C; public readonly string Part;
        public Styled(El e, ColorContext c, string part) { E = e; C = c; Part = part; }
    }

    /// <summary>Outline of a shape, put together from the theme, the layout and the shape itself.</summary>
    sealed class LineSpec
    {
        public double W = 9525 * Num.Emu; public Styled Fill; public string Dash = "solid", Cap = "flat", Compound = "sng", Join = "round"; public El Custom, Head, Tail; public double Miter = 8;

        public LineSpec Apply(Styled s)
        {
            if (s == null || s.E == null) return this;
            El e = s.E; if (e.Has("w")) W = Math.Max(0, Num.Length(e.A("w"), Num.Emu, W)); Cap = e.A("cap", Cap); Compound = e.A("cmpd", Compound);
            foreach (El k in e.Kids)
                switch (k.Name)
                {
                    case "a:noFill": case "a:solidFill": case "a:gradFill": case "a:pattFill": Fill = new Styled(k, s.C, s.Part); break;
                    case "a:prstDash": Dash = k.A("val", "solid"); Custom = null; break;
                    case "a:custDash": Custom = k; break;
                    case "a:round": Join = "round"; break;
                    case "a:bevel": Join = "bevel"; break;
                    case "a:miter": Join = "miter"; Miter = Math.Max(1, Picture.Fraction(k.A("lim"), 8)); break;
                    case "a:headEnd": Head = k; break;
                    case "a:tailEnd": Tail = k; break;
                }
            return this;
        }

        public bool Visible { get { return Fill != null && Fill.E.Name != "a:noFill"; } }
    }

    /// <summary>Turns descriptions of fills, lines and effects into things that can be drawn.</summary>
    sealed class ShapePainter
    {
        readonly Package pkg; readonly Dictionary<string, Picture> pictures = new Dictionary<string, Picture>(StringComparer.OrdinalIgnoreCase);
        public ShapePainter(Package pkg) { this.pkg = pkg; }

        public Picture Load(string part)
        {
            if (part == null) return null;
            lock (pictures) { Picture p; if (pictures.TryGetValue(part, out p)) return p; byte[] b = pkg.Bytes(part); return pictures[part] = b == null ? null : new Picture(b); }
        }

        /// <summary>The picture an a:blip element refers to, or null.</summary>
        public Picture Blip(El blip, string part)
        {
            if (blip == null || part == null) return null;
            Rel r = pkg.Rel(part, blip.A("r:embed") ?? blip.A("r:link")); return r == null || r.External ? null : Load(r.Target);
        }

        // ------------------------------------------------------------------ references into the theme

        /// <summary>What lies behind the shapes of a slide, for shapes that are cut out of it.</summary>
        public Func<Brush> Ground;

        public static Styled FillRef(El style, ColorContext c)
        {
            El r = style == null ? null : style.K("a:fillRef"); if (r == null) return null;
            int i = r.Int("idx", 0); List<El> l = i > 1000 ? c.Theme.Backgrounds : c.Theme.Fills; if (i > 1000) i -= 1000;
            if (i <= 0 || l.Count == 0) return null;
            return new Styled(l[Math.Min(i, l.Count) - 1], c.With(OfficeColor.Of(r, c, Colors.Black)), c.Theme.Part);
        }

        public static Styled LineRef(El style, ColorContext c)
        {
            El r = style == null ? null : style.K("a:lnRef"); int i = r == null ? 0 : r.Int("idx", 0); if (i <= 0 || c.Theme.Lines.Count == 0) return null;
            return new Styled(c.Theme.Lines[Math.Min(i, c.Theme.Lines.Count) - 1], c.With(OfficeColor.Of(r, c, Colors.Black)), c.Theme.Part);
        }

        public static Styled EffectRef(El style, ColorContext c)
        {
            El r = style == null ? null : style.K("a:effectRef"); int i = r == null ? 0 : r.Int("idx", 0); if (i <= 0 || c.Theme.Effects.Count == 0) return null;
            El e = c.Theme.Effects[Math.Min(i, c.Theme.Effects.Count) - 1].K("a:effectLst"); return e == null ? null : new Styled(e, c.With(OfficeColor.Of(r, c, Colors.Black)), c.Theme.Part);
        }

        public static El FillOf(El parent)
        {
            if (parent != null) foreach (El k in parent.Kids) switch (k.Name) { case "a:noFill": case "a:solidFill": case "a:gradFill": case "a:blipFill": case "a:pattFill": case "a:grpFill": case "p:blipFill": case "pic:blipFill": return k; }
            return null;
        }

        // ------------------------------------------------------------------ fills

        /// <param name="rot">Rotation of the shape in degrees, for gradients that do not turn with it.</param>
        public Brush Fill(Styled s, Rect box, double rot)
        {
            if (s == null || s.E == null) return null;
            switch (s.E.Name)
            {
                case "x:ground": return Ground == null ? null : Ground();
                case "a:solidFill": { El c = OfficeColor.Child(s.E); if (c == null) return null; Color v = OfficeColor.Resolve(c, s.C); return v.A == 0 ? null : Paints.Solid(v); }
                case "a:gradFill": return Gradient(s, box, rot);
                case "a:pattFill": return Pattern(s, box);
                case "a:blipFill": case "p:blipFill": case "pic:blipFill": return Blip(s, box);
            }
            return null;
        }

        /// <summary>One colour that stands for a fill, for places where nothing else is possible.</summary>
        public Color? AverageColor(Styled s)
        {
            if (s == null || s.E == null) return null;
            switch (s.E.Name)
            {
                case "a:solidFill": { El c = OfficeColor.Child(s.E); return c == null ? (Color?)null : OfficeColor.Resolve(c, s.C); }
                case "a:gradFill": { GradientStopCollection g = Stops(s); if (g.Count == 0) return null; double r = 0, gr = 0, b = 0, a = 0; foreach (GradientStop x in g) { r += x.Color.R; gr += x.Color.G; b += x.Color.B; a += x.Color.A; } int n = g.Count; return Color.FromArgb((byte)(a / n), (byte)(r / n), (byte)(gr / n), (byte)(b / n)); }
                case "a:pattFill": return OfficeColor.Of(s.E.K("a:bgClr"), s.C, Colors.White);
            }
            return null;
        }

        static GradientStopCollection Stops(Styled s)
        {
            var l = new List<GradientStop>(); El g = s.E.K("a:gsLst");
            if (g != null) foreach (El e in g.Ks("a:gs")) { El c = OfficeColor.Child(e); if (c != null) l.Add(new GradientStop(OfficeColor.Resolve(c, s.C), Math.Max(0, Math.Min(1, Picture.Fraction(e.A("pos"), 0))))); }
            // A stable sort: stops at the same place keep their order.
            for (int i = 1; i < l.Count; i++) for (int k = i; k > 0 && l[k].Offset < l[k - 1].Offset; k--) { GradientStop t = l[k]; l[k] = l[k - 1]; l[k - 1] = t; }
            return new GradientStopCollection(l);
        }

        static Brush Gradient(Styled s, Rect box, double rot)
        {
            GradientStopCollection stops = Stops(s); if (stops.Count == 0) return null; if (stops.Count == 1) return Paints.Solid(stops[0].Color);
            if (box.Width <= 0 || box.Height <= 0) box = new Rect(box.X, box.Y, Math.Max(0.01, box.Width), Math.Max(0.01, box.Height));
            bool turn = s.E.Bool("rotWithShape", true); double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2; Transform back = null;
            if (!turn && Math.Abs(rot % 360) > 0.01)
            {
                // The gradient stays upright: it covers the turned shape's bounds.
                double x0, y0, x1, y1; Mat m = Mat.Translate(-cx, -cy).Mul(Mat.Rotate(rot)).Mul(Mat.Translate(cx, cy)); m.Bounds(box.Left, box.Top, box.Right, box.Bottom, out x0, out y0, out x1, out y1);
                box = new Rect(x0, y0, x1 - x0, y1 - y0); back = new RotateTransform(-rot, cx, cy);
            }
            El path = s.E.K("a:path"), lin = s.E.K("a:lin"); GradientBrush b;
            if (path != null)
            {
                El f = path.K("a:fillToRect"); double l = f == null ? 0 : Picture.Fraction(f.A("l"), 0), t = f == null ? 0 : Picture.Fraction(f.A("t"), 0), r = f == null ? 0 : Picture.Fraction(f.A("r"), 0), bt = f == null ? 0 : Picture.Fraction(f.A("b"), 0);
                double fx = box.X + (l + (1 - r)) / 2 * box.Width, fy = box.Y + (t + (1 - bt)) / 2 * box.Height;
                if (path.A("path", "circle") == "circle")
                {
                    double rx = Math.Max(fx - box.Left, box.Right - fx), ry = Math.Max(fy - box.Top, box.Bottom - fy), d = Math.Max(0.01, Math.Sqrt(rx * rx + ry * ry));
                    b = new RadialGradientBrush(stops) { MappingMode = BrushMappingMode.Absolute, Center = new Point(fx, fy), GradientOrigin = new Point(fx, fy), RadiusX = d, RadiusY = d };
                }
                else return Rectangular(stops, box, l, t, r, bt, back);
            }
            else
            {
                double a = (lin == null ? 0 : lin.Dbl("ang", 0)) / 60000 * Math.PI / 180, dx = Math.Cos(a), dy = Math.Sin(a);
                if (lin != null && lin.Bool("scaled", false)) { dx *= box.Width; dy *= box.Height; double q = Math.Sqrt(dx * dx + dy * dy); if (q > 0) { dx /= q; dy /= q; } }
                double half = (Math.Abs(dx) * box.Width + Math.Abs(dy) * box.Height) / 2; double mx = box.X + box.Width / 2, my = box.Y + box.Height / 2;
                b = new LinearGradientBrush(stops, new Point(mx - dx * half, my - dy * half), new Point(mx + dx * half, my + dy * half)) { MappingMode = BrushMappingMode.Absolute };
            }
            if (back != null) b.Transform = back;
            b.Freeze(); return b;
        }

        static Color At(GradientStopCollection s, double t)
        {
            if (t <= s[0].Offset) return s[0].Color;
            for (int i = 1; i < s.Count; i++)
            {
                if (t > s[i].Offset) continue;
                double w = s[i].Offset - s[i - 1].Offset, k = w <= 0 ? 1 : (t - s[i - 1].Offset) / w; Color a = s[i - 1].Color, b = s[i].Color;
                return Color.FromArgb((byte)(a.A + (b.A - a.A) * k + 0.5), (byte)(a.R + (b.R - a.R) * k + 0.5), (byte)(a.G + (b.G - a.G) * k + 0.5), (byte)(a.B + (b.B - a.B) * k + 0.5));
            }
            return s[s.Count - 1].Color;
        }

        /// <summary>Gradient whose lines of equal colour are rectangles, as a small picture.</summary>
        static Brush Rectangular(GradientStopCollection stops, Rect box, double l, double t, double r, double b, Transform back)
        {
            double big = Math.Max(box.Width, box.Height); int w = Math.Max(2, (int)(256 * box.Width / big)), h = Math.Max(2, (int)(256 * box.Height / big)); var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double u = (x + 0.5) / w, v = (y + 0.5) / h, d = 0;
                    if (u < l && l > 0) d = Math.Max(d, (l - u) / l); if (u > 1 - r && r > 0) d = Math.Max(d, (u - 1 + r) / r); if (v < t && t > 0) d = Math.Max(d, (t - v) / t); if (v > 1 - b && b > 0) d = Math.Max(d, (v - 1 + b) / b);
                    Color c = At(stops, d); int i = (y * w + x) * 4; px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = c.A;
                }
            BitmapSource s = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4); s.Freeze();
            var br = new ImageBrush(s) { ViewportUnits = BrushMappingMode.Absolute, Viewport = box, Stretch = Stretch.Fill }; if (back != null) br.Transform = back; br.Freeze(); return br;
        }

        static readonly Dictionary<string, Gdi.Drawing2D.HatchStyle> hatches = new Dictionary<string, Gdi.Drawing2D.HatchStyle>
        {
            { "pct5", Gdi.Drawing2D.HatchStyle.Percent05 }, { "pct10", Gdi.Drawing2D.HatchStyle.Percent10 }, { "pct20", Gdi.Drawing2D.HatchStyle.Percent20 }, { "pct25", Gdi.Drawing2D.HatchStyle.Percent25 }, { "pct30", Gdi.Drawing2D.HatchStyle.Percent30 }, { "pct40", Gdi.Drawing2D.HatchStyle.Percent40 }, { "pct50", Gdi.Drawing2D.HatchStyle.Percent50 }, { "pct60", Gdi.Drawing2D.HatchStyle.Percent60 }, { "pct70", Gdi.Drawing2D.HatchStyle.Percent70 }, { "pct75", Gdi.Drawing2D.HatchStyle.Percent75 }, { "pct80", Gdi.Drawing2D.HatchStyle.Percent80 }, { "pct90", Gdi.Drawing2D.HatchStyle.Percent90 },
            { "horz", Gdi.Drawing2D.HatchStyle.Horizontal }, { "vert", Gdi.Drawing2D.HatchStyle.Vertical }, { "ltHorz", Gdi.Drawing2D.HatchStyle.LightHorizontal }, { "ltVert", Gdi.Drawing2D.HatchStyle.LightVertical }, { "dkHorz", Gdi.Drawing2D.HatchStyle.DarkHorizontal }, { "dkVert", Gdi.Drawing2D.HatchStyle.DarkVertical }, { "narHorz", Gdi.Drawing2D.HatchStyle.NarrowHorizontal }, { "narVert", Gdi.Drawing2D.HatchStyle.NarrowVertical }, { "dashHorz", Gdi.Drawing2D.HatchStyle.DashedHorizontal }, { "dashVert", Gdi.Drawing2D.HatchStyle.DashedVertical }, { "cross", Gdi.Drawing2D.HatchStyle.Cross },
            { "dnDiag", Gdi.Drawing2D.HatchStyle.ForwardDiagonal }, { "upDiag", Gdi.Drawing2D.HatchStyle.BackwardDiagonal }, { "ltDnDiag", Gdi.Drawing2D.HatchStyle.LightDownwardDiagonal }, { "ltUpDiag", Gdi.Drawing2D.HatchStyle.LightUpwardDiagonal }, { "dkDnDiag", Gdi.Drawing2D.HatchStyle.DarkDownwardDiagonal }, { "dkUpDiag", Gdi.Drawing2D.HatchStyle.DarkUpwardDiagonal }, { "wdDnDiag", Gdi.Drawing2D.HatchStyle.WideDownwardDiagonal }, { "wdUpDiag", Gdi.Drawing2D.HatchStyle.WideUpwardDiagonal }, { "dashDnDiag", Gdi.Drawing2D.HatchStyle.DashedDownwardDiagonal }, { "dashUpDiag", Gdi.Drawing2D.HatchStyle.DashedUpwardDiagonal }, { "diagCross", Gdi.Drawing2D.HatchStyle.DiagonalCross },
            { "smCheck", Gdi.Drawing2D.HatchStyle.SmallCheckerBoard }, { "lgCheck", Gdi.Drawing2D.HatchStyle.LargeCheckerBoard }, { "smGrid", Gdi.Drawing2D.HatchStyle.SmallGrid }, { "lgGrid", Gdi.Drawing2D.HatchStyle.LargeGrid }, { "dotGrid", Gdi.Drawing2D.HatchStyle.DottedGrid }, { "smConfetti", Gdi.Drawing2D.HatchStyle.SmallConfetti }, { "lgConfetti", Gdi.Drawing2D.HatchStyle.LargeConfetti }, { "horzBrick", Gdi.Drawing2D.HatchStyle.HorizontalBrick }, { "diagBrick", Gdi.Drawing2D.HatchStyle.DiagonalBrick }, { "solidDmnd", Gdi.Drawing2D.HatchStyle.SolidDiamond }, { "openDmnd", Gdi.Drawing2D.HatchStyle.OutlinedDiamond }, { "dotDmnd", Gdi.Drawing2D.HatchStyle.DottedDiamond },
            { "plaid", Gdi.Drawing2D.HatchStyle.Plaid }, { "sphere", Gdi.Drawing2D.HatchStyle.Sphere }, { "weave", Gdi.Drawing2D.HatchStyle.Weave }, { "divot", Gdi.Drawing2D.HatchStyle.Divot }, { "shingle", Gdi.Drawing2D.HatchStyle.Shingle }, { "wave", Gdi.Drawing2D.HatchStyle.Wave }, { "trellis", Gdi.Drawing2D.HatchStyle.Trellis }, { "zigZag", Gdi.Drawing2D.HatchStyle.ZigZag },
        };
        static readonly Dictionary<string, bool[]> tiles = new Dictionary<string, bool[]>();

        static bool[] Tile(string name)
        {
            lock (tiles)
            {
                bool[] t; if (tiles.TryGetValue(name, out t)) return t;
                t = new bool[64]; Gdi.Drawing2D.HatchStyle st; if (!hatches.TryGetValue(name, out st)) st = Gdi.Drawing2D.HatchStyle.Percent50;
                using (var bmp = new Gdi.Bitmap(8, 8, Gdi.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (Gdi.Graphics g = Gdi.Graphics.FromImage(bmp)) using (var b = new Gdi.Drawing2D.HatchBrush(st, Gdi.Color.Black, Gdi.Color.White)) g.FillRectangle(b, 0, 0, 8, 8);
                    for (int y = 0; y < 8; y++) for (int x = 0; x < 8; x++) t[y * 8 + x] = bmp.GetPixel(x, y).R < 128;
                }
                return tiles[name] = t;
            }
        }

        static Brush Pattern(Styled s, Rect box)
        {
            Color f = OfficeColor.Of(s.E.K("a:fgClr"), s.C, Colors.Black), b = OfficeColor.Of(s.E.K("a:bgClr"), s.C, Colors.White); return Hatch(s.E.A("prst", "pct50"), f, b, box.X, box.Y);
        }

        public static Brush Hatch(string name, Color f, Color b, double x0, double y0)
        {
            bool[] t = Tile(name); var g = new StreamGeometry();
            using (StreamGeometryContext c = g.Open())
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        if (!t[y * 8 + x]) continue; int e = x; while (e + 1 < 8 && t[y * 8 + e + 1]) e++;
                        c.BeginFigure(new Point(x, y), true, true); c.PolyLineTo(new[] { new Point(e + 1, y), new Point(e + 1, y + 1), new Point(x, y + 1) }, false, false); x = e;
                    }
            g.Freeze(); var d = new DrawingGroup(); d.Children.Add(new GeometryDrawing(Paints.Solid(b), null, new RectangleGeometry(new Rect(0, 0, 8, 8)))); d.Children.Add(new GeometryDrawing(Paints.Solid(f), null, g));
            var br = new DrawingBrush(d) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(x0, y0, 8, 8), ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 8, 8), Stretch = Stretch.Fill }; br.Freeze(); return br;
        }

        static Rect Inset(Rect b, El e)
        {
            if (e == null) return b;
            double l = Picture.Fraction(e.A("l"), 0) * b.Width, t = Picture.Fraction(e.A("t"), 0) * b.Height, r = Picture.Fraction(e.A("r"), 0) * b.Width, d = Picture.Fraction(e.A("b"), 0) * b.Height;
            return new Rect(b.X + l, b.Y + t, Math.Max(0.01, b.Width - l - r), Math.Max(0.01, b.Height - t - d));
        }

        Brush Blip(Styled s, Rect box)
        {
            El blip = s.E.K("a:blip"); Picture p = Blip(blip, s.Part); if (p == null || p.Bad) return null; ImageSource img = p.Get(blip, s.C); if (img == null) return null;
            El src = s.E.K("a:srcRect"), tile = s.E.K("a:tile"), st = s.E.K("a:stretch"); Rect view = Inset(new Rect(0, 0, 1, 1), src);
            var b = new ImageBrush(img) { ViewboxUnits = BrushMappingMode.RelativeToBoundingBox, Viewbox = view, ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
            if (tile != null)
            {
                double sx = Picture.Fraction(tile.A("sx"), 1), sy = Picture.Fraction(tile.A("sy"), 1), w = Math.Max(0.5, p.Width * view.Width * Math.Abs(sx)), h = Math.Max(0.5, p.Height * view.Height * Math.Abs(sy)); string a = tile.A("algn", "tl"), f = tile.A("flip", "none");
                double x = box.X, y = box.Y; if (a == "t" || a == "ctr" || a == "b") x += (box.Width - w) / 2; else if (a == "tr" || a == "r" || a == "br") x += box.Width - w; if (a == "l" || a == "ctr" || a == "r") y += (box.Height - h) / 2; else if (a == "bl" || a == "b" || a == "br") y += box.Height - h;
                b.Viewport = new Rect(x + Num.Length(tile.A("tx"), Num.Emu, 0), y + Num.Length(tile.A("ty"), Num.Emu, 0), w, h); b.TileMode = f == "x" ? TileMode.FlipX : f == "y" ? TileMode.FlipY : f == "xy" ? TileMode.FlipXY : TileMode.Tile;
            }
            else b.Viewport = Inset(box, st == null ? null : st.K("a:fillRect"));
            El am = blip.K("a:alphaModFix"); if (am != null) b.Opacity = Math.Max(0, Math.Min(1, Picture.Fraction(am.A("amt"), 1)));
            RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.HighQuality); b.Freeze(); return b;
        }

        // ------------------------------------------------------------------ lines

        static readonly Dictionary<string, double[]> dashes = new Dictionary<string, double[]>
        {
            { "dot", new double[] { 1, 3 } }, { "dash", new double[] { 4, 3 } }, { "lgDash", new double[] { 8, 3 } }, { "dashDot", new double[] { 4, 3, 1, 3 } }, { "lgDashDot", new double[] { 8, 3, 1, 3 } }, { "lgDashDotDot", new double[] { 8, 3, 1, 3, 1, 3 } },
            { "sysDash", new double[] { 3, 1 } }, { "sysDot", new double[] { 1, 1 } }, { "sysDashDot", new double[] { 3, 1, 1, 1 } }, { "sysDashDotDot", new double[] { 3, 1, 1, 1, 1, 1 } },
        };

        public Pen Line(LineSpec l, Rect box, double rot)
        {
            if (l == null || !l.Visible) return null; Brush b = Fill(l.Fill, box, rot); if (b == null) return null;
            PenLineCap cap = l.Cap == "rnd" ? PenLineCap.Round : l.Cap == "sq" ? PenLineCap.Square : PenLineCap.Flat;
            var p = new Pen(b, Math.Max(0.35, l.W)) { StartLineCap = cap, EndLineCap = cap, DashCap = cap, LineJoin = l.Join == "miter" ? PenLineJoin.Miter : l.Join == "bevel" ? PenLineJoin.Bevel : PenLineJoin.Round, MiterLimit = Math.Max(1, l.Miter) };
            double[] d = null;
            if (l.Custom != null) { var v = new List<double>(); foreach (El e in l.Custom.Ks("a:ds")) { v.Add(Picture.Fraction(e.A("d"), 1)); v.Add(Picture.Fraction(e.A("sp"), 1)); } if (v.Count > 0) d = v.ToArray(); }
            else dashes.TryGetValue(l.Dash, out d);
            if (d != null) { d = (double[])d.Clone(); if (cap != PenLineCap.Flat) for (int i = 0; i + 1 < d.Length; i += 2) { double k = Math.Min(1, d[i]); d[i] -= k; d[i + 1] += k; } p.DashStyle = new DashStyle(d, 0); }
            p.Freeze(); return p;
        }

        /// <summary>Fill for letters. Gradients extend over each piece of text.</summary>
        public Brush TextFill(El e, ColorContext c)
        {
            Brush b = Fill(new Styled(e, c, c.Theme.Part), new Rect(0, 0, 1, 1), 0); var g = b as GradientBrush; if (g == null || g.MappingMode != BrushMappingMode.Absolute) return b;
            g = g.Clone(); g.MappingMode = BrushMappingMode.RelativeToBoundingBox; g.Freeze(); return g;
        }
        public Pen TextOutline(El e, ColorContext c) { var l = new LineSpec { Join = "round" }; l.Apply(new Styled(e, c, c.Theme.Part)); return Line(l, new Rect(0, 0, 100, 24), 0); }

        // ------------------------------------------------------------------ whole shapes

        static readonly Brush lighten = Paints.Solid(Color.FromArgb(102, 255, 255, 255)), lightenLess = Paints.Solid(Color.FromArgb(51, 255, 255, 255)), darken = Paints.Solid(Color.FromArgb(102, 0, 0, 0)), darkenLess = Paints.Solid(Color.FromArgb(51, 0, 0, 0));

        /// <summary>The filled and outlined geometry.</summary>
        public Group Shape(ShapeOutline o, Styled fill, LineSpec line, Rect box, double rot)
        {
            var g = new Group(); Brush b = Fill(fill, box, rot); Pen pen = Line(line, box, rot); Add(g, o, b, pen, line); return g;
        }

        public void Add(Group g, ShapeOutline o, Brush b, Pen pen, LineSpec line)
        {
            foreach (ShapePath p in o.Paths)
            {
                if (p.P.IsEmpty) continue; bool fills = b != null && p.Fill != "none"; Pen q = p.Stroke ? pen : null; PathData d = p.P; if (!fills && q == null) continue;
                List<Node> ends = null; if (q != null && line != null && (line.Head != null || line.Tail != null)) { d = d.Transform(Mat.Identity); ends = Arrows(d, line, q); }
                Geometry geo = TextFace.PathGeometryOf(d, Mat.Identity, false);
                bool dbl = q != null && line != null && line.Compound != "sng" && q.Thickness >= 2;
                Brush over = !fills ? null : p.Fill == "lighten" ? lighten : p.Fill == "lightenLess" ? lightenLess : p.Fill == "darken" ? darken : p.Fill == "darkenLess" ? darkenLess : null;
                if (fills && ends != null) { g.Add(new ShapeNode(TextFace.PathGeometryOf(p.P, Mat.Identity, false), b, null)); fills = false; }
                if (over != null) { if (fills) g.Add(new ShapeNode(geo, b, null)); g.Add(new ShapeNode(geo, over, null)); fills = false; }
                if (dbl) { if (fills) g.Add(new ShapeNode(geo, b, null)); g.Add(new ShapeNode(Doubled(geo, q, line.Compound), q.Brush, null)); }
                else if (fills || q != null) g.Add(new ShapeNode(geo, fills ? b : null, q));
                if (ends != null) foreach (Node n in ends) g.Add(n);
            }
        }

        static Geometry Doubled(Geometry g, Pen p, string kind)
        {
            Pen outer = p.Clone(), inner = p.Clone(); double w = p.Thickness; inner.Thickness = kind == "tri" ? w * 0.6 : w / 3; inner.StartLineCap = inner.EndLineCap = PenLineCap.Flat; if (inner.DashStyle != null && inner.DashStyle.Dashes.Count > 0) inner.DashStyle = DashStyles.Solid;
            if (kind == "thickThin" || kind == "thinThick")
            {
                // The gap lies to one side of the middle: inside of the shape, or outside of it.
                Pen a = inner.Clone(), b = inner.Clone(); a.Thickness = w * 0.6; b.Thickness = w * 0.2; Geometry gap = Geometry.Combine(Geometry.Combine(g.GetWidenedPathGeometry(a), g.GetWidenedPathGeometry(b), GeometryCombineMode.Exclude, null), g, kind == "thickThin" ? GeometryCombineMode.Intersect : GeometryCombineMode.Exclude, null), all = Geometry.Combine(g.GetWidenedPathGeometry(outer), gap, GeometryCombineMode.Exclude, null); all.Freeze(); return all;
            }
            Geometry r = Geometry.Combine(g.GetWidenedPathGeometry(outer), g.GetWidenedPathGeometry(inner), GeometryCombineMode.Exclude, null);
            if (kind == "tri") { inner.Thickness = w * 0.25; r = Geometry.Combine(r, g.GetWidenedPathGeometry(inner), GeometryCombineMode.Union, null); }
            r.Freeze(); return r;
        }

        // ------------------------------------------------------------------ arrow heads

        static double SizeOf(string s, bool open) { return s == "sm" ? (open ? 3.5 : 2) : s == "lg" ? (open ? 6 : 5) : open ? 4.5 : 3; }

        /// <summary>Draws the ends of open lines and shortens the lines so that they do not show through.</summary>
        static List<Node> Arrows(PathData d, LineSpec l, Pen pen)
        {
            var r = new List<Node>(); double w = Math.Max(pen.Thickness, 2 * Num.Pt * 0.99);
            for (int i = 0, pt = 0; i < d.OpCount; )
            {
                // One figure after the other: ops from i to e, coordinates from pt on.
                int e = i + 1, end = pt + 2; bool closed = false; while (e < d.OpCount && d.Ops[e] != PathData.Move) { closed |= d.Ops[e] == PathData.Close; end += d.Ops[e] == PathData.Line ? 2 : d.Ops[e] == PathData.Quad ? 4 : d.Ops[e] == PathData.Cubic ? 6 : 0; e++; }
                if (!closed && e > i + 1) { if (l.Tail != null) End(d, e - 1, end, false, l.Tail, w, pen, r); if (l.Head != null) End(d, i + 1, pt, true, l.Head, w, pen, r); }
                i = e; pt = end;
            }
            return r;
        }

        static void End(PathData d, int op, int pt, bool start, El kind, double w, Pen pen, List<Node> r)
        {
            string type = kind.A("type", "none"); if (type == "none") return; bool open = type == "arrow", centered = type == "diamond" || type == "oval";
            double wide = SizeOf(kind.A("w", "med"), open) * w, len = SizeOf(kind.A("len", "med"), open) * w; double[] p = d.Pts; int n = d.Ops[op] == PathData.Line ? 1 : d.Ops[op] == PathData.Quad ? 2 : 3;
            // Control points of the outermost piece, beginning at the tip.
            var c = new Point[n + 1]; for (int k = 0; k <= n; k++) { int at = start ? pt + 2 * k : pt - 2 - 2 * k; c[k] = new Point(p[at], p[at + 1]); }
            Point tip = c[0]; double back = type == "stealth" ? len * 0.6 : open ? pen.Thickness * 0.6 : centered ? 0 : len * 0.95, reach = Math.Max(len, 0.01), total = 0; Point prev = tip; double tc = 0; bool cut = back <= 0;
            for (int k = 1; k <= 64; k++) { double u = k / 64.0; Point q = Bezier(c, u); total = (q - tip).Length; if (!cut && total >= back) { cut = true; tc = u; } if (total >= reach) { prev = q; break; } prev = q; }
            Vector dir = tip - prev; if (dir.Length < 1e-6) dir = c.Length > 1 ? tip - c[n] : new Vector(1, 0); if (dir.Length < 1e-6) dir = new Vector(1, 0); dir.Normalize();
            if (n == 1) { if (back > 0) { Point q = tip - dir * Math.Min(back, (c[1] - tip).Length * 0.98); int at = start ? pt : pt - 2; p[at] = q.X; p[at + 1] = q.Y; } }
            else if (back > 0 && cut && tc < 1)
            {
                // The rest of the curve from tc on.
                var m = (Point[])c.Clone(); for (int a = 1; a <= n; a++) for (int k = 0; k <= n - a; k++) m[k] = new Point(m[k].X + (m[k + 1].X - m[k].X) * tc, m[k].Y + (m[k + 1].Y - m[k].Y) * tc);
                for (int k = 0; k <= n; k++) { int at = start ? pt + 2 * k : pt - 2 - 2 * k; p[at] = m[k].X; p[at + 1] = m[k].Y; }
            }
            var turn = new Mat(dir.X, dir.Y, -dir.Y, dir.X, tip.X, tip.Y); var g = new PathData(); double h = wide / 2; Pen q2 = null;
            switch (type)
            {
                case "triangle": g.MoveTo(0, 0); g.LineTo(-len, h); g.LineTo(-len, -h); g.ClosePath(); break;
                case "stealth": g.MoveTo(0, 0); g.LineTo(-len, h); g.LineTo(-len * 0.6, 0); g.LineTo(-len, -h); g.ClosePath(); break;
                case "diamond": g.MoveTo(len / 2, 0); g.LineTo(0, h); g.LineTo(-len / 2, 0); g.LineTo(0, -h); g.ClosePath(); break;
                case "oval": g.Ellipse(0, 0, len / 2, h); break;
                case "arrow": { double k = pen.Thickness / 2; g.MoveTo(-len + k, h - k); g.LineTo(-k, 0); g.LineTo(-len + k, -h + k); q2 = new Pen(pen.Brush, pen.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Miter }; q2.Freeze(); break; }
                default: return;
            }
            r.Add(new ShapeNode(TextFace.PathGeometryOf(g, turn, true), q2 == null ? pen.Brush : null, q2));
        }

        static Point Bezier(Point[] c, double t)
        {
            var m = (Point[])c.Clone(); int n = c.Length - 1; for (int a = 1; a <= n; a++) for (int k = 0; k <= n - a; k++) m[k] = new Point(m[k].X + (m[k + 1].X - m[k].X) * t, m[k].Y + (m[k + 1].Y - m[k].Y) * t); return m[0];
        }

        /// <summary>A picture inside a frame of any shape. Returns null if the picture is missing.</summary>
        public Node PictureIn(El blipFill, string part, ColorContext c, Rect box, Geometry frame)
        {
            El blip = blipFill == null ? null : blipFill.K("a:blip"); Picture p = Blip(blip, part); if (p == null) return blip == null || blip.A("r:embed") == null && blip.A("r:link") == null ? null : new MissingNode(box);
            if (blipFill.K("a:tile") != null) { Brush b = Blip(new Styled(blipFill, c, part), box); return b == null ? null : new ShapeNode(frame ?? Box(box), b, null); }
            El src = blipFill.K("a:srcRect"), st = blipFill.K("a:stretch"); Rect to = Inset(box, st == null ? null : st.K("a:fillRect")), full = to; bool cropped = false;
            if (src != null)
            {
                double l = Picture.Fraction(src.A("l"), 0), t = Picture.Fraction(src.A("t"), 0), r = Picture.Fraction(src.A("r"), 0), b = Picture.Fraction(src.A("b"), 0), w = 1 - l - r, h = 1 - t - b;
                if (w > 0.0001 && h > 0.0001) { full = new Rect(to.X - l / w * to.Width, to.Y - t / h * to.Height, to.Width / w, to.Height / h); cropped = l > 0 || t > 0 || r > 0 || b > 0; }
            }
            var g = new Group(); Geometry clip = frame; if (clip == null && cropped) clip = Box(to); g.Clip = clip; g.Add(new PictureNode(p, blip, c, full)); El am = blip.K("a:alphaModFix"); if (am != null) g.Opacity = Math.Max(0, Math.Min(1, Picture.Fraction(am.A("amt"), 1)));
            return g;
        }

        public static Geometry Box(Rect r) { var g = new RectangleGeometry(r); g.Freeze(); return g; }
    }

    sealed class MissingNode : Node
    {
        readonly Rect r; public MissingNode(Rect r) { this.r = r; }
        public override void Draw(DrawingContext dc) { Missing.Paint(dc, r); }
    }
}
