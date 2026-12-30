using System;
using System.Collections.Generic;
using System.Text;

namespace TriView
{
    /// <summary>A font program that can hand out glyph outlines (y axis pointing up).</summary>
    interface IGlyphSource
    {
        int GlyphCount { get; }
        /// <summary>Outline in glyph space; multiply by <see cref="GlyphMatrix"/> to get a 1-unit em.</summary>
        PathData Outline(int gid);
        Mat GlyphMatrix(int gid);
        /// <summary>Glyph index for a PostScript glyph name, or -1.</summary>
        int GlyphByName(string name);
        /// <summary>Advance width in em units, or -1 when unknown.</summary>
        double Advance(int gid);
    }

    /// <summary>Character code to glyph index table.</summary>
    sealed class CharMap
    {
        readonly ushort[] bmp = new ushort[65536];
        List<uint[]> high;                       // start, end, first glyph
        public int Count;

        public int this[int cp]
        {
            get
            {
                if (cp < 0) return 0;
                if (cp < 65536) return bmp[cp];
                if (high != null)
                    foreach (uint[] g in high) if (cp >= g[0] && cp <= g[1]) return (int)(g[2] + (uint)cp - g[0]);
                return 0;
            }
        }

        public void Set(int cp, int gid)
        {
            if (cp < 0 || gid <= 0 || gid > 65535) return;
            if (cp < 65536) { if (bmp[cp] == 0) Count++; bmp[cp] = (ushort)gid; }
            else AddHigh((uint)cp, (uint)cp, (uint)gid);
        }

        public void AddHigh(uint start, uint end, uint gid)
        {
            if (high == null) high = new List<uint[]>();
            high.Add(new[] { start, end, gid });
            Count++;
        }

        public IEnumerable<KeyValuePair<int, int>> Pairs()
        {
            for (int i = 0; i < 65536; i++) if (bmp[i] != 0) yield return new KeyValuePair<int, int>(i, bmp[i]);
            if (high != null)
                foreach (uint[] g in high)
                    for (uint c = g[0]; c <= g[1] && c - g[0] < 70000; c++) yield return new KeyValuePair<int, int>((int)c, (int)(g[2] + c - g[0]));
        }
    }

    /// <summary>One layer of a coloured glyph such as an emoji.</summary>
    struct ColorLayer { public int Glyph; public bool Foreground; public byte R, G, B, A; }

    /// <summary>TrueType / OpenType font file reader.</summary>
    sealed class SfntFont : IGlyphSource
    {
        struct Table { public int Off, Len; }

        readonly byte[] d;
        readonly Dictionary<string, Table> tables = new Dictionary<string, Table>();
        readonly Dictionary<int, CharMap> cmaps = new Dictionary<int, CharMap>();   // platform << 16 | encoding
        int locaFormat, numHMetrics;
        Table glyf, loca, hmtx;
        CffFont cff;
        Dictionary<string, int> postNames;
        string[] postList;

        public int UnitsPerEm = 1000, GlyphCount_;
        public int HheaAscent, HheaDescent, HheaLineGap;
        public bool HasOs2; public int WinAscent, WinDescent, TypoAscent, TypoDescent, TypoLineGap, FsSelection, Weight = 400, XHeight, CapHeight, StrikeSize, StrikePos;
        public uint CodePages;
        public int UnderlinePos, UnderlineThickness, MacStyle;
        public double ItalicAngle;

        public int GlyphCount { get { return GlyphCount_; } }

        /// <summary>A copy of one of the font's tables, null when it is missing.</summary>
        public byte[] Raw(string tag)
        {
            Table t; if (!tables.TryGetValue(tag, out t) || t.Len <= 0) return null;
            var r = new byte[t.Len]; Buffer.BlockCopy(d, t.Off, r, 0, t.Len); return r;
        }
        public CffFont Cff { get { return cff; } }
        public bool HasGlyf { get { return glyf.Len > 0 && loca.Len > 0; } }
        public bool HasCmap { get { return cmaps.Count > 0; } }

