using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>A table on a slide.</summary>
    sealed class SlideTable
    {
        sealed class Cell { public El E, Pr; public int Row, Col, Across = 1, Down = 1; public TextBody Text; public Styled Fill; public readonly Edge[] Sides = new Edge[4]; public LineSpec Fall, Rise; }
        struct Edge { public LineSpec Line; public int Rank; }
        const int Left = 0, Top = 1, Right = 2, Bottom = 3;

        readonly ShapePainter paint; readonly DrawingScope s; readonly double[] wide, high; readonly Cell[,] grid; readonly List<Cell> cells = new List<Cell>(); readonly int rows, cols; readonly El style; readonly bool firstRow, lastRow, firstCol, lastCol, bandRow, bandCol, mirror; readonly Styled ground;

        public SlideTable(El tbl, DrawingScope s, ShapePainter paint, El frame)
        {
            this.s = s; this.paint = paint; El pr = tbl.K("a:tblPr"), g = tbl.K("a:tblGrid"); List<El> gc = g == null ? new List<El>() : g.List("a:gridCol"), tr = tbl.List("a:tr"); rows = tr.Count; cols = gc.Count; foreach (El r in tr) cols = Math.Max(cols, Math.Min(2000, r.List("a:tc").Count)); wide = new double[cols]; high = new double[rows];
            for (int c = 0; c < cols; c++) wide[c] = c < gc.Count ? Num.Length(gc[c].A("w"), Num.Emu, 96) : 96;
            if (pr != null) { firstRow = pr.Bool("firstRow", false); lastRow = pr.Bool("lastRow", false); firstCol = pr.Bool("firstCol", false); lastCol = pr.Bool("lastCol", false); bandRow = pr.Bool("bandRow", false); bandCol = pr.Bool("bandCol", false); mirror = pr.Bool("rtl", false); style = pr.K("a:tableStyle"); El id = pr.K("a:tableStyleId"); if (style == null && id != null) style = Find((id.Text ?? "").Trim()); }
            El own = ShapePainter.FillOf(pr), bg = style == null ? null : style.K("a:tblBg"); ground = own != null ? new Styled(own, s.C, s.Part) : bg == null ? null : FillIn(bg); grid = new Cell[rows, cols];
            for (int r = 0; r < rows; r++)
            {
                high[r] = Math.Max(1, Num.Length(tr[r].A("h"), Num.Emu, 24)); List<El> tc = tr[r].List("a:tc");
                for (int c = 0; c < cols && c < tc.Count; c++)
                {
                    if (grid[r, c] != null || tc[c].Bool("hMerge", false) || tc[c].Bool("vMerge", false)) continue; var k = new Cell { E = tc[c], Pr = tc[c].K("a:tcPr"), Row = r, Col = c, Across = Math.Max(1, Math.Min(cols - c, tc[c].Int("gridSpan", 1))), Down = Math.Max(1, Math.Min(rows - r, tc[c].Int("rowSpan", 1))) };
                    for (int i = 0; i < k.Down; i++) for (int j = 0; j < k.Across; j++) if (grid[r + i, c + j] == null) grid[r + i, c + j] = k; cells.Add(k); Format(k);
                }
            }
        }

        El Find(string id)
        {
            if (s.TableStyles != null) foreach (El k in s.TableStyles.Ks("a:tblStyle")) if (string.Equals(k.A("styleId"), id, StringComparison.OrdinalIgnoreCase)) return k;
            return BuiltIn.Find(id);
        }

        Styled FillIn(El e)
        {
            El f = e.K("a:fill"), own = ShapePainter.FillOf(f); if (own != null) return new Styled(own, s.C, s.Part); if (e.K("a:fillRef") != null) return ShapePainter.FillRef(e, s.C); return null;
        }

        // ------------------------------------------------------------------ look of the cells

        struct Region { public string Part; public int R0, R1, C0, C1; }

        List<Region> Parts(Cell k)
        {
            var r = new List<Region>(); int lr = rows - 1, lc = cols - 1, end = k.Row + k.Down - 1, side = k.Col + k.Across - 1; r.Add(new Region { Part = "a:wholeTbl", R1 = lr, C1 = lc }); bool head = firstRow && k.Row == 0, foot = lastRow && end == lr && rows > 1, fc = firstCol && k.Col == 0, lcol = lastCol && side == lc && cols > 1;
            if (bandRow && !head && !foot) { int i = k.Row - (firstRow ? 1 : 0); r.Add(new Region { Part = i % 2 == 0 ? "a:band1H" : "a:band2H", R0 = k.Row, R1 = end, C1 = lc }); }
            if (bandCol && !head && !foot && !fc && !lcol) { int i = k.Col - (firstCol ? 1 : 0); r.Add(new Region { Part = i % 2 == 0 ? "a:band1V" : "a:band2V", R1 = lr, C0 = k.Col, C1 = side }); }
            if (lcol) r.Add(new Region { Part = "a:lastCol", R1 = lr, C0 = k.Col, C1 = lc }); if (fc) r.Add(new Region { Part = "a:firstCol", R1 = lr, C1 = side }); if (foot) r.Add(new Region { Part = "a:lastRow", R0 = k.Row, R1 = lr, C1 = lc }); if (head) r.Add(new Region { Part = "a:firstRow", R1 = end, C1 = lc });
            if (head && fc) r.Add(new Region { Part = "a:nwCell", R1 = end, C1 = side }); if (head && lcol) r.Add(new Region { Part = "a:neCell", R1 = end, C0 = k.Col, C1 = lc }); if (foot && fc) r.Add(new Region { Part = "a:swCell", R0 = k.Row, R1 = lr, C1 = side }); if (foot && lcol) r.Add(new Region { Part = "a:seCell", R0 = k.Row, R1 = lr, C0 = k.Col, C1 = lc }); return r;
        }

        LineSpec LineIn(El border)
        {
            El ln = border.K("a:ln"); if (ln != null) return new LineSpec().Apply(new Styled(ln, s.C, s.Part)); Styled t = ShapePainter.LineRef(border, s.C); return t == null ? new LineSpec() : new LineSpec().Apply(t);
        }

        void Format(Cell k)
        {
            var text = new List<El>(); int rank = 0, end = k.Row + k.Down - 1, side = k.Col + k.Across - 1;
            if (style != null)
                foreach (Region q in Parts(k))
                {
                    rank++; El part = style.K(q.Part); if (part == null) continue; El tx = part.K("a:tcTxStyle"), tc = part.K("a:tcStyle"); if (tx != null) text.Add(tx); if (tc == null) continue; Styled f = FillIn(tc); if (f != null) k.Fill = f; El b = tc.K("a:tcBdr"); if (b == null) continue;
                    El l = b.K(k.Col == q.C0 ? "a:left" : "a:insideV"), t = b.K(k.Row == q.R0 ? "a:top" : "a:insideH"), r = b.K(side == q.C1 ? "a:right" : "a:insideV"), u = b.K(end == q.R1 ? "a:bottom" : "a:insideH"), x = b.K("a:tl2br"), y = b.K("a:tr2bl");
                    if (l != null) k.Sides[Left] = new Edge { Line = LineIn(l), Rank = rank }; if (t != null) k.Sides[Top] = new Edge { Line = LineIn(t), Rank = rank }; if (r != null) k.Sides[Right] = new Edge { Line = LineIn(r), Rank = rank }; if (u != null) k.Sides[Bottom] = new Edge { Line = LineIn(u), Rank = rank }; if (x != null) k.Fall = LineIn(x); if (y != null) k.Rise = LineIn(y);
                }
            El own = ShapePainter.FillOf(k.Pr); if (own != null) k.Fill = new Styled(own, s.C, s.Part); string[] names = { "a:lnL", "a:lnT", "a:lnR", "a:lnB" };
            for (int i = 0; i < 4; i++) { El ln = k.Pr == null ? null : k.Pr.K(names[i]); if (ln != null && (ln.Kids.Count > 0 || ln.Has("w"))) k.Sides[i] = new Edge { Line = new LineSpec().Apply(new Styled(ln, s.C, s.Part)), Rank = 100 }; }
            El d1 = k.Pr == null ? null : k.Pr.K("a:lnTlToBr"), d2 = k.Pr == null ? null : k.Pr.K("a:lnBlToTr"); if (d1 != null) k.Fall = new LineSpec().Apply(new Styled(d1, s.C, s.Part)); if (d2 != null) k.Rise = new LineSpec().Apply(new Styled(d2, s.C, s.Part));
            El body = k.E.K("a:txBody"); if (body == null) return; TextPlace place = s.Place(paint, null); if (place.Styles.Count == 0) place.Styles.Add(null); place.Styles.Add(body.K("a:lstStyle")); ColorContext cc = s.C;
            place.Shape = q =>
            {
                foreach (El t in text)
                {
                    string b = t.A("b", "def"), i = t.A("i", "def"); if (b != "def") q.Bold = b == "on" || b == "1" || b == "true"; if (i != "def") q.Italic = i == "on" || i == "1" || i == "true"; El font = t.K("a:fontRef"), col = OfficeColor.Child(t) ?? OfficeColor.Child(font); if (col != null) { q.Fill = null; q.Ink = OfficeColor.Resolve(col, cc); }
                    if (font != null && font.A("idx") == "major") { q.Latin = "+mj-lt"; q.EastAsia = "+mj-ea"; q.Complex = "+mj-cs"; } El fnt = t.K("a:font"); if (fnt != null) q.Apply(fnt);
                }
            };
            var bp = new El("a:bodyPr"); El p = k.Pr; bp.SetAttributes(new[] { "lIns", Or(p, "marL", "91440"), "tIns", Or(p, "marT", "45720"), "rIns", Or(p, "marR", "91440"), "bIns", Or(p, "marB", "45720"), "anchor", Or(p, "anchor", "t"), "vert", Or(p, "vert", "horz"), "anchorCtr", Or(p, "anchorCtr", "0") }); k.Text = new TextBody(body, place, new[] { bp });
        }

        static string Or(El e, string name, string fallback) { return e == null ? fallback : e.A(name, fallback); }

        // ------------------------------------------------------------------ drawing

        public Node Draw(double w, double h)
        {
            var g = new Group(); if (rows == 0 || cols == 0) return g; double sum = 0; foreach (double v in wide) sum += v;
            for (int pass = 0; pass < 2; pass++)
                foreach (Cell k in cells)
                {
                    if (k.Text == null || k.Down > 1 != (pass == 1)) continue; double cw = 0, ch = 0; for (int i = 0; i < k.Across; i++) cw += wide[k.Col + i]; for (int i = 0; i < k.Down; i++) ch += high[k.Row + i];
                    bool turned = k.Text.Vert != "horz"; if (turned) continue; double need = k.Text.Height(Math.Max(1, cw - k.Text.L - k.Text.R)) + k.Text.T + k.Text.B; if (need > ch + 0.5) high[k.Row + k.Down - 1] += need - ch;
                }
            var x = new double[cols + 1]; var y = new double[rows + 1]; for (int i = 0; i < cols; i++) x[i + 1] = x[i] + wide[i]; for (int i = 0; i < rows; i++) y[i + 1] = y[i] + high[i]; double all = x[cols]; Func<int, double> at = c => mirror ? all - x[c] : x[c];
            Brush under = paint.Fill(ground, new Rect(0, 0, all, y[rows]), 0); if (under != null) g.Add(new RectNode(0, 0, all, y[rows], under, true)); var texts = new Group(); var lines = new Group();
            foreach (Cell k in cells)
            {
                double x0 = Math.Min(at(k.Col), at(k.Col + k.Across)), x1 = Math.Max(at(k.Col), at(k.Col + k.Across)), y0 = y[k.Row], y1 = y[k.Row + k.Down]; var box = new Rect(x0, y0, x1 - x0, y1 - y0); Brush b = paint.Fill(k.Fill, box, 0); if (b != null) g.Add(new RectNode(x0, y0, box.Width, box.Height, b, true));
                if (k.Text != null && !k.Text.Empty) texts.Add(k.Text.Draw(box)); Pen p = paint.Line(k.Fall, box, 0); if (p != null) lines.Add(new LineNode(x0, y0, x1, y1, p)); p = paint.Line(k.Rise, box, 0); if (p != null) lines.Add(new LineNode(x0, y1, x1, y0, p));
            }
            // Every piece of the grid is drawn once, by the stronger one of its two neighbours.
            int l = mirror ? Right : Left, r = mirror ? Left : Right;
            for (int c = 0; c <= cols; c++)
            {
                Pen run = null; double from = 0, to = 0; for (int i = 0; i < rows; i++) { Cell a = c > 0 ? grid[i, c - 1] : null, b = c < cols ? grid[i, c] : null; Pen p = a == b && a != null ? null : paint.Line(Stronger(a, r, b, l), new Rect(at(c), y[i], 1, high[i]), 0); if (Alike(run, p)) { to = y[i + 1]; continue; } if (run != null) lines.Add(Rule(run, at(c), from, at(c), to)); run = p; from = y[i]; to = y[i + 1]; } if (run != null) lines.Add(Rule(run, at(c), from, at(c), to));
            }
            for (int i = 0; i <= rows; i++)
            {
                Pen run = null; double from = 0, to = 0; for (int c = 0; c < cols; c++) { Cell a = i > 0 ? grid[i - 1, c] : null, b = i < rows ? grid[i, c] : null; double u0 = Math.Min(at(c), at(c + 1)), u1 = Math.Max(at(c), at(c + 1)); Pen p = a == b && a != null ? null : paint.Line(Stronger(a, Bottom, b, Top), new Rect(u0, y[i], wide[c], 1), 0); if (Alike(run, p)) { from = Math.Min(from, u0); to = Math.Max(to, u1); continue; } if (run != null) lines.Add(Rule(run, from, y[i], to, y[i])); run = p; from = u0; to = u1; } if (run != null) lines.Add(Rule(run, from, y[i], to, y[i]));
            }
            g.Add(texts); g.Add(lines); return g;
        }

        static LineSpec Stronger(Cell a, int i, Cell b, int k)
        {
            Edge x = a == null ? new Edge() : a.Sides[i], y = b == null ? new Edge() : b.Sides[k]; if (x.Line == null) return y.Line; if (y.Line == null) return x.Line; if (x.Rank == y.Rank && x.Line.Visible != y.Line.Visible) return x.Line.Visible ? x.Line : y.Line; return x.Rank >= y.Rank ? x.Line : y.Line;
        }

        /// <summary>Pieces that look alike are drawn as one line.</summary>
        static bool Alike(Pen a, Pen b)
        {
            if (a == null || b == null || a.Thickness != b.Thickness || a.StartLineCap != b.StartLineCap) return false; var x = a.Brush as SolidColorBrush; var y = b.Brush as SolidColorBrush; if (x == null || y == null || x.Color != y.Color) return false; DoubleCollection p = a.DashStyle == null ? null : a.DashStyle.Dashes, q = b.DashStyle == null ? null : b.DashStyle.Dashes; int n = p == null ? 0 : p.Count, m = q == null ? 0 : q.Count; if (n != m) return false; for (int i = 0; i < n; i++) if (p[i] != q[i]) return false; return true;
        }

        static Node Rule(Pen p, double x0, double y0, double x1, double y1)
        {
            double t = p.Thickness; if (p.DashStyle != null && p.DashStyle.Dashes.Count > 0) return new LineNode(x0, y0, x1, y1, p); return x0 == x1 ? new RectNode(x0 - t / 2, y0 - t / 2, t, y1 - y0 + t, p.Brush, true) : new RectNode(x0 - t / 2, y0 - t / 2, x1 - x0 + t, t, p.Brush, true);
        }

        // ------------------------------------------------------------------ the table styles that every program knows

        static class BuiltIn
        {
            // Identifiers without accent first, then accents 1 to 6.
            static readonly string[] ids =
            {
                "T1:2D5ABB26-0587-4C30-8999-92F81FD0307C,3C2FFA5D-87B4-456A-9821-1D502468CF0F,284E427A-3D55-4303-BF80-6455036E1DE7,69C7853C-536D-4A76-A0AE-DD22124D55A5,775DCB02-9BB8-47FD-8907-85C794F793BA,35758FB7-9AC5-4552-8A53-C91805E547FA,08FB837D-C827-4EFA-A057-4D05807E0F7C",
                "T2:5940675A-B579-460E-94D1-54222C63F5DA,D113A9D2-9D6B-4929-AA2D-F23B5EE8CBE7,18603FDC-E32A-4AB5-989C-0864C3EAD2B8,306799F8-075E-4A3A-A7F6-7FBC6576F1A4,E269D01E-BC32-4049-B463-5C60D7B0CCD2,327F97BB-C833-4FB7-BDE5-3F7075034690,638B1855-1B75-4FBE-930C-398BA8C253C6",
                "L1:9D7B26C5-4107-4FEC-AEDC-1716B250A1EF,3B4B98B0-60AC-42C2-AFA5-B58CD77FA1E5,0E3FDE45-AF77-4B5C-9715-49D594BDF05E,C083E6E3-FA7D-4D7B-A595-EF9225AFEA82,D27102A9-8310-4765-A935-A1911B00CA55,5FD0F851-EC5A-4D38-B0AD-8093EC10F338,68D230F3-CF80-4859-8CE7-A43EE81993B5",
                "L2:7E9639D4-E3E2-4D34-9284-5A2195B3D0D7,69012ECD-51FC-41F1-AA8D-1B2483CD663E,72833802-FEF1-4C79-8D5D-14CF1EAF98D9,F2DE63D5-997A-4646-A377-4702673A728D,17292A2E-F333-43FB-9621-5CBBE7FDCDCB,5A111915-BE36-4E01-A7E5-04B1672EAD32,912C8C85-51F0-491E-9774-3900AFEF0FD7",
                "L3:616DA210-FB5B-4158-B5E0-FEB733F419BA,BC89EF96-8CEA-46FF-86C4-4CE0E7609802,5DA37D80-6434-44D0-A028-1B22A696006F,8799B23B-EC83-4686-B30A-512413B5E67A,ED083AE6-46FA-4A59-8FB0-9F97EB10719F,BDBED569-4797-4DF1-A0F4-6AAB3CD982D8,E8B1032C-EA38-4F05-BA0D-38AFFFC7BED3",
                "M1:793D81CF-94F2-401A-BA57-92F5A7B2D0C5,B301B821-A1FF-4177-AEE7-76D212191A09,9DCAF9ED-07DC-4A11-8D7F-57B35C25682E,1FECB4D8-DB02-4DC6-A0A2-4F2EBAE1DC90,1E171933-4619-4E11-9A3F-F7608DF75F80,FABFCF23-3B69-468F-B69F-88F6DE6A72F2,10A1B5D5-9B99-4C35-A422-299274C87663",
                "M2:073A0DAA-6AF3-43AB-8588-CEC1D06C72B9,5C22544A-7EE6-4342-B048-85BDC9FD1C3A,21E4AEA4-8DFA-4A89-87EB-49C32662AFE0,F5AB1C69-6EDB-4FF4-983F-18BD219EF322,00A15C55-8517-42AA-B614-E9B94910E393,7DF18680-E054-41AD-8BC1-D1AEF772440D,93296810-A885-4BE3-A3E7-6D5BEEA58F35",
                "M3:8EC20E35-A176-4012-BC5E-935CFFF8708E,6E25E649-3F16-4E02-A733-19D2CDBF48F0,85BE263C-DBD7-4A20-BB59-AAB30ACAA65A,EB344D84-9AFB-497E-A393-DC336BA19D2E,EB9631B5-78F2-41C9-869B-9F39066F8104,74C1A8A3-306A-4EB7-A6B1-4F7E0EB9C5D6,2A488322-F2BA-4B5B-9748-0D474271808F",
                "M4:D7AC3CCA-C797-4891-BE02-D94E43425B78,69CF1AB2-1976-4502-BF36-3FF5EA218861,8A107856-5554-42FB-B03E-39F5DBC370BA,0505E3EF-67EA-436B-97B2-0124C06EBD24,C4B1156A-380E-4F78-BDF5-A606A8083BF9,22838BEF-8BB2-4498-84A7-C5851F593DF1,16D9F66E-5EB9-4882-86FB-DCBF35E3C3E4",
                "D1:E8034E78-7F5D-4C2E-B375-FC64B27BC917,125E5076-3810-47DD-B79F-674D7AD40C01,37CE84F3-28C3-443E-9E96-99CF82512B78,D03447BB-5D67-496B-8E87-E561075AD55C,E929F9F4-4A8F-4326-A1B4-22849713DDAB,8FD4443E-F989-4FC4-A0C8-D5A2AF1F390B,AF606853-7671-496A-8E4F-DF71F8EC918B",
                "D2:5202B0CA-FC54-4496-8BCA-5EF66A818D29,0660B408-B3CF-4A94-85FC-2B1E0A45F4A2,-,91EBBBCC-DAD2-459C-BE2E-F6DE35CF9A28,-,46F890A9-2807-4EBB-B81D-B2AA78EC7F39,-"
            };
            static readonly Dictionary<string, El> made = new Dictionary<string, El>(StringComparer.OrdinalIgnoreCase);

            public static El Find(string id)
            {
                if (string.IsNullOrEmpty(id)) return null; id = id.Trim('{', '}');
                lock (made)
                {
                    El e; if (made.TryGetValue(id, out e)) return e;
                    foreach (string l in ids) { string[] q = l.Substring(3).Split(','); int i = Array.FindIndex(q, v => string.Equals(v, id, StringComparison.OrdinalIgnoreCase)); if (i >= 0) { e = Make(l.Substring(0, 2), i); break; } }
                    return made[id] = e;
                }
            }

            static string Color(string c) { int cut = c.IndexOf(' '); return cut < 0 ? "<a:schemeClr val=\"" + c + "\"/>" : "<a:schemeClr val=\"" + c.Substring(0, cut) + "\"><a:" + c.Substring(cut + 1, 5).Trim() + " val=\"" + c.Substring(cut + 6).Trim() + "\"/></a:schemeClr>"; }
            static string Line(string side, int w, string c, string kind) { return "<a:" + side + "><a:ln w=\"" + w + "\" cmpd=\"" + (kind ?? "sng") + "\">" + (c == null ? "<a:noFill/>" : "<a:solidFill>" + Color(c) + "</a:solidFill>") + "</a:ln></a:" + side + ">"; }
            static string Lines(string sides, int w, string c, string kind = null) { var b = new StringBuilder(); foreach (string s in sides.Split(' ')) b.Append(Line(s, w, c, kind)); return b.ToString(); }
            static string Part(string name, bool bold, string ink, string borders, string fill)
            {
                return "<a:" + name + "><a:tcTxStyle" + (bold ? " b=\"on\"" : "") + ">" + (ink == null ? "" : Color(ink)) + "</a:tcTxStyle><a:tcStyle>" + (borders == null ? "" : "<a:tcBdr>" + borders + "</a:tcBdr>") + (fill == null ? "" : fill == "none" ? "<a:fill><a:noFill/></a:fill>" : "<a:fill><a:solidFill>" + Color(fill) + "</a:solidFill></a:fill>") + "</a:tcStyle></a:" + name + ">";
            }

            static El Make(string kind, int accent)
            {
                string a = accent == 0 ? "dk1" : "accent" + accent, t = accent == 0 ? "tx1" : a, all = "left right top bottom insideH insideV", box = "left right top bottom", x = ""; string pale = a + " tint 20000", light = a + " tint 40000";
                switch (kind)
                {
                    case "T1":
                        if (accent == 0) { x = Part("wholeTbl", false, "tx1", null, null); break; }
                        x = Part("wholeTbl", false, "dk1", Lines(all, 12700, a), null) + Part("band1H", false, null, null, a + " alpha40000") + Part("band1V", false, null, null, a + " alpha40000") + Part("lastCol", true, null, Lines("left", 25400, a), null) + Part("firstCol", true, null, Lines("right", 25400, a), null) + Part("lastRow", true, null, Lines("top", 25400, a), null) + Part("firstRow", true, "lt1", null, a); break;
                    case "T2":
                        if (accent == 0) { x = Part("wholeTbl", false, "tx1", Lines(all, 12700, "tx1"), null); break; }
                        x = "<a:tblBg><a:fill><a:solidFill>" + Color(a) + "</a:solidFill></a:fill></a:tblBg>" + Part("wholeTbl", false, "lt1", Lines(box, 12700, a + " tint 50000"), null) + Part("band1H", false, null, null, "lt1 alpha20000") + Part("band1V", false, null, null, "lt1 alpha20000") + Part("lastCol", true, null, Lines("left", 12700, "lt1"), null) + Part("firstCol", true, null, Lines("right", 12700, "lt1"), null) + Part("lastRow", true, null, Lines("top", 12700, "lt1"), null) + Part("firstRow", true, null, Lines("bottom", 25400, "lt1"), null); break;
                    case "L1": x = Part("wholeTbl", false, "tx1", Lines("top bottom", 12700, t), "none") + Part("band1H", false, null, null, t + " alpha20000") + Part("band1V", false, null, null, t + " alpha20000") + Part("lastCol", true, null, null, null) + Part("firstCol", true, null, null, null) + Part("lastRow", true, null, Lines("top", 12700, t), "none") + Part("firstRow", true, null, Lines("bottom", 12700, t), "none"); break;
                    case "L2": x = Part("wholeTbl", false, "tx1", Lines(box, 12700, t), null) + Part("band1H", false, null, Lines("top bottom", 12700, t), null) + Part("band1V", false, null, Lines("left right", 12700, t), null) + Part("band2V", false, null, Lines("left right", 12700, t), null) + Part("lastCol", true, null, null, null) + Part("firstCol", true, null, null, null) + Part("lastRow", true, null, Lines("top", 50800, t, "dbl"), null) + Part("firstRow", true, "bg1", null, t); break;
                    case "L3": x = Part("wholeTbl", false, t, Lines(all, 12700, t), "none") + Part("band1H", false, null, null, t + " alpha20000") + Part("band1V", false, null, null, t + " alpha20000") + Part("lastCol", true, null, null, null) + Part("firstCol", true, null, null, null) + Part("lastRow", true, null, Lines("top", 50800, t, "dbl"), "none") + Part("firstRow", true, null, Lines("bottom", 25400, t), "none"); break;
                    case "M1": x = Part("wholeTbl", false, "dk1", Lines("left right top bottom insideH", 12700, a), "lt1") + Part("band1H", false, null, null, pale) + Part("band1V", false, null, null, pale) + Part("lastCol", true, null, null, null) + Part("firstCol", true, null, null, null) + Part("lastRow", true, null, Lines("top", 50800, a, "dbl"), "lt1") + Part("firstRow", true, "lt1", null, a); break;
                    case "M2": x = Part("wholeTbl", false, "dk1", Lines(all, 12700, "lt1"), pale) + Part("band1H", false, null, null, light) + Part("band1V", false, null, null, light) + Part("lastCol", true, "lt1", null, a) + Part("firstCol", true, "lt1", null, a) + Part("lastRow", true, "lt1", Lines("top", 38100, "lt1"), a) + Part("firstRow", true, "lt1", Lines("bottom", 38100, "lt1"), a); break;
                    case "M3": x = Part("wholeTbl", false, "dk1", Lines("top bottom", 25400, "dk1"), "lt1") + Part("band1H", false, null, null, "dk1 tint 20000") + Part("band1V", false, null, null, "dk1 tint 20000") + Part("lastCol", true, "lt1", null, a) + Part("firstCol", true, "lt1", null, a) + Part("lastRow", true, null, Lines("top", 50800, "dk1", "dbl"), "lt1") + Part("firstRow", true, "lt1", Lines("bottom", 25400, "dk1"), a); break;
                    case "M4": x = Part("wholeTbl", false, "dk1", Lines(all, 12700, a), pale) + Part("band1H", false, null, null, light) + Part("band1V", false, null, null, light) + Part("lastCol", true, null, null, null) + Part("firstCol", true, null, null, null) + Part("lastRow", true, null, Lines("top", 25400, a), pale) + Part("firstRow", true, null, null, pale); break;
                    case "D1": { string d = accent == 0 ? "dk1 tint 20000" : a, e = accent == 0 ? "dk1 tint 40000" : a + " shade60000", f = accent == 0 ? "dk1 tint 60000" : a + " shade60000"; x = Part("wholeTbl", false, accent == 0 ? "dk1" : "lt1", null, d) + Part("band1H", false, null, null, e) + Part("band1V", false, null, null, e) + Part("lastCol", true, null, Lines("left", 25400, "lt1"), f) + Part("firstCol", true, null, Lines("right", 25400, "lt1"), f) + Part("lastRow", true, null, Lines("top", 25400, "lt1"), accent == 0 ? f : a + " shade40000") + Part("firstRow", true, "lt1", Lines("bottom", 25400, "lt1"), "dk1"); break; }
                    case "D2": x = Part("wholeTbl", false, "dk1", null, pale) + Part("band1H", false, null, null, light) + Part("band1V", false, null, null, light) + Part("lastCol", true, null, null, null) + Part("firstCol", true, null, null, null) + Part("lastRow", true, null, Lines("top", 50800, "dk1", "dbl"), pale) + Part("firstRow", true, "lt1", null, accent == 0 ? "dk1" : "accent" + (accent + 1)); break;
                }
                return El.Parse(Encoding.UTF8.GetBytes("<a:tblStyle xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\">" + x + "</a:tblStyle>"));
            }
        }
    }
}
