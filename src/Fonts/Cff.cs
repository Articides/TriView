using System;
using System.Collections.Generic;
using System.Text;

namespace TriView
{
    /// <summary>Compact Font Format (Adobe TN 5176) with a Type 2 charstring interpreter (TN 5177).</summary>
    sealed class CffFont : IGlyphSource
    {
        sealed class Index
        {
            public int Count; public int[] Off; public int DataEnd;
            public int Start(int i) { return Off[i]; }
            public int End(int i) { return Off[i + 1]; }
        }

        sealed class PrivateDict
        {
            public Index Subrs; public double DefaultWidth, NominalWidth;
            public Mat Matrix = Mat.Identity; public bool HasMatrix;
        }

        readonly byte[] d;
        readonly Index globalSubrs, charStrings, strings;
        readonly PrivateDict[] privs;
        readonly byte[] fdSelect;
        readonly int[] charset;                 // glyph -> SID or CID
        static readonly Mat DefaultMatrix = new Mat(0.001, 0, 0, 0.001, 0, 0);
        readonly Mat fontMatrix = DefaultMatrix;
        readonly bool topMatrix;
        Dictionary<string, int> byName;
        Dictionary<int, int> byCid;

        public readonly bool IsCid;
        /// <summary>Built-in encoding, code to glyph index. Null entries are 0.</summary>
        public readonly int[] Encoding = new int[256];

        public int GlyphCount { get { return charStrings == null ? 0 : charStrings.Count; } }

        public CffFont(byte[] data)
        {
            d = data;
            if (d.Length < 4) throw new FormatException("CFF data too short");
            int p = d[2];
            Index names = ReadIndex(p);
            Index tops = ReadIndex(names.DataEnd);
            strings = ReadIndex(tops.DataEnd);
            globalSubrs = ReadIndex(strings.DataEnd);
            if (tops.Count == 0) throw new FormatException("CFF without a font");
            Dictionary<int, double[]> top = ReadDict(tops.Start(0), tops.End(0));
            double[] v;
            IsCid = top.ContainsKey(1230);
            if (top.TryGetValue(1207, out v) && v.Length >= 6 && (v[0] != 0 || v[1] != 0)) { fontMatrix = new Mat(v[0], v[1], v[2], v[3], v[4], v[5]); topMatrix = true; }
            if (!top.TryGetValue(17, out v) || v.Length == 0) throw new FormatException("CFF without glyphs");
            charStrings = ReadIndex((int)v[0]);
            int n = charStrings.Count;

            if (IsCid)
            {
                Index fds = top.TryGetValue(1236, out v) && v.Length > 0 ? ReadIndex((int)v[0]) : new Index { Off = new int[1] };
                privs = new PrivateDict[Math.Max(1, fds.Count)];
                for (int i = 0; i < fds.Count; i++)
                {
                    Dictionary<int, double[]> fd = ReadDict(fds.Start(i), fds.End(i));
                    privs[i] = ReadPrivate(fd);
                    if (fd.TryGetValue(1207, out v) && v.Length >= 6 && (v[0] != 0 || v[1] != 0))
                    {
                        privs[i].Matrix = new Mat(v[0], v[1], v[2], v[3], v[4], v[5]);
                        privs[i].HasMatrix = true;
                    }
                }
                for (int i = 0; i < privs.Length; i++) if (privs[i] == null) privs[i] = new PrivateDict();
                fdSelect = new byte[n];
                if (top.TryGetValue(1237, out v) && v.Length > 0) ReadFdSelect((int)v[0], n);
            }
            else privs = new[] { ReadPrivate(top) };

            charset = ReadCharset(top.TryGetValue(15, out v) && v.Length > 0 ? (int)v[0] : 0, n);
            if (!IsCid) ReadEncoding(top.TryGetValue(16, out v) && v.Length > 0 ? (int)v[0] : 0);
        }