        public SfntFont(byte[] data, int face)
        {
            d = data;
            int off = 0;
            if (Tag(0) == "ttcf")
            {
                int n = (int)U32(8);
                if (face < 0 || face >= n) face = 0;
                off = (int)U32(12 + 4 * face);
            }
            int count = U16(off + 4);
            for (int i = 0; i < count; i++)
            {
                int p = off + 12 + i * 16;
                if (p + 16 > d.Length) break;
                long to = U32(p + 8), tl = U32(p + 12);
                if (to >= d.Length) continue;
                if (to + tl > d.Length) tl = d.Length - to;
                string tag = Tag(p);
                if (!tables.ContainsKey(tag)) tables[tag] = new Table { Off = (int)to, Len = (int)tl };
            }
            Table t;
            if (tables.TryGetValue("head", out t) && t.Len >= 52)
            {
                UnitsPerEm = U16(t.Off + 18); if (UnitsPerEm < 16 || UnitsPerEm > 16384) UnitsPerEm = 1000;
                MacStyle = U16(t.Off + 44);
                locaFormat = S16(t.Off + 50);
            }
            if (tables.TryGetValue("maxp", out t) && t.Len >= 6) GlyphCount_ = U16(t.Off + 4);
            if (tables.TryGetValue("hhea", out t) && t.Len >= 36)
            {
                HheaAscent = S16(t.Off + 4); HheaDescent = S16(t.Off + 6); HheaLineGap = S16(t.Off + 8);
                numHMetrics = U16(t.Off + 34);
            }
            tables.TryGetValue("hmtx", out hmtx);
            tables.TryGetValue("glyf", out glyf);
            tables.TryGetValue("loca", out loca);
            if (loca.Len > 0)
            {
                // A wrong format flag shows up as an impossible table size.
                int entries = GlyphCount_ + 1;
                if (locaFormat == 0 && loca.Len >= entries * 4 && LocaBad(0)) locaFormat = 1;
                else if (locaFormat != 0 && loca.Len < entries * 4 && loca.Len >= entries * 2) locaFormat = 0;
                if (GlyphCount_ == 0) GlyphCount_ = loca.Len / (locaFormat == 0 ? 2 : 4) - 1;
            }
            if (tables.TryGetValue("OS/2", out t) && t.Len >= 78)
            {
                HasOs2 = true;
                Weight = U16(t.Off + 4); StrikeSize = S16(t.Off + 26); StrikePos = S16(t.Off + 28);
                FsSelection = U16(t.Off + 62);
                TypoAscent = S16(t.Off + 68); TypoDescent = S16(t.Off + 70); TypoLineGap = S16(t.Off + 72);
                WinAscent = U16(t.Off + 74); WinDescent = U16(t.Off + 76);
                if (t.Len >= 82) CodePages = U32(t.Off + 78);
                if (t.Len >= 90) { XHeight = S16(t.Off + 86); CapHeight = S16(t.Off + 88); }
            }
            if (tables.TryGetValue("post", out t) && t.Len >= 12)
            {
                ItalicAngle = (int)U32(t.Off + 4) / 65536.0;
                UnderlinePos = S16(t.Off + 8); UnderlineThickness = S16(t.Off + 10);
            }
            if (tables.TryGetValue("cmap", out t)) try { ReadCmap(t); } catch (IndexOutOfRangeException) { }
            if (glyf.Len == 0 && tables.TryGetValue("CFF ", out t))
            {
                var c = new byte[t.Len];
                Buffer.BlockCopy(d, t.Off, c, 0, t.Len);
                cff = new CffFont(c);
                if (GlyphCount_ == 0) GlyphCount_ = cff.GlyphCount;
            }
        }

        int U16(int p) { return p + 1 < d.Length && p >= 0 ? (d[p] << 8) | d[p + 1] : 0; }
        int S16(int p) { return (short)U16(p); }
        uint U32(int p) { return ((uint)U16(p) << 16) | (uint)U16(p + 2); }
        string Tag(int p) { return p + 4 <= d.Length ? Encoding.ASCII.GetString(d, p, 4) : ""; }

        bool LocaBad(int format)
        {
            int prev = 0;
            for (int i = 0; i <= Math.Min(GlyphCount_, 200); i++)
            {
                int o = format == 0 ? U16(loca.Off + i * 2) * 2 : (int)U32(loca.Off + i * 4);
                if (o < prev || o > glyf.Len + 4) return true;
                prev = o;
            }
            return false;
        }

