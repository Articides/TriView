using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>
    /// Text in a shape or in a cell of a table on a slide: inherits its format, breaks it into
    /// lines and places these in the area of the shape.
    /// </summary>
    sealed class TextBody
    {
        sealed class Para { public LineFormat F; public TextPara T; public double Before, After, Factor = 1, Exact; }
        sealed class Line { public Para P; public TextLine L; public double Y, Base, X; }

        readonly TextPlace at; readonly List<Para> paras = new List<Para>(); readonly List<Line> lines = new List<Line>(); double laidFor = -1, laidHigh = -1, total, widest;
        double scale = 1, squash; int columns = 1; double gap;
        public double L = 9.6, T = 4.8, R = 9.6, B = 4.8, Turn; public string Anchor = "t", Vert = "horz"; public bool Centre, Wrap = true, Upright, Fits; public El Warp;

        public bool Empty { get { foreach (Para p in paras) if (p.T.Length > 0) return false; return true; } }
        bool Sideways { get { return Vert == "vert" || Vert == "vert270" || Vert == "eaVert" || Vert == "mongolianVert"; } }
        bool Stacked { get { return Vert == "wordArtVert" || Vert == "wordArtVertRtl"; } }

        /// <param name="bodies">Properties of the text area from the general to the special one.</param>
        public TextBody(El body, TextPlace at, IEnumerable<El> bodies)
        {
            this.at = at;
            foreach (El b in bodies) Area(b);
            if (body == null) return;
            var count = new int[9]; var kind = new string[9];
            foreach (El p in body.Ks("a:p")) paras.Add(Read(p, count, kind));
        }

        void Area(El b)
        {
            if (b == null) return;
            L = Num.Length(b.A("lIns"), Num.Emu, L); T = Num.Length(b.A("tIns"), Num.Emu, T); R = Num.Length(b.A("rIns"), Num.Emu, R); B = Num.Length(b.A("bIns"), Num.Emu, B); Anchor = b.A("anchor", Anchor); Vert = b.A("vert", Vert); Centre = b.Bool("anchorCtr", Centre); if (b.Has("wrap")) Wrap = b.A("wrap") != "none"; Upright = b.Bool("upright", Upright); if (b.Has("rot")) Turn = b.Dbl("rot", 0) / 60000;
            columns = Math.Max(1, Math.Min(16, b.Int("numCol", columns))); if (b.Has("spcCol")) gap = Num.Length(b.A("spcCol"), Num.Emu, 0);
            foreach (El k in b.Kids)
                switch (k.Name)
                {
                    case "a:normAutofit": scale = Math.Max(0.05, Math.Min(1, Picture.Fraction(k.A("fontScale"), 1))); squash = Math.Max(0, Math.Min(0.9, Picture.Fraction(k.A("lnSpcReduction"), 0))); Fits = false; break;
                    case "a:noAutofit": scale = 1; squash = 0; Fits = false; break; case "a:spAutoFit": scale = 1; squash = 0; Fits = true; break; case "a:prstTxWarp": Warp = k.A("prst", "textNoShape") == "textNoShape" ? null : k; break;
                }
        }

        Para Read(El p, int[] count, string[] kind)
        {
            El own = p.K("a:pPr"); int level = own == null ? 0 : Math.Max(0, Math.Min(8, own.Int("lvl", 0))); var f = new LineFormat(); string name = "a:lvl" + (level + 1) + "pPr"; bool first = true;
            foreach (El s in at.Styles) { if (s != null) { f.Apply(s.K("a:defPPr"), true); f.Apply(s.K(name), true); } if (first && at.Shape != null) at.Shape(f.Run); first = false; }
            if (first && at.Shape != null) at.Shape(f.Run);
            f.Apply(own, false); var r = new Para { F = f }; TextFormat bas = f.Run; El endPr = p.K("a:endParaRPr");
            var t = r.T = new TextPara { Rtl = f.Rtl, HangPunctuation = f.Hang, Kinsoku = true, HangulBreaks = f.LatinBreak, AutoSpaceDigits = false, AutoSpaceLatin = false, DefaultTab = f.DefaultTab, Left = f.Left, HangingTab = f.First < 0, MinLineFactor = 1.2, Vertical = Vert == "eaVert" || Vert == "mongolianVert" };
            if (f.Tabs != null) foreach (El s in f.Tabs.Ks("a:tab")) { string al = s.A("algn", "l"); t.Tabs.Add(new TabStop { Pos = Num.Length(s.A("pos"), Num.Emu, 0), Align = al == "ctr" ? TabAlign.Center : al == "r" ? TabAlign.Right : al == "dec" ? TabAlign.Decimal : TabAlign.Left }); }
            RunStyle lead = null; double high = 0; var items = new List<Inline>();
            foreach (El e in p.Kids)
                switch (e.Name)
                {
                    case "a:r": case "a:fld":
                        {
                            TextFormat q = bas.Clone(); if (e.Name == "a:fld") q.Apply(e.Path("a:pPr", "a:defRPr")); q.Apply(e.K("a:rPr")); RunStyle st = q.Style(at, scale); El tx = e.K("a:t"); string s = tx == null ? "" : tx.Text ?? ""; if (e.Name == "a:fld" && at.Field != null) s = at.Field(e.A("type", ""), s) ?? s; if (lead == null) lead = st; high = Math.Max(high, q.Size); Text(items, s, st); break;
                        }
                    case "a:br": { RunStyle st = bas.Clone().Apply(e.K("a:rPr")).Style(at, scale); items.Add(new Inline { Kind = InlineKind.LineBreak, Style = st }); break; }
                    case "a14:m": case "m:oMath": case "m:oMathPara":
                        {
                            El m = e.Name == "a14:m" ? e.K("m:oMathPara") ?? e.K("m:oMath") : e; if (m == null) break; RunStyle st = bas.Style(at, scale);
                            foreach (El o in m.Name == "m:oMathPara" ? m.Ks("m:oMath") : new List<El> { m }) foreach (InlineObject x in Formula.Make(o, st, m.Name == "m:oMathPara", 0, delegate(El run, RunStyle around) { El q = run.K("a:rPr"); return q == null ? around : bas.Clone().Apply(q).Style(at, scale); })) items.Add(new Inline { Kind = x == null ? InlineKind.LineBreak : InlineKind.Object, Object = x, Style = st }); break;
                        }
                }
            t.Mark = bas.Clone().Apply(endPr).Style(at, scale); bool any = items.Count > 0;
            if (f.Bullet != null && f.Bullet.Name != "a:buNone" && any) Label(r, level, count, kind, lead ?? t.Mark); else if (any) for (int i = level; i < 9; i++) count[i] = 0;
            t.Items.AddRange(items); t.Prepare(); double size = (high > 0 ? high : bas.Clone().Apply(endPr).Size) * scale * Num.Pt;
            r.Before = Space(f.Before, size); r.After = Space(f.After, size);
            if (f.Spacing != null) { El pct = f.Spacing.K("a:spcPct"), pts = f.Spacing.K("a:spcPts"); if (pct != null) r.Factor = Math.Max(0.05, Picture.Fraction(pct.A("val"), 1)); else if (pts != null) r.Exact = Num.Length(pts.A("val"), Num.Pt / 100, 0) * scale; }
            r.Factor = Math.Max(0.05, r.Factor - squash); return r;
        }

        double Space(El e, double size)
        {
            if (e == null) return 0; El pct = e.K("a:spcPct"), pts = e.K("a:spcPts"); return (1 - squash) * (pct != null ? Picture.Fraction(pct.A("val"), 0) * 1.2 * size : pts != null ? Num.Length(pts.A("val"), Num.Pt / 100, 0) * scale : 0);
        }

        static void Text(List<Inline> items, string s, RunStyle st)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '\t' || c == '\v' || c == '\n') { if (sb.Length > 0) items.Add(new Inline { Kind = InlineKind.Text, Text = sb.ToString(), Style = st }); sb.Clear(); items.Add(new Inline { Kind = c == '\t' ? InlineKind.Tab : InlineKind.LineBreak, Style = st }); }
                else if (c >= 32) sb.Append(c);
            }
            if (sb.Length > 0) items.Add(new Inline { Kind = InlineKind.Text, Text = sb.ToString(), Style = st });
        }

        // ------------------------------------------------------------------ bullets and numbers

        void Label(Para r, int level, int[] count, string[] kind, RunStyle text)
        {
            LineFormat f = r.F; El b = f.Bullet; RunStyle st = text.Clone(); st.Underline = null; st.Strike = st.DoubleStrike = false; st.Link = null; st.Highlight = null; st.Raise = 0; st.Caps = st.SmallCaps = false; st.Shadow = false; double size = text.Raise != 0 ? text.Size / 0.667 : text.Size;
            if (f.BulletSize != null) size = f.BulletSize.Name == "a:buSzPct" ? size * Math.Max(0.25, Math.Min(4, Picture.Fraction(f.BulletSize.A("val"), 1))) : Num.Length(f.BulletSize.A("val"), Num.Pt / 100, size) * scale; st.Size = size;
            if (f.BulletColor != null) { El c = OfficeColor.Child(f.BulletColor); if (c != null) { st.Fill = Paints.Solid(OfficeColor.Resolve(c, at.C)); st.Outline = null; } } else if (text.Link != null) st.Fill = Paints.Solid(at.C.Scheme("tx1"));
            string s = null; InlineObject pic = null;
            if (b.Name != "a:buAutoNum") for (int i = level; i < 9; i++) count[i] = 0;
            if (b.Name == "a:buChar") { s = b.A("char", "\u2022"); if (f.BulletFont != null && !string.IsNullOrEmpty(f.BulletFont.A("typeface"))) { st.Ascii = st.HAnsi = st.EastAsia = at.C.Theme.Font(f.BulletFont.A("typeface"), null); st.Complex = st.Ascii; st.Bold = st.Italic = false; } }
            else if (b.Name == "a:buAutoNum")
            {
                string type = b.A("type", "arabicPeriod") + b.A("startAt", ""); if (count[level] == 0 || kind[level] != type) { count[level] = b.Int("startAt", 1); kind[level] = type; } else count[level]++; for (int i = level + 1; i < 9; i++) count[i] = 0; s = Number(b.A("type", "arabicPeriod"), count[level]);
                if (f.BulletFont != null && !string.IsNullOrEmpty(f.BulletFont.A("typeface"))) { string n = at.C.Theme.Font(f.BulletFont.A("typeface"), null); if (!TextFace.Get(n, false, false).IsSymbol) st.Ascii = st.HAnsi = n; }
            }
            else
            {
                El blip = b.K("a:blip"); Picture p = blip == null ? null : at.Paint.Blip(blip, at.Part); if (p != null && !p.Bad) { double h = size * 0.75, w = h * p.Width / Math.Max(1, p.Height); var g = new Group(0, -h); g.Add(new PictureNode(p, blip, at.C, new Rect(0, 0, w, h))); pic = new NodeObject(g, w, h, 0); } else s = "\u2022";
            }
            if (pic != null) r.T.Items.Add(new Inline { Kind = InlineKind.Object, Object = pic, Style = st }); else if (s.Length > 0) r.T.Items.Add(new Inline { Kind = InlineKind.Text, Text = s, Style = st });
            if (f.First < 0) r.T.Items.Add(new Inline { Kind = InlineKind.Tab, Style = st, Tag = TextPara.BulletGap }); else r.T.Items.Add(new Inline { Kind = InlineKind.Text, Text = "\u00A0", Style = st });
        }

        public static string Number(string type, int n)
        {
            string s; CultureInfo ci = CultureInfo.InvariantCulture;
            if (type.StartsWith("alphaLc", StringComparison.Ordinal)) s = Letters(n).ToLowerInvariant(); else if (type.StartsWith("alphaUc", StringComparison.Ordinal)) s = Letters(n); else if (type.StartsWith("romanLc", StringComparison.Ordinal)) s = Numerals.Roman(n).ToLowerInvariant(); else if (type.StartsWith("romanUc", StringComparison.Ordinal)) s = Numerals.Roman(n);
            else if (type == "circleNumWdBlackPlain" && n >= 1 && n <= 10) return ((char)(0x2775 + n)).ToString(); else if (type.StartsWith("circleNum", StringComparison.Ordinal) && n >= 1 && n <= 20) return ((char)(0x245F + n)).ToString();
            else if (type.StartsWith("arabicDb", StringComparison.Ordinal)) { var sb = new StringBuilder(); foreach (char c in n.ToString(ci)) sb.Append((char)(c + 0xFEE0)); s = sb.ToString(); if (type.EndsWith("Period", StringComparison.Ordinal)) return s + "\uFF0E"; }
            else if (type.StartsWith("ea1Cht", StringComparison.Ordinal)) s = Numerals.Format(n, "taiwaneseCounting"); else if (type.StartsWith("ea1Chs", StringComparison.Ordinal)) s = Numerals.Format(n, "chineseCounting"); else if (type.StartsWith("ea1Jpn", StringComparison.Ordinal)) s = Numerals.Format(n, "japaneseCounting");
            else if (type.StartsWith("thaiAlpha", StringComparison.Ordinal)) s = Numerals.Format(n, "thaiLetters"); else if (type.StartsWith("thaiNum", StringComparison.Ordinal)) s = Numerals.Format(n, "thaiNumbers"); else if (type.StartsWith("hindi", StringComparison.Ordinal)) s = Numerals.Format(n, "hindiNumbers"); else if (type == "arabic1Minus") s = Numerals.Format(n, "arabicAlpha"); else if (type == "arabic2Minus") s = Numerals.Format(n, "arabicAbjad"); else if (type == "hebrew2Minus") s = Numerals.Format(n, "hebrew1");
            else s = n.ToString(ci);
            return type.EndsWith("ParenBoth", StringComparison.Ordinal) ? "(" + s + ")" : type.EndsWith("ParenR", StringComparison.Ordinal) ? s + ")" : type.EndsWith("Period", StringComparison.Ordinal) ? s + "." : type.EndsWith("Minus", StringComparison.Ordinal) ? s + "-" : s;
        }

        static string Letters(int n) { return n > 0 ? new string((char)('A' + (n - 1) % 26), Math.Min(50, (n - 1) / 26 + 1)) : n.ToString(CultureInfo.InvariantCulture); }

        // ------------------------------------------------------------------ layout

        /// <summary>Height of the text when it is this wide.</summary>
        public double Height(double width) { Lay(width, double.MaxValue); return total; }

        /// <summary>Room that the text needs at the least and at the most.</summary>
        public void Extent(out double most, out double least)
        {
            most = least = 0; foreach (Para p in paras) { double a, b; p.T.RightEdge = 1e6; p.T.Extent(p.F.Left + p.F.First, out a, out b); most = Math.Max(most, a + p.F.Right); least = Math.Max(least, b + p.F.Right); }
        }

        void Lay(double width, double height)
        {
            if (laidFor == width && laidHigh == height) return; laidFor = width; laidHigh = height; lines.Clear(); double y = 0, col = Math.Max(1, (width - (columns - 1) * gap) / columns); int c = 0; widest = 0; double deepest = 0;
            for (int i = 0; i < paras.Count; i++)
            {
                Para p = paras[i]; TextPara t = p.T; LineFormat f = p.F; if (i > 0) y += p.Before; int pos = 0; bool first = true; t.RightEdge = Wrap ? col - f.Right : 1e6;
                while (true)
                {
                    double x = first ? f.Left + f.First : f.Left, limit = Math.Max(x + 1, col - f.Right); TextLine l = t.Fill(pos, x, Wrap ? limit : 1e6, true); l.Limit = limit; double up = l.Ascent + l.Leading, h = up + l.Descent, want = p.Exact > 0 ? p.Exact : h * p.Factor;
                    if (columns > 1 && y > 0 && y + want > height + 0.5 && c < columns - 1) { deepest = Math.Max(deepest, y); c++; y = 0; }
                    lines.Add(new Line { P = p, L = l, Y = y, Base = y + up + want - h, X = c * (col + gap) }); y += want; widest = Math.Max(widest, l.X + l.Width + f.Right); pos = l.End; first = false; if (l.Last) break;
                }
                if (i < paras.Count - 1) y += p.After;
            }
            total = Math.Max(deepest, y);
        }

        static TextAlign AlignOf(LineFormat f)
        {
            switch (f.Align) { case "ctr": return TextAlign.Center; case "r": return f.Rtl ? TextAlign.Start : TextAlign.End; case "just": case "justLow": case "thaiDist": return TextAlign.Justify; case "dist": return TextAlign.Distribute; }
            return f.Rtl ? TextAlign.End : TextAlign.Start;
        }

        /// <summary>The text in its area. The origin is that of the area's coordinates.</summary>
        public Node Draw(Rect area)
        {
            if (Stacked) return Stack(area);
            var g = new Group(); double w = Math.Max(1, area.Width - L - R), h = Math.Max(0, area.Height - T - B); bool turned = Sideways; double wide = turned ? Math.Max(1, h) : w, high = turned ? w : h;
            Lay(wide, high); double free = high - total, y = Anchor == "ctr" ? free / 2 : Anchor == "b" ? free : 0, x = 0;
            if (Centre && columns == 1 && (!Wrap || widest < wide)) x = (wide - widest) / 2;
            // The upper left corner of turned text is another corner of the area.
            if (Vert == "vert270") g.M = new Mat(0, -1, 1, 0, area.X + L, area.Y + T + wide); else if (turned) g.M = new Mat(0, 1, -1, 0, area.X + L + high, area.Y + T); else g.M = Mat.Translate(area.X + L, area.Y + T);
            var back = new Group(); var front = new Group(); g.Add(back); g.Add(front); double col = Math.Max(1, (wide - (columns - 1) * gap) / columns);
            foreach (Line l in lines)
            {
                TextAlign al = AlignOf(l.P.F); if (x != 0) l.L.Limit = Math.Max(1, widest);
                Group b = back, f = front; if (l.X + x != 0) { b = new Group(l.X + x, 0); back.Add(b); f = new Group(l.X + x, 0); front.Add(f); } l.P.T.Place(l.L, al, x != 0 ? widest : col, y + l.Base, b, f); if (x != 0) l.L.Limit = col - l.P.F.Right;
            }
            return g;
        }

        /// <summary>One line of a text that is going to be bent.</summary>
        public sealed class Row { public Group G; public double Top, Base, Bottom, Width; public TextAlign Align; }

        /// <summary>The lines as they are before they are bent: broken only where the text says so.</summary>
        public List<Row> Rows(out double wide)
        {
            bool wrap = Wrap; int cols = columns; Wrap = false; columns = 1; laidFor = -1; Lay(1e6, double.MaxValue); Wrap = wrap; columns = cols; laidFor = -1; wide = Math.Max(1, widest); var r = new List<Row>();
            foreach (Line l in lines) { var g = new Group(); TextAlign al = AlignOf(l.P.F); if (al == TextAlign.Justify || al == TextAlign.Distribute) al = TextAlign.Start; l.L.Limit = wide - l.P.F.Right; l.P.T.Place(l.L, al, wide, l.Base, g, g); r.Add(new Row { G = g, Top = l.Base - l.L.Ascent, Base = l.Base, Bottom = l.Base + l.L.Descent, Width = l.L.Width, Align = al }); } return r;
        }

        /// <summary>Letters that stand upright one below the other.</summary>
        Node Stack(Rect area)
        {
            var g = new Group(); double w = Math.Max(1, area.Width - L - R), h = Math.Max(1, area.Height - T - B); var cols = new List<List<KeyValuePair<TextPara, TextLine>>>(); double thick = 0;
            foreach (Para p in paras)
            {
                var c = new List<KeyValuePair<TextPara, TextLine>>(); cols.Add(c); double y = 0;
                foreach (Inline i in p.T.Items)
                {
                    if (i.Kind == InlineKind.LineBreak) { c = new List<KeyValuePair<TextPara, TextLine>>(); cols.Add(c); y = 0; continue; } if (i.Kind != InlineKind.Text) continue; TextElementEnumerator e = StringInfo.GetTextElementEnumerator(i.Text);
                    while (e.MoveNext()) { var t = new TextPara { MinLineFactor = 1.2, Mark = i.Style }; t.Add(e.GetTextElement(), i.Style); t.Prepare(); TextLine l = t.Fill(0, 0, 1e6, true); if (y + l.Height > h && y > 0) { c = new List<KeyValuePair<TextPara, TextLine>>(); cols.Add(c); y = 0; } c.Add(new KeyValuePair<TextPara, TextLine>(t, l)); y += l.Height; thick = Math.Max(thick, Math.Max(l.Width, l.Height)); }
                }
            }
            double sum = cols.Count * thick, x0 = Centre || cols.Count == 1 && Anchor == "ctr" ? (w - sum) / 2 : 0;
            for (int k = 0; k < cols.Count; k++)
            {
                double x = Vert == "wordArtVertRtl" ? w - (k + 1) * thick : x0 + k * thick, y = 0, len = 0; foreach (var q in cols[k]) len += q.Value.Height; if (Anchor == "ctr") y = (h - len) / 2; else if (Anchor == "b") y = h - len;
                foreach (var q in cols[k]) { var line = new Group(area.X + L + x + (thick - q.Value.Width) / 2, area.Y + T + y); q.Key.Place(q.Value, TextAlign.Start, 0, q.Value.Ascent + q.Value.Leading, line, line); g.Add(line); y += q.Value.Height; }
            }
            return g;
        }
    }
}
