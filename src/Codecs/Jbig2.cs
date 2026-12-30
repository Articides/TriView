using System;
using System.Collections.Generic;

namespace TriView
{
    /// <summary>JBIG2 decoder (ITU T.88) for streams embedded in PDF files.</summary>
    sealed class Jbig2Decoder
    {
        /// <summary>Bi-level image, one byte per pixel, 1 = black.</summary>
        sealed class Bits
        {
            public readonly int W, H; public readonly byte[] P;
            public Bits(int w, int h)
            {
                if (w < 0 || h < 0 || (long)w * h > 400000000) throw new FormatException("bad JBIG2 bitmap size");
                Spend((long)w * h);
                W = w; H = h; P = new byte[w * h];
            }
            public int Get(int x, int y) { return x < 0 || y < 0 || x >= W || y >= H ? 0 : P[y * W + x]; }

            public void Draw(Bits s, int x0, int y0, int op)
            {
                for (int y = Math.Max(0, -y0); y < s.H && y0 + y < H; y++)
                {
                    int o = (y0 + y) * W + x0, i = y * s.W;
                    for (int x = Math.Max(0, -x0); x < s.W && x0 + x < W; x++)
                    {
                        byte v = s.P[i + x];
                        switch (op)
                        {
                            case 0: P[o + x] |= v; break;
                            case 1: P[o + x] &= v; break;
                            case 2: P[o + x] ^= v; break;
                            case 3: P[o + x] = (byte)(1 ^ P[o + x] ^ v); break;
                            default: P[o + x] = v; break;
                        }
                    }
                }
            }

            public Bits Slice(int x0, int w)
            {
                var r = new Bits(w, H);
                for (int y = 0; y < H; y++) for (int x = 0; x < w; x++) r.P[y * w + x] = (byte)Get(x0 + x, y);
                return r;
            }
        }

        sealed class Segment
        {
            public int Number, Type, Page, Start, Length; public int[] Refs;
            public byte[] Data;
            public List<Bits> Symbols, Patterns; public HuffTable Table; public Bits Region;
            public byte[] KeptGb, KeptGr;
        }

        const int Oob = int.MaxValue;

        // Pixels that may still be decoded for the current image. The arithmetic decoder never runs
        // out of input, so damaged counts would otherwise keep it busy practically forever.
        [ThreadStatic] static long allowance;

        static void Spend(long pixels) { if ((allowance -= pixels) < 0) throw new FormatException("damaged JBIG2 data"); }

        readonly Dictionary<int, Segment> segs = new Dictionary<int, Segment>();
        Bits page; int pageW, pageH, pageOp; bool pageUnknownH; byte pageDefault;