        // ------------------------------------------------------------------ cmap

        void ReadCmap(Table t)
        {
            int n = U16(t.Off + 2);
            for (int i = 0; i < n; i++)
            {
                int pid = U16(t.Off + 4 + i * 8), eid = U16(t.Off + 6 + i * 8);
                long so = U32(t.Off + 8 + i * 8);
                if (so + 4 > d.Length - t.Off) continue;
                int key = (pid << 16) | eid;
                if (cmaps.ContainsKey(key)) continue;
                CharMap m = ReadSubtable(t.Off + (int)so);
                if (m != null) cmaps[key] = m;
            }
        }

        CharMap ReadSubtable(int p)
        {
            var m = new CharMap();
            int format = U16(p);
            switch (format)
            {
                case 0:
                    for (int i = 0; i < 256 && p + 6 + i < d.Length; i++) m.Set(i, d[p + 6 + i]);
                    return m;
                case 2:
                    {
                        for (int hi = 0; hi < 256; hi++)
                        {
                            int k = U16(p + 6 + hi * 2) / 8;
                            int sh = p + 518 + k * 8;
                            int first = U16(sh), cnt = U16(sh + 2), delta = S16(sh + 4), ro = U16(sh + 6);
                            if (k == 0)
                            {
                                if (hi < first || hi >= first + cnt) continue;
                                int g = U16(sh + 6 + ro + (hi - first) * 2);
                                if (g != 0) m.Set(hi, (g + delta) & 0xFFFF);
                                continue;
                            }
                            for (int j = 0; j < cnt; j++)
                            {
                                int g = U16(sh + 6 + ro + j * 2);
                                if (g != 0) m.Set((hi << 8) | (first + j), (g + delta) & 0xFFFF);
                            }
                        }
                        return m;
                    }
                case 4:
                    {
                        int seg = U16(p + 6) / 2;
                        int endP = p + 14, startP = endP + seg * 2 + 2, deltaP = startP + seg * 2, roP = deltaP + seg * 2;
                        for (int i = 0; i < seg; i++)
                        {
                            int e = U16(endP + i * 2), s = U16(startP + i * 2), delta = U16(deltaP + i * 2), ro = U16(roP + i * 2);
                            if (s > e) continue;
                            for (int c = s; c <= e; c++)
                            {
                                if (c == 0xFFFF) break;
                                int g;
                                if (ro == 0 || ro == 0xFFFF) g = (c + delta) & 0xFFFF;
                                else
                                {
                                    g = U16(roP + i * 2 + ro + (c - s) * 2);
                                    if (g != 0) g = (g + delta) & 0xFFFF;
                                }
                                m.Set(c, g);
                            }
                        }
                        return m;
                    }
                case 6:
                    {
                        int first = U16(p + 6), cnt = U16(p + 8);
                        for (int i = 0; i < cnt; i++) m.Set(first + i, U16(p + 10 + i * 2));
                        return m;
                    }
                case 10:
                    {
                        uint first = U32(p + 12), cnt = U32(p + 16);
                        for (uint i = 0; i < cnt && i < 65536; i++) m.Set((int)(first + i), U16(p + 20 + (int)i * 2));
                        return m;
                    }
                case 12:
                case 13:
                    {
                        uint groups = U32(p + 12);
                        for (uint i = 0; i < groups && p + 16 + (int)i * 12 + 12 <= d.Length; i++)
                        {
                            uint s = U32(p + 16 + (int)i * 12), e = U32(p + 20 + (int)i * 12), g = U32(p + 24 + (int)i * 12);
                            if (e < s || e > 0x10FFFF) continue;
                            for (uint c = s; c <= e && c < 65536; c++) m.Set((int)c, (int)(format == 12 ? g + c - s : g));
                            if (e >= 65536)
                            {
                                uint hs = Math.Max(s, 65536);
                                if (format == 12) m.AddHigh(hs, e, g + hs - s);
                            }
                        }
                        return m;
                    }
            }
            return null;
        }

        /// <summary>A specific cmap subtable, or null.</summary>
        public CharMap Map(int platform, int encoding)
        {
            CharMap m;
            return cmaps.TryGetValue((platform << 16) | encoding, out m) ? m : null;
        }

