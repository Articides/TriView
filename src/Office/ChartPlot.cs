using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    sealed partial class Chart
    {
        // ------------------------------------------------------------------ scales

        static double Nice(double v)
        {
            if (!(v > 0) || double.IsInfinity(v)) return 1; double p = Math.Pow(10, Math.Floor(Math.Log10(v))), m = v / p; return (m <= 1.0000001 ? 1 : m <= 2.0000001 ? 2 : m <= 5.0000001 ? 5 : 10) * p;
        }

        void Range(ChartAxis a, out double lo, out double hi, out bool percent)
        {
            lo = double.MaxValue; hi = double.MinValue; percent = false;
            foreach (ChartGroup g in groups)
            {
                if (g.Val != a && g.Cat != a) continue; bool across = g.Cat == a; if (!across && g.Percent) percent = true;
                foreach (ChartSeries s in g.S)
                    if (across) { if (s.X != null && s.X.S == null) foreach (double v in s.X.V) { if (double.IsNaN(v)) continue; lo = Math.Min(lo, v); hi = Math.Max(hi, v); } else { lo = Math.Min(lo, 1); hi = Math.Max(hi, s.Count); } }
                    else for (int i = 0; i < s.Count; i++) { double v = s.To[i]; if (double.IsNaN(v)) continue; if (a.Log && v <= 0) continue; lo = Math.Min(lo, v); hi = Math.Max(hi, v); if (g.Stacked) { lo = Math.Min(lo, s.From[i]); hi = Math.Max(hi, s.From[i]); } }
            }
            if (lo > hi) { lo = 0; hi = 1; }
        }

        void Scale(ChartAxis a, double length)
        {
            double lo, hi, fMin = a.Scaling("c:min"), fMax = a.Scaling("c:max"), em = a.Font.Size * Num.Pt; bool percent; Range(a, out lo, out hi, out percent); El mu = a.E.K("c:majorUnit"), nu = a.E.K("c:minorUnit"); double major = mu == null ? 0 : mu.Dbl("val", 0); if (a.Format == null) a.Format = Source(a, percent); a.Ticks.Clear();
            if (a.Log)
            {
                a.Min = double.IsNaN(fMin) || fMin <= 0 ? Math.Pow(a.Base, Math.Floor(Math.Log(Math.Max(1e-300, lo), a.Base) + 1e-9)) : fMin; a.Max = double.IsNaN(fMax) || fMax <= a.Min ? Math.Pow(a.Base, Math.Ceiling(Math.Log(Math.Max(1e-300, hi), a.Base) - 1e-9)) : fMax; if (a.Max <= a.Min) a.Max = a.Min * a.Base; double k = major > 1 ? major : a.Base; for (double v = a.Min; v <= a.Max * 1.000001 && a.Ticks.Count < 400; v *= k) a.Ticks.Add(v); a.Major = k; a.Minor = 0; return;
            }
            double min, max; if (lo == hi) { if (lo == 0) hi = 1; else if (lo > 0) lo = 0; else hi = 0; }
            if (percent) { min = lo < 0 ? -1 : 0; max = hi > 0 ? 1 : 0; }
            else if (lo >= 0) { min = hi - lo > hi / 6 ? 0 : lo - (hi - lo) / 2; max = hi + 0.05 * (hi - min); }
            else if (hi <= 0) { max = hi - lo > -lo / 6 ? 0 : hi + (hi - lo) / 2; min = lo - 0.05 * (max - lo); }
            else { min = lo - 0.05 * (hi - lo); max = hi + 0.05 * (hi - lo); }
            if (!double.IsNaN(fMin)) min = fMin; if (!double.IsNaN(fMax)) max = fMax; if (max <= min) { if (!double.IsNaN(fMax) && double.IsNaN(fMin)) min = max > 0 ? 0 : max - 1; else max = min + 1; }
            if (major <= 0)
            {
                // As many steps as there is room for labels with some air between them.
                double need = em * 2.4; if (a.Level) { double w = Math.Max(Words(NumberFormat.Format(a.Format, max, from1904), a.Font, 1e5, TextAlign.Start).W, Words(NumberFormat.Format(a.Format, min, from1904), a.Font, 1e5, TextAlign.Start).W); need = Math.Max(em * 2.4, w * 1.5 + em * 0.3); } double steps = Math.Max(1, Math.Min(percent ? 10 : 12, Math.Floor(length / need))); major = Nice((max - min) / steps); if (percent && major > 0.1 && major < 0.5) major = steps >= 5 ? 0.2 : 0.5;
            }
            if ((max - min) / major > 2000) major = Nice((max - min) / 10); if (double.IsNaN(fMin)) min = Math.Floor(min / major + 1e-7) * major; if (double.IsNaN(fMax)) max = Math.Ceiling(max / major - 1e-7) * major; if (max <= min) max = min + major;
            a.Min = min; a.Max = max; a.Major = major; a.Minor = nu == null ? major / 5 : Math.Max((max - min) / 5000, nu.Dbl("val", major / 5)); int n = (int)Math.Floor((max - min) / major + 1e-6); for (int i = 0; i <= n; i++) { double v = min + i * major; if (Math.Abs(v) < major * 1e-9) v = 0; a.Ticks.Add(v); }
        }

        string Source(ChartAxis a, bool percent)
        {
            El nf = a.E.K("c:numFmt"); string own = nf == null ? null : nf.A("formatCode"); if (percent) return own != null && own.IndexOf('%') >= 0 ? own : "0%"; foreach (ChartGroup g in groups) { if (g.Val != a && g.Cat != a) continue; foreach (ChartSeries s in g.S) { ChartData d = g.Val == a ? s.Val : s.X; if (d != null && !string.IsNullOrEmpty(d.Format)) return d.Format; } } return own ?? "General";
        }

        // ------------------------------------------------------------------ labels of the axes

        struct Tag { public double At; public Caption K; }
        readonly Dictionary<ChartAxis, List<Tag>> tags = new Dictionary<ChartAxis, List<Tag>>(); readonly Dictionary<ChartAxis, Caption> titles = new Dictionary<ChartAxis, Caption>(); readonly Dictionary<ChartAxis, double> titleTurn = new Dictionary<ChartAxis, double>();

        double Units(ChartAxis a, out string word)
        {
            word = null; El d = a.E.K("c:dispUnits"); if (d == null) return 1; El b = d.K("c:builtInUnit"), u = d.K("c:custUnit"); if (u != null) return Math.Max(1e-300, u.Dbl("val", 1)); string k = b == null ? "" : b.A("val", "thousands"); double r = 1;
            switch (k) { case "hundreds": r = 100; word = "Hundreds"; break; case "thousands": r = 1000; word = "Thousands"; break; case "tenThousands": r = 1e4; word = "x 10000"; break; case "hundredThousands": r = 1e5; word = "x 100000"; break; case "millions": r = 1e6; word = "Millions"; break; case "tenMillions": r = 1e7; word = "x 10000000"; break; case "hundredMillions": r = 1e8; word = "x 100000000"; break; case "billions": r = 1e9; word = "Billions"; break; case "trillions": r = 1e12; word = "Trillions"; break; }
            if (d.K("c:dispUnitsLbl") == null) word = null; return r;
        }

        void Label(ChartAxis a)
        {
            var l = new List<Tag>(); tags[a] = l; if (a.Deleted || a.Side == "none") return; double em = a.Font.Size * Num.Pt, pitch = a.Values ? 0 : a.Pitch;
            if (a.Values) { string w; double unit = Units(a, out w); foreach (double v in a.Ticks) l.Add(new Tag { At = a.At(v), K = Words(NumberFormat.Format(a.Format, v / unit, from1904), a.Font, 1e5, TextAlign.Center) }); if (!a.Level && !a.FreeRot || a.Level) return; a.Rot = 0; return; }
            if (a.Dates && a.Days != null) { Calendar(a, l, em); return; }
            El sk = a.E.K("c:tickLblSkip"); int skip = sk == null ? 0 : Math.Max(1, sk.Int("val", 1)); double widest = 0, word = 0; var free = new Caption[a.Count]; RunStyle st = a.Font.Style(place, 1); int step = Math.Max(1, a.Count / 400);
            for (int i = 0; i < a.Count; i += step) { var t = new TextPara { MinLineFactor = 1.2, Mark = st }; t.Add(a.Names[i].Replace('\n', ' '), st); t.Prepare(); double x, y; t.Extent(0, out x, out y); widest = Math.Max(widest, x); word = Math.Max(word, y); }
            if (!a.Level)
            {
                if (skip == 0) skip = Math.Max(1, (int)Math.Ceiling(em * 1.15 / Math.Max(0.01, pitch))); a.Skip = skip; double max = Math.Max(em * 3, W * 0.36); for (int i = 0; i < a.Count; i += skip) l.Add(new Tag { At = a.Middle(i), K = Words(a.Names[i], a.Font, max, TextAlign.End) }); if (a.FreeRot) a.Rot = 0; return;
            }
            double rot = a.Rot; bool wrap = true;
            if (a.FreeRot)
            {
                rot = 0; double room = pitch * Math.Max(1, skip); if (word > room * 0.98) { bool brief = widest < em * 3.2; if (brief && skip == 0) { skip = Math.Max(1, (int)Math.Ceiling(widest * 1.15 / Math.Max(0.01, pitch))); wrap = false; } else { wrap = false; rot = pitch * Math.Max(1, skip) >= em * 1.5 || widest < em * 5 ? -45 : -90; } } if (widest <= room) wrap = false;
            }
            else wrap = Math.Abs(rot) < 1;
            if (skip == 0) skip = Math.Abs(rot) < 1 ? 1 : Math.Max(1, (int)Math.Ceiling(em * (Math.Abs(rot) > 60 ? 1.15 : 1.35) / Math.Max(0.01, pitch))); a.Skip = skip; a.Rot = rot; double limit = wrap ? Math.Max(em, pitch * skip * 0.98) : Math.Abs(rot) < 1 ? 1e5 : Math.Max(em * 3, H * 0.4 / Math.Max(0.3, Math.Abs(Math.Sin(rot * Math.PI / 180))));
            for (int i = 0; i < a.Count; i += skip) l.Add(new Tag { At = a.Middle(i), K = Words(a.Names[i], a.Font, limit, Math.Abs(rot) < 1 ? TextAlign.Center : rot < 0 ? TextAlign.End : TextAlign.Start) });
        }

        void Calendar(ChartAxis a, List<Tag> l, double em)
        {
            El mu = a.E.K("c:majorUnit"); int step = mu == null ? 0 : Math.Max(1, (int)mu.Dbl("val", 1)); string unit = a.V("c:majorTimeUnit") ?? (mu != null ? "days" : null), fmt = a.Format ?? "m/d/yyyy"; double wide = Words(NumberFormat.Format(fmt, a.FirstDay, false), a.Font, 1e5, TextAlign.Start).W, room = Math.Abs(a.P1 - a.P0), need = a.Level ? a.FreeRot || Math.Abs(a.Rot) < 1 ? wide * 1.2 : em * 1.4 : em * 1.3; double days = Math.Max(1, a.LastDay - a.FirstDay);
            if (step == 0)
            {
                if (unit == null) unit = a.Unit; double perDay = room / days; int[] d = { 1, 2, 7, 14 }, m = { 1, 2, 3, 6 }, y = { 1, 2, 5, 10, 20, 50, 100 }; bool found = false;
                if (unit == "days") foreach (int k in d) if (!found && k * perDay >= need) { step = k; found = true; } if (!found && unit != "years") { unit = "months"; foreach (int k in m) if (!found && k * 30.4 * perDay >= need) { step = k; found = true; } } if (!found) { unit = "years"; step = 100; foreach (int k in y) if (!found && k * 365.25 * perDay >= need) { step = k; found = true; } }
            }
            DateTime t = NumberFormat.ToDate(a.FirstDay, false); for (int i = 0; i < 1000; i++) { DateTime q; try { q = unit == "days" ? t.AddDays(i * step) : unit == "months" ? t.AddMonths(i * step) : t.AddYears(i * step); } catch (ArgumentException) { break; } double v = q.ToOADate(); if (v > a.LastDay + 0.5) break; l.Add(new Tag { At = a.OnDay(v), K = Words(NumberFormat.Format(fmt, v, false), a.Font, 1e5, TextAlign.Center) }); } if (a.FreeRot) a.Rot = 0;
        }

        /// <summary>Extent of the labels across the axis.</summary>
        static double Deep(ChartAxis a, List<Tag> l)
        {
            double r = 0, s = Math.Abs(Math.Sin(a.Rot * Math.PI / 180)), k = Math.Abs(Math.Cos(a.Rot * Math.PI / 180)); foreach (Tag t in l) r = Math.Max(r, a.Level ? t.K.W * s + t.K.H * k : t.K.W * k + t.K.H * s); return r;
        }

        double Offset(ChartAxis a) { double em = a.Font.Size * Num.Pt, k = 1; El o = a.E.K("c:lblOffset"); if (o != null) k = Math.Max(0, Math.Min(10, o.Dbl("val", 100) / 100)); return a.Values ? em * 0.4 : em * (a.Level ? 0.25 : 0.4) * k + 2; }

        /// <summary>Where an axis stands, measured along the axis it crosses.</summary>
        static double Stand(ChartAxis a)
        {
            ChartAxis b = a.Cross; string how = a.V("c:crosses"); El at = a.E.K("c:crossesAt"); double near = b.Reverse ? b.P1 : b.P0, far = b.Reverse ? b.P0 : b.P1;
            if (b.Values) { if (at != null) return b.At(at.Dbl("val", 0)); return how == "max" ? b.At(b.Max) : how == "min" || b.Log ? b.At(b.Min) : b.At(Math.Max(b.Min, Math.Min(b.Max, 0))); }
            if (at != null) { double t = b.Between ? (at.Dbl("val", 1) - 1) / Math.Max(1, b.Count) : (at.Dbl("val", 1) - 1) / Math.Max(1, b.Count - 1); t = Math.Max(0, Math.Min(1, t)); return near + (far - near) * t; } return how == "max" ? far : near;
        }

        /// <summary>Position of the labels: the line they stand at and the side of it, -1 for left or above.</summary>
        void Beside(ChartAxis a, Rect inner, out double line, out int side)
        {
            ChartAxis b = a.Cross; double stand = Stand(a), lo = a.Level ? inner.Bottom : inner.Left, hi = a.Level ? inner.Top : inner.Right; int away = a.Level ? 1 : -1; bool flip = b.Reverse; line = stand;
            if (a.Side == "low") { line = flip ? hi : lo; side = flip ? -away : away; return; } if (a.Side == "high") { line = flip ? lo : hi; side = flip ? away : -away; return; }
            if (Math.Abs(stand - hi) < 0.5 && Math.Abs(stand - lo) > 1) side = -away; else if (Math.Abs(stand - lo) < 0.5) side = away; else side = a.Pos == "r" || a.Pos == "t" ? -away : away;
        }

        Caption TitleOf(ChartAxis a)
        {
            Caption k; if (titles.TryGetValue(a, out k)) return k; El t = a.E.K("c:title"); if (t != null && !a.Deleted) { TextFormat f = font.Clone(); f.Bold = true; Over(f, t.K("c:txPr")); El tx = t.K("c:tx"), rich = tx == null ? null : tx.K("c:rich"); double turn = Turn(rich == null ? t.Path("c:txPr", "a:bodyPr") : rich.K("a:bodyPr"), a.Level ? 0 : -90), max = a.Level ? W * 0.8 : Math.Abs(turn) > 45 ? H * 0.8 : W * 0.3; k = rich != null ? Rich(rich, f, max, null) : Words(ChartData.Name(tx) ?? "Axis Title", f, max, TextAlign.Center); titleTurn[a] = turn; } titles[a] = k; return k;
        }

        double TitleDepth(ChartAxis a) { Caption k = TitleOf(a); if (k == null || On(a.E.K("c:title"), "c:overlay", false)) return 0; double r = titleTurn[a] * Math.PI / 180, s = Math.Abs(Math.Sin(r)), q = Math.Abs(Math.Cos(r)); return (a.Level ? k.W * s + k.H * q : k.W * q + k.H * s) + a.Font.Size * 0.5; }

        // ------------------------------------------------------------------ plot area

        void Plot(Rect free, Group g)
        {
            Manual m = LayoutOf(plot); var given = new Rect(m.X * W, m.Y * H, Math.Max(1, m.W * W), Math.Max(1, m.H * H)); bool round = groups.Exists(q => q.Kind == ChartKind.Pie || q.Kind == ChartKind.Doughnut || q.Kind == ChartKind.Radar), pinned = m.HasSize; var labels = new Group();
            if (groups.Count == 0) return;
            if (round)
            {
                Rect box = pinned ? given : free; Ground(g, box); foreach (ChartGroup q in groups) if (q.Kind == ChartKind.Radar) { Radar(q, box, g, labels, pinned); } if (groups.Exists(q => q.Kind != ChartKind.Radar)) Pies(box, g, labels, pinned && m.Inner); g.Add(labels); return;
            }
            Rect outer = pinned && !m.Inner ? given : free, inner = pinned && m.Inner ? given : new Rect(outer.X + outer.Width * 0.08, outer.Y + 6, Math.Max(1, outer.Width * 0.88), Math.Max(1, outer.Height * 0.85));
            for (int pass = 0; pass < 5; pass++)
            {
                foreach (ChartAxis a in axes) { a.P0 = a.Level ? inner.Left : inner.Bottom; a.P1 = a.Level ? inner.Right : inner.Top; } foreach (ChartAxis a in axes) if (a.Values) Scale(a, a.Level ? inner.Width : inner.Height); foreach (ChartAxis a in axes) Label(a); if (pinned && m.Inner) break;
                double l = 2, t = 2, r = 2, b = 2;
                foreach (ChartAxis a in axes)
                {
                    if (a.Deleted) continue; double line; int side; Beside(a, inner, out line, out side); List<Tag> tag = tags[a]; double deep = tag.Count == 0 ? 0 : Deep(a, tag) + Offset(a) + Levels(a); double inside = a.Level ? side > 0 ? inner.Bottom - line : line - inner.Top : side < 0 ? line - inner.Left : inner.Right - line, need = Math.Max(0, deep - Math.Max(0, inside)) + TitleDepth(a), over = 0;
                    if (a.Level) { if (side > 0) b += need; else t += need; if (Math.Abs(a.Rot) < 1) foreach (Tag q in tag) { over = Math.Max(over, inner.Left - (q.At - q.K.W / 2)); } l = Math.Max(l, over + 1); over = 0; if (Math.Abs(a.Rot) < 1) foreach (Tag q in tag) over = Math.Max(over, q.At + q.K.W / 2 - inner.Right); r = Math.Max(r, over + 1); if (Math.Abs(a.Rot) >= 1 && a.Rot < 0) foreach (Tag q in tag) { double reach = q.K.W * Math.Cos(a.Rot * Math.PI / 180) - (q.At - inner.Left); l = Math.Max(l, reach + 1); } }
                    else { if (side < 0) l += need; else r += need; foreach (Tag q in tag) { t = Math.Max(t, inner.Top - (q.At - q.K.H / 2) + 1); b = Math.Max(b, q.At + q.K.H / 2 - inner.Bottom + 1); } }
                }
                l = Math.Min(l, outer.Width * 0.6); r = Math.Min(r, outer.Width * 0.6); t = Math.Min(t, outer.Height * 0.6); b = Math.Min(b, outer.Height * 0.6); var next = new Rect(outer.X + l, outer.Y + t, Math.Max(4, outer.Width - l - r), Math.Max(4, outer.Height - t - b)); bool same = Math.Abs(next.X - inner.X) + Math.Abs(next.Y - inner.Y) + Math.Abs(next.Width - inner.Width) + Math.Abs(next.Height - inner.Height) < 1; inner = next; if (same) break;
            }
            foreach (ChartAxis a in axes) { a.P0 = a.Level ? inner.Left : inner.Bottom; a.P1 = a.Level ? inner.Right : inner.Top; } foreach (ChartAxis a in axes) if (a.Values) Scale(a, a.Level ? inner.Width : inner.Height); foreach (ChartAxis a in axes) Label(a);
            Ground(g, inner); var lines = new Group(); g.Add(lines); foreach (ChartAxis a in axes) Grid(a, inner, lines); var data = new Group(); var clip = new RectangleGeometry(new Rect(inner.X - 1, inner.Y - 1, inner.Width + 2, inner.Height + 2)); clip.Freeze(); data.Clip = clip; g.Add(data); var above = new Group(); var marks = new Group();
            foreach (ChartGroup q in groups) if (q.Kind == ChartKind.Area) Areas(q, inner, data, labels); foreach (ChartGroup q in groups) if (q.Kind == ChartKind.Bar) Bars(q, inner, data, labels);
            foreach (ChartAxis a in axes) Axis(a, inner, g); foreach (ChartGroup q in groups) if (q.Kind == ChartKind.Line || q.Kind == ChartKind.Stock) Lines(q, inner, above, marks, labels); foreach (ChartGroup q in groups) if (q.Kind == ChartKind.Scatter) Dots(q, inner, above, marks, labels); foreach (ChartGroup q in groups) if (q.Kind == ChartKind.Bubble) Bubbles(q, inner, above, labels);
            above.Clip = clip; g.Add(above); g.Add(marks); g.Add(labels);
        }

        void Ground(Group g, Rect r) { Brush b = paint.Fill(Style(ShapePainter.FillOf(Shape(plot))), r, 0); Pen p = LineAt(plot, Quiet, 1, false); if (b != null || p != null) g.Add(new ShapeNode(ShapePainter.Box(r), b, p)); }

        static Node Straight(double x0, double y0, double x1, double y1, Pen p)
        {
            // Horizontal and vertical lines are kept on whole pixels.
            if (p.DashStyle != null && p.DashStyle.Dashes.Count > 0 || p.Thickness > 4) return new LineNode(x0, y0, x1, y1, p); double t = p.Thickness / 2; return Math.Abs(x0 - x1) < 0.01 ? new RectNode(x0 - t, Math.Min(y0, y1), 2 * t, Math.Abs(y1 - y0), p.Brush, true) : Math.Abs(y0 - y1) < 0.01 ? new RectNode(Math.Min(x0, x1), y0 - t, Math.Abs(x1 - x0), 2 * t, p.Brush, true) : (Node)new LineNode(x0, y0, x1, y1, p);
        }

        /// <summary>Places between the categories, or at them when values stand on the lines.</summary>
        static List<double> Bounds(ChartAxis a, int skip)
        {
            var r = new List<double>(); if (a.Values) { foreach (double v in a.Ticks) r.Add(a.At(v)); return r; } int n = a.Between ? a.Count : a.Count - 1; if (n > 3000) return r; for (int i = 0; i <= n; i += Math.Max(1, skip)) r.Add(a.P0 + (a.P1 - a.P0) * (a.Reverse ? n - i : i) / Math.Max(1.0, n)); return r;
        }

        void Grid(ChartAxis a, Rect inner, Group g)
        {
            El major = a.E.K("c:majorGridlines"), minor = a.E.K("c:minorGridlines"); Color soft = Quiet;
            if (minor != null && a.Values && !a.Log && a.Minor > 0 && (a.Max - a.Min) / a.Minor < 400) { Pen p = LineAt(minor, Mix(soft, c.Scheme("bg1"), 0.4), 1, true); if (p != null) for (double v = a.Min; v <= a.Max + a.Minor * 0.01; v += a.Minor) Across(a, a.At(v), inner, g, p); }
            if (major != null) { Pen p = LineAt(major, soft, 1, true); if (p != null) foreach (double at in a.Dates && a.Days != null && tags[a].Count > 0 ? tags[a].ConvertAll(t => t.At) : Bounds(a, Marks(a))) Across(a, at, inner, g, p); }
        }
        static int Marks(ChartAxis a) { El k = a.E.K("c:tickMarkSkip"); return k == null ? Math.Max(1, (int)Math.Ceiling(a.Values ? 1 : 2 / Math.Max(0.01, a.Pitch))) : Math.Max(1, k.Int("val", 1)); }
        static void Across(ChartAxis a, double at, Rect inner, Group g, Pen p) { g.Add(a.Level ? Straight(at, inner.Top, at, inner.Bottom, p) : Straight(inner.Left, at, inner.Right, at, p)); }

        double Levels(ChartAxis a) { return a.Outer == null ? 0 : a.Outer.Count * a.Font.Size * Num.Pt * 1.35; }

        void Axis(ChartAxis a, Rect inner, Group g)
        {
            if (a.Deleted) return; double stand = Stand(a), em = a.Font.Size * Num.Pt; Pen p = LineAt(a.E, Quiet, 1, true); string mk = a.V("c:majorTickMark") ?? "cross"; double line; int side; Beside(a, inner, out line, out side);
            if (p != null)
            {
                g.Add(a.Level ? Straight(inner.Left, stand, inner.Right, stand, p) : Straight(stand, inner.Top, stand, inner.Bottom, p)); double len = 5; int out1 = Math.Abs(stand - line) < 1 ? side : a.Level ? 1 : -1;
                for (int k = 0; k < 2; k++)
                {
                    string kind = k == 0 ? mk : a.V("c:minorTickMark") ?? "none"; if (kind == "none") continue; double d = k == 0 ? len : len * 0.6, from = kind == "out" ? 0 : -d, to = kind == "in" ? 0 : d; List<double> at = k == 0 ? a.Dates && a.Days != null ? tags[a].ConvertAll(t => t.At) : Bounds(a, Marks(a)) : new List<double>(); if (k == 1 && a.Values && a.Minor > 0 && (a.Max - a.Min) / a.Minor < 400) for (double v = a.Min; v <= a.Max + a.Minor * 0.01; v += a.Minor) at.Add(a.At(v));
                    foreach (double q in at) g.Add(a.Level ? Straight(q, stand + from * out1, q, stand + to * out1, p) : Straight(stand + from * out1, q, stand + to * out1, q, p));
                }
            }
            List<Tag> l = tags[a]; double off = Offset(a), deep = l.Count == 0 ? 0 : Deep(a, l) + off, rot = a.Rot * Math.PI / 180;
            foreach (Tag t in l)
            {
                if (a.Level)
                {
                    if (Math.Abs(a.Rot) < 1) { Put(g, t.K, t.At, line + side * (off + t.K.H / 2), 0); continue; }
                    // Turned labels end (or begin) at their tick.
                    double sign = a.Rot < 0 ? -1 : 1, hx = t.K.W / 2 * Math.Cos(rot), hy = Math.Abs(t.K.W / 2 * Math.Sin(rot)); if (Math.Abs(a.Rot) > 85) Put(g, t.K, t.At, line + side * (off + t.K.W / 2), a.Rot); else Put(g, t.K, t.At + sign * side * hx, line + side * (off + hy + t.K.H * 0.35), a.Rot);
                }
                else Put(g, t.K, line + side * (off + (Math.Abs(t.K.W * Math.Cos(rot)) + Math.Abs(t.K.H * Math.Sin(rot))) / 2), t.At, a.Rot);
            }
            if (a.Outer != null && a.Level)
            {
                // Outer levels of the categories: one name for several neighbours.
                double y = line + side * deep, row = em * 1.35; Pen thin = p ?? LineAt(root, Quiet, 1, true);
                foreach (string[] names in a.Outer)
                {
                    for (int i = 0; i < a.Count; ) { int e = i + 1; while (e < a.Count && string.IsNullOrEmpty(e < names.Length ? names[e] : null)) e++; string n = i < names.Length ? names[i] : null; double x0 = a.P0 + (a.P1 - a.P0) * i / a.Count, x1 = a.P0 + (a.P1 - a.P0) * e / a.Count; if (!string.IsNullOrEmpty(n)) Put(g, Words(n, a.Font, Math.Max(em, Math.Abs(x1 - x0)), TextAlign.Center), (x0 + x1) / 2, y + side * row / 2, 0); if (thin != null) { g.Add(Straight(x0, line, x0, y + side * row, thin)); if (e == a.Count) g.Add(Straight(x1, line, x1, y + side * row, thin)); } i = e; } y += side * row;
                }
                deep += a.Outer.Count * row;
            }
            string word; Units(a, out word); if (word != null) { TextFormat f = a.Font.Clone(); f.Bold = true; Caption k = Words(word, f, 1e5, TextAlign.Center); if (a.Level) Put(g, k, inner.Right - k.W / 2, line + side * (deep + k.H / 2), 0); else Put(g, k, line + side * (deep + k.H * 0.6), inner.Top + k.W / 2, -90); }
            Caption title = TitleOf(a); if (title != null)
            {
                double turn = titleTurn[a], s = Math.Abs(Math.Sin(turn * Math.PI / 180)), q = Math.Abs(Math.Cos(turn * Math.PI / 180)), tw = title.W * q + title.H * s, th = title.W * s + title.H * q, gap = a.Font.Size * 0.35, edge = a.Level ? side > 0 ? Math.Max(inner.Bottom, line + deep) : Math.Min(inner.Top, line - deep) : side < 0 ? Math.Min(inner.Left, line - deep) : Math.Max(inner.Right, line + deep), x = a.Level ? inner.X + inner.Width / 2 : edge + side * (gap + tw / 2), y = a.Level ? edge + side * (gap + th / 2) : inner.Y + inner.Height / 2;
                Manual m = LayoutOf(a.E.K("c:title")); if (m.HasX) x = m.EdgeX ? m.X * W + tw / 2 : x + m.X * W; if (m.HasY) y = m.EdgeY ? m.Y * H + th / 2 : y + m.Y * H; var box = new Rect(x - tw / 2, y - th / 2, tw, th); Brush fill = paint.Fill(Style(ShapePainter.FillOf(Shape(a.E.K("c:title")))), box, 0); if (fill != null) g.Add(new RectNode(box.X, box.Y, box.Width, box.Height, fill, false)); Put(g, title, x, y, turn);
            }
        }

        // ------------------------------------------------------------------ bars

        void Bars(ChartGroup g, Rect inner, Group to, Group labels)
        {
            int n = g.Stacked ? 1 : Math.Max(1, g.S.Count); double ov = Math.Max(-1, Math.Min(1, g.Number("c:overlap", g.Stacked ? 100 : 0) / 100)), gap = Math.Max(0, Math.Min(5, g.Number("c:gapWidth", 150) / 100)), slots = n - (n - 1) * ov, pitch = g.Cat.Pitch, bw = pitch / Math.Max(0.01, slots + gap), dir = (g.Cat.P1 >= g.Cat.P0 ? 1 : -1) * (g.Cat.Reverse ? -1 : 1), ground = Stand(g.Cat);
            foreach (ChartSeries s in g.S)
            {
                var part = new Group(); Rect all = Rect.Empty; int k = g.Stacked ? 0 : s.Place; Styled fx = EffectOf(s);
                for (int i = 0; i < s.Count; i++)
                {
                    double v = s.To[i]; if (double.IsNaN(v)) continue; double mid = g.Cat.Middle(i), start = mid + dir * (-bw * slots / 2 + k * bw * (1 - ov)), end = start + dir * bw, a = g.Stacked ? g.Val.At(s.From[i]) : ground, b = g.Val.At(v); if (g.Stacked && s.From[i] == 0) a = Math.Abs(ground - g.Val.At(0)) < 1 ? ground : a;
                    Rect r = g.Across ? new Rect(Math.Min(a, b), Math.Min(start, end), Math.Abs(a - b), bw) : new Rect(Math.Min(start, end), Math.Min(a, b), bw, Math.Abs(a - b)); Brush f = FillOf(s, i, r); Pen edge = EdgeOf(s, i, r); if (f != null || edge != null) { if (edge == null) part.Add(new RectNode(r.X, r.Y, r.Width, r.Height, f, bw >= 3)); else part.Add(new ShapeNode(ShapePainter.Box(r), f, edge)); all.Union(r); }
                    bool minus = b < a != g.Across == (b != a); Mark(labels, s, i, r, g.Across ? (b < a ? "l" : "r") : (b > a ? "b" : "t"), g.Stacked ? "ctr" : "outEnd");
                }
                to.Add(fx == null || all.IsEmpty ? part : Effects.Apply(part, all, fx, Mat.Identity)); Errors(s, to, i => { double mid = g.Cat.Middle(i), start = mid + dir * (-bw * slots / 2 + k * bw * (1 - ov)); return start + dir * bw / 2; }, g.Val, !g.Across); Trends(s, to, inner);
            }
        }

        // ------------------------------------------------------------------ labels of the data

        El Labels(ChartSeries s, int i, out El own)
        {
            El all = s.E.K("c:dLbls") ?? s.G.E.K("c:dLbls"); own = null; if (all == null) return null; El mine = s.E.K("c:dLbls"); if (mine != null) foreach (El k in mine.Ks("c:dLbl")) { El x = k.K("c:idx"); if (x != null && x.Int("val", -1) == i) { own = k; break; } } if (own != null && On(own, "c:delete", false)) return null; if (own == null && On(all, "c:delete", false)) return null; return all;
        }

        static bool Shows(El own, El all, string name) { El k = own == null ? null : own.K(name); if (k == null && (own == null || own.K("c:showVal") == null)) k = all.K(name); return k != null && k.Bool("val", true); }

        double Sum(ChartSeries s) { double t = 0; for (int i = 0; i < s.Count; i++) { double v = s.At(i); if (!double.IsNaN(v)) t += Math.Abs(v); } return t; }

        /// <summary>The label of a value, or null.</summary>
        Caption TextOf(ChartSeries s, int i, out string where, out El look, out Manual shift)
        {
            El own, all = Labels(s, i, out own); where = null; look = null; shift = new Manual(); if (all == null) return null; El pos = (own == null ? null : own.K("c:dLblPos")) ?? all.K("c:dLblPos"); where = pos == null ? null : pos.A("val"); look = (own == null ? null : Shape(own)) == null ? all : own; if (own != null) shift = LayoutOf(own);
            TextFormat f = Over(Over(font.Clone(), all.K("c:txPr")), own == null ? null : own.K("c:txPr")); bool val = Shows(own, all, "c:showVal"), cat = Shows(own, all, "c:showCatName"), ser = Shows(own, all, "c:showSerName"), pct = Shows(own, all, "c:showPercent"), size = Shows(own, all, "c:showBubbleSize"); double v = s.At(i);
            El nf = (own == null ? null : own.K("c:numFmt")) ?? all.K("c:numFmt"); string code = nf != null && !nf.Bool("sourceLinked", false) ? nf.A("formatCode") : null, name = s.Cat == null ? s.X != null && s.X.S == null && i < s.X.V.Length ? NumberFormat.Format(code ?? s.X.Format, s.X.V[i], from1904) : (i + 1).ToString() : s.Cat.S != null ? i < s.Cat.S.Length ? s.Cat.S[i] : "" : i < s.Cat.V.Length ? NumberFormat.Format(s.Cat.Format, s.Cat.V[i], from1904) : ""; double total = pct ? Sum(s) : 0;
            string sv = double.IsNaN(v) ? "" : NumberFormat.Format(code ?? s.Val.Format, v, from1904), sp = total > 0 && !double.IsNaN(v) ? NumberFormat.Format(code != null && code.IndexOf('%') >= 0 ? code : "0%", Math.Abs(v) / total, from1904) : ""; El tx = own == null ? null : own.K("c:tx"), rich = tx == null ? null : tx.K("c:rich"); double max = Math.Max(40, W * 0.3);
            if (rich != null) return Rich(rich, f, max, (type, text) => { switch (type) { case "VALUE": case "YVALUE": return sv; case "CATEGORYNAME": case "XVALUE": return name; case "SERIESNAME": return s.Name; case "PERCENTAGE": return total > 0 ? sp : NumberFormat.Format("0%", Math.Abs(v) / Math.Max(1e-300, Sum(s)), from1904); } return text; });
            if (!val && !cat && !ser && !pct && !size) return null; El se = (own == null ? null : own.K("c:separator")) ?? all.K("c:separator"); string sep = se == null || string.IsNullOrEmpty(se.Text) ? ", " : se.Text; var parts = new List<string>(); if (ser) parts.Add(s.Name ?? ""); if (cat) parts.Add(name ?? ""); if (val) parts.Add(sv); if (pct) parts.Add(sp); if (size && s.Size != null && i < s.Size.V.Length) parts.Add(NumberFormat.Format(code ?? s.Size.Format, s.Size.V[i], from1904)); string all2 = string.Join(sep, parts.ToArray()); if (all2.Trim().Length == 0) return null; return Words(all2, f, max, TextAlign.Center);
        }

        /// <param name="tip">The side at which the bar ends.</param>
        void Mark(Group to, ChartSeries s, int i, Rect r, string tip, string usual)
        {
            string where; El look; Manual m; Caption k = TextOf(s, i, out where, out look, out m); if (k == null) return; if (where == null) where = usual; double x = r.X + r.Width / 2, y = r.Y + r.Height / 2, gap = 2, w = k.W / 2, h = k.H / 2; int sx = tip == "l" ? -1 : tip == "r" ? 1 : 0, sy = tip == "t" ? -1 : tip == "b" ? 1 : 0;
            if (where == "outEnd" || where == "t" && sy != 0) { x += sx * (r.Width / 2 + w + gap); y += sy * (r.Height / 2 + h + gap); } else if (where == "inEnd") { x += sx * (r.Width / 2 - w - gap); y += sy * (r.Height / 2 - h - gap); } else if (where == "inBase") { x -= sx * (r.Width / 2 - w - gap); y -= sy * (r.Height / 2 - h - gap); } Tell(to, k, x, y, look, m);
        }

        void Tell(Group to, Caption k, double x, double y, El look, Manual m)
        {
            if (m.HasX && !m.EdgeX) x += m.X * W; if (m.HasY && !m.EdgeY) y += m.Y * H; var box = new Rect(x - k.W / 2 - 2, y - k.H / 2 - 1, k.W + 4, k.H + 2); Brush b = paint.Fill(Style(ShapePainter.FillOf(Shape(look))), box, 0); Pen p = LineAt(look, Quiet, 1, false); if (b != null || p != null) to.Add(new ShapeNode(ShapePainter.Box(box), b, p)); El body = look == null ? null : look.Path("c:txPr", "a:bodyPr"); double rot = Turn(body, 0); Put(to, k, x, y, rot);
        }

        void Beside(Group to, ChartSeries s, int i, double x, double y, double gap, string usual)
        {
            string where; El look; Manual m; Caption k = TextOf(s, i, out where, out look, out m); if (k == null) return; switch (where ?? usual) { case "t": y -= k.H / 2 + gap; break; case "b": y += k.H / 2 + gap; break; case "l": x -= k.W / 2 + gap; break; case "r": x += k.W / 2 + gap; break; } Tell(to, k, x, y, look, m);
        }

        // ------------------------------------------------------------------ markers

        static readonly string[] signs = { "diamond", "square", "triangle", "x", "star", "circle", "plus", "dot", "dash" };

        double Marker(Group to, ChartSeries s, int point, double x, double y, double most)
        {
            El p, own = point >= 0 && s.Points.TryGetValue(point, out p) ? p.K("c:marker") : null, all = s.E.K("c:marker"), m = own ?? all, sy = m == null ? null : m.K("c:symbol"), sz = m == null ? null : m.K("c:size"); if (own != null && sy == null && all != null) sy = all.K("c:symbol"); if (own != null && sz == null && all != null) sz = all.K("c:size"); string kind = sy == null ? null : sy.A("val", "none");
            if (kind == null || kind == "auto") { bool wanted = kind == "auto" || s.G.Kind == ChartKind.Scatter && s.G.Get("c:scatterStyle", "lineMarker") != "line" && s.G.Get("c:scatterStyle", "") != "smooth" || s.G.Kind == ChartKind.Line && s.G.Flag("c:marker", false) || s.G.Kind == ChartKind.Radar && s.G.Get("c:radarStyle", "") == "marker"; if (!wanted) return 0; kind = signs[s.Idx % signs.Length]; } if (kind == "none") return 0;
            double d = (sz == null ? 7 : Math.Max(2, Math.Min(72, sz.Dbl("val", 5)))) * Num.Pt; if (most > 0) d = Math.Min(d, most); El sp = Shape(m) ?? Shape(all); Color auto = Automatic(s.Idx, Total); var box = new Rect(x - d / 2, y - d / 2, d, d); El fill = ShapePainter.FillOf(sp), ln = sp == null ? null : sp.K("a:ln"); if (ln == null && all != null && Shape(all) != null) ln = Shape(all).K("a:ln"); Brush b = fill == null ? Paints.Solid(auto) : paint.Fill(Style(fill), box, 0);
            var spec = new LineSpec { W = 1, Fill = Solid(auto) }; if (ln != null) spec.Apply(Style(ln)); Pen pen = ln == null && "x star plus".IndexOf(kind, StringComparison.Ordinal) < 0 ? null : paint.Line(spec, box, 0); double r = d / 2; var g = new PathData();
            switch (kind)
            {
                case "circle": g.Ellipse(x, y, r, r); break; case "square": g.Rect(x - r, y - r, d, d); break; case "diamond": g.MoveTo(x, y - r); g.LineTo(x + r, y); g.LineTo(x, y + r); g.LineTo(x - r, y); g.ClosePath(); break; case "triangle": g.MoveTo(x, y - r); g.LineTo(x + r, y + r); g.LineTo(x - r, y + r); g.ClosePath(); break;
                case "dash": g.Rect(x - r, y - r * 0.25, d, r * 0.5); break; case "dot": g.Rect(x, y - r * 0.25, r, r * 0.5); break; case "x": g.MoveTo(x - r, y - r); g.LineTo(x + r, y + r); g.MoveTo(x + r, y - r); g.LineTo(x - r, y + r); b = null; break; case "plus": g.MoveTo(x, y - r); g.LineTo(x, y + r); g.MoveTo(x - r, y); g.LineTo(x + r, y); b = null; break;
                case "star": g.MoveTo(x - r, y - r); g.LineTo(x + r, y + r); g.MoveTo(x + r, y - r); g.LineTo(x - r, y + r); g.MoveTo(x, y - r); g.LineTo(x, y + r); b = null; break; default: g.Rect(x - r, y - r, d, d); break;
            }
            to.Add(new ShapeNode(TextFace.PathGeometryOf(g, Mat.Identity, true), b, pen)); return r;
        }

        // ------------------------------------------------------------------ lines and areas

        static void Curve(PathData p, List<Point> q, bool smooth, bool begin)
        {
            if (q.Count == 0) return; if (begin) p.MoveTo(q[0].X, q[0].Y); else p.LineTo(q[0].X, q[0].Y);
            for (int i = 1; i < q.Count; i++)
            {
                if (!smooth) { p.LineTo(q[i].X, q[i].Y); continue; } Point a = q[Math.Max(0, i - 2)], b = q[i - 1], d = q[i], e = q[Math.Min(q.Count - 1, i + 1)]; p.CurveTo(b.X + (d.X - a.X) / 6, b.Y + (d.Y - a.Y) / 6, d.X - (e.X - b.X) / 6, d.Y - (e.Y - b.Y) / 6, d.X, d.Y);
            }
        }

        void Strokes(ChartSeries s, List<List<Point>> runs, List<List<int>> index, bool smooth, double wide, Group to)
        {
            LineSpec all = StrokeOf(s, -1, wide); Pen p = paint.Line(all, new Rect(0, 0, W, H), 0); bool single = false; foreach (var k in s.Points) { El sp = Shape(k.Value); if (sp != null && sp.K("a:ln") != null) single = true; } var g = new Group();
            for (int r = 0; r < runs.Count; r++)
            {
                List<Point> q = runs[r]; if (q.Count < 2) continue; if (!single || smooth) { if (p == null) continue; var path = new PathData(); Curve(path, q, smooth, true); g.Add(new ShapeNode(TextFace.PathGeometryOf(path, Mat.Identity, false), null, p)); continue; }
                for (int i = 1; i < q.Count; i++) { Pen own = paint.Line(StrokeOf(s, index[r][i], wide), new Rect(0, 0, W, H), 0); if (own != null) g.Add(new LineNode(q[i - 1].X, q[i - 1].Y, q[i].X, q[i].Y, own)); }
            }
            Styled fx = EffectOf(s); if (fx != null && g.Kids.Count > 0) { Rect b = Rect.Empty; foreach (List<Point> q in runs) foreach (Point k in q) b.Union(k); if (!b.IsEmpty) { b.Inflate(4, 4); to.Add(Effects.Apply(g, b, fx, Mat.Identity)); return; } } to.Add(g);
        }

        void Runs(ChartGroup g, ChartSeries s, out List<List<Point>> runs, out List<List<int>> index)
        {
            runs = new List<List<Point>>(); index = new List<List<int>>(); var q = new List<Point>(); var x = new List<int>();
            for (int i = 0; i < s.Count; i++)
            {
                double v = s.To[i]; if (double.IsNaN(v)) { if (blanks == "zero") v = 0; else { if (blanks != "span" && q.Count > 0) { runs.Add(q); index.Add(x); q = new List<Point>(); x = new List<int>(); } continue; } } if (g.Val.Log && v <= 0) continue; double at = g.Cat.Middle(i), h = g.Val.At(v); q.Add(g.Cat.Level ? new Point(at, h) : new Point(h, at)); x.Add(i);
            }
            if (q.Count > 0) { runs.Add(q); index.Add(x); }
        }

        void Lines(ChartGroup g, Rect inner, Group to, Group marks, Group labels)
        {
            int most = 0; foreach (ChartSeries s in g.S) most = Math.Max(most, s.Count); El drop = g.E.K("c:dropLines"), span = g.E.K("c:hiLowLines"), updown = g.E.K("c:upDownBars"); double ground = Stand(g.Cat);
            if (drop != null || span != null || updown != null)
                for (int i = 0; i < most; i++)
                {
                    double lo = double.MaxValue, hi = double.MinValue, first = double.NaN, last = double.NaN; foreach (ChartSeries s in g.S) { double v = i < s.Count ? s.To[i] : double.NaN; if (double.IsNaN(v)) continue; lo = Math.Min(lo, v); hi = Math.Max(hi, v); if (double.IsNaN(first)) first = v; last = v; } if (lo > hi) continue; double x = g.Cat.Middle(i); Pen p;
                    if (drop != null && (p = LineAt(drop, Quiet, 1, true)) != null) to.Add(Straight(x, g.Val.At(hi), x, ground, p)); if (span != null && (p = LineAt(span, c.Scheme("tx1"), 1, true)) != null) to.Add(Straight(x, g.Val.At(hi), x, g.Val.At(lo), p));
                    if (updown != null && !double.IsNaN(first) && g.S.Count > 1) { bool up = last >= first; El e = updown.K(up ? "c:upBars" : "c:downBars"); El gw = updown.K("c:gapWidth"); double w = g.Cat.Pitch / (1 + (gw == null ? 150 : gw.Dbl("val", 150)) / 100), a = g.Val.At(first), b = g.Val.At(last); var box = new Rect(x - w / 2, Math.Min(a, b), w, Math.Max(0.5, Math.Abs(a - b))); El f = ShapePainter.FillOf(Shape(e)); Brush br = f != null ? paint.Fill(Style(f), box, 0) : up ? Paints.White : Paints.Solid(c.Scheme("tx1")); to.Add(new ShapeNode(ShapePainter.Box(box), br, LineAt(e, c.Scheme("tx1"), 1, true))); }
                }
            foreach (ChartSeries s in g.S)
            {
                List<List<Point>> runs; List<List<int>> index; Runs(g, s, out runs, out index); El sm = s.E.K("c:smooth"); bool smooth = g.Kind == ChartKind.Line && !g.Solid && (sm == null || sm.Bool("val", true)); if (g.Kind == ChartKind.Stock) { El q = Shape(s.E); if (q != null && q.K("a:ln") != null) Strokes(s, runs, index, false, 3, to); } else Strokes(s, runs, index, smooth, 3, to);
                for (int r = 0; r < runs.Count; r++) for (int i = 0; i < runs[r].Count; i++) { Point q = runs[r][i]; double size = g.Kind == ChartKind.Stock && s.E.K("c:marker") == null ? 0 : Marker(marks, s, index[r][i], q.X, q.Y, 0); Beside(labels, s, index[r][i], q.X, q.Y, size + 2, "r"); } Errors(s, to, i => g.Cat.Middle(i), g.Val, true); Trends(s, to, inner);
            }
        }

        void Areas(ChartGroup g, Rect inner, Group to, Group labels)
        {
            double ground = Stand(g.Cat); var under = new List<Point>();
            foreach (ChartSeries s in g.S)
            {
                var top = new List<Point>(); for (int i = 0; i < s.Count; i++) { double v = s.To[i]; if (double.IsNaN(v)) v = g.Stacked ? s.From[i] : 0; double at = g.Cat.Middle(i), h = g.Val.At(v); top.Add(g.Cat.Level ? new Point(at, h) : new Point(h, at)); } if (top.Count == 0) continue; var p = new PathData(); Curve(p, top, false, true);
                if (g.Stacked && under.Count > 0) for (int i = Math.Min(under.Count, top.Count) - 1; i >= 0; i--) p.LineTo(under[i].X, under[i].Y); else if (g.Cat.Level) { p.LineTo(top[top.Count - 1].X, ground); p.LineTo(top[0].X, ground); } else { p.LineTo(ground, top[top.Count - 1].Y); p.LineTo(ground, top[0].Y); } p.ClosePath(); double x0, y0, x1, y1; p.Bounds(out x0, out y0, out x1, out y1); var box = new Rect(x0, y0, Math.Max(0.1, x1 - x0), Math.Max(0.1, y1 - y0));
                Node n = new ShapeNode(TextFace.PathGeometryOf(p, Mat.Identity, false), FillOf(s, -1, box), EdgeOf(s, -1, box)); to.Add(Effects.Apply(n, box, EffectOf(s), Mat.Identity)); for (int i = 0; i < top.Count; i++) { double low = g.Stacked && i < under.Count ? g.Cat.Level ? under[i].Y : under[i].X : ground; if (double.IsNaN(s.At(i))) continue; if (g.Cat.Level) Beside(labels, s, i, top[i].X, (top[i].Y + low) / 2, 0, "ctr"); else Beside(labels, s, i, (top[i].X + low) / 2, top[i].Y, 0, "ctr"); } under = top;
            }
        }

        // ------------------------------------------------------------------ points in a plane

        double XOf(ChartSeries s, int i) { return s.X == null || s.X.S != null ? i + 1 : i < s.X.V.Length ? s.X.V[i] : double.NaN; }

        void Dots(ChartGroup g, Rect inner, Group to, Group marks, Group labels)
        {
            string kind = g.Get("c:scatterStyle", "lineMarker");
            foreach (ChartSeries s in g.S)
            {
                var runs = new List<List<Point>>(); var index = new List<List<int>>(); var q = new List<Point>(); var x = new List<int>();
                for (int i = 0; i < s.Count; i++) { double u = XOf(s, i), v = s.To[i]; if (double.IsNaN(u) || double.IsNaN(v)) { if (blanks != "span" && q.Count > 0) { runs.Add(q); index.Add(x); q = new List<Point>(); x = new List<int>(); } continue; } q.Add(new Point(g.Cat.At(u), g.Val.At(v))); x.Add(i); } if (q.Count > 0) { runs.Add(q); index.Add(x); }
                El sm = s.E.K("c:smooth"); bool smooth = sm == null ? kind.StartsWith("smooth", StringComparison.Ordinal) : sm.Bool("val", true), drawn = kind != "marker" && kind != "none" || Shape(s.E) != null && Shape(s.E).K("a:ln") != null; if (drawn) Strokes(s, runs, index, smooth, 3, to);
                for (int r = 0; r < runs.Count; r++) for (int i = 0; i < runs[r].Count; i++) { Point k = runs[r][i]; double size = Marker(marks, s, index[r][i], k.X, k.Y, 0); Beside(labels, s, index[r][i], k.X, k.Y, size + 2, "r"); } Errors(s, to, i => g.Cat.At(XOf(s, i)), g.Val, true); Trends(s, to, inner);
            }
        }

        void Bubbles(ChartGroup g, Rect inner, Group to, Group labels)
        {
            double most = 0, scale = Math.Max(0, Math.Min(3, g.Number("c:bubbleScale", 100) / 100)), full = Math.Min(inner.Width, inner.Height) * 0.25 * scale; bool area = g.Get("c:sizeRepresents", "area") != "w", negative = g.Flag("c:showNegBubbles", false); foreach (ChartSeries s in g.S) if (s.Size != null) foreach (double v in s.Size.V) if (!double.IsNaN(v)) most = Math.Max(most, Math.Abs(v)); if (most <= 0) most = 1;
            foreach (ChartSeries s in g.S)
                for (int i = 0; i < s.Count; i++)
                {
                    double u = XOf(s, i), v = s.To[i], z = s.Size == null ? most : i < s.Size.V.Length ? s.Size.V[i] : double.NaN; if (double.IsNaN(u) || double.IsNaN(v) || double.IsNaN(z) || z == 0 || z < 0 && !negative) continue; double d = full * (area ? Math.Sqrt(Math.Abs(z) / most) : Math.Abs(z) / most), x = g.Cat.At(u), y = g.Val.At(v); var box = new Rect(x - d / 2, y - d / 2, d, d); var e = new EllipseGeometry(box); e.Freeze();
                    Brush b = z < 0 ? Paints.White : FillOf(s, i, box); to.Add(new ShapeNode(e, b, EdgeOf(s, i, box))); Beside(labels, s, i, x, y, d / 2 + 2, "r");
                }
        }

        // ------------------------------------------------------------------ error bars and trend lines

        void Errors(ChartSeries s, Group to, Func<int, double> along, ChartAxis val, bool upright)
        {
            foreach (El e in s.E.Ks("c:errBars"))
            {
                string dir = Val(e, "c:errDir", "y"), type = Val(e, "c:errBarType", "both"), kind = Val(e, "c:errValType", "fixedVal"); bool cap = !On(e, "c:noEndCap", false), level = dir == "x" && s.G.Kind == ChartKind.Scatter; double amount = Num.Parse(Val(e, "c:val", "0"), 0); ChartData plus = ChartData.Read(e.K("c:plus")), minus = ChartData.Read(e.K("c:minus")); Pen p = LineAt(e, c.Scheme("tx1"), 1, true); if (p == null) continue;
                double mean = 0, dev = 0; int n = 0; for (int i = 0; i < s.Count; i++) if (!double.IsNaN(s.At(i))) { mean += s.At(i); n++; } mean /= Math.Max(1, n); for (int i = 0; i < s.Count; i++) if (!double.IsNaN(s.At(i))) dev += (s.At(i) - mean) * (s.At(i) - mean); dev = n > 1 ? Math.Sqrt(dev / (n - 1)) : 0;
                for (int i = 0; i < s.Count; i++)
                {
                    double v = level ? XOf(s, i) : s.To[i]; if (double.IsNaN(v)) continue; double up, down; switch (kind) { case "percentage": up = down = Math.Abs(v) * amount / 100; break; case "stdDev": up = down = dev * amount; break; case "stdErr": up = down = n > 0 ? dev / Math.Sqrt(n) : 0; break; case "cust": up = Pick(plus, i); down = Pick(minus, i); break; default: up = down = amount; break; } if (type == "plus") down = 0; if (type == "minus") up = 0; double middle = v; if (kind == "stdDev" && !level) middle = mean;
                    ChartAxis a = level ? s.G.Cat : val; double q0 = a.At(middle - down), q1 = a.At(middle + up), at = level ? s.G.Val.At(s.To[i]) : along(i), t = 3; bool vertical = level ? false : upright; if (vertical) { to.Add(new LineNode(at, q0, at, q1, p)); if (cap) { if (up != 0) to.Add(new LineNode(at - t, q1, at + t, q1, p)); if (down != 0) to.Add(new LineNode(at - t, q0, at + t, q0, p)); } } else { to.Add(new LineNode(q0, at, q1, at, p)); if (cap) { if (up != 0) to.Add(new LineNode(q1, at - t, q1, at + t, p)); if (down != 0) to.Add(new LineNode(q0, at - t, q0, at + t, p)); } }
                }
            }
        }
        static double Pick(ChartData d, int i) { if (d == null || d.V.Length == 0) return 0; double v = d.V.Length == 1 ? d.V[0] : i < d.V.Length ? d.V[i] : 0; return double.IsNaN(v) ? 0 : v; }

        void Trends(ChartSeries s, Group to, Rect inner)
        {
            if (s.G.Stacked || s.G.Across) return; bool plane = s.G.Kind == ChartKind.Scatter;
            foreach (El e in s.E.Ks("c:trendline"))
            {
                string kind = Val(e, "c:trendlineType", "linear"); Pen p = LineAt(e, Automatic(s.Idx, Total), 2, true); if (p == null) continue; var x = new List<double>(); var y = new List<double>(); for (int i = 0; i < s.Count; i++) { double u = plane ? XOf(s, i) : i + 1, v = s.At(i); if (double.IsNaN(u) || double.IsNaN(v)) continue; x.Add(u); y.Add(v); } if (x.Count < 2) continue; double x0 = double.MaxValue, x1 = double.MinValue; foreach (double u in x) { x0 = Math.Min(x0, u); x1 = Math.Max(x1, u); }
                Func<double, double> f = null; var path = new PathData(); Func<double, double> sx = u => plane ? s.G.Cat.At(u) : s.G.Cat.Middle(u - 1);
                if (kind == "movingAvg") { int n = Math.Max(2, (int)Num.Parse(Val(e, "c:period", "2"), 2)); bool open = false; for (int i = n - 1; i < x.Count; i++) { double t = 0; for (int k = 0; k < n; k++) t += y[i - k]; double a = sx(x[i]), b = s.G.Val.At(t / n); if (!open) path.MoveTo(a, b); else path.LineTo(a, b); open = true; } if (!open) continue; to.Add(new ShapeNode(TextFace.PathGeometryOf(path, Mat.Identity, false), null, p)); continue; }
                if (kind == "exp") { double[] k = Fit(x, y.ConvertAll(v => Math.Log(Math.Max(1e-300, v))), 1); if (k != null) f = u => Math.Exp(k[0] + k[1] * u); } else if (kind == "log") { double[] k = Fit(x.ConvertAll(u => Math.Log(Math.Max(1e-300, u))), y, 1); if (k != null) f = u => k[0] + k[1] * Math.Log(Math.Max(1e-300, u)); } else if (kind == "power") { double[] k = Fit(x.ConvertAll(u => Math.Log(Math.Max(1e-300, u))), y.ConvertAll(v => Math.Log(Math.Max(1e-300, v))), 1); if (k != null) f = u => Math.Exp(k[0]) * Math.Pow(u, k[1]); }
                else { double[] k = Fit(x, y, kind == "poly" ? Math.Max(2, Math.Min(6, (int)Num.Parse(Val(e, "c:order", "2"), 2))) : 1); if (k != null) f = u => { double r = 0; for (int i = k.Length - 1; i >= 0; i--) r = r * u + k[i]; return r; }; }
                if (f == null) continue; x0 -= Num.Parse(Val(e, "c:backward", "0"), 0); x1 += Num.Parse(Val(e, "c:forward", "0"), 0); for (int i = 0; i <= 60; i++) { double u = x0 + (x1 - x0) * i / 60, a = plane ? s.G.Cat.At(u) : s.G.Cat.P0 + (s.G.Cat.P1 - s.G.Cat.P0) * (s.G.Cat.Between ? (u - 0.5) / s.G.Cat.Count : (u - 1) / Math.Max(1, s.G.Cat.Count - 1)), b = s.G.Val.At(f(u)); if (double.IsNaN(b)) continue; if (path.IsEmpty) path.MoveTo(a, b); else path.LineTo(a, b); } if (!path.IsEmpty) to.Add(new ShapeNode(TextFace.PathGeometryOf(path, Mat.Identity, false), null, p));
            }
        }

        /// <summary>Coefficients of the polynomial that fits best, the constant first.</summary>
        static double[] Fit(List<double> x, List<double> y, int degree)
        {
            int n = Math.Min(degree, x.Count - 1) + 1; var a = new double[n, n + 1]; for (int k = 0; k < x.Count; k++) { var p = new double[2 * n]; p[0] = 1; for (int i = 1; i < 2 * n; i++) p[i] = p[i - 1] * x[k]; for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) a[i, j] += p[i + j]; a[i, n] += p[i] * y[k]; } }
            for (int i = 0; i < n; i++) { int best = i; for (int k = i + 1; k < n; k++) if (Math.Abs(a[k, i]) > Math.Abs(a[best, i])) best = k; if (Math.Abs(a[best, i]) < 1e-300) return null; for (int j = 0; j <= n; j++) { double t = a[i, j]; a[i, j] = a[best, j]; a[best, j] = t; } for (int k = 0; k < n; k++) { if (k == i) continue; double q = a[k, i] / a[i, i]; for (int j = i; j <= n; j++) a[k, j] -= q * a[i, j]; } } var r = new double[n]; for (int i = 0; i < n; i++) r[i] = a[i, n] / a[i, i]; return r;
        }

        // ------------------------------------------------------------------ pies

        static double Explosion(ChartSeries s, int i) { El p, x = s.Points.TryGetValue(i, out p) ? p.K("c:explosion") : null; if (x == null) x = s.E.K("c:explosion"); return x == null ? 0 : Math.Max(0, Math.Min(4, x.Dbl("val", 0) / 100)); }

        void Pies(Rect box, Group g, Group labels, bool tight)
        {
            foreach (ChartGroup q in groups)
            {
                if (q.Kind != ChartKind.Pie && q.Kind != ChartKind.Doughnut || q.S.Count == 0) continue; double start = q.Number("c:firstSliceAng", 0), hole = q.Kind == ChartKind.Doughnut ? Math.Max(0.1, Math.Min(0.9, q.Number("c:holeSize", 50) / 100)) : 0, blow = 0, tilt = 1, deep = 0; ChartSeries outer = q.S[q.S.Count - 1]; for (int i = 0; i < outer.Count; i++) blow = Math.Max(blow, Explosion(outer, i));
                if (q.Solid) { El v3 = chart.K("c:view3D"), rx = v3 == null ? null : v3.K("c:rotX"), ry = v3 == null ? null : v3.K("c:rotY"); double r = rx == null ? 30 : rx.Dbl("val", 30); tilt = Math.Max(0.25, Math.Min(1, Math.Sin(Math.Max(10, Math.Min(90, r)) * Math.PI / 180))); if (ry != null) start += ry.Dbl("val", 0); }
                bool outside = false; double em = font.Size * Num.Pt; for (int i = 0; i < outer.Count && !outside; i++) { string w; El look; Manual m; Caption k = TextOf(outer, i, out w, out look, out m); if (k != null && w == "outEnd") outside = true; } double pad = tight ? 0 : outside ? em * 1.6 : 2, rad = Math.Max(4, Math.Min(box.Width / 2 - pad, (box.Height / 2 - pad) / tilt * (q.Solid ? 0.88 : 1))) / (1 + blow), cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2; if (q.Solid) { deep = rad * 0.22 * Math.Sqrt(1 - tilt * tilt); cy -= deep / 2; } int rings = q.Kind == ChartKind.Doughnut ? q.S.Count : 1; double ring = rad * (1 - hole) / rings;
                for (int s0 = 0; s0 < rings; s0++)
                {
                    ChartSeries s = q.S[s0]; double r0 = q.Kind == ChartKind.Doughnut ? rad * hole + s0 * ring : 0, r1 = q.Kind == ChartKind.Doughnut ? r0 + ring : rad, sum = Sum(s), at = start; if (sum <= 0) continue; var walls = new Group(); var tops = new Group(); g.Add(walls); var all = new Rect(cx - r1, cy - r1 * tilt, 2 * r1, 2 * r1 * tilt);
                    for (int i = 0; i < s.Count; i++)
                    {
                        double v = s.At(i); if (double.IsNaN(v) || v == 0) continue; double sweep = Math.Abs(v) / sum * 360, mid = (at + sweep / 2) * Math.PI / 180, ex = Explosion(s, i) * r1 * (s0 == rings - 1 ? 1 : 0), ox = cx + Math.Sin(mid) * ex, oy = cy - Math.Cos(mid) * ex * tilt; var sb = new Rect(ox - r1, oy - r1 * tilt, 2 * r1, 2 * r1 * tilt); Brush fill = FillOf(s, i, sb); Pen edge = EdgeOf(s, i, sb);
                        if (deep > 0) Wall(walls, ox, oy, r1, tilt, deep, at, sweep, fill); tops.Add(new ShapeNode(Slice(ox, oy, r0, r1, tilt, at, sweep), fill, edge)); string where; El look; Manual m; Caption k = TextOf(s, i, out where, out look, out m);
                        if (k != null)
                        {
                            double dx = Math.Sin(mid), dy = -Math.Cos(mid) * tilt, reach; bool fits = true; if (where == null) where = q.Kind == ChartKind.Doughnut ? "ctr" : "bestFit"; double inner = r1 - Math.Abs(dx) * k.W / 2 - Math.Abs(dy) * k.H / 2 - em * 0.25;
                            if (where == "bestFit") { double chord = 2 * Math.Max(1, inner) * Math.Sin(Math.Min(180, sweep) * Math.PI / 360); fits = sweep >= 180 || chord >= Math.Min(k.W, k.H * 1.6) * 0.95 && inner > r1 * 0.35; where = fits ? "inEnd" : "outEnd"; }
                            if (q.Kind == ChartKind.Doughnut) reach = (r0 + r1) / 2; else if (where == "ctr") reach = r1 * 0.55; else if (where == "inEnd") reach = Math.Max(r1 * 0.4, inner); else reach = r1 + Math.Abs(dx) * k.W / 2 + Math.Abs(dy) * k.H / 2 + em * 0.3; Tell(labels, k, ox + dx * reach, oy + dy * reach + (where == "outEnd" && dy > 0 ? deep : 0), look, m);
                        }
                        at += sweep;
                    }
                    g.Add(Effects.Apply(tops, all, EffectOf(s), Mat.Identity));
                }
            }
        }

        static Point Around(double x, double y, double r, double tilt, double deg) { double a = deg * Math.PI / 180; return new Point(x + Math.Sin(a) * r, y - Math.Cos(a) * r * tilt); }

        static Geometry Slice(double x, double y, double r0, double r1, double tilt, double from, double sweep)
        {
            var g = new StreamGeometry { FillRule = FillRule.EvenOdd }; var size = new Size(r1, r1 * tilt); var hole = new Size(r0, r0 * tilt);
            using (StreamGeometryContext k = g.Open())
            {
                if (sweep >= 359.99) { k.BeginFigure(Around(x, y, r1, tilt, 0), true, true); k.ArcTo(Around(x, y, r1, tilt, 180), size, 0, false, SweepDirection.Clockwise, true, false); k.ArcTo(Around(x, y, r1, tilt, 360), size, 0, false, SweepDirection.Clockwise, true, false); if (r0 > 0) { k.BeginFigure(Around(x, y, r0, tilt, 0), true, true); k.ArcTo(Around(x, y, r0, tilt, 180), hole, 0, false, SweepDirection.Clockwise, true, false); k.ArcTo(Around(x, y, r0, tilt, 360), hole, 0, false, SweepDirection.Clockwise, true, false); } }
                else { bool large = sweep > 180; if (r0 <= 0) k.BeginFigure(new Point(x, y), true, true); else k.BeginFigure(Around(x, y, r0, tilt, from), true, true); k.LineTo(Around(x, y, r1, tilt, from), true, false); k.ArcTo(Around(x, y, r1, tilt, from + sweep), size, 0, large, SweepDirection.Clockwise, true, false); if (r0 > 0) { k.LineTo(Around(x, y, r0, tilt, from + sweep), true, false); k.ArcTo(Around(x, y, r0, tilt, from), hole, 0, large, SweepDirection.Counterclockwise, true, false); } }
            }
            g.Freeze(); return g;
        }

        /// <summary>The visible front of the edge of a flat cylinder.</summary>
        static void Wall(Group to, double x, double y, double r, double tilt, double deep, double from, double sweep, Brush fill)
        {
            if (fill == null) return; for (int turn = -1; turn <= 1; turn++)
            {
                double a = Math.Max(90, (from % 360) + turn * 360), b = Math.Min(270, (from % 360) + turn * 360 + sweep); if (b - a < 0.05) continue; var g = new StreamGeometry(); var size = new Size(r, r * tilt); Point p = Around(x, y, r, tilt, a), q = Around(x, y, r, tilt, b);
                using (StreamGeometryContext k = g.Open()) { k.BeginFigure(p, true, true); k.ArcTo(q, size, 0, false, SweepDirection.Clockwise, true, false); k.LineTo(new Point(q.X, q.Y + deep), true, false); k.ArcTo(new Point(p.X, p.Y + deep), size, 0, false, SweepDirection.Counterclockwise, true, false); } g.Freeze(); to.Add(new ShapeNode(g, fill, null)); to.Add(new ShapeNode(g, shade, null));
            }
        }
        static readonly Brush shade = Paints.Solid(Color.FromArgb(80, 0, 0, 0));

        // ------------------------------------------------------------------ radar

        void Radar(ChartGroup g, Rect box, Group to, Group labels, bool tight)
        {
            ChartAxis cat = g.Cat, val = g.Val; int n = cat.Count; if (n < 1) return; double em = cat.Font.Size * Num.Pt, wide = 0, high = 0; var names = new Caption[n]; bool named = !cat.Deleted && cat.Side != "none"; if (named) for (int i = 0; i < n; i++) { names[i] = Words(cat.Names[i], cat.Font, W * 0.25, TextAlign.Center); wide = Math.Max(wide, names[i].W); high = Math.Max(high, names[i].H); }
            double r = Math.Max(4, Math.Min(box.Width / 2 - (tight ? 0 : wide + em * 0.5), box.Height / 2 - (tight ? 0 : high + em * 0.4))), cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2; val.P0 = 0; val.P1 = r; val.Level = false; Scale(val, r); val.Reverse = false; Func<int, double, Point> at = (i, d) => Around(cx, cy, d, 1, 360.0 * i / n);
            El grid = val.E.K("c:majorGridlines"); Pen gp = grid == null ? null : LineAt(grid, Quiet, 1, true); if (gp != null) foreach (double t in val.Ticks) { double d = val.At(t); if (d < 1) continue; var p = new PathData(); for (int i = 0; i < n; i++) { Point q = at(i, d); if (i == 0) p.MoveTo(q.X, q.Y); else p.LineTo(q.X, q.Y); } p.ClosePath(); to.Add(new ShapeNode(TextFace.PathGeometryOf(p, Mat.Identity, false), null, gp)); }
            Pen sp = val.Deleted ? null : LineAt(val.E, Quiet, 1, true); if (sp != null) for (int i = 0; i < n; i++) { Point q = at(i, r); to.Add(new LineNode(cx, cy, q.X, q.Y, sp)); } bool filled = g.Get("c:radarStyle", "standard") == "filled";
            foreach (ChartSeries s in g.S)
            {
                var q = new List<Point>(); var ids = new List<int>(); for (int i = 0; i < s.Count && i < n; i++) { double v = s.At(i); if (double.IsNaN(v)) { if (blanks != "zero") continue; v = val.Min; } q.Add(at(i, val.At(v))); ids.Add(i); } if (q.Count == 0) continue;
                if (filled) { var p = new PathData(); Curve(p, q, false, true); p.ClosePath(); Rect all = Rect.Empty; foreach (Point k in q) all.Union(k); to.Add(new ShapeNode(TextFace.PathGeometryOf(p, Mat.Identity, false), FillOf(s, -1, all), EdgeOf(s, -1, all))); }
                else { Pen p = paint.Line(StrokeOf(s, -1, 3), box, 0); if (p != null) { var d = new PathData(); Curve(d, q, false, true); d.ClosePath(); to.Add(new ShapeNode(TextFace.PathGeometryOf(d, Mat.Identity, false), null, p)); } for (int i = 0; i < q.Count; i++) Marker(to, s, ids[i], q[i].X, q[i].Y, 0); }
                for (int i = 0; i < q.Count; i++) Beside(labels, s, ids[i], q[i].X, q[i].Y, 4, "t");
            }
            if (named) for (int i = 0; i < n; i++) { double a = 2 * Math.PI * i / n; Point q = at(i, r + em * 0.4); Put(to, names[i], q.X + Math.Sin(a) * names[i].W / 2, q.Y - Math.Cos(a) * names[i].H / 2, 0); }
            if (!val.Deleted && val.Side != "none") foreach (double t in val.Ticks) { Caption k = Words(NumberFormat.Format(val.Format, t, from1904), val.Font, 1e5, TextAlign.End); Put(to, k, cx - k.W / 2 - em * 0.35, cy - val.At(t), 0); }
        }
    }
}
