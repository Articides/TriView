using System;
using System.Collections.Generic;
using System.Text;

namespace TriView.Pdf
{
    /// <summary>A character of a PDF font, resolved to a glyph.</summary>
    sealed class PdfGlyph
    {
        public int Code, Gid; public IGlyphSource Source;
        public double Width;                         // advance in text space units (1 = font size)
        public double VX, VY, WY;                    // position vector and advance for vertical writing
        public string Text;                          // Unicode text, may be null
        public bool WordSpace;                       // single byte code 32: word spacing applies
        public PdfStream Proc;                       // Type 3 glyph procedure
        public bool Blank;                           // nothing to draw
        public double StretchX = 1, ShiftX;          // substituted glyphs are fitted to the original width
        public PathData Path;                        // outline in text space units, built on demand
    }

    /// <summary>PDF font dictionary: turns strings into glyphs, widths and Unicode text.</summary>
    sealed class PdfFont
    {
        public bool Type3, Vertical, FakeBold, FakeItalic;
        public Mat FontMatrix = new Mat(0.001, 0, 0, 0.001, 0, 0);
        public PdfDict Resources; public PdfDict Dict;
        public double Ascent = 0.9, Descent = 0.22;

        readonly Dictionary<long, PdfGlyph> glyphs = new Dictionary<long, PdfGlyph>();
        CMap toUnicode;

        // Simple fonts
        readonly string[] names = new string[256]; bool hasEncoding, hasBase;
        double[] widths; int firstChar; double missingWidth;
        IGlyphSource source; bool embedded; bool symbolic; string baseName = "";
        bool standardWidths; short[] symbolWidths; bool isTrueType;

        // Composite fonts
        CMap encoding; bool composite, cidTrueType; byte[] cidToGid; string ordering = "";
        Dictionary<int, double> cidWidths; double defaultWidth = 1; Dictionary<int, double[]> cidVertical; double dwY = 0.88, dwW = -1;
        readonly List<double[]> widthRanges = new List<double[]>(), verticalRanges = new List<double[]>();       // first, last, values
        bool exactSubstitute; string cjkHint;

        public static PdfFont Load(PdfDict d)
        {
            var f = new PdfFont { Dict = d };
            try { f.Init(d); }
            catch (IndexOutOfRangeException) { f.Fallback(); }
            catch (FormatException) { f.Fallback(); }
            catch (ArgumentException) { f.Fallback(); }
            return f;
        }

        void Fallback() { if (source == null && !Type3) Substitute(0); }

        void Init(PdfDict d)
        {
            object tu = d["ToUnicode"];
            if (tu is PdfStream) try { toUnicode = CMap.Load(tu); } catch (Exception) { }
            string sub = d.Name("Subtype") ?? "";
            baseName = d.Name("BaseFont") ?? "";
            if (sub == "Type3") { InitType3(d); return; }
            if (sub == "Type0" || d.Has("DescendantFonts")) { InitComposite(d); return; }
            InitSimple(d, sub);
        }

        // ------------------------------------------------------------------ font programs

        static IGlyphSource Embedded(PdfDict desc)
        {
            if (desc == null) return null;
            foreach (string key in new[] { "FontFile2", "FontFile3", "FontFile" })
            {
                PdfStream s = desc.Stream(key);
                if (s == null) continue;
                try
                {
                    byte[] b = s.Decode();
                    IGlyphSource g = Open(b, key);
                    if (g != null && g.GlyphCount > 0) return g;
                }
                catch (IndexOutOfRangeException) { }
                catch (FormatException) { }
                catch (ArgumentException) { }
                catch (OverflowException) { }
            }
            return null;
        }

        static IGlyphSource Open(byte[] b, string key)
        {
            if (b.Length < 8) return null;
            string tag = Encoding.ASCII.GetString(b, 0, 4);
            if ((b[0] == 0 && b[1] == 1 && b[2] == 0 && b[3] == 0) || tag == "true" || tag == "OTTO" || tag == "ttcf")
            {
                var f = new SfntFont(b, 0);
                if (f.Cff != null && f.Cff.GlyphCount > 0) return f;
                return f.HasGlyf ? f : null;
            }
            if ((b[0] == '%' && b[1] == '!') || b[0] == 0x80) return new Type1Font(b);
            if (b[0] == 1 && b[1] <= 1 && key != "FontFile2") return new CffFont(b);
            if (key == "FontFile") return new Type1Font(b);
            if (key == "FontFile3") return new CffFont(b);
            return new SfntFont(b, 0);
        }