        CharMap unicode; bool unicodeDone;

        /// <summary>The best Unicode cmap of the font, or null.</summary>
        public CharMap Unicode
        {
            get
            {
                if (!unicodeDone)
                {
                    unicode = Map(3, 10) ?? Map(0, 6) ?? Map(0, 4) ?? Map(3, 1) ?? Map(0, 3) ?? Map(0, 2) ?? Map(0, 1) ?? Map(0, 0);
                    unicodeDone = true;
                }
                return unicode;
            }
        }

        /// <summary>True when the font only has a Microsoft "symbol" character map.</summary>
        public bool IsSymbol { get { return Map(3, 0) != null && Map(3, 1) == null && Map(3, 10) == null; } }

        /// <summary>Glyph for a Unicode character; symbol fonts also accept plain 8 bit codes.</summary>
        public int GlyphForChar(int cp)
        {
            CharMap s = Map(3, 0);
            if (s != null && IsSymbol)
            {
                int g = s[cp];
                if (g == 0 && cp < 256) g = s[0xF000 + cp];
                if (g != 0) return g;
            }
            CharMap u = Unicode;
            return u == null ? 0 : u[cp];
        }

        Dictionary<int, int> reverse;

        /// <summary>Unicode value of a glyph according to the font's own cmap, or 0.</summary>
        public int CharForGlyph(int gid)
        {
            if (reverse == null)
            {
                var r = new Dictionary<int, int>();
                if (Unicode != null)
                    foreach (var kv in Unicode.Pairs())
                        if (!r.ContainsKey(kv.Value)) r[kv.Value] = kv.Key;
                reverse = r;
            }
            int c;
            return reverse.TryGetValue(gid, out c) ? c : 0;
        }

        // ------------------------------------------------------------------ colour glyphs (COLR version 0)

        Dictionary<int, ColorLayer[]> colors; bool colorsRead;

        public bool HasColorGlyphs { get { return tables.ContainsKey("COLR") && tables.ContainsKey("CPAL"); } }

        /// <summary>The coloured layers that make up a glyph, bottom first, or null for ordinary glyphs.</summary>
        public ColorLayer[] ColorLayers(int gid)
        {
            lock (cmaps)
            {
                if (!colorsRead) { colorsRead = true; colors = new Dictionary<int, ColorLayer[]>(); try { ReadColors(); } catch (IndexOutOfRangeException) { } }
                ColorLayer[] l;
                return colors.TryGetValue(gid, out l) ? l : null;
            }
        }

        void ReadColors()
        {
            Table c, p;
            if (!tables.TryGetValue("COLR", out c) || !tables.TryGetValue("CPAL", out p) || c.Len < 14 || p.Len < 12) return;
            int count = U16(c.Off + 2), bases = c.Off + (int)U32(c.Off + 4), layers = c.Off + (int)U32(c.Off + 8), layerCount = U16(c.Off + 12);
            int entries = U16(p.Off + 2), records = p.Off + (int)U32(p.Off + 8), first = U16(p.Off + 12);
            for (int i = 0; i < count; i++)
            {
                int g = U16(bases + 6 * i), at = U16(bases + 6 * i + 2), n = U16(bases + 6 * i + 4);
                if (at + n > layerCount || n == 0) continue;
                var l = new ColorLayer[n];
                for (int k = 0; k < n; k++)
                {
                    int e = layers + 4 * (at + k), pal = U16(e + 2);
                    l[k].Glyph = U16(e);
                    if (pal == 0xFFFF || pal >= entries) { l[k].Foreground = true; continue; }
                    int q = records + 4 * (first + pal);
                    l[k].B = d[q]; l[k].G = d[q + 1]; l[k].R = d[q + 2]; l[k].A = d[q + 3];
                }
                colors[g] = l;
            }
        }

        // ------------------------------------------------------------------ metrics

        public int AdvanceUnits(int gid)
        {
            if (numHMetrics == 0 || hmtx.Len < 4) return 0;
            if (gid >= numHMetrics) gid = numHMetrics - 1;
            int p = gid * 4;
            return p + 2 <= hmtx.Len ? U16(hmtx.Off + p) : 0;
        }

