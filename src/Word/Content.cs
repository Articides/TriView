using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TriView.Word
{
    abstract class Block { public El E; public bool KeepNext, Hidden; }

    sealed class ParaBlock : Block
    {
        public ParaProps P; public Style Style; public TextPara T; public RunProps Mark; public ParaBox Box; public ParaInfo Info; public string StyleId = "";
        /// <summary>True when the paragraph has nothing that is drawn, not even an empty picture.</summary>
        public bool Blank; public bool EndsWithBreak;
    }

    /// <summary>Formatting that the surrounding table style adds to a cell.</summary>
    sealed class CellFormat { public List<El> Para = new List<El>(), Run = new List<El>(); public Color? Ground; }

    /// <summary>An open complex field.</summary>
    sealed class Field
    {
        public Field Parent; public StringBuilder Code = new StringBuilder(); public bool InResult, Skip; public string Pending; public LinkTarget Link; public string Tip; public El Data;
    }

    /// <summary>One stream of text with everything its paragraphs share.</summary>
    sealed class Story
    {
        public string Part; public Field Field; public CellFormat Cell; public string NoteLabel; public bool Header, Note, InShape, Vertical; public Color? Ground;
        /// <summary>Values for page number fields; null keeps the text stored in the file.</summary>
        public string Page, Pages, SectionPages, SectionNumber; public PageLayout OnPage; public Host Host; public SectionProps Section;
        public Story Inner() { var s = (Story)MemberwiseClone(); s.Field = null; return s; }
    }

    sealed partial class WordDocument
    {
        // ------------------------------------------------------------------ properties

        struct BaseKey { public Style S; public CellFormat C; }
        readonly Dictionary<BaseKey, RunProps> baseRuns = new Dictionary<BaseKey, RunProps>();

        RunProps BaseRun(Style st, CellFormat cell)
        {
            var key = new BaseKey { S = st, C = cell }; RunProps r;
            if (baseRuns.TryGetValue(key, out r)) return r;
            r = new RunProps(); r.Apply(styles.DefaultRun);
            if (cell != null && cell.Run.Count > 0) r.ApplyStyle(cell.Run);
            if (st != null) r.ApplyStyle(styles.RunChain(st));
            return baseRuns[key] = r;
        }

        ParaProps PropsOf(El p, CellFormat cell, out Style style)
        {
            var pp = new ParaProps(); pp.Apply(styles.DefaultPara);
            if (cell != null) foreach (El e in cell.Para) pp.Apply(e);
            El pPr = p == null ? null : p.K("w:pPr"), direct = pPr == null ? null : pPr.K("w:numPr"), idEl = pPr == null ? null : pPr.K("w:pStyle");
            string id = idEl == null ? null : idEl.A("w:val");
            Style st = style = styles.Get(id, "paragraph") ?? styles.DefaultParagraph;
            bool none = direct != null && direct.K("w:numId") != null && direct.K("w:numId").Int("w:val", 0) == 0;
            if (st != null)
                foreach (Style s in styles.Chain(st))
                {
                    if (s.PPr == null) continue;
                    El num = s.PPr.K("w:numPr");
                    if (num != null && !none)
                    {
                        int nid = num.K("w:numId") != null ? num.K("w:numId").Int("w:val", 0) : pp.NumId, lvl = num.K("w:ilvl") != null ? num.K("w:ilvl").Int("w:val", 0) : numbering.LevelOfStyle(nid, s.Id, 0);
                        lvl = Math.Max(0, Math.Min(8, lvl)); pp.NumId = nid; pp.Level = lvl;
                        NumLevel l = numbering.Level(nid, lvl); if (l != null) pp.Apply(l.PPr);
                        int keep = pp.NumId, keepLevel = pp.Level; pp.Apply(s.PPr); pp.NumId = keep; pp.Level = keepLevel;
                    }
                    else pp.Apply(s.PPr);
                }
            if (none) pp.NumId = 0;
            if (pPr != null)
            {
                if (direct != null && !none)
                {
                    if (direct.K("w:numId") != null) pp.NumId = direct.K("w:numId").Int("w:val", 0);
                    if (direct.K("w:ilvl") != null) pp.Level = Math.Max(0, Math.Min(8, direct.K("w:ilvl").Int("w:val", 0)));
                    NumLevel l = numbering.Level(pp.NumId, pp.Level); if (l != null) pp.Apply(l.PPr);
                }
                int n = pp.NumId, v = pp.Level; pp.Apply(pPr); pp.NumId = none ? 0 : n; pp.Level = v;
            }
            return pp;
        }

        string ThemeFont(string name)
        {
            bool major = name.StartsWith("major", StringComparison.Ordinal);
            if (name.EndsWith("EastAsia", StringComparison.Ordinal)) return theme.EastAsia(major, themeLangEa);
            if (name.EndsWith("Bidi", StringComparison.Ordinal)) return theme.Complex(major, themeLangCs);
            return major ? theme.MajorLatin : theme.MinorLatin;
        }

        /// <summary>Colour from the attributes used all over Word files; null means automatic.</summary>
        Color? ColorOf(El e, string val, string themeName, string tint, string shade)
        {
            if (e == null) return null;
            string v = e.A(val);
            if (v != null && v != "auto" && v.Length == 6) return Paints.Hex(v, Colors.Black);
            string t = e.A(themeName);
            if (t != null && t != "none")
            {
                string n = t == "text1" || t == "dark1" ? "tx1" : t == "background1" || t == "light1" ? "bg1" : t == "text2" || t == "dark2" ? "tx2" : t == "background2" || t == "light2" ? "bg2" : t == "hyperlink" ? "hlink" : t == "followedHyperlink" ? "folHlink" : t;
                Color c = colors.Scheme(n); double h, s, l, r, g, b; int k;
                if (e.A(tint) != null && int.TryParse(e.A(tint), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out k)) { OfficeColor.ToHsl(c.R / 255.0, c.G / 255.0, c.B / 255.0, out h, out s, out l); l = l * k / 255 + 1 - k / 255.0; OfficeColor.FromHsl(h, s, l, out r, out g, out b); c = Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255)); }
                if (e.A(shade) != null && int.TryParse(e.A(shade), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out k)) { OfficeColor.ToHsl(c.R / 255.0, c.G / 255.0, c.B / 255.0, out h, out s, out l); l = l * k / 255; OfficeColor.FromHsl(h, s, l, out r, out g, out b); c = Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255)); }
                return c;
            }
            if (v != null && v != "auto") { Color p = OfficeColor.Preset(v); if (p != Colors.Black || v == "black") return p; }
            return null;
        }

        Color BorderColor(El e) { return ColorOf(e, "w:color", "w:themeColor", "w:themeTint", "w:themeShade") ?? Colors.Black; }

        /// <summary>Colour of a shading element, patterns mixed to one tone; null when there is none.</summary>
        Color? ShadeColor(El shd)
        {
            if (shd == null) return null;
            string v = shd.A("w:val", "clear"); if (v == "nil") return null;
            Color? fill = ColorOf(shd, "w:fill", "w:themeFill", "w:themeFillTint", "w:themeFillShade"), ink = ColorOf(shd, "w:color", "w:themeColor", "w:themeTint", "w:themeShade");
            if (v == "clear") return fill;
            double p = 0.25;
            if (v == "solid") p = 1; else if (v.StartsWith("pct", StringComparison.Ordinal)) p = Num.Parse(v.Substring(3), 25) / 100;
            if (v == "pct12" || v == "pct37" || v == "pct62" || v == "pct87") p += 0.005;
            Color a = fill ?? Colors.White, b = ink ?? Colors.Black;
            return Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * p), (byte)Math.Round(a.G + (b.G - a.G) * p), (byte)Math.Round(a.B + (b.B - a.B) * p));
        }

        static Color? HighlightColor(string v)
        {
            switch (v)
            {
                case "yellow": return Color.FromRgb(255, 255, 0); case "green": return Color.FromRgb(0, 255, 0); case "cyan": return Color.FromRgb(0, 255, 255); case "magenta": return Color.FromRgb(255, 0, 255);
                case "blue": return Color.FromRgb(0, 0, 255); case "red": return Color.FromRgb(255, 0, 0); case "darkBlue": return Color.FromRgb(0, 0, 128); case "darkCyan": return Color.FromRgb(0, 128, 128);
                case "darkGreen": return Color.FromRgb(0, 128, 0); case "darkMagenta": return Color.FromRgb(128, 0, 128); case "darkRed": return Color.FromRgb(128, 0, 0); case "darkYellow": return Color.FromRgb(128, 128, 0);
                case "darkGray": return Color.FromRgb(128, 128, 128); case "lightGray": return Color.FromRgb(192, 192, 192); case "black": return Colors.Black; case "white": return Colors.White;
            }
            return null;
        }

        RunStyle StyleOf(RunProps p, Color? ground)
        {
            var s = new RunStyle
            {
                Ascii = Pick(p.AsciiTheme, p.Ascii, "Times New Roman"), HAnsi = Pick(p.HAnsiTheme, p.HAnsi, null), EastAsia = Pick(p.EastAsiaTheme, p.EastAsia, null), Complex = Pick(p.ComplexTheme, p.Complex, "Times New Roman"),
                Bold = p.T[RunProps.Bold], Italic = p.T[RunProps.Italic], BoldCs = p.T[RunProps.BoldCs], ItalicCs = p.T[RunProps.ItalicCs], Caps = p.T[RunProps.Caps], SmallCaps = p.T[RunProps.SmallCaps], Strike = p.T[RunProps.Strike], DoubleStrike = p.T[RunProps.DoubleStrike],
                Emboss = p.T[RunProps.Emboss], Imprint = p.T[RunProps.Imprint], Shadow = p.T[RunProps.Shadow], Size = p.Size * Num.Pt, SizeCs = p.SizeCs * Num.Pt, HintEastAsia = p.HintEastAsia, ForceComplex = p.Cs || p.Rtl, Rtl = p.Rtl,
                Spacing = p.Spacing, ScaleX = p.Scale, Raise = p.Position, KernFrom = p.Kern > 0 ? p.Kern * Num.Pt - 0.01 : -1, Super = p.Align == "superscript", Sub = p.Align == "subscript", Emphasis = p.Emphasis == "none" ? null : p.Emphasis, Lang = p.Lang, FitWidth = p.FitWidth, FitId = p.FitId
            };
            if (s.HAnsi == null) s.HAnsi = s.Ascii;
            Color? shade = ShadeColor(p.Shade), mark = p.Highlight == null ? null : HighlightColor(p.Highlight.A("w:val"));
            if (shade != null) { s.Shade = Paints.Solid(shade.Value); ground = shade; }
            if (mark != null) { s.Highlight = Paints.Solid(mark.Value); }
            Color ink = ColorOf(p.Color, "w:val", "w:themeColor", "w:themeTint", "w:themeShade") ?? (ground != null ? Paints.Luminance(ground.Value) < 0.24 ? Colors.White : Colors.Black : shapeInk ?? Colors.Black);
            s.Fill = Paints.Solid(ink);
            if (p.TextFill != null) { Brush b = shapes.TextFill(Retag(p.TextFill, "w14:", "a:"), colors); if (b != null) s.Fill = b; }
            if (p.TextOutline != null && p.TextOutline.K("w14:noFill") == null) { Pen o = shapes.TextOutline(Retag(p.TextOutline, "w14:", "a:"), colors); if (o != null) s.Outline = o; }
            if (p.T[RunProps.Outline]) { s.Outline = Paints.Line(s.Fill, Math.Max(0.4, s.Size * 0.03)); s.Fill = Paints.White; }
            if (p.W14Shadow != null && !s.Emboss && !s.Imprint) s.Shadow = true;
            if (s.Emboss || s.Imprint) s.Fill = Paints.Solid(Color.FromRgb(0xF2, 0xF2, 0xF2));
            if (p.Underline != null)
            {
                string u = p.Underline.A("w:val", "single");
                if (u != "none") { s.Underline = u; Color? c = ColorOf(p.Underline, "w:color", "w:themeColor", "w:themeTint", "w:themeShade"); if (c != null) s.UnderlineFill = Paints.Solid(c.Value); }
            }
            Edge e = EdgePainter.Read(p.Border, BorderColor);
            if (e != null) { s.Border = Paints.Line(Paints.Solid(e.Color), e.Width); s.BorderSpace = Math.Min(4, e.Space); }
            return s;
        }

        string Pick(string themeName, string font, string fallback)
        {
            if (themeName != null) { string f = ThemeFont(themeName); if (!string.IsNullOrEmpty(f)) return f; }
            return string.IsNullOrEmpty(font) ? fallback : font;
        }

        /// <summary>Copy of an element with another prefix, so that Word's own text effects can be read like drawing properties.</summary>
        internal static El Retag(El e, string from, string to)
        {
            var r = new El(string.Intern(e.Name.StartsWith(from, StringComparison.Ordinal) ? to + e.Name.Substring(from.Length) : e.Name)) { Text = e.Text }; r.SetAttributes(e.Attributes(from));
            foreach (El k in e.Kids) r.Add(Retag(k, from, to));
            return r;
        }

        ParaBox BoxOf(ParaProps p, double width)
        {
            Color? fill = ShadeColor(p.Shade); Edge t = EdgePainter.Read(p.Top, BorderColor), b = EdgePainter.Read(p.Bottom, BorderColor), l = EdgePainter.Read(p.LeftBorder, BorderColor), r = EdgePainter.Read(p.RightBorder, BorderColor);
            Edge m = EdgePainter.Read(p.Between, BorderColor), bar = EdgePainter.Read(p.Bar, BorderColor);
            if (fill == null && t == null && b == null && l == null && r == null && bar == null) return null;
            double left = p.Bidi ? p.Right : p.Left, right = p.Bidi ? p.Left : p.Right; if (p.First < 0) { if (p.Bidi) right += p.First; else left += p.First; }
            return new ParaBox { Fill = fill == null ? null : Paints.Solid(fill.Value), Top = t, Bottom = b, Left = l, Right = r, Between = m, Bar = bar, X0 = left, X1 = Math.Max(left + 1, width - right) };
        }

        // ------------------------------------------------------------------ paragraphs

        /// <summary>Turns a w:p element into a paragraph that is ready to be broken into lines.</summary>
        /// <summary>Since Word 2013 the spaces of justified lines may shrink by this share to make room for one more word.</summary>
        public static double Tightest = 0.25;

        /// <summary>A picture that stands on the line of the text.</summary>
        static InlineObject Standing(Node n, double w, double h) { var g = new Group(0, -h); g.Add(n); return new NodeObject(g, w, h, 0); }

        ParaBlock BuildPara(El p, Story s, double width)
        {
            var b = new ParaBlock { E = p }; Style st; b.P = PropsOf(p, s.Cell, out st); b.Style = st; b.StyleId = st == null ? "" : st.Id; b.KeepNext = b.P.KeepNext;
            RunProps bas = BaseRun(st, s.Cell); El pPr = p.K("w:pPr"), markPr = pPr == null ? null : pPr.K("w:rPr");
            RunProps mark = bas.Clone();
            if (markPr != null) { ApplyCharStyle(mark, markPr); mark.Apply(markPr); }
            b.Mark = mark; ParaProps pp = b.P; double em = mark.Size * Num.Pt;
            if (pp.LeftChars != 0 && pp.Left == 0) pp.Left = pp.LeftChars * em; if (pp.RightChars != 0 && pp.Right == 0) pp.Right = pp.RightChars * em; if (pp.FirstChars != 0 && pp.First == 0) pp.First = pp.FirstChars * em;
            if (pp.BeforeLines > 0 && pp.Before == 0) pp.Before = pp.BeforeLines * 16; if (pp.AfterLines > 0 && pp.After == 0) pp.After = pp.AfterLines * 16;
            if (pp.BeforeAuto) pp.Before = 280 * Num.Twip; if (pp.AfterAuto) pp.After = 280 * Num.Twip;
            Color? ground = ShadeColor(pp.Shade) ?? (s.Cell != null ? s.Cell.Ground : null) ?? s.Ground;
            var t = b.T = new TextPara
            {
                Rtl = pp.Bidi, Kinsoku = pp.Kinsoku, HangPunctuation = pp.HangPunctuation, HangulBreaks = !pp.WordWrap, AutoSpaceLatin = pp.SpaceLatin, AutoSpaceDigits = pp.SpaceDigits, Tabs = pp.Tabs, DefaultTab = defaultTab, RightEdge = width - pp.Right, Squeeze = compat >= 15 && (AlignOf(pp) == TextAlign.Justify || AlignOf(pp) == TextAlign.Distribute) ? Tightest : 0,
                Left = pp.Left, HangingTab = pp.First < 0, MarkCounts = true, AutoDecimal = s.Cell != null, Mark = StyleOf(mark, ground), Vertical = s.Vertical
            };
            if (pp.NumId > 0) Label(b, s, mark, ground);
            int before = t.Items.Count;
            new ParaWalker(this, b, s, bas, ground).Walk(p.Kids, null, null);
            bool any = false; foreach (Inline i in t.Items) if (i.Kind != InlineKind.Anchor) any = true;
            b.Blank = !any;
            if (!any && mark.T[RunProps.Vanish] || !any && t.Items.Count == 0 && markPr != null && markPr.K("w:del") != null) b.Hidden = true;
            if (mark.SpecVanish && any) { }
            b.Box = BoxOf(pp, width);
            t.Prepare();
            if (pp.Outline < 9 && s.Part == main && !s.InShape && s.Cell == null || s.Part == main && pp.Outline < 9)
            {
                string title = t.Text.Replace("\uFFFC", "").Replace('\t', ' ').Replace('\n', ' ').Replace("\f", "").Trim();
                if (title.Length > 0) b.Info = new ParaInfo { Outline = pp.Outline, Text = title };
            }
            if (s.Part == main) { if (b.Info == null) b.Info = new ParaInfo(); b.Info.StyleId = b.StyleId; b.Info.StyleName = st == null ? "" : st.Name; if (b.Info.Text == null) b.Info.Text = styleRefs ? t.Text.Replace("\uFFFC", "").Trim('\n', '\f', ' ') : ""; }
            string last = t.Text; b.EndsWithBreak = last.Length > 0 && (last[last.Length - 1] == '\f' || last[last.Length - 1] == '\v');
            return b;
        }

        void ApplyCharStyle(RunProps p, El rPr)
        {
            El rs = rPr.K("w:rStyle"); if (rs == null) return;
            Style c = styles.Get(rs.A("w:val"), "character"); if (c != null) p.ApplyStyle(styles.RunChain(c));
        }

        void Label(ParaBlock b, Story s, RunProps mark, Color? ground)
        {
            NumLevel lv; string text = numbering.Next(b.P.NumId, b.P.Level, out lv); if (lv == null) return;
            RunProps rp = mark.Clone(); rp.Underline = null; rp.Highlight = null; rp.Border = null; rp.Align = null; rp.T[RunProps.Vanish] = false; rp.T[RunProps.Strike] = false;
            if (lv.RPr != null) { ApplyCharStyle(rp, lv.RPr); rp.Apply(lv.RPr); }
            if (rp.T[RunProps.Vanish]) return;
            RunStyle st = StyleOf(rp, ground); TextPara t = b.T; InlineObject pic = lv.PicBullet == null ? null : BulletPicture(lv.PicBullet, st.Size);
            double w = 0;
            if (pic != null) { t.Items.Add(new Inline { Kind = InlineKind.Object, Object = pic, Style = st }); w = pic.Width; }
            else if (text.Length > 0)
            {
                t.Add(text, st);
                if (lv.Jc != "left" && lv.Jc != "start") { var m = new TextPara(); m.Add(text, st); m.Prepare(); double word; m.Extent(0, out w, out word); }
            }
            if (lv.Suffix == "tab") t.Items.Add(new Inline { Kind = InlineKind.Tab, Style = st, Tag = "label" });
            else if (lv.Suffix == "space") t.Add(" ", st);
            if (lv.Jc == "right" || lv.Jc == "end") b.P.First -= w; else if (lv.Jc == "center") b.P.First -= w / 2;
        }

        sealed class ParaWalker
        {
            readonly WordDocument d; readonly ParaBlock b; readonly Story s; readonly RunProps bas; readonly Color? ground; readonly TextPara t;
            public ParaWalker(WordDocument d, ParaBlock b, Story s, RunProps bas, Color? ground) { this.d = d; this.b = b; this.s = s; this.bas = bas; this.ground = ground; t = b.T; }

            /// <summary>Whether text at this point is shown: not inside a field's code.</summary>
            bool Shown { get { for (Field f = s.Field; f != null; f = f.Parent) if (!f.InResult || f.Skip) return false; return true; } }

            public void Walk(List<El> kids, LinkTarget link, string tip)
            {
                foreach (El e in kids)
                    switch (e.Name)
                    {
                        case "w:r": Run(e, link, tip); break;
                        case "w:hyperlink":
                            {
                                LinkTarget l = null; string anchor = e.A("w:anchor"); Rel rel = e.A("r:id") == null ? null : d.pkg.Rel(s.Part, e.A("r:id"));
                                if (rel != null) { string u = rel.Target; if (!string.IsNullOrEmpty(anchor)) u += "#" + anchor; l = new LinkTarget { Uri = u }; }
                                else if (!string.IsNullOrEmpty(anchor)) l = d.Bookmark(anchor);
                                Walk(e.Kids, l ?? link, e.A("w:tooltip") ?? (l != null ? l.Uri : tip)); break;
                            }
                        case "w:ins": case "w:moveTo": case "w:smartTag": case "w:customXml": case "w:dir": case "w:bdo": case "w:sdtContent": case "w:subDoc": Walk(e.Kids, link, tip); break;
                        case "w:sdt": Sdt(e, link, tip); break;
                        case "w:fldSimple":
                            {
                                var f = new Field { Parent = s.Field }; f.Code.Append(e.A("w:instr", "")); s.Field = f; Separate(f);
                                Walk(e.Kids, link, tip); EndField(null); break;
                            }
                        case "w:bookmarkStart": { string n = e.A("w:name"); if (n != null) Zero("bookmark:" + n); break; }
                        case "m:oMath": if (Shown) Math(e, false, null); break;
                        case "m:oMathPara": if (Shown) foreach (El m in e.Ks("m:oMath")) Math(m, true, e.Path("m:oMathParaPr", "m:jc")); break;
                    }
            }

            void Sdt(El e, LinkTarget link, string tip)
            {
                El c = e.K("w:sdtContent"); if (c != null) Walk(c.Kids, link, tip);
            }

            void Zero(object tag) { t.Items.Add(new Inline { Kind = InlineKind.Anchor, Tag = tag }); }

            void Math(El m, bool display, El jc)
            {
                if (display && b.P.Jc != "center") { string a = jc == null ? "center" : jc.A("m:val", "center"); b.P.Jc = a == "left" ? "left" : a == "right" ? "right" : "center"; if (a != "left") { b.P.First = 0; } }
                RunStyle st = StyleOf(bas);
                foreach (InlineObject o in d.MathObjects(m, bas, ground, display, System.Math.Max(1, t.RightEdge - b.P.Left))) t.Items.Add(new Inline { Kind = o == null ? InlineKind.LineBreak : InlineKind.Object, Object = o, Style = st });
            }

            RunStyle StyleOf(RunProps p) { return d.StyleOf(p, ground); }

            void Run(El r, LinkTarget link, string tip)
            {
                RunProps rp = bas; El rPr = r.K("w:rPr"); RunStyle st = null;
                if (rPr != null) { rp = bas.Clone(); d.ApplyCharStyle(rp, rPr); rp.Apply(rPr); }
                Func<RunStyle> style = delegate
                {
                    if (st != null) return st;
                    st = StyleOf(rp); LinkTarget l = link; string h = tip;
                    for (Field f = s.Field; f != null && l == null; f = f.Parent) { l = f.Link; h = f.Tip; }
                    st.Link = l; st.Tip = h; return st;
                };
                bool hidden = rp.T[RunProps.Vanish];
                foreach (El e in r.Kids)
                {
                    switch (e.Name)
                    {
                        case "w:rPr": continue;
                        case "w:fldChar":
                            {
                                string type = e.A("w:fldCharType");
                                if (type == "begin") s.Field = new Field { Parent = s.Field, Data = e.K("w:ffData") };
                                else if (type == "separate") { if (s.Field != null) Separate(s.Field); }
                                else if (type == "end") EndField(hidden ? null : style);
                                continue;
                            }
                        case "w:instrText": if (s.Field != null && !s.Field.InResult) s.Field.Code.Append(e.Text); continue;
                    }
                    if (hidden) continue;
                    if (!Shown)
                    {
                        // The result of a field that is computed here: its first run lends the formatting.
                        Field f = s.Field; if (f != null && f.InResult && f.Skip && f.Pending != null && ParentShown(f) && (e.Name == "w:t" || e.Name == "w:tab" || e.Name == "w:noBreakHyphen")) { t.Add(f.Pending, style()); f.Pending = null; }
                        continue;
                    }
                    switch (e.Name)
                    {
                        case "w:t":
                            {
                                string x = e.Text; if (string.IsNullOrEmpty(x)) break;
                                if (e.A("xml:space") != "preserve") x = x.Trim(' ', '\t', '\r', '\n');
                                t.Add(x.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' '), style()); break;
                            }
                        case "w:tab": t.Items.Add(new Inline { Kind = InlineKind.Tab, Style = style() }); break;
                        case "w:ptab":
                            {
                                string a = e.A("w:alignment", "left"), l = e.A("w:leader", "none");
                                t.Items.Add(new Inline { Kind = InlineKind.Tab, Style = style(), Stop = new TabStop { Absolute = true, Align = a == "center" ? TabAlign.Center : a == "right" ? TabAlign.Right : TabAlign.Left, Leader = l == "dot" ? '.' : l == "hyphen" ? '-' : l == "underscore" ? '_' : l == "middleDot" ? '\u00B7' : '\0' } }); break;
                            }
                        case "w:br":
                            {
                                string k = e.A("w:type", "textWrapping");
                                t.Items.Add(new Inline { Kind = k == "page" ? InlineKind.PageBreak : k == "column" ? InlineKind.ColumnBreak : InlineKind.LineBreak, Style = style(), Tag = k == "textWrapping" && e.A("w:clear", "none") != "none" ? "clear" : null }); break;
                            }
                        case "w:cr": t.Items.Add(new Inline { Kind = InlineKind.LineBreak, Style = style() }); break;
                        case "w:noBreakHyphen": t.Add("\u2011", style()); break;
                        case "w:softHyphen": t.Add("\u00AD", style()); break;
                        case "w:sym":
                            {
                                int c; if (!int.TryParse(e.A("w:char", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c)) break;
                                RunStyle q = style().Clone(); q.Ascii = q.HAnsi = q.Complex = e.A("w:font", q.Ascii); q.EastAsia = null; q.HintEastAsia = false; q.ForceComplex = false;
                                if (c > 0 && c < 0x10000) t.Add(((char)c).ToString(), q); break;
                            }
                        case "w:pgNum": if (s.Page != null) t.Add(s.Page, style()); break;
                        case "w:footnoteReference": case "w:endnoteReference": NoteRef(e, style()); break;
                        case "w:footnoteRef": case "w:endnoteRef": if (s.NoteLabel != null) t.Add(s.NoteLabel, style()); break;
                        case "w:drawing": case "w:pict": case "w:object": Drawing(e, style()); break;
                        case "w:ruby": Ruby(e, style()); break;
                        case "w:dayLong": t.Add(DateTime.Now.ToString("dddd"), style()); break; case "w:dayShort": t.Add(DateTime.Now.ToString("dd"), style()); break;
                        case "w:monthLong": t.Add(DateTime.Now.ToString("MMMM"), style()); break; case "w:monthShort": t.Add(DateTime.Now.ToString("MM"), style()); break;
                        case "w:yearLong": t.Add(DateTime.Now.ToString("yyyy"), style()); break; case "w:yearShort": t.Add(DateTime.Now.ToString("yy"), style()); break;
                    }
                }
            }

            static bool ParentShown(Field f) { for (f = f.Parent; f != null; f = f.Parent) if (!f.InResult || f.Skip) return false; return true; }

            void Drawing(El e, RunStyle st)
            {
                foreach (DrawnObject o in d.ReadDrawing(e, s, st))
                {
                    if (o.Inline)
                    {
                        // A picture as a line of its own: the exact line height must not cut it off.
                        t.Items.Add(new Inline { Kind = InlineKind.Object, Object = Standing(o.Node, o.Width, o.Height), Style = st });
                    }
                    else Zero(o);
                }
            }

            void NoteRef(El e, RunStyle st)
            {
                bool end = e.Name == "w:endnoteReference"; string id = e.A("w:id"); if (id == null) return;
                Note n = d.NewNote(id, end, e.Bool("w:customMarkFollows", false), s); if (n == null) return;
                t.Items.Add(new Inline { Kind = InlineKind.Anchor, Tag = n });
                if (n.Label != null) t.Add(n.Label, st);
            }

            void Ruby(El e, RunStyle st)
            {
                El bE = e.K("w:rubyBase"), tE = e.K("w:rt"), pr = e.K("w:rubyPr"); if (bE == null) return;
                TextPara a = Part(bE), c = tE == null ? new TextPara() : Part(tE); a.Prepare(); c.Prepare(); double wa, wc, word; a.Extent(0, out wa, out word); c.Extent(0, out wc, out word);
                double w = System.Math.Max(wa, wc), raise = pr != null && pr.K("w:hpsRaise") != null ? pr.K("w:hpsRaise").Dbl("w:val", 0) * 96 / 144 : st.Size * 0.9; TextLine la = a.Fill(0, 0, 1e6, true), lc = c.Fill(0, 0, 1e6, true);
                var g = new Group(); var ga = new Group((w - wa) / 2, 0); a.Place(la, TextAlign.Start, 0, 0, ga, ga); g.Add(ga);
                if (c.Length > 0) { var gc = new Group((w - wc) / 2, -raise) { HasText = false }; c.Place(lc, TextAlign.Start, 0, 0, gc, gc); g.Add(gc); }
                t.Items.Add(new Inline { Kind = InlineKind.Object, Style = st, Object = new NodeObject(g, w, System.Math.Max(la.Ascent, raise + lc.Ascent), la.Descent) });
            }

            TextPara Part(El e)
            {
                var pb = new ParaBlock { P = b.P, T = new TextPara() }; var inner = s.Inner();
                new ParaWalker(d, pb, inner, bas, ground).Walk(e.Kids, null, null);
                return pb.T;
            }

            // -------------------------------------------------------------- fields

            void Separate(Field f)
            {
                f.InResult = true; string code = f.Code.ToString().Trim(); List<string> a = Words(code); if (a.Count == 0) return;
                switch (a[0].ToUpperInvariant())
                {
                    case "PAGE": if (s.Page != null) Compute(f, Reformat(s.Page, a, s.OnPage)); break;
                    case "NUMPAGES": if (s.Pages != null) Compute(f, Reformat(s.Pages, a, null)); break;
                    case "SECTIONPAGES": if (s.SectionPages != null) Compute(f, Reformat(s.SectionPages, a, null)); break;
                    case "SECTION": if (s.SectionNumber != null) Compute(f, Reformat(s.SectionNumber, a, null)); break;
                    case "STYLEREF": if (s.OnPage != null && a.Count > 1) { string v = d.StyleRef(a[1], s.OnPage, Array.IndexOf(a.ToArray(), "\\l") > 0); if (v != null) Compute(f, v); } break;
                    case "SYMBOL":
                        {
                            int c; if (a.Count < 2 || !(a[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? int.TryParse(a[1].Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out c) : int.TryParse(a[1], out c))) break;
                            int k = a.IndexOf("\\f"); RunStyle q = StyleOf(bas).Clone(); if (k > 0 && k + 1 < a.Count) q.Ascii = q.HAnsi = a[k + 1]; k = a.IndexOf("\\s"); double z; if (k > 0 && k + 1 < a.Count && Num.TryParse(a[k + 1], out z)) q.Size = z * Num.Pt;
                            if (ParentShown(f)) t.Add(((char)c).ToString(), q); f.Skip = true; break;
                        }
                    case "FORMCHECKBOX":
                        {
                            El c = f.Data == null ? null : f.Data.K("w:checkBox"); bool on = c != null && (c.K("w:checked") != null ? c.K("w:checked").Bool("w:val", true) : c.K("w:default") != null && c.K("w:default").Bool("w:val", true));
                            Compute(f, on ? "\u2612" : "\u2610"); break;
                        }
                    case "FORMDROPDOWN":
                        {
                            El c = f.Data == null ? null : f.Data.K("w:ddList"); if (c == null) break; var l = new List<El>(c.Ks("w:listEntry")); El sel = c.K("w:result") ?? c.K("w:default"); int i = sel == null ? 0 : sel.Int("w:val", 0);
                            if (i >= 0 && i < l.Count) Compute(f, l[i].A("w:val", "")); break;
                        }
                    case "HYPERLINK":
                        {
                            string url = null, mark = null;
                            for (int i = 1; i < a.Count; i++) { if (a[i] == "\\l" && i + 1 < a.Count) mark = a[++i]; else if (a[i] == "\\o" && i + 1 < a.Count) f.Tip = a[++i]; else if (a[i] == "\\t" && i + 1 < a.Count) i++; else if (a[i][0] != '\\' && url == null) url = a[i]; }
                            f.Link = !string.IsNullOrEmpty(url) ? new LinkTarget { Uri = mark == null ? url : url + "#" + mark } : mark != null ? d.Bookmark(mark) : null; if (f.Tip == null && f.Link != null) f.Tip = f.Link.Uri; break;
                        }
                    case "REF": case "PAGEREF": case "NOTEREF": if (a.Count > 1 && a.IndexOf("\\h") > 0) f.Link = d.Bookmark(a[1]); break;
                }
            }

            static void Compute(Field f, string v) { f.Pending = v; f.Skip = true; }

            void EndField(Func<RunStyle> style)
            {
                Field f = s.Field; if (f == null) return;
                if (!f.InResult) Separate(f);
                s.Field = f.Parent;
                if (f.Pending != null && Shown) t.Add(f.Pending, style != null ? style() : StyleOf(bas));
            }

            /// <summary>Applies switches such as \* ROMAN.</summary>
            string Reformat(string v, List<string> a, PageLayout page)
            {
                int k = a.IndexOf("\\*"), n; if (k < 0 || k + 1 >= a.Count) return v;
                if (page != null) n = page.Number; else if (!int.TryParse(v, out n)) return v;
                string f = a[k + 1];
                switch (f.ToLowerInvariant())
                {
                    case "arabic": return n.ToString(); case "roman": return f[0] == 'R' ? Numerals.Roman(n) : Numerals.Roman(n).ToLowerInvariant(); case "alphabetic": return Numerals.Letters(n, f[0] == 'A' ? 'A' : 'a');
                    case "ordinal": return Numerals.Format(n, "ordinal"); case "cardtext": return Numerals.Format(n, "cardinalText").ToLowerInvariant(); case "ordtext": return Numerals.Format(n, "ordinalText").ToLowerInvariant(); case "arabicdash": return "- " + n + " -"; case "hex": return n.ToString("X");
                }
                return v;
            }

            /// <summary>Splits a field code into words; quoted parts stay together.</summary>
            static List<string> Words(string s)
            {
                var r = new List<string>(); int i = 0;
                while (i < s.Length)
                {
                    while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
                    if (i >= s.Length) break;
                    char q = s[i];
                    if (q == '"' || q == '\u201C' || q == '\u201D')
                    {
                        var sb = new StringBuilder(); i++;
                        while (i < s.Length && s[i] != '"' && s[i] != '\u201C' && s[i] != '\u201D') { if (s[i] == '\\' && i + 1 < s.Length && (s[i + 1] == '\\' || s[i + 1] == '"')) i++; sb.Append(s[i++]); }
                        i++; r.Add(sb.Length == 0 ? " " : sb.ToString()); continue;
                    }
                    int j = i; while (j < s.Length && !char.IsWhiteSpace(s[j]) && s[j] != '"') j++;
                    if (j == i) j++;
                    r.Add(s.Substring(i, j - i)); i = j;
                }
                return r;
            }
        }
    }
}
