using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>
    /// Charts of Word documents and slides, drawn from the values that are saved with them. What the file
    /// leaves open (scales, sizes, colours) is chosen by the rules that Office uses.
    /// </summary>
    sealed partial class Chart
    {
        readonly Package pkg; readonly string part; readonly ShapePainter paint; readonly ColorContext c; readonly DrawingTree tree; readonly El root, chart, plot; readonly int style = 2; readonly bool from1904, sized; readonly TextFormat font = new TextFormat { Size = 10 };
        readonly List<ChartGroup> groups = new List<ChartGroup>(); readonly List<ChartAxis> axes = new List<ChartAxis>(); readonly TextPlace place; double W, H; int bars; string blanks = "gap";

        public Chart(Package pkg, string part, ShapePainter paint, ColorContext outer, DrawingTree tree)
        {
            this.pkg = pkg; this.part = part; this.paint = paint; this.tree = tree; c = outer; root = pkg.Xml(part); chart = root == null ? null : root.K("c:chart"); if (chart == null) throw new DocumentException("The chart is damaged."); plot = chart.K("c:plotArea"); string th = pkg.RelByKind(part, "themeOverride"); El map = root.K("c:clrMapOvr");
            if (th != null && pkg.Has(th)) { var own = new ColorContext(outer.Theme.With(pkg, th), map); if (map == null) own.Map = outer.Map; c = own; } else if (map != null) c = new ColorContext(outer.Theme, map);
            El st = root.K("c:style"); if (st != null) style = Math.Max(1, Math.Min(48, st.Int("val", 2))); El d4 = root.K("c:date1904"); from1904 = d4 != null && d4.Bool("val", true); El bl = chart.K("c:dispBlanksAs"); if (bl != null) blanks = bl.A("val", "zero");
            place = new TextPlace { C = c, Part = part, Paint = paint }; font.Ink = c.Scheme("tx1"); El def = root.Path("c:txPr"); sized = SizeGiven(def); Over(font, def); if (plot != null) Read();
        }

        // ------------------------------------------------------------------ reading

        static El RunOf(El txPr) { El p = txPr == null ? null : txPr.K("a:p"), q = p == null ? null : p.K("a:pPr"); return q == null ? null : q.K("a:defRPr"); }
        static bool SizeGiven(El txPr) { El r = RunOf(txPr); return r != null && r.Has("sz"); }
        static TextFormat Over(TextFormat f, El txPr) { return f.Apply(RunOf(txPr)); }
        TextFormat FontOf(El e) { return Over(font.Clone(), e == null ? null : e.K("c:txPr")); }
        static string Val(El e, string name, string fallback) { El k = e == null ? null : e.K(name); return k == null ? fallback : k.A("val", fallback); }
        static bool On(El e, string name, bool fallback) { El k = e == null ? null : e.K(name); return k == null ? fallback : k.Bool("val", true); }

        void Read()
        {
            foreach (El e in plot.Kids)
            {
                if (e.Name.EndsWith("Ax", StringComparison.Ordinal)) { if (e.Name != "c:serAx") axes.Add(new ChartAxis(e)); continue; }
                ChartKind k; bool pseudo = false; switch (e.Name)
                {
                    case "c:barChart": case "c:bar3DChart": k = ChartKind.Bar; break; case "c:lineChart": case "c:line3DChart": k = ChartKind.Line; break; case "c:areaChart": case "c:area3DChart": k = ChartKind.Area; break; case "c:pieChart": case "c:pie3DChart": case "c:ofPieChart": k = ChartKind.Pie; break;
                    case "c:doughnutChart": k = ChartKind.Doughnut; break; case "c:scatterChart": k = ChartKind.Scatter; break; case "c:bubbleChart": k = ChartKind.Bubble; break; case "c:radarChart": k = ChartKind.Radar; break; case "c:stockChart": k = ChartKind.Stock; break; case "c:surfaceChart": case "c:surface3DChart": k = ChartKind.Line; pseudo = true; break; default: continue;
                }
                var g = new ChartGroup { E = e, Kind = k, Solid = e.Name.IndexOf("3D", StringComparison.Ordinal) > 0 }; string gr = Val(e, "c:grouping", "clustered"); g.Stacked = gr == "stacked" || gr == "percentStacked"; g.Percent = gr == "percentStacked"; g.Across = k == ChartKind.Bar && Val(e, "c:barDir", "col") == "bar"; g.Vary = On(e, "c:varyColors", k == ChartKind.Pie || k == ChartKind.Doughnut); if (pseudo) g.Vary = false;
                foreach (El a in e.Ks("c:axId")) g.Ids.Add(a.A("val")); foreach (El q in e.Ks("c:ser")) g.S.Add(new ChartSeries(q, g)); g.S.Sort((a, b) => Order(a).CompareTo(Order(b))); for (int i = 0; i < g.S.Count; i++) g.S[i].Place = i; groups.Add(g);
            }
            foreach (ChartAxis a in axes) { a.Cross = axes.Find(b => b.Id == a.CrossId && b != a); a.Font = FontOf(a.E); El body = a.E.Path("c:txPr", "a:bodyPr"); if (body != null && body.Has("rot")) { double r = body.Dbl("rot", 0) / 60000; if (Math.Abs(r) <= 90) { a.Rot = r; a.FreeRot = false; } } if (body != null && !body.Has("rot") && body.A("vert", "horz") != "horz") { a.Rot = body.A("vert") == "vert270" ? -90 : 90; a.FreeRot = false; } }
            foreach (ChartGroup g in groups)
            {
                if (g.Kind == ChartKind.Pie || g.Kind == ChartKind.Doughnut) continue; List<ChartAxis> mine = axes.FindAll(a => g.Ids.Contains(a.Id)); if (mine.Count < 2) foreach (ChartAxis a in axes) if (!mine.Contains(a) && mine.Count < 2) mine.Add(a); bool points = g.Kind == ChartKind.Scatter || g.Kind == ChartKind.Bubble;
                foreach (ChartAxis a in mine) if (points ? a.Level && g.Cat == null : !a.Values && g.Cat == null) g.Cat = a; foreach (ChartAxis a in mine) if (a != g.Cat && g.Val == null) g.Val = a;
                if (g.Cat == null) { g.Cat = Invented(points ? "c:valAx" : "c:catAx", g.Across ? "l" : "b"); } if (g.Val == null) { g.Val = Invented("c:valAx", g.Across ? "b" : "l"); } if (g.Cat.Cross == null) g.Cat.Cross = g.Val; if (g.Val.Cross == null) g.Val.Cross = g.Cat; g.Cat.Used = g.Val.Used = true; Stack(g); if (g.Kind == ChartKind.Bar) bars += g.Stacked ? 1 : g.S.Count;
            }
            axes.RemoveAll(a => !a.Used); foreach (ChartAxis a in axes) if (!a.Values) Categories(a);
        }

        static int Order(ChartSeries s) { El o = s.E.K("c:order"); return o == null ? s.Idx : o.Int("val", s.Idx); }

        ChartAxis Invented(string name, string pos) { var e = new El(name); var d = new El("c:delete"); d.SetAttributes(new[] { "val", "1" }); e.Add(d); var p = new El("c:axPos"); p.SetAttributes(new[] { "val", pos }); e.Add(p); var a = new ChartAxis(e) { Font = font }; axes.Add(a); return a; }

        static void Stack(ChartGroup g)
        {
            int n = 0; foreach (ChartSeries s in g.S) n = Math.Max(n, s.Count); var up = new double[n]; var down = new double[n]; var sum = new double[n]; if (g.Percent) foreach (ChartSeries s in g.S) for (int i = 0; i < s.Count; i++) if (!double.IsNaN(s.At(i))) sum[i] += Math.Abs(s.At(i));
            foreach (ChartSeries s in g.S)
            {
                s.From = new double[s.Count]; s.To = new double[s.Count];
                for (int i = 0; i < s.Count; i++)
                {
                    double v = s.At(i); if (g.Percent && !double.IsNaN(v)) v = sum[i] > 0 ? v / sum[i] : 0; if (!g.Stacked) { s.To[i] = v; continue; } if (double.IsNaN(v)) { s.To[i] = double.NaN; s.From[i] = up[i]; if (g.Kind != ChartKind.Bar) s.To[i] = up[i]; continue; }
                    // Lines and areas add up everything, bars keep negative values below the axis.
                    if (v >= 0 || g.Kind != ChartKind.Bar) { s.From[i] = up[i]; up[i] += v; s.To[i] = up[i]; } else { s.From[i] = down[i]; down[i] += v; s.To[i] = down[i]; }
                }
            }
        }

        void Categories(ChartAxis a)
        {
            ChartSeries with = null; int n = 0; foreach (ChartGroup g in groups) if (g.Cat == a) foreach (ChartSeries s in g.S) { n = Math.Max(n, s.Count); if (s.Cat != null) { n = Math.Max(n, s.Cat.Count); if (with == null || with.Cat.Count < s.Cat.Count) with = s; } } a.Count = Math.Max(1, n); ChartData d = with == null ? null : with.Cat; a.Names = new string[a.Count]; string fmt = a.Format ?? (d == null ? null : d.Format);
            for (int i = 0; i < a.Count; i++) a.Names[i] = d == null ? (i < n ? (i + 1).ToString(CultureInfo.CurrentCulture) : "") : d.S != null ? (i < d.S.Length ? d.S[i] ?? "" : "") : i < d.V.Length ? NumberFormat.Format(fmt, d.V[i], from1904) : ""; if (d != null) a.Outer = d.Outer;
            foreach (ChartAxis b in axes) if (b.Cross == a || a.Cross == b) { string x = b.V("c:crossBetween"); if (x != null) a.Between = x != "midCat"; } bool areaOnly = true; foreach (ChartGroup g in groups) if (g.Cat == a && g.Kind != ChartKind.Area) areaOnly = false; foreach (ChartGroup g in groups) if (g.Cat == a && g.Kind == ChartKind.Bar) a.Between = true; if (areaOnly && a.Dates) a.Between = false;
            if (a.Dates && d != null && d.S == null && d.V.Length > 0)
            {
                a.Days = new double[a.Count]; double lo = double.MaxValue, hi = double.MinValue, gap = double.MaxValue; for (int i = 0; i < a.Count; i++) { double v = i < d.V.Length ? d.V[i] : double.NaN; if (double.IsNaN(v)) v = i > 0 ? a.Days[i - 1] : 0; if (from1904) v += 1462; a.Days[i] = v; lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
                var sorted = (double[])a.Days.Clone(); Array.Sort(sorted); for (int i = 1; i < sorted.Length; i++) if (sorted[i] > sorted[i - 1]) gap = Math.Min(gap, sorted[i] - sorted[i - 1]); double min = a.Scaling("c:min"), max = a.Scaling("c:max"); a.FirstDay = double.IsNaN(min) ? lo : min + (from1904 ? 1462 : 0); a.LastDay = double.IsNaN(max) ? hi : max + (from1904 ? 1462 : 0); a.Unit = a.V("c:baseTimeUnit") ?? (gap >= 364 && gap < double.MaxValue ? "years" : gap >= 28 && gap < double.MaxValue ? "months" : "days"); if (a.LastDay < a.FirstDay || a.LastDay - a.FirstDay > 400000) a.Days = null;
            }
        }

        // ------------------------------------------------------------------ colours

        Color Accent(int i) { return c.Scheme("accent" + (i % 6 + 1)); }
        static Color Mix(Color a, Color b, double t) { return Color.FromArgb(255, (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t)); }
        Color Quiet { get { return Mix(c.Scheme("tx1"), c.Scheme("bg1"), 0.525); } }

        /// <summary>Colour of a series or a point for which the file does not give any.</summary>
        Color Automatic(int i, int n)
        {
            int k = (style - 1) % 8 + 1;
            if (k == 2)
            {
                Color a = Accent(i); switch (i / 6 % 9) { case 0: return a; case 1: return Mix(a, Colors.Black, 0.4); case 2: return Mix(Mix(a, Colors.Black, 0.2), Colors.White, 0.2); case 3: return Mix(a, Colors.Black, 0.2); case 4: return Mix(a, Colors.White, 0.4); case 5: return Mix(a, Colors.Black, 0.5); case 6: return Mix(a, Colors.White, 0.3); case 7: return Mix(a, Colors.Black, 0.3); default: return Mix(a, Colors.White, 0.5); }
            }
            double t = n <= 1 ? 0.5 : (i % n) / (n - 1.0); if (k == 1) return Mix(Mix(c.Scheme("tx1"), c.Scheme("bg1"), 0.35), c.Scheme("bg1"), t * 0.65); Color b = c.Scheme("accent" + (k - 2)); return t < 0.5 ? Mix(b, Colors.Black, (0.5 - t) * 0.9) : Mix(b, Colors.White, (t - 0.5) * 0.9);
        }

        int Total { get { int n = 0; foreach (ChartGroup g in groups) foreach (ChartSeries s in g.S) n = Math.Max(n, s.Idx + 1); return n; } }

        static El Shape(El e) { return e == null ? null : e.K("c:spPr"); }
        Styled Style(El e) { return e == null ? null : new Styled(e, c, part); }

        /// <summary>Fill of an area of a series: a bar, a slice, an area.</summary>
        Brush FillOf(ChartSeries s, int point, Rect box)
        {
            El p; El own = point >= 0 && s.Points.TryGetValue(point, out p) ? ShapePainter.FillOf(Shape(p)) : null, all = ShapePainter.FillOf(Shape(s.E)); bool vary = s.G.Vary && s.G.S.Count == 1 && point >= 0; if (own != null) return paint.Fill(Style(own), box, 0);
            if (all != null) { if (point >= 0 && s.At(point) < 0 && On(s.E, "c:invertIfNegative", false) && all.Name == "a:solidFill") return Paints.White; return paint.Fill(Style(all), box, 0); }
            return Paints.Solid(vary || s.G.Vary && (s.G.Kind == ChartKind.Pie || s.G.Kind == ChartKind.Doughnut) && point >= 0 ? Automatic(point, s.Count) : Automatic(s.Idx, Total));
        }

        Pen EdgeOf(ChartSeries s, int point, Rect box) { El p; El own = point >= 0 && s.Points.TryGetValue(point, out p) ? Shape(p) : null; El ln = own == null ? null : own.K("a:ln"); if (ln == null) { El q = Shape(s.E); ln = q == null ? null : q.K("a:ln"); } return ln == null ? null : paint.Line(new LineSpec().Apply(Style(ln)), box, 0); }

        Styled EffectOf(ChartSeries s) { El q = Shape(s.E), f = q == null ? null : q.K("a:effectLst"); return f == null || f.Kids.Count == 0 ? null : Style(f); }

        /// <summary>Line of a series in a line chart.</summary>
        LineSpec StrokeOf(ChartSeries s, int point, double wide)
        {
            var l = new LineSpec { W = wide, Cap = "rnd", Fill = Solid(Automatic(s.Idx, Total)) }; El q = Shape(s.E), p, ln = q == null ? null : q.K("a:ln"); if (ln != null) l.Apply(Style(ln)); if (point >= 0 && s.Points.TryGetValue(point, out p)) { El r = Shape(p); if (r != null && r.K("a:ln") != null) l.Apply(Style(r.K("a:ln"))); } return l;
        }

        Styled Solid(Color k) { var e = new El("a:solidFill"); var v = new El("a:srgbClr"); v.SetAttributes(new[] { "val", k.R.ToString("X2") + k.G.ToString("X2") + k.B.ToString("X2") }); e.Add(v); return new Styled(e, c, part); }

        Pen LineAt(El holder, Color fallback, double wide, bool draw)
        {
            El q = Shape(holder), ln = q == null ? null : q.K("a:ln"); if (ln == null && !draw) return null; var l = new LineSpec { W = wide, Fill = Solid(fallback) }; if (ln != null) l.Apply(Style(ln)); return paint.Line(l, new Rect(0, 0, W, H), 0);
        }

        // ------------------------------------------------------------------ texts

        Caption Words(string s, TextFormat f, double max, TextAlign align) { return Words(s, f.Style(place, 1), max, align); }

        static Caption Words(string s, RunStyle st, double max, TextAlign align)
        {
            var r = new Caption(); var g = new Group(); var lines = new List<KeyValuePair<TextPara, TextLine>>();
            foreach (string q in (s ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n')) { var t = new TextPara { MinLineFactor = 1.2, Mark = st }; t.Add(q, st); t.Prepare(); int at = 0; while (true) { TextLine l = t.Fill(at, 0, max, true); lines.Add(new KeyValuePair<TextPara, TextLine>(t, l)); r.W = Math.Max(r.W, l.Width); r.H += l.Height; at = l.End; if (l.Last || lines.Count > 60) break; } }
            double y = 0; foreach (var k in lines) { k.Value.Limit = r.W; k.Key.Place(k.Value, align, r.W, y + k.Value.Ascent + k.Value.Leading, g, g); y += k.Value.Height; } r.N = g; return r;
        }

        /// <summary>Formatted text of a title or a label.</summary>
        Caption Rich(El rich, TextFormat f, double max, Func<string, string, string> field)
        {
            var p = new TextPlace { C = c, Part = part, Paint = paint, Field = field }; var mid = new El("a:lstStyle"); var lv = new El("a:lvl1pPr"); lv.SetAttributes(new[] { "algn", "ctr" }); mid.Add(lv); p.Styles.Add(mid); p.Styles.Add(rich.K("a:lstStyle")); p.Shape = q => q.CopyFrom(f); var t = new TextBody(rich, p, new El[0]) { L = 0, T = 0, R = 0, B = 0, Wrap = true }; double most, least; t.Extent(out most, out least);
            var r = new Caption { W = Math.Min(max, most + 0.5) }; r.H = t.Height(r.W); r.N = t.Draw(new Rect(0, 0, r.W, r.H)); return r;
        }

        /// <summary>Puts a caption with its middle at a point.</summary>
        static void Put(Group to, Caption k, double x, double y, double rot)
        {
            if (k == null || k.N == null) return; var g = new Group { M = Mat.Translate(-k.W / 2, -k.H / 2).Mul(Mat.Rotate(rot)).Mul(Mat.Translate(x, y)) }; g.Add(k.N); to.Add(g);
        }

        static double Turn(El body, double fallback) { if (body == null) return fallback; if (body.Has("rot")) { double r = body.Dbl("rot", 0) / 60000; if (Math.Abs(r) < 360) return r; } string v = body.A("vert", "horz"); return v == "vert270" ? -90 : v == "vert" || v == "eaVert" ? 90 : fallback; }

        // ------------------------------------------------------------------ manual layout

        struct Manual { public bool Set, Inner; public double X, Y, W, H; public bool EdgeX, EdgeY; public bool HasX, HasY, HasSize; }

        static Manual LayoutOf(El e)
        {
            var m = new Manual(); El l = e == null ? null : e.K("c:layout"); l = l == null ? null : l.K("c:manualLayout"); if (l == null) return m; m.Set = true; m.Inner = Val(l, "c:layoutTarget", "outer") == "inner"; m.EdgeX = Val(l, "c:xMode", "factor") == "edge"; m.EdgeY = Val(l, "c:yMode", "factor") == "edge"; El x = l.K("c:x"), y = l.K("c:y"), w = l.K("c:w"), h = l.K("c:h");
            if (x != null) { m.X = x.Dbl("val", 0); m.HasX = true; } if (y != null) { m.Y = y.Dbl("val", 0); m.HasY = true; } if (w != null && h != null) { m.W = w.Dbl("val", 0); m.H = h.Dbl("val", 0); if (Val(l, "c:wMode", "factor") == "edge") m.W -= m.X; if (Val(l, "c:hMode", "factor") == "edge") m.H -= m.Y; m.HasSize = m.W > 0.001 && m.H > 0.001; } return m;
        }

        // ------------------------------------------------------------------ the whole chart

        public Node Draw(double w, double h)
        {
            W = w; H = h; var g = new Group(); if (w < 4 || h < 4) return g; var all = new Rect(0, 0, w, h); El sp = Shape(root); double pad = Math.Min(10, Math.Min(w, h) * 0.03), round = On(root, "c:roundedCorners", false) ? Math.Min(w, h) * 0.05 : 0;
            Brush back = paint.Fill(Style(ShapePainter.FillOf(sp)), all, 0); Pen frame = LineAt(root, Quiet, 1, false); if (back != null || frame != null) { var r = new RectangleGeometry(all, round, round); r.Freeze(); g.Add(new ShapeNode(r, back, frame)); }
            var free = new Rect(pad, pad, Math.Max(1, w - 2 * pad), Math.Max(1, h - 2 * pad)); var top = new Group(); if (plot == null) return g;
            Heading(ref free, top); Legend(ref free, top); var body = new Group(); g.Add(body); Plot(free, body); g.Add(top); UserShapes(g); return g;
        }

        string AutoTitle() { ChartSeries only = null; foreach (ChartGroup q in groups) foreach (ChartSeries s in q.S) { if (only != null) return null; only = s; } return only == null ? null : only.Name; }

        void Heading(ref Rect free, Group to)
        {
            El t = chart.K("c:title"); string auto = AutoTitle(); if (t == null && (On(chart, "c:autoTitleDeleted", false) || auto == null)) return; TextFormat f = font.Clone(); f.Size = sized ? font.Size * 1.2 : 18; f.Bold = true; Over(f, t == null ? null : t.K("c:txPr"));
            El tx = t == null ? null : t.K("c:tx"), rich = tx == null ? null : tx.K("c:rich"); double max = W * 0.92; string name = tx == null ? null : ChartData.Name(tx); Caption k = rich != null ? Rich(rich, f, max, null) : Words(name ?? auto ?? "Chart Title", f, max, TextAlign.Center); if (k.H < 1) return;
            double rot = Turn(rich == null ? t == null ? null : t.Path("c:txPr", "a:bodyPr") : rich.K("a:bodyPr"), 0), a = Math.Abs(Math.Sin(rot * Math.PI / 180)), b = Math.Abs(Math.Cos(rot * Math.PI / 180)), kw = k.W * b + k.H * a, kh = k.W * a + k.H * b, x = W / 2, y = free.Y + kh / 2 - Math.Min(2, free.Y * 0.2); Manual m = LayoutOf(t); if (m.HasX) x = m.EdgeX ? m.X * W + kw / 2 : x + m.X * W; if (m.HasY) y = m.EdgeY ? m.Y * H + kh / 2 : y + m.Y * H;
            var box = new Rect(x - kw / 2, y - kh / 2, kw, kh); Brush fill = paint.Fill(Style(ShapePainter.FillOf(Shape(t))), box, 0); Pen pen = LineAt(t, Quiet, 1, false); if (fill != null || pen != null) { box.Inflate(4, 2); to.Add(new ShapeNode(ShapePainter.Box(box), fill, pen)); }
            Put(to, k, x, y, rot); if (t != null && On(t, "c:overlay", false)) return; double used = Math.Min(free.Height * 0.5, free.Y + kh + Math.Max(3, k.H * 0.2) - free.Y); if (m.HasY && m.EdgeY && m.Y > 0.6) free.Height -= used; else { free.Y += used; free.Height -= used; }
        }

        // ------------------------------------------------------------------ legend

        sealed class Entry { public ChartSeries S; public int Point = -1; public string Text; public Caption K; public int Index; public El Trend; }

        List<Entry> Entries()
        {
            var r = new List<Entry>(); int index = 0;
            foreach (ChartGroup g in groups)
            {
                if (g.Vary && g.S.Count == 1 && (g.Kind == ChartKind.Pie || g.Kind == ChartKind.Doughnut || g.Kind == ChartKind.Bar || g.Kind == ChartKind.Bubble) || g.Kind == ChartKind.Pie || g.Kind == ChartKind.Doughnut)
                {
                    if (g.S.Count == 0) continue; ChartSeries s = g.S[0]; for (int i = 0; i < s.Count; i++) { string n = s.Cat == null ? (i + 1).ToString() : s.Cat.S != null ? i < s.Cat.S.Length ? s.Cat.S[i] : null : i < s.Cat.V.Length ? NumberFormat.Format(s.Cat.Format, s.Cat.V[i], from1904) : null; r.Add(new Entry { S = s, Point = i, Text = n ?? (i + 1).ToString(), Index = index++ }); }
                }
                else foreach (ChartSeries s in g.S) r.Add(new Entry { S = s, Text = s.Name ?? "Series" + (s.Idx + 1), Index = s.Idx });
            }
            foreach (ChartGroup g in groups) foreach (ChartSeries s in g.S) foreach (El t in s.E.Ks("c:trendline")) { El n = t.K("c:name"); string kind = Val(t, "c:trendlineType", "linear"); r.Add(new Entry { S = s, Trend = t, Text = n != null ? n.Text : (kind == "exp" ? "Expon." : kind == "log" ? "Log." : kind == "poly" ? "Poly." : kind == "power" ? "Power" : kind == "movingAvg" ? "Moving average" : "Linear") + " (" + (s.Name ?? "Series" + (s.Idx + 1)) + ")", Index = 1000 }); }
            return r;
        }

        void Legend(ref Rect free, Group to)
        {
            El l = chart.K("c:legend"); if (l == null) return; List<Entry> all = Entries(); foreach (El d in l.Ks("c:legendEntry")) if (On(d, "c:delete", false)) { int i = (int)Num.Parse(Val(d, "c:idx", "-1"), -1); all.RemoveAll(q => q.Index == i); } if (all.Count == 0) return;
            string pos = Val(l, "c:legendPos", "r"); TextFormat f = FontOf(l); double em = f.Size * Num.Pt, key = em * 0.55, gap = em * 0.35, between = em * 0.9; Manual m = LayoutOf(l); bool lines = false; foreach (Entry e in all) if (IsLine(e.S)) lines = true; if (lines) key = em * 2.3; bool side = pos == "r" || pos == "l" || pos == "tr";
            if (m.HasSize) side = m.H * H > m.W * W * 0.8 || m.W * W < em * 12;
            // Stacked columns read from top to bottom like the legend beside them.
            if (side) { bool stacked = false, other = false; foreach (ChartGroup g in groups) if ((g.Kind == ChartKind.Bar && !g.Across || g.Kind == ChartKind.Area) && g.Stacked) stacked = true; else other = true; if (stacked && !other) all.Reverse(); }
            double limit = m.HasSize ? Math.Max(10, m.W * W - key - gap - em * 0.6) : side ? free.Width * 0.38 : free.Width * 0.9; double widest = 0, highest = 0; foreach (Entry e in all) { TextFormat q = f; foreach (El d in l.Ks("c:legendEntry")) if ((int)Num.Parse(Val(d, "c:idx", "-1"), -1) == e.Index && d.K("c:txPr") != null) q = Over(f.Clone(), d.K("c:txPr")); e.K = Words(e.Text, q, limit, TextAlign.Start); widest = Math.Max(widest, e.K.W); highest = Math.Max(highest, e.K.H); }
            double w, h; var at = new List<Point>(); double inset = em * 0.3;
            if (side)
            {
                double room = m.HasSize ? m.H * H : free.Height, step = 0; foreach (Entry e in all) step += e.K.H; double air = Math.Max(0, Math.Min(em * 0.45, (room - 2 * inset - step) / Math.Max(1, all.Count))); if (m.HasSize) air = Math.Max(0, (room - step) / all.Count); double y = m.HasSize ? air / 2 : inset, x = inset, colW = key + gap + widest + em * 0.6; int columns = 1;
                foreach (Entry e in all) { if (y + e.K.H > room + 1 && at.Count > 0 && !m.HasSize) { x += colW; y = inset; columns++; } at.Add(new Point(x, y)); y += e.K.H + air; } w = columns * colW + 2 * inset - em * 0.3; h = columns > 1 ? room : y - air + inset; if (m.HasSize) { w = m.W * W; h = m.H * H; }
            }
            else
            {
                double room = m.HasSize ? m.W * W : free.Width, x = inset, y = inset, cell = key + gap + widest + between; bool grid = all.Count * cell > room; double sum = 0; foreach (Entry e in all) sum += key + gap + e.K.W + between; if (sum <= room + between) grid = false; else grid = true; int per = Math.Max(1, (int)((room - 2 * inset + between) / cell)); w = 0; int n = 0;
                foreach (Entry e in all) { if (grid && n == per) { n = 0; x = inset; y += highest + em * 0.15; } at.Add(new Point(x, y)); x += grid ? cell : key + gap + e.K.W + between; w = Math.Max(w, x - between + inset); n++; } h = y + highest + inset;
                if (m.HasSize) { double shiftX = Math.Max(0, (m.W * W - w) / 2), shiftY = Math.Max(0, (m.H * H - h) / 2); for (int i = 0; i < at.Count; i++) at[i] = new Point(at[i].X + shiftX, at[i].Y + shiftY); w = m.W * W; h = m.H * H; }
            }
            double lx = pos == "l" ? free.X : pos == "r" || pos == "tr" ? free.Right - w : (W - w) / 2, ly = pos == "b" ? free.Bottom - h : pos == "t" || pos == "tr" ? free.Y : free.Y + (free.Height - h) / 2; if (m.HasX) lx = m.EdgeX ? m.X * W : lx + m.X * W; if (m.HasY) ly = m.EdgeY ? m.Y * H : ly + m.Y * H;
            var box = new Rect(lx, ly, Math.Max(1, w), Math.Max(1, h)); Brush fill = paint.Fill(Style(ShapePainter.FillOf(Shape(l))), box, 0); Pen pen = LineAt(l, Quiet, 1, false); if (fill != null || pen != null) to.Add(new ShapeNode(ShapePainter.Box(box), fill, pen));
            for (int i = 0; i < all.Count; i++) { Entry e = all[i]; double line = Math.Min(e.K.H, em * 1.22), x = lx + at[i].X, y = ly + at[i].Y; Key(to, e, new Rect(x, y, key, line), em); var g = new Group(x + key + gap, y); g.Add(e.K.N); to.Add(g); }
            if (On(l, "c:overlay", false)) return; double d2 = em * 0.5;
            if (pos == "b") free.Height = Math.Max(1, free.Height - h - d2); else if (pos == "t") { free.Y += h + d2; free.Height = Math.Max(1, free.Height - h - d2); } else if (pos == "l") { free.X += w + d2; free.Width = Math.Max(1, free.Width - w - d2); } else free.Width = Math.Max(1, free.Width - w - d2);
        }

        static bool IsLine(ChartSeries s) { return s.G.Kind == ChartKind.Line || s.G.Kind == ChartKind.Scatter || s.G.Kind == ChartKind.Stock || s.G.Kind == ChartKind.Radar && s.G.Get("c:radarStyle", "standard") != "filled"; }

        void Key(Group to, Entry e, Rect r, double em)
        {
            double y = r.Y + r.Height / 2; if (e.Trend != null) { Pen t = LineAt(e.Trend, Automatic(e.S.Idx, Total), 2, true); if (t != null) to.Add(new LineNode(r.X, y, r.Right, y, t)); return; }
            if (IsLine(e.S)) { Pen p = paint.Line(StrokeOf(e.S, -1, 3), r, 0); if (p != null) { if (p.Thickness > em * 0.5) { p = p.Clone(); p.Thickness = em * 0.5; p.Freeze(); } to.Add(new LineNode(r.X, y, r.Right, y, p)); } Marker(to, e.S, -1, r.X + r.Width / 2, y, em * 0.75); return; }
            double k = Math.Min(em * 0.55, r.Width); var q = new Rect(r.X + r.Width / 2 - k / 2, y - k / 2, k, k); Brush b = FillOf(e.S, e.Point, q); Pen edge = EdgeOf(e.S, e.Point, q); if (edge != null && edge.Thickness > k * 0.25) { edge = edge.Clone(); edge.Thickness = k * 0.25; edge.Freeze(); }
            if (e.S.G.Kind == ChartKind.Bubble) { var g = new EllipseGeometry(q); g.Freeze(); to.Add(new ShapeNode(g, b, edge)); } else to.Add(new ShapeNode(ShapePainter.Box(q), b, edge));
        }

        // ------------------------------------------------------------------ shapes drawn on top of the chart

        void UserShapes(Group g)
        {
            El u = root.K("c:userShapes"); Rel r = u == null ? null : pkg.Rel(part, u.A("r:id")); if (r == null || !pkg.Has(r.Target)) return; El x = pkg.Xml(r.Target);
            foreach (El a in x.Kids)
            {
                El f = a.K("cdr:from"), t = a.K("cdr:to"), e = a.K("cdr:ext"); if (f == null) continue; double x0 = Val2(f, "cdr:x") * W, y0 = Val2(f, "cdr:y") * H, w = t != null ? Val2(t, "cdr:x") * W - x0 : e == null ? 0 : Num.Length(e.A("cx"), Num.Emu, 0), h = t != null ? Val2(t, "cdr:y") * H - y0 : e == null ? 0 : Num.Length(e.A("cy"), Num.Emu, 0);
                foreach (El k in a.Kids)
                {
                    if (k == f || k == t || k == e) continue; El pr = null; foreach (El q in k.Kids) if (q.Name.EndsWith("spPr", StringComparison.Ordinal) || q.Name.EndsWith("grpSpPr", StringComparison.Ordinal)) pr = q; Placement own = Placement.Read(pr == null ? null : pr.K("a:xfrm")); var one = new El("cdr:tree"); one.Add(k); El back = k.Parent;
                    if (own.W <= 0 && own.H <= 0) continue; g.Add(tree.Members(one, r.Target, c, GroupFrame.Within(new Placement(x0, y0, Math.Max(0, w), Math.Max(0, h)), own.X, own.Y, own.W, own.H)));
                }
            }
        }

        static double Val2(El e, string n) { El k = e.K(n); return k == null ? 0 : Num.Parse(k.Text, 0); }
    }
}