        public double Advance(int gid)
        {
            if (numHMetrics == 0 || hmtx.Len < 4) return cff != null ? cff.Advance(gid) : -1;
            return AdvanceUnits(gid) / (double)UnitsPerEm;
        }

        public Mat GlyphMatrix(int gid)
        {
            if (cff != null) return cff.GlyphMatrix(gid);
            return Mat.Scale(1.0 / UnitsPerEm, 1.0 / UnitsPerEm);
        }

        // ------------------------------------------------------------------ names

        /// <summary>All strings stored under a name id, one per language.</summary>
        public List<string> Names(int id)
        {
            var r = new List<string>();
            Table t;
            if (!tables.TryGetValue("name", out t)) return r;
            int n = U16(t.Off + 2), so = t.Off + U16(t.Off + 4);
            for (int i = 0; i < n; i++)
            {
                int p = t.Off + 6 + i * 12;
                if (U16(p + 6) != id) continue;
                int pid = U16(p), len = U16(p + 8), o = so + U16(p + 10);
                if (o + len > d.Length) continue;
                string s = pid == 1 ? Encoding.GetEncoding(1252).GetString(d, o, len) : Encoding.BigEndianUnicode.GetString(d, o, len);
                s = s.Trim('\0', ' ');
                if (s.Length > 0 && !r.Contains(s)) r.Add(s);
            }
            return r;
        }

        void ReadPost()
        {
            postNames = new Dictionary<string, int>();
            postList = new string[GlyphCount_];
            Table t;
            if (!tables.TryGetValue("post", out t) || t.Len < 32) return;
            uint fmt = U32(t.Off);
            if (fmt == 0x00010000)
            {
                for (int i = 0; i < 258 && i < GlyphCount_; i++) AddPost(i, Encodings.MacGlyphs[i]);
            }
            else if (fmt == 0x00020000)
            {
                int n = Math.Min(U16(t.Off + 32), GlyphCount_), p = t.Off + 34 + U16(t.Off + 32) * 2, end = t.Off + t.Len;
                var names = new List<string>();
                while (p < end)
                {
                    int l = d[p++];
                    if (p + l > end) break;
                    names.Add(Encoding.ASCII.GetString(d, p, l));
                    p += l;
                }
                for (int i = 0; i < n; i++)
                {
                    int k = U16(t.Off + 34 + i * 2);
                    if (k < 258) AddPost(i, Encodings.MacGlyphs[k]);
                    else if (k - 258 < names.Count) AddPost(i, names[k - 258]);
                }
            }
        }

        void AddPost(int gid, string name)
        {
            postList[gid] = name;
            if (!postNames.ContainsKey(name)) postNames[name] = gid;
        }

        public int GlyphByName(string name)
        {
            if (cff != null && !cff.IsCid) return cff.GlyphByName(name);
            if (postNames == null) ReadPost();
            int g;
            return postNames.TryGetValue(name, out g) ? g : -1;
        }

        public string NameOfGlyph(int gid)
        {
            if (cff != null) return cff.NameOfGlyph(gid);
            if (postNames == null) ReadPost();
            return gid >= 0 && gid < postList.Length ? postList[gid] : null;
        }

        // ------------------------------------------------------------------ outlines

        public PathData Outline(int gid)
        {
            if (cff != null) return cff.Outline(gid);
            var p = new PathData();
            if (HasGlyf) try { AddGlyph(gid, Mat.Identity, p, 0); } catch (IndexOutOfRangeException) { }
            return p;
        }