        // ------------------------------------------------------------------ structure

        int U8(int p) { return p >= 0 && p < d.Length ? d[p] : 0; }
        int U16(int p) { return (U8(p) << 8) | U8(p + 1); }

        Index ReadIndex(int p)
        {
            var ix = new Index { Count = U16(p) };
            if (ix.Count == 0 || p + 3 > d.Length) { ix.Count = 0; ix.Off = new int[1]; ix.DataEnd = p + 2; return ix; }
            int size = U8(p + 2);
            if (size < 1 || size > 4) throw new FormatException("bad CFF index");
            ix.Off = new int[ix.Count + 1];
            int bas = p + 3 + (ix.Count + 1) * size - 1;
            int prev = bas + 1;
            for (int i = 0; i <= ix.Count; i++)
            {
                int o = 0;
                for (int k = 0; k < size; k++) o = (o << 8) | U8(p + 3 + i * size + k);
                o += bas;
                if (o < prev || o > d.Length) o = o > d.Length ? d.Length : prev;
                ix.Off[i] = prev = o;
            }
            ix.DataEnd = ix.Off[ix.Count];
            return ix;
        }

        Dictionary<int, double[]> ReadDict(int p, int end)
        {
            var r = new Dictionary<int, double[]>();
            var st = new List<double>();
            while (p < end)
            {
                int b = U8(p++);
                if (b <= 21)
                {
                    int op = b;
                    if (b == 12) op = 1200 + U8(p++);
                    r[op] = st.ToArray();
                    st.Clear();
                }
                else if (b == 28) { st.Add((short)U16(p)); p += 2; }
                else if (b == 29) { st.Add((U16(p) << 16) | U16(p + 2)); p += 4; }
                else if (b == 30)
                {
                    var sb = new StringBuilder(); bool done = false;
                    while (!done && p < end)
                    {
                        int by = U8(p++);
                        for (int k = 4; k >= 0 && !done; k -= 4)
                        {
                            int nib = (by >> k) & 15;
                            if (nib < 10) sb.Append((char)('0' + nib));
                            else if (nib == 10) sb.Append('.');
                            else if (nib == 11) sb.Append('E');
                            else if (nib == 12) sb.Append("E-");
                            else if (nib == 14) sb.Append('-');
                            else if (nib == 15) done = true;
                        }
                    }
                    st.Add(Num.Parse(sb.ToString(), 0));
                }
                else if (b >= 32 && b <= 246) st.Add(b - 139);
                else if (b >= 247 && b <= 250) st.Add((b - 247) * 256 + U8(p++) + 108);
                else if (b >= 251 && b <= 254) st.Add(-(b - 251) * 256 - U8(p++) - 108);
            }
            return r;
        }

        PrivateDict ReadPrivate(Dictionary<int, double[]> dict)
        {
            var pd = new PrivateDict();
            double[] v;
            if (!dict.TryGetValue(18, out v) || v.Length < 2) return pd;
            int size = (int)v[0], off = (int)v[1];
            if (off < 0 || off > d.Length) return pd;
            Dictionary<int, double[]> p = ReadDict(off, Math.Min(d.Length, off + size));
            if (p.TryGetValue(20, out v) && v.Length > 0) pd.DefaultWidth = v[0];
            if (p.TryGetValue(21, out v) && v.Length > 0) pd.NominalWidth = v[0];
            if (p.TryGetValue(19, out v) && v.Length > 0 && v[0] > 0)
                try { pd.Subrs = ReadIndex(off + (int)v[0]); } catch (FormatException) { }
            return pd;
        }

        void ReadFdSelect(int p, int n)
        {
            int fmt = U8(p);
            if (fmt == 0) for (int i = 0; i < n; i++) fdSelect[i] = (byte)U8(p + 1 + i);
            else if (fmt == 3)
            {
                int ranges = U16(p + 1); p += 3;
                for (int i = 0; i < ranges; i++, p += 3)
                {
                    int first = U16(p), fd = U8(p + 2), next = U16(p + 3);
                    for (int g = first; g < next && g < n; g++) fdSelect[g] = (byte)fd;
                }
            }
        }

