using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>
    /// Something on a page. Word pages and slides are trees of nodes that can be drawn at any size
    /// and also know their text and links. Measures are device independent pixels.
    /// </summary>
    abstract class Node
    {
        public abstract void Draw(DrawingContext dc);
        /// <summary>Reports text and links; m leads from the node's space to the page.</summary>
        public virtual void Collect(Mat m, TextPage text, List<LinkArea> links) { }
    }

    /// <summary>A set of nodes with a common transform, clip and opacity.</summary>
    sealed class Group : Node
    {
        public Mat M = Mat.Identity; public Geometry Clip; public double Opacity = 1; public Brush Mask;
        public LinkTarget Link; public string Tip; public Rect LinkArea = Rect.Empty;
        /// <summary>False for decoration whose text nobody wants to find or copy, such as watermarks.</summary>
        public bool HasText = true;
        public readonly List<Node> Kids = new List<Node>();

        public Group() { }
        public Group(double x, double y) { M = Mat.Translate(x, y); }
        public void Add(Node n) { if (n != null) Kids.Add(n); }

        public static bool Finite(Mat m)
        {
            double s = m.A + m.B + m.C + m.D + m.E + m.F;
            return !double.IsNaN(s) && !double.IsInfinity(s);
        }

        public override void Draw(DrawingContext dc)
        {
            if (Kids.Count == 0 || Opacity <= 0 || !Finite(M)) return;
            int n = 0;
            if (M.A != 1 || M.B != 0 || M.C != 0 || M.D != 1 || M.E != 0 || M.F != 0)
            {
                Transform t = M.A == 1 && M.B == 0 && M.C == 0 && M.D == 1 ? new TranslateTransform(M.E, M.F) : (Transform)new MatrixTransform(M.A, M.B, M.C, M.D, M.E, M.F);
                t.Freeze(); dc.PushTransform(t); n++;
            }
            if (Clip != null) { dc.PushClip(Clip); n++; }
            if (Opacity < 1) { dc.PushOpacity(Opacity); n++; }
            if (Mask != null) { dc.PushOpacityMask(Mask); n++; }
            foreach (Node k in Kids) k.Draw(dc);
            for (; n > 0; n--) dc.Pop();
        }

        public override void Collect(Mat m, TextPage text, List<LinkArea> links)
        {
            if (!Finite(M)) return;
            Mat t = M.Mul(m);
            foreach (Node k in Kids) k.Collect(t, HasText ? text : null, links);
            if (Link != null && links != null && !LinkArea.IsEmpty) links.Add(AreaOf(t, LinkArea, Link, Tip));
        }

        public static LinkArea AreaOf(Mat m, Rect r, LinkTarget target, string tip)
        {
            double x0, y0, x1, y1;
            m.Bounds(r.Left, r.Top, r.Right, r.Bottom, out x0, out y0, out x1, out y1);
            return new LinkArea { X = x0, Y = y0, W = x1 - x0, H = y1 - y0, Target = target, Tip = tip };
        }

        /// <summary>The scene as a drawing that every thread may use.</summary>
        public static Drawing Record(Node n)
        {
            var d = new DrawingGroup();
            using (DrawingContext dc = d.Open()) n.Draw(dc);
            d.Freeze();
            return d;
        }
    }

    /// <summary>A filled and/or outlined shape.</summary>
    sealed class ShapeNode : Node
    {
        readonly Geometry g; readonly Brush fill; readonly Pen pen;
        public ShapeNode(Geometry geometry, Brush fill, Pen pen) { g = geometry; this.fill = fill; this.pen = pen; }
        public override void Draw(DrawingContext dc) { dc.DrawGeometry(fill, pen, g); }
    }

    sealed class RectNode : Node
    {
        public Rect R; readonly Brush fill; readonly bool snap;

        /// <param name="snap">Align the edges with whole pixels, as for lines of tables.</param>
        public RectNode(double x, double y, double w, double h, Brush fill, bool snap) { R = new Rect(x, y, Math.Max(0, w), Math.Max(0, h)); this.fill = fill; this.snap = snap; }

        public override void Draw(DrawingContext dc)
        {
            if (R.Width <= 0 || R.Height <= 0) return;
            if (!snap) { dc.DrawRectangle(fill, null, R); return; }
            // A thin line is held at one side only; with both sides on whole pixels its width could become nothing.
            bool narrow = R.Width < 5, low = R.Height < 5; var g = new GuidelineSet(narrow ? new[] { R.Left } : new[] { R.Left, R.Right }, low ? new[] { R.Top } : new[] { R.Top, R.Bottom }); g.Freeze();
            dc.PushGuidelineSet(g); dc.DrawRectangle(fill, null, R); dc.Pop();
        }
    }

    sealed class LineNode : Node
    {
        readonly Point a, b; readonly Pen pen;
        public LineNode(double x0, double y0, double x1, double y1, Pen pen) { a = new Point(x0, y0); b = new Point(x1, y1); this.pen = pen; }
        public override void Draw(DrawingContext dc) { dc.DrawLine(pen, a, b); }
    }

    sealed class ImageNode : Node
    {
        readonly ImageSource image; readonly Rect r;
        public ImageNode(ImageSource image, Rect r) { this.image = image; this.r = r; }
        public override void Draw(DrawingContext dc) { dc.DrawImage(image, r); }
    }

    /// <summary>A finished drawing.</summary>
    sealed class DrawingNode : Node
    {
        readonly Drawing d;
        public DrawingNode(Drawing d) { this.d = d; }
        public override void Draw(DrawingContext dc) { dc.DrawDrawing(d); }
    }

    /// <summary>Text on one baseline in one font.</summary>
    sealed class GlyphNode : Node
    {
        public TextFace Face; public double Size, X, Y, ScaleX = 1; public Brush Fill; public Pen Outline;
        public ushort[] Gids; public double[] Advances;       // left to right as seen on the page, before ScaleX
        public Drawing Shaped;                                // drawn instead of glyphs, origin on the baseline (complex scripts)
        public string Text; public double[] Carets;           // logical order, relative to X
        public bool NewLine, Space; public LinkTarget Link; public string Tip;
        public double Ascent, Descent;
        public bool Upright;                                  // glyphs stand upright although the line is turned by 90 degrees

        public override void Draw(DrawingContext dc)
        {
            if (Shaped != null)
            {
                var t = new MatrixTransform(ScaleX, 0, 0, 1, X, Y); t.Freeze();
                dc.PushTransform(t); dc.DrawDrawing(Shaped); dc.Pop();
                return;
            }
            if (Gids == null || Gids.Length == 0 || Size <= 0 || Fill == null && Outline == null) return;
            if (Upright)
            {
                double x = 0;
                for (int i = 0; i < Gids.Length; i++)
                {
                    var one = new GlyphNode { Face = Face, Size = Size, Fill = Fill, Outline = Outline, Gids = new[] { Gids[i] }, Advances = new[] { Advances[i] } };
                    double w = Face.Advance(Gids[i]) * Size, c = X + x + Advances[i] / 2, m = Y - (0.88 - 0.5) * Size;
                    // Turn the glyph back by 90 degrees around its centre.
                    var t = new MatrixTransform(0, -1, 1, 0, c, m); t.Freeze();
                    dc.PushTransform(t); one.X = -w / 2; one.Y = (0.88 - 0.5) * Size; one.Draw(dc); dc.Pop();
                    x += Advances[i];
                }
                return;
            }
            int pushed = 0;
            if (ScaleX != 1) { var t = new MatrixTransform(ScaleX, 0, 0, 1, X, 0); t.Freeze(); dc.PushTransform(t); pushed++; }
            Point o = new Point(ScaleX != 1 ? 0 : X, Y);
            GlyphTypeface tf = Face.Typeface;
            List<ColorLayer[]> layers = Face.Font.HasColorGlyphs && Outline == null ? LayersOf() : null;
            if (layers != null) DrawColored(dc, tf, o, layers);
            else if (tf != null)
            {
                var run = new GlyphRun(tf, 0, false, Size, 1f, Gids, o, Advances, null, null, null, null, null, null);
                if (Outline == null) dc.DrawGlyphRun(Fill, run);
                else { Geometry g = run.BuildGeometry(); g.Freeze(); dc.DrawGeometry(Fill, Outline, g); }
            }
            else
            {
                double x = o.X; Pen pen = Outline;
                if (Face.FakeBold && pen == null && Fill != null) { pen = new Pen(Fill, 0.035); pen.Freeze(); }
                for (int i = 0; i < Gids.Length; i++)
                {
                    var t = new MatrixTransform(Size, 0, 0, Size, x, o.Y); t.Freeze();
                    dc.PushTransform(t); dc.DrawGeometry(Fill, pen == null || pen != Outline ? pen : Scaled(pen, 1 / Size), Face.Outline(Gids[i])); dc.Pop();
                    x += Advances[i];
                }
            }
            for (; pushed > 0; pushed--) dc.Pop();
        }

        static Pen Scaled(Pen p, double k) { Pen q = p.Clone(); q.Thickness *= k; q.Freeze(); return q; }

        List<ColorLayer[]> LayersOf()
        {
            List<ColorLayer[]> r = null;
            for (int i = 0; i < Gids.Length; i++)
            {
                ColorLayer[] l = Face.Font.ColorLayers(Gids[i]);
                if (l != null && r == null) { r = new List<ColorLayer[]>(); for (int k = 0; k < i; k++) r.Add(null); }
                if (r != null) r.Add(l);
            }
            return r;
        }

        void DrawColored(DrawingContext dc, GlyphTypeface tf, Point o, List<ColorLayer[]> layers)
        {
            double x = o.X;
            for (int i = 0; i < Gids.Length; i++)
            {
                ColorLayer[] l = layers[i] ?? new[] { new ColorLayer { Glyph = Gids[i], Foreground = true } };
                foreach (ColorLayer c in l)
                {
                    Brush b = c.Foreground ? Fill : Paints.Solid(Color.FromArgb(c.A, c.R, c.G, c.B));
                    if (tf != null) dc.DrawGlyphRun(b, new GlyphRun(tf, 0, false, Size, 1f, new[] { (ushort)c.Glyph }, new Point(x, o.Y), new[] { Advances[i] }, null, null, null, null, null, null));
                    else { var t = new MatrixTransform(Size, 0, 0, Size, x, o.Y); t.Freeze(); dc.PushTransform(t); dc.DrawGeometry(b, null, Face.Outline(c.Glyph)); dc.Pop(); }
                }
                x += Advances[i];
            }
        }

        public override void Collect(Mat m, TextPage text, List<LinkArea> links)
        {
            if (string.IsNullOrEmpty(Text)) return;
            double[] c = Carets;
            if (c == null) { c = new double[Text.Length + 1]; for (int i = 0; i < Text.Length; i++) c[i + 1] = c[i] + (i < Advances.Length ? Advances[i] * ScaleX : 0); }
            if (text != null) text.Add(new TextSpan { Text = Text, X = c, M = new Mat(1, 0, 0, 1, X, Y).Mul(m), Ascent = Ascent, Descent = Descent, NewLine = NewLine, Space = Space });
            if (Link != null && links != null)
            {
                double lo = Math.Min(c[0], c[c.Length - 1]), hi = Math.Max(c[0], c[c.Length - 1]);
                links.Add(Group.AreaOf(m, new Rect(X + lo, Y - Ascent, Math.Max(0, hi - lo), Ascent + Descent), Link, Tip));
            }
        }
    }

    /// <summary>Text that is only found by searching and copying because something else draws it.</summary>
    sealed class HiddenTextNode : Node
    {
        readonly TextSpan span;
        public HiddenTextNode(string text, double x, double y, double width, double ascent, double descent, bool newLine)
        {
            var c = new double[text.Length + 1];
            for (int i = 1; i <= text.Length; i++) c[i] = width * i / text.Length;
            span = new TextSpan { Text = text, X = c, M = Mat.Translate(x, y), Ascent = ascent, Descent = descent, NewLine = newLine };
        }
        public override void Draw(DrawingContext dc) { }
        public override void Collect(Mat m, TextPage text, List<LinkArea> links)
        {
            if (text != null) text.Add(new TextSpan { Text = span.Text, X = span.X, M = span.M.Mul(m), Ascent = span.Ascent, Descent = span.Descent, NewLine = span.NewLine });
        }
    }

    /// <summary>Shared frozen brushes and pens.</summary>
    static class Paints
    {
        static readonly Dictionary<Color, SolidColorBrush> solid = new Dictionary<Color, SolidColorBrush>();

        public static SolidColorBrush Solid(Color c)
        {
            lock (solid)
            {
                SolidColorBrush b;
                if (solid.TryGetValue(c, out b)) return b;
                b = new SolidColorBrush(c); b.Freeze();
                if (solid.Count > 4000) solid.Clear();
                return solid[c] = b;
            }
        }

        public static readonly Brush Black = Solid(Colors.Black), White = Solid(Colors.White);

        public static Pen Line(Brush b, double width, params double[] dashes)
        {
            var p = new Pen(b, width) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, DashCap = PenLineCap.Flat, LineJoin = PenLineJoin.Miter };
            if (dashes.Length > 0) p.DashStyle = new DashStyle(dashes, 0);
            p.Freeze();
            return p;
        }

        /// <summary>Colour from "RRGGBB", or the fallback.</summary>
        public static Color Hex(string s, Color fallback)
        {
            int v;
            if (s == null || s.Length != 6 || !int.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out v)) return fallback;
            return Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        }

        public static double Luminance(Color c) { return (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255; }
    }
}
