using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>A font face prepared for laying out and drawing Office text. All measures are in em.</summary>
    sealed class TextFace
    {
        public readonly FontFace Face; public readonly SfntFont Font; public readonly bool FakeBold, FakeItalic;
        /// <summary>Line metrics the way Word uses them; the leading belongs above the line.</summary>
        public readonly double Ascent, Descent, Leading;
        public readonly double UnderlinePos, UnderlineSize, StrikePos, StrikeSize, XHeight, CapHeight;
        public readonly bool IsSymbol;
        readonly string wanted; readonly bool dingbat;   // family asked for when another one stands in

        /// <summary>What the font names mean in one document. Every open document has a thread of its own, so fonts that come with one document never show up in another.</summary>
        sealed class Names
        {
            public readonly Dictionary<string, TextFace> Found = new Dictionary<string, TextFace>(StringComparer.OrdinalIgnoreCase), Carried = new Dictionary<string, TextFace>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Replaced = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            public void Forget(string family) { foreach (string k in new[] { "|", "|b", "|i", "|bi" }) Found.Remove(family + k); }
        }

        [ThreadStatic] static Names names;
        static Names Here { get { return names ?? (names = new Names()); } }

        static readonly Dictionary<string, TextFace> byFile = new Dictionary<string, TextFace>(StringComparer.OrdinalIgnoreCase);
        static readonly object gate = new object();

        public static TextFace Get(string family, bool bold, bool italic)
        {
            Names here = Here; string key = (family ?? "") + (bold ? "|b" : "|") + (italic ? "i" : ""); TextFace t;
            if (here.Found.TryGetValue(key, out t)) return t;
            if (family != null && here.Carried.Count > 0 && !SystemFonts.Installed(family))
                foreach (string k in new[] { key, family + (bold ? "|b" : "|"), family + "|" }) if (here.Carried.TryGetValue(k, out t)) return t;
            string other; if (family != null && here.Replaced.TryGetValue(family, out other) && !SystemFonts.Installed(family)) family = other;
            lock (gate)
            {
                FontMatch m = SystemFonts.Find(family, bold, italic);
                t = m.Face == null || m.Face.Font == null ? Any(bold, italic) : Of(m.Face, m.FakeBold, m.FakeItalic, m.Exact ? null : family);
            }
            return here.Found[key] = t;
        }

        /// <summary>Fonts this thread's document asked for and did not get, with the ones that stand in for them.</summary>
        public static List<string> Missing()
        {
            var r = new List<string>(); foreach (TextFace t in Here.Found.Values) { if (t.wanted == null || t.Face == null) continue; string s = t.wanted + " (shown as " + t.Face.Family + ")"; if (!r.Contains(s)) r.Add(s); } r.Sort(StringComparer.CurrentCultureIgnoreCase); return r;
        }

        /// <summary>Names the font to use in place of one that is not installed.</summary>
        public static void Replace(string family, string by) { Here.Replaced[family] = by; Here.Forget(family); }

        /// <summary>Makes a font that came with a document available where Windows does not have it.</summary>
        public static void Register(string family, bool bold, bool italic, byte[] data)
        {
            TextFace t = Embedded(data, family); if (t == null) return;
            Here.Carried[family + (bold ? "|b" : "|") + (italic ? "i" : "")] = t; Here.Forget(family);
        }

        static TextFace Any(bool bold, bool italic)
        {
            foreach (FontFace f in SystemFonts.All) if (!f.Symbol && f.Font != null) return Of(f, bold, italic, null);
            throw new DocumentException("No usable fonts are installed.");
        }

        static TextFace Of(FontFace f, bool fakeBold, bool fakeItalic, string wanted)
        {
            string key = f.File + "#" + f.Index + (fakeBold ? "b" : "") + (fakeItalic ? "i" : "") + "|" + wanted; TextFace t;
            if (!byFile.TryGetValue(key, out t)) byFile[key] = t = new TextFace(f, f.Font, fakeBold, fakeItalic, wanted);
            return t;
        }

        /// <summary>A face that can show a character which <paramref name="near"/> lacks, or null.</summary>
        public static TextFace ForChar(int cp, TextFace near, string hint)
        {
            lock (gate)
            {
                FontFace f = SystemFonts.ForChar(cp, hint);
                if (f == null || f.Font == null) return null;
                bool b = near.FakeBold || near.Face.Bold, i = near.FakeItalic || near.Face.Italic;
                FontMatch m;
                if ((b || i) && SystemFonts.TryFind(f.Family, b, i, out m) && m.Face.Font != null && m.Face.Font.GlyphForChar(cp) != 0) return Of(m.Face, m.FakeBold, m.FakeItalic, null);
                return Of(f, false, false, null);
            }
        }

        /// <summary>The installed East Asian font that covers most of a text, so that its characters look alike.</summary>
        public static TextFace ForText(string s, TextFace near)
        {
            bool kana = false, hangul = false; var need = new List<int>();
            for (int i = 0; i < s.Length; i++)
            {
                int c = char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? char.ConvertToUtf32(s[i], s[++i]) : s[i]; if (c >= 0x3041 && c <= 0x30FF && c != 0x30FB) kana = true; if (Chars.IsHangul(c)) hangul = true;
                if ((Chars.IsIdeographic(c) || Chars.IsHangul(c)) && need.Count < 400) need.Add(c);
            }
            if (need.Count == 0) return null; string[] order = kana ? new[] { "Yu Gothic", "Meiryo", "MS Gothic", "Microsoft YaHei" } : hangul ? new[] { "Malgun Gothic", "Gulim", "Batang", "Microsoft YaHei" } : new[] { "Microsoft YaHei", "SimSun", "Microsoft JhengHei", "Yu Gothic", "MS Gothic" }; TextFace best = null; int most = 0;
            lock (gate)
                foreach (string n in order)
                {
                    FontMatch m; bool b = near.FakeBold || near.Face.Bold, it = near.FakeItalic || near.Face.Italic; if (!SystemFonts.TryFind(n, b, it, out m) || m.Face.Font == null) continue;
                    int have = 0; foreach (int c in need) if (m.Face.Font.GlyphForChar(c) != 0) have++; if (have > most) { most = have; best = Of(m.Face, m.FakeBold, m.FakeItalic, null); if (have == need.Count) break; }
                }
            return best;
        }

        /// <summary>A font that is embedded in the document.</summary>
        public static TextFace Embedded(byte[] data, string family)
        {
            var s = new SfntFont(data, 0);
            if (s.GlyphCount == 0 || !s.HasGlyf && s.Cff == null) return null;
            return new TextFace(new FontFace { Family = family, File = "" }, s, false, false, null);
        }

        TextFace(FontFace f, SfntFont s, bool fakeBold, bool fakeItalic, string family)
        {
            Face = f; Font = s; FakeBold = fakeBold; FakeItalic = fakeItalic; IsSymbol = s.IsSymbol; wanted = family; dingbat = family != null && Dingbats.IsSymbolFont(family);
            double u = Math.Max(1, s.UnitsPerEm), wa = s.WinAscent, wd = s.WinDescent, ha = s.HheaAscent, hd = -s.HheaDescent, gap = s.HheaLineGap;
            if (!s.HasOs2 || wa + wd <= 0) { wa = ha; wd = hd; }
            double lead = Math.Max(0, gap - ((wa + wd) - (ha + hd)));
            if ((s.FsSelection & 128) != 0 && s.TypoAscent - s.TypoDescent > 0) { wa = s.TypoAscent; wd = -s.TypoDescent; lead = Math.Max(0, s.TypoLineGap); }
            Ascent = wa / u; Descent = wd / u; Leading = lead / u;
            if (Ascent + Descent > 3 || Ascent + Descent < 0.3) { Ascent = 0.95; Descent = 0.23; Leading = 0; }       // Cambria Math and broken fonts
            // Word gives fonts whose characters fill the whole em box, as is common in East Asia, extra room.
            if ((s.CodePages & 0x3E0000) != 0 && Ascent + Descent + Leading < 1.1) { double t = (Ascent + Descent) * 0.15; Ascent += t; Descent += t; }
            UnderlineSize = s.UnderlineThickness > 0 ? Math.Min(0.15, s.UnderlineThickness / u) : 0.05;
            UnderlinePos = s.UnderlinePos < 0 ? Math.Min(0.3, -s.UnderlinePos / u + UnderlineSize / 2) : 0.12;
            StrikeSize = s.StrikeSize > 0 ? Math.Min(0.15, s.StrikeSize / u) : 0.05;
            StrikePos = s.StrikePos > 0 ? Math.Min(0.6, s.StrikePos / u) : 0.26;
            XHeight = s.XHeight > 0 ? s.XHeight / u : 0.48; CapHeight = s.CapHeight > 0 ? s.CapHeight / u : 0.7;
        }

        public double Height { get { return Ascent + Descent + Leading; } }
        /// <summary>Whether this font is shown in place of another one that is not installed.</summary>
        public bool StandIn { get { return wanted != null; } }

        /// <summary>Glyph index for a character, 0 when the font does not have it.</summary>
        public int Glyph(int cp)
        {
            if (dingbat && (cp >= 0xF000 && cp <= 0xF0FF || cp > 32 && cp < 256)) { int u = Dingbats.ToUnicode(wanted, cp & 0xFF); if (u != 0) cp = u; }
            return Font.GlyphForChar(cp);
        }

        public double Advance(int gid) { return Font.Advance(gid); }

        GlyphTypeface typeface; bool tried;

        /// <summary>The face as known to WPF; null when WPF cannot use it and outlines have to be drawn instead.</summary>
        public GlyphTypeface Typeface
        {
            get
            {
                if (tried) return typeface;
                lock (this)
                {
                    if (tried) return typeface;
                    if (Face.File.Length > 0)
                        try
                        {
                            var u = new UriBuilder(new Uri(Face.File)); if (Face.Index > 0) u.Fragment = Face.Index.ToString();
                            var g = new GlyphTypeface(u.Uri, (FakeBold ? StyleSimulations.BoldSimulation : 0) | (FakeItalic ? StyleSimulations.ItalicSimulation : 0));
                            if (g.GlyphCount == Font.GlyphCount) typeface = g;
                        }
                        catch (Exception x) { Fault.Note(x); }
                    tried = true;
                    return typeface;
                }
            }
        }

        readonly Dictionary<int, Geometry> outlines = new Dictionary<int, Geometry>();

        /// <summary>Outline of a glyph in em units, y down.</summary>
        public Geometry Outline(int gid)
        {
            lock (outlines)
            {
                Geometry g;
                if (outlines.TryGetValue(gid, out g)) return g;
                Mat m = Font.GlyphMatrix(gid);
                if (FakeItalic) m = m.Mul(new Mat(1, 0, 0.21, 1, 0, 0));
                g = PathGeometryOf(Font.Outline(gid), m.Mul(Mat.Scale(1, -1)), true);
                if (outlines.Count > 5000) outlines.Clear();
                return outlines[gid] = g;
            }
        }

        public static Geometry PathGeometryOf(PathData p, Mat m, bool nonZero)
        {
            var g = new StreamGeometry { FillRule = nonZero ? FillRule.Nonzero : FillRule.EvenOdd };
            using (StreamGeometryContext c = g.Open())
            {
                double[] q = p.Pts; int k = 0; bool open = false; var start = new Point();
                Func<int, Point> at = i => new Point(m.X(q[i], q[i + 1]), m.Y(q[i], q[i + 1]));
                for (int i = 0; i < p.OpCount; i++)
                {
                    byte op = p.Ops[i];
                    if (op == PathData.Move)
                    {
                        // The figure must know in advance whether it gets closed.
                        bool closed = false;
                        for (int j = i + 1; j < p.OpCount && p.Ops[j] != PathData.Move; j++) if (p.Ops[j] == PathData.Close) { closed = true; break; }
                        start = at(k); k += 2; c.BeginFigure(start, true, closed); open = true; continue;
                    }
                    if (op == PathData.Close) { open = false; continue; }
                    if (!open) { c.BeginFigure(start, true, false); open = true; }
                    if (op == PathData.Line) { c.LineTo(at(k), true, false); k += 2; }
                    else if (op == PathData.Quad) { c.QuadraticBezierTo(at(k), at(k + 2), true, false); k += 4; }
                    else { c.BezierTo(at(k), at(k + 2), at(k + 4), true, false); k += 6; }
                }
            }
            g.Freeze();
            return g;
        }

        public override string ToString() { return Face.ToString(); }
    }

    /// <summary>Unicode counterparts for symbol fonts that are not part of Windows.</summary>
    static class Dingbats
    {
        static readonly Dictionary<int, int> w2 = Make("50=2713,4F=2717,51=2717,52=2611,53=2612,54=2612,55=2612,2A=2610,A3=2610,97=25CF,98=25CF,99=25CF,9A=2022,9E=2022,9F=25CF,A0=25A0,A1=25A0,A2=25A0,AE=25C6,AF=25C6,E5=2605,EA=2605,EB=2605,EC=2605,F6=2736,F7=2736");
        static readonly Dictionary<int, int> w3 = Make("22=21E8,63=21AA,66=2190,67=2192,68=2191,69=2193,70=25B2,71=25BC,72=25B3,73=25BD,74=25C0,75=25B6,76=25C1,77=25B7,78=25E3,79=25E2,7A=25E4,7B=25E5,7C=25C0,7D=25B6,80=25B4,81=25BE,82=25B2,83=25BC,84=25C0,85=25B6,86=25C0,87=25B6,90=25B6,97=25B6");
        static readonly Dictionary<int, int> w1 = Make("6C=25CF,6E=25A0,6F=25A1,71=2751,73=2B27,74=25C6,75=25C6,76=2756,77=2B25,A7=25AA,A8=25FB,D8=27A2,E0=2192,E8=2794,F0=21E8,FB=2718,FC=2713,FD=2612,FE=2611,4A=263A,4C=2639,6A=26,76=2756,9F=2022,A1=25CB,A4=25C9,AB=2605,DF=2190,E1=2191,E2=2193");

        static Dictionary<int, int> Make(string s)
        {
            var d = new Dictionary<int, int>();
            foreach (string p in s.Split(',')) { string[] q = p.Split('='); d[Convert.ToInt32(q[0], 16)] = Convert.ToInt32(q[1], 16); }
            return d;
        }

        public static bool IsSymbolFont(string family)
        {
            string f = family.Replace(" ", "").ToLowerInvariant();
            return f == "symbol" || f == "webdings" || f.StartsWith("wingdings", StringComparison.Ordinal);
        }

        public static int ToUnicode(string family, int code)
        {
            string f = family.Replace(" ", "").ToLowerInvariant(); int u;
            Dictionary<int, int> d = f == "wingdings2" ? w2 : f == "wingdings3" ? w3 : f == "wingdings" || f == "webdings" ? w1 : null;
            if (d != null) return d.TryGetValue(code, out u) ? u : f == "wingdings3" ? 0x25B6 : 0x2022;
            if (f == "symbol") { string n = Encodings.Symbol[code]; return n == null ? 0 : Encodings.NameToCodePoint(n); }
            return 0;
        }
    }
}