        /// <summary>Returns packed rows with 1 = black.</summary>
        public static byte[] Decode(byte[] data, byte[] globals, int width, int height)
        {
            var dec = new Jbig2Decoder();
            allowance = 40000000 + 8L * Math.Max(0, width) * Math.Max(0, height);
            if (globals != null) dec.Process(globals);
            dec.Process(data);
            int stride = (width + 7) / 8;
            var o = new byte[checked(stride * height)];
            if (dec.page != null)
                for (int y = 0; y < height && y < dec.page.H; y++)
                    for (int x = 0; x < width && x < dec.page.W; x++)
                        if (dec.page.P[y * dec.page.W + x] != 0) o[y * stride + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            return o;
        }

        static int I32(byte[] d, int p) { return p + 3 < d.Length ? (d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3] : 0; }
        static int I16(byte[] d, int p) { return p + 1 < d.Length ? (d[p] << 8) | d[p + 1] : 0; }

        void Process(byte[] d)
        {
            int p = 0;
            // A complete .jb2 file starts with an ID string; PDF streams normally omit it.
            if (d.Length > 13 && d[0] == 0x97 && d[1] == 0x4A && d[2] == 0x42 && d[3] == 0x32) p = (d[8] & 2) != 0 ? 9 : 13;
            while (p + 11 <= d.Length)
            {
                var s = new Segment { Data = d, Number = I32(d, p) };
                int flags = d[p + 4]; p += 5;
                s.Type = flags & 63;
                int count = d[p] >> 5;
                if (count == 7) { count = I32(d, p) & 0x1FFFFFFF; p += 4 + (count + 8) / 8; }
                else p++;
                if (count > 100000) return;
                s.Refs = new int[count];
                for (int i = 0; i < count; i++)
                {
                    if (s.Number <= 256) { s.Refs[i] = p < d.Length ? d[p] : 0; p++; }
                    else if (s.Number <= 65536) { s.Refs[i] = I16(d, p); p += 2; }
                    else { s.Refs[i] = I32(d, p); p += 4; }
                }
                if ((flags & 0x40) != 0) { s.Page = I32(d, p); p += 4; } else { s.Page = p < d.Length ? d[p] : 0; p++; }
                int len = I32(d, p); p += 4;
                s.Start = p;
                if (len == -1) len = FindGenericEnd(d, p);
                if (len < 0 || p + len > d.Length) len = Math.Max(0, d.Length - p);
                s.Length = len;
                p += len;
                segs[s.Number] = s;
                try { Handle(s); }
                catch (IndexOutOfRangeException) { }
                catch (FormatException) { }
                if (s.Type == 51) return;
            }
        }

        /// <summary>Length of an immediate generic region whose size was not known to the encoder.</summary>
        static int FindGenericEnd(byte[] d, int p)
        {
            bool mmr = p + 17 < d.Length && (d[p + 17] & 1) != 0;
            for (int i = p + 18; i + 6 <= d.Length; i++)
                if (mmr ? d[i] == 0 && d[i + 1] == 0 : d[i] == 0xFF && d[i + 1] == 0xAC) return i + 6 - p;
            return d.Length - p;
        }

        void Handle(Segment s)
        {
            switch (s.Type)
            {
                case 0: SymbolDictionary(s); break;
                case 4: case 6: case 7: TextRegion(s); break;
                case 16: PatternDictionary(s); break;
                case 20: case 22: case 23: HalftoneRegion(s); break;
                case 36: case 38: case 39: GenericRegion(s); break;
                case 40: case 42: case 43: RefinementRegion(s); break;
                case 48:
                    {
                        byte[] d = s.Data; int p = s.Start;
                        pageW = I32(d, p); pageH = I32(d, p + 4);
                        int f = d[p + 16];
                        pageDefault = (byte)((f >> 2) & 1); pageOp = (f >> 3) & 3;
                        pageUnknownH = pageH == -1;
                        if (pageUnknownH) pageH = Math.Max(1, I16(d, p + 17) & 0x7FFF);
                        page = NewPage(pageW, pageH);
                        break;
                    }
                case 53: s.Table = HuffTable.FromSegment(s.Data, s.Start, s.Start + s.Length); break;
            }
        }

        Bits NewPage(int w, int h)
        {
            var b = new Bits(w, h);
            if (pageDefault != 0) for (int i = 0; i < b.P.Length; i++) b.P[i] = 1;
            return b;
        }

        struct RegionInfo { public int W, H, X, Y, Op; }

        static RegionInfo ReadRegion(byte[] d, int p)
        {
            return new RegionInfo { W = I32(d, p), H = I32(d, p + 4), X = I32(d, p + 8), Y = I32(d, p + 12), Op = d[p + 16] & 7 };
        }

        /// <summary>Immediate regions go onto the page, intermediate ones are kept for later refinement.</summary>
        void Place(Segment s, RegionInfo r, Bits b, bool intermediate)
        {
            if (intermediate) { s.Region = b; return; }
            if (page == null) page = NewPage(Math.Max(1, r.X + r.W), Math.Max(1, r.Y + r.H));
            if (r.Y + r.H > page.H && pageUnknownH)
            {
                Bits bigger = NewPage(page.W, r.Y + r.H);
                Buffer.BlockCopy(page.P, 0, bigger.P, 0, page.P.Length);
                page = bigger;
            }
            page.Draw(b, r.X, r.Y, r.Op);
        }

        // ------------------------------------------------------------------ arithmetic integer decoding (Annex A)

        sealed class IntCtx { public readonly byte[] C = new byte[512]; }

        static int DecodeInt(MqDecoder mq, IntCtx cx)
        {
            byte[] c = cx.C; int prev = 1;
            int s = IntBit(mq, c, ref prev), n, off;
            if (IntBit(mq, c, ref prev) == 0) { n = 2; off = 0; }
            else if (IntBit(mq, c, ref prev) == 0) { n = 4; off = 4; }
            else if (IntBit(mq, c, ref prev) == 0) { n = 6; off = 20; }
            else if (IntBit(mq, c, ref prev) == 0) { n = 8; off = 84; }
            else if (IntBit(mq, c, ref prev) == 0) { n = 12; off = 340; }
            else { n = 32; off = 4436; }
            int v = 0;
            for (int i = 0; i < n; i++) v = (v << 1) | IntBit(mq, c, ref prev);
            v += off;
            if (s == 0) return v;
            return v > 0 ? -v : Oob;
        }

        static int IntBit(MqDecoder mq, byte[] c, ref int prev)
        {
            int b = mq.Decode(c, prev);
            prev = prev < 256 ? (prev << 1) | b : ((((prev << 1) | b) & 511) | 256);
            return b;
        }

        static int DecodeId(MqDecoder mq, byte[] cx, int len)
        {
            int prev = 1;
            for (int i = 0; i < len; i++) prev = (prev << 1) | mq.Decode(cx, prev);
            return prev - (1 << len);
        }

        static int Log2Ceil(int n) { int l = 0; while ((1L << l) < n) l++; return l; }

        // ------------------------------------------------------------------ Huffman tables (Annex B)

        sealed class BitReader
        {
            public readonly byte[] D; public int Pos, Bit; readonly int end;
            public BitReader(byte[] d, int p, int e) { D = d; Pos = p; end = e; }
            public int Read()
            {
                if (Pos >= end) throw new FormatException("JBIG2 data ended early");
                int b = (D[Pos] >> (7 - Bit)) & 1;
                if (++Bit == 8) { Bit = 0; Pos++; }
                return b;
            }
            public int Read(int n) { int v = 0; while (n-- > 0) v = (v << 1) | Read(); return v; }
            public void Align() { if (Bit != 0) { Bit = 0; Pos++; } }
        }

        sealed class HuffTable
        {
            // Per line: lowest value, prefix length, number of extra bits, kind (0 range, 1 lower range, 2 out of band).
            readonly List<int[]> lines = new List<int[]>();
            int[] codes;

            void Add(int low, int len, int range, int kind) { lines.Add(new[] { low, len, range, kind }); }

            void Assign()
            {
                int max = 0;
                foreach (int[] l in lines) max = Math.Max(max, l[1]);
                codes = new int[lines.Count];
                int code = 0;
                for (int len = 1; len <= max; len++)
                {
                    code <<= 1;
                    for (int i = 0; i < lines.Count; i++) if (lines[i][1] == len) codes[i] = code++;
                }
            }

            public int Decode(BitReader r)
            {
                int code = 0;
                for (int len = 1; len <= 32; len++)
                {
                    code = (code << 1) | r.Read();
                    for (int i = 0; i < lines.Count; i++)
                    {
                        int[] l = lines[i];
                        if (l[1] != len || codes[i] != code) continue;
                        if (l[3] == 2) return Oob;
                        int extra = r.Read(l[2]);
                        return l[3] == 1 ? l[0] - extra : l[0] + extra;
                    }
                }
                throw new FormatException("bad JBIG2 Huffman code");
            }

            public static HuffTable FromLengths(int[] lengths)
            {
                var t = new HuffTable();
                for (int i = 0; i < lengths.Length; i++) t.Add(i, lengths[i], 0, 0);
                t.Assign();
                return t;
            }

            public static HuffTable FromSegment(byte[] d, int p, int end)
            {
                int f = d[p], low = I32(d, p + 1), high = I32(d, p + 5);
                int ps = ((f >> 1) & 7) + 1, rs = ((f >> 4) & 7) + 1;
                var r = new BitReader(d, p + 9, end);
                var t = new HuffTable();
                long cur = low;
                while (cur < high)
                {
                    int pl = r.Read(ps), rl = r.Read(rs);
                    t.Add((int)cur, pl, rl, 0);
                    cur += 1L << rl;
                }
                t.Add(low - 1, r.Read(ps), 32, 1);
                t.Add((int)cur, r.Read(ps), 32, 0);
                if ((f & 1) != 0) t.Add(0, r.Read(ps), 0, 2);
                t.Assign();
                return t;
            }

            // Standard tables B.1 to B.15: "low,prefix length,extra bits"; L marks the lower range line, O the out-of-band line.
            static readonly string[] Specs =
            {
                "0,1,4 16,2,8 272,3,16 65808,3,32",
                "0,1,0 1,2,0 2,3,0 3,4,3 11,5,6 75,6,32 O,6",
                "-256,8,8 0,1,0 1,2,0 2,3,0 3,4,3 11,5,6 L-257,8,32 75,7,32 O,6",
                "1,1,0 2,2,0 3,3,0 4,4,3 12,5,6 76,5,32",
                "-255,7,8 1,1,0 2,2,0 3,3,0 4,4,3 12,5,6 L-256,7,32 76,6,32",
                "-2048,5,10 -1024,4,9 -512,4,8 -256,4,7 -128,5,6 -64,5,5 -32,4,5 0,2,7 128,3,7 256,3,8 512,4,9 1024,4,10 L-2049,6,32 2048,6,32",
                "-1024,4,9 -512,3,8 -256,4,7 -128,5,6 -64,5,5 -32,4,5 0,4,5 32,5,5 64,5,6 128,4,7 256,3,8 512,3,9 1024,3,10 L-1025,5,32 2048,5,32",
                "-15,8,3 -7,9,1 -5,8,1 -3,9,0 -2,7,0 -1,4,0 0,2,1 2,5,0 3,6,0 4,3,4 20,6,1 22,4,4 38,4,5 70,5,6 134,5,7 262,6,7 390,7,8 646,6,10 L-16,9,32 1670,9,32 O,2",
                "-31,8,4 -15,9,2 -11,8,2 -7,9,1 -5,7,1 -3,4,1 -1,3,1 1,3,1 3,5,1 5,6,1 7,3,5 39,6,2 43,4,5 75,4,6 139,5,7 267,5,8 523,6,8 779,7,9 1291,6,11 L-32,9,32 3339,9,32 O,2",
                "-21,7,4 -5,8,0 -4,7,0 -3,5,0 -2,2,2 2,5,0 3,6,0 4,7,0 5,8,0 6,2,6 70,5,5 102,6,5 134,6,6 198,6,7 326,6,8 582,6,9 1094,6,10 2118,7,11 L-22,8,32 4166,8,32 O,2",
                "1,1,0 2,2,1 4,4,0 5,4,1 7,5,1 9,5,2 13,6,2 17,7,2 21,7,3 29,7,4 45,7,5 77,7,6 141,7,32",
                "1,1,0 2,2,0 3,3,1 5,5,0 6,5,1 8,6,1 10,7,0 11,7,1 13,7,2 17,7,3 25,7,4 41,8,5 73,8,32",
                "1,1,0 2,3,0 3,4,0 4,5,0 5,4,1 7,3,3 15,6,1 17,6,2 21,6,3 29,6,4 45,6,5 77,7,6 141,7,32",
                "-2,3,0 -1,3,0 0,1,0 1,3,0 2,3,0",
                "-24,7,4 -8,6,2 -4,5,1 -2,4,0 -1,3,0 0,1,0 1,3,0 2,4,0 3,5,1 5,6,2 9,7,4 L-25,7,32 25,7,32"
            };
            static readonly HuffTable[] standard = new HuffTable[16];

            /// <summary>Standard table by its number in Annex B (1 to 15).</summary>
            public static HuffTable Standard(int n)
            {
                HuffTable t = standard[n];
                if (t != null) return t;
                t = new HuffTable();
                foreach (string line in Specs[n - 1].Split(' '))
                {
                    string[] v = line.Split(',');
                    if (v[0] == "O") { t.Add(0, int.Parse(v[1]), 0, 2); continue; }
                    bool lower = v[0][0] == 'L';
                    t.Add(int.Parse(lower ? v[0].Substring(1) : v[0], System.Globalization.CultureInfo.InvariantCulture), int.Parse(v[1]), int.Parse(v[2]), lower ? 1 : 0);
                }
                t.Assign();
                return standard[n] = t;
            }

            /// <summary>Sum of 2^-length over all codes; 1 for a complete table (used by the tests).</summary>
            public double Completeness() { double s = 0; foreach (int[] l in lines) if (l[1] > 0) s += Math.Pow(2, -l[1]); return s; }
        }

        /// <summary>True when all fifteen built-in Huffman tables are complete prefix codes.</summary>
        public static bool TablesAreComplete()
        {
            for (int i = 1; i <= 15; i++) if (Math.Abs(HuffTable.Standard(i).Completeness() - 1) > 1e-12) return false;
            return true;
        }

        // ------------------------------------------------------------------ generic region (6.2)

        static readonly int[] SltpContext = { 0x9B25, 0x0795, 0x00E5, 0x0195 };

        static Bits Generic(MqDecoder mq, byte[] cx, int w, int h, int template, bool tpgd, sbyte[] at, Bits skip)
        {
            var b = new Bits(w, h);
            byte[] p = b.P;
            bool nominal = template == 0 ? at[0] == 3 && at[1] == -1 && at[2] == -3 && at[3] == -1 && at[4] == 2 && at[5] == -2 && at[6] == -2 && at[7] == -2
                : template == 1 ? at[0] == 3 && at[1] == -1 : at[0] == 2 && at[1] == -1;
            int ltp = 0;
            var r1 = new byte[w + 8]; var r2 = new byte[w + 8];        // the two rows above, padded on the right
            for (int y = 0; y < h; y++)
            {
                if (tpgd)
                {
                    ltp ^= mq.Decode(cx, SltpContext[template]);
                    if (ltp != 0)
                    {
                        if (y > 0) Buffer.BlockCopy(p, (y - 1) * w, p, y * w, w);
                        byte[] tr = r2; r2 = r1; r1 = tr;
                        Buffer.BlockCopy(p, y * w, r1, 0, w);
                        continue;
                    }
                }
                int o = y * w;
                int l1, l2, c = 0;
                switch (template)
                {
                    case 0:
                        l2 = (r2[0] << 2) | (r2[1] << 1) | r2[2]; l1 = (r1[0] << 3) | (r1[1] << 2) | (r1[2] << 1) | r1[3];
                        for (int x = 0; x < w; x++)
                        {
                            int bit = 0;
                            if (skip == null || skip.P[o + x] == 0)
                            {
                                int ctx = (l2 << 11) | (l1 << 4) | c;
                                if (!nominal)
                                    ctx = (ctx & ~0x8C10) | (b.Get(x + at[0], y + at[1]) << 4) | (b.Get(x + at[2], y + at[3]) << 10) | (b.Get(x + at[4], y + at[5]) << 11) | (b.Get(x + at[6], y + at[7]) << 15);
                                bit = mq.Decode(cx, ctx);
                                p[o + x] = (byte)bit;
                            }
                            c = ((c << 1) | bit) & 15; l1 = ((l1 << 1) | r1[x + 4]) & 127; l2 = ((l2 << 1) | r2[x + 3]) & 31;
                        }
                        break;
                    case 1:
                        l2 = (r2[0] << 2) | (r2[1] << 1) | r2[2]; l1 = (r1[0] << 3) | (r1[1] << 2) | (r1[2] << 1) | r1[3];
                        for (int x = 0; x < w; x++)
                        {
                            int bit = 0;
                            if (skip == null || skip.P[o + x] == 0)
                            {
                                int ctx = (l2 << 9) | (l1 << 3) | c;
                                if (!nominal) ctx = (ctx & ~8) | (b.Get(x + at[0], y + at[1]) << 3);
                                bit = mq.Decode(cx, ctx);
                                p[o + x] = (byte)bit;
                            }
                            c = ((c << 1) | bit) & 7; l1 = ((l1 << 1) | r1[x + 4]) & 63; l2 = ((l2 << 1) | r2[x + 3]) & 15;
                        }
                        break;
                    case 2:
                        l2 = (r2[0] << 1) | r2[1]; l1 = (r1[0] << 2) | (r1[1] << 1) | r1[2];
                        for (int x = 0; x < w; x++)
                        {
                            int bit = 0;
                            if (skip == null || skip.P[o + x] == 0)
                            {
                                int ctx = (l2 << 7) | (l1 << 2) | c;
                                if (!nominal) ctx = (ctx & ~4) | (b.Get(x + at[0], y + at[1]) << 2);
                                bit = mq.Decode(cx, ctx);
                                p[o + x] = (byte)bit;
                            }
                            c = ((c << 1) | bit) & 3; l1 = ((l1 << 1) | r1[x + 3]) & 31; l2 = ((l2 << 1) | r2[x + 2]) & 7;
                        }
                        break;
                    default:
                        l1 = (r1[0] << 2) | (r1[1] << 1) | r1[2];
                        for (int x = 0; x < w; x++)
                        {
                            int bit = 0;
                            if (skip == null || skip.P[o + x] == 0)
                            {
                                int ctx = (l1 << 4) | c;
                                if (!nominal) ctx = (ctx & ~16) | (b.Get(x + at[0], y + at[1]) << 4);
                                bit = mq.Decode(cx, ctx);
                                p[o + x] = (byte)bit;
                            }
                            c = ((c << 1) | bit) & 15; l1 = ((l1 << 1) | r1[x + 3]) & 63;
                        }
                        break;
                }
                byte[] t = r2; r2 = r1; r1 = t;
                Buffer.BlockCopy(p, o, r1, 0, w);
            }
            return b;
        }

        static Bits Mmr(byte[] d, int p, int len, int w, int h, out int used)
        {
            byte[] packed = CcittDecoder.Decode(d, p, len, -1, w, h, false, out used);
            return Unpack(packed, 0, w, h);
        }

        static Bits Unpack(byte[] d, int p, int w, int h)
        {
            var b = new Bits(w, h); int stride = (w + 7) / 8;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = p + y * stride + (x >> 3);
                    if (i < d.Length && (d[i] & (0x80 >> (x & 7))) != 0) b.P[y * w + x] = 1;
                }
            return b;
        }

