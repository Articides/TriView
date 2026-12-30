using System;
using System.Collections.Generic;
using System.Text;

namespace TriView
{
    /// <summary>PostScript Type 1 font program (as embedded in PDF FontFile streams, or a PFB file).</summary>
    sealed class Type1Font : IGlyphSource
    {
        readonly List<byte[]> glyphs = new List<byte[]>();
        readonly List<string> names = new List<string>();
        readonly Dictionary<string, int> byName = new Dictionary<string, int>();
        readonly Dictionary<int, byte[]> subrs = new Dictionary<int, byte[]>();
        readonly Mat matrix = new Mat(0.001, 0, 0, 0.001, 0, 0);
        int lenIV = 4;

        /// <summary>Built-in encoding: glyph name per code, null where undefined.</summary>
        public readonly string[] Encoding = new string[256];

        public int GlyphCount { get { return glyphs.Count; } }

        public Type1Font(byte[] data)
        {
            data = StripPfb(data);
            int e = IndexOf(data, "eexec", 0);
            int clearEnd = e < 0 ? data.Length : e;
            string clear = Latin(data, 0, clearEnd);
            ParseMatrix(clear);
            ParseEncoding(clear);
            byte[] priv;
            if (e >= 0)
            {
                int p = e + 5;
                while (p < data.Length && (data[p] == 32 || data[p] == 9 || data[p] == 13 || data[p] == 10)) p++;
                priv = DecryptEexec(data, p);
            }
            else priv = data;
            ParsePrivate(priv);
            if (glyphs.Count == 0) throw new FormatException("Type 1 font without glyphs");
        }

        static string Latin(byte[] b, int s, int e)
        {
            var c = new char[Math.Max(0, e - s)];
            for (int i = 0; i < c.Length; i++) c[i] = (char)b[s + i];
            return new string(c);
        }

        static int IndexOf(byte[] d, string s, int from)
        {
            for (int i = Math.Max(0, from); i + s.Length <= d.Length; i++)
            {
                int k = 0;
                while (k < s.Length && d[i + k] == s[k]) k++;
                if (k == s.Length) return i;
            }
            return -1;
        }

        static byte[] StripPfb(byte[] d)
        {
            if (d.Length < 6 || d[0] != 0x80) return d;
            var o = new List<byte>();
            int p = 0;
            while (p + 6 <= d.Length && d[p] == 0x80 && d[p + 1] != 3)
            {
                int len = d[p + 2] | (d[p + 3] << 8) | (d[p + 4] << 16) | (d[p + 5] << 24);
                p += 6;
                for (int i = 0; i < len && p < d.Length; i++) o.Add(d[p++]);
            }
            return o.ToArray();
        }

        static bool IsHex(byte b) { return (b >= '0' && b <= '9') || (b >= 'a' && b <= 'f') || (b >= 'A' && b <= 'F'); }
        static int HexVal(byte b) { return b <= '9' ? b - '0' : (b | 32) - 'a' + 10; }

        static byte[] DecryptEexec(byte[] d, int p)
        {
            bool hex = p + 4 <= d.Length;
            for (int i = 0; i < 4 && hex; i++) if (!IsHex(d[p + i])) hex = false;
            byte[] src;
            if (hex)
            {
                var l = new List<byte>(); int hi = -1;
                for (; p < d.Length; p++)
                {
                    if (!IsHex(d[p])) { if (d[p] > 32) break; continue; }
                    int v = HexVal(d[p]);
                    if (hi < 0) hi = v; else { l.Add((byte)(hi * 16 + v)); hi = -1; }
                }
                src = l.ToArray();
            }
            else { src = new byte[Math.Max(0, d.Length - p)]; Buffer.BlockCopy(d, p, src, 0, src.Length); }
            return Decrypt(src, 0, src.Length, 55665, 4);
        }

        static byte[] Decrypt(byte[] s, int off, int len, int key, int skip)
        {
            ushort r = (ushort)key;
            var o = new byte[Math.Max(0, len - skip)];
            for (int i = 0; i < len; i++)
            {
                byte c = s[off + i];
                byte v = (byte)(c ^ (r >> 8));
                r = (ushort)((c + r) * 52845 + 22719);
                if (i >= skip) o[i - skip] = v;
            }
            return o;
        }