        static string StripSubset(string n)
        {
            if (n.Length > 7 && n[6] == '+')
            {
                bool caps = true;
                for (int i = 0; i < 6; i++) if (n[i] < 'A' || n[i] > 'Z') caps = false;
                if (caps) return n.Substring(7);
            }
            return n;
        }

        /// <summary>Chooses an installed font for a font program that is missing from the file.</summary>
        void Substitute(int flags)
        {
            string n = StripSubset(baseName), low = n.ToLowerInvariant();
            PdfDict desc = Dict == null ? null : Dict.Dict("FontDescriptor") ?? (composite && Dict.Arr("DescendantFonts") != null && Dict.Arr("DescendantFonts").Dict(0) != null ? Dict.Arr("DescendantFonts").Dict(0).Dict("FontDescriptor") : null);
            bool bold = low.Contains("bold") || low.Contains("black") || low.Contains("heavy") || (low.Contains("demi") && !low.Contains("semi")) || (flags & 0x40000) != 0;
            bool italic = low.Contains("italic") || low.Contains("oblique") || (low.EndsWith("it", StringComparison.Ordinal) && low.Contains("-")) || (flags & 64) != 0;
            if (desc != null)
            {
                if (desc.Num_("FontWeight", 400) >= 600 || desc.Num_("StemV", 80) >= 140) bold = true;
                if (Math.Abs(desc.Num_("ItalicAngle", 0)) > 3) italic = true;
            }
            FontMatch m = new FontMatch();
            FontFace ps = SystemFonts.ByPostScript(n);
            if (ps != null && (ps.Bold || !bold) && (ps.Italic || !italic)) { m.Face = ps; m.Exact = true; }
            else
            {
                // "TimesNewRoman,BoldItalic", "Arial-BoldMT", "Verdana-Italic"
                string fam = n;
                int cut = fam.IndexOfAny(new[] { ',', '-' });
                if (cut > 0) fam = fam.Substring(0, cut);
                foreach (string tail in new[] { "PSMT", "MT", "PS" }) if (fam.EndsWith(tail, StringComparison.Ordinal) && fam.Length > tail.Length + 2) { fam = fam.Substring(0, fam.Length - tail.Length); break; }
                if (!SystemFonts.TryFind(fam, bold, italic, out m) && !SystemFonts.TryFind(Spaced(fam), bold, italic, out m))
                {
                    if (cjkHint != null) { m = SystemFonts.Find(cjkHint, bold, italic); m.Exact = false; }
                    else
                    {
                        FontMatch a = SystemFonts.Find(fam, bold, italic);
                        bool known = low.StartsWith("helvetica", StringComparison.Ordinal) || low.StartsWith("times", StringComparison.Ordinal) || low.StartsWith("courier", StringComparison.Ordinal) || low.StartsWith("arial", StringComparison.Ordinal);
                        if (!known && a.Face != null && a.Face.Family == "Segoe UI")
                            a = SystemFonts.Find((flags & 1) != 0 || low.Contains("mono") ? "Courier New" : (flags & 2) != 0 || low.Contains("roman") || low.Contains("serif") && !low.Contains("sans") ? "Times New Roman" : "Arial", bold, italic);
                        m = a; m.Exact = false;
                    }
                }
            }
            FakeBold = m.FakeBold; FakeItalic = m.FakeItalic; exactSubstitute = m.Exact;
            source = m.Face == null ? null : m.Face.Font;
        }

        /// <summary>"TimesNewRoman" becomes "Times New Roman".</summary>
        static string Spaced(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++) { if (i > 0 && char.IsUpper(s[i]) && char.IsLower(s[i - 1])) sb.Append(' '); sb.Append(s[i]); }
            return sb.ToString();
        }

        void ReadDescriptor(PdfDict desc)
        {
            if (desc == null) return;
            double a = desc.Num_("Ascent", 0) / 1000, b = desc.Num_("Descent", 0) / 1000;
            if (a > 0.3 && a < 2) Ascent = a;
            if (b != 0 && Math.Abs(b) < 1) Descent = Math.Abs(b);
            missingWidth = desc.Num_("MissingWidth", 0) / 1000;
        }

        // ------------------------------------------------------------------ simple fonts

