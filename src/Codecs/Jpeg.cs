using System;
using System.Collections.Generic;

namespace TriView
{
    /// <summary>
    /// JPEG decoder (ITU T.81): baseline, extended sequential and progressive Huffman coded images.
    /// Damaged files decode as far as possible.
    /// </summary>
    sealed class JpegDecoder
    {
        sealed class Comp
        {
            public int Id, H, V, Tq, Td, Ta, Pred;
            public int BlocksW, BlocksH;          // padded to whole MCUs
            public int OwnW, OwnH;                // blocks that carry image data, used by non-interleaved scans
            public byte[] Plane; public int Stride;
            public short[] Coef;
        }

        sealed class Huff
        {
            public readonly ushort[] Fast = new ushort[512];          // length << 8 | symbol
            public readonly int[] MaxCode = new int[18], Delta = new int[17];
            public readonly byte[] Values;

            public Huff(byte[] counts, byte[] values)
            {
                Values = values;
                int code = 0, k = 0;
                for (int len = 1; len <= 16; len++)
                {
                    Delta[len] = k - code;
                    for (int i = 0; i < counts[len - 1]; i++, code++, k++)
                    {
                        if (len > 9 || k >= values.Length) continue;
                        int first = code << (9 - len);
                        for (int j = 0; j < 1 << (9 - len) && first + j < 512; j++) Fast[first + j] = (ushort)((len << 8) | values[k]);
                    }
                    MaxCode[len] = code << (16 - len);
                    code <<= 1;
                }
                MaxCode[17] = int.MaxValue;
            }
        }

        static readonly byte[] ZigZag =
        {
            0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
            35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
            63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63, 63
        };

        readonly byte[] d; int pos;
        readonly ushort[][] qt = new ushort[4][];
        readonly Huff[] dc = new Huff[4], ac = new Huff[4];
        readonly List<Comp> comps = new List<Comp>();
        int restart, mcuW, mcuH, hMax, vMax, eobRun;
        bool progressive, adobe; int adobeTransform = -1;
        ulong bits; int nbits, fake;
        readonly int[] block = new int[64];

        public int Width, Height, Components;
        /// <summary>Interleaved samples, one byte per component.</summary>
        public byte[] Data;

        JpegDecoder(byte[] src) { d = src; }

        /// <param name="colorTransform">The PDF ColorTransform entry, or -1 when absent.</param>
        public static JpegDecoder Decode(byte[] src, int colorTransform)
        {
            var j = new JpegDecoder(src);
            j.Parse();
            if (j.comps.Count == 0 || j.Width == 0 || j.Height == 0) throw new FormatException("not a JPEG image");
            j.Finish(colorTransform);
            return j;
        }

        int U16(int p) { return p + 1 < d.Length ? (d[p] << 8) | d[p + 1] : 0; }