        void ParseMatrix(string s)
        {
            int i = s.IndexOf("/FontMatrix", StringComparison.Ordinal);
            if (i < 0) return;
            int a = s.IndexOf('[', i), b = a < 0 ? -1 : s.IndexOf(']', a);
            if (a < 0 || b < 0 || a - i > 40) return;
            string[] t = s.Substring(a + 1, b - a - 1).Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (t.Length < 6) return;
            var v = new double[6];
            for (int k = 0; k < 6; k++) v[k] = Num.Parse(t[k], 0);
            if (v[0] == 0 && v[1] == 0) return;
            SetMatrix(new Mat(v[0], v[1], v[2], v[3], v[4], v[5]));
        }

        Mat custom; bool hasCustom;
        void SetMatrix(Mat m) { custom = m; hasCustom = true; }
        public Mat GlyphMatrix(int gid) { return hasCustom ? custom : matrix; }

        void ParseEncoding(string s)
        {
            int i = s.IndexOf("/Encoding", StringComparison.Ordinal);
            if (i < 0) return;
            int j = i + 9;
            while (j < s.Length && s[j] <= ' ') j++;
            if (string.CompareOrdinal(s, j, "StandardEncoding", 0, 16) == 0) { Array.Copy(Encodings.Standard, Encoding, 256); return; }
            int end = s.IndexOf("readonly", j, StringComparison.Ordinal);
            int def = s.IndexOf("\ndef", j, StringComparison.Ordinal);
            if (end < 0 || (def > 0 && def < end)) end = def;
            if (end < 0) end = s.Length;
            // "dup 65 /A put", codes may also be written in other radixes (8#101).
            int p = j;
            while (true)
            {
                p = s.IndexOf("dup", p, StringComparison.Ordinal);
                if (p < 0 || p >= end) break;
                p += 3;
                int q = p; while (q < end && s[q] <= ' ') q++;
                int st = q; while (q < end && s[q] > ' ' && s[q] != '/') q++;
                string num = s.Substring(st, q - st);
                int code;
                int hash = num.IndexOf('#');
                if (hash > 0)
                {
                    int radix;
                    if (!int.TryParse(num.Substring(0, hash), out radix)) continue;
                    code = 0;
                    foreach (char c in num.Substring(hash + 1)) code = code * radix + (char.IsDigit(c) ? c - '0' : (c | 32) - 'a' + 10);
                }
                else if (!int.TryParse(num, out code)) continue;
                while (q < end && s[q] <= ' ') q++;
                if (q >= end || s[q] != '/') continue;
                st = ++q; while (q < end && s[q] > ' ' && s[q] != '/') q++;
                if (code >= 0 && code < 256) Encoding[code] = s.Substring(st, q - st);
                p = q;
            }
        }

        void ParsePrivate(byte[] d)
        {
            int iv = IndexOf(d, "/lenIV", 0);
            if (iv >= 0) { int q = iv + 6; int v; if (ReadInt(d, ref q, out v)) lenIV = v; }
            int cs = IndexOf(d, "/CharStrings", 0);
            int sb = IndexOf(d, "/Subrs", 0);
            if (sb >= 0)
            {
                // dup <index> <length> RD <binary> NP
                int p = sb + 6, limit = cs > sb ? cs : d.Length;
                while (p < limit)
                {
                    p = IndexOf(d, "dup", p);
                    if (p < 0 || p >= limit) break;
                    p += 3;
                    int idx, len;
                    if (!ReadInt(d, ref p, out idx) || !ReadInt(d, ref p, out len)) continue;
                    if (!SkipToken(d, ref p)) break;
                    if (len < 0 || p + len > d.Length) break;
                    subrs[idx] = lenIV >= 0 ? Decrypt(d, p, len, 4330, lenIV) : Sub(d, p, len);
                    p += len;
                    // Binary data may hide the /CharStrings marker found earlier.
                    if (p > limit) { cs = IndexOf(d, "/CharStrings", p); limit = cs > 0 ? cs : d.Length; }
                }
            }
            if (cs < 0) return;
            int c = cs + 12;
            while (c < d.Length)
            {
                while (c < d.Length && d[c] != '/' && !(d[c] == 'e' && c + 3 <= d.Length && d[c + 1] == 'n' && d[c + 2] == 'd')) c++;
                if (c >= d.Length || d[c] != '/') { if (glyphs.Count > 0 || c >= d.Length) break; c += 3; continue; }
                int st = ++c;
                while (c < d.Length && d[c] > 32) c++;
                string name = Latin(d, st, c);
                int len;
                if (!ReadInt(d, ref c, out len)) continue;
                if (!SkipToken(d, ref c)) break;
                if (len < 0 || c + len > d.Length) break;
                byte[] code = lenIV >= 0 ? Decrypt(d, c, len, 4330, lenIV) : Sub(d, c, len);
                c += len;
                if (!byName.ContainsKey(name)) { byName[name] = glyphs.Count; glyphs.Add(code); names.Add(name); }
            }
        }