        void InitSimple(PdfDict d, string sub)
        {
            PdfDict desc = d.Dict("FontDescriptor");
            ReadDescriptor(desc);
            string bare = StripSubset(baseName);
            bool stdSymbol = bare == "Symbol" || bare.StartsWith("Symbol,", StringComparison.Ordinal) || bare == "SymbolMT", stdZapf = bare == "ZapfDingbats";
            int flags = desc == null ? (stdSymbol || stdZapf ? 4 : 32) : desc.Int("Flags", 32);
            symbolic = (flags & 4) != 0 && (flags & 32) == 0;
            source = Embedded(desc); embedded = source != null;
            isTrueType = source is SfntFont && ((SfntFont)source).Cff == null;

            // Base encoding
            string[] b = null;
            object enc = d["Encoding"];
            var en = enc as PdfName; var ed = enc as PdfDict;
            string bn = en != null ? en.V : ed != null ? ed.Name("BaseEncoding") : null;
            if (bn == "WinAnsiEncoding") b = Encodings.WinAnsi;
            else if (bn == "MacRomanEncoding") b = Encodings.MacRoman;
            else if (bn == "StandardEncoding") b = Encodings.Standard;
            else if (bn == "MacExpertEncoding") b = Encodings.CffExpert;
            hasBase = b != null;
            if (b == null)
            {
                var t1 = source as Type1Font; CffFont cff = source as CffFont ?? (source is SfntFont ? ((SfntFont)source).Cff : null);
                if (t1 != null) b = t1.Encoding;
                else if (cff != null) { b = new string[256]; for (int i = 0; i < 256; i++) if (cff.Encoding[i] > 0) b[i] = cff.NameOfGlyph(cff.Encoding[i]); }
                else if (stdSymbol) b = Encodings.Symbol;
                else if (stdZapf) b = Encodings.ZapfDingbats;
                else if (!symbolic || !embedded) b = Encodings.Standard;
            }
            if (b != null) for (int i = 0; i < 256; i++) names[i] = b[i];
            PdfArray diff = ed == null ? null : ed.Arr("Differences");
            if (diff != null)
            {
                int c = 0;
                for (int i = 0; i < diff.Count; i++)
                {
                    object o = diff[i];
                    if (o is double) c = (int)(double)o;
                    else if (o is PdfName && c >= 0 && c < 256) names[c++] = ((PdfName)o).V;
                }
            }
            hasEncoding = enc != null;

            PdfArray w = d.Arr("Widths");
            if (w != null) { widths = w.Numbers(); firstChar = d.Int("FirstChar", 0); for (int i = 0; i < widths.Length; i++) widths[i] /= 1000; }
            if (!embedded)
            {
                if (stdZapf) { source = SystemFonts.Find("Segoe UI Symbol", false, false).Face.Font; symbolWidths = SymbolWidths.ZapfDingbats; }
                else if (stdSymbol) { FontMatch m; source = SystemFonts.TryFind("Symbol", false, false, out m) ? m.Face.Font : SystemFonts.Find("Segoe UI Symbol", false, false).Face.Font; symbolWidths = SymbolWidths.Symbol; }
                else Substitute(flags);
                standardWidths = widths == null;
                if (widths != null && source != null && symbolWidths == null) Measure();
            }
        }

        PdfGlyph SimpleGlyph(int code)
        {
            var g = new PdfGlyph { Code = code, Source = source, WordSpace = code == 32 };
            string name = names[code];
            g.Text = TextOf(code, name);
            if (source != null)
            {
                g.Gid = embedded ? isTrueType ? TrueTypeGlyph(code, name) : NamedGlyph(code, name) : SubstituteGlyph(g, code, name);
                if (g.Gid <= 0 && (g.Gid < 0 || name == null || name == ".notdef" || name == "space" || name == "nbspace" || string.IsNullOrWhiteSpace(g.Text))) g.Blank = true;
            }
            else g.Blank = true;

            int i = code - firstChar;
            if (widths != null && i >= 0 && i < widths.Length) g.Width = widths[i];
            else if (widths != null) g.Width = missingWidth;
            else if (symbolWidths != null) g.Width = symbolWidths[code] / 1000.0;
            else if (standardWidths || embedded) { double a = g.Gid >= 0 && source != null ? g.Source.Advance(g.Gid) : 0; g.Width = a >= 0 ? a : missingWidth; }
            if (!embedded && source != null && !g.Blank && !standardWidths || symbolWidths != null && !g.Blank) Fit(g);
            return g;
        }