        void GenericRegion(Segment s)
        {
            byte[] d = s.Data; int p = s.Start;
            RegionInfo r = ReadRegion(d, p); p += 17;
            int f = d[p++], template = (f >> 1) & 3;
            Bits b; int used;
            if ((f & 1) != 0) b = Mmr(d, p, s.Start + s.Length - p, r.W, r.H, out used);
            else
            {
                sbyte[] at = ReadAt(d, ref p, template == 0 ? 4 : 1);
                b = Generic(new MqDecoder(d, p, s.Start + s.Length), new byte[65536], r.W, r.H, template, (f & 8) != 0, at, null);
            }
            Place(s, r, b, s.Type == 36);
        }

        static sbyte[] ReadAt(byte[] d, ref int p, int n)
        {
            var at = new sbyte[8];
            for (int i = 0; i < n * 2; i++) at[i] = (sbyte)d[p++];
            return at;
        }

        // ------------------------------------------------------------------ refinement (6.3)

        static Bits Refine(MqDecoder mq, byte[] cx, int w, int h, int template, Bits re, int dx, int dy, bool tpgr, sbyte[] at)
        {
            var b = new Bits(w, h);
            int ltp = 0;
            for (int y = 0; y < h; y++)
            {
                if (tpgr) ltp ^= mq.Decode(cx, template == 0 ? 0x100 : 0x080);
                int ry = y - dy;
                for (int x = 0; x < w; x++)
                {
                    int rx = x - dx;
                    if (ltp != 0)
                    {
                        int v = re.Get(rx, ry);
                        if (re.Get(rx - 1, ry - 1) == v && re.Get(rx, ry - 1) == v && re.Get(rx + 1, ry - 1) == v && re.Get(rx - 1, ry) == v && re.Get(rx + 1, ry) == v
                            && re.Get(rx - 1, ry + 1) == v && re.Get(rx, ry + 1) == v && re.Get(rx + 1, ry + 1) == v) { b.P[y * w + x] = (byte)v; continue; }
                    }
                    int c = b.Get(x - 1, y) | (b.Get(x + 1, y - 1) << 1) | (b.Get(x, y - 1) << 2);
                    if (template == 0)
                        c |= (b.Get(x + at[0], y + at[1]) << 3) | (re.Get(rx + 1, ry + 1) << 4) | (re.Get(rx, ry + 1) << 5) | (re.Get(rx - 1, ry + 1) << 6)
                            | (re.Get(rx + 1, ry) << 7) | (re.Get(rx, ry) << 8) | (re.Get(rx - 1, ry) << 9) | (re.Get(rx + 1, ry - 1) << 10) | (re.Get(rx, ry - 1) << 11)
                            | (re.Get(rx + at[2], ry + at[3]) << 12);
                    else
                        c |= (b.Get(x - 1, y - 1) << 3) | (re.Get(rx + 1, ry + 1) << 4) | (re.Get(rx, ry + 1) << 5) | (re.Get(rx + 1, ry) << 6) | (re.Get(rx, ry) << 7)
                            | (re.Get(rx - 1, ry) << 8) | (re.Get(rx, ry - 1) << 9);
                    b.P[y * w + x] = (byte)mq.Decode(cx, c);
                }
            }
            return b;
        }

