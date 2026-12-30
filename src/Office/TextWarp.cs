using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>
    /// Bent text (WordArt). Its outlines are either stretched between an upper and a lower edge or led
    /// along a path.
    /// </summary>
    static class TextWarp
    {
        /// <summary>A curve that is measured along its length.</summary>
        sealed class Track
        {
            readonly Point[] p; readonly double[] at; public readonly double Length;

            public Track(Func<double, Point> f, int n)
            {
                p = new Point[n + 1]; at = new double[n + 1]; for (int i = 0; i <= n; i++) { p[i] = f((double)i / n); if (i > 0) at[i] = at[i - 1] + (p[i] - p[i - 1]).Length; } Length = at[n];
            }

            public Point At(double s, out Vector dir)
            {
                int lo = 0, hi = p.Length - 1; while (hi - lo > 1) { int m = (lo + hi) / 2; if (at[m] <= s) lo = m; else hi = m; } double d = at[hi] - at[lo], t = d > 0 ? (s - at[lo]) / d : 0; dir = p[hi] - p[lo]; if (dir.Length > 0) dir.Normalize(); else dir = new Vector(1, 0); return p[lo] + (p[hi] - p[lo]) * t;
            }

            /// <summary>Point at a share of the whole length.</summary>
            public Point Share(double u) { Vector d; return At(Math.Max(0, Math.Min(1, u)) * Length, out d); }
        }

        sealed class Band { public Track Top, Bottom; }

        static double Adj(El warp, string name, double fallback, double lo, double hi)
        {
            El l = warp.K("a:avLst"); if (l != null) foreach (El g in l.Ks("a:gd")) if (g.A("name") == name) { string f = g.A("fmla", ""); double v; if (f.StartsWith("val ", StringComparison.Ordinal) && Num.TryParse(f.Substring(4).Trim(), out v)) fallback = v; } return Math.Max(lo, Math.Min(hi, fallback));
        }

        // ------------------------------------------------------------------ shapes, in a box of 1 x 1

        static Func<double, Point> Poly(params double[] xy)
        {
            int n = xy.Length / 2 - 1; return u => { double t = u * n; int i = Math.Min(n - 1, (int)t); t -= i; return new Point(xy[2 * i] + (xy[2 * i + 2] - xy[2 * i]) * t, xy[2 * i + 1] + (xy[2 * i + 3] - xy[2 * i + 1]) * t); };
        }

        static Func<double, Point> Cubic(double x0, double y0, double x1, double y1, double x2, double y2, double x3, double y3)
        {
            return t => { double q = 1 - t, a = q * q * q, b = 3 * q * q * t, c = 3 * q * t * t, d = t * t * t; return new Point(a * x0 + b * x1 + c * x2 + d * x3, a * y0 + b * y1 + c * y2 + d * y3); };
        }

        static Func<double, Point> Two(Func<double, Point> a, Func<double, Point> b) { return u => u < 0.5 ? a(u * 2) : b(u * 2 - 1); }

        /// <summary>An arch that is this far up or down in the middle.</summary>
        static Func<double, Point> Bow(double ends, double middle) { return u => new Point(u, ends + (middle - ends) * 4 * u * (1 - u)); }

        /// <summary>Part of an ellipse in degrees, clockwise from the right.</summary>
        static Func<double, Point> Arc(double cx, double cy, double rx, double ry, double from, double sweep) { return u => { double a = (from + sweep * u) * Math.PI / 180; return new Point(cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)); }; }

        static void Pair(List<Band> to, Func<double, Point> top, Func<double, Point> bottom, Rect r)
        {
            to.Add(new Band { Top = new Track(u => { Point p = top(u); return new Point(r.X + p.X * r.Width, r.Y + p.Y * r.Height); }, 480), Bottom = new Track(u => { Point p = bottom(u); return new Point(r.X + p.X * r.Width, r.Y + p.Y * r.Height); }, 480) });
        }

        static Func<double, Point> Wave(double a, double shift, double y, int waves, bool flip)
        {
            double d = a * 10 / 3 * (flip ? -1 : 1), left = Math.Max(0, -2 * shift), right = 1 - Math.Max(0, 2 * shift), w = right - left;
            if (waves == 1) return Cubic(left, y, left + w / 3, y - d, left + 2 * w / 3, y + d, right, y);
            double h = left + w / 2; return Two(Cubic(left, y, left + w / 6, y - d, left + w / 3, y + d, h, y), Cubic(h, y, h + w / 6, y - d, h + w / 3, y + d, right, y));
        }

        static List<Band> Bands(El warp, Rect r)
        {
            var l = new List<Band>(); string kind = warp.A("prst", ""); double a, b;
            switch (kind)
            {
                case "textPlain": { a = Adj(warp, "adj", 50000, 30000, 70000) / 100000; double d = 2 * Math.Abs(a - 0.5); if (a >= 0.5) Pair(l, Poly(0, 0, 1 - d, 0), Poly(d, 1, 1, 1), r); else Pair(l, Poly(d, 0, 1, 0), Poly(0, 1, 1 - d, 1), r); break; }
                case "textStop": a = Adj(warp, "adj", 25000, 14286, 50000) / 100000; Pair(l, Poly(0, a, 1.0 / 3, 0, 2.0 / 3, 0, 1, a), Poly(0, 1 - a, 1.0 / 3, 1, 2.0 / 3, 1, 1, 1 - a), r); break;
                case "textTriangle": a = Adj(warp, "adj", 50000, 0, 100000) / 100000; Pair(l, Poly(0, a, 0.5, 0, 1, a), Poly(0, 1, 0.5, 1, 1, 1), r); break;
                case "textTriangleInverted": a = Adj(warp, "adj", 50000, 0, 100000) / 100000; Pair(l, Poly(0, 0, 0.5, 0, 1, 0), Poly(0, a, 0.5, 1, 1, a), r); break;
                case "textChevron": a = Adj(warp, "adj", 25000, 0, 50000) / 100000; Pair(l, Poly(0, a, 0.5, 0, 1, a), Poly(0, 1, 0.5, 1 - a, 1, 1), r); break;
                case "textChevronInverted": a = Adj(warp, "adj", 75000, 50000, 100000) / 100000; Pair(l, Poly(0, 0, 0.5, 1 - a, 1, 0), Poly(0, a, 0.5, 1, 1, a), r); break;
                case "textRingInside": case "textRingOutside": { a = Adj(warp, "adj", 50000, 50000, 99000) / 200000; double turn = kind == "textRingInside" ? 360 : -360; Pair(l, Arc(0.5, a, 0.5, a, 180, turn), Arc(0.5, 1 - a, 0.5, a, 180, turn), r); break; }
                case "textCurveUp": case "textCurveDown":
                    {
                        a = Adj(warp, "adj", 45977, 0, 56338) / 100000; double e = 1 - 0.524 * a, m = e + 0.7 * a; if (kind == "textCurveUp") Pair(l, Cubic(0, a, 0.2269, 1.1709 * a, 0.6713, 1.0518 * a, 1, 0), Cubic(0, e, 0.2269, m, 0.6713, m, 1, e), r); else Pair(l, Cubic(0, 0, 0.3287, 1.0518 * a, 0.7731, 1.1709 * a, 1, a), Cubic(0, e, 0.3287, m, 0.7731, m, 1, e), r); break;
                    }
                case "textCanUp": a = 1 - Adj(warp, "adj", 85714, 66667, 99999) / 100000; Pair(l, Arc(0.5, a, 0.5, a, 180, 180), Arc(0.5, 1, 0.5, a, 180, 180), r); break;
                case "textCanDown": a = Adj(warp, "adj", 14286, 0, 33333) / 100000; Pair(l, Arc(0.5, 0, 0.5, a, 180, -180), Arc(0.5, 1 - a, 0.5, a, 180, -180), r); break;
                case "textWave1": case "textWave2": a = Adj(warp, "adj1", 12500, 0, 20000) / 100000; b = Adj(warp, "adj2", 0, -10000, 10000) / 100000; Pair(l, Wave(a, b, a, 1, kind == "textWave2"), Wave(a, -b, 1 - a, 1, kind == "textWave2"), r); break;
                case "textDoubleWave1": case "textWave4": a = Adj(warp, "adj1", 6500, 0, 12500) / 100000; b = Adj(warp, "adj2", 0, -10000, 10000) / 100000; Pair(l, Wave(a, b, a, 2, kind == "textWave4"), Wave(a, -b, 1 - a, 2, kind == "textWave4"), r); break;
                case "textInflate": a = Adj(warp, "adj", 18750, 0, 20000) / 100000; Pair(l, Bow(a, 0), Bow(1 - a, 1), r); break;
                case "textDeflate": a = Adj(warp, "adj", 18750, 0, 37500) / 100000; Pair(l, Bow(0, a), Bow(1, 1 - a), r); break;
                case "textInflateBottom": a = Adj(warp, "adj", 60000, 60000, 100000) / 100000; Pair(l, Poly(0, 0, 1, 0), Bow(a, 1), r); break;
                case "textDeflateBottom": a = Adj(warp, "adj", 50000, 6250, 100000) / 100000; Pair(l, Poly(0, 0, 1, 0), Bow(1, a), r); break;
                case "textInflateTop": a = Adj(warp, "adj", 40000, 0, 50000) / 100000; Pair(l, Bow(a, 0), Poly(0, 1, 1, 1), r); break;
                case "textDeflateTop": a = Adj(warp, "adj", 50000, 0, 93750) / 100000; Pair(l, Bow(0, a), Poly(0, 1, 1, 1), r); break;
                case "textDeflateInflate": a = Adj(warp, "adj", 35000, 5000, 95000) / 100000; Pair(l, Poly(0, 0, 1, 0), Bow(0.45, a - 0.05), r); Pair(l, Bow(0.55, a + 0.05), Poly(0, 1, 1, 1), r); break;
                case "textDeflateInflateDeflate": a = Adj(warp, "adj", 25000, 3000, 47000) / 100000; Pair(l, Poly(0, 0, 1, 0), Bow(0.3, a - 0.03), r); Pair(l, Bow(0.36, a + 0.03), Bow(0.64, 0.97 - a), r); Pair(l, Bow(0.7, 1.03 - a), Poly(0, 1, 1, 1), r); break;
                case "textFadeRight": a = Adj(warp, "adj", 33333, 0, 49999) / 100000; Pair(l, Poly(0, 0, 1, a), Poly(0, 1, 1, 1 - a), r); break;
                case "textFadeLeft": a = Adj(warp, "adj", 33333, 0, 49999) / 100000; Pair(l, Poly(0, a, 1, 0), Poly(0, 1 - a, 1, 1), r); break;
                case "textFadeUp": a = Adj(warp, "adj", 33333, 0, 49999) / 100000; Pair(l, Poly(a, 0, 1 - a, 0), Poly(0, 1, 1, 1), r); break;
                case "textFadeDown": a = Adj(warp, "adj", 33333, 0, 49999) / 100000; Pair(l, Poly(0, 0, 1, 0), Poly(a, 1, 1 - a, 1), r); break;
                case "textSlantUp": a = Adj(warp, "adj", 55556, 0, 100000) / 100000; Pair(l, Poly(0, a, 1, 0), Poly(0, 1, 1, 1 - a), r); break;
                case "textSlantDown": a = Adj(warp, "adj", 44444, 28569, 100000) / 100000; Pair(l, Poly(0, 0, 1, 1 - a), Poly(0, a, 1, 1), r); break;
                case "textCascadeUp": a = Adj(warp, "adj", 44444, 28569, 100000) / 100000; Pair(l, Poly(0, (1 - a) / 4, 1, 0), Poly(0, a, 1, 1), r); break;
                case "textCascadeDown": a = Adj(warp, "adj", 44444, 28569, 100000) / 100000; Pair(l, Poly(0, 0, 1, (1 - a) / 4), Poly(0, 1, 1, a), r); break;
                case "textArchUpPour": case "textArchDownPour": case "textCirclePour": case "textButtonPour":
                    {
                        double from, sweep; b = Adj(warp, "adj2", 50000, kind == "textCirclePour" ? 0 : 0, 99000) / 200000; string plain = kind.Substring(0, kind.Length - 4); double q = b;
                        if (kind == "textButtonPour")
                        {
                            double gap = Math.Min(q * 0.6, 0.12); Turn("textArchUp", warp, "adj1", 180, r, out from, out sweep); Pair(l, Arc(0.5, 0.5, 0.5, 0.5, from, sweep), Arc(0.5, 0.5, q, q, from, sweep), r); Pair(l, Poly(0, 0.5 - gap, 1, 0.5 - gap), Poly(0, 0.5 + gap, 1, 0.5 + gap), r); Turn("textArchDown", warp, "adj1", 0, r, out from, out sweep); Pair(l, Arc(0.5, 0.5, q, q, from, sweep), Arc(0.5, 0.5, 0.5, 0.5, from, sweep), r); break;
                        }
                        Turn(plain, warp, "adj1", kind == "textArchDownPour" ? 0 : 180, r, out from, out sweep); if (kind == "textArchDownPour") Pair(l, Arc(0.5, 0.5, q, q, from, sweep), Arc(0.5, 0.5, 0.5, 0.5, from, sweep), r); else Pair(l, Arc(0.5, 0.5, 0.5, 0.5, from, sweep), Arc(0.5, 0.5, q, q, from, sweep), r); break;
                    }
            }
            return l;
        }

        /// <summary>Beginning and extent of the arc that a text follows, in degrees of the ellipse.</summary>
        static void Turn(string kind, El warp, string name, double usual, Rect r, out double from, out double sweep)
        {
            double a = Adj(warp, name, usual * 60000, 0, 21599999) / 60000, end;
            if (kind == "textArchDown") { from = 180 - a; end = a; } else if (kind == "textCircle") { from = a; end = 360 - a; } else { from = a; end = 180 - a; }
            double x = from * Math.PI / 180, y = end * Math.PI / 180; from = Math.Atan2(r.Width * Math.Sin(x), r.Height * Math.Cos(x)) * 180 / Math.PI; end = Math.Atan2(r.Width * Math.Sin(y), r.Height * Math.Cos(y)) * 180 / Math.PI;
            sweep = end - from; if (kind == "textArchDown") { while (sweep >= -0.01) sweep -= 360; while (sweep < -360.01) sweep += 360; } else { while (sweep <= 0.01) sweep += 360; while (sweep > 360.01) sweep -= 360; }
        }

        // ------------------------------------------------------------------ outlines

        sealed class Look { public Brush Fill; public Pen Line; public readonly PathGeometry G = new PathGeometry { FillRule = FillRule.Nonzero }; }

        static void Gather(Drawing d, Matrix m, Func<Point, Point> bend, double step, List<Look> to, ref Rect ink)
        {
            var g = d as DrawingGroup;
            if (g != null) { Matrix k = g.Transform == null ? m : g.Transform.Value * m; foreach (Drawing q in g.Children) Gather(q, k, bend, step, to, ref ink); return; }
            Geometry geo = null; Brush fill = null; Pen line = null; var run = d as GlyphRunDrawing; var shape = d as GeometryDrawing; bool even = false; if (run != null && run.GlyphRun != null) { geo = run.GlyphRun.BuildGeometry(); fill = run.ForegroundBrush; } else if (shape != null) { geo = shape.Geometry; fill = shape.Brush; line = shape.Pen; }
            if (geo == null || geo.IsEmpty()) return; PathGeometry flat = geo.GetFlattenedPathGeometry(step * 0.012, ToleranceType.Absolute); even = flat.FillRule == FillRule.EvenOdd; Matrix own = flat.Transform == null ? m : flat.Transform.Value * m; Look look = null; if (bend != null) { look = to.Find(q => Equals(q.Fill, fill) && Equals(q.Line, line) && (q.G.FillRule == FillRule.EvenOdd) == even); if (look == null) { look = new Look { Fill = fill, Line = line }; if (even) look.G.FillRule = FillRule.EvenOdd; to.Add(look); } }
            foreach (PathFigure f in flat.Figures)
            {
                Point last = own.Transform(f.StartPoint); PathFigure n = null; PolyLineSegment poly = null; if (bend == null) ink.Union(last); else { n = new PathFigure { StartPoint = bend(last), IsClosed = f.IsClosed, IsFilled = f.IsFilled }; poly = new PolyLineSegment { IsStroked = true }; }
                Action<Point> go = raw => { Point p = own.Transform(raw); int cuts = Math.Max(1, Math.Min(200, (int)Math.Ceiling((p - last).Length / step))); for (int i = 1; i <= cuts; i++) poly.Points.Add(bend(last + (p - last) * ((double)i / cuts))); last = p; };
                foreach (PathSegment s in f.Segments) { var one = s as LineSegment; var many = s as PolyLineSegment; if (bend == null) { if (one != null) ink.Union(own.Transform(one.Point)); if (many != null) foreach (Point p in many.Points) ink.Union(own.Transform(p)); } else { if (one != null) go(one.Point); if (many != null) foreach (Point p in many.Points) go(p); } }
                if (n != null) { if (f.IsClosed) go(f.StartPoint); if (poly.Points.Count > 0) { n.Segments.Add(poly); look.G.Figures.Add(n); } }
            }
        }

        static void Finish(List<Look> l, Group to)
        {
            foreach (Look k in l) { if (k.G.Figures.Count == 0) continue; k.G.Freeze(); to.Add(new ShapeNode(k.G, k.Fill, k.Line)); }
        }

        // ------------------------------------------------------------------ the whole text

        /// <summary>The bent text in its area, or null when the form is not known.</summary>
        public static Node Draw(TextBody t, Rect area, ShapePainter paint)
        {
            var r = new Rect(area.X + t.L, area.Y + t.T, Math.Max(2, area.Width - t.L - t.R), Math.Max(2, area.Height - t.T - t.B)); string kind = t.Warp.A("prst", ""); double wide; List<TextBody.Row> rows = t.Rows(out wide); if (rows.Count == 0) return null; var g = new Group(); var drawn = new List<Drawing>(); foreach (TextBody.Row q in rows) drawn.Add(Group.Record(q.G));
            bool follow = kind == "textArchUp" || kind == "textArchDown" || kind == "textCircle" || kind == "textButton"; if (follow) Follow(kind, t.Warp, r, rows, drawn, g);
            else
            {
                List<Band> bands = Bands(t.Warp, r); if (bands.Count == 0) return null; int per = (rows.Count + bands.Count - 1) / bands.Count, next = 0;
                foreach (Band b in bands)
                {
                    int end = Math.Min(rows.Count, next + per); if (next >= end) break; Rect ink = Rect.Empty; double em = 1; for (int i = next; i < end; i++) { Gather(drawn[i], Matrix.Identity, null, 1, null, ref ink); em = Math.Max(em, rows[i].Bottom - rows[i].Top); } if (ink.IsEmpty || ink.Width <= 0) { next = end; continue; } if (ink.Height <= 0) ink.Inflate(0, em * 0.1);
                    Band to = b; Rect box = ink; var looks = new List<Look>(); Func<Point, Point> bend = p => { double u = (p.X - box.X) / box.Width, v = (p.Y - box.Y) / box.Height; Point x = to.Top.Share(u), y = to.Bottom.Share(u); return x + (y - x) * v; }; for (int i = next; i < end; i++) Gather(drawn[i], Matrix.Identity, bend, em * 0.12, looks, ref ink); Finish(looks, g); next = end;
                }
            }
            // The words can still be marked and found, in rows across the area.
            for (int i = 0; i < rows.Count; i++) { var page = new TextPage(); rows[i].G.Collect(Mat.Identity, page, null); string s = page.Text; if (s.Trim().Length == 0) continue; double h = r.Height / rows.Count; g.Add(new HiddenTextNode(s.TrimEnd('\n', '\r'), r.X, r.Y + (i + 0.8) * h, r.Width, h * 0.8, h * 0.2, true)); }
            return g;
        }

        static void Follow(string kind, El warp, Rect r, List<TextBody.Row> rows, List<Drawing> drawn, Group g)
        {
            int parts = kind == "textButton" ? 3 : 1, per = (rows.Count + parts - 1) / parts, next = 0;
            for (int k = 0; k < parts; k++)
            {
                int end = Math.Min(rows.Count, next + per); if (next >= end) break; string way = kind != "textButton" ? kind : k == 0 ? "textArchUp" : k == 1 ? "line" : "textArchDown"; double top = rows[next].Top, bottom = rows[end - 1].Bottom, rx = r.Width / 2, ry = r.Height / 2;
                for (int i = next; i < end; i++)
                {
                    TextBody.Row q = rows[i]; Track path; double inset = way == "textArchDown" ? bottom - q.Base : q.Base - top;
                    if (way == "line") { double y = r.Y + ry + q.Base - (top + bottom) / 2; path = new Track(Poly(r.X, y, r.Right, y), 1); }
                    else { double from, sweep; Turn(way, warp, "adj", way == "textArchDown" ? 0 : way == "textCircle" ? 10819409 / 60000.0 : 180, r, out from, out sweep); path = new Track(Arc(r.X + rx, r.Y + ry, Math.Max(rx * 0.15, rx - inset), Math.Max(ry * 0.15, ry - inset), from, sweep), 720); }
                    Rect ink = Rect.Empty; Gather(drawn[i], Matrix.Identity, null, 1, null, ref ink); if (ink.IsEmpty) continue; double x0 = Math.Min(ink.X, ink.Right - q.Width), len = Math.Max(1, Math.Max(q.Width, ink.Right - x0)), shrink = Math.Min(1, path.Length / len), start = q.Align == TextAlign.Center ? (path.Length - len * shrink) / 2 : q.Align == TextAlign.End ? path.Length - len * shrink : 0; var looks = new List<Look>(); double size = Math.Max(1, q.Bottom - q.Top); Track along = path;
                    Func<Point, Point> bend = p => { double s = start + (p.X - x0) * shrink, over = s < 0 ? s : s > along.Length ? s - along.Length : 0; Vector dir; Point at = along.At(Math.Max(0, Math.Min(along.Length, s)), out dir); double off = (p.Y - q.Base) * shrink; return at + dir * over + new Vector(-dir.Y, dir.X) * off; }; Gather(drawn[i], Matrix.Identity, bend, size * 0.12, looks, ref ink); Finish(looks, g);
                }
                next = end;
            }
        }
    }
}