        /// <summary>
        /// Fits a substituted glyph into the width the document expects: too wide glyphs are
        /// condensed, narrow ones are centred. The proportions of the whole font come first.
        /// </summary>
        void Fit(PdfGlyph g)
        {
            double k = g.Source == source ? proportion : 1, a = g.Source.Advance(g.Gid) * k;
            if (a > 0.01 && g.Width > 0.01)
            {
                if (g.Width < a * 0.985) k *= Math.Max(0.4, g.Width / a);
                else g.ShiftX = (g.Width - a) / 2;
                g.StretchX = k;
            }
        }

        double proportion = 1;

        /// <summary>Compares the widths in the document with those of the substitute.</summary>
        void Measure()
        {
            double want = 0, have = 0;
            for (int c = 33; c < 256; c++)
            {
                int i = c - firstChar;
                if (i < 0 || i >= widths.Length || widths[i] < 0.05 || names[c] == null) continue;
                var g = new PdfGlyph { Code = c, Source = source };
                int gid = SubstituteGlyph(g, c, names[c]);
                double a = gid > 0 && g.Source == source ? source.Advance(gid) : 0;
                if (a > 0.05) { want += widths[i]; have += a; }
            }
            double k = have > 0 ? want / have : 1;
            proportion = Math.Abs(k - 1) < 0.03 ? 1 : Math.Max(0.5, Math.Min(1.6, k));
        }

        string TextOf(int code, string name)
        {
            string s = toUnicode == null ? null : toUnicode.Unicode(code);
            if (!string.IsNullOrEmpty(s) && s != "\0") return s;
            s = Encodings.NameToUnicode(name);
            if (s != null) return s;
            if (isTrueType && embedded)
            {
                int u = ((SfntFont)source).CharForGlyph(TrueTypeGlyph(code, name));
                if (u >= 32 && (u < 0xE000 || u > 0xF8FF)) return char.ConvertFromUtf32(u);
            }
            string n = Encodings.WinAnsi[code];
            return n == null || (name != null && name.Length > 0 && !hasBase && symbolic) ? (code >= 32 ? ((char)code).ToString() : null) : Encodings.NameToUnicode(n);
        }

        int NamedGlyph(int code, string name)
        {
            if (name == null || name == ".notdef")
            {
                CffFont c = source as CffFont;
                return c != null && c.IsCid && code < c.GlyphCount ? code : -1;
            }
            int g = source.GlyphByName(name);
            if (g >= 0) return g;
            string alt = name == "nbspace" || name == "nonbreakingspace" ? "space" : name == "sfthyphen" || name == "softhyphen" ? "hyphen" : name == "mu" ? "mu1" : name == "mu1" ? "mu" : name == "Delta" ? "increment" : name == "increment" ? "Delta" : name == "Omega" ? "Ohm" : name == "Ohm" ? "Omega" : name == "fraction1" ? "fraction" : null;
            if (alt != null && (g = source.GlyphByName(alt)) >= 0) return g;
            // The same character under another spelling, e.g. "uni0041" for "A".
            int cp = Encodings.NameToCodePoint(name);
            if (cp > 0 && (g = source.GlyphByName("uni" + cp.ToString("X4"))) >= 0) return g;
            var cid = source as CffFont;
            if (cid != null && cid.IsCid) return code < cid.GlyphCount ? code : -1;
            if (cid != null && cid.Encoding[code] > 0 && !hasEncoding) return cid.Encoding[code];
            // Names like "g12", "cid34", "G05" refer to glyph numbers in some generators.
            return name == "space" ? -1 : 0;
        }