        int[] ReadCharset(int off, int n)
        {
            var cs = new int[n];
            if (off <= 2 && !IsCid)
            {
                int[] table = off == 0 ? null : off == 1 ? Encodings.CffExpertCharset : Encodings.CffExpertSubsetCharset;
                for (int i = 0; i < n; i++) cs[i] = table == null ? (i < 229 ? i : 0) : (i < table.Length ? table[i] : 0);
                return cs;
            }
            if (off <= 2) { for (int i = 0; i < n; i++) cs[i] = i; return cs; }
            int fmt = U8(off), p = off + 1;
            if (fmt == 0) for (int g = 1; g < n; g++, p += 2) cs[g] = U16(p);
            else
                for (int g = 1; g < n && p < d.Length; )
                {
                    int first = U16(p), left = fmt == 1 ? U8(p + 2) : U16(p + 2);
                    p += fmt == 1 ? 3 : 4;
                    for (int k = 0; k <= left && g < n; k++) cs[g++] = first + k;
                }
            return cs;
        }

        void ReadEncoding(int off)
        {
            if (off == 0 || off == 1)
            {
                string[] names = off == 0 ? Encodings.Standard : Encodings.CffExpert;
                for (int c = 0; c < 256; c++) if (names[c] != null) Encoding[c] = Math.Max(0, GlyphByName(names[c]));
                return;
            }
            int fmt = U8(off), p = off + 1;
            if ((fmt & 0x7F) == 0)
            {
                int n = U8(p++);
                for (int g = 1; g <= n; g++) Encoding[U8(p++)] = g;
            }
            else
            {
                int ranges = U8(p++), g = 1;
                for (int i = 0; i < ranges; i++)
                {
                    int first = U8(p++), left = U8(p++);
                    for (int k = 0; k <= left; k++) if (first + k < 256) Encoding[first + k] = g++;
                }
            }
            if ((fmt & 0x80) != 0)
            {
                int n = U8(p++);
                for (int i = 0; i < n; i++, p += 3)
                {
                    int g = GlyphByName(Sid(U16(p + 1)));
                    if (g > 0) Encoding[U8(p)] = g;
                }
            }
        }

        string Sid(int sid)
        {
            if (sid < Encodings.CffStrings.Length) return Encodings.CffStrings[sid];
            sid -= Encodings.CffStrings.Length;
            if (sid < strings.Count) return System.Text.Encoding.ASCII.GetString(d, strings.Start(sid), strings.End(sid) - strings.Start(sid));
            return ".notdef";
        }

        public string NameOfGlyph(int gid)
        {
            if (IsCid || gid < 0 || gid >= charset.Length) return null;
            return gid == 0 ? ".notdef" : Sid(charset[gid]);
        }

        public int GlyphByName(string name)
        {
            if (IsCid || charset == null) return -1;
            if (byName == null)
            {
                byName = new Dictionary<string, int>();
                for (int g = charset.Length - 1; g >= 0; g--) byName[NameOfGlyph(g)] = g;
            }
            int r;
            return byName.TryGetValue(name, out r) ? r : -1;
        }

        /// <summary>Glyph index of a CID. Fonts that are not CID-keyed use the CID as the glyph index.</summary>
        public int GlyphByCid(int cid)
        {
            if (!IsCid) return cid < GlyphCount ? cid : 0;
            if (byCid == null)
            {
                byCid = new Dictionary<int, int>();
                for (int g = charset.Length - 1; g >= 0; g--) byCid[charset[g]] = g;
            }
            int r;
            return byCid.TryGetValue(cid, out r) ? r : 0;
        }