        void AddGlyph(int gid, Mat m, PathData path, int depth)
        {
            if (gid < 0 || gid >= GlyphCount_ || depth > 8) return;
            int o0, o1;
            if (locaFormat == 0)
            {
                if (gid * 2 + 4 > loca.Len) return;
                o0 = U16(loca.Off + gid * 2) * 2; o1 = U16(loca.Off + gid * 2 + 2) * 2;
            }
            else
            {
                if (gid * 4 + 8 > loca.Len) return;
                o0 = (int)U32(loca.Off + gid * 4); o1 = (int)U32(loca.Off + gid * 4 + 4);
            }
            if (o1 <= o0 || o0 < 0 || o0 + 10 > glyf.Len) return;
            int p = glyf.Off + o0;
            int contours = S16(p);
            p += 10;
            if (contours < 0)
            {
                while (true)
                {
                    int flags = U16(p), sub = U16(p + 2); p += 4;
                    double dx = 0, dy = 0;
                    if ((flags & 1) != 0)
                    {
                        if ((flags & 2) != 0) { dx = S16(p); dy = S16(p + 2); }
                        p += 4;
                    }
                    else
                    {
                        if ((flags & 2) != 0) { dx = (sbyte)d[p]; dy = (sbyte)d[p + 1]; }
                        p += 2;
                    }
                    double a = 1, b = 0, c = 0, e = 1;
                    if ((flags & 8) != 0) { a = e = S16(p) / 16384.0; p += 2; }
                    else if ((flags & 0x40) != 0) { a = S16(p) / 16384.0; e = S16(p + 2) / 16384.0; p += 4; }
                    else if ((flags & 0x80) != 0) { a = S16(p) / 16384.0; b = S16(p + 2) / 16384.0; c = S16(p + 4) / 16384.0; e = S16(p + 6) / 16384.0; p += 8; }
                    if ((flags & 0x800) != 0) { dx *= Math.Sqrt(a * a + b * b); dy *= Math.Sqrt(c * c + e * e); }
                    AddGlyph(sub, new Mat(a, b, c, e, dx, dy).Mul(m), path, depth + 1);
                    if ((flags & 0x20) == 0) break;
                }
                return;
            }
            if (contours == 0) return;
            var ends = new int[contours];
            for (int i = 0; i < contours; i++) { ends[i] = U16(p); p += 2; }
            int n = ends[contours - 1] + 1;
            p += 2 + U16(p);
            var fl = new byte[n]; var xs = new double[n]; var ys = new double[n];
            for (int i = 0; i < n; )
            {
                byte f = d[p++]; fl[i++] = f;
                if ((f & 8) != 0) for (int r = d[p++]; r > 0 && i < n; r--) fl[i++] = f;
            }
            int v = 0;
            for (int i = 0; i < n; i++)
            {
                if ((fl[i] & 2) != 0) { int dv = d[p++]; v += (fl[i] & 16) != 0 ? dv : -dv; }
                else if ((fl[i] & 16) == 0) { v += S16(p); p += 2; }
                xs[i] = v;
            }
            v = 0;
            for (int i = 0; i < n; i++)
            {
                if ((fl[i] & 4) != 0) { int dv = d[p++]; v += (fl[i] & 32) != 0 ? dv : -dv; }
                else if ((fl[i] & 32) == 0) { v += S16(p); p += 2; }
                ys[i] = v;
            }
            for (int i = 0; i < n; i++) { double x = m.X(xs[i], ys[i]), y = m.Y(xs[i], ys[i]); xs[i] = x; ys[i] = y; }
            int start = 0;
            for (int c = 0; c < contours; c++)
            {
                int end = ends[c], cnt = end - start + 1;
                if (cnt >= 2) AddContour(path, fl, xs, ys, start, cnt);
                start = end + 1;
            }
        }

        static void AddContour(PathData path, byte[] fl, double[] xs, double[] ys, int s, int n)
        {
            double sx, sy; int first;
            if ((fl[s] & 1) != 0) { sx = xs[s]; sy = ys[s]; first = 1; }
            else if ((fl[s + n - 1] & 1) != 0) { sx = xs[s + n - 1]; sy = ys[s + n - 1]; first = 0; n--; }
            else { sx = (xs[s] + xs[s + n - 1]) / 2; sy = (ys[s] + ys[s + n - 1]) / 2; first = 0; }
            path.MoveTo(sx, sy);
            bool pending = false; double cx = 0, cy = 0;
            for (int i = first; i < n; i++)
            {
                double x = xs[s + i], y = ys[s + i];
                if ((fl[s + i] & 1) != 0)
                {
                    if (pending) path.QuadTo(cx, cy, x, y); else path.LineTo(x, y);
                    pending = false;
                }
                else
                {
                    if (pending) path.QuadTo(cx, cy, (cx + x) / 2, (cy + y) / 2);
                    cx = x; cy = y; pending = true;
                }
            }
            if (pending) path.QuadTo(cx, cy, sx, sy);
            path.ClosePath();
        }

