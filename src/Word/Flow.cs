using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TriView.Word
{
    /// <summary>One border line as given in the file, prepared for drawing.</summary>
    sealed class Edge
    {
        public string Style; public double Width, Space; public Color Color;
        /// <summary>Room the line takes, for double and triple lines all of them together.</summary>
        public double Total;

        public bool Same(Edge o) { return o != null && Style == o.Style && Width == o.Width && Space == o.Space && Color == o.Color; }
        public static bool Same(Edge a, Edge b) { return a == null ? b == null : a.Same(b); }
    }

    /// <summary>Shading and borders that the lines of one or more paragraphs share.</summary>
    sealed class ParaBox
    {
        public Brush Fill; public Edge Top, Bottom, Left, Right, Between, Bar; public double X0, X1;
        public bool Same(ParaBox o)
        {
            return o != null && Fill == o.Fill && Math.Abs(X0 - o.X0) < 0.01 && Math.Abs(X1 - o.X1) < 0.01 && Edge.Same(Top, o.Top) && Edge.Same(Bottom, o.Bottom) && Edge.Same(Left, o.Left) && Edge.Same(Right, o.Right) && Edge.Same(Between, o.Between);
        }
        public double Above { get { return Top == null ? 0 : Top.Space + Top.Total; } }
        public double Below { get { return Bottom == null ? 0 : Bottom.Space + Bottom.Total; } }
    }

    /// <summary>A heading or another paragraph that other parts of the document refer to.</summary>
    sealed class ParaInfo { public string StyleId, StyleName, Text; public int Outline = 9; public int Number = -1; }

    sealed class Note { public string Id; public bool End; public string Label; public List<Item> Items; public double Height; }

    /// <summary>A floating object with its place in the stacking order.</summary>
    sealed class Layer { public long Z; public Node N; }

    /// <summary>Something that cannot be split between pages: a line of text, a table row, a picture.</summary>
    sealed class Item
    {
        public double Top, Height;                         // in the area; the nodes' origin is the item's top left corner
        public Group Back = new Group(), Front = new Group(); public List<Layer> Behind, Above;       // text and what lies below and above it
        public ParaBox Box; public bool First, Last;
        public List<Note> Notes; public List<string> Marks; public ParaInfo Info; public ParaProps P;
        /// <summary>For the rows of a table that is split between pages.</summary>
        public bool Row, Line;
        public double Bottom { get { return Top + Height; } }
        public Item Moved(double top) { var i = (Item)MemberwiseClone(); i.Top = top; return i; }
        public void Add(Layer l, bool behind)
        {
            if (behind) { if (Behind == null) Behind = new List<Layer>(); Behind.Add(l); }
            else { if (Above == null) Above = new List<Layer>(); Above.Add(l); }
        }
    }

    /// <summary>An area that text has to flow around. Coordinates are those of the page or galley.</summary>
    sealed class Float
    {
        public double X0, Y0, X1, Y1; public bool TopBottom; public string Side = "bothSides";
        public Point[] Outline;          // for text that follows the contour

        /// <summary>Horizontal range that is taken between two heights; false when there is none.</summary>
        public bool Range(double y0, double y1, out double a, out double b)
        {
            a = X0; b = X1;
            if (y1 <= Y0 + 0.01 || y0 >= Y1 - 0.01) return false;
            if (Outline == null) return true;
            a = double.MaxValue; b = double.MinValue;
            for (int i = 0; i < Outline.Length; i++)
            {
                Point p = Outline[i], q = Outline[(i + 1) % Outline.Length];
                if (p.Y > q.Y) { Point t = p; p = q; q = t; }
                if (q.Y < y0 || p.Y > y1) continue;
                double t0 = q.Y - p.Y < 1e-9 ? 0 : Math.Max(0, (y0 - p.Y) / (q.Y - p.Y)), t1 = q.Y - p.Y < 1e-9 ? 1 : Math.Min(1, (y1 - p.Y) / (q.Y - p.Y));
                double xa = p.X + t0 * (q.X - p.X), xb = p.X + t1 * (q.X - p.X);
                a = Math.Min(a, Math.Min(xa, xb)); b = Math.Max(b, Math.Max(xa, xb));
            }
            return a <= b;
        }
    }

    /// <summary>A place that blocks are laid out into: the columns of the pages, a table cell, a header ...</summary>
    abstract class Host
    {
        public double Width; public double Y;
        public List<Item> Items = new List<Item>();
        public List<Float> Floats = new List<Float>();
        /// <summary>Position of the area on the page, needed for objects that are placed relative to it.</summary>
        public double AreaX, AreaY;
        public SectionProps Section; public int PageNumber;
        /// <summary>Counts areas, so that callers notice when one was left.</summary>
        public int Serial;
        /// <summary>True when the area begins because the previous one was full, not because of a manual break.</summary>
        public bool AfterFull;
        public ParaBlock Last; public ParaBox LastBox; public bool InTable, InHeader;
        public virtual bool CanBreak { get { return false; } }
        public virtual double Bottom { get { return double.PositiveInfinity; } }
        public virtual bool AtTop { get { return Items.Count == 0; } }
        public virtual void NextArea(bool full) { }
        public virtual void NextPage() { }
        public virtual object Save() { return null; }
        public virtual void Restore(object state) { }
        /// <summary>Whether the notes of an item can go on this page if the item ends at a height.</summary>
        public virtual bool NotesFit(List<Note> notes, double bottom) { return true; }
        public virtual void Add(Item i) { Items.Add(i); }
        public virtual Item RemoveLast() { Item i = Items[Items.Count - 1]; Items.RemoveAt(Items.Count - 1); return i; }

        /// <summary>Free stretches between two x positions at a height. Coordinates are relative to the area.</summary>
        public List<double> Segments(double y, double h, double x0, double x1)
        {
            var r = new List<double> { x0, x1 };
            if (Floats.Count == 0) return r;
            double top = y + AreaY, bottom = top + Math.Max(0.5, h);
            foreach (Float f in Floats)
            {
                double a, b;
                if (!f.Range(top, bottom, out a, out b)) continue;
                if (f.TopBottom) { if (b > x0 + AreaX && a < x1 + AreaX) return new List<double>(); continue; }
                a -= AreaX; b -= AreaX;
                if (b <= x0 || a >= x1) continue;
                if (f.Side == "left") b = double.MaxValue; else if (f.Side == "right") a = double.MinValue;
                else if (f.Side == "largest") { if (a - x0 >= x1 - b) b = double.MaxValue; else a = double.MinValue; }
                var n = new List<double>();
                for (int i = 0; i < r.Count; i += 2)
                {
                    if (b <= r[i] || a >= r[i + 1]) { n.Add(r[i]); n.Add(r[i + 1]); continue; }
                    if (a > r[i]) { n.Add(r[i]); n.Add(a); }
                    if (b < r[i + 1]) { n.Add(b); n.Add(r[i + 1]); }
                }
                r = n;
            }
            // Word does not squeeze text into gaps that are narrower than an inch.
            for (int i = r.Count - 2; i >= 0; i -= 2) if (r[i + 1] - r[i] < Math.Min(MinGap, (x1 - x0) * 0.98)) r.RemoveRange(i, 2);
            return r;
        }

        const double MinGap = 94;

        /// <summary>The next height at which a floating object ends.</summary>
        public double Below(double y)
        {
            double top = y + AreaY, best = double.MaxValue;
            foreach (Float f in Floats) if (f.Y1 > top + 0.01) { double a, b; if (f.Range(top, top + 0.5, out a, out b) || f.Outline != null && f.Y0 <= top) best = Math.Min(best, f.Y1); }
            if (best == double.MaxValue) foreach (Float f in Floats) if (f.Y1 > top + 0.01) best = Math.Min(best, f.Y1);
            return best == double.MaxValue ? y + 1 : Math.Max(y + 0.5, best - AreaY + 0.01);
        }

        /// <summary>Leaves the border box of the last paragraph unless the next one continues it.</summary>
        public void CloseBox(ParaBox next)
        {
            if (LastBox != null && !LastBox.Same(next)) Y += LastBox.Below;
            else if (LastBox != null && next != null && next.Between != null) Y += next.Between.Space * 2 + next.Between.Total;
            LastBox = null;
        }

        public double End() { CloseBox(null); return Y; }
    }

    /// <summary>An endless strip: the inside of a cell, a text box, a header or a footnote.</summary>
    sealed class Galley : Host
    {
        public Galley(double width, Host outer) { Width = width; if (outer != null) { Section = outer.Section; PageNumber = outer.PageNumber; InHeader = outer.InHeader; } }
    }

    /// <summary>Draws finished items.</summary>
    static class Commit
    {
        public static void All(List<Item> items, double x, double y, List<Layer> behind, Group back, Group front, List<Layer> above)
        {
            for (int i = 0; i < items.Count; )
            {
                ParaBox b = items[i].Box;
                if (b == null) { i++; continue; }
                int j = i;
                while (j + 1 < items.Count && b.Same(items[j + 1].Box)) j++;
                Decorate(b, items, i, j, x, y, back); i = j + 1;
            }
            foreach (Item it in items)
            {
                if (it.Behind != null) foreach (Layer l in it.Behind) behind.Add(Shift(l, x, y + it.Top));
                Put(back, it.Back, x, y + it.Top); Put(front, it.Front, x, y + it.Top);
                if (it.Above != null) foreach (Layer l in it.Above) above.Add(Shift(l, x, y + it.Top));
            }
        }

        static void Put(Group to, Group g, double x, double y) { if (g == null || g.Kids.Count == 0) return; var n = new Group(x, y); n.Kids.AddRange(g.Kids); to.Add(n); }
        static Layer Shift(Layer l, double x, double y) { var g = new Group(x, y); g.Add(l.N); return new Layer { Z = l.Z, N = g }; }

        /// <summary>Adds floating objects in their stacking order.</summary>
        public static void Stack(List<Layer> layers, Group to)
        {
            var l = new List<Layer>(layers); var index = new Dictionary<Layer, int>(); for (int i = 0; i < l.Count; i++) index[l[i]] = i;
            l.Sort(delegate(Layer a, Layer b) { int c = a.Z.CompareTo(b.Z); return c != 0 ? c : index[a].CompareTo(index[b]); });
            foreach (Layer x in l) to.Add(x.N);
        }

        static void Decorate(ParaBox b, List<Item> items, int from, int to, double x, double y, Group back)
        {
            double top = y + items[from].Top, bottom = y + items[to].Bottom, x0 = x + b.X0, x1 = x + b.X1;
            double st = b.Top == null || !items[from].First ? 0 : b.Top.Space, sb = b.Bottom == null || !items[to].Last ? 0 : b.Bottom.Space;
            double sl = b.Left == null ? 0 : b.Left.Space, sr = b.Right == null ? 0 : b.Right.Space;
            if (b.Fill != null) back.Add(new RectNode(x0 - sl, top - st, x1 - x0 + sl + sr, bottom - top + st + sb, b.Fill, true));
            double l = x0 - sl, r = x1 + sr, t = top - st, u = bottom + sb, wl = b.Left == null ? 0 : b.Left.Total, wr = b.Right == null ? 0 : b.Right.Total;
            double wt = b.Top == null ? 0 : b.Top.Total;
            if (b.Top != null) EdgePainter.Horizontal(back, b.Top, l - wl, r + wr, t - wt, true);
            if (b.Bottom != null) EdgePainter.Horizontal(back, b.Bottom, l - wl, r + wr, u, false);
            if (b.Left != null) EdgePainter.Vertical(back, b.Left, l - wl, t, u, true);
            if (b.Right != null) EdgePainter.Vertical(back, b.Right, r, t, u, false);
            if (b.Bar != null) EdgePainter.Vertical(back, b.Bar, l - wl - b.Bar.Total - b.Bar.Space, t, u, true);
            if (b.Between != null)
                for (int i = from + 1; i <= to; i++) if (items[i].First) EdgePainter.Horizontal(back, b.Between, l, r, (items[i - 1].Bottom + items[i].Top) / 2 + y - b.Between.Total / 2, true);
        }
    }

    /// <summary>Draws border lines in all the styles Word knows.</summary>
    static class EdgePainter
    {
        /// <summary>Reads a border element. Null when there is no visible line.</summary>
        public static Edge Read(El e, Func<El, Color> color)
        {
            if (e == null) return null;
            string v = e.A("w:val", "none");
            if (v == "none" || v == "nil") return null;
            double w = Num.Length(e.A("w:sz"), 96.0 / 72 / 8, 0.667);
            if (w <= 0) w = 0.333;
            var r = new Edge { Style = v, Width = Math.Min(24, w), Space = Num.Length(e.A("w:space"), 96.0 / 72, 0), Color = color(e) };
            double[] p = Pattern(v, r.Width); r.Total = 0; foreach (double d in p) r.Total += Math.Abs(d);
            return r;
        }

        /// <summary>Widths of lines (positive) and gaps (negative) from the outside to the inside.</summary>
        static double[] Pattern(string style, double w)
        {
            double thin = 96.0 / 72 * 0.75;
            switch (style)
            {
                case "double": return new[] { w, -w, w };
                case "triple": return new[] { w, -w, w, -w, w };
                case "thinThickSmallGap": return new[] { thin, -thin, w };
                case "thickThinSmallGap": return new[] { w, -thin, thin };
                case "thinThickThinSmallGap": return new[] { thin, -thin, w, -thin, thin };
                case "thinThickMediumGap": return new[] { w / 2, -w / 2, w };
                case "thickThinMediumGap": return new[] { w, -w / 2, w / 2 };
                case "thinThickThinMediumGap": return new[] { w / 2, -w / 2, w, -w / 2, w / 2 };
                case "thinThickLargeGap": return new[] { thin, -w, thin * 2 };
                case "thickThinLargeGap": return new[] { thin * 2, -w, thin };
                case "thinThickThinLargeGap": return new[] { thin, -w, thin * 2, -w, thin };
                case "doubleWave": return new[] { w, -w, w };
            }
            return new[] { w };
        }

        static double[] Dashes(string style)
        {
            switch (style)
            {
                case "dotted": return new double[] { 1, 1 };
                case "dashed": return new double[] { 4, 4 };
                case "dashSmallGap": return new double[] { 4, 1.5 };
                case "dotDash": return new double[] { 4, 2, 1, 2 };
                case "dotDotDash": return new double[] { 4, 2, 1, 2, 1, 2 };
                case "dashDotStroked": return new double[] { 4, 2, 1, 2 };
            }
            return null;
        }

        static Color Shade(string style, Color c, bool first)
        {
            // Relief borders: the light comes from the top left.
            if (style == "inset" || style == "threeDEngrave") return first ? Color.FromRgb(0x80, 0x80, 0x80) : Color.FromRgb(0xD0, 0xD0, 0xD0);
            if (style == "outset" || style == "threeDEmboss") return first ? Color.FromRgb(0xD0, 0xD0, 0xD0) : Color.FromRgb(0x80, 0x80, 0x80);
            return c;
        }

        public static void Horizontal(Group g, Edge e, double x0, double x1, double y, bool first)
        {
            if (x1 <= x0) return;
            Brush b = Paints.Solid(Shade(e.Style, e.Color, first)); double[] d = Dashes(e.Style);
            if (d != null) { g.Add(new LineNode(x0, y + e.Width / 2, x1, y + e.Width / 2, Paints.Line(b, Math.Max(0.5, e.Width), d))); return; }
            if (e.Style == "wave" || e.Style == "doubleWave") { Wave(g, b, e, x0, x1, y, true); return; }
            double[] p = Pattern(e.Style, e.Width);
            for (int i = 0; i < p.Length; i++) { double w = p[first ? i : p.Length - 1 - i]; if (w > 0) g.Add(new RectNode(x0, y, x1 - x0, w, b, true)); y += Math.Abs(w); }
        }

        public static void Vertical(Group g, Edge e, double x, double y0, double y1, bool first)
        {
            if (y1 <= y0) return;
            Brush b = Paints.Solid(Shade(e.Style, e.Color, first)); double[] d = Dashes(e.Style);
            if (d != null) { g.Add(new LineNode(x + e.Width / 2, y0, x + e.Width / 2, y1, Paints.Line(b, Math.Max(0.5, e.Width), d))); return; }
            if (e.Style == "wave" || e.Style == "doubleWave") { Wave(g, b, e, y0, y1, x, false); return; }
            double[] p = Pattern(e.Style, e.Width);
            for (int i = 0; i < p.Length; i++) { double w = p[first ? i : p.Length - 1 - i]; if (w > 0) g.Add(new RectNode(x, y0, w, y1 - y0, b, true)); x += Math.Abs(w); }
        }

        static void Wave(Group g, Brush b, Edge e, double a, double z, double at, bool horizontal)
        {
            var s = new StreamGeometry(); double step = 4, amp = 1.5;
            using (StreamGeometryContext c = s.Open())
            {
                bool up = true; c.BeginFigure(horizontal ? new Point(a, at) : new Point(at, a), false, false);
                for (double u = a; u < z; u += step) { double m = Math.Min(z, u + step / 2), n = Math.Min(z, u + step), o = at + (up ? -amp : amp); c.QuadraticBezierTo(horizontal ? new Point(m, o) : new Point(o, m), horizontal ? new Point(n, at) : new Point(at, n), true, true); up = !up; }
            }
            s.Freeze(); g.Add(new ShapeNode(s, null, Paints.Line(b, Math.Max(0.5, Math.Min(1.5, e.Width)))));
        }
    }

    /// <summary>Page format of a section.</summary>
    sealed class SectionProps
    {
        public double W = 816, H = 1056, Left = 96, Right = 96, Top = 96, Bottom = 96, Header = 48, Footer = 48, Gutter; public bool TopExact, BottomExact, GutterRight;
        public string Type = "nextPage", NumFormat = "decimal", VAlign = "top", TextDirection; public bool TitlePage, ColumnLine, Bidi; public int NumStart = -1;
        public double[] ColX = { 0 }, ColW = { 624 };
        public double GridPitch; public El Borders, LineNumbers, FootnotePr, EndnotePr;
        public string[] Headers = new string[3], Footers = new string[3];          // default, first, even
        public int FirstBlock, EndBlock, Index;
        public double TextWidth { get { return Math.Max(20, W - Left - Right - Gutter); } }

        public static SectionProps Read(El s, Package pkg, string part, SectionProps before)
        {
            var r = new SectionProps(); if (before != null) { r.Headers = (string[])before.Headers.Clone(); r.Footers = (string[])before.Footers.Clone(); r.Index = before.Index + 1; }
            double space = 48; int n = 1; El cols = null;
            if (s != null)
                foreach (El e in s.Kids)
                    switch (e.Name)
                    {
                        case "w:pgSz": r.W = Clamp(Num.Length(e.A("w:w"), Num.Twip, 816), 40, 12000); r.H = Clamp(Num.Length(e.A("w:h"), Num.Twip, 1056), 40, 12000); break;
                        case "w:pgMar":
                            r.Left = Num.Length(e.A("w:left"), Num.Twip, 96); r.Right = Num.Length(e.A("w:right"), Num.Twip, 96); r.Top = Num.Length(e.A("w:top"), Num.Twip, 96); r.Bottom = Num.Length(e.A("w:bottom"), Num.Twip, 96);
                            r.Header = Num.Length(e.A("w:header"), Num.Twip, 48); r.Footer = Num.Length(e.A("w:footer"), Num.Twip, 48); r.Gutter = Math.Max(0, Num.Length(e.A("w:gutter"), Num.Twip, 0));
                            if (r.Top < 0) { r.Top = -r.Top; r.TopExact = true; } if (r.Bottom < 0) { r.Bottom = -r.Bottom; r.BottomExact = true; }
                            break;
                        case "w:cols": cols = e; break;
                        case "w:type": r.Type = e.A("w:val", "nextPage"); break;
                        case "w:titlePg": r.TitlePage = e.Bool("w:val", true); break;
                        case "w:pgNumType": r.NumFormat = e.A("w:fmt", "decimal"); r.NumStart = e.Int("w:start", -1); break;
                        case "w:vAlign": r.VAlign = e.A("w:val", "top"); break;
                        case "w:pgBorders": r.Borders = e; break;
                        case "w:lnNumType": r.LineNumbers = e; break;
                        case "w:footnotePr": r.FootnotePr = e; break;
                        case "w:endnotePr": r.EndnotePr = e; break;
                        case "w:bidi": r.Bidi = e.Bool("w:val", true); break;
                        case "w:rtlGutter": r.GutterRight = e.Bool("w:val", true); break;
                        case "w:textDirection": r.TextDirection = e.A("w:val"); break;
                        case "w:docGrid": { string t = e.A("w:type", "default"); if (t == "lines" || t == "linesAndChars" || t == "snapToChars") r.GridPitch = Num.Length(e.A("w:linePitch"), Num.Twip, 0); break; }
                        case "w:headerReference":
                        case "w:footerReference":
                            {
                                Rel rel = pkg.Rel(part, e.A("r:id")); string t = e.A("w:type", "default"); int k = t == "first" ? 1 : t == "even" ? 2 : 0;
                                if (rel != null) (e.Name == "w:headerReference" ? r.Headers : r.Footers)[k] = rel.Target;
                                break;
                            }
                    }
            // Margins that leave no room for text are not taken seriously.
            if (r.W - r.Left - r.Right - r.Gutter < 24) { r.Left = Math.Min(r.Left, r.W * 0.2); r.Right = Math.Min(r.Right, r.W * 0.2); r.Gutter = 0; }
            if (cols != null)
            {
                space = Num.Length(cols.A("w:space"), Num.Twip, 48); n = Math.Max(1, Math.Min(45, cols.Int("w:num", 1))); r.ColumnLine = cols.Bool("w:sep", false);
                if (!cols.Bool("w:equalWidth", true) && cols.K("w:col") != null)
                {
                    var xs = new List<double>(); var ws = new List<double>(); double x = 0;
                    foreach (El c in cols.Ks("w:col")) { double w = Num.Length(c.A("w:w"), Num.Twip, 0); if (w < 5) continue; xs.Add(x); ws.Add(w); x += w + Num.Length(c.A("w:space"), Num.Twip, 0); if (xs.Count >= n && n > 1) break; }
                    if (xs.Count > 0) { r.ColX = xs.ToArray(); r.ColW = ws.ToArray(); return r; }
                }
            }
            double each = (r.TextWidth - space * (n - 1)) / n;
            if (each < 12) { n = 1; each = r.TextWidth; }
            r.ColX = new double[n]; r.ColW = new double[n];
            for (int i = 0; i < n; i++) { r.ColX[i] = i * (each + space); r.ColW[i] = each; }
            return r;
        }

        static double Clamp(double v, double a, double b) { return Math.Max(a, Math.Min(b, v)); }
    }
}