        void RefinementRegion(Segment s)
        {
            byte[] d = s.Data; int p = s.Start;
            RegionInfo r = ReadRegion(d, p); p += 17;
            int f = d[p++], template = f & 1;
            sbyte[] at = template == 0 ? ReadAt(d, ref p, 2) : new sbyte[4];
            Bits re = null;
            foreach (int n in s.Refs) { Segment q; if (segs.TryGetValue(n, out q) && q.Region != null) re = q.Region; }
            if (re == null)
            {
                re = new Bits(r.W, r.H);
                for (int y = 0; y < r.H; y++) for (int x = 0; x < r.W; x++) re.P[y * r.W + x] = (byte)(page == null ? 0 : page.Get(r.X + x, r.Y + y));
            }
            Bits b = Refine(new MqDecoder(d, p, s.Start + s.Length), new byte[8192], r.W, r.H, template, re, 0, 0, (f & 2) != 0, at);
            Place(s, r, b, s.Type == 40);
        }

        // ------------------------------------------------------------------ text regions (6.4)

        sealed class TextParams
        {
            public bool Huff, Refine, Transposed; public int W, H, Instances, LogStrips, RefCorner, CombOp, DefPixel, DsOffset, RTemplate, CodeLen;
            public List<Bits> Symbols; public sbyte[] RAt = new sbyte[4];
            public MqDecoder Mq; public byte[] GrCx, IaId;
            public IntCtx Dt = new IntCtx(), Fs = new IntCtx(), Ds = new IntCtx(), It = new IntCtx(), Ri = new IntCtx(), Rdw = new IntCtx(), Rdh = new IntCtx(), Rdx = new IntCtx(), Rdy = new IntCtx();
            public BitReader Br; public HuffTable HFs, HDs, HDt, HRdw, HRdh, HRdx, HRdy, HRsize, HId;
        }