        PrivateDict Priv(int gid)
        {
            int i = fdSelect != null && gid < fdSelect.Length ? fdSelect[gid] : 0;
            return i < privs.Length && privs[i] != null ? privs[i] : privs[0];
        }

        public Mat GlyphMatrix(int gid)
        {
            PrivateDict p = Priv(gid);
            // A CID font scales in its font dicts, in the top dict, or in both.
            if (p.HasMatrix) return topMatrix ? p.Matrix.Mul(fontMatrix) : p.Matrix;
            return fontMatrix;
        }

        public double Advance(int gid)
        {
            if (gid < 0 || gid >= GlyphCount) return -1;
            var r = new Runner(this, Priv(gid));
            r.Run(charStrings.Start(gid), charStrings.End(gid), 0);
            return r.Width * GlyphMatrix(gid).A;
        }

        public PathData Outline(int gid)
        {
            if (gid < 0 || gid >= GlyphCount) return new PathData();
            var r = new Runner(this, Priv(gid));
            r.Run(charStrings.Start(gid), charStrings.End(gid), 0);
            r.Finish();
            return r.Path;
        }

        // ------------------------------------------------------------------ Type 2 charstrings

        sealed class Runner
        {
            readonly CffFont f; readonly PrivateDict priv; readonly byte[] d;
            readonly double[] st = new double[64]; int sp;
            readonly double[] store = new double[32];
            public readonly PathData Path = new PathData();
            public double Width; bool widthDone, open;
            double x, y; int hints; bool ended;

            public Runner(CffFont font, PrivateDict p) { f = font; priv = p; d = font.d; Width = p.DefaultWidth; }

            void Push(double v) { if (sp < st.Length) st[sp++] = v; }
            double Pop() { return sp > 0 ? st[--sp] : 0; }

            void TakeWidth(bool present)
            {
                if (widthDone) return;
                widthDone = true;
                if (!present || sp == 0) return;
                Width = priv.NominalWidth + st[0];
                for (int i = 1; i < sp; i++) st[i - 1] = st[i];
                sp--;
            }

            void Move(double dx, double dy)
            {
                if (open) Path.ClosePath();
                x += dx; y += dy;
                Path.MoveTo(x, y); open = true;
            }
            void Line(double dx, double dy) { x += dx; y += dy; if (!open) { Path.MoveTo(x - dx, y - dy); open = true; } Path.LineTo(x, y); }
            void Curve(double a, double b, double c, double e, double g, double h)
            {
                if (!open) { Path.MoveTo(x, y); open = true; }
                double x1 = x + a, y1 = y + b, x2 = x1 + c, y2 = y1 + e;
                x = x2 + g; y = y2 + h;
                Path.CurveTo(x1, y1, x2, y2, x, y);
            }

            public void Finish() { if (open) Path.ClosePath(); open = false; }

