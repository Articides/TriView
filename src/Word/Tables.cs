using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TriView.Word
{
    /// <summary>A border together with how specific its definition is: 1 table, 2 conditional style, 3 the cell itself.</summary>
    struct Side
    {
        public Edge E; public int Level;
        public static readonly Side None = new Side();

        /// <summary>Which of two touching borders is visible.</summary>
        public static Edge Resolve(Side a, Side b)
        {
            if (a.Level == 3 && b.Level < 3) { if (a.E == null || b.E == null || a.E.Total >= b.E.Total) return a.E; }
            if (b.Level == 3 && a.Level < 3) { if (b.E == null || a.E == null || b.E.Total >= a.E.Total) return b.E; }
            if (a.E == null) return b.E; if (b.E == null) return a.E;
            if (Math.Abs(a.E.Total - b.E.Total) > 0.01) return a.E.Total > b.E.Total ? a.E : b.E;
            return Paints.Luminance(a.E.Color) <= Paints.Luminance(b.E.Color) ? a.E : b.E;
        }
    }

    sealed class TableCell
    {
        public El E, Pr; public int Col, Span = 1, Rows = 1; public bool Continues; public TableCell Owner; public CellFormat Format; public Side Top, Left, Bottom, Right; public Edge Down, Up; public Brush Fill;
        public double MarginL, MarginT, MarginR, MarginB; public string VAlign = "top", Direction; public bool NoWrap;
        public List<Block> Blocks; public Story Story; public Galley G; public double Content;     // height of what is inside
        public int From; public double Base;                                                           // first item that is not placed yet and where it starts
        public double SpanTop; public double MinWidth, MaxWidth;
    }

    sealed class TableRow
    {
        public El E; public List<TableCell> Cells = new List<TableCell>(); public double Height; public string Rule = "atLeast"; public bool Header, CantSplit, Keep, Hidden; public int Before; public double Left = double.NaN;
        public TableCell At(int col) { foreach (TableCell c in Cells) if (col >= c.Col && col < c.Col + c.Span) return c; return null; }
    }

    sealed class TableBlock : Block
    {
        public double[] Cols; public List<TableRow> Rows = new List<TableRow>(); public double Indent, Width, Spacing; public string Jc = "left"; public bool Rtl; public El Float; public Side[] Outer; public string Direction; public double LeftMargin;
    }

    sealed partial class WordDocument
    {
        static El Sub(El a, params string[] path) { return a == null ? null : a.Path(path); }

        /// <summary>The last definition of a property in a list of property elements.</summary>
        static El Find(List<El> prs, string name) { for (int i = prs.Count - 1; i >= 0; i--) { El e = prs[i].K(name); if (e != null) return e; } return null; }

        static double Measure(El e, double whole, double fallback)
        {
            if (e == null) return fallback;
            string t = e.A("w:type", "dxa"), v = e.A("w:w"); if (v == null) return fallback;
            if (v.EndsWith("%", StringComparison.Ordinal)) return Num.Parse(v.TrimEnd('%'), 0) / 100 * whole;
            if (t == "pct") return Num.Parse(v, 0) / 5000 * whole;
            if (t == "auto" || t == "nil") return fallback;
            double d = Num.Length(v, Num.Twip, 0); return d > 0 ? d : fallback;
        }

        static double Margin(El m, string a, string b, double fallback)
        {
            if (m == null) return fallback;
            El e = m.K(a) ?? (b == null ? null : m.K(b));
            return e == null || e.A("w:type") == "pct" ? fallback : Math.Max(0, Num.Length(e.A("w:w"), Num.Twip, fallback));
        }

        struct FormatKey { public string Style; public int Mask; public Color? Ground; }
        readonly Dictionary<FormatKey, CellFormat> formats = new Dictionary<FormatKey, CellFormat>();
        static readonly string[] regions = { "wholeTable", "band1Vert", "band2Vert", "band1Horz", "band2Horz", "firstCol", "lastCol", "firstRow", "lastRow", "nwCell", "neCell", "swCell", "seCell" };

        void PrepareTable(TableBlock t, Host h, Story s)
        {
            El pr = t.E.K("w:tblPr"); string styleId = pr == null || pr.K("w:tblStyle") == null ? null : pr.K("w:tblStyle").A("w:val"); Style style = styles.Get(styleId, "table") ?? styles.DefaultTable; List<Style> chain = style == null ? new List<Style>() : styles.Chain(style);
            var prs = new List<El>(); foreach (Style c in chain) if (c.TblPr != null) prs.Add(c.TblPr); if (pr != null) prs.Add(pr);
            double avail = h.Width; El look = pr == null ? null : pr.K("w:tblLook"); int bits = 0x04A0;
            if (look != null)
            {
                int v; if (look.A("w:val") != null && int.TryParse(look.A("w:val"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) bits = v;
                if (look.Has("w:firstRow")) bits = (look.Bool("w:firstRow", false) ? 0x20 : 0) | (look.Bool("w:lastRow", false) ? 0x40 : 0) | (look.Bool("w:firstColumn", false) ? 0x80 : 0) | (look.Bool("w:lastColumn", false) ? 0x100 : 0) | (look.Bool("w:noHBand", false) ? 0x200 : 0) | (look.Bool("w:noVBand", false) ? 0x400 : 0);
            }
            else if (pr != null || style != null) bits = 0x04A0;
            El jc = Find(prs, "w:jc"), ind = Find(prs, "w:tblInd"), lay = Find(prs, "w:tblLayout"), wEl = pr == null ? null : pr.K("w:tblW"), sp = Find(prs, "w:tblCellSpacing"), shd = Find(prs, "w:shd"), rb = Find(prs, "w:tblStyleRowBandSize"), cb = Find(prs, "w:tblStyleColBandSize");
            t.Jc = jc == null ? "left" : jc.A("w:val", "left"); t.Indent = ind == null || ind.A("w:type") == "pct" || ind.A("w:type") == "auto" ? 0 : Num.Length(ind.A("w:w"), Num.Twip, 0); t.Spacing = Measure(sp, avail, 0); if (sp != null && sp.A("w:type") == "auto") t.Spacing = 0;
            t.Rtl = Find(prs, "w:bidiVisual") != null && Find(prs, "w:bidiVisual").Bool("w:val", true); t.Float = pr == null ? null : pr.K("w:tblpPr"); bool isFixed = lay != null && lay.A("w:type") == "fixed";
            int rowBand = rb == null ? 1 : Math.Max(1, rb.Int("w:val", 1)), colBand = cb == null ? 1 : Math.Max(1, cb.Int("w:val", 1));
            // Cell margins and borders are defined side by side; every level only changes what it names.
            double ml = 108 * Num.Twip, mr = ml, mt = 0, mb = 0; Side[] tb = new Side[6];
            foreach (El p in prs) { El m = p.K("w:tblCellMar"); ml = Margin(m, "w:left", "w:start", ml); mr = Margin(m, "w:right", "w:end", mr); mt = Margin(m, "w:top", null, mt); mb = Margin(m, "w:bottom", null, mb); ReadSides(p.K("w:tblBorders"), tb, 1); }
            t.Outer = tb; t.LeftMargin = ml;

            // ---------------------------------------------------------- rows and cells
            El grid = t.E.K("w:tblGrid"); var gridW = new List<double>(); if (grid != null) foreach (El g in grid.Ks("w:gridCol")) gridW.Add(Math.Max(0, Num.Length(g.A("w:w"), Num.Twip, 0)));
            var rows = new List<El>(); CollectRows(t.E, rows); int colCount = gridW.Count;
            foreach (El re in rows)
            {
                var r = new TableRow { E = re }; El trPr = re.K("w:trPr"); int col = 0;
                if (trPr != null)
                {
                    if (trPr.K("w:del") != null) continue;
                    if (trPr.K("w:gridBefore") != null) r.Before = col = Math.Max(0, Math.Min(200, trPr.K("w:gridBefore").Int("w:val", 0)));
                    El hEl = trPr.K("w:trHeight"); if (hEl != null) { r.Height = Num.Length(hEl.A("w:val"), Num.Twip, 0); r.Rule = hEl.A("w:hRule", "atLeast"); }
                    r.Header = trPr.K("w:tblHeader") != null && trPr.K("w:tblHeader").Bool("w:val", true); r.CantSplit = trPr.K("w:cantSplit") != null && trPr.K("w:cantSplit").Bool("w:val", true); r.Hidden = trPr.K("w:hidden") != null && trPr.K("w:hidden").Bool("w:val", true);
                }
                if (r.Hidden) continue;
                var cells = new List<El>(); CollectCells(re, cells);
                foreach (El ce in cells)
                {
                    var c = new TableCell { E = ce, Pr = ce.K("w:tcPr"), Col = col }; El gs = Sub(c.Pr, "w:gridSpan"); if (gs != null) c.Span = Math.Max(1, Math.Min(200, gs.Int("w:val", 1)));
                    El vm = Sub(c.Pr, "w:vMerge"), hm = Sub(c.Pr, "w:hMerge"); if (vm != null && vm.A("w:val", "continue") == "continue") c.Continues = true;
                    if (hm != null && hm.A("w:val", "continue") == "continue" && r.Cells.Count > 0) { r.Cells[r.Cells.Count - 1].Span += c.Span; col += c.Span; continue; }
                    r.Cells.Add(c); col += c.Span;
                }
                colCount = Math.Max(colCount, col); if (r.Cells.Count > 0) t.Rows.Add(r);
            }
            if (t.Rows.Count == 0) { t.Hidden = true; return; }
            while (gridW.Count < colCount) gridW.Add(0);
            for (int i = 0; i < t.Rows.Count; i++)
                foreach (TableCell c in t.Rows[i].Cells)
                {
                    if (!c.Continues) continue;
                    TableCell up = i == 0 ? null : t.Rows[i - 1].At(c.Col); if (up == null || up.Col != c.Col) { c.Continues = false; continue; }
                    c.Owner = up.Owner ?? up; c.Owner.Rows++;
                }

            // ---------------------------------------------------------- formatting of every cell
            int n = t.Rows.Count;
            for (int i = 0; i < n; i++)
            {
                TableRow r = t.Rows[i]; Side[] ex = tb; El tx = r.E.K("w:tblPrEx"); if (tx != null) { ex = (Side[])tb.Clone(); ReadSides(tx.K("w:tblBorders"), ex, 1); }
                foreach (TableCell c in r.Cells)
                {
                    bool firstRow = (bits & 0x20) != 0 && i == 0, lastRow = (bits & 0x40) != 0 && i == n - 1 && n > 1, firstCol = (bits & 0x80) != 0 && c.Col == 0, lastCol = (bits & 0x100) != 0 && c.Col + c.Span >= colCount; int mask = 1;
                    int band = (i - ((bits & 0x20) != 0 ? 1 : 0)) / rowBand, vband = (c.Col - ((bits & 0x80) != 0 ? 1 : 0)) / colBand;
                    if ((bits & 0x400) == 0 && !firstCol && !lastCol) mask |= vband % 2 == 0 ? 2 : 4;
                    if ((bits & 0x200) == 0 && !firstRow && !lastRow) mask |= band % 2 == 0 ? 8 : 16;
                    if (firstCol) mask |= 32; if (lastCol) mask |= 64; if (firstRow) mask |= 128; if (lastRow) mask |= 256;
                    if (firstRow && firstCol) mask |= 512; if (firstRow && lastCol) mask |= 1024; if (lastRow && firstCol) mask |= 2048; if (lastRow && lastCol) mask |= 4096;
                    var tcs = new List<El>(); var masks = new List<int>(); foreach (Style st in chain) if (st.TcPr != null) { tcs.Add(st.TcPr); masks.Add(0); }
                    for (int k = 0; k < regions.Length; k++) if ((mask & (1 << k)) != 0) foreach (Style st in chain) { El x; if (st.Conditional.TryGetValue(regions[k], out x) && x.K("w:tcPr") != null) { tcs.Add(x.K("w:tcPr")); masks.Add(k); } }
                    c.MarginL = ml; c.MarginR = mr; c.MarginT = mt; c.MarginB = mb;
                    // Sides that come from the table: the outer frame or the lines between the cells.
                    c.Top = i == 0 ? ex[0] : ex[4]; c.Bottom = i + c.Rows >= n ? ex[2] : ex[4]; c.Left = c.Col == 0 ? ex[1] : ex[5]; c.Right = c.Col + c.Span >= colCount ? ex[3] : ex[5];
                    Color? fill = ShadeColor(shd);
                    for (int k = 0; k < tcs.Count; k++)
                    {
                        El x = tcs[k]; if (x.K("w:shd") != null) { Color? f = ShadeColor(x.K("w:shd")); fill = f; }
                        if (x.K("w:vAlign") != null) c.VAlign = x.K("w:vAlign").A("w:val", "top"); if (x.K("w:noWrap") != null) c.NoWrap = x.K("w:noWrap").Bool("w:val", true);
                        El m = x.K("w:tcMar"); c.MarginL = Margin(m, "w:left", "w:start", c.MarginL); c.MarginR = Margin(m, "w:right", "w:end", c.MarginR); c.MarginT = Margin(m, "w:top", null, c.MarginT); c.MarginB = Margin(m, "w:bottom", null, c.MarginB);
                        if (x.K("w:tcBorders") == null) continue;
                        var sd = new Side[6]; ReadSides(x.K("w:tcBorders"), sd, 2); int q = masks[k];
                        // A region's outer borders belong to its rim, its inner borders to the lines between its cells.
                        bool rowRegion = q >= 3 && q <= 4 || q == 7 || q == 8, colRegion = q == 1 || q == 2 || q == 5 || q == 6, single = q >= 9;
                        bool rimT = single || (rowRegion ? q == 7 || q == 8 || (i - ((bits & 0x20) != 0 ? 1 : 0)) % rowBand == 0 : i == 0), rimB = single || (rowRegion ? q == 7 || q == 8 || (i - ((bits & 0x20) != 0 ? 1 : 0)) % rowBand == rowBand - 1 || i == n - 1 : i + c.Rows >= n);
                        bool rimL = single || (colRegion ? q == 5 || q == 6 || (c.Col - ((bits & 0x80) != 0 ? 1 : 0)) % colBand == 0 : c.Col == 0), rimR = single || (colRegion ? q == 5 || q == 6 || (c.Col - ((bits & 0x80) != 0 ? 1 : 0)) % colBand == colBand - 1 || c.Col + c.Span >= colCount : c.Col + c.Span >= colCount);
                        Put(ref c.Top, rimT ? sd[0] : sd[4]); Put(ref c.Bottom, rimB ? sd[2] : sd[4]); Put(ref c.Left, rimL ? sd[1] : sd[5]); Put(ref c.Right, rimR ? sd[3] : sd[5]);
                    }
                    if (c.Pr != null)
                    {
                        if (c.Pr.K("w:shd") != null) { Color? f = ShadeColor(c.Pr.K("w:shd")); fill = f; }
                        if (c.Pr.K("w:vAlign") != null) c.VAlign = c.Pr.K("w:vAlign").A("w:val", "top"); if (c.Pr.K("w:noWrap") != null) c.NoWrap = c.Pr.K("w:noWrap").Bool("w:val", true); if (c.Pr.K("w:textDirection") != null) c.Direction = c.Pr.K("w:textDirection").A("w:val");
                        El m = c.Pr.K("w:tcMar"); c.MarginL = Margin(m, "w:left", "w:start", c.MarginL); c.MarginR = Margin(m, "w:right", "w:end", c.MarginR); c.MarginT = Margin(m, "w:top", null, c.MarginT); c.MarginB = Margin(m, "w:bottom", null, c.MarginB);
                        var sd = new Side[6]; ReadSides(c.Pr.K("w:tcBorders"), sd, 3); Put(ref c.Top, sd[0]); Put(ref c.Left, sd[1]); Put(ref c.Bottom, sd[2]); Put(ref c.Right, sd[3]);
                        El d = c.Pr.K("w:tcBorders"); if (d != null) { c.Down = EdgePainter.Read(d.K("w:tl2br"), BorderColor); c.Up = EdgePainter.Read(d.K("w:tr2bl"), BorderColor); }
                    }
                    if (fill != null) c.Fill = Paints.Solid(fill.Value);
                    var key = new FormatKey { Style = style == null ? "" : style.Id, Mask = mask, Ground = fill }; CellFormat cf;
                    if (!formats.TryGetValue(key, out cf))
                    {
                        cf = new CellFormat { Ground = fill };
                        foreach (Style st in chain) { if (st.PPr != null) cf.Para.Add(st.PPr); if (st.RPr != null) cf.Run.Add(st.RPr); }
                        for (int k = 0; k < regions.Length; k++) if ((mask & (1 << k)) != 0) foreach (Style st in chain) { El x; if (!st.Conditional.TryGetValue(regions[k], out x)) continue; if (x.K("w:pPr") != null) cf.Para.Add(x.K("w:pPr")); if (x.K("w:rPr") != null) cf.Run.Add(x.K("w:rPr")); }
                        formats[key] = cf;
                    }
                    c.Format = cf; if (c.Continues) c.Fill = c.Fill ?? (c.Owner == null ? null : c.Owner.Fill);
                }
            }

            // ---------------------------------------------------------- contents and column widths
            foreach (TableRow r in t.Rows)
            {
                bool keep = false, seen = false;
                foreach (TableCell c in r.Cells)
                {
                    if (c.Owner != null) continue;
                    c.Story = s.Inner(); c.Story.Cell = c.Format; c.Story.Vertical = c.Direction != null && c.Direction.StartsWith("tb", StringComparison.Ordinal) && c.Direction.EndsWith("V", StringComparison.Ordinal);
                    var list = new List<El>(); Flatten(c.E.Kids, list); c.Blocks = BlocksOf(list); double extra = c.MarginL + c.MarginR;
                    // The tables inside a cell need its width, so they have to wait.
                    for (int k = 0; k < c.Blocks.Count; k++)
                    {
                        var pb = c.Blocks[k] as ParaBlock;
                        if (pb != null)
                        {
                            pb = BuildPara(pb.E, c.Story, 100); c.Blocks[k] = pb; if (pb.Hidden) continue;
                            if (!seen) { keep = pb.KeepNext; seen = true; }
                            double full, word; pb.T.Extent(pb.P.Left + pb.P.First, out full, out word); c.MinWidth = Math.Max(c.MinWidth, (c.NoWrap ? full : word) + Math.Max(0, pb.P.Right) + extra + 0.02); c.MaxWidth = Math.Max(c.MaxWidth, full + Math.Max(0, pb.P.Right) + extra + 0.02);
                        }
                        else if (c.Blocks[k] is TableBlock) { double w = 0; El g = c.Blocks[k].E.K("w:tblGrid"); if (g != null) foreach (El q in g.Ks("w:gridCol")) w += Num.Length(q.A("w:w"), Num.Twip, 0); c.MaxWidth = Math.Max(c.MaxWidth, w + extra); }
                    }
                    if (c.Direction != null && c.Direction != "lrTb" && c.Direction != "lrTbV" && c.Direction != "tbLrV" || c.Direction == "btLr") { double line = 20; foreach (Block b in c.Blocks) { var pb = b as ParaBlock; if (pb != null && pb.T != null) line = pb.T.Mark.AsciiFace.Height * pb.T.Mark.Size; } c.MinWidth = Math.Min(c.MinWidth, line + extra); c.MaxWidth = Math.Min(c.MaxWidth, line * c.Blocks.Count + extra); }
                }
                r.Keep = keep;
            }
            bool trusted = false; foreach (TableRow r in t.Rows) if (r.E.Has("w:rsidR") || r.E.Has("w:rsidTr") || r.E.Has("w14:paraId")) trusted = true;
            t.Cols = ColumnWidths(t, gridW, trusted, isFixed, Measure(wEl, avail, 0), wEl == null || wEl.A("w:type", "auto") == "auto" || wEl.A("w:type") == "nil" || wEl.A("w:w", "0") == "0", avail);
            foreach (double w in t.Cols) t.Width += w;
            t.KeepNext = t.Rows[t.Rows.Count - 1].Keep && t.Float == null;
        }

        static void CollectRows(El tbl, List<El> to) { foreach (El e in tbl.Kids) { if (e.Name == "w:tr") to.Add(e); else if (e.Name == "w:sdt" && e.K("w:sdtContent") != null) CollectRows(e.K("w:sdtContent"), to); else if (e.Name == "w:customXml" || e.Name == "w:ins") CollectRows(e, to); } }
        static void CollectCells(El row, List<El> to) { foreach (El e in row.Kids) { if (e.Name == "w:tc") to.Add(e); else if (e.Name == "w:sdt" && e.K("w:sdtContent") != null) CollectCells(e.K("w:sdtContent"), to); else if (e.Name == "w:customXml" || e.Name == "w:ins") CollectCells(e, to); } }
        static void Put(ref Side s, Side n) { if (n.Level > 0) s = n; }

        /// <summary>Order: top, left, bottom, right, inside horizontal, inside vertical.</summary>
        void ReadSides(El b, Side[] to, int level)
        {
            if (b == null) return;
            foreach (El e in b.Kids)
            {
                int i; switch (e.Name) { case "w:top": i = 0; break; case "w:left": case "w:start": i = 1; break; case "w:bottom": i = 2; break; case "w:right": case "w:end": i = 3; break; case "w:insideH": i = 4; break; case "w:insideV": i = 5; break; default: continue; }
                to[i] = new Side { E = EdgePainter.Read(e, BorderColor), Level = level };
            }
        }

        /// <param name="trusted">The grid comes from Word itself and holds the widths it calculated.</param>
        double[] ColumnWidths(TableBlock t, List<double> grid, bool trusted, bool isFixed, double tableW, bool autoW, double avail)
        {
            int n = grid.Count; double[] w = grid.ToArray(), min = new double[n], max = new double[n], want = new double[n]; double whole = tableW > 0 ? tableW : avail; bool anyWant = false;
            foreach (TableRow r in t.Rows)
                foreach (TableCell c in r.Cells)
                {
                    double v = Measure(Sub(c.Pr, "w:tcW"), whole, 0);
                    if (c.Span == 1) { if (v > 0) { want[c.Col] = Math.Max(want[c.Col], v); anyWant = true; } min[c.Col] = Math.Max(min[c.Col], c.MinWidth); max[c.Col] = Math.Max(max[c.Col], c.MaxWidth); }
                }
            foreach (TableRow r in t.Rows)
                foreach (TableCell c in r.Cells)
                {
                    if (c.Span == 1) continue;
                    double v = Measure(Sub(c.Pr, "w:tcW"), whole, 0), have = 0; int open = -1; for (int k = c.Col; k < c.Col + c.Span; k++) { have += want[k] > 0 ? want[k] : w[k]; if (want[k] == 0 && w[k] == 0) open = k; }
                    if (v > have + 1 && open >= 0) want[open] = v - have;
                    Spread(min, c, c.MinWidth); Spread(max, c, c.MaxWidth);
                }
            double sum = 0; foreach (double x in w) sum += x;
            bool gridOk = sum > 1; foreach (double x in w) if (x <= 0) gridOk = false;
            if (!anyWant && (!gridOk || !trusted) && !isFixed)
            {
                // No widths are given at all: the contents decide.
                double smin = 0, smax = 0; foreach (double x in min) smin += x; foreach (double x in max) smax += x; double limit = tableW > 0 ? tableW : avail - Math.Max(0, t.Indent);
                for (int i = 0; i < n; i++) w[i] = smax <= limit ? (tableW > 0 && smax > 0 ? max[i] * tableW / smax : max[i]) : smin >= limit || smax - smin < 0.01 ? min[i] * Math.Min(1, limit / Math.Max(1, smin)) : min[i] + (max[i] - min[i]) * (limit - smin) / (smax - smin);
                for (int i = 0; i < n; i++) if (w[i] < 2) w[i] = 2;
                return w;
            }
            for (int i = 0; i < n; i++) if (want[i] > 0 && (!gridOk || !trusted || Math.Abs(want[i] - w[i]) > w[i] * 0.5 && !Irregular(t, i))) w[i] = want[i];
            sum = 0; int empty = 0; foreach (double x in w) { sum += x; if (x <= 0) empty++; }
            if (empty > 0) { double rest = Math.Max(empty * 12, (tableW > 0 ? tableW : avail) - sum) / empty; for (int i = 0; i < n; i++) if (w[i] <= 0) w[i] = rest; sum = 0; foreach (double x in w) sum += x; }
            if (!isFixed && !autoW && tableW > 0 && Math.Abs(sum - tableW) > tableW * 0.02) { for (int i = 0; i < n; i++) w[i] *= tableW / sum; sum = tableW; }
            if (isFixed) return w;
            // Columns must at least hold their longest word; others give way for that.
            double lack = 0, slack = 0; for (int i = 0; i < n; i++) if (w[i] < min[i]) lack += min[i] - w[i]; else slack += w[i] - min[i];
            if (lack > 0.01)
            {
                double take = Math.Min(lack, slack), grow = lack - take, room = Math.Max(0, avail - sum);
                if (sum < avail && lack > 1.5) { double g = Math.Min(room, lack); take = Math.Min(slack, lack - g); grow = lack - take; }
                for (int i = 0; i < n; i++) if (w[i] < min[i]) w[i] = min[i]; else if (slack > 0) w[i] -= (w[i] - min[i]) * take / slack;
                double total = 0; foreach (double x in w) total += x;
                if (grow > 0 && total > Math.Max(avail, sum) + 0.5) for (int i = 0; i < n; i++) w[i] *= Math.Max(avail, sum) / total;
            }
            return w;
        }

        /// <summary>Columns that only exist because rows are divided differently keep the widths of the grid.</summary>
        static bool Irregular(TableBlock t, int col)
        {
            int one = 0, many = 0; foreach (TableRow r in t.Rows) { TableCell c = r.At(col); if (c == null) continue; if (c.Span == 1) one++; else many++; }
            return many > 0 && one > 0;
        }

        static void Spread(double[] a, TableCell c, double need)
        {
            double have = 0; for (int k = c.Col; k < c.Col + c.Span; k++) have += a[k];
            if (need > have) for (int k = c.Col; k < c.Col + c.Span; k++) a[k] = have > 0 ? a[k] * need / have : need / c.Span;
        }

        // ------------------------------------------------------------------ inside the cells

        void LayoutCell(TableBlock t, TableCell c, Host h, double rowHeight)
        {
            double w = -c.MarginL - c.MarginR - t.Spacing; for (int k = c.Col; k < c.Col + c.Span && k < t.Cols.Length; k++) w += t.Cols[k];
            bool turned = IsTurned(c.Direction); double inner = turned ? rowHeight - c.MarginT - c.MarginB : w;
            if (turned && inner < 10) { double longest = 0; foreach (Block b in c.Blocks) { var p = b as ParaBlock; if (p == null || p.T == null) continue; double full, word; p.T.Extent(p.P.Left + p.P.First, out full, out word); longest = Math.Max(longest, full + 1); } inner = Math.Min(600, longest); }
            c.G = new Galley(Math.Max(4, inner), h) { InTable = true }; c.Story.Host = c.G;
            for (int k = 0; k < c.Blocks.Count; k++)
            {
                var p = c.Blocks[k] as ParaBlock;
                if (p != null)
                {
                    if (p.Hidden) continue;
                    // The empty paragraph that Word demands after a nested table takes no room.
                    if (k > 0 && k == c.Blocks.Count - 1 && p.Blank && c.Blocks[k - 1] is TableBlock) continue;
                    p.T.RightEdge = c.G.Width - p.P.Right; p.Box = BoxOf(p.P, c.G.Width); PlacePara(c.G, p); continue;
                }
                Place(c.G, Prepare(c.Blocks[k], c.G, c.Story), c.Story);
            }
            double end = c.G.End() + (c.G.Last == null ? 0 : c.G.Last.P.After);
            foreach (Float f in c.G.Floats) end = Math.Max(end, f.Y1);
            c.Content = turned ? inner : end; c.From = 0; c.Base = 0;
            if (turned) c.MaxWidth = end;
        }

        static bool IsTurned(string d) { return d == "btLr" || d == "tbRl" || d == "tbRlV" || d == "rl" || d == "lr" || d == "rlV"; }

        // ------------------------------------------------------------------ placing rows

        void PlaceTable(Host h, TableBlock t, Story s)
        {
            if (t.Hidden) return;
            if (t.Float != null && t.Rows.Count > 0 && !(h.InTable && false)) { if (PlaceFloatingTable(h, t, s)) return; }
            double gap = h.Last == null ? 0 : h.Last.P.After; h.CloseBox(null); if (h.AtTop && h.CanBreak && h.AfterFull) gap = 0;
            h.Y += gap; h.Last = null; double x = TableX(h, t);
            foreach (TableRow r in t.Rows) foreach (TableCell c in r.Cells) if (c.Owner == null) { if (c.G == null) LayoutCell(t, c, h, r.Height); else if (c.G.Items.Count > 0) { c.From = 0; c.Base = 0; } }
            headItems = 0;
            int heads = 0; while (heads < t.Rows.Count && t.Rows[heads].Header) heads++; if (heads == t.Rows.Count) heads = 0;
            var spans = new List<TableCell>(); Item previous = null; int count = t.Rows.Count;
            for (int i = 0; i < count; i++)
            {
                TableRow r = t.Rows[i]; double done = 0; bool partial = false;
                if (h.CanBreak && !h.AtTop && (i == 0 || t.Rows[i - 1].Keep == false))
                {
                    // Rows that belong together go to the next page together, headings never stand alone.
                    double need = 0; int k = i; for (; k < count; k++) { need += RowHeight(t, k, k == i ? spans : null, h.Y, 0); if (!(t.Rows[k].Keep || k < heads)) break; }
                    if (k > i && h.Y + need > h.Bottom && need < PageRoom(h)) { Flush(h, t, spans, previous, x); h.NextArea(true); previous = null; if (i >= heads) RepeatHeads(h, t, heads, x, ref previous); x = TableX(h, t); }
                }
                while (true)
                {
                    foreach (TableCell c in r.Cells) if (c.Owner == null && c.Rows > 1 && !spans.Contains(c) && !partial) { spans.Add(c); c.SpanTop = h.Y; }
                    Edge[] top = TopEdges(t, i, previous == null || partial); double line = Thick(top), height = RowHeight(t, i, spans, h.Y, done), after = i == count - 1 ? Thick(BottomEdges(t, i)) : 0; List<Note> notes = RowNotes(r);
                    if (!h.CanBreak || h.Y + height + after <= h.Bottom + 0.05 && h.NotesFit(notes, h.Y + height + after))
                    {
                        previous = EmitRow(h, t, i, x, height, top, spans, true, partial, notes, i == count - 1); break;
                    }
                    double room = h.Bottom - h.Y; bool fresh = h.AtTop || previous != null && previous.Row && previous.Height < 0;
                    bool onlyHeads = OnlyHeads(h, heads), may = !r.CantSplit && r.Rule != "exact" && i >= heads && CanSplit(r, room - line);
                    if (may)
                    {
                        // What fits stays here, the rest of the row continues on the next page.
                        double used = SplitHeight(r, room - line); previous = EmitRow(h, t, i, x, used + line, top, spans, false, partial, null, false); done += used; partial = true;
                        Flush(h, t, spans, previous, x); h.NextArea(true); x = TableX(h, t); previous = null; RepeatHeads(h, t, heads, x, ref previous); foreach (TableCell c in spans) c.SpanTop = h.Y; continue;
                    }
                    if (fresh || onlyHeads) { previous = EmitRow(h, t, i, x, height, top, spans, true, partial, notes, i == count - 1); break; }
                    Flush(h, t, spans, previous, x); h.NextArea(true); x = TableX(h, t); previous = null; if (i >= heads) RepeatHeads(h, t, heads, x, ref previous); foreach (TableCell c in spans) c.SpanTop = h.Y;
                }
                spans.RemoveAll(delegate(TableCell c) { return EndsAt(t, c, i); });
            }
            h.Last = null; h.LastBox = null; h.AfterFull = false;
        }

        int headItems;
        bool OnlyHeads(Host h, int heads) { return heads > 0 && h.Items.Count == headItems && h.Items.Count > 0 && headItems == heads; }

        static double PageRoom(Host h) { var b = h as Body; return b == null ? double.MaxValue : b.Page.BodyBottom - b.Page.BodyTop; }

        double TableX(Host h, TableBlock t)
        {
            string jc = t.Jc; if (t.Rtl) jc = jc == "left" || jc == "start" ? "right" : jc == "right" || jc == "end" ? "left" : jc;
            if (jc == "center") return (h.Width - t.Width) / 2;
            if (jc == "right" || jc == "end") return h.Width - t.Width - (t.Rtl ? t.Indent : 0) + (t.Rtl && compat < 15 && !h.InTable ? t.LeftMargin : 0);
            // Older versions of Word line up the text of the first column with the margin, not the border.
            return t.Indent - (compat < 15 && !h.InTable ? t.LeftMargin : 0);
        }

        static bool EndsAt(TableBlock t, TableCell c, int row) { return t.Rows.IndexOf(RowOf(t, c)) + c.Rows - 1 <= row; }
        static TableRow RowOf(TableBlock t, TableCell c) { foreach (TableRow r in t.Rows) if (r.Cells.Contains(c)) return r; return t.Rows[0]; }

        static double Rest(TableCell c) { return Math.Max(0, c.Content - c.Base) + c.MarginT + c.MarginB; }

        double RowHeight(TableBlock t, int i, List<TableCell> spans, double y, double done)
        {
            TableRow r = t.Rows[i]; double line = Thick(TopEdges(t, i, false));
            if (r.Rule == "exact" && r.Height > 0) return r.Height;
            double h = Math.Max(0, r.Height - done);
            foreach (TableCell c in r.Cells) if (c.Owner == null && c.Rows == 1) h = Math.Max(h, Rest(c));
            if (spans != null) foreach (TableCell c in spans) if (EndsAt(t, c, i)) h = Math.Max(h, Rest(c) - (y - c.SpanTop));
            return Math.Max(h, 1) + line + t.Spacing;
        }

        static double Thick(Edge[] e) { double w = 0; foreach (Edge x in e) if (x != null) w = Math.Max(w, x.Total); return w; }

        /// <summary>The border above each column of a row.</summary>
        Edge[] TopEdges(TableBlock t, int i, bool pageStart)
        {
            var r = new Edge[t.Cols.Length]; if (t.Spacing > 0) return r;
            for (int c = 0; c < r.Length; c++)
            {
                TableCell b = t.Rows[i].At(c), a = i == 0 || pageStart ? null : t.Rows[i - 1].At(c);
                if (a != null && b != null && b.Owner != null && (a == b.Owner || a.Owner == b.Owner)) continue;
                Side sb = b == null ? Side.None : b.Top, sa = a == null ? Side.None : (a.Owner ?? a).Bottom; if (a != null && a.Owner != null && a.Bottom.Level == 3) sa = a.Bottom;
                r[c] = a == null ? sb.E : b == null ? sa.E : Side.Resolve(sa, sb);
            }
            return r;
        }

        static Edge[] BottomEdges(TableBlock t, int i)
        {
            var r = new Edge[t.Cols.Length]; if (t.Spacing > 0) return r;
            for (int c = 0; c < r.Length; c++) { TableCell a = t.Rows[i].At(c); if (a != null) r[c] = a.Owner != null && a.Bottom.Level < 3 ? a.Owner.Bottom.E : a.Bottom.E; }
            return r;
        }

        static List<Note> RowNotes(TableRow r)
        {
            List<Note> l = null;
            foreach (TableCell c in r.Cells) if (c.G != null) for (int k = c.From; k < c.G.Items.Count; k++) if (c.G.Items[k].Notes != null) { if (l == null) l = new List<Note>(); l.AddRange(c.G.Items[k].Notes); }
            return l;
        }

        /// <summary>A row may be divided when every cell with text can keep at least one line here.</summary>
        static bool CanSplit(TableRow r, double room)
        {
            bool any = false;
            foreach (TableCell c in r.Cells)
            {
                if (c.Owner != null || c.Rows > 1 || c.G == null || IsTurned(c.Direction)) continue;
                double inside = room - c.MarginT - c.MarginB; int left = c.G.Items.Count - c.From; if (left <= 0) continue;
                if (c.G.Items[c.From].Bottom - c.Base > inside) return false;
                if (left > 1 || c.G.Items.Count > 0) any = true;
            }
            return any;
        }

        static double SplitHeight(TableRow r, double room)
        {
            double h = 0;
            foreach (TableCell c in r.Cells)
            {
                if (c.Owner != null || c.Rows > 1 || c.G == null) continue; double inside = room - c.MarginT - c.MarginB;
                for (int k = c.From; k < c.G.Items.Count && c.G.Items[k].Bottom - c.Base <= inside; k++) h = Math.Max(h, c.G.Items[k].Bottom - c.Base + c.MarginT + c.MarginB);
            }
            return h;
        }

        double CellX(TableBlock t, int col) { double x = 0; for (int k = 0; k < col && k < t.Cols.Length; k++) x += t.Cols[k]; return x; }

        /// <summary>Puts one row, or the part of it that fits, into the text.</summary>
        Item EmitRow(Host h, TableBlock t, int i, double x, double height, Edge[] top, List<TableCell> spans, bool all, bool partial, List<Note> notes, bool last)
        {
            TableRow r = t.Rows[i]; double line = Thick(top); var it = new Item { Top = h.Y, Height = height, Row = true }; Edge[] bottom = last || !all ? BottomEdges(t, i) : null; if (last) it.Height += Thick(bottom);     // a row that goes on on the next page is closed here, too
            // Fills first, then text, then lines.
            foreach (TableCell c in r.Cells)
            {
                double cx = CellX(t, c.Col), cw = CellX(t, c.Col + c.Span) - cx; if (t.Rtl) cx = t.Width - cx - cw; cx += x;
                Rect box = new Rect(cx + t.Spacing / 2, t.Spacing / 2, Math.Max(0, cw - t.Spacing), Math.Max(0, height - t.Spacing));
                if (c.Fill != null) it.Back.Add(new RectNode(box.X, box.Y, box.Width, box.Height, c.Fill, true));
                if (c.Down != null) it.Back.Add(new LineNode(box.Left, box.Top, box.Right, box.Bottom, Paints.Line(Paints.Solid(c.Down.Color), c.Down.Width)));
                if (c.Up != null) it.Back.Add(new LineNode(box.Right, box.Top, box.Left, box.Bottom, Paints.Line(Paints.Solid(c.Up.Color), c.Up.Width)));
                if (t.Spacing > 0) FourSides(it.Back, box, c.Top.E, c.Left.E, (c.Owner ?? c).Bottom.E, c.Right.E);
                if (c.Owner == null && c.Rows == 1) CellContent(it, t, c, cx, line, height - line, all, r.Rule == "exact" && r.Height > 0);
            }
            foreach (TableCell c in spans) if (all && EndsAt(t, c, i)) SpanContent(h, it, t, c, x, height, line);
            if (t.Spacing <= 0) Rules(it.Back, t, i, x, height, top, bottom, line);
            else { if (i == 0 && t.Outer[0].E != null) EdgePainter.Horizontal(it.Back, t.Outer[0].E, x - t.Spacing / 2, x + t.Width + t.Spacing / 2, -t.Spacing / 2, true); if (last && t.Outer[2].E != null) EdgePainter.Horizontal(it.Back, t.Outer[2].E, x - t.Spacing / 2, x + t.Width + t.Spacing / 2, height + t.Spacing / 2, false); if (t.Outer[1].E != null) EdgePainter.Vertical(it.Back, t.Outer[1].E, x - t.Spacing / 2, i == 0 ? -t.Spacing / 2 : 0, height + (last ? t.Spacing / 2 : 0), true); if (t.Outer[3].E != null) EdgePainter.Vertical(it.Back, t.Outer[3].E, x + t.Width + t.Spacing / 2, i == 0 ? -t.Spacing / 2 : 0, height + (last ? t.Spacing / 2 : 0), false); }
            it.Notes = notes; h.Add(it); h.Y = it.Bottom;
            return it;
        }

        static void FourSides(Group g, Rect b, Edge t, Edge l, Edge m, Edge r)
        {
            if (t != null) EdgePainter.Horizontal(g, t, b.Left, b.Right, b.Top, true); if (m != null) EdgePainter.Horizontal(g, m, b.Left, b.Right, b.Bottom - m.Total, false);
            if (l != null) EdgePainter.Vertical(g, l, b.Left, b.Top, b.Bottom, true); if (r != null) EdgePainter.Vertical(g, r, b.Right - r.Total, b.Top, b.Bottom, false);
        }

        /// <summary>The lines of one row: above it, between its cells and, for the last row, below it.</summary>
        void Rules(Group g, TableBlock t, int i, double x, double height, Edge[] top, Edge[] bottom, double line)
        {
            int n = t.Cols.Length; TableRow r = t.Rows[i]; double end = height;
            for (int c = 0; c <= n; c++)
            {
                TableCell a = c == 0 ? null : r.At(c - 1), b = c == n ? null : r.At(c); if (a != null && a == b) continue; if (a == null && b == null) continue;
                Edge e = a == null ? b.Left.E : b == null ? a.Right.E : Side.Resolve(t.Rtl ? a.Right : a.Right, b.Left); if (e == null) continue;
                double cx = CellX(t, c); if (t.Rtl) cx = t.Width - cx; EdgePainter.Vertical(g, e, x + cx - e.Total / 2, 0, end, true);
            }
            Across(g, t, top, x, 0, true, r); if (bottom != null) Across(g, t, bottom, x, height, false, r);
        }

        void Across(Group g, TableBlock t, Edge[] e, double x, double y, bool first, TableRow r)
        {
            int n = e.Length;
            for (int c = 0; c < n; )
            {
                if (e[c] == null) { c++; continue; }
                int d = c; while (d + 1 < n && e[d + 1] != null && e[c].Same(e[d + 1])) d++;
                double a = CellX(t, c), b = CellX(t, d + 1); if (t.Rtl) { double q = a; a = t.Width - b; b = t.Width - q; }
                // Reach over the vertical lines at both ends so that corners are closed.
                double half = 0.35; foreach (TableCell q in r.Cells) { if (q.Left.E != null) half = Math.Max(half, q.Left.E.Total / 2); if (q.Right.E != null) half = Math.Max(half, q.Right.E.Total / 2); }
                EdgePainter.Horizontal(g, e[c], x + a - half, x + b + half, y, first); c = d + 1;
            }
        }

        void CellContent(Item it, TableBlock t, TableCell c, double cx, double top, double height, bool all, bool clip)
        {
            double inside = height - c.MarginT - c.MarginB; var items = new List<Item>(); int k = c.From;
            if (all) { for (; k < c.G.Items.Count; k++) items.Add(c.G.Items[k]); }
            else for (; k < c.G.Items.Count && c.G.Items[k].Bottom - c.Base <= inside + 0.05; k++) items.Add(c.G.Items[k]);
            double used = Math.Max(0, c.Content - c.Base), dy = 0; if (all && !IsTurned(c.Direction)) { if (c.VAlign == "center") dy = Math.Max(0, (inside - used) / 2); else if (c.VAlign == "bottom") dy = Math.Max(0, inside - used); }
            PutItems(it, t, c, items, cx + t.Spacing / 2, top + t.Spacing / 2, dy - c.Base, height, clip && used > inside + 0.5);
            c.From = k; if (k < c.G.Items.Count) c.Base = c.G.Items[k].Top; else c.Base = c.Content;
        }

        void PutItems(Item it, TableBlock t, TableCell c, List<Item> items, double cx, double top, double dy, double height, bool clip)
        {
            if (items.Count == 0) return;
            var behind = new List<Layer>(); var above = new List<Layer>(); Group back = it.Back, front = it.Front; double x = cx + c.MarginL, y = top + c.MarginT + dy;
            if (IsTurned(c.Direction))
            {
                // The text was laid out along the height of the row and is turned as a whole.
                double w = CellX(t, c.Col + c.Span) - CellX(t, c.Col) - c.MarginL - c.MarginR - t.Spacing, text = c.MaxWidth, off = c.VAlign == "center" ? (w - text) / 2 : c.VAlign == "bottom" ? w - text : 0; bool up = c.Direction == "btLr" || c.Direction == "lr"; var g = new Group(); var g2 = new Group();
                double along = Math.Max(0, height - c.MarginT - c.MarginB);
                g.M = g2.M = up ? new Mat(0, -1, 1, 0, x + off, top + c.MarginT + along) : new Mat(0, 1, -1, 0, x + w - off, top + c.MarginT);
                Commit.All(items, 0, 0, behind, g, g2, above); back.Add(g); front.Add(g2); foreach (Layer l in above) g2.Add(l.N); return;
            }
            if (clip) { var rc = new RectangleGeometry(new Rect(cx, top, Math.Max(0, CellX(t, c.Col + c.Span) - CellX(t, c.Col)), Math.Max(0, height))); rc.Freeze(); var g = new Group { Clip = rc }; var g2 = new Group { Clip = rc }; back.Add(g); front.Add(g2); back = g; front = g2; }
            Commit.All(items, x, y, behind, back, front, above); foreach (Layer l in behind) it.Add(l, true); foreach (Layer l in above) it.Add(l, false);
            foreach (Item k in items) if (k.Marks != null) { if (it.Marks == null) it.Marks = new List<string>(); it.Marks.AddRange(k.Marks); }
            foreach (Item k in items) if (k.Info != null && k.Info.Outline < 9 && it.Info == null) it.Info = k.Info;
        }

        /// <summary>Text of a cell that reaches over several rows, placed when its last row is known.</summary>
        void SpanContent(Host h, Item it, TableBlock t, TableCell c, double x, double height, double line)
        {
            double cx = CellX(t, c.Col), cw = CellX(t, c.Col + c.Span) - cx; if (t.Rtl) cx = t.Width - cx - cw; double total = it.Top + height - c.SpanTop, inside = total - c.MarginT - c.MarginB - line; var items = new List<Item>(); for (int k = c.From; k < c.G.Items.Count; k++) items.Add(c.G.Items[k]);
            double used = Math.Max(0, c.Content - c.Base), dy = 0; if (!IsTurned(c.Direction)) { if (c.VAlign == "center") dy = Math.Max(0, (inside - used) / 2); else if (c.VAlign == "bottom") dy = Math.Max(0, inside - used); }
            PutItems(it, t, c, items, x + cx + t.Spacing / 2, c.SpanTop - it.Top + line, dy - c.Base, total - line, false); c.From = c.G.Items.Count; c.Base = c.Content;
        }

        /// <summary>At the end of a page: whatever fits of the cells that reach over the page break.</summary>
        void Flush(Host h, TableBlock t, List<TableCell> spans, Item last, double x)
        {
            if (last == null) return;
            foreach (TableCell c in spans)
            {
                double cx = CellX(t, c.Col), cw = CellX(t, c.Col + c.Span) - cx; if (t.Rtl) cx = t.Width - cx - cw; double room = last.Bottom - c.SpanTop - c.MarginT - c.MarginB; if (room <= 0 || IsTurned(c.Direction)) continue; var items = new List<Item>(); int k = c.From;
                for (; k < c.G.Items.Count && c.G.Items[k].Bottom - c.Base <= room; k++) items.Add(c.G.Items[k]);
                PutItems(last, t, c, items, x + cx + t.Spacing / 2, c.SpanTop - last.Top, -c.Base, room, false); c.From = k; c.Base = k < c.G.Items.Count ? c.G.Items[k].Top : c.Content;
            }
        }

        void RepeatHeads(Host h, TableBlock t, int heads, double x, ref Item previous)
        {
            headItems = 0; if (heads == 0) return;
            var spans = new List<TableCell>();
            for (int i = 0; i < heads; i++)
            {
                foreach (TableCell c in t.Rows[i].Cells) if (c.Owner == null) { c.From = 0; c.Base = 0; if (c.Rows > 1) { spans.Add(c); c.SpanTop = h.Y; } }
                Edge[] top = TopEdges(t, i, i == 0); double height = RowHeight(t, i, spans, h.Y, 0);
                previous = EmitRow(h, t, i, x, height, top, spans, true, false, null, false); previous.Marks = null; previous.Info = null; spans.RemoveAll(delegate(TableCell c) { return EndsAt(t, c, i); });
            }
            headItems = h.Items.Count;
        }

        bool PlaceFloatingTable(Host h, TableBlock t, Story s)
        {
            El f = t.Float; string ha = f.A("w:horzAnchor", "text"), va = f.A("w:vertAnchor", "text"); double after = h.Last == null ? 0 : h.Last.P.After;
            var g = new Galley(h.Width, h) { InTable = h.InTable }; El keep = t.Float; t.Float = null; string jc = t.Jc; double ind = t.Indent; t.Jc = "left"; t.Indent = compat < 15 && !h.InTable ? t.LeftMargin : 0;
            PlaceTable(g, t, s); t.Float = keep; t.Jc = jc; t.Indent = ind; double height = g.Y, x, y, top = h.Y + after; var body = h as Body;
            var o = new DrawnObject { Width = t.Width, Height = height, RelH = ha == "page" ? "page" : ha == "margin" ? "margin" : "column", RelV = va == "page" ? "page" : va == "margin" ? "margin" : "paragraph", AlignH = f.A("w:tblpXSpec"), AlignV = f.A("w:tblpYSpec") == "inline" ? null : f.A("w:tblpYSpec"), OffH = Num.Length(f.A("w:tblpX"), Num.Twip, 0), OffV = Num.Length(f.A("w:tblpY"), Num.Twip, 0) };
            if (body != null && height > body.Page.BodyBottom - body.Page.BodyTop - 2) { foreach (TableRow r in t.Rows) foreach (TableCell c in r.Cells) { c.From = 0; c.Base = 0; } return false; }
            if (body != null && va == "text" && top + o.OffV + height > body.Bottom && !h.AtTop) { h.NextArea(true); top = h.Y; }
            Position(h, o, top, out x, out y); if (compat < 15 && !h.InTable && o.AlignH == null) x -= t.LeftMargin;
            double l = Num.Length(f.A("w:leftFromText"), Num.Twip, 0), rr = Num.Length(f.A("w:rightFromText"), Num.Twip, 0), tt = Num.Length(f.A("w:topFromText"), Num.Twip, 0), bb = Num.Length(f.A("w:bottomFromText"), Num.Twip, 0);
            var it = new Item { Top = top, Height = 0 }; var behind = new List<Layer>(); var above = new List<Layer>(); Commit.All(g.Items, x - h.AreaX, y - h.AreaY - top, behind, it.Back, it.Front, above); foreach (Layer q in behind) it.Add(q, true); foreach (Layer q in above) it.Add(q, false);
            foreach (Item k in g.Items) { if (k.Marks != null) { if (it.Marks == null) it.Marks = new List<string>(); it.Marks.AddRange(k.Marks); } if (k.Notes != null) { if (it.Notes == null) it.Notes = new List<Note>(); it.Notes.AddRange(k.Notes); } }
            h.Floats.Add(new Float { X0 = x - l, X1 = x + t.Width + rr, Y0 = y - tt, Y1 = y + height + bb });
            h.CloseBox(null); h.Add(it); return true;
        }
    }
}