        static Bits DecodeText(TextParams t)
        {
            var b = new Bits(t.W, t.H);
            if (t.DefPixel != 0) for (int i = 0; i < b.P.Length; i++) b.P[i] = 1;
            int strips = 1 << t.LogStrips;
            int stripT = -(t.Huff ? t.HDt.Decode(t.Br) : DecodeInt(t.Mq, t.Dt)) * strips, firstS = 0, n = 0;
            while (n < t.Instances)
            {
                int dt = t.Huff ? t.HDt.Decode(t.Br) : DecodeInt(t.Mq, t.Dt);
                if (dt == Oob) break;
                stripT += dt * strips;
                bool first = true; int curS = 0;
                while (true)
                {
                    if (first)
                    {
                        int dfs = t.Huff ? t.HFs.Decode(t.Br) : DecodeInt(t.Mq, t.Fs);
                        if (dfs == Oob) return b;
                        firstS += dfs; curS = firstS; first = false;
                    }
                    else
                    {
                        int ds = t.Huff ? t.HDs.Decode(t.Br) : DecodeInt(t.Mq, t.Ds);
                        if (ds == Oob) break;
                        curS += ds + t.DsOffset;
                    }
                    int curT = strips == 1 ? 0 : t.Huff ? t.Br.Read(t.LogStrips) : DecodeInt(t.Mq, t.It);
                    int ti = stripT + curT;
                    int id = t.Huff ? t.HId.Decode(t.Br) : DecodeId(t.Mq, t.IaId, t.CodeLen);
                    Spend(20);
                    int ri = !t.Refine ? 0 : t.Huff ? t.Br.Read() : DecodeInt(t.Mq, t.Ri);
                    if (id < 0 || id >= t.Symbols.Count || t.Symbols[id] == null) { if (++n >= t.Instances) return b; continue; }
                    Bits ib = t.Symbols[id];
                    if (ri != 0)
                    {
                        int rdw, rdh, rdx, rdy;
                        if (t.Huff)
                        {
                            rdw = t.HRdw.Decode(t.Br); rdh = t.HRdh.Decode(t.Br); rdx = t.HRdx.Decode(t.Br); rdy = t.HRdy.Decode(t.Br);
                            int size = t.HRsize.Decode(t.Br);
                            t.Br.Align();
                            var mq = new MqDecoder(t.Br.D, t.Br.Pos, t.Br.Pos + size);
                            ib = Refine(mq, t.GrCx, ib.W + rdw, ib.H + rdh, t.RTemplate, ib, (rdw >> 1) + rdx, (rdh >> 1) + rdy, false, t.RAt);
                            t.Br.Pos += size;
                        }
                        else
                        {
                            rdw = DecodeInt(t.Mq, t.Rdw); rdh = DecodeInt(t.Mq, t.Rdh); rdx = DecodeInt(t.Mq, t.Rdx); rdy = DecodeInt(t.Mq, t.Rdy);
                            ib = Refine(t.Mq, t.GrCx, ib.W + rdw, ib.H + rdh, t.RTemplate, ib, (rdw >> 1) + rdx, (rdh >> 1) + rdy, false, t.RAt);
                        }
                    }
                    // Reference corner: 0 bottom left, 1 top left, 2 bottom right, 3 top right.
                    bool right = t.RefCorner >= 2, bottom = (t.RefCorner & 1) == 0;
                    if (!t.Transposed && right) curS += ib.W - 1;
                    else if (t.Transposed && bottom) curS += ib.H - 1;
                    int px = t.Transposed ? ti : curS, py = t.Transposed ? curS : ti;
                    Spend((long)ib.W * ib.H / 8);
                    b.Draw(ib, right ? px - ib.W + 1 : px, bottom ? py - ib.H + 1 : py, t.CombOp);
                    if (!t.Transposed && !right) curS += ib.W - 1;
                    else if (t.Transposed && !bottom) curS += ib.H - 1;
                    n++;
                }
            }
            return b;
        }