            public void Run(int p, int end, int depth)
            {
                if (depth > 12) return;
                while (p < end && !ended)
                {
                    int b = d[p++];
                    if (b >= 32)
                    {
                        if (b <= 246) Push(b - 139);
                        else if (b <= 250) Push((b - 247) * 256 + f.U8(p++) + 108);
                        else if (b <= 254) Push(-(b - 251) * 256 - f.U8(p++) - 108);
                        else { Push((short)f.U16(p) + f.U16(p + 2) / 65536.0); p += 4; }
                        continue;
                    }
                    switch (b)
                    {
                        case 28: Push((short)f.U16(p)); p += 2; break;
                        case 1: case 3: case 18: case 23: // stem hints
                            TakeWidth((sp & 1) != 0); hints += sp / 2; sp = 0; break;
                        case 19: case 20: // hintmask, cntrmask
                            TakeWidth((sp & 1) != 0); hints += sp / 2; sp = 0; p += (hints + 7) / 8; break;
                        case 21: TakeWidth(sp > 2); { double dy = Pop(), dx = Pop(); Move(dx, dy); } sp = 0; break;
                        case 22: TakeWidth(sp > 1); Move(Pop(), 0); sp = 0; break;
                        case 4: TakeWidth(sp > 1); Move(0, Pop()); sp = 0; break;
                        case 5: for (int i = 0; i + 1 < sp; i += 2) Line(st[i], st[i + 1]); sp = 0; break;
                        case 6: case 7:
                            { bool h = b == 6; for (int i = 0; i < sp; i++, h = !h) if (h) Line(st[i], 0); else Line(0, st[i]); sp = 0; break; }
                        case 8: for (int i = 0; i + 5 < sp; i += 6) Curve(st[i], st[i + 1], st[i + 2], st[i + 3], st[i + 4], st[i + 5]); sp = 0; break;
                        case 24: // rcurveline
                            {
                                int i = 0;
                                for (; i + 7 < sp; i += 6) Curve(st[i], st[i + 1], st[i + 2], st[i + 3], st[i + 4], st[i + 5]);
                                if (i + 1 < sp) Line(st[i], st[i + 1]);
                                sp = 0; break;
                            }
                        case 25: // rlinecurve
                            {
                                int i = 0;
                                for (; i + 7 < sp; i += 2) Line(st[i], st[i + 1]);
                                if (i + 5 < sp) Curve(st[i], st[i + 1], st[i + 2], st[i + 3], st[i + 4], st[i + 5]);
                                sp = 0; break;
                            }
                        case 26: // vvcurveto
                            {
                                int i = 0; double dx = 0;
                                if ((sp & 1) != 0) dx = st[i++];
                                for (; i + 3 < sp; i += 4) { Curve(dx, st[i], st[i + 1], st[i + 2], 0, st[i + 3]); dx = 0; }
                                sp = 0; break;
                            }
                        case 27: // hhcurveto
                            {
                                int i = 0; double dy = 0;
                                if ((sp & 1) != 0) dy = st[i++];
                                for (; i + 3 < sp; i += 4) { Curve(st[i], dy, st[i + 1], st[i + 2], st[i + 3], 0); dy = 0; }
                                sp = 0; break;
                            }
                        case 30: case 31: // vhcurveto, hvcurveto
                            {
                                bool h = b == 31;
                                for (int i = 0; i + 3 < sp; i += 4, h = !h)
                                {
                                    double last = sp - i == 5 ? st[i + 4] : 0;
                                    if (h) Curve(st[i], 0, st[i + 1], st[i + 2], last, st[i + 3]);
                                    else Curve(0, st[i], st[i + 1], st[i + 2], st[i + 3], last);
                                }
                                sp = 0; break;
                            }
                        case 10: case 29: // callsubr, callgsubr
                            {
                                Index ix = b == 10 ? priv.Subrs : f.globalSubrs;
                                if (ix == null) { Pop(); break; }
                                int bias = ix.Count < 1240 ? 107 : ix.Count < 33900 ? 1131 : 32768;
                                int n = (int)Pop() + bias;
                                if (n >= 0 && n < ix.Count) Run(ix.Start(n), ix.End(n), depth + 1);
                                break;
                            }
                        case 11: return;
                        case 14:
                            TakeWidth(sp == 1 || sp == 5);
                            if (sp >= 4) Accent(st[sp - 4], st[sp - 3], (int)st[sp - 2], (int)st[sp - 1], depth);
                            sp = 0; ended = true; return;
                        case 12: Escape(f.U8(p++)); break;
                        default: sp = 0; break;
                    }
                }
            }

            /// <summary>Accented character built from two StandardEncoding glyphs (deprecated form of endchar).</summary>
            void Accent(double adx, double ady, int bchar, int achar, int depth)
            {
                if (depth > 10) return;
                foreach (int which in new[] { 0, 1 })
                {
                    string name = Encodings.Standard[(which == 0 ? bchar : achar) & 255];
                    int g = name == null ? -1 : f.GlyphByName(name);
                    if (g < 0) continue;
                    var r = new Runner(f, priv);
                    r.Run(f.charStrings.Start(g), f.charStrings.End(g), depth + 1);
                    r.Finish();
                    Finish();
                    Path.Append(r.Path, which == 0 ? Mat.Identity : Mat.Translate(adx, ady));
                }
            }