        int TrueTypeGlyph(int code, string name)
        {
            var f = (SfntFont)source; int g;
            CharMap ms = f.Map(3, 1) ?? f.Map(3, 10) ?? f.Map(0, 3) ?? f.Map(0, 4) ?? f.Map(0, 1) ?? f.Map(0, 0), sym = f.Map(3, 0), mac = f.Map(1, 0);
            if (sym != null && f.Map(3, 1) == null && (g = Coded(sym, code)) != 0) return g;
            if (name != null && name != ".notdef" && (hasBase || !symbolic || names[code] != null && hasEncoding))
            {
                int u = Encodings.NameToCodePoint(name);
                if (ms != null && u != 0 && (g = ms[u]) != 0) return g;
                if (ms != null && u == 0xA0 && (g = ms[32]) != 0) return g;
                if (ms != null && u == 0xAD && (g = ms[45]) != 0) return g;
                int mc = Encodings.MacCode(name);
                if (mac != null && mc >= 0 && (g = mac[mc]) != 0) return g;
                g = f.GlyphByName(name);
                if (g > 0) return g;
                if (sym != null && u != 0 && (g = Coded(sym, u)) != 0) return g;
            }
            if (sym != null && (g = Coded(sym, code)) != 0) return g;
            if (mac != null && (g = mac[code]) != 0) return g;
            if (ms != null)
            {
                int u = Encodings.NameToCodePoint(Encodings.WinAnsi[code] ?? "");
                if (u != 0 && (g = ms[u]) != 0) return g;
                if ((g = ms[code]) != 0) return g;
                if ((g = ms[0xF000 + code]) != 0) return g;
            }
            if (!f.HasCmap) { if (name != null && (g = f.GlyphByName(name)) > 0) return g; return code < f.GlyphCount ? code : 0; }
            return 0;
        }

        static int Coded(CharMap m, int code)
        {
            int g = m[code];
            if (g == 0 && code < 256) { g = m[0xF000 + code]; if (g == 0) g = m[0xF100 + code]; if (g == 0) g = m[0xF200 + code]; }
            return g;
        }

        int SubstituteGlyph(PdfGlyph g, int code, string name)
        {
            var f = (SfntFont)source;
            if (f.IsSymbol) { int s = Coded(f.Map(3, 0), code); if (s != 0) return s; }
            // For drawing, the glyph name says more than a ToUnicode entry that may hold several characters.
            int cp = Encodings.NameToCodePoint(name);
            if (cp == 0 && !string.IsNullOrEmpty(g.Text)) cp = char.ConvertToUtf32(g.Text, 0);
            return Lookup(g, f, cp);
        }

        int Lookup(PdfGlyph g, SfntFont f, int cp)
        {
            if (cp == 0) return -1;
            if (cp == 0xA0 || cp == 0x2002 || cp == 0x2003 || cp == 0x3000) return -1;
            if (cp == 0xAD) cp = 0x2D;
            int gid = f.GlyphForChar(cp);
            if (gid != 0) return gid;
            if (cp <= 32) return -1;
            FontFace alt = SystemFonts.ForChar(cp, cjkHint);
            if (alt == null || alt.Font == null) return 0;
            g.Source = alt.Font;
            return alt.Font.GlyphForChar(cp);
        }

        // ------------------------------------------------------------------ Type 3

        void InitType3(PdfDict d)
        {
            Type3 = true;
            FontMatrix = PdfArray.Matrix(d.Arr("FontMatrix"));
            Resources = d.Dict("Resources");
            PdfDict enc = d.Dict("Encoding"); PdfArray diff = enc == null ? null : enc.Arr("Differences");
            if (diff != null)
            {
                int c = 0;
                for (int i = 0; i < diff.Count; i++)
                {
                    object o = diff[i];
                    if (o is double) c = (int)(double)o;
                    else if (o is PdfName && c >= 0 && c < 256) names[c++] = ((PdfName)o).V;
                }
            }
            hasEncoding = true;
            PdfArray w = d.Arr("Widths");
            widths = w == null ? new double[0] : w.Numbers(); firstChar = d.Int("FirstChar", 0);
            ReadDescriptor(d.Dict("FontDescriptor"));
            PdfArray bb = d.Arr("FontBBox");
            if (bb != null && bb.Count >= 4)
            {
                double y0 = bb.Num(1, 0) * FontMatrix.D, y1 = bb.Num(3, 0) * FontMatrix.D;
                double hi = Math.Max(y0, y1), lo = Math.Min(y0, y1);
                if (hi > 0.05 && hi < 5) { Ascent = hi; Descent = Math.Max(0, -lo); }
            }
        }

        PdfGlyph Type3Glyph(int code)
        {
            var g = new PdfGlyph { Code = code, WordSpace = code == 32 };
            int i = code - firstChar;
            double w = i >= 0 && i < widths.Length ? widths[i] : 0;
            g.Width = w * FontMatrix.A;
            if (FontMatrix.A == 0) g.Width = w * Math.Abs(FontMatrix.B);
            PdfDict procs = Dict.Dict("CharProcs");
            if (procs != null && names[code] != null) g.Proc = procs[names[code]] as PdfStream;
            g.Blank = g.Proc == null;
            string s = toUnicode == null ? null : toUnicode.Unicode(code);
            g.Text = s ?? Encodings.NameToUnicode(names[code]) ?? (toUnicode == null && code >= 32 && code < 127 ? ((char)code).ToString() : null);
            return g;
        }