        // ------------------------------------------------------------------ kerning

        Dictionary<uint, short> kern; volatile bool kernRead;

        /// <summary>Pair kerning in em units from the kern table or the GPOS "kern" feature.</summary>
        public double Kern(int left, int right)
        {
            if (!kernRead)
                lock (cmaps)
                    if (!kernRead)
                    {
                        kern = new Dictionary<uint, short>();
                        try { ReadGposKern(); } catch (IndexOutOfRangeException) { }
                        if (kern.Count == 0 && classKern == null) try { ReadKernTable(); } catch (IndexOutOfRangeException) { }
                        kernRead = true;
                    }
            short v;
            if (kern.TryGetValue(((uint)left << 16) | (uint)right, out v)) return v / (double)UnitsPerEm;
            if (classKern != null)
                foreach (ClassKern ck in classKern)
                {
                    int c1;
                    if (!ck.First.TryGetValue(left, out c1)) continue;
                    int c2;
                    ck.Second.TryGetValue(right, out c2);
                    return ck.Values[c1 * ck.Count2 + c2] / (double)UnitsPerEm;
                }
            return 0;
        }

        sealed class ClassKern { public Dictionary<int, int> First, Second; public int Count2; public short[] Values; }
        List<ClassKern> classKern;

        void ReadKernTable()
        {
            Table t;
            if (!tables.TryGetValue("kern", out t) || U16(t.Off) != 0) return;
            int n = U16(t.Off + 2), p = t.Off + 4;
            for (int i = 0; i < n; i++)
            {
                int len = U16(p + 2), cov = U16(p + 4);
                if ((cov >> 8) == 0 && (cov & 1) != 0 && (cov & 6) == 0)
                {
                    int pairs = U16(p + 6);
                    for (int k = 0; k < pairs; k++)
                    {
                        int q = p + 14 + k * 6;
                        kern[((uint)U16(q) << 16) | (uint)U16(q + 2)] = (short)U16(q + 4);
                    }
                }
                p += len;
            }
        }

        void ReadGposKern()
        {
            Table t;
            if (!tables.TryGetValue("GPOS", out t) || t.Len < 10) return;
            int feat = t.Off + U16(t.Off + 6), look = t.Off + U16(t.Off + 8);
            var lookups = new List<int>();
            int nf = U16(feat);
            for (int i = 0; i < nf; i++)
            {
                if (Tag(feat + 2 + i * 6) != "kern") continue;
                int f = feat + U16(feat + 2 + i * 6 + 4);
                int nl = U16(f + 2);
                for (int k = 0; k < nl; k++) { int li = U16(f + 4 + k * 2); if (!lookups.Contains(li)) lookups.Add(li); }
            }
            foreach (int li in lookups)
            {
                if (li >= U16(look)) continue;
                int l = look + U16(look + 2 + li * 2);
                int type = U16(l), ns = U16(l + 4);
                for (int s = 0; s < ns; s++)
                {
                    int st = l + U16(l + 6 + s * 2), stype = type;
                    if (type == 9) { stype = U16(st + 2); st += (int)U32(st + 4); }
                    if (stype == 2) ReadPairPos(st);
                }
            }
        }

        static int PopCount(int v) { int c = 0; while (v != 0) { c += v & 1; v >>= 1; } return c; }