        void Parse()
        {
            while (pos + 1 < d.Length && !(d[pos] == 0xFF && d[pos + 1] == 0xD8)) pos++;
            pos += 2;
            while (pos < d.Length)
            {
                if (d[pos] != 0xFF) { pos++; continue; }
                while (pos < d.Length && d[pos] == 0xFF) pos++;
                if (pos >= d.Length) return;
                int m = d[pos++];
                if (m == 0 || m == 1 || (m >= 0xD0 && m <= 0xD8)) continue;
                if (m == 0xD9) return;
                int len = U16(pos), end = Math.Min(d.Length, pos + len), p = pos + 2;
                if (len < 2) continue;
                switch (m)
                {
                    case 0xDB:
                        while (p < end)
                        {
                            int pq = d[p] >> 4, tq = d[p] & 3; p++;
                            var t = new ushort[64];
                            for (int i = 0; i < 64 && p < end; i++)
                            {
                                if (pq == 0) t[ZigZag[i]] = d[p++];
                                else { t[ZigZag[i]] = (ushort)U16(p); p += 2; }
                            }
                            qt[tq] = t;
                        }
                        break;
                    case 0xC4:
                        while (p + 17 <= end)
                        {
                            int tc = d[p] >> 4, th = d[p] & 3; p++;
                            var counts = new byte[16]; int n = 0;
                            for (int i = 0; i < 16; i++) { counts[i] = d[p++]; n += counts[i]; }
                            var vals = new byte[n];
                            for (int i = 0; i < n && p < end; i++) vals[i] = d[p++];
                            if (tc == 0) dc[th] = new Huff(counts, vals); else ac[th] = new Huff(counts, vals);
                        }
                        break;
                    case 0xDD: restart = U16(p); break;
                    case 0xEE:
                        if (len >= 14 && d[p] == 'A' && d[p + 1] == 'd' && d[p + 2] == 'o' && d[p + 3] == 'b' && d[p + 4] == 'e') { adobe = true; adobeTransform = d[p + 11]; }
                        break;
                    case 0xC0: case 0xC1: case 0xC2: Frame(p, m == 0xC2); break;
                    case 0xC3: case 0xC5: case 0xC6: case 0xC7: case 0xC9: case 0xCA: case 0xCB: case 0xCD: case 0xCE: case 0xCF:
                        throw new FormatException("JPEG compression type " + (m - 0xC0) + " is not supported");
                    case 0xDA:
                        if (comps.Count == 0) return;
                        Scan(p, end);
                        continue; // Scan leaves pos at the next marker
                }
                pos = end;
            }
        }

        void Frame(int p, bool prog)
        {
            if (comps.Count > 0) return;
            progressive = prog;
            if (d[p] != 8) throw new FormatException("only 8 bit JPEG images are supported");
            Height = U16(p + 1); Width = U16(p + 3);
            int n = d[p + 5]; p += 6;
            if (Height == 0) Height = FindDnl();
            if (Width == 0 || Height == 0 || n == 0 || n > 4) throw new FormatException("bad JPEG frame");
            for (int i = 0; i < n; i++, p += 3)
            {
                var c = new Comp { Id = d[p], H = Math.Max(1, d[p + 1] >> 4), V = Math.Max(1, d[p + 1] & 15), Tq = d[p + 2] & 3 };
                hMax = Math.Max(hMax, c.H); vMax = Math.Max(vMax, c.V);
                comps.Add(c);
            }
            Components = n;
            mcuW = (Width + 8 * hMax - 1) / (8 * hMax); mcuH = (Height + 8 * vMax - 1) / (8 * vMax);
            foreach (Comp c in comps)
            {
                c.BlocksW = mcuW * c.H; c.BlocksH = mcuH * c.V;
                c.OwnW = ((Width * c.H + hMax - 1) / hMax + 7) / 8; c.OwnH = ((Height * c.V + vMax - 1) / vMax + 7) / 8;
                c.Stride = c.BlocksW * 8;
                c.Plane = new byte[checked(c.Stride * c.BlocksH * 8)];
                if (progressive) c.Coef = new short[checked(c.BlocksW * c.BlocksH * 64)];
                else for (int i = 0; i < c.Plane.Length; i++) c.Plane[i] = 128;
            }
        }

        int FindDnl()
        {
            for (int i = pos; i + 6 < d.Length; i++) if (d[i] == 0xFF && d[i + 1] == 0xDC) return U16(i + 4);
            return 0;
        }

        // ------------------------------------------------------------------ entropy decoding

        void Fill()
        {
            while (nbits <= 48)
            {
                int b = 0;
                if (pos < d.Length)
                {
                    b = d[pos];
                    if (b == 0xFF)
                    {
                        int n = pos + 1 < d.Length ? d[pos + 1] : 0xD9;
                        if (n == 0) pos += 2;
                        else if (n == 0xFF) { pos++; continue; }
                        else { b = 0; fake += 8; }          // a marker: feed zeros and leave it in place
                    }
                    else pos++;
                }
                else fake += 8;
                bits = (bits << 8) | (uint)b; nbits += 8;
            }
        }

        bool Exhausted { get { return fake > nbits + 64; } }

