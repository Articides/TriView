using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>A font for formulas together with its math table.</summary>
    sealed class MathFont
    {
        public readonly TextFace Face; public readonly MathTable T; readonly Dictionary<int, Rect> ink = new Dictionary<int, Rect>();
        MathFont(TextFace f) { Face = f; T = new MathTable(f.Font); }

        static readonly Dictionary<TextFace, MathFont> all = new Dictionary<TextFace, MathFont>();

        public static MathFont Of(string family)
        {
            lock (all)
            {
                TextFace f = TextFace.Get(string.IsNullOrEmpty(family) ? "Cambria Math" : family, false, false); MathFont m;
                if (!all.TryGetValue(f, out m)) { m = new MathFont(f); if (!m.T.Present && family != "Cambria Math") m = Of("Cambria Math"); all[f] = m; }
                return m;
            }
        }

        /// <summary>The black part of a glyph in em, y upwards.</summary>
        public static Rect Ink(TextFace f, int gid)
        {
            double x0, y0, x1, y1; PathData p = f.Font.Outline(gid); if (p == null) return Rect.Empty;
            return p.Transform(f.Font.GlyphMatrix(gid)).Bounds(out x0, out y0, out x1, out y1) ? new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0)) : Rect.Empty;
        }

        public Rect Ink(int gid) { lock (ink) { Rect r; if (!ink.TryGetValue(gid, out r)) ink[gid] = r = Ink(Face, gid); return r; } }
    }

    /// <summary>
    /// Sets formulas (Office Math) by the rules that mathematical typesetting has used since TeX,
    /// with the measures that the font provides.
    /// </summary>
    sealed class Formula
    {
        enum Kind : byte { Ord, Op, Bin, Rel, Open, Close, Punct, Inner }

        /// <summary>A finished part of a formula. Its origin is at the left end of its baseline.</summary>
        sealed class Box
        {
            public readonly Group G = new Group(); public double W, A, D, Slant, Attach = double.NaN; public bool Sign, NewLine, Mark; public Kind L, R; public int Char;
            public Box Put(Box b, double x, double y) { if (b == null) return this; b.G.M = Mat.Translate(x, y); G.Add(b.G); return this; }
        }

        readonly RunStyle bas; readonly Func<El, RunStyle, RunStyle> look; readonly double avail; readonly MathFont main;
        Formula(RunStyle st, double avail, Func<El, RunStyle, RunStyle> look) { bas = st; this.avail = avail; this.look = look; main = MathFont.Of("Cambria Math"); }

        /// <summary>
        /// The formula in pieces between which a line may be broken; null stands for a forced break.
        /// </summary>
        /// <param name="avail">Width of the column, for formulas with a number at its right edge.</param>
        /// <param name="look">Finds the format of a run (first argument) from the one around it.</param>
        public static List<InlineObject> Make(El m, RunStyle st, bool display, double avail, Func<El, RunStyle, RunStyle> look)
        {
            var f = new Formula(st, avail, look); int level = display ? 0 : 1; var r = new List<InlineObject>(); List<Box> row = f.Atoms(m.Kids, st, level, false); if (row.Count == 0) return r;
            Settle(row); var part = new List<Box>(); int deep = 0;
            for (int i = 0; i < row.Count; i++)
            {
                Box b = row[i]; if (b.NewLine) { if (part.Count > 0) r.Add(Finish(f.Join(part, st, level, null, true))); r.Add(null); part.Clear(); continue; }
                if (deep == 0 && part.Count > 0 && (b.L == Kind.Rel && row[i - 1].R != Kind.Rel || b.L == Kind.Bin)) { r.Add(Finish(f.Join(part, st, level, b, true))); part.Clear(); }
                part.Add(b); if (b.Sign && b.L == Kind.Open) deep++; else if (b.Sign && b.L == Kind.Close && deep > 0) deep--;
            }
            if (part.Count > 0) r.Add(Finish(f.Join(part, st, level, null, true))); return r;
        }

        static InlineObject Finish(Box b) { return new NodeObject(b.G, b.W, Math.Max(0, b.A), Math.Max(0, b.D)); }

        double Size(RunStyle s, int level) { return s.Size * (level <= 1 ? 1 : level == 2 ? main.T.Script : main.T.ScriptScript); }

        static bool On(El e, string name, bool fallback)
        {
            El k = e == null ? null : e.K(name); if (k == null) return fallback; string v = k.A("m:val"); return v == null || v == "1" || v == "on" || v == "true";
        }

        static string Val(El e, string name, string fallback) { El k = e == null ? null : e.K(name); return k == null ? fallback : k.A("m:val", fallback); }

        static int Sign(string s, int fallback) { return s == null ? fallback : s.Length == 0 ? 0 : s.Length > 1 && char.IsSurrogatePair(s, 0) ? char.ConvertToUtf32(s, 0) : s[0]; }

        /// <summary>Format of fraction bars, roots, brackets and the like.</summary>
        RunStyle Own(El pr, RunStyle st) { El c = pr == null ? null : pr.K("m:ctrlPr"); return c == null || look == null ? st : look(c, st); }

        // ------------------------------------------------------------------ rows and spacing

        // How much room two neighbours need: 1 thin, 2 thin, 3 medium, 4 thick; 2 to 4 not in small sizes.
        static readonly string[] room = { "01340002", "11040002", "33003003", "44004004", "00000000", "01340002", "22022222", "21342022" };

        /// <summary>Signs such as plus and minus only get room around them when something stands on both sides.</summary>
        static void Settle(List<Box> row)
        {
            for (int i = 0; i < row.Count; i++)
            {
                if (row[i].L != Kind.Bin) continue; bool two = i > 0 && i < row.Count - 1;
                if (two) { Kind a = row[i - 1].R, b = row[i + 1].L; two = a != Kind.Bin && a != Kind.Op && a != Kind.Rel && a != Kind.Open && a != Kind.Punct && b != Kind.Rel && b != Kind.Close && b != Kind.Punct && !row[i - 1].NewLine && !row[i + 1].NewLine; }
                if (!two) row[i].L = row[i].R = Kind.Ord;
            }
        }

        /// <param name="next">What follows on the right; only the gap in front of it is added.</param>
        Box Join(List<Box> row, RunStyle st, int level, Box next, bool settled = false)
        {
            var r = new Box(); double x = 0, em = Size(st, level); if (row.Count == 1 && next == null) { if (row[0].L == Kind.Bin) row[0].L = row[0].R = Kind.Ord; return row[0]; }
            if (next == null && level <= 1 && !settled) Settle(row);
            for (int i = 0; i < row.Count; i++)
            {
                Box b = row[i]; if (b.Mark) continue; r.Put(b, x, 0); x += b.W; r.A = Math.Max(r.A, b.A); r.D = Math.Max(r.D, b.D); Box n = i + 1 < row.Count ? row[i + 1] : next; if (n == null || n.Mark) continue;
                char g = room[(int)b.R][(int)n.L]; if (g == '1' || g > '1' && level <= 1) x += em * (g <= '2' ? 3 : g == '3' ? 4 : 5) / 18;
            }
            if (row.Count > 0) { r.L = row[0].L; r.R = row[row.Count - 1].R; r.Slant = row[row.Count - 1].Slant; if (r.L == Kind.Bin) r.L = Kind.Ord; if (r.R == Kind.Bin) r.R = Kind.Ord; }
            r.W = x; return r;
        }

        Box Row(El e, RunStyle st, int level, bool cramped) { return e == null ? new Box() : Join(Atoms(e.Kids, st, level, cramped), st, level, null); }

        List<Box> Atoms(List<El> kids, RunStyle st, int level, bool cramped)
        {
            var r = new List<Box>();
            foreach (El e in kids)
                switch (e.Name)
                {
                    case "m:r": Run(e, st, level, cramped, r); break;
                    case "m:f": r.Add(Fraction(e, st, level, cramped)); break;
                    case "m:rad": r.Add(Root(e, st, level)); break;
                    case "m:sSup": r.Add(Scripts(Row(e.K("m:e"), st, level, cramped), null, e.K("m:sup"), Own(e.K("m:sSupPr"), st), level, cramped)); break;
                    case "m:sSub": r.Add(Scripts(Row(e.K("m:e"), st, level, cramped), e.K("m:sub"), null, Own(e.K("m:sSubPr"), st), level, cramped)); break;
                    case "m:sSubSup": r.Add(Scripts(Row(e.K("m:e"), st, level, cramped), e.K("m:sub"), e.K("m:sup"), Own(e.K("m:sSubSupPr"), st), level, cramped)); break;
                    case "m:sPre": r.Add(Before(e, st, level, cramped)); break;
                    case "m:nary": r.Add(Big(e, st, level, cramped)); break;
                    case "m:d": r.Add(Fenced(e, st, level, cramped)); break;
                    case "m:func": { Box n = Row(e.K("m:fName"), st, level, cramped), a = Row(e.K("m:e"), st, level, cramped); n.L = n.R = Kind.Op; r.Add(Join(new List<Box> { n, a }, st, level, null)); break; }
                    case "m:limLow": r.Add(Limits(Row(e.K("m:e"), st, level, cramped), e.K("m:lim"), null, st, level, cramped)); break;
                    case "m:limUpp": r.Add(Limits(Row(e.K("m:e"), st, level, cramped), null, e.K("m:lim"), st, level, cramped)); break;
                    case "m:acc": r.Add(Accent(e, st, level)); break;
                    case "m:bar": r.Add(Bar(e, st, level, cramped)); break;
                    case "m:groupChr": r.Add(Brace(e, st, level, cramped)); break;
                    case "m:m": r.Add(Matrix(e, st, level)); break;
                    case "m:eqArr": r.Add(Array(e, st, level)); break;
                    case "m:borderBox": r.Add(Framed(e, st, level, cramped)); break;
                    case "m:phant": r.Add(Phantom(e, st, level, cramped)); break;
                    case "m:box": { Box b = Row(e.K("m:e"), st, level, cramped); if (On(e.K("m:boxPr"), "m:opEmu", false)) b.L = b.R = Kind.Rel; r.Add(b); break; }
                    case "m:oMath": case "w:ins": case "w:moveTo": case "w:hyperlink": case "w:smartTag": case "w:sdtContent": case "w:customXml": r.AddRange(Atoms(e.Kids, st, level, cramped)); break;
                    case "w:sdt": { El c = e.K("w:sdtContent"); if (c != null) r.AddRange(Atoms(c.Kids, st, level, cramped)); break; }
                }
            return r;
        }

        // ------------------------------------------------------------------ letters and signs

        void Run(El e, RunStyle st, int level, bool cramped, List<Box> to)
        {
            El pr = e.K("m:rPr"); RunStyle s = look == null ? st : look(e, st); if (pr != null && pr.K("m:brk") != null && to.Count > 0) to.Add(new Box { NewLine = true });
            bool plain = On(pr, "m:nor", false); string sty = Val(pr, "m:sty", "i"), scr = Val(pr, "m:scr", "roman");
            foreach (El t in e.Kids)
            {
                if (t.Name == "w:br") { to.Add(new Box { NewLine = true }); continue; }
                if (t.Name != "m:t" && t.Name != "w:t" || string.IsNullOrEmpty(t.Text)) continue;
                if (plain) { to.Add(Words(t.Text, s, level)); continue; }
                bool number = false;
                for (int i = 0; i < t.Text.Length; i++)
                {
                    int cp = t.Text[i]; string own = t.Text.Substring(i, 1); if (char.IsHighSurrogate(t.Text[i]) && i + 1 < t.Text.Length && char.IsLowSurrogate(t.Text[i + 1])) { cp = char.ConvertToUtf32(t.Text[i], t.Text[i + 1]); own = t.Text.Substring(i, 2); i++; }
                    if (cp == '&') { to.Add(new Box { Mark = true, Char = '&' }); continue; } if (cp == '\n' || cp == '\v') { to.Add(new Box { NewLine = true }); continue; }
                    double gap = Gap(cp); if (gap >= 0) { to.Add(new Box { W = gap * Size(s, level) }); continue; } if (Chars.IsInvisible(cp) || cp >= 0x2061 && cp <= 0x2064) continue;
                    Box b = Letter(cp, own, s, level, sty, scr); bool digit = cp >= '0' && cp <= '9';
                    // Points and commas inside of numbers belong to them.
                    if ((cp == ',' || cp == '.') && number && i + 1 < t.Text.Length && char.IsDigit(t.Text[i + 1])) { b.L = b.R = Kind.Ord; digit = true; }
                    number = digit; to.Add(b);
                }
            }
        }

        static double Gap(int cp)
        {
            switch (cp) { case ' ': case 0xA0: return 0.25; case 0x2002: return 0.5; case 0x2003: return 1; case 0x2004: return 6 / 18.0; case 0x2005: case 0x205F: return cp == 0x205F ? 4 / 18.0 : 5 / 18.0; case 0x2006: return 3 / 18.0; case 0x2009: return 3 / 18.0; case 0x200A: return 1 / 18.0; case 0x2007: return 0.55; case 0x2008: return 0.22; case 0x200B: return 0; case 0x202F: return 3 / 18.0; }
            return -1;
        }

        Box Words(string text, RunStyle s, int level)
        {
            RunStyle q = s.Clone(); q.Size = Size(s, level); if (q.SizeCs > 0) q.SizeCs = q.Size; var t = new TextPara(); t.Add(text, q); t.Prepare(); double w, least; t.Extent(0, out w, out least); TextLine l = t.Fill(0, 0, 1e6, true); var b = new Box { W = w, A = q.Size * 0.72, D = q.Size * 0.2 }; t.Place(l, TextAlign.Start, 0, 0, b.G, b.G); return b;
        }

        Box Letter(int cp, string own, RunStyle s, int level, string sty, string scr)
        {
            if (cp == '-') cp = 0x2212; else if (cp == '*') cp = 0x2217; else if (cp == '\'') cp = 0x2032; else if (cp == '`') cp = 0x2035;
            int look = Alphabet(cp, sty, scr); MathFont f = MathFont.Of(s.Ascii); int g = f.Face.Glyph(look); if (g == 0 && look != cp) g = f.Face.Glyph(cp); TextFace face = f.Face;
            if (g == 0) { TextFace other = TextFace.ForChar(cp, look != cp && sty != "p" ? TextFace.Get("Cambria", sty.IndexOf('b') >= 0, sty.IndexOf('i') >= 0) : f.Face, null); if (other != null && other.Glyph(cp) != 0) { face = other; g = other.Glyph(cp); } }
            Box b = Glyph(face, f, g, own, s, level); b.Char = cp; b.L = b.R = KindOf(cp); return b;
        }

        Box Glyph(TextFace face, MathFont f, int g, string own, RunStyle s, int level)
        {
            double z = Size(s, level), w = face.Advance(g) * z; Rect k = face == f.Face ? f.Ink(g) : MathFont.Ink(face, g); var b = new Box { W = w, Sign = true };
            if (!k.IsEmpty) { b.A = k.Bottom * z; b.D = -k.Top * z; } if (face == f.Face) { b.Slant = f.T.Italic(g) * z; double a = f.T.Accent(g); if (!double.IsNaN(a)) b.Attach = a * z; }
            b.G.Add(new GlyphNode { Face = face, Size = z, Gids = new[] { (ushort)g }, Advances = new[] { w }, Fill = s.Fill, Outline = s.Outline, Text = own, Carets = own == null ? null : Carets(own.Length, w), Ascent = z * 0.9, Descent = z * 0.25 });
            return b;
        }

        static double[] Carets(int n, double w) { var r = new double[n + 1]; for (int i = 1; i <= n; i++) r[i] = w * i / n; return r; }

        const string rel = "=<>:\u2260\u2261\u2262\u2263\u2264\u2265\u221D\u2223\u2225\u22A5\u2190\u2192\u2194\u21D0\u21D2\u21D4\u27F5\u27F6\u27F7\u27F8\u27F9\u27FA\u2254\u225C\u225D\u225F";
        const string bin = "+\u2212\u00B1\u2213\u00D7\u00F7\u00B7\u22C5\u2217\u2218\u2219\u2229\u222A\u2227\u2228\u2295\u2296\u2297\u2298\u2299\u2216\u22C6\u22C4\u2020\u2021\u2A2F\u2293\u2294\u22BB\u22BC\u22BD\u22C9\u22CA\u25B3";

        static Kind KindOf(int c)
        {
            if (c < 0x10000)
            {
                char q = (char)c; if (rel.IndexOf(q) >= 0) return Kind.Rel; if (bin.IndexOf(q) >= 0) return Kind.Bin; if ("([{\u2308\u230A\u27E8\u27E6\u27EA\u2329".IndexOf(q) >= 0) return Kind.Open; if (")]}!\u2309\u230B\u27E9\u27E7\u27EB\u232A".IndexOf(q) >= 0) return Kind.Close; if (",;".IndexOf(q) >= 0) return Kind.Punct;
            }
            if (c >= 0x2190 && c <= 0x21FF || c >= 0x2208 && c <= 0x220D || c >= 0x2234 && c <= 0x2237 || c >= 0x2239 && c <= 0x228B || c >= 0x228F && c <= 0x2292 || c >= 0x22A2 && c <= 0x22B8 || c >= 0x22C8 && c <= 0x22CD || c >= 0x22D0 && c <= 0x22FF || c >= 0x2900 && c <= 0x297F || c >= 0x2A66 && c <= 0x2AF0) return Kind.Rel;
            if (c >= 0x2A00 && c <= 0x2A20 || c >= 0x220F && c <= 0x2211 || c >= 0x222B && c <= 0x2233 || c >= 0x22C0 && c <= 0x22C3) return Kind.Op;
            return Kind.Ord;
        }

        /// <summary>The character that has the wanted style built in.</summary>
        static int Alphabet(int c, string sty, string scr)
        {
            bool b = sty == "b" || sty == "bi", i = sty == "i" || sty == "bi"; int up = c >= 'A' && c <= 'Z' ? c - 'A' : -1, low = c >= 'a' && c <= 'z' ? c - 'a' : -1, num = c >= '0' && c <= '9' ? c - '0' : -1;
            if (up >= 0 || low >= 0)
            {
                int n = up >= 0 ? up : low;
                switch (scr)
                {
                    case "script":
                        if (b) return (up >= 0 ? 0x1D4D0 : 0x1D4EA) + n;
                        switch (c) { case 'B': return 0x212C; case 'E': return 0x2130; case 'F': return 0x2131; case 'H': return 0x210B; case 'I': return 0x2110; case 'L': return 0x2112; case 'M': return 0x2133; case 'R': return 0x211B; case 'e': return 0x212F; case 'g': return 0x210A; case 'o': return 0x2134; }
                        return (up >= 0 ? 0x1D49C : 0x1D4B6) + n;
                    case "fraktur":
                        if (b) return (up >= 0 ? 0x1D56C : 0x1D586) + n;
                        switch (c) { case 'C': return 0x212D; case 'H': return 0x210C; case 'I': return 0x2111; case 'R': return 0x211C; case 'Z': return 0x2128; }
                        return (up >= 0 ? 0x1D504 : 0x1D51E) + n;
                    case "double-struck":
                        switch (c) { case 'C': return 0x2102; case 'H': return 0x210D; case 'N': return 0x2115; case 'P': return 0x2119; case 'Q': return 0x211A; case 'R': return 0x211D; case 'Z': return 0x2124; }
                        return (up >= 0 ? 0x1D538 : 0x1D552) + n;
                    case "sans-serif": return (b ? i ? up >= 0 ? 0x1D63C : 0x1D656 : up >= 0 ? 0x1D5D4 : 0x1D5EE : i ? up >= 0 ? 0x1D608 : 0x1D622 : up >= 0 ? 0x1D5A0 : 0x1D5BA) + n;
                    case "monospace": return (up >= 0 ? 0x1D670 : 0x1D68A) + n;
                }
                if (c == 'h' && i && !b) return 0x210E;
                return !b && !i ? c : (b ? i ? up >= 0 ? 0x1D468 : 0x1D482 : up >= 0 ? 0x1D400 : 0x1D41A : up >= 0 ? 0x1D434 : 0x1D44E) + n;
            }
            if (num >= 0) return scr == "double-struck" ? 0x1D7D8 + num : scr == "monospace" ? 0x1D7F6 + num : scr == "sans-serif" ? (b ? 0x1D7EC : 0x1D7E2) + num : b ? 0x1D7CE + num : c;
            int k = c >= 0x391 && c <= 0x3A9 && c != 0x3A2 ? c - 0x391 : c == 0x3F4 ? 17 : c >= 0x3B1 && c <= 0x3C9 ? c - 0x3B1 + 26 : -1;
            if (k < 0) switch (c) { case 0x2207: k = 25; if (!b) return c; break; case 0x2202: k = 51; break; case 0x3F5: k = 52; break; case 0x3D1: k = 53; break; case 0x3F0: k = 54; break; case 0x3D5: k = 55; break; case 0x3F1: k = 56; break; case 0x3D6: k = 57; break; }
            if (k >= 0 && (b || i)) return (b ? i ? 0x1D71C : 0x1D6A8 : 0x1D6E2) + k;
            if (c == 0x131 && i && !b) return 0x1D6A4; if (c == 0x237 && i && !b) return 0x1D6A5; return c;
        }

        // ------------------------------------------------------------------ signs that grow

        /// <summary>A sign at least so high (or wide) as wanted, from the font's bigger glyphs or parts.</summary>
        Box Grown(int cp, double want, RunStyle s, int level, bool wide)
        {
            MathFont f = MathFont.Of(s.Ascii); double z = Size(s, level); int g = f.Face.Glyph(cp); string own = char.ConvertFromUtf32(cp);
            if (g == 0) { f = main; g = f.Face.Glyph(cp); } if (g == 0) { Box q = Letter(cp, own, s, level, "p", "roman"); return want > 0 && !wide && q.A + q.D > 0 && want > q.A + q.D ? Scaled(q, 1, want / (q.A + q.D)) : q; }
            GlyphSizes v = wide ? f.T.Wide(g) : f.T.Tall(g); if (v == null || want <= 0) { Box q = Glyph(f.Face, f, g, own, s, level); double have = wide ? q.W : q.A + q.D; return v == null && want > have * 1.15 && have > 0 ? Scaled(q, wide ? want / have : 1, wide ? 1 : want / have) : q; }
            // Accents shall not stick out over the letters below, brackets shall cover their content.
            int best = -1; for (int i = 0; i < v.Glyphs.Length; i++) if (v.Lengths[i] * z >= want) { best = i; break; }
            if (best >= 0) return Glyph(f.Face, f, v.Glyphs[best], own, s, level); if (v.Parts != null && v.Parts.Length > 0) return Assembled(f, v.Parts, want, z, s, own, wide);
            Box last = Glyph(f.Face, f, v.Glyphs.Length > 0 ? v.Glyphs[v.Glyphs.Length - 1] : g, own, s, level); double full = wide ? last.W : last.A + last.D; return full > 0 && want > full * 1.1 ? Scaled(last, wide ? want / full : 1, wide ? 1 : want / full) : last;
        }

        static Box Scaled(Box b, double kx, double ky) { var r = new Box { W = b.W * kx, A = b.A * ky, D = b.D * ky, L = b.L, R = b.R, Sign = true, Char = b.Char, Slant = b.Slant }; b.G.M = Mat.Scale(kx, ky); r.G.Add(b.G); return r; }

        Box Assembled(MathFont f, GlyphPart[] parts, double want, double z, RunStyle s, string own, bool wide)
        {
            int n = 0; double least = f.T.Overlap; var list = new List<GlyphPart>(); double full = 0;
            for (n = 0; n <= 400; n++)
            {
                list.Clear(); foreach (GlyphPart p in parts) for (int k = p.Extender ? n : 1; k > 0; k--) list.Add(p); if (list.Count == 0) continue; full = 0;
                for (int i = 0; i < list.Count; i++) full += list[i].Full - (i > 0 ? least : 0); if (full * z >= want) break;
            }
            // Pieces may overlap more than necessary, so that the sign gets exactly as long as wanted.
            double more = list.Count > 1 ? Math.Max(0, full - want / z) / (list.Count - 1) : 0, at = 0; var r = new Box { Sign = true }; double left = double.MaxValue, right = 0, top = 0, bottom = 0;
            for (int i = 0; i < list.Count; i++)
            {
                GlyphPart p = list[i]; if (i > 0) { double most = Math.Max(least, Math.Min(list[i - 1].End, p.Start)); at -= Math.Min(least + more, most); } Rect k = f.Ink(p.Glyph); if (k.IsEmpty) { at += p.Full; continue; } double x, y;
                if (wide) { x = at - k.Left; y = 0; top = Math.Max(top, k.Bottom); bottom = Math.Max(bottom, -k.Top); } else { x = 0; y = -(at - k.Top); right = Math.Max(right, f.Face.Advance(p.Glyph)); left = Math.Min(left, k.Left); }
                r.G.Add(new GlyphNode { Face = f.Face, Size = z, X = x * z, Y = y * z, Gids = new[] { (ushort)p.Glyph }, Advances = new[] { f.Face.Advance(p.Glyph) * z }, Fill = s.Fill, Text = i == 0 ? own : null, Carets = i == 0 ? Carets(own.Length, f.Face.Advance(p.Glyph) * z) : null, Ascent = z, Descent = 0 }); at += p.Full;
            }
            if (wide) { r.W = at * z; r.A = top * z; r.D = bottom * z; } else { r.W = right * z; r.A = at * z; r.D = 0; } return r;
        }

        /// <summary>Moves a sign up or down so that its middle lies on the axis of the formula.</summary>
        Box OnAxis(Box b, RunStyle s, int level)
        {
            double axis = main.T[MathValue.AxisHeight] * Size(s, level), y = (b.A - b.D) / 2 - axis; var r = new Box { W = b.W, A = b.A - y, D = b.D + y, Slant = b.Slant, Sign = true, Char = b.Char, L = b.L, R = b.R }; return r.Put(b, 0, y);
        }

        // ------------------------------------------------------------------ fractions and roots

        static Node Rule(double x, double y, double w, double h, RunStyle s) { return new RectNode(x, y, w, h, s.Fill, false); }
        static Node Hidden(string t, double x, double w, RunStyle s) { return new HiddenTextNode(t, x, 0, Math.Max(0.1, w), s.Size * 0.8, s.Size * 0.2, false); }

        Box Fraction(El e, RunStyle st, int level, bool cramped)
        {
            El pr = e.K("m:fPr"); RunStyle s = Own(pr, st); string type = Val(pr, "m:type", "bar"); double z = Size(s, level), rule = main.T[MathValue.FractionRuleThickness] * z, axis = main.T[MathValue.AxisHeight] * z, side = 0.07 * z; bool big = level == 0; MathTable t = main.T;
            if (type == "lin") return Join(new List<Box> { Row(e.K("m:num"), st, level, cramped), Letter('/', "/", s, level, "p", "roman"), Row(e.K("m:den"), st, level, cramped) }, st, level, null);
            int small = Math.Min(3, level + 1); Box n = Row(e.K("m:num"), st, type == "skw" ? Math.Max(2, small) : small, cramped), d = Row(e.K("m:den"), st, type == "skw" ? Math.Max(2, small) : small, true); var r = new Box();
            if (type == "skw")
            {
                double up = 0.42 * z, down = 0.12 * z; Box bar = Grown(0x2044, 0, s, level, false); bar.G.Kids.Clear(); double h = Math.Max(n.A + up, 0.8 * z) + Math.Max(0.15 * z, d.D + down); var pen = new Pen(s.Fill, rule); pen.Freeze(); double gap = 0.28 * z, top = Math.Max(n.A + up, 0.8 * z);
                r.Put(n, 0, -up); r.G.Add(new LineNode(n.W + gap * 1.15, -top, n.W - gap * 0.15, h - top, pen)); r.G.Add(Hidden("/", n.W, gap, s)); r.Put(d, n.W + gap * 0.95, down); r.W = n.W + gap * 0.95 + d.W; r.A = Math.Max(top, n.A + up); r.D = Math.Max(h - top, d.D + down); return r;
            }
            double w = Math.Max(n.W, d.W) + 2 * side, u, v;
            if (type == "noBar")
            {
                u = t[big ? MathValue.StackTopDisplayStyleShiftUp : MathValue.StackTopShiftUp] * z; v = t[big ? MathValue.StackBottomDisplayStyleShiftDown : MathValue.StackBottomShiftDown] * z; double gap = t[big ? MathValue.StackDisplayStyleGapMin : MathValue.StackGapMin] * z, have = u - n.D - (d.A - v); if (have < gap) { u += (gap - have) / 2; v += (gap - have) / 2; }
            }
            else
            {
                u = t[big ? MathValue.FractionNumeratorDisplayStyleShiftUp : MathValue.FractionNumeratorShiftUp] * z; v = t[big ? MathValue.FractionDenominatorDisplayStyleShiftDown : MathValue.FractionDenominatorShiftDown] * z;
                u = Math.Max(u, axis + rule / 2 + t[big ? MathValue.FractionNumDisplayStyleGapMin : MathValue.FractionNumeratorGapMin] * z + n.D); v = Math.Max(v, d.A + t[big ? MathValue.FractionDenomDisplayStyleGapMin : MathValue.FractionDenominatorGapMin] * z + rule / 2 - axis);
            }
            r.Put(n, side + (w - 2 * side - n.W) / 2, -u); if (type != "noBar") { r.G.Add(Rule(side * 0.5, -axis - rule / 2, w - side, rule, s)); r.G.Add(Hidden("/", w / 2, 1, s)); } r.Put(d, side + (w - 2 * side - d.W) / 2, v); r.W = w; r.A = u + n.A; r.D = v + d.D; return r;
        }

        Box Root(El e, RunStyle st, int level)
        {
            El pr = e.K("m:radPr"); RunStyle s = Own(pr, st); double z = Size(s, level); MathTable t = main.T; Box c = Row(e.K("m:e"), st, level, true); if (c.A < 0.5 * z) c.A = 0.5 * z;
            double rule = t[MathValue.RadicalRuleThickness] * z, gap = t[level == 0 ? MathValue.RadicalDisplayStyleVerticalGap : MathValue.RadicalVerticalGap] * z, need = c.A + c.D + gap + rule; Box q = Grown(0x221A, need, s, level, false); double h = q.A + q.D; if (h > need) gap += (h - need) / 2;
            double top = c.A + gap + rule, x = 0; var r = new Box(); El deg = e.K("m:deg"); bool hide = On(pr, "m:degHide", false);
            if (!hide && deg != null && deg.Kids.Count > 0)
            {
                Box g = Row(deg, st, 3, false); if (g.W > 0) { double before = t[MathValue.RadicalKernBeforeDegree] * z, after = t[MathValue.RadicalKernAfterDegree] * z, bottom = h - top; x = Math.Max(0, before + g.W + after); r.Put(g, Math.Max(0, x - after - g.W), bottom - t.DegreeRaise * h - g.D); r.A = Math.Max(r.A, t.DegreeRaise * h - bottom + g.D + g.A); }
            }
            r.Put(q, x, q.A - top); r.G.Add(Rule(x + q.W - 0.02 * z, -top, c.W + 0.02 * z + 0.04 * z, rule, s)); r.Put(c, x + q.W, 0); r.W = x + q.W + c.W + 0.04 * z; r.A = Math.Max(r.A, top + t[MathValue.RadicalExtraAscender] * z); r.D = Math.Max(c.D, h - top); return r;
        }

        // ------------------------------------------------------------------ scripts, limits, big operators

        Box Scripts(Box b, El sub, El sup, RunStyle s, int level, bool cramped)
        {
            double z = Size(s, level); MathTable t = main.T; int small = level <= 1 ? 2 : 3; Box lo = sub == null ? null : Row(sub, s, small, true), hi = sup == null ? null : Row(sup, s, small, cramped); if (lo != null && lo.W == 0 && lo.G.Kids.Count == 0) lo = null; if (hi != null && hi.W == 0 && hi.G.Kids.Count == 0) hi = null; if (lo == null && hi == null) return b;
            double u = b.Sign && !Tall(b) ? 0 : b.A - t[MathValue.SuperscriptBaselineDropMax] * z, v = b.Sign && !Tall(b) ? 0 : b.D + t[MathValue.SubscriptBaselineDropMin] * z, down = t[MathValue.SubscriptShiftDown] * z, up = t[cramped ? MathValue.SuperscriptShiftUpCramped : MathValue.SuperscriptShiftUp] * z, after = t[MathValue.SpaceAfterScript] * z;
            if (hi != null) u = Math.Max(Math.Max(u, up), hi.D + t[MathValue.SuperscriptBottomMin] * z);
            if (lo != null)
            {
                v = Math.Max(v, down); if (hi == null) v = Math.Max(v, lo.A - t[MathValue.SubscriptTopMax] * z);
                else { double gap = u - hi.D - (lo.A - v), min = t[MathValue.SubSuperscriptGapMin] * z; if (gap < min) { v += min - gap; double lift = t[MathValue.SuperscriptBottomMaxWithSubscript] * z - (u - hi.D); if (lift > 0) { u += lift; v -= lift; } } }
            }
            var r = new Box { A = b.A, D = b.D, L = b.L, R = b.R == Kind.Bin || b.R == Kind.Rel || b.R == Kind.Punct ? Kind.Ord : b.R }; r.Put(b, 0, 0); double w = b.W;
            // Slanted letters lean over their width at the top; a script there has to stand further right.
            if (lo != null) { r.G.Add(Hidden("_", b.W, 0.5, s)); double x = b.W - (b.Char != 0 && KindOf(b.Char) == Kind.Op ? b.Slant : 0); r.Put(lo, x, v); w = Math.Max(w, x + lo.W + after); r.D = Math.Max(r.D, v + lo.D); r.A = Math.Max(r.A, lo.A - v); }
            if (hi != null) { r.G.Add(Hidden("^", b.W, 0.5, s)); double x = b.W + (b.Char != 0 && KindOf(b.Char) == Kind.Op ? 0 : b.Slant); r.Put(hi, x, -u); w = Math.Max(w, x + hi.W + after); r.A = Math.Max(r.A, u + hi.A); r.D = Math.Max(r.D, hi.D - u); }
            r.W = w; return r;
        }

        /// <summary>Grown brackets and operators get their scripts at their corners instead of at the usual height.</summary>
        static bool Tall(Box b) { return b.Char == 0 || KindOf(b.Char) == Kind.Op; }

        Box Before(El e, RunStyle st, int level, bool cramped)
        {
            RunStyle s = Own(e.K("m:sPrePr"), st); Box b = Row(e.K("m:e"), st, level, cramped), empty = new Box { A = b.A, D = b.D, Sign = b.Sign, Char = b.Char }, p = Scripts(empty, e.K("m:sub"), e.K("m:sup"), s, level, cramped);
            var r = new Box { W = p.W + b.W, A = Math.Max(p.A, b.A), D = Math.Max(p.D, b.D), L = b.L, R = b.R, Slant = b.Slant }; r.Put(p, 0, 0); r.Put(b, p.W, 0); return r;
        }

        Box Limits(Box b, El low, El high, RunStyle st, int level, bool cramped)
        {
            double z = Size(st, level); MathTable t = main.T; int small = level <= 1 ? 2 : 3; Box lo = low == null ? null : Row(low, st, small, true), hi = high == null ? null : Row(high, st, small, cramped); return Stack(b, lo, hi, z, t);
        }

        static Box Stack(Box b, Box lo, Box hi, double z, MathTable t)
        {
            double w = b.W, lean = b.Slant / 2; if (lo != null) w = Math.Max(w, lo.W); if (hi != null) w = Math.Max(w, hi.W); var r = new Box { W = w, A = b.A, D = b.D, L = b.L, R = b.R }; r.Put(b, (w - b.W) / 2, 0);
            if (lo != null && (lo.W > 0 || lo.G.Kids.Count > 0)) { double y = Math.Max(b.D + t[MathValue.LowerLimitGapMin] * z + lo.A, b.D + t[MathValue.LowerLimitBaselineDropMin] * z * 0.73); r.Put(lo, (w - lo.W) / 2 - lean, y); r.D = y + lo.D; }
            if (hi != null && (hi.W > 0 || hi.G.Kids.Count > 0)) { double y = b.A + Math.Max(t[MathValue.UpperLimitGapMin] * z + hi.D, t[MathValue.UpperLimitBaselineRiseMin] * z * 0.73); r.Put(hi, (w - hi.W) / 2 + lean, -y); r.A = y + hi.A; }
            return r;
        }

        Box Big(El e, RunStyle st, int level, bool cramped)
        {
            El pr = e.K("m:naryPr"); RunStyle s = Own(pr, st); int cp = Sign(Val(pr, "m:chr", pr != null && pr.K("m:chr") != null ? "" : null), 0x222B); bool integral = cp >= 0x222B && cp <= 0x2233 || cp >= 0x2A0B && cp <= 0x2A1C; string loc = Val(pr, "m:limLoc", integral ? "subSup" : "undOvr"); double z = Size(s, level);
            Box c = Row(e.K("m:e"), st, level, cramped); El sub = On(pr, "m:subHide", false) ? null : e.K("m:sub"), sup = On(pr, "m:supHide", false) ? null : e.K("m:sup"); double want = level == 0 ? main.T.DisplayOperator * z : 0; if (On(pr, "m:grow", false)) want = Math.Max(want, Math.Min(6 * z, c.A + c.D));
            Box op = cp == 0 ? new Box() : OnAxis(Grown(cp, want, s, level, false), s, level); op.Char = cp == 0 ? 0x2211 : cp; op.L = op.R = Kind.Op;
            // Between lines of text the limits go to the side, which keeps the lines close together.
            Box o = loc == "undOvr" && level == 0 ? Limits(op, sub, sup, st, level, cramped) : Scripts(op, sub, sup, st, level, cramped); o.L = o.R = Kind.Op; return Join(new List<Box> { o, c }, st, level, null);
        }

        Box Fenced(El e, RunStyle st, int level, bool cramped)
        {
            El pr = e.K("m:dPr"); RunStyle s = Own(pr, st); int a = Sign(Val(pr, "m:begChr", null), '('), b = Sign(Val(pr, "m:endChr", null), ')'), sep = Sign(Val(pr, "m:sepChr", null), '|'); double z = Size(s, level), axis = main.T[MathValue.AxisHeight] * z; var inner = new List<Box>(); double up = 0, down = 0;
            foreach (El k in e.Ks("m:e")) { Box c = Row(k, st, level, cramped); inner.Add(c); up = Math.Max(up, c.A); down = Math.Max(down, c.D); }
            double want = On(pr, "m:grow", true) && up + down > main.T.SubFormulaHeight * z ? 2 * Math.Max(up - axis, down + axis) * 0.96 : 0; var r = new Box { L = Kind.Open, R = Kind.Close }; double x = 0; Func<int, Box> sign = cp => { Box q = Grown(cp, want, s, level, false); return want > 0 ? OnAxis(q, s, level) : q; };
            if (a != 0) { Box q = sign(a); r.Put(q, 0, 0); x = q.W; r.A = q.A; r.D = q.D; } else x = 0.1 * z;
            for (int i = 0; i < inner.Count; i++) { if (i > 0 && sep != 0) { Box q = sign(sep); x += 0.08 * z; r.Put(q, x, 0); x += q.W + 0.08 * z; } r.Put(inner[i], x, 0); x += inner[i].W; r.A = Math.Max(r.A, inner[i].A); r.D = Math.Max(r.D, inner[i].D); }
            if (b != 0) { Box q = sign(b); r.Put(q, x, 0); x += q.W; r.A = Math.Max(r.A, q.A); r.D = Math.Max(r.D, q.D); } else x += 0.1 * z; r.W = x; return r;
        }

        // ------------------------------------------------------------------ accents, bars, braces

        static readonly Dictionary<int, int> combining = new Dictionary<int, int> { { '^', 0x302 }, { 0x2C6, 0x302 }, { '~', 0x303 }, { 0x2DC, 0x303 }, { 0xAF, 0x305 }, { 0x203E, 0x305 }, { 0x304, 0x305 }, { 0x2D9, 0x307 }, { '.', 0x307 }, { 0xA8, 0x308 }, { 0xB4, 0x301 }, { '`', 0x300 }, { 0x2C7, 0x30C }, { 0x2D8, 0x306 }, { 0x2192, 0x20D7 }, { 0x2190, 0x20D6 }, { 0x2194, 0x20E1 } };

        Box Accent(El e, RunStyle st, int level)
        {
            El pr = e.K("m:accPr"); RunStyle s = Own(pr, st); int cp = Sign(Val(pr, "m:chr", null), 0x302), other; if (combining.TryGetValue(cp, out other)) cp = other; Box b = Row(e.K("m:e"), st, level, true); if (cp == 0) return b; double z = Size(s, level), w = b.W; if (cp == 0x305) return Line(b, true, s, level); if (cp == 0x332) return Line(b, false, s, level);
            // The widest form that does not stick out over what stands below.
            MathFont f = MathFont.Of(s.Ascii); int g = f.Face.Glyph(cp); if (g == 0) { f = main; g = f.Face.Glyph(cp); } if (g == 0) return b; GlyphSizes v = f.T.Wide(g); int pick = g; bool single = b.Sign; if (v != null && !single) for (int i = 0; i < v.Glyphs.Length; i++) if (v.Lengths[i] * z <= w * 1.02) pick = v.Glyphs[i];
            Box a = null; if (v != null && !single && v.Parts != null && v.Lengths.Length > 0 && w > v.Lengths[v.Lengths.Length - 1] * z * 1.15) a = Assembled(f, v.Parts, w, z, s, char.ConvertFromUtf32(cp), true); Rect k = f.Ink(pick); if (a == null) { a = Glyph(f.Face, f, pick, char.ConvertFromUtf32(cp), s, level); if (k.IsEmpty) return b; } else k = new Rect(0, a.D / z * -1, a.W / z, (a.A + a.D) / z);
            double middle = double.IsNaN(b.Attach) ? w / 2 + (single ? b.Slant / 2 : 0) : b.Attach, mine = double.IsNaN(a.Attach) ? (k.Left + k.Width / 2) * z : a.Attach, lift = Math.Max(0, b.A - main.T[MathValue.AccentBaseHeight] * z); var r = new Box { W = w, A = b.A, D = b.D, L = b.L, R = b.R, Slant = b.Slant, Sign = b.Sign, Char = b.Char };
            r.Put(b, 0, 0); r.Put(a, middle - mine, -lift); r.A = Math.Max(b.A, lift + k.Bottom * z); if (cp >= 0x316 && cp <= 0x333) r.D = Math.Max(r.D, -k.Top * z); return r;
        }

        Box Line(Box b, bool above, RunStyle s, int level)
        {
            double z = Size(s, level), rule = main.T[above ? MathValue.OverbarRuleThickness : MathValue.UnderbarRuleThickness] * z, gap = main.T[above ? MathValue.OverbarVerticalGap : MathValue.UnderbarVerticalGap] * z * 0.6; var r = new Box { W = b.W, A = b.A, D = b.D, L = b.L, R = b.R, Slant = b.Slant }; r.Put(b, 0, 0);
            if (above) { r.G.Add(Rule(0.02 * z, -b.A - gap - rule, Math.Max(0.1, b.W + Math.Max(0, b.Slant) - 0.04 * z), rule, s)); r.A = b.A + gap + rule; } else { r.G.Add(Rule(0.02 * z, b.D + gap, Math.Max(0.1, b.W - 0.04 * z), rule, s)); r.D = b.D + gap + rule; } return r;
        }

        Box Bar(El e, RunStyle st, int level, bool cramped) { El pr = e.K("m:barPr"); return Line(Row(e.K("m:e"), st, level, cramped), Val(pr, "m:pos", "bot") == "top", Own(pr, st), level); }

        Box Brace(El e, RunStyle st, int level, bool cramped)
        {
            El pr = e.K("m:groupChrPr"); RunStyle s = Own(pr, st); int cp = Sign(Val(pr, "m:chr", null), 0x23DF); bool above = Val(pr, "m:pos", "bot") == "top", lifted = Val(pr, "m:vertJc", above ? "bot" : "top") == (above ? "top" : "bot"); double z = Size(s, level); if (cp == 0) return Row(e.K("m:e"), st, level, cramped);
            Box b = Row(e.K("m:e"), st, cp >= 0x2190 && cp <= 0x21FF ? Math.Max(2, level) : level, cramped), g = Grown(cp, b.W, s, level, true); double w = Math.Max(b.W, g.W), gap = main.T[above ? MathValue.StretchStackGapAboveMin : MathValue.StretchStackGapBelowMin] * z; var r = new Box { W = w, A = b.A, D = b.D, L = b.L, R = b.R };
            double y = above ? -(b.A + gap + g.D) : b.D + gap + g.A, move = lifted ? -y : 0; r.Put(b, (w - b.W) / 2, move); r.Put(g, (w - g.W) / 2, y + move); if (cp >= 0x2190 && cp <= 0x21FF) r.L = r.R = Kind.Rel;
            r.A = Math.Max(b.A - move, g.A - y - move); r.D = Math.Max(b.D + move, g.D + y + move); return r;
        }

        // ------------------------------------------------------------------ matrices, systems of equations, frames

        /// <summary>Distance setting: 0 to 2 single, one and a half, double; 3 exactly; 4 multiple.</summary>
        static double Distance(El pr, string rule, string value, double single, double step)
        {
            int r = (int)Num.Parse(Val(pr, rule, "0"), 0); double v = Num.Parse(Val(pr, value, "0"), 0); return r == 1 ? single * 1.5 : r == 2 ? single * 2 : r == 3 ? v * Num.Twip : r == 4 ? v * step : single;
        }

        Box Matrix(El e, RunStyle st, int level)
        {
            El pr = e.K("m:mPr"); double z = Size(st, level); var just = new List<string>(); El mcs = pr == null ? null : pr.K("m:mcs"); if (mcs != null) foreach (El mc in mcs.Ks("m:mc")) { El q = mc.K("m:mcPr"); int n = Math.Max(1, Math.Min(256, (int)Num.Parse(Val(q, "m:count", "1"), 1))); for (int i = 0; i < n; i++) just.Add(Val(q, "m:mcJc", "center")); }
            var rows = new List<List<Box>>(); foreach (El mr in e.Ks("m:mr")) { var row = new List<Box>(); foreach (El c in mr.Ks("m:e")) row.Add(Row(c, st, Math.Max(1, level), false)); rows.Add(row); }
            return Grid(rows, just, Distance(pr, "m:cGpRule", "m:cGp", 0.9 * z, 0.5 * z), Distance(pr, "m:rSpRule", "m:rSp", 0.28 * z, 0.5 * z), z, Val(pr, "m:baseJc", "center"));
        }

        Box Grid(List<List<Box>> rows, List<string> just, double across, double between, double z, string bas)
        {
            int cols = 0; foreach (List<Box> q in rows) cols = Math.Max(cols, q.Count); var w = new double[cols]; double y = 0, x; var up = new double[rows.Count]; var down = new double[rows.Count]; var r = new Box { L = Kind.Inner, R = Kind.Inner };
            for (int i = 0; i < rows.Count; i++) { up[i] = 0.7 * z; down[i] = 0.22 * z; for (int k = 0; k < rows[i].Count; k++) { w[k] = Math.Max(w[k], rows[i][k].W); up[i] = Math.Max(up[i], rows[i][k].A); down[i] = Math.Max(down[i], rows[i][k].D); } }
            var at = new double[rows.Count]; for (int i = 0; i < rows.Count; i++) { if (i > 0) y += between + down[i - 1] + up[i]; else y = up[0]; at[i] = y; } double high = rows.Count == 0 ? 0 : y + down[rows.Count - 1], axis = main.T[MathValue.AxisHeight] * z, shift = bas == "top" && rows.Count > 0 ? at[0] : bas == "bot" && rows.Count > 0 ? at[rows.Count - 1] : high / 2 + axis;
            for (int i = 0; i < rows.Count; i++) { x = 0; for (int k = 0; k < rows[i].Count; k++) { string j = k < just.Count ? just[k] : "center"; double free = w[k] - rows[i][k].W; r.Put(rows[i][k], x + (j == "left" ? 0 : j == "right" ? free : free / 2), at[i] - shift); x += w[k] + across; } }
            for (int k = 0; k < cols; k++) r.W += w[k] + (k > 0 ? across : 0); r.A = shift; r.D = high - shift; return r;
        }

        Box Array(El e, RunStyle st, int level)
        {
            El pr = e.K("m:eqArrPr"); double z = Size(st, level), between = Distance(pr, "m:rSpRule", "m:rSp", 0.32 * z, 0.5 * z); bool spread = On(pr, "m:maxDist", false), aligned = false; var rows = new List<List<Box>>(); var numbers = new List<Box>(); bool numbered = false;
            foreach (El k in e.Ks("m:e"))
            {
                List<Box> all = Atoms(k.Kids, st, level, false); Box number = null; int hash = all.FindIndex(q => q.Char == '#'); if (hash >= 0) { number = Join(all.GetRange(hash + 1, all.Count - hash - 1), st, level, null); all = all.GetRange(0, hash); numbered = true; } numbers.Add(number);
                var cells = new List<Box>(); var part = new List<Box>(); foreach (Box b in all) { if (!b.Mark) { part.Add(b); continue; } cells.Add(Join(part, st, level, null)); part = new List<Box>(); aligned = true; } cells.Add(Join(part, st, level, null)); rows.Add(cells);
            }
            var just = new List<string>(); int cols = 0; foreach (List<Box> q in rows) cols = Math.Max(cols, q.Count); for (int i = 0; i < cols; i++) just.Add(!aligned ? "left" : i % 2 == 0 ? "right" : "left"); if (!aligned && level == 0 && !InFence(e)) just[0] = "center"; Box g = Grid(rows, just, 0, between, z, Val(pr, "m:baseJc", "center")); g.L = g.R = Kind.Inner;
            if (!numbered || avail <= g.W) return g;
            // Numbers of equations stand at the right edge of the column.
            var r = new Box { W = avail, A = g.A, D = g.D }; double least = 0; foreach (Box n in numbers) if (n != null) least = Math.Max(least, n.W); double x = Math.Max(0, Math.Min((avail - g.W) / 2, avail - least - g.W - z)); r.Put(g, spread || numbered ? x : 0, 0); for (int i = 0; i < numbers.Count; i++) if (numbers[i] != null) r.Put(numbers[i], avail - numbers[i].W, rows[i].Count > 0 ? rows[i][0].G.M.F : 0); return r;
        }

        static bool InFence(El e) { return e.Parent != null && e.Parent.Parent != null && e.Parent.Parent.Name == "m:d"; }

        Box Framed(El e, RunStyle st, int level, bool cramped)
        {
            El pr = e.K("m:borderBoxPr"); RunStyle s = Own(pr, st); Box b = Row(e.K("m:e"), st, level, cramped); double z = Size(s, level), pad = 0.12 * z, rule = main.T[MathValue.FractionRuleThickness] * z, w = b.W + 2 * pad + 2 * rule, a = Math.Max(b.A, 0.6 * z) + pad + rule, d = Math.Max(b.D, 0.05 * z) + pad + rule; var r = new Box { W = w, A = a, D = d }; r.Put(b, pad + rule, 0);
            if (!On(pr, "m:hideTop", false)) r.G.Add(Rule(0, -a, w, rule, s)); if (!On(pr, "m:hideBot", false)) r.G.Add(Rule(0, d - rule, w, rule, s)); if (!On(pr, "m:hideLeft", false)) r.G.Add(Rule(0, -a, rule, a + d, s)); if (!On(pr, "m:hideRight", false)) r.G.Add(Rule(w - rule, -a, rule, a + d, s));
            var pen = new Pen(s.Fill, rule); pen.Freeze(); if (On(pr, "m:strikeH", false)) r.G.Add(Rule(0, (d - a) / 2, w, rule, s)); if (On(pr, "m:strikeV", false)) r.G.Add(Rule(w / 2, -a, rule, a + d, s)); if (On(pr, "m:strikeBLTR", false)) r.G.Add(new LineNode(0, d, w, -a, pen)); if (On(pr, "m:strikeTLBR", false)) r.G.Add(new LineNode(0, -a, w, d, pen)); return r;
        }

        Box Phantom(El e, RunStyle st, int level, bool cramped)
        {
            El pr = e.K("m:phantPr"); Box b = Row(e.K("m:e"), st, level, cramped); bool show = On(pr, "m:show", true); var r = new Box { W = On(pr, "m:zeroWid", false) ? 0 : b.W, A = On(pr, "m:zeroAsc", false) ? 0 : b.A, D = On(pr, "m:zeroDesc", false) ? 0 : b.D }; if (On(pr, "m:transp", false)) { r.L = b.L; r.R = b.R; } if (show) r.Put(b, 0, 0); return r;
        }
    }
}