        List<Bits> InputSymbols(Segment s)
        {
            var l = new List<Bits>();
            foreach (int n in s.Refs) { Segment q; if (segs.TryGetValue(n, out q) && q.Symbols != null) l.AddRange(q.Symbols); }
            return l;
        }

        /// <summary>Custom Huffman tables among the referred segments, used in order of appearance.</summary>
        Queue<HuffTable> CustomTables(Segment s)
        {
            var l = new Queue<HuffTable>();
            foreach (int n in s.Refs) { Segment q; if (segs.TryGetValue(n, out q) && q.Table != null) l.Enqueue(q.Table); }
            return l;
        }

        static HuffTable Select(int choice, Queue<HuffTable> custom, params int[] standard)
        {
            if (choice < standard.Length) return HuffTable.Standard(standard[choice]);
            if (custom.Count == 0) throw new FormatException("missing JBIG2 Huffman table");
            return custom.Dequeue();
        }

        void TextRegion(Segment s)
        {
            byte[] d = s.Data; int p = s.Start, end = s.Start + s.Length;
            RegionInfo r = ReadRegion(d, p); p += 17;
            int f = I16(d, p); p += 2;
            var t = new TextParams
            {
                W = r.W, H = r.H, Huff = (f & 1) != 0, Refine = (f & 2) != 0, LogStrips = (f >> 2) & 3, RefCorner = (f >> 4) & 3, Transposed = (f & 0x40) != 0,
                CombOp = (f >> 7) & 3, DefPixel = (f >> 9) & 1, DsOffset = (f >> 10) & 31, RTemplate = (f >> 15) & 1
            };
            if (t.DsOffset > 15) t.DsOffset -= 32;
            int hf = 0;
            if (t.Huff) { hf = I16(d, p); p += 2; }
            if (t.Refine && t.RTemplate == 0) t.RAt = ReadAt(d, ref p, 2);
            t.Instances = I32(d, p); p += 4;
            t.Symbols = InputSymbols(s);
            t.GrCx = new byte[8192];
            if (t.Huff)
            {
                Queue<HuffTable> custom = CustomTables(s);
                t.HFs = Select(hf & 3, custom, 6, 7); t.HDs = Select((hf >> 2) & 3, custom, 8, 9, 10); t.HDt = Select((hf >> 4) & 3, custom, 11, 12, 13);
                t.HRdw = Select((hf >> 6) & 3, custom, 14, 15); t.HRdh = Select((hf >> 8) & 3, custom, 14, 15);
                t.HRdx = Select((hf >> 10) & 3, custom, 14, 15); t.HRdy = Select((hf >> 12) & 3, custom, 14, 15);
                t.HRsize = Select((hf >> 14) & 1, custom, 1);
                t.Br = new BitReader(d, p, end);
                t.HId = ReadSymbolCodes(t.Br, t.Symbols.Count);
            }
            else
            {
                t.CodeLen = Log2Ceil(t.Symbols.Count);
                t.IaId = new byte[1 << (t.CodeLen + 1)];
                t.Mq = new MqDecoder(d, p, end);
            }
            Place(s, r, DecodeText(t), s.Type == 4);
        }