        int Symbol(Huff h)
        {
            if (nbits < 16) Fill();
            int v = (int)(bits >> (nbits - 16)) & 0xFFFF;
            int e = h.Fast[v >> 7];
            if (e != 0) { nbits -= e >> 8; return e & 255; }
            int len = 10;
            while (len <= 16 && v >= h.MaxCode[len]) len++;
            if (len > 16) { nbits -= 16; return 0; }
            nbits -= len;
            int i = (v >> (16 - len)) + h.Delta[len];
            return i >= 0 && i < h.Values.Length ? h.Values[i] : 0;
        }

        int Bits(int n)
        {
            if (n == 0) return 0;
            if (nbits < n) Fill();
            nbits -= n;
            return (int)(bits >> nbits) & ((1 << n) - 1);
        }

        int Extend(int n)
        {
            if (n == 0) return 0;
            int v = Bits(n);
            return v < 1 << (n - 1) ? v - (1 << n) + 1 : v;
        }

        void Scan(int p, int end)
        {
            int n = d[p++];
            var sc = new List<Comp>();
            for (int i = 0; i < n && p + 1 < end; i++, p += 2)
                foreach (Comp c in comps)
                    if (c.Id == d[p] && !sc.Contains(c)) { c.Td = (d[p + 1] >> 4) & 3; c.Ta = d[p + 1] & 3; sc.Add(c); break; }
            int ss = d[p], se = d[p + 1], ah = d[p + 2] >> 4, al = d[p + 2] & 15;
            pos = end;
            bits = 0; nbits = 0; fake = 0; eobRun = 0;
            if (sc.Count == 0) { SkipToMarker(); return; }
            foreach (Comp c in sc) c.Pred = 0;
            if (!progressive) { ss = 0; se = 63; }
            if (se > 63) se = 63;

            bool single = sc.Count == 1;
            int cols = single ? sc[0].OwnW : mcuW, rows = single ? sc[0].OwnH : mcuH, left = restart;
            for (int my = 0; my < rows; my++)
                for (int mx = 0; mx < cols; mx++)
                {
                    if (restart > 0 && left == 0)
                    {
                        if (!Resync()) { SkipToMarker(); return; }
                        foreach (Comp c in sc) c.Pred = 0;
                        eobRun = 0; left = restart;
                    }
                    left--;
                    if (single) Block(sc[0], mx, my, ss, se, ah, al);
                    else
                        for (int ci = 0; ci < sc.Count; ci++)
                        {
                            Comp c = sc[ci];
                            for (int v = 0; v < c.V; v++) for (int h = 0; h < c.H; h++) Block(c, mx * c.H + h, my * c.V + v, ss, se, ah, al);
                        }
                    if (Exhausted)
                    {
                        // Out of data: continue at the next restart marker if there is one.
                        if (restart == 0) { SkipToMarker(); return; }
                    }
                }
            SkipToMarker();
        }

        void SkipToMarker()
        {
            while (pos + 1 < d.Length && !(d[pos] == 0xFF && d[pos + 1] != 0 && d[pos + 1] != 0xFF && !(d[pos + 1] >= 0xD0 && d[pos + 1] <= 0xD7))) pos++;
            if (pos + 1 >= d.Length) pos = d.Length;
        }

        bool Resync()
        {
            bits = 0; nbits = 0; fake = 0;
            int p = pos;
            while (p + 1 < d.Length)
            {
                if (d[p] == 0xFF && d[p + 1] >= 0xD0 && d[p + 1] <= 0xD7) { pos = p + 2; return true; }
                if (d[p] == 0xFF && d[p + 1] != 0 && d[p + 1] != 0xFF) return false;
                p++;
            }
            return false;
        }

