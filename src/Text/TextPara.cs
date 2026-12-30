using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    enum InlineKind : byte { Text, Tab, LineBreak, PageBreak, ColumnBreak, Object, Anchor }
    enum TabAlign : byte { Left, Center, Right, Decimal, Bar, Clear }
    enum TextAlign : byte { Start, Center, End, Justify, Distribute }

    sealed class TabStop
    {
        public double Pos; public TabAlign Align; public char Leader;
        public bool Absolute;            // a tab that aligns with the margins instead of the tab stops
    }

    /// <summary>A picture, shape or formula that sits in a line of text like a big letter.</summary>
    abstract class InlineObject
    {
        public double Width, Ascent, Descent;
        /// <summary>The object's look; the origin is its left end on the baseline.</summary>
        public abstract Node Build();
    }

    sealed class NodeObject : InlineObject
    {
        readonly Node node;
        public NodeObject(Node n, double width, double ascent, double descent) { node = n; Width = width; Ascent = ascent; Descent = descent; }
        public override Node Build() { return node; }
    }

    sealed class Inline
    {
        public InlineKind Kind; public string Text; public RunStyle Style; public InlineObject Object; public TabStop Stop;
        public object Tag;               // whatever the document format attaches: footnotes, anchored pictures, bookmarks ...
        public int Start;                // position in the paragraph's text
        public int Length { get { return Kind == InlineKind.Text ? Text.Length : Kind == InlineKind.Anchor ? 0 : 1; } }
    }

    /// <summary>One line of a paragraph as found by the line breaker.</summary>
    sealed class TextLine
    {
        public int Start, End;           // characters, including spaces that hang over the end
        public int Visible;              // end without those spaces
        public double X, Limit, Width;
        public double Ascent, Descent, Leading;       // leading goes above the ascent
        public double TextHeight;        // height that the letters alone need, without pictures
        public InlineKind Break;         // Text: the line is simply full
        public bool Last, Hyphen, HasObject, Empty;
        public double Height { get { return Ascent + Descent + Leading; } }
    }

    /// <summary>
    /// A paragraph of formatted text: chooses fonts and glyphs, breaks lines, handles tabs,
    /// justification and right-to-left text. Used for Word documents, slides and charts.
    /// </summary>
    sealed class TextPara
    {
        public readonly List<Inline> Items = new List<Inline>();
        public RunStyle Mark = new RunStyle();
        /// <summary>The invisible mark at the end makes the last line as high as its own font needs.</summary>
        public bool MarkCounts;
        public bool Rtl, Kinsoku = true, HangPunctuation = true, HangulBreaks, AutoSpaceLatin = true, AutoSpaceDigits = true, Vertical;
        public List<TabStop> Tabs = new List<TabStop>(); public double DefaultTab = 48, RightEdge;
        public double Left; public bool HangingTab;
        /// <summary>Marks the space after a bullet on a slide: up to the indent, and none behind a wide bullet.</summary>
        public static readonly object BulletGap = new object();
        /// <summary>Numbers line up at a decimal tab stop without needing a tab character, as in table cells.</summary>
        public bool AutoDecimal;
        /// <summary>The slides program keeps lines at least 1.2 times the font size apart.</summary>
        public double MinLineFactor;
        /// <summary>Share of the width of its spaces that a line may give up so that one more word fits in.</summary>
        public double Squeeze;

        string text = ""; int n;
        int[] item; TextFace[] face; ushort[] gid; double[] adv; byte[] level; byte[] flag; Chunk[] chunk;

        const byte Break = 1, Space = 2, Small = 4, Wide = 8, NoGlyph = 16, Drop = 32, Cs = 64;

        sealed class Chunk { public int Start, End; public Drawing D; public double Width; }

        public int Length { get { return n; } }
        public string Text { get { return text; } }

        public void Add(string s, RunStyle st) { if (!string.IsNullOrEmpty(s)) Items.Add(new Inline { Kind = InlineKind.Text, Text = s, Style = st }); }

        public void Prepare()
        {
            var sb = new StringBuilder();
            foreach (Inline it in Items)
            {
                it.Start = sb.Length;
                switch (it.Kind)
                {
                    case InlineKind.Text: sb.Append(it.Text); break;
                    case InlineKind.Tab: sb.Append('\t'); break;
                    case InlineKind.LineBreak: sb.Append('\n'); break;
                    case InlineKind.PageBreak: sb.Append('\f'); break;
                    case InlineKind.ColumnBreak: sb.Append('\v'); break;
                    case InlineKind.Object: sb.Append('\uFFFC'); break;
                }
            }
            text = sb.ToString(); n = text.Length;
            item = new int[n]; face = new TextFace[n]; gid = new ushort[n]; adv = new double[n]; flag = new byte[n]; chunk = null; level = null;
            for (int k = 0; k < Items.Count; k++)
            {
                Inline it = Items[k]; int len = it.Length;
                for (int i = it.Start; i < it.Start + len; i++) item[i] = k;
                if (it.Kind == InlineKind.Text) Shape(it);
                else if (len == 1) { face[it.Start] = (it.Style ?? Mark).AsciiFace; if (it.Kind == InlineKind.Object) adv[it.Start] = it.Object.Width; }
            }
            Kerning(); AutoSpacing(); FitText();
            FindBreaks();
            if (Rtl || Bidi.Needed(text))
            {
                sbyte[] hints = null;
                foreach (Inline it in Items) if (it.Kind == InlineKind.Text && it.Style.Rtl) { if (hints == null) hints = new sbyte[n]; for (int i = it.Start; i < it.Start + it.Text.Length; i++) hints[i] = 1; }
                level = Bidi.Levels(text, Rtl ? 1 : 0, hints);
            }
        }

        // ------------------------------------------------------------------ glyphs

        double SizeAt(int i)
        {
            RunStyle st = Items[item[i]].Style ?? Mark; byte f = flag[i];
            double s = (f & Cs) != 0 && st.SizeCs > 0 ? st.SizeCs : st.Size;
            if ((f & Small) != 0) s *= RunStyle.SmallCapSize;
            if (st.Super || st.Sub) s *= RunStyle.ScriptSize;
            return s;
        }

        static double RaiseOf(RunStyle st)
        {
            double r = st.Raise;
            if (st.Super || st.Sub) r += st.Size * (st.ScriptShift != 0 ? st.ScriptShift : st.Super ? RunStyle.SuperShift : -RunStyle.SubShift);
            return r;
        }

        void Shape(Inline it)
        {
            RunStyle st = it.Style; int end = it.Start + it.Text.Length; TextFace whole = null; bool sought = false;
            for (int i = it.Start; i < end; )
            {
                char c = text[i]; int cp = c, len = 1;
                if (char.IsHighSurrogate(c) && i + 1 < end && char.IsLowSurrogate(text[i + 1])) { cp = char.ConvertToUtf32(c, text[i + 1]); len = 2; }
                if (Chars.IsInvisible(cp))
                {
                    for (int k = i; k < i + len; k++) { flag[k] = NoGlyph | Drop; face[k] = st.AsciiFace; }
                    i += len; continue;
                }
                bool cs = st.ForceComplex || Chars.UsesComplexFont(cp);
                if (Chars.IsComplex(cp) || Chars.IsMark(cp))
                {
                    int j = i + len;
                    while (j < end && (Chars.IsComplex(Cp(j)) || Chars.IsMark(Cp(j)) || text[j] == '\u200C' || text[j] == '\u200D' || char.IsLowSurrogate(text[j]))) j++;
                    Shaped(i, j, st, st.ForceComplex || st.Rtl || cs); i = j; continue;
                }
                int next = i + len;
                if (next < end && Chars.IsMark(text[next]))
                {
                    int j = next; while (j < end && Chars.IsMark(text[j])) j++;
                    string one = null;
                    try { one = text.Substring(i, j - i).Normalize(NormalizationForm.FormC); } catch (ArgumentException) { }
                    if (one != null && one.Length == 1 && Pick(st, one[0], cs).Glyph(one[0]) != 0) { cp = one[0]; next = j; }
                    else { Shaped(i, j, st, cs); i = j; continue; }
                }
                byte f = cs && (st.ForceComplex || st.Rtl || Chars.UsesComplexFont(cp)) ? Cs : (byte)0;
                int shown = cp;
                if (cp == 0x2011) shown = '-';
                else if (cp == 0xA0 || cp == 0x202F) shown = ' ';
                else if ((st.Caps || st.SmallCaps) && cp < 0x10000)
                {
                    char up = char.ToUpper((char)cp, CultureInfo.InvariantCulture);
                    if (up != cp) { shown = up; if (st.SmallCaps && !st.Caps) f |= Small; }
                }
                TextFace tf = Pick(st, cp, cs); int g = tf.Glyph(shown);
                // A font that only stands in for a missing one gives way to one that has all characters of the text.
                if (g != 0 && tf.StandIn && (Chars.IsIdeographic(cp) || Chars.IsHangul(cp))) { if (!sought) { sought = true; whole = TextFace.ForText(text, tf); } if (whole != null && whole.Glyph(shown) != 0) { tf = whole; g = tf.Glyph(shown); } }
                if (g == 0 && shown == 0x2011) g = tf.Glyph('-');
                bool emoji = cp >= 0x1F000 && cp < 0x1FB00 || next < end && text[next] == '\uFE0F' && cp > 0x2000;
                if ((g == 0 || emoji && !tf.Font.HasColorGlyphs) && cp != ' ')
                {
                    TextFace other = null;
                    if (!emoji && (Chars.IsIdeographic(cp) || Chars.IsHangul(cp))) { if (!sought) { sought = true; whole = TextFace.ForText(text, tf); } if (whole != null && whole.Glyph(shown) != 0) other = whole; }
                    if (other == null) other = TextFace.ForChar(shown, tf, emoji ? "Segoe UI Emoji" : st.EastAsia);
                    if (other != null) { tf = other; g = tf.Glyph(shown); }
                }
                if (Vertical && g != 0 && (Chars.IsIdeographic(cp) || Chars.IsHangul(cp))) g = VerticalForms.Of(tf.Font, g);
                face[i] = tf; gid[i] = (ushort)g; flag[i] = f;
                double size = SizeAt(i), a = tf.Advance(g);
                if (cp == 0x202F) a = 0.2; else if (g == 0 && Chars.IsBreakingSpace(c)) a = SpaceWidth(c);
                adv[i] = a * size * st.ScaleX + st.Spacing;
                if (Chars.IsBreakingSpace(c)) flag[i] |= Space;
                if (Chars.IsIdeographic(cp) || Chars.IsHangul(cp)) flag[i] |= Wide;
                for (int k = i + 1; k < next; k++) { face[k] = tf; flag[k] = NoGlyph; }
                i = next;
            }
        }

        static double SpaceWidth(char c)
        {
            switch (c) { case '\u2000': case '\u2002': return 0.5; case '\u2001': case '\u2003': case '\u3000': return 1; case '\u2004': return 0.333; case '\u2005': case '\u205F': return 0.25; case '\u2006': return 0.167; case '\u2009': return 0.2; case '\u200A': return 0.1; }
            return 0.25;
        }

        int Cp(int i) { return char.IsHighSurrogate(text[i]) && i + 1 < n && char.IsLowSurrogate(text[i + 1]) ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i]; }

        static TextFace Pick(RunStyle st, int cp, bool cs)
        {
            if (cs) return st.ComplexFace;
            if (Chars.UsesEastAsianFont(cp, st.HintEastAsia)) return st.EastAsiaFace;
            if (cp >= 0xF000 && cp <= 0xF0FF && st.Symbol != null) return st.SymbolFace;
            return cp < 0x80 ? st.AsciiFace : st.HAnsiFace;
        }

        struct ShapeKey { public string S, F; public double Size; public Brush B; public bool Bold, Italic; }
        sealed class ShapeResult { public Drawing D; public double Width; }
        [ThreadStatic] static Dictionary<ShapeKey, ShapeResult> shapeCache;

        /// <summary>Has Windows shape a piece of text whose letters influence each other.</summary>
        void Shaped(int from, int to, RunStyle st, bool cs)
        {
            if (chunk == null) chunk = new Chunk[n];
            string s = text.Substring(from, to - from);
            var cuts = new List<int> { 0 };
            if (Chars.NeedsDictionary(Cp(from))) cuts.AddRange(Chars.WordStarts(s));
            cuts.Add(s.Length);
            for (int k = 0; k + 1 < cuts.Count; k++)
            {
                int a = from + cuts[k], b = from + cuts[k + 1]; if (b <= a) continue;
                int cp = Cp(a); TextFace tf = Pick(st, cp, cs);
                for (int i = a; i < b; i++) { flag[i] = (byte)(NoGlyph | (cs ? Cs : 0)); face[i] = tf; }
                if (tf.Glyph(cp) == 0) { TextFace o = TextFace.ForChar(cp, tf, st.EastAsia); if (o != null) { tf = o; for (int i = a; i < b; i++) face[i] = tf; } }
                double size = SizeAt(a);
                var key = new ShapeKey { S = text.Substring(a, b - a), F = tf.Face.Family, Size = size, B = st.Fill ?? Brushes.Transparent, Bold = tf.Face.Bold || tf.FakeBold, Italic = tf.Face.Italic || tf.FakeItalic };
                if (shapeCache == null || shapeCache.Count > 20000) shapeCache = new Dictionary<ShapeKey, ShapeResult>();
                ShapeResult r;
                if (!shapeCache.TryGetValue(key, out r))
                {
                    bool rtl = Bidi.IsRtl(cp);
                    var ft = new FormattedText(key.S, CultureInfo.InvariantCulture, rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, new Typeface(new FontFamily(key.F), key.Italic ? FontStyles.Italic : FontStyles.Normal, key.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                        Math.Max(0.5, Math.Min(30000, size)), key.B, null, TextFormattingMode.Ideal, 1);
                    var d = new DrawingGroup(); using (DrawingContext dc = d.Open()) dc.DrawText(ft, new Point(rtl ? ft.WidthIncludingTrailingWhitespace : 0, -ft.Baseline));
                    d.Freeze();
                    shapeCache[key] = r = new ShapeResult { D = d, Width = ft.WidthIncludingTrailingWhitespace };
                }
                var c = new Chunk { Start = a, End = b, D = r.D, Width = r.Width * st.ScaleX + st.Spacing };
                for (int i = a; i < b; i++) chunk[i] = c;
                adv[a] = c.Width;
            }
        }

        void Kerning()
        {
            for (int i = 0; i + 1 < n; i++)
            {
                if (gid[i] == 0 || (flag[i] & NoGlyph) != 0) continue;
                Inline it = Items[item[i]]; if (it.Kind != InlineKind.Text || it.Style.KernFrom < 0 || it.Style.Size < it.Style.KernFrom) continue;
                int j = i + 1;
                if (gid[j] == 0 || (flag[j] & NoGlyph) != 0 || face[i] != face[j] || item[i] != item[j] || ((flag[i] ^ flag[j]) & Small) != 0) continue;
                double k = face[i].Font.Kern(gid[i], gid[j]);
                if (k != 0) adv[i] += k * SizeAt(i) * it.Style.ScaleX;
            }
        }

        /// <summary>A little air between East Asian and other text.</summary>
        void AutoSpacing()
        {
            if (!AutoSpaceLatin && !AutoSpaceDigits) return;
            for (int i = 0; i + 1 < n; i++)
            {
                if (((flag[i] ^ flag[i + 1]) & Wide) == 0) continue;
                int w = (flag[i] & Wide) != 0 ? i : i + 1, o = w == i ? i + 1 : i; char a = text[w], b = text[o];
                if (a < 0x3040 && a != 0x3005 || a >= 0xFF00 || Chars.IsHangul(a)) continue;
                bool digit = b >= '0' && b <= '9', letter = char.IsLetter(b) && b < 0x530;
                if (digit && AutoSpaceDigits || letter && AutoSpaceLatin) adv[i] += SizeAt(w) * 0.25;
            }
        }

        void FitText()
        {
            for (int k = 0; k < Items.Count; k++)
            {
                RunStyle st = Items[k].Style; if (Items[k].Kind != InlineKind.Text || st == null || st.FitWidth <= 0) continue;
                int e = k; while (e + 1 < Items.Count && Items[e + 1].Kind == InlineKind.Text && Items[e + 1].Style.FitWidth == st.FitWidth && Items[e + 1].Style.FitId == st.FitId) e++;
                int a = Items[k].Start, b = Items[e].Start + Items[e].Length, count = 0; double w = 0;
                for (int i = a; i < b; i++) { w += adv[i]; if ((flag[i] & NoGlyph) == 0) count++; }
                if (count > 0) { double extra = (st.FitWidth - w) / count; for (int i = a; i < b; i++) if ((flag[i] & NoGlyph) == 0) adv[i] += extra; }
                k = e;
            }
        }

        // ------------------------------------------------------------------ where lines may be broken

        void FindBreaks()
        {
            for (int i = 0; i < n; i++)
            {
                if (i + 1 >= n) { flag[i] |= Break; break; }
                if (MayBreak(i)) flag[i] |= Break;
            }
        }

        bool MayBreak(int i)
        {
            char a = text[i], b = text[i + 1];
            if (char.IsLowSurrogate(b)) return false;
            if (a == '\n' || a == '\f' || a == '\v') return true;
            if ((flag[i] & Space) != 0) return (flag[i + 1] & Space) == 0;
            if ((flag[i + 1] & Space) != 0 || b == '\n' || b == '\f' || b == '\v') return false;
            if (a == '\u200B') return true;
            if (b == '\u200B' || a == '\u00A0' || b == '\u00A0' || a == '\u2060' || b == '\u2060' || a == '\u202F' || b == '\u202F' || a == '\uFEFF' || b == '\uFEFF' || a == '\u2011' || b == '\u2011' || a == '\u2007' || b == '\u2007') return false;
            if (a == '\t' || b == '\t') return true;
            if (b == '\u00AD') return false;
            if (a == '\u00AD') return true;
            if (Chars.IsMark(b) || Chars.IsInvisible(b)) return false;
            if (a == '\uFFFC') return !Chars.NoLineStart(b);
            if (b == '\uFFFC') return !Chars.NoLineEnd(a);
            if (chunk != null && chunk[i] != null && chunk[i] == chunk[i + 1]) return false;
            if (chunk != null && chunk[i] != null && chunk[i + 1] != null) return Chars.NeedsDictionary(a);
            if (a == '-' || a == '\u2010' || a == '\u2013' || a == '\u2014')
            {
                if (i == 0 || (flag[i - 1] & Space) != 0 || text[i - 1] == '\t' || text[i - 1] == '\n') return a == '\u2014';
                return b != '-' && b != a && !Chars.NoLineStart(b);
            }
            int ca = char.IsLowSurrogate(a) && i > 0 ? Cp(i - 1) : a, cb = Cp(i + 1);
            bool ia = Chars.IsIdeographic(ca), ib = Chars.IsIdeographic(cb);
            if (HangulBreaks) { ia |= Chars.IsHangul(ca); ib |= Chars.IsHangul(cb); }
            else if (Chars.IsHangul(ca) && Chars.IsHangul(cb)) return false;
            if (!ia && !ib) return false;
            if (!Kinsoku) return true;
            return !Chars.NoLineStart(b) && !Chars.NoLineEnd(a);
        }

        // ------------------------------------------------------------------ filling a line

        double HyphenWidth(int i) { TextFace f = face[i]; return f.Advance(f.Glyph('-')) * SizeAt(i); }

        /// <summary>
        /// Takes as much text as fits between x and limit, both measured from the paragraph's origin.
        /// Returns null when not even one word fits and <paramref name="force"/> is false.
        /// </summary>
        public TextLine Fill(int start, double x, double limit, bool force)
        {
            var l = new TextLine { Start = start, X = x, Limit = limit };
            if (AutoDecimal && start == 0) l.X = x = DecimalStart(x);
            double shown = x, goodX = x, slack = 0; int i = start, shownEnd = start, good = -1, goodVisible = start; bool hung = false;
            while (i < n)
            {
                char c = text[i];
                if (c == '\n' || c == '\f' || c == '\v')
                {
                    l.Break = c == '\n' ? InlineKind.LineBreak : c == '\f' ? InlineKind.PageBreak : InlineKind.ColumnBreak;
                    l.End = i + 1; l.Visible = i; l.Width = shown - l.X;
                    return Finish(l);
                }
                if (c == '\t')
                {
                    bool wrap; double t = TabAdvance(i, x, limit, out wrap);
                    if (wrap && i > start) { good = i; goodX = shown; goodVisible = shownEnd; break; }
                    adv[i] = t; x += t; shown = x; i++; shownEnd = i;
                    good = i; goodX = shown; goodVisible = shownEnd; slack = 0;
                    continue;
                }
                Chunk ch = chunk == null ? null : chunk[i]; int next = ch != null ? Math.Max(i + 1, ch.End) : i + 1; double w = adv[i];
                if ((flag[i] & Space) != 0)
                {
                    x += w; i = next; slack += w * Squeeze;
                    good = i; goodX = shown; goodVisible = shownEnd;
                    continue;
                }
                if (x + w > limit + slack + 0.02 && w > 0)
                {
                    if (!hung && HangPunctuation && Chars.MayHang(c) && (c > 0x3000 || i > start && (flag[i - 1] & Wide) != 0)) hung = true;
                    else
                    {
                        if (good > start) break;
                        if (!force) return null;
                        good = i > start ? i : next; goodX = i > start ? shown : x + w; goodVisible = good;
                        while (good < n && (flag[good] & NoGlyph) != 0 && (chunk == null || chunk[good] == null)) goodVisible = ++good;
                        break;
                    }
                }
                x += w; shown = x; shownEnd = next;
                if ((flag[next - 1] & Break) != 0 && (text[next - 1] != '\u00AD' || x + HyphenWidth(next - 1) <= limit + slack + 0.02)) { good = next; goodX = shown; goodVisible = shownEnd; }
                i = next;
            }
            if (i >= n && !(good >= 0 && good < i && i < n)) { l.End = n; l.Visible = shownEnd; l.Width = shown - l.X; l.Last = true; return Finish(l); }
            l.End = good; l.Visible = goodVisible; l.Width = goodX - l.X;
            if (good > start && text[good - 1] == '\u00AD') { l.Hyphen = true; l.Width += HyphenWidth(good - 1); }
            return Finish(l);
        }

        /// <summary>Natural width of the whole text without automatic line breaks, and of its widest unbreakable piece.</summary>
        public void Extent(double first, out double longest, out double widestWord)
        {
            longest = 0; widestWord = 0; double x = first, word = 0; int k = 0;
            while (k < n)
            {
                TextLine l = Fill(k, k == 0 ? first : Left, 1e9, true);
                longest = Math.Max(longest, l.X + l.Width); k = Math.Max(k + 1, l.End);
            }
            for (int i = 0; i < n; i++)
            {
                if ((flag[i] & Space) != 0 || text[i] == '\t' || text[i] < 32) { word = 0; continue; }
                word += adv[i]; widestWord = Math.Max(widestWord, word);
                if ((flag[i] & Break) != 0) word = 0;
            }
            widestWord += Math.Max(0, Left);
            if (x < 0) longest = Math.Max(longest, 0);
        }

        double DecimalStart(double x)
        {
            TabStop t = null; foreach (TabStop s in Tabs) if (s.Align == TabAlign.Decimal) { t = s; break; } else if (s.Align != TabAlign.Bar) return x;
            if (t == null || text.IndexOf('\t') >= 0) return x;
            double w = 0, dec = -1;
            for (int i = 0; i < n && text[i] != '\n'; i++) { if (dec < 0 && IsDecimalPoint(i)) dec = w; w += adv[i]; }
            return Math.Max(x, t.Pos - (dec >= 0 ? dec : w));
        }

        bool IsDecimalPoint(int i)
        {
            char c = text[i];
            if (c != '.' && c != ',') return false;
            // In "1,234.50" the comma only groups digits.
            if (c == ',' && text.IndexOf('.', i) > i) return false;
            return i + 1 < n && char.IsDigit(text[i + 1]) || i > 0 && char.IsDigit(text[i - 1]);
        }

        char leaderAt;

        double TabAdvance(int i, double x, double limit, out bool wrap)
        {
            wrap = false; Inline it = Items[item[i]]; double pos; TabAlign al = TabAlign.Left; leaderAt = '\0';
            if (it.Tag == BulletGap) return Math.Max(0, Left - x);
            if (it.Stop != null && it.Stop.Absolute)
            {
                al = it.Stop.Align; leaderAt = it.Stop.Leader;
                pos = al == TabAlign.Left ? 0 : al == TabAlign.Center ? RightEdge / 2 : RightEdge;
            }
            else
            {
                TabStop best = null;
                foreach (TabStop t in Tabs) if (t.Align != TabAlign.Clear && t.Align != TabAlign.Bar && t.Pos > x + 0.02 && (best == null || t.Pos < best.Pos)) best = t;
                if (HangingTab && Left > x + 0.02 && (best == null || Left < best.Pos - 0.02)) pos = Left;
                else if (best != null) { pos = best.Pos; al = best.Align; leaderAt = best.Leader; }
                else { double d = DefaultTab > 1 ? DefaultTab : 48; pos = (Math.Floor((x + 0.02) / d) + 1) * d; }
            }
            if (al == TabAlign.Left)
            {
                if (pos > limit + 0.05) { wrap = true; return Math.Max(0, limit - x); }
                return Math.Max(0, pos - x);
            }
            if (pos > limit) pos = limit;
            double w = 0, solid = 0, dec = -1;
            for (int j = i + 1; j < n && text[j] != '\t' && text[j] >= 32; j++)
            {
                if (al == TabAlign.Decimal && dec < 0 && IsDecimalPoint(j)) dec = w;
                w += adv[j]; if ((flag[j] & Space) == 0) solid = w;
            }
            double at = al == TabAlign.Right ? pos - solid : al == TabAlign.Center ? pos - solid / 2 : pos - (dec >= 0 ? dec : solid);
            if (at + solid > limit) at = limit - solid;
            return Math.Max(0, at - x);
        }

        char LeaderOf(int i, double x, double limit) { bool w; TabAdvance(i, x, limit, out w); return leaderAt; }

        // ------------------------------------------------------------------ measuring a line

        TextLine Finish(TextLine l)
        {
            double up = 0; int lastItem = -1; TextFace lastFace = null; byte lastFlag = 0; bool any = false;
            for (int i = l.Start; i < l.End; i++)
            {
                if (item[i] == lastItem && face[i] == lastFace && ((flag[i] ^ lastFlag) & (Cs | Small)) == 0) continue;
                lastItem = item[i]; lastFace = face[i]; lastFlag = flag[i];
                Inline it = Items[lastItem];
                if (it.Kind == InlineKind.Object)
                {
                    double r = it.Style == null ? 0 : it.Style.Raise;
                    l.Ascent = Math.Max(l.Ascent, it.Object.Ascent + r); l.Descent = Math.Max(l.Descent, it.Object.Descent - r); up = Math.Max(up, it.Object.Ascent + r);
                    l.HasObject = true; continue;
                }
                if (text[i] < 32 && text[i] != '\t' && l.End - l.Start > 1) continue;
                any = true;
                Metrics(l, it.Style ?? Mark, face[i], (flag[i] & Cs) != 0, ref up);
            }
            l.Empty = l.End == l.Start;
            if (l.Empty || l.Last && MarkCounts || !any && !l.HasObject || l.HasObject && !any && l.Last) Metrics(l, Mark, Mark.AsciiFace, false, ref up);
            l.Leading = Math.Max(0, up - l.Ascent);
            return l;
        }

        void Metrics(TextLine l, RunStyle st, TextFace f, bool cs, ref double up)
        {
            double s = cs && st.SizeCs > 0 ? st.SizeCs : st.Size, a = f.Ascent * s, d = f.Descent * s, g = f.Leading * s;
            if (MinLineFactor > 0) { double more = MinLineFactor * s - a - d - g; if (more > 0) a += more; }
            l.Ascent = Math.Max(l.Ascent, a + st.Raise); l.Descent = Math.Max(l.Descent, d - st.Raise); up = Math.Max(up, a + g + st.Raise); l.TextHeight = Math.Max(l.TextHeight, a + d + g);
        }

        // ------------------------------------------------------------------ drawing a line

        struct Part { public int Start, End; public double Width; public byte Level; }

        static bool SameLook(byte a, byte b) { return ((a ^ b) & (Small | Cs)) == 0; }

        /// <summary>
        /// Adds a line to the page. The origin of the coordinates is the paragraph's left edge, for
        /// right-to-left paragraphs text starts at <paramref name="mirror"/> and runs to the left.
        /// </summary>
        public void Place(TextLine l, TextAlign align, double mirror, double baseline, Group back, Group front)
        {
            // Spaces that hang over the end of a full line are neither shown nor stretched.
            bool full = l.Break == InlineKind.Text && !l.Last;
            int end = l.End; if (end > l.Start && (text[end - 1] == '\n' || text[end - 1] == '\f' || text[end - 1] == '\v')) end--;
            double free = l.Limit - l.X - l.Width, shift = 0, extra = 0; bool every = false; int from = l.Start;
            for (int i = l.Start; i < l.Visible; i++) if (text[i] == '\t') from = i + 1;
            if (align == TextAlign.Center) shift = free / 2;
            else if (align == TextAlign.End) shift = free;
            else if (free > 0.01 && (align == TextAlign.Distribute || align == TextAlign.Justify && !l.Last && l.Break != InlineKind.PageBreak && l.Break != InlineKind.ColumnBreak))
            {
                int gaps = 0; every = align == TextAlign.Distribute;
                for (int i = from; i + 1 < l.Visible; i++) if (IsGap(i, every)) gaps++;
                if (gaps > 0) extra = free / gaps; else if (align == TextAlign.Distribute) shift = free / 2;
            }
            else if (free < -0.01 && Squeeze > 0 && (align == TextAlign.Justify || align == TextAlign.Distribute))
            {
                int gaps = 0; for (int i = from; i + 1 < l.Visible; i++) if (IsGap(i, false)) gaps++; if (gaps > 0) extra = free / gaps;
            }
            if (free < 0 && align != TextAlign.Start && align != TextAlign.Justify) shift = align == TextAlign.Center ? free / 2 : free;

            var parts = new List<Part>();
            for (int i = l.Start; i < end; )
            {
                byte lv = level == null ? (byte)0 : i >= l.Visible || text[i] == '\t' ? (byte)(Rtl ? 1 : 0) : level[i];
                Chunk ch = chunk == null ? null : chunk[i]; Inline it = Items[item[i]]; int j = i + 1; double w = 0;
                if (ch != null && ch.Start == i) { j = Math.Min(end, ch.End); w = ch.Width; if (extra != 0 && j - 1 >= from && j < l.Visible && IsGap(j - 1, every)) w += extra; }
                else if (it.Kind != InlineKind.Text) { w = adv[i]; if (extra != 0 && i >= from && i + 1 < l.Visible && IsGap(i, every)) w += extra; }
                else
                {
                    bool visible = i < l.Visible, up = Vertical && (flag[i] & Wide) != 0;
                    for (j = i; j < end; j++)
                    {
                        if (j > i && (item[j] != item[i] || (flag[j] & NoGlyph) == 0 && (face[j] != face[i] || !SameLook(flag[j], flag[i])) || chunk != null && chunk[j] != null || j < l.Visible != visible || level != null && visible && level[j] != lv || Vertical && (flag[j] & Wide) != 0 != up && (flag[j] & NoGlyph) == 0)) break;
                        w += adv[j]; if (extra != 0 && j >= from && j + 1 < l.Visible && IsGap(j, every)) w += extra;
                    }
                }
                parts.Add(new Part { Start = i, End = j, Width = w, Level = lv });
                i = j;
            }

            int[] order = null;
            if (level != null) { var lv = new byte[parts.Count]; for (int i = 0; i < lv.Length; i++) lv[i] = parts[i].Level; order = Bidi.Order(lv); }
            double total = 0; foreach (Part p in parts) total += p.Width;
            double x = l.X + shift;
            if (Rtl) x = mirror - x - total;
            var at = new double[parts.Count];
            for (int v = 0; v < parts.Count; v++) { int k = order == null ? v : order[v]; at[k] = x; x += parts[k].Width; }

            var nodes = new List<Node>(); bool first = true;
            for (int k = 0; k < parts.Count; k++)
            {
                Part p = parts[k]; Inline it = Items[item[p.Start]]; RunStyle st = it.Style ?? Mark; double px = at[k], pw = p.Width;
                if (it.Kind == InlineKind.Object)
                {
                    var g = new Group(px, baseline - (it.Style == null ? 0 : it.Style.Raise)); g.Add(it.Object.Build());
                    if (st.Link != null) { g.Link = st.Link; g.Tip = st.Tip; g.LinkArea = new Rect(0, -it.Object.Ascent, it.Object.Width, it.Object.Ascent + it.Object.Descent); }
                    nodes.Add(g); Backing(back, st, px, pw, baseline, l); continue;
                }
                bool hanging = p.Start >= l.Visible && full;
                double size = SizeAt(p.Start), y = baseline - RaiseOf(st); TextFace f = face[p.Start];
                if (!hanging) Backing(back, st, px, pw, baseline, l);
                GlyphNode node;
                if (it.Kind == InlineKind.Tab)
                {
                    node = new GlyphNode { Face = f, Size = size, X = px, Y = y, Gids = new ushort[0], Advances = new double[0], Text = "\t", Carets = (p.Level & 1) != 0 ? new[] { pw, 0 } : new[] { 0, pw } };
                    char lead = LeaderOf(p.Start, Rtl ? mirror - px - pw : px - shift, l.Limit);
                    if (lead != '\0') Leader(nodes, f, size, st, px, pw, y, lead);
                }
                else node = MakeText(p, it, st, f, size, px, y, extra, from, l, every);
                node.Ascent = f.Ascent * size; node.Descent = f.Descent * size;
                if (first) { node.NewLine = l.Start == 0 || text[l.Start - 1] < 32 && text[l.Start - 1] != '\t'; first = false; }
                node.Link = st.Link; node.Tip = st.Tip; node.Fill = st.Fill; node.Outline = st.Outline;
                if (st.Shadow || st.Emboss || st.Imprint) nodes.Add(ShadowOf(node, st));
                nodes.Add(node);
                if (hanging) continue;
                if (st.Underline != null && (st.Underline != "words" || it.Kind == InlineKind.Text)) Lines.Underline(nodes, st.Underline, st.UnderlineFill ?? st.Fill, px, pw, y, f, size, st.Underline == "words" ? node : null);
                if (st.Strike || st.DoubleStrike) Lines.Strike(nodes, st.DoubleStrike, st.Fill, px, pw, y, f, size);
                if (st.Emphasis != null && it.Kind == InlineKind.Text) Emphasis(nodes, node, st, size, baseline);
            }
            if (l.Hyphen && parts.Count > 0)
            {
                Part p = parts[parts.Count - 1]; TextFace f = face[p.Start]; double size = SizeAt(p.Start); int g = f.Glyph('-'); double w = f.Advance(g) * size; RunStyle st = Items[item[p.Start]].Style ?? Mark;
                double hx = (p.Level & 1) != 0 ? at[parts.Count - 1] - w : at[parts.Count - 1] + p.Width;
                nodes.Add(new GlyphNode { Face = f, Size = size, X = hx, Y = baseline - RaiseOf(st), Gids = new[] { (ushort)g }, Advances = new[] { w }, Fill = st.Fill });
            }
            Borders(parts, at, l, baseline, nodes);
            foreach (Node q in nodes) front.Add(q);
        }

        bool IsGap(int i, bool every)
        {
            if (text[i] == '\t') return false;
            if (every) return (flag[i + 1] & NoGlyph) == 0 && (chunk == null || chunk[i] == null || chunk[i] != chunk[i + 1]);
            if ((flag[i] & Space) != 0 || text[i] == '\u00A0') return true;
            if ((flag[i] & Wide) != 0 && (flag[i + 1] & NoGlyph) == 0 || (flag[i + 1] & Wide) != 0 && (flag[i] & Wide) != 0) return !Chars.IsHangul(text[i]) || HangulBreaks;
            return chunk != null && chunk[i] != null && chunk[i + 1] != null && chunk[i] != chunk[i + 1] && Chars.NeedsDictionary(text[i]);
        }

        GlyphNode MakeText(Part p, Inline it, RunStyle st, TextFace f, double size, double x, double y, double extra, int from, TextLine l, bool every)
        {
            var node = new GlyphNode { Face = f, Size = size, X = x, Y = y, ScaleX = st.ScaleX };
            bool rtl = (p.Level & 1) != 0; Chunk ch = chunk == null ? null : chunk[p.Start];
            if (ch != null)
            {
                node.Shaped = ch.D; node.Text = text.Substring(p.Start, p.End - p.Start);
                int letters = 0; foreach (char c in node.Text) if (!Chars.IsMark(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) letters++;
                var r = new double[node.Text.Length + 1]; double step = ch.Width / Math.Max(1, letters), v = 0;
                for (int i = 0; i < node.Text.Length; i++) { r[i] = v; char c = node.Text[i]; if (!Chars.IsMark(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) v += step; }
                r[node.Text.Length] = ch.Width;
                if (rtl) for (int i = 0; i < r.Length; i++) r[i] = ch.Width - r[i];
                node.Carets = r;
                return node;
            }
            int count = p.End - p.Start, k = 0; var g = new ushort[count]; var a = new double[count]; var sb = new StringBuilder(count); var carets = new List<double>(count + 1); double pos = 0;
            for (int i = p.Start; i < p.End; i++)
            {
                double w = adv[i]; if (extra != 0 && i >= from && i + 1 < l.Visible && IsGap(i, every)) w += extra;
                if ((flag[i] & Drop) == 0)
                {
                    carets.Add(pos); char c = text[i];
                    if (f.IsSymbol && (c >= '\uF000' && c <= '\uF0FF' || c > 32 && c < 256)) { int u = Dingbats.ToUnicode(f.Face.Family, c & 0xFF); if (u > 0 && u < 0x10000) c = (char)u; }
                    sb.Append(c);
                }
                if ((flag[i] & NoGlyph) == 0)
                {
                    int gl = gid[i];
                    if (rtl) { char m = Bidi.Mirror(text[i]); if (m != text[i]) { int mg = f.Glyph(m); if (mg != 0) gl = mg; } }
                    g[k] = (ushort)gl; a[k] = w / st.ScaleX; k++;
                }
                pos += w;
            }
            carets.Add(pos);
            if (k < count) { Array.Resize(ref g, k); Array.Resize(ref a, k); }
            if (rtl) { Array.Reverse(g); Array.Reverse(a); for (int i = 0; i < carets.Count; i++) carets[i] = pos - carets[i]; }
            node.Gids = g; node.Advances = a; node.Text = sb.ToString(); node.Carets = carets.ToArray();
            node.Upright = Vertical && (flag[p.Start] & Wide) != 0;
            return node;
        }

        static void Backing(Group back, RunStyle st, double x, double w, double baseline, TextLine l)
        {
            Brush b = st.Highlight ?? st.Shade;
            if (b != null && w > 0) back.Add(new RectNode(x, baseline - l.Ascent, w, l.Ascent + l.Descent, b, true));
        }

        static Node ShadowOf(GlyphNode t, RunStyle st)
        {
            double d = Math.Max(0.6, t.Size * 0.04); var s = new Group(st.Imprint ? -d : d, st.Imprint ? -d : d) { HasText = false };
            s.Add(new GlyphNode { Face = t.Face, Size = t.Size, X = t.X, Y = t.Y, ScaleX = t.ScaleX, Gids = t.Gids, Advances = t.Advances, Shaped = t.Shaped, Fill = Paints.Solid(st.Shadow ? Color.FromRgb(0xC0, 0xC0, 0xC0) : Color.FromRgb(0x80, 0x80, 0x80)) });
            return s;
        }

        static void Leader(List<Node> nodes, TextFace f, double size, RunStyle st, double x, double w, double y, char lead)
        {
            int g = f.Glyph(lead); if (g == 0) { lead = '.'; g = f.Glyph('.'); }
            double a = f.Advance(g) * size; if (g == 0 || a < 0.5) return;
            // The dots of all lines share one grid, so they stand exactly below each other.
            double p = Math.Ceiling(x / a + 0.2) * a; int k = (int)Math.Floor((x + w - p) / a + 0.01);
            if (k < 1 || k > 5000) return;
            var gs = new ushort[k]; var ads = new double[k]; for (int i = 0; i < k; i++) { gs[i] = (ushort)g; ads[i] = a; }
            nodes.Add(new GlyphNode { Face = f, Size = size, X = p, Y = y, Gids = gs, Advances = ads, Fill = st.Fill });
        }

        static void Emphasis(List<Node> nodes, GlyphNode t, RunStyle st, double size, double baseline)
        {
            char c = st.Emphasis == "comma" ? '\u3001' : st.Emphasis == "circle" ? '\u25CB' : '\u2022'; bool under = st.Emphasis == "underDot";
            TextFace f = st.HAnsiFace; int g = f.Glyph(c); if (g == 0) { f = TextFace.ForChar(c, f, null); if (f == null) return; g = f.Glyph(c); }
            double s = size * 0.4, w = f.Advance(g) * s;
            for (int i = 0; i + 1 < t.Carets.Length; i++)
            {
                if (t.Text[i] == ' ' || t.Text[i] == '\u3000') continue;
                double mid = t.X + (t.Carets[i] + t.Carets[i + 1]) / 2;
                nodes.Add(new GlyphNode { Face = f, Size = s, X = mid - w / 2, Y = under ? baseline + size * 0.35 : baseline - size * 0.82, Gids = new[] { (ushort)g }, Advances = new[] { w }, Fill = st.Fill });
            }
        }

        void Borders(List<Part> parts, double[] at, TextLine l, double baseline, List<Node> nodes)
        {
            for (int k = 0; k < parts.Count; k++)
            {
                RunStyle st = Items[item[parts[k].Start]].Style; if (st == null || st.Border == null) continue;
                double x0 = at[k], x1 = at[k] + parts[k].Width; int e = k;
                while (e + 1 < parts.Count && Items[item[parts[e + 1].Start]].Style != null && Items[item[parts[e + 1].Start]].Style.Border == st.Border && (parts[e + 1].Start < l.Visible || l.Last)) { e++; x0 = Math.Min(x0, at[e]); x1 = Math.Max(x1, at[e] + parts[e].Width); }
                nodes.Add(new ShapeNode(Frozen(new RectangleGeometry(new Rect(x0, baseline - l.Ascent - st.BorderSpace, Math.Max(0, x1 - x0), l.Ascent + l.Descent + 2 * st.BorderSpace))), null, st.Border));
                k = e;
            }
        }

        static Geometry Frozen(Geometry g) { g.Freeze(); return g; }
    }

    /// <summary>Lines below and through text.</summary>
    static class Lines
    {
        public static void Underline(List<Node> nodes, string style, Brush b, double x, double w, double y, TextFace f, double size, GlyphNode words)
        {
            if (b == null || w <= 0) return;
            double t = Math.Max(0.5, f.UnderlineSize * size), p = y + f.UnderlinePos * size; string s = style.ToLowerInvariant();
            if (words != null)
            {
                int i = 0; string tx = words.Text;
                while (i < tx.Length)
                {
                    while (i < tx.Length && tx[i] == ' ') i++;
                    int j = i; while (j < tx.Length && tx[j] != ' ') j++;
                    if (j > i) { double a = Math.Min(words.Carets[i], words.Carets[j]), c = Math.Max(words.Carets[i], words.Carets[j]); nodes.Add(new RectNode(x + a, p - t / 2, c - a, t, b, true)); }
                    i = j;
                }
                return;
            }
            bool heavy = s.Contains("heavy") || s == "thick"; if (heavy) t *= 2;
            if (s.StartsWith("wav", StringComparison.Ordinal))
            {
                bool dbl = s.Contains("double") || s.Contains("dbl"); double step = Math.Max(2, size * 0.14), amp = step * 0.45; if (dbl) amp *= 0.7;
                for (int k = 0; k < (dbl ? 2 : 1); k++)
                {
                    var g = new StreamGeometry(); double q = p + k * (amp * 2 + t);
                    using (StreamGeometryContext c = g.Open())
                    {
                        double u = Math.Floor(x / step) * step; bool up = ((long)Math.Round(u / step) & 1) == 0;
                        c.BeginFigure(new Point(u, q), false, false);
                        for (; u < x + w; u += step) { c.QuadraticBezierTo(new Point(u + step / 2, q + (up ? -amp : amp) * 2), new Point(u + step, q), true, true); up = !up; }
                    }
                    g.Freeze(); var clip = new RectangleGeometry(new Rect(x, q - 4 * amp - t, w, 8 * amp + 2 * t)); clip.Freeze();
                    var gr = new Group { Clip = clip }; gr.Add(new ShapeNode(g, null, Paints.Line(b, t))); nodes.Add(gr);
                }
                return;
            }
            double[] d = null;
            if (s.StartsWith("dotdotdash", StringComparison.Ordinal) || s.StartsWith("dashdotdot", StringComparison.Ordinal)) d = new double[] { 4, 2, 1, 2, 1, 2 };
            else if (s.StartsWith("dotdash", StringComparison.Ordinal) || s.StartsWith("dashdot", StringComparison.Ordinal)) d = new double[] { 4, 2, 1, 2 };
            else if (s.StartsWith("dashlong", StringComparison.Ordinal)) d = new double[] { 8, 3 };
            else if (s.StartsWith("dash", StringComparison.Ordinal)) d = new double[] { 4, 2 };
            else if (s.StartsWith("dot", StringComparison.Ordinal)) d = new double[] { 1, 1 };
            if (d != null) { nodes.Add(new LineNode(x, p, x + w, p, DashFrom(b, t, d, x))); return; }
            if (s == "double" || s == "dbl") { double th = Math.Max(0.5, t * 0.8); nodes.Add(new RectNode(x, p - th, w, th, b, true)); nodes.Add(new RectNode(x, p + th * 0.9, w, th, b, true)); return; }
            nodes.Add(new RectNode(x, p - t / 2, w, t, b, true));
        }

        /// <summary>A dash pattern whose phase depends on the position, so that neighbouring pieces join seamlessly.</summary>
        static Pen DashFrom(Brush b, double t, double[] d, double x)
        {
            double sum = 0; foreach (double v in d) sum += v;
            var p = new Pen(b, t) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, DashCap = PenLineCap.Flat, DashStyle = new DashStyle(d, x / t % sum) };
            p.Freeze(); return p;
        }

        public static void Strike(List<Node> nodes, bool dbl, Brush b, double x, double w, double y, TextFace f, double size)
        {
            if (b == null || w <= 0) return;
            double t = Math.Max(0.5, f.StrikeSize * size), p = y - f.StrikePos * size;
            if (!dbl) { nodes.Add(new RectNode(x, p - t / 2, w, t, b, true)); return; }
            nodes.Add(new RectNode(x, p - t * 1.4, w, t * 0.8, b, true)); nodes.Add(new RectNode(x, p + t * 0.6, w, t * 0.8, b, true));
        }
    }
}