        /// <summary>Symbol ID code lengths, themselves run-length and Huffman coded (7.4.3.1.7).</summary>
        static HuffTable ReadSymbolCodes(BitReader r, int symbols)
        {
            var rl = new int[35];
            for (int i = 0; i < 35; i++) rl[i] = r.Read(4);
            HuffTable runs = HuffTable.FromLengths(rl);
            var len = new int[symbols];
            for (int i = 0; i < symbols; )
            {
                int c = runs.Decode(r);
                if (c < 32) { len[i++] = c; continue; }
                int rep, v = 0;
                if (c == 32) { rep = r.Read(2) + 3; v = i > 0 ? len[i - 1] : 0; }
                else if (c == 33) rep = r.Read(3) + 3;
                else rep = r.Read(7) + 11;
                while (rep-- > 0 && i < symbols) len[i++] = v;
            }
            r.Align();
            return HuffTable.FromLengths(len);
        }

        // ------------------------------------------------------------------ symbol dictionaries (6.5)

        void SymbolDictionary(Segment s)
        {
            byte[] d = s.Data; int p = s.Start, end = s.Start + s.Length;
            int f = I16(d, p); p += 2;
            bool huff = (f & 1) != 0, refagg = (f & 2) != 0;
            int template = (f >> 10) & 3, rtemplate = (f >> 12) & 1;
            sbyte[] at = new sbyte[8], rat = new sbyte[4];
            if (!huff) at = ReadAt(d, ref p, template == 0 ? 4 : 1);
            if (refagg && rtemplate == 0) rat = ReadAt(d, ref p, 2);
            int exported = I32(d, p), fresh = I32(d, p + 4); p += 8;
            if (fresh < 0 || fresh > 1000000) throw new FormatException("bad JBIG2 symbol count");

            List<Bits> syms = InputSymbols(s);
            int input = syms.Count;
            byte[] gb = new byte[65536], gr = new byte[8192];
            if ((f & 0x100) != 0)
                for (int i = s.Refs.Length - 1; i >= 0; i--)
                {
                    Segment q;
                    if (!segs.TryGetValue(s.Refs[i], out q) || q.KeptGb == null) continue;
                    gb = (byte[])q.KeptGb.Clone(); gr = (byte[])q.KeptGr.Clone();
                    break;
                }

            HuffTable hdh = null, hdw = null, hbm = null, hagg = null; BitReader br = null; MqDecoder mq = null;
            if (huff)
            {
                Queue<HuffTable> custom = CustomTables(s);
                hdh = Select((f >> 2) & 3, custom, 4, 5); hdw = Select((f >> 4) & 3, custom, 2, 3);
                hbm = Select((f >> 6) & 1, custom, 1); hagg = Select((f >> 7) & 1, custom, 1);
                br = new BitReader(d, p, end);
            }
            else mq = new MqDecoder(d, p, end);

            IntCtx iadh = new IntCtx(), iadw = new IntCtx(), iaex = new IntCtx(), iaai = new IntCtx();
            int codeLen = Log2Ceil(input + fresh);
            if (huff && codeLen == 0) codeLen = 1;
            var tp = new TextParams
            {
                Huff = huff, Refine = true, RefCorner = 1, RTemplate = rtemplate, RAt = rat, Symbols = syms, Mq = mq, Br = br, GrCx = gr, CodeLen = codeLen,
                IaId = new byte[1 << (codeLen + 1)]
            };
            if (huff && refagg)
            {
                tp.HFs = HuffTable.Standard(6); tp.HDs = HuffTable.Standard(8); tp.HDt = HuffTable.Standard(11);
                tp.HRdw = tp.HRdh = tp.HRdx = tp.HRdy = HuffTable.Standard(15); tp.HRsize = HuffTable.Standard(1);
                var fixedLen = new int[input + fresh];
                for (int i = 0; i < fixedLen.Length; i++) fixedLen[i] = codeLen;
                tp.HId = HuffTable.FromLengths(fixedLen);
            }

            int height = 0, done = 0;
            while (done < fresh)
            {
                int dh = huff ? hdh.Decode(br) : DecodeInt(mq, iadh);
                if (dh == Oob) break;
                height += dh;
                int width = 0, total = 0; var widths = new List<int>();
                while (true)
                {
                    int dw = huff ? hdw.Decode(br) : DecodeInt(mq, iadw);
                    if (dw == Oob || done + widths.Count >= fresh) break;
                    width += dw; total += width;
                    if (huff && !refagg) { widths.Add(width); continue; }
                    if (!refagg) syms.Add(Generic(mq, gb, width, height, template, false, at, null));
                    else
                    {
                        int inst = huff ? hagg.Decode(br) : DecodeInt(mq, iaai);
                        if (inst != 1)
                        {
                            tp.W = width; tp.H = height; tp.Instances = inst;
                            syms.Add(DecodeText(tp));
                        }
                        else
                        {
                            int id = huff ? br.Read(codeLen) : DecodeId(mq, tp.IaId, codeLen);
                            int rdx = huff ? tp.HRdx.Decode(br) : DecodeInt(mq, tp.Rdx), rdy = huff ? tp.HRdy.Decode(br) : DecodeInt(mq, tp.Rdy);
                            Bits re = id < syms.Count ? syms[id] : new Bits(width, height);
                            if (huff)
                            {
                                int size = tp.HRsize.Decode(br);
                                br.Align();
                                syms.Add(Refine(new MqDecoder(d, br.Pos, br.Pos + size), gr, width, height, rtemplate, re, rdx, rdy, false, rat));
                                br.Pos += size;
                            }
                            else syms.Add(Refine(mq, gr, width, height, rtemplate, re, rdx, rdy, false, rat));
                        }
                    }
                    done++;
                }
                if (huff && !refagg && widths.Count > 0)
                {
                    int size = hbm.Decode(br);
                    br.Align();
                    Bits all;
                    if (size == 0) { all = Unpack(d, br.Pos, total, height); br.Pos += (total + 7) / 8 * height; }
                    else { int used; all = Mmr(d, br.Pos, size, total, height, out used); br.Pos += size; }
                    int x = 0;
                    foreach (int w in widths) { syms.Add(all.Slice(x, w)); x += w; done++; }
                }
                else if (huff && !refagg) break;
            }

            // Export flags are run-length coded, starting with "not exported".
            s.Symbols = new List<Bits>();
            bool ex = false; int e = 0, zero = 0;
            while (e < syms.Count && zero < 3)
            {
                int run = huff ? HuffTable.Standard(1).Decode(br) : DecodeInt(mq, iaex);
                if (run == Oob || run < 0) break;
                zero = run == 0 ? zero + 1 : 0;
                for (; run > 0 && e < syms.Count; run--, e++) if (ex) s.Symbols.Add(syms[e]);
                ex = !ex;
            }
            if (s.Symbols.Count == 0 && exported == fresh) s.Symbols = syms.GetRange(input, syms.Count - input);
            if ((f & 0x200) != 0) { s.KeptGb = gb; s.KeptGr = gr; }
        }