        void ReadPairPos(int p)
        {
            int fmt = U16(p), cov = p + U16(p + 2), vf1 = U16(p + 4), vf2 = U16(p + 6);
            if ((vf1 & 4) == 0) return;                              // no horizontal advance adjustment
            int s1 = PopCount(vf1) * 2, s2 = PopCount(vf2) * 2, adv = PopCount(vf1 & 3) * 2;
            List<int> glyphs = Coverage(cov);
            if (fmt == 1)
            {
                int n = U16(p + 8);
                for (int i = 0; i < n && i < glyphs.Count; i++)
                {
                    int set = p + U16(p + 10 + i * 2), m = U16(set);
                    for (int k = 0; k < m; k++)
                    {
                        int q = set + 2 + k * (2 + s1 + s2);
                        uint key = ((uint)glyphs[i] << 16) | (uint)U16(q);
                        if (!kern.ContainsKey(key)) kern[key] = (short)U16(q + 2 + adv);
                    }
                }
            }
            else if (fmt == 2)
            {
                Dictionary<int, int> c1 = Classes(p + U16(p + 8)), c2 = Classes(p + U16(p + 10));
                int n1 = U16(p + 12), n2 = U16(p + 14);
                var ck = new ClassKern { First = new Dictionary<int, int>(), Second = c2, Count2 = n2, Values = new short[n1 * n2] };
                foreach (int g in glyphs) { int c; c1.TryGetValue(g, out c); if (c < n1) ck.First[g] = c; }
                for (int i = 0; i < n1; i++)
                    for (int k = 0; k < n2; k++)
                        ck.Values[i * n2 + k] = (short)U16(p + 16 + (i * n2 + k) * (s1 + s2) + adv);
                var bad = new List<int>();
                foreach (var kv in c2) if (kv.Value >= n2) bad.Add(kv.Key);
                foreach (int g in bad) c2.Remove(g);
                if (classKern == null) classKern = new List<ClassKern>();
                classKern.Add(ck);
            }
        }

        List<int> Coverage(int p)
        {
            var r = new List<int>();
            int fmt = U16(p), n = U16(p + 2);
            if (fmt == 1) for (int i = 0; i < n; i++) r.Add(U16(p + 4 + i * 2));
            else if (fmt == 2)
                for (int i = 0; i < n; i++)
                {
                    int s = U16(p + 4 + i * 6), e = U16(p + 6 + i * 6);
                    for (int g = s; g <= e; g++) r.Add(g);
                }
            return r;
        }

        Dictionary<int, int> Classes(int p)
        {
            var r = new Dictionary<int, int>();
            int fmt = U16(p);
            if (fmt == 1)
            {
                int s = U16(p + 2), n = U16(p + 4);
                for (int i = 0; i < n; i++) r[s + i] = U16(p + 6 + i * 2);
            }
            else if (fmt == 2)
            {
                int n = U16(p + 2);
                for (int i = 0; i < n; i++)
                {
                    int s = U16(p + 4 + i * 6), e = U16(p + 6 + i * 6), c = U16(p + 8 + i * 6);
                    for (int g = s; g <= e; g++) r[g] = c;
                }
            }
            return r;
        }

        /// <summary>First glyph that a single-substitution feature (e.g. "vert") maps to, or the glyph itself.</summary>
        public int Substitute(string feature, int gid)
        {
            Dictionary<int, int> map;
            if (!subst.TryGetValue(feature, out map))
            {
                map = new Dictionary<int, int>();
                try { ReadGsub(feature, map); } catch (IndexOutOfRangeException) { }
                subst[feature] = map;
            }
            int r;
            return map.TryGetValue(gid, out r) ? r : gid;
        }

        readonly Dictionary<string, Dictionary<int, int>> subst = new Dictionary<string, Dictionary<int, int>>();

        void ReadGsub(string feature, Dictionary<int, int> map)
        {
            Table t;
            if (!tables.TryGetValue("GSUB", out t) || t.Len < 10) return;
            int feat = t.Off + U16(t.Off + 6), look = t.Off + U16(t.Off + 8);
            int nf = U16(feat);
            for (int i = 0; i < nf; i++)
            {
                if (Tag(feat + 2 + i * 6) != feature) continue;
                int f = feat + U16(feat + 2 + i * 6 + 4), nl = U16(f + 2);
                for (int k = 0; k < nl; k++)
                {
                    int l = look + U16(look + 2 + U16(f + 4 + k * 2) * 2);
                    int type = U16(l), ns = U16(l + 4);
                    for (int s = 0; s < ns; s++)
                    {
                        int st = l + U16(l + 6 + s * 2), stype = type;
                        if (type == 7) { stype = U16(st + 2); st += (int)U32(st + 4); }
                        if (stype != 1) continue;
                        List<int> cov = Coverage(st + U16(st + 2));
                        int fmt = U16(st);
                        for (int g = 0; g < cov.Count; g++)
                        {
                            int to = fmt == 1 ? (cov[g] + S16(st + 4)) & 0xFFFF : U16(st + 6 + g * 2);
                            if (!map.ContainsKey(cov[g])) map[cov[g]] = to;
                        }
                    }
                }
            }
        }
    }
}