        // ------------------------------------------------------------------ composite fonts

        void InitComposite(PdfDict d)
        {
            composite = true;
            PdfArray da = d.Arr("DescendantFonts");
            PdfDict c = da != null ? da.Dict(0) : d.Dict("DescendantFonts");
            if (c == null) c = d;
            encoding = CMap.Load(d["Encoding"]) ?? new CMap { Identity = true };
            Vertical = encoding.Vertical;
            PdfDict si = c.Dict("CIDSystemInfo");
            if (si != null) ordering = si.Str("Ordering") ?? "";
            PdfDict desc = c.Dict("FontDescriptor");
            ReadDescriptor(desc);
            int flags = desc == null ? 0 : desc.Int("Flags", 0);
            source = Embedded(desc); embedded = source != null;
            cidTrueType = c.Name("Subtype") == "CIDFontType2";
            PdfStream map = c.Stream("CIDToGIDMap");
            if (map != null) cidToGid = map.Decode();
            if (!embedded)
            {
                bool serif = (flags & 2) != 0 || baseName.Contains("Min") || baseName.Contains("Ming") || baseName.Contains("Song") || baseName.Contains("Serif") || baseName.Contains("Batang") || baseName.Contains("Myeong");
                cjkHint = ordering == "Japan1" ? serif ? "MS Mincho" : "MS Gothic" : ordering == "GB1" ? serif ? "SimSun" : "SimHei" : ordering == "CNS1" ? "PMingLiU" : ordering == "Korea1" || ordering == "KR" ? serif ? "Batang" : "Dotum" : null;
                if (baseName.Length == 0) baseName = c.Name("BaseFont") ?? "";
                int comma = baseName.IndexOf("-" + (d["Encoding"] is PdfName ? ((PdfName)d["Encoding"]).V : "\0"), StringComparison.Ordinal);
                if (comma > 0) baseName = baseName.Substring(0, comma);
                Substitute(flags);
            }

            defaultWidth = c.Num_("DW", 1000) / 1000;
            cidWidths = new Dictionary<int, double>();
            PdfArray w = c.Arr("W");
            if (w != null)
                for (int i = 0; i < w.Count; )
                {
                    int first = (int)w.Num(i, 0); object n = w[i + 1];
                    var list = n as PdfArray;
                    if (list != null) { for (int k = 0; k < list.Count; k++) cidWidths[first + k] = list.Num(k, 0) / 1000; i += 2; }
                    else
                    {
                        widthRanges.Add(new[] { first, w.Num(i + 1, 0), w.Num(i + 2, 0) / 1000 });
                        i += 3;
                    }
                }
            PdfArray dw2 = c.Arr("DW2");
            if (dw2 != null) { dwY = dw2.Num(0, 880) / 1000; dwW = dw2.Num(1, -1000) / 1000; }
            cidVertical = new Dictionary<int, double[]>();
            PdfArray w2 = c.Arr("W2");
            if (w2 != null && Vertical)
                for (int i = 0; i < w2.Count; )
                {
                    int first = (int)w2.Num(i, 0); var list = w2[i + 1] as PdfArray;
                    if (list != null) { for (int k = 0; k + 2 < list.Count; k += 3) cidVertical[first + k / 3] = new[] { list.Num(k, 0) / 1000, list.Num(k + 1, 0) / 1000, list.Num(k + 2, 0) / 1000 }; i += 2; }
                    else
                    {
                        verticalRanges.Add(new[] { first, w2.Num(i + 1, 0), w2.Num(i + 2, 0) / 1000, w2.Num(i + 3, 0) / 1000, w2.Num(i + 4, 0) / 1000 });
                        i += 5;
                    }
                }
        }