        void Block(Comp c, int bx, int by, int ss, int se, int ah, int al)
        {
            if (!progressive)
            {
                Huff hd = dc[c.Td], ha = ac[c.Ta]; ushort[] q = qt[c.Tq];
                if (hd == null || ha == null || q == null) return;
                int[] b = block;
                Array.Clear(b, 0, 64);
                int t = Symbol(hd);
                c.Pred += Extend(t & 15);
                b[0] = c.Pred * q[0];
                int last = 0;
                for (int k = 1; k < 64; k++)
                {
                    int rs = Symbol(ha), s = rs & 15, r = rs >> 4;
                    if (s == 0) { if (r < 15) break; k += 15; continue; }
                    k += r;
                    if (k > 63) break;
                    int z = ZigZag[k];
                    b[z] = Extend(s) * q[z];
                    last = k;
                }
                if (bx < c.BlocksW && by < c.BlocksH) Idct(b, c.Plane, by * 8 * c.Stride + bx * 8, c.Stride, last == 0);
                return;
            }

            if (bx >= c.BlocksW || by >= c.BlocksH) return;
            short[] co = c.Coef; int o = (by * c.BlocksW + bx) * 64;
            if (ss == 0)
            {
                if (ah == 0)
                {
                    if (dc[c.Td] == null) return;
                    c.Pred += Extend(Symbol(dc[c.Td]) & 15);
                    co[o] = (short)(c.Pred << al);
                }
                else if (Bits(1) != 0) co[o] |= (short)(1 << al);
                return;
            }
            Huff h = ac[c.Ta];
            if (h == null) return;
            if (ah == 0)
            {
                if (eobRun > 0) { eobRun--; return; }
                for (int k = ss; k <= se; k++)
                {
                    int rs = Symbol(h), s = rs & 15, r = rs >> 4;
                    if (s == 0)
                    {
                        if (r < 15) { eobRun = (1 << r) - 1; if (r > 0) eobRun += Bits(r); break; }
                        k += 15; continue;
                    }
                    k += r;
                    if (k > 63) break;
                    co[o + ZigZag[k]] = (short)(Extend(s) << al);
                }
                return;
            }
            // Refinement of AC coefficients.
            int p1 = 1 << al, m1 = -1 << al, i = ss;
            if (eobRun == 0)
            {
                for (; i <= se; i++)
                {
                    int rs = Symbol(h), s = rs & 15, r = rs >> 4, val = 0;
                    if (s == 0)
                    {
                        if (r < 15) { eobRun = 1 << r; if (r > 0) eobRun += Bits(r); break; }
                    }
                    else val = Bits(1) != 0 ? p1 : m1;
                    for (; i <= se; i++)
                    {
                        int z = o + ZigZag[i];
                        if (co[z] != 0)
                        {
                            if (Bits(1) != 0 && (co[z] & p1) == 0) co[z] = (short)(co[z] + (co[z] >= 0 ? p1 : m1));
                        }
                        else if (r-- == 0) { if (val != 0) co[z] = (short)val; break; }
                    }
                    if (Exhausted) return;
                }
            }
            if (eobRun > 0)
            {
                for (; i <= se; i++)
                {
                    int z = o + ZigZag[i];
                    if (co[z] != 0 && Bits(1) != 0 && (co[z] & p1) == 0) co[z] = (short)(co[z] + (co[z] >= 0 ? p1 : m1));
                }
                eobRun--;
            }
        }

        // ------------------------------------------------------------------ inverse DCT (Loeffler, Ligtenberg, Moschytz; 13 bit constants)

        static byte Clamp(int v) { return (byte)(v < 0 ? 0 : v > 255 ? 255 : v); }