        static byte[] Sub(byte[] d, int p, int len) { var r = new byte[len]; Buffer.BlockCopy(d, p, r, 0, len); return r; }

        static bool ReadInt(byte[] d, ref int p, out int v)
        {
            v = 0;
            while (p < d.Length && d[p] <= 32) p++;
            bool neg = p < d.Length && d[p] == '-';
            if (neg) p++;
            int s = p;
            while (p < d.Length && d[p] >= '0' && d[p] <= '9' && p - s < 9) v = v * 10 + d[p++] - '0';
            if (neg) v = -v;
            return p > s;
        }

        /// <summary>Skips the RD / -| token and the single blank after it.</summary>
        static bool SkipToken(byte[] d, ref int p)
        {
            while (p < d.Length && d[p] <= 32) p++;
            while (p < d.Length && d[p] > 32) p++;
            p++;
            return p <= d.Length;
        }

        public int GlyphByName(string name) { int g; return byName.TryGetValue(name, out g) ? g : -1; }
        public string NameOfGlyph(int gid) { return gid >= 0 && gid < names.Count ? names[gid] : null; }

        public double Advance(int gid)
        {
            if (gid < 0 || gid >= glyphs.Count) return -1;
            var r = new Runner(this);
            r.Run(glyphs[gid], 0);
            return r.Width * GlyphMatrix(gid).A;
        }

        public PathData Outline(int gid)
        {
            if (gid < 0 || gid >= glyphs.Count) return new PathData();
            var r = new Runner(this);
            r.Run(glyphs[gid], 0);
            r.Finish();
            return r.Path;
        }

        sealed class Runner
        {
            readonly Type1Font f;
            readonly double[] st = new double[64]; int sp;
            readonly double[] ps = new double[64]; int pp;
            readonly List<double> flex = new List<double>();
            public readonly PathData Path = new PathData();
            public double Width;
            double x, y, sbx; bool open, inFlex, ended;

            public Runner(Type1Font font) { f = font; }

            void Push(double v) { if (sp < st.Length) st[sp++] = v; }
            double Pop() { return sp > 0 ? st[--sp] : 0; }

            void Move(double dx, double dy)
            {
                x += dx; y += dy;
                if (inFlex) { flex.Add(x); flex.Add(y); return; }
                if (open) Path.ClosePath();
                Path.MoveTo(x, y); open = true;
            }
            void Line(double dx, double dy) { if (!open) { Path.MoveTo(x, y); open = true; } x += dx; y += dy; Path.LineTo(x, y); }
            void Curve(double a, double b, double c, double d, double e, double g)
            {
                if (!open) { Path.MoveTo(x, y); open = true; }
                double x1 = x + a, y1 = y + b, x2 = x1 + c, y2 = y1 + d;
                x = x2 + e; y = y2 + g;
                Path.CurveTo(x1, y1, x2, y2, x, y);
            }

            public void Finish() { if (open) Path.ClosePath(); open = false; }