        PdfGlyph CidGlyph(int code, int len)
        {
            int cid = encoding.Cid(code, len);
            var g = new PdfGlyph { Code = code, Source = source, WordSpace = len == 1 && code == 32 };
            string s = toUnicode == null ? null : toUnicode.Unicode(code);
            if (string.IsNullOrEmpty(s) || s == "\0") s = encoding.LegacyText(code, len);
            if (s == null && ordering.Length > 0 && ordering != "Identity") { int u = CMap.CidToUnicode(ordering, cid); if (u != 0) s = char.ConvertFromUtf32(u); }
            if (source == null) g.Blank = true;
            else if (embedded)
            {
                CffFont cff = source as CffFont ?? (source is SfntFont ? ((SfntFont)source).Cff : null);
                if (cff != null) g.Gid = cidToGid != null ? MapGid(cid) : cff.IsCid ? cff.GlyphByCid(cid) : cid;
                else g.Gid = MapGid(cid);
                if (g.Gid < 0 || g.Gid >= source.GlyphCount) g.Gid = 0;
                var tt = source as SfntFont;
                if (s == null && tt != null && tt.HasCmap) { int u = tt.CharForGlyph(g.Gid); if (u >= 32 && (u < 0xE000 || u > 0xF8FF)) s = char.ConvertFromUtf32(u); }
                if (g.Gid == 0 && (cid == 0 || string.IsNullOrWhiteSpace(s))) g.Blank = cid != 0 || s != null;
            }
            else
            {
                var f = (SfntFont)source;
                if (s != null) { g.Gid = Lookup(g, f, char.ConvertToUtf32(s, 0)); if (Vertical && g.Gid > 0 && g.Source == source) g.Gid = f.Substitute("vert", g.Gid); }
                else g.Gid = exactSubstitute && cidTrueType && cid < f.GlyphCount ? MapGid(cid) : 0;
                if (g.Gid <= 0) g.Blank = true;
            }
            g.Text = s;
            double w; double[] r;
            g.Width = cidWidths.TryGetValue(cid, out w) ? w : (r = Range(widthRanges, cid)) != null ? r[2] : defaultWidth;
            if (!embedded && !g.Blank && !Vertical && !exactSubstitute) Fit(g);
            double[] v;
            if (cidVertical.TryGetValue(cid, out v)) { g.WY = v[0]; g.VX = v[1]; g.VY = v[2]; }
            else if ((r = Range(verticalRanges, cid)) != null) { g.WY = r[2]; g.VX = r[3]; g.VY = r[4]; }
            else { g.WY = dwW; g.VX = g.Width / 2; g.VY = dwY; }
            return g;
        }

        static double[] Range(List<double[]> l, int cid) { for (int i = l.Count - 1; i >= 0; i--) if (cid >= l[i][0] && cid <= l[i][1]) return l[i]; return null; }

        int MapGid(int cid)
        {
            if (cidToGid == null) return cid;
            return cid * 2 + 1 < cidToGid.Length ? (cidToGid[cid * 2] << 8) | cidToGid[cid * 2 + 1] : 0;
        }

        // ------------------------------------------------------------------ use

        /// <summary>Takes the next character from a string.</summary>
        public PdfGlyph Next(byte[] s, ref int p)
        {
            int len = 1, code = composite ? encoding.Next(s, ref p, out len) : s[p++];
            long key = ((long)len << 32) | (uint)code;
            PdfGlyph g;
            if (glyphs.TryGetValue(key, out g)) return g;
            try { g = Type3 ? Type3Glyph(code) : composite ? CidGlyph(code, len) : SimpleGlyph(code); }
            catch (IndexOutOfRangeException) { g = new PdfGlyph { Code = code, Blank = true }; }
            catch (ArgumentException) { g = new PdfGlyph { Code = code, Blank = true }; }
            glyphs[key] = g;
            return g;
        }

        static readonly PathData Nothing = new PathData();

        /// <summary>Outline of a glyph in text space units (y up).</summary>
        public PathData Outline(PdfGlyph g)
        {
            if (g.Path != null) return g.Path;
            if (g.Blank || g.Source == null) return g.Path = Nothing;
            PathData p;
            try
            {
                Mat m = g.Source.GlyphMatrix(g.Gid);
                if (FakeItalic) m = m.Mul(new Mat(1, 0, 0.21, 1, 0, 0));
                if (g.StretchX != 1 || g.ShiftX != 0) m = m.Mul(new Mat(g.StretchX, 0, 0, 1, g.ShiftX, 0));
                p = g.Source.Outline(g.Gid).Transform(m);
            }
            catch (IndexOutOfRangeException) { p = Nothing; }
            return g.Path = p;
        }
    }
}