        static void Idct(int[] b, byte[] dst, int o, int stride, bool dcOnly)
        {
            if (dcOnly)
            {
                byte v = Clamp(((b[0] + 4) >> 3) + 128);
                for (int y = 0; y < 8; y++, o += stride) for (int x = 0; x < 8; x++) dst[o + x] = v;
                return;
            }
            for (int i = 0; i < 8; i++)
            {
                if (b[i + 8] == 0 && b[i + 16] == 0 && b[i + 24] == 0 && b[i + 32] == 0 && b[i + 40] == 0 && b[i + 48] == 0 && b[i + 56] == 0)
                {
                    int v = b[i] << 2;
                    b[i] = v; b[i + 8] = v; b[i + 16] = v; b[i + 24] = v; b[i + 32] = v; b[i + 40] = v; b[i + 48] = v; b[i + 56] = v;
                    continue;
                }
                int z2 = b[i + 16], z3 = b[i + 48];
                int z1 = (z2 + z3) * 4433, t2 = z1 - z3 * 15137, t3 = z1 + z2 * 6270;
                z2 = b[i]; z3 = b[i + 32];
                int t0 = (z2 + z3) << 13, t1 = (z2 - z3) << 13;
                int t10 = t0 + t3, t13 = t0 - t3, t11 = t1 + t2, t12 = t1 - t2;
                t0 = b[i + 56]; t1 = b[i + 40]; t2 = b[i + 24]; t3 = b[i + 8];
                z1 = t0 + t3; z2 = t1 + t2; z3 = t0 + t2; int z4 = t1 + t3, z5 = (z3 + z4) * 9633;
                t0 *= 2446; t1 *= 16819; t2 *= 25172; t3 *= 12299;
                z1 *= -7373; z2 *= -20995; z3 = z3 * -16069 + z5; z4 = z4 * -3196 + z5;
                t0 += z1 + z3; t1 += z2 + z4; t2 += z2 + z3; t3 += z1 + z4;
                b[i] = (t10 + t3 + 1024) >> 11; b[i + 56] = (t10 - t3 + 1024) >> 11;
                b[i + 8] = (t11 + t2 + 1024) >> 11; b[i + 48] = (t11 - t2 + 1024) >> 11;
                b[i + 16] = (t12 + t1 + 1024) >> 11; b[i + 40] = (t12 - t1 + 1024) >> 11;
                b[i + 24] = (t13 + t0 + 1024) >> 11; b[i + 32] = (t13 - t0 + 1024) >> 11;
            }
            const int Round = (1 << 17) + (128 << 18);
            for (int y = 0; y < 64; y += 8, o += stride)
            {
                int z2 = b[y + 2], z3 = b[y + 6];
                int z1 = (z2 + z3) * 4433, t2 = z1 - z3 * 15137, t3 = z1 + z2 * 6270;
                int t0 = (b[y] + b[y + 4]) << 13, t1 = (b[y] - b[y + 4]) << 13;
                int t10 = t0 + t3 + Round, t13 = t0 - t3 + Round, t11 = t1 + t2 + Round, t12 = t1 - t2 + Round;
                t0 = b[y + 7]; t1 = b[y + 5]; t2 = b[y + 3]; t3 = b[y + 1];
                z1 = t0 + t3; z2 = t1 + t2; z3 = t0 + t2; int z4 = t1 + t3, z5 = (z3 + z4) * 9633;
                t0 *= 2446; t1 *= 16819; t2 *= 25172; t3 *= 12299;
                z1 *= -7373; z2 *= -20995; z3 = z3 * -16069 + z5; z4 = z4 * -3196 + z5;
                t0 += z1 + z3; t1 += z2 + z4; t2 += z2 + z3; t3 += z1 + z4;
                dst[o] = Clamp((t10 + t3) >> 18); dst[o + 7] = Clamp((t10 - t3) >> 18);
                dst[o + 1] = Clamp((t11 + t2) >> 18); dst[o + 6] = Clamp((t11 - t2) >> 18);
                dst[o + 2] = Clamp((t12 + t1) >> 18); dst[o + 5] = Clamp((t12 - t1) >> 18);
                dst[o + 3] = Clamp((t13 + t0) >> 18); dst[o + 4] = Clamp((t13 - t0) >> 18);
            }
        }

        // ------------------------------------------------------------------ output