        // ------------------------------------------------------------------ halftones (6.6, 6.7)

        void PatternDictionary(Segment s)
        {
            byte[] d = s.Data; int p = s.Start;
            int f = d[p], pw = d[p + 1], ph = d[p + 2], max = I32(d, p + 3), template = (f >> 1) & 3; p += 7;
            if (max < 0 || max > 65535 || pw == 0 || ph == 0) throw new FormatException("bad JBIG2 pattern dictionary");
            int w = (max + 1) * pw, used;
            var at = new sbyte[] { (sbyte)-pw, 0, -3, -1, 2, -2, -2, -2 };
            Bits all = (f & 1) != 0 ? Mmr(d, p, s.Start + s.Length - p, w, ph, out used) : Generic(new MqDecoder(d, p, s.Start + s.Length), new byte[65536], w, ph, template, false, at, null);
            s.Patterns = new List<Bits>();
            for (int i = 0; i <= max; i++) s.Patterns.Add(all.Slice(i * pw, pw));
        }

        void HalftoneRegion(Segment s)
        {
            byte[] d = s.Data; int p = s.Start, end = s.Start + s.Length;
            RegionInfo r = ReadRegion(d, p); p += 17;
            int f = d[p++], template = (f >> 1) & 3, op = (f >> 4) & 7;
            bool mmr = (f & 1) != 0;
            int gw = I32(d, p), gh = I32(d, p + 4), gx = I32(d, p + 8), gy = I32(d, p + 12), rx = I16(d, p + 16), ry = I16(d, p + 18); p += 20;
            List<Bits> pats = null;
            foreach (int n in s.Refs) { Segment q; if (segs.TryGetValue(n, out q) && q.Patterns != null) pats = q.Patterns; }
            if (pats == null || pats.Count == 0) throw new FormatException("missing JBIG2 patterns");
            int pw = pats[0].W, ph = pats[0].H, bpp = Log2Ceil(pats.Count);
            if (gw < 0 || gh < 0) throw new FormatException("bad JBIG2 halftone grid");
            Spend(gw > 0 && gh > 0 && gw > long.MaxValue / 4 / gh ? long.MaxValue / 2 : 4L * gw * gh);
            Spend((long)gw * gh / 8 * Math.Max(8, Math.Min(1 << 20, pw * ph)) / 8);
            var b = new Bits(r.W, r.H);
            if ((f & 0x80) != 0) for (int i = 0; i < b.P.Length; i++) b.P[i] = 1;
            Bits skip = null;
            if ((f & 8) != 0)
            {
                skip = new Bits(gw, gh);
                for (int m = 0; m < gh; m++)
                    for (int n = 0; n < gw; n++)
                    {
                        int x = (gx + m * ry + n * rx) >> 8, y = (gy + m * rx - n * ry) >> 8;
                        if (x + pw <= 0 || x >= r.W || y + ph <= 0 || y >= r.H) skip.P[m * gw + n] = 1;
                    }
            }
            var gray = new int[checked(gw * gh)];
            MqDecoder mq = mmr ? null : new MqDecoder(d, p, end);
            var cx = new byte[65536];
            var at = new sbyte[] { (sbyte)(template <= 1 ? 3 : 2), -1, -3, -1, 2, -2, -2, -2 };
            Bits prev = null;
            for (int j = bpp - 1; j >= 0; j--)
            {
                Bits plane;
                if (mmr) { int used; plane = Mmr(d, p, end - p, gw, gh, out used); p += used; }
                else plane = Generic(mq, cx, gw, gh, template, false, at, skip);
                if (prev != null) for (int i = 0; i < plane.P.Length; i++) plane.P[i] ^= prev.P[i];
                for (int i = 0; i < gray.Length; i++) gray[i] |= plane.P[i] << j;
                prev = plane;
            }
            for (int m = 0; m < gh; m++)
                for (int n = 0; n < gw; n++)
                    b.Draw(pats[Math.Min(pats.Count - 1, gray[m * gw + n])], (gx + m * ry + n * rx) >> 8, (gy + m * rx - n * ry) >> 8, op);
            Place(s, r, b, s.Type == 20);
        }
    }
}