            void Escape(int op)
            {
                double a, b;
                switch (op)
                {
                    case 34: // hflex
                        if (sp >= 7) { Curve(st[0], 0, st[1], st[2], st[3], 0); Curve(st[4], 0, st[5], -st[2], st[6], 0); }
                        sp = 0; break;
                    case 35: // flex
                        if (sp >= 12) { Curve(st[0], st[1], st[2], st[3], st[4], st[5]); Curve(st[6], st[7], st[8], st[9], st[10], st[11]); }
                        sp = 0; break;
                    case 36: // hflex1
                        if (sp >= 9) { Curve(st[0], st[1], st[2], st[3], st[4], 0); Curve(st[5], 0, st[6], st[7], st[8], -(st[1] + st[3] + st[7])); }
                        sp = 0; break;
                    case 37: // flex1
                        if (sp >= 11)
                        {
                            double dx = st[0] + st[2] + st[4] + st[6] + st[8], dy = st[1] + st[3] + st[5] + st[7] + st[9];
                            Curve(st[0], st[1], st[2], st[3], st[4], st[5]);
                            if (Math.Abs(dx) > Math.Abs(dy)) Curve(st[6], st[7], st[8], st[9], st[10], -dy);
                            else Curve(st[6], st[7], st[8], st[9], -dx, st[10]);
                        }
                        sp = 0; break;
                    case 3: b = Pop(); a = Pop(); Push(a != 0 && b != 0 ? 1 : 0); break;
                    case 4: b = Pop(); a = Pop(); Push(a != 0 || b != 0 ? 1 : 0); break;
                    case 5: Push(Pop() == 0 ? 1 : 0); break;
                    case 9: Push(Math.Abs(Pop())); break;
                    case 10: b = Pop(); a = Pop(); Push(a + b); break;
                    case 11: b = Pop(); a = Pop(); Push(a - b); break;
                    case 12: b = Pop(); a = Pop(); Push(b != 0 ? a / b : 0); break;
                    case 14: Push(-Pop()); break;
                    case 15: b = Pop(); a = Pop(); Push(a == b ? 1 : 0); break;
                    case 18: Pop(); break;
                    case 20: { int i = (int)Pop(); a = Pop(); if (i >= 0 && i < 32) store[i] = a; break; }
                    case 21: { int i = (int)Pop(); Push(i >= 0 && i < 32 ? store[i] : 0); break; }
                    case 22: { double v2 = Pop(), v1 = Pop(); b = Pop(); a = Pop(); Push(v1 <= v2 ? a : b); break; }
                    case 23: Push(0.5); break;
                    case 24: b = Pop(); a = Pop(); Push(a * b); break;
                    case 26: Push(Math.Sqrt(Math.Max(0, Pop()))); break;
                    case 27: a = Pop(); Push(a); Push(a); break;
                    case 28: b = Pop(); a = Pop(); Push(b); Push(a); break;
                    case 29: { int i = (int)Pop(); if (i < 0) i = 0; Push(sp - 1 - i >= 0 ? st[sp - 1 - i] : 0); break; }
                    case 30:
                        {
                            int j = (int)Pop(), n = (int)Pop();
                            if (n > 0 && n <= sp)
                            {
                                var t = new double[n];
                                for (int i = 0; i < n; i++) t[(((i + j) % n) + n) % n] = st[sp - n + i];
                                for (int i = 0; i < n; i++) st[sp - n + i] = t[i];
                            }
                            break;
                        }
                    default: sp = 0; break;
                }
            }
        }
    }
}