            public void Run(byte[] c, int depth)
            {
                if (depth > 12) return;
                int p = 0;
                while (p < c.Length && !ended)
                {
                    int b = c[p++];
                    if (b >= 32)
                    {
                        if (b <= 246) Push(b - 139);
                        else if (b <= 250) { if (p >= c.Length) return; Push((b - 247) * 256 + c[p++] + 108); }
                        else if (b <= 254) { if (p >= c.Length) return; Push(-(b - 251) * 256 - c[p++] - 108); }
                        else
                        {
                            if (p + 4 > c.Length) return;
                            Push((c[p] << 24) | (c[p + 1] << 16) | (c[p + 2] << 8) | c[p + 3]); p += 4;
                        }
                        continue;
                    }
                    switch (b)
                    {
                        case 1: case 3: sp = 0; break;                                   // hstem, vstem
                        case 4: Move(0, Pop()); sp = 0; break;                           // vmoveto
                        case 5: if (sp >= 2) Line(st[0], st[1]); sp = 0; break;          // rlineto
                        case 6: if (sp >= 1) Line(st[0], 0); sp = 0; break;              // hlineto
                        case 7: if (sp >= 1) Line(0, st[0]); sp = 0; break;              // vlineto
                        case 8: if (sp >= 6) Curve(st[0], st[1], st[2], st[3], st[4], st[5]); sp = 0; break;
                        case 9: if (open) Path.ClosePath(); open = false; sp = 0; break; // closepath keeps the current point
                        case 10:
                            {
                                int n = (int)Pop(); byte[] s;
                                if (f.subrs.TryGetValue(n, out s)) Run(s, depth + 1);
                                break;
                            }
                        case 11: return;
                        case 13: if (sp >= 2) { sbx = st[0]; Width = st[1]; x = sbx; y = 0; } sp = 0; break; // hsbw
                        case 14: ended = true; return;
                        case 21: { double dy = Pop(), dx = Pop(); Move(dx, dy); sp = 0; break; }
                        case 22: Move(Pop(), 0); sp = 0; break;
                        case 30: if (sp >= 4) Curve(0, st[0], st[1], st[2], st[3], 0); sp = 0; break;  // vhcurveto
                        case 31: if (sp >= 4) Curve(st[0], 0, st[1], st[2], 0, st[3]); sp = 0; break;  // hvcurveto
                        case 12:
                            if (p >= c.Length) return;
                            Escape(c[p++], depth);
                            break;
                        default: sp = 0; break;
                    }
                }
            }

            void Escape(int op, int depth)
            {
                switch (op)
                {
                    case 6: // seac: asb adx ady bchar achar
                        if (sp >= 5)
                        {
                            double asb = st[0], adx = st[1], ady = st[2]; int bc = (int)st[3], ac = (int)st[4];
                            double w = Width, mySb = sbx;
                            sp = 0;
                            Sub(bc, Mat.Identity, depth);
                            Sub(ac, Mat.Translate(mySb + adx - asb, ady), depth);
                            Width = w;
                        }
                        ended = true; break;
                    case 7: if (sp >= 4) { sbx = st[0]; x = st[0]; y = st[1]; Width = st[2]; } sp = 0; break; // sbw
                    case 12: { double b = Pop(), a = Pop(); Push(b != 0 ? a / b : 0); break; }
                    case 16: // callothersubr
                        {
                            int which = (int)Pop(), n = (int)Pop();
                            if (n < 0 || n > sp) n = sp;
                            if (which == 1 && n == 0) { inFlex = true; flex.Clear(); break; }
                            if (which == 2 && n == 0) break;
                            if (which == 0 && n == 3)
                            {
                                inFlex = false;
                                double ey = Pop(), ex = Pop(); Pop();
                                if (flex.Count >= 14)
                                {
                                    if (!open) { Path.MoveTo(flex[0], flex[1]); open = true; }
                                    Path.CurveTo(flex[2], flex[3], flex[4], flex[5], flex[6], flex[7]);
                                    Path.CurveTo(flex[8], flex[9], flex[10], flex[11], flex[12], flex[13]);
                                    x = flex[12]; y = flex[13];
                                }
                                pp = 0; ps[pp++] = ey; ps[pp++] = ex;
                                break;
                            }
                            if (which == 3 && n == 1) { Pop(); pp = 0; ps[pp++] = 3; break; }
                            pp = 0;
                            for (int i = 0; i < n; i++) if (pp < ps.Length) ps[pp++] = Pop();
                            break;
                        }
                    case 17: Push(pp > 0 ? ps[--pp] : 0); break; // pop
                    case 33: if (sp >= 2) { x = st[0]; y = st[1]; } sp = 0; break; // setcurrentpoint
                    default: sp = 0; break; // dotsection, vstem3, hstem3
                }
            }

            void Sub(int code, Mat m, int depth)
            {
                string name = Encodings.Standard[code & 255];
                int g = name == null ? -1 : f.GlyphByName(name);
                if (g < 0 || depth > 8) return;
                var r = new Runner(f);
                r.Run(f.glyphs[g], depth + 1);
                r.Finish();
                // The accent's own side bearing is already part of its outline.
                Path.Append(r.Path, m);
            }
        }
    }
}