        void Finish(int colorTransform)
        {
            if (progressive)
                foreach (Comp c in comps)
                {
                    ushort[] q = qt[c.Tq] ?? new ushort[64];
                    for (int by = 0; by < c.BlocksH; by++)
                        for (int bx = 0; bx < c.BlocksW; bx++)
                        {
                            int o = (by * c.BlocksW + bx) * 64, any = 0;
                            for (int i = 0; i < 64; i++) { int v = c.Coef[o + i]; block[i] = v * q[i]; if (i > 0) any |= v; }
                            Idct(block, c.Plane, by * 8 * c.Stride + bx * 8, c.Stride, any == 0);
                        }
                    c.Coef = null;
                }

            bool convert;
            if (Components == 3)
            {
                if (adobe) convert = adobeTransform != 0;
                else if (colorTransform >= 0) convert = colorTransform != 0;
                else convert = !(comps[0].Id == 'R' && comps[1].Id == 'G' && comps[2].Id == 'B');
            }
            else if (Components == 4) convert = adobe ? adobeTransform == 2 : colorTransform == 1;
            else convert = false;

            int n = Components, w = Width, h = Height;
            Data = new byte[checked(w * h * n)];
            var rows = new byte[n][];
            for (int i = 0; i < n; i++) rows[i] = new byte[w + 16];
            for (int y = 0; y < h; y++)
            {
                for (int i = 0; i < n; i++) Upsample(comps[i], y, rows[i]);
                int o = y * w * n;
                if (n == 1) { Buffer.BlockCopy(rows[0], 0, Data, o, w); continue; }
                if (!convert)
                {
                    for (int i = 0; i < n; i++) { byte[] r = rows[i]; for (int x = 0, q = o + i; x < w; x++, q += n) Data[q] = r[x]; }
                    continue;
                }
                byte[] ry = rows[0], rb = rows[1], rr = rows[2];
                for (int x = 0; x < w; x++, o += n)
                {
                    int yy = ry[x], cb = rb[x] - 128, cr = rr[x] - 128;
                    int r = yy + ((91881 * cr + 32768) >> 16), g = yy - ((22554 * cb + 46802 * cr + 32768) >> 16), b = yy + ((116130 * cb + 32768) >> 16);
                    if (n == 4) { r = 255 - r; g = 255 - g; b = 255 - b; Data[o + 3] = rows[3][x]; }
                    Data[o] = Clamp(r); Data[o + 1] = Clamp(g); Data[o + 2] = Clamp(b);
                }
            }
            foreach (Comp c in comps) c.Plane = null;
        }

        int[] mixed;

        void Upsample(Comp c, int y, byte[] dst)
        {
            int w = Width; byte[] s = c.Plane;
            if (c.H == hMax && c.V == vMax) { Buffer.BlockCopy(s, y * c.Stride, dst, 0, w); return; }
            int cw = (w * c.H + hMax - 1) / hMax, ch = (Height * c.V + vMax - 1) / vMax;
            int fx = hMax / c.H, fy = vMax / c.V;
            bool exact = fx * c.H == hMax && fy * c.V == vMax;
            if (exact && fx <= 2 && fy <= 2)
            {
                // Triangle filter, the same smooth chroma interpolation libjpeg uses.
                int near = y / fy, other = fy == 1 ? near : (y & 1) == 0 ? Math.Max(0, near - 1) : Math.Min(ch - 1, near + 1);
                int a = near * c.Stride, b = other * c.Stride;
                if (fx == 1) { for (int x = 0; x < w; x++) dst[x] = (byte)((3 * s[a + x] + s[b + x] + 2) >> 2); return; }
                if (mixed == null || mixed.Length < cw + 2) mixed = new int[cw + 2];
                for (int x = 0; x < cw; x++) mixed[x] = 3 * s[a + x] + s[b + x];
                for (int x = 0; x < w; x++)
                {
                    int i = x >> 1, k = (x & 1) == 0 ? Math.Max(0, i - 1) : Math.Min(cw - 1, i + 1);
                    dst[x] = (byte)((3 * mixed[i] + mixed[k] + 8 - (x & 1)) >> 4);
                }
                return;
            }
            int row = y * c.V / vMax * c.Stride;
            for (int x = 0; x < w; x++) dst[x] = s[row + x * c.H / hMax];
        }
    }
}
