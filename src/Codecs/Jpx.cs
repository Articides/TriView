using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace TriView
{
    /// <summary>JPEG 2000 decoder (ITU T.800): JP2 files and raw code streams.</summary>
    sealed class JpxDecoder
    {
        sealed class CompInfo { public int Prec, Dx, Dy; public bool Signed; }

        sealed class Coding
        {
            public int Levels, Xcb, Ycb, Style; public bool Reversible; public int[] Ppx, Ppy;
        }

        sealed class Quant { public int Style, Guard; public int[] Exp, Man; }

        sealed class Tile
        {
            public int X0, Y0, X1, Y1; public int Order, Layers, Mct; public bool Sop, Eph;
            public Coding[] Cod; public Quant[] Q; public List<int[]> Poc;
            public TileComp[] Comps; public List<byte[]> Parts = new List<byte[]>();
        }

        sealed class TileComp { public int X0, Y0, X1, Y1; public Res[] R; public float[] F; public int[] I; }

        sealed class Res { public int X0, Y0, X1, Y1, Ppx, Ppy, Pw, Ph; public Band[] Bands; public int[] NextLayer; }

        sealed class Band
        {
            public int Type;             // 0 LL, 1 HL, 2 LH, 3 HH
            public int X0, Y0, X1, Y1, Mb; public float Step; public Precinct[] P;
        }

        sealed class Precinct { public int Cw, Ch; public Block[] Blocks; public TagTree Incl, Zero; }

        sealed class Block
        {
            public int X0, Y0, X1, Y1, ZeroPlanes, LBlock = 3, Passes; public bool Included;
            public List<Segment> Segs = new List<Segment>();
        }

        sealed class Segment { public int MaxPasses, Passes, Pending, PendingLen; public List<ArraySegment<byte>> Data = new List<ArraySegment<byte>>(); }

        sealed class TagTree
        {
            readonly int[][] val, low; readonly int[] w; readonly int levels;
            public TagTree(int width, int height)
            {
                var v = new List<int[]>(); var ws = new List<int>();
                int cw = width, ch = height;
                while (true)
                {
                    v.Add(new int[Math.Max(1, cw * ch)]); ws.Add(cw);
                    if (cw <= 1 && ch <= 1) break;
                    cw = (cw + 1) / 2; ch = (ch + 1) / 2;
                }
                val = v.ToArray(); w = ws.ToArray(); levels = val.Length;
                low = new int[levels][];
                for (int i = 0; i < levels; i++) { low[i] = new int[val[i].Length]; for (int k = 0; k < val[i].Length; k++) val[i][k] = int.MaxValue; }
            }

            /// <summary>Reads until the value is known to be below the threshold or at least equal to it.</summary>
            public bool Decode(PacketBits b, int x, int y, int threshold)
            {
                int lo = 0;
                for (int l = levels - 1; l >= 0; l--)
                {
                    int i = (y >> l) * w[l] + (x >> l);
                    if (low[l][i] < lo) low[l][i] = lo; else lo = low[l][i];
                    while (lo < threshold && lo < val[l][i])
                    {
                        if (b.Read() != 0) val[l][i] = lo; else lo++;
                    }
                    low[l][i] = lo;
                }
                return val[0][y * w[0] + x] < threshold;
            }

            public int Value(PacketBits b, int x, int y)
            {
                int t = 1;
                while (!Decode(b, x, y, t)) if (++t > 80) return 80;
                return val[0][y * w[0] + x];
            }
        }

        sealed class PacketBits
        {
            readonly byte[] d; public int P; int cur, left; bool stuffed;
            public PacketBits(byte[] data, int p) { d = data; P = p; }
            public int Read()
            {
                if (left == 0)
                {
                    cur = P < d.Length ? d[P] : 0; P++;
                    left = stuffed ? 7 : 8;
                    stuffed = cur == 0xFF;
                }
                return (cur >> --left) & 1;
            }
            public int Read(int n) { int v = 0; while (n-- > 0) v = (v << 1) | Read(); return v; }
            public void Align() { left = 0; if (stuffed) { P++; stuffed = false; } }
        }

        // ------------------------------------------------------------------ public result

        public int Width, Height, Components;
        /// <summary>Interleaved 8 bit samples.</summary>
        public byte[] Data;
        /// <summary>Enumerated colour space of the JP2 header (16 sRGB, 17 grey, 18 sYCC, 12 CMYK), 0 when unknown.</summary>
        public int ColorSpace;
        /// <summary>Index of an opacity channel or -1.</summary>
        public int Alpha = -1;

        byte[] d;
        CompInfo[] ci; int xs, ys, xo, yo, tw, th, txo, tyo, tilesX, tilesY;
        Tile defaults; readonly Dictionary<int, Tile> tiles = new Dictionary<int, Tile>();
        int[][] palette; byte[][] cmap;

        public static JpxDecoder Decode(byte[] data)
        {
            var j = new JpxDecoder { d = data };
            j.Run();
            return j;
        }

        int U16(int p) { return p + 1 < d.Length ? (d[p] << 8) | d[p + 1] : 0; }
        int I32(int p) { return (U16(p) << 16) | U16(p + 2); }
        static int CeilDiv(int a, int b) { return a >= 0 ? (int)(((long)a + b - 1) / b) : -(-a / b); }
        static int CeilShift(int a, int s) { return (int)(((long)a + (1L << s) - 1) >> s); }
        static int FloorLog2(int v) { int l = 0; while (v > 1) { v >>= 1; l++; } return l; }

        void Run()
        {
            int start = 0;
            if (!(d.Length > 2 && d[0] == 0xFF && d[1] == 0x4F)) start = Boxes(0, d.Length);
            if (start < 0)
            {
                for (int i = 0; i + 3 < d.Length && start < 0; i++) if (d[i] == 0xFF && d[i + 1] == 0x4F && d[i + 2] == 0xFF && d[i + 3] == 0x51) start = i;
                if (start < 0) throw new FormatException("no JPEG 2000 code stream");
            }
            CodeStream(start);
            foreach (Tile t in tiles.Values)
            {
                BuildTile(t);
                try { Packets(t); } catch (IndexOutOfRangeException) { }
            }
            Assemble();
        }

        int Boxes(int p, int end)
        {
            int cs = -1;
            while (p + 8 <= end)
            {
                long len = (uint)I32(p); int type = I32(p + 4), body = p + 8;
                if (len == 1) { len = ((long)(uint)I32(p + 8) << 32) | (uint)I32(p + 12); body = p + 16; }
                if (len == 0) len = end - p;
                if (len < 8) break;
                int stop = (int)Math.Min(end, p + len);
                switch (type)
                {
                    case 0x6A703268: Boxes(body, stop); break;                                   // jp2h
                    case 0x636F6C72: if (ColorSpace == 0 && d[body] == 1) ColorSpace = I32(body + 3); break;     // colr
                    case 0x70636C72:                                                              // pclr
                        {
                            int ne = U16(body), nc = d[body + 2], q = body + 3 + nc;
                            palette = new int[nc][];
                            for (int c = 0; c < nc; c++) palette[c] = new int[ne];
                            for (int e = 0; e < ne; e++)
                                for (int c = 0; c < nc; c++)
                                {
                                    int bits = (d[body + 3 + c] & 0x7F) + 1;
                                    int v = bits > 8 ? U16(q) : (q < d.Length ? d[q] : 0); q += bits > 8 ? 2 : 1;
                                    palette[c][e] = bits > 8 ? v >> (bits - 8) : bits < 8 ? v * 255 / ((1 << bits) - 1) : v;
                                }
                            break;
                        }
                    case 0x636D6170:                                                              // cmap
                        {
                            int n = (stop - body) / 4;
                            cmap = new byte[n][];
                            for (int i = 0; i < n; i++) cmap[i] = new[] { (byte)U16(body + i * 4), d[body + i * 4 + 2], d[body + i * 4 + 3] };
                            break;
                        }
                    case 0x63646566:                                                              // cdef
                        {
                            int n = U16(body);
                            for (int i = 0; i < n; i++) if (U16(body + 4 + i * 6) == 1 || U16(body + 4 + i * 6) == 2) Alpha = U16(body + 2 + i * 6);
                            break;
                        }
                    case 0x6A703263: if (cs < 0) cs = body; break;                                // jp2c
                }
                p = stop;
            }
            return cs;
        }

        // ------------------------------------------------------------------ code stream headers

        void CodeStream(int p)
        {
            p += 2;
            defaults = new Tile();
            Tile cur = defaults;
            while (p + 2 <= d.Length)
            {
                int m = U16(p); p += 2;
                if (m == 0xFFD9) break;
                int len = U16(p), q = p + 2;
                switch (m)
                {
                    case 0xFF51:
                        {
                            xs = I32(q + 2); ys = I32(q + 6); xo = I32(q + 10); yo = I32(q + 14); tw = I32(q + 18); th = I32(q + 22); txo = I32(q + 26); tyo = I32(q + 30);
                            int n = U16(q + 34);
                            if (n < 1 || n > 64 || tw <= 0 || th <= 0 || xs <= xo || ys <= yo) throw new FormatException("bad JPEG 2000 size");
                            ci = new CompInfo[n];
                            for (int i = 0; i < n; i++)
                                ci[i] = new CompInfo { Prec = (d[q + 36 + i * 3] & 0x7F) + 1, Signed = (d[q + 36 + i * 3] & 0x80) != 0, Dx = Math.Max(1, (int)d[q + 37 + i * 3]), Dy = Math.Max(1, (int)d[q + 38 + i * 3]) };
                            tilesX = CeilDiv(xs - txo, tw); tilesY = CeilDiv(ys - tyo, th);
                            if ((long)tilesX * tilesY > 65535) throw new FormatException("too many JPEG 2000 tiles");
                            defaults.Cod = new Coding[n]; defaults.Q = new Quant[n];
                            break;
                        }
                    case 0xFF52:
                        {
                            int s = d[q];
                            cur.Sop = (s & 2) != 0; cur.Eph = (s & 4) != 0;
                            cur.Order = d[q + 1]; cur.Layers = U16(q + 2); cur.Mct = d[q + 4];
                            Coding c = ReadCoding(q + 5, (s & 1) != 0);
                            for (int i = 0; i < ci.Length; i++) if (cur == defaults || !specific.Contains(Key(cur, i, 0))) cur.Cod[i] = c;
                            break;
                        }
                    case 0xFF53:
                        {
                            int c = ci.Length < 257 ? d[q++] : U16(q); if (ci.Length >= 257) q += 2;
                            int s = d[q++];
                            if (c < ci.Length) { cur.Cod[c] = ReadCoding(q, (s & 1) != 0); if (cur != defaults) specific.Add(Key(cur, c, 0)); }
                            break;
                        }
                    case 0xFF5C:
                        {
                            Quant z = ReadQuant(q, p + len);
                            for (int i = 0; i < ci.Length; i++) if (cur == defaults || !specific.Contains(Key(cur, i, 1))) cur.Q[i] = z;
                            break;
                        }
                    case 0xFF5D:
                        {
                            int c = ci.Length < 257 ? d[q++] : U16(q); if (ci.Length >= 257) q += 2;
                            if (c < ci.Length) { cur.Q[c] = ReadQuant(q, p + len); if (cur != defaults) specific.Add(Key(cur, c, 1)); }
                            break;
                        }
                    case 0xFF5F:
                        {
                            bool wide = ci.Length >= 257; int size = wide ? 9 : 7;
                            cur.Poc = cur.Poc == null || cur == defaults ? new List<int[]>() : new List<int[]>(cur.Poc);
                            for (; q + size <= p + len; q += size)
                                cur.Poc.Add(wide ? new[] { d[q], U16(q + 1), U16(q + 3), d[q + 5], U16(q + 6), d[q + 8] } : new[] { d[q], d[q + 1], U16(q + 2), d[q + 4], d[q + 5], (int)d[q + 6] });
                            break;
                        }
                    case 0xFF90:
                        {
                            int index = U16(q), psot = I32(q + 2), sot = p - 2;
                            if (ci == null) throw new FormatException("JPEG 2000 tile before size");
                            if (!tiles.TryGetValue(index, out cur))
                            {
                                if (index >= tilesX * tilesY) return;
                                cur = new Tile { Order = defaults.Order, Layers = defaults.Layers, Mct = defaults.Mct, Sop = defaults.Sop, Eph = defaults.Eph, Poc = defaults.Poc, Cod = (Coding[])defaults.Cod.Clone(), Q = (Quant[])defaults.Q.Clone() };
                                int px = index % tilesX, py = index / tilesX;
                                cur.X0 = Math.Max(txo + px * tw, xo); cur.Y0 = Math.Max(tyo + py * th, yo);
                                cur.X1 = (int)Math.Min((long)txo + (px + 1L) * tw, xs); cur.Y1 = (int)Math.Min((long)tyo + (py + 1L) * th, ys);
                                tiles[index] = cur;
                            }
                            tileEnd = psot == 0 ? d.Length : Math.Min(d.Length, sot + psot);
                            if (tileEnd < p) tileEnd = d.Length;
                            break;
                        }
                    case 0xFF93:
                        {
                            int from = p, n = Math.Max(0, tileEnd - from);
                            var part = new byte[n];
                            Buffer.BlockCopy(d, from, part, 0, n);
                            if (cur != defaults) cur.Parts.Add(part);
                            p = Math.Max(from, tileEnd);
                            cur = defaults;
                            continue;
                        }
                    case 0xFF60: case 0xFF61: throw new FormatException("packed JPEG 2000 packet headers are not supported");
                }
                if (len < 2) break;
                p += len;
            }
            if (ci == null) throw new FormatException("JPEG 2000 size missing");
        }

        int tileEnd; readonly HashSet<long> specific = new HashSet<long>();
        long Key(Tile t, int comp, int kind)
        {
            foreach (var kv in tiles) if (kv.Value == t) return ((long)kv.Key << 24) | (uint)(comp << 1) | (uint)kind;
            return -1;
        }

        Coding ReadCoding(int q, bool precincts)
        {
            var c = new Coding { Levels = Math.Min(32, (int)d[q]), Xcb = (d[q + 1] & 15) + 2, Ycb = (d[q + 2] & 15) + 2, Style = d[q + 3], Reversible = d[q + 4] == 1 };
            c.Ppx = new int[c.Levels + 1]; c.Ppy = new int[c.Levels + 1];
            for (int i = 0; i <= c.Levels; i++)
            {
                c.Ppx[i] = precincts ? d[q + 5 + i] & 15 : 15;
                c.Ppy[i] = precincts ? d[q + 5 + i] >> 4 : 15;
            }
            return c;
        }

        Quant ReadQuant(int q, int end)
        {
            var z = new Quant { Style = d[q] & 31, Guard = d[q] >> 5 }; q++;
            var e = new List<int>(); var m = new List<int>();
            if (z.Style == 0) for (; q < end; q++) { e.Add(d[q] >> 3); m.Add(0); }
            else for (; q + 1 < end; q += 2) { int v = U16(q); e.Add(v >> 11); m.Add(v & 0x7FF); }
            if (e.Count == 0) { e.Add(0); m.Add(0); }
            z.Exp = e.ToArray(); z.Man = m.ToArray();
            return z;
        }

        // ------------------------------------------------------------------ tile structure (Annex B)

        void BuildTile(Tile t)
        {
            int n = ci.Length;
            t.Comps = new TileComp[n];
            for (int c = 0; c < n; c++)
            {
                CompInfo info = ci[c]; Coding cod = t.Cod[c]; Quant q = t.Q[c];
                if (cod == null || q == null) throw new FormatException("JPEG 2000 coding parameters missing");
                var tc = new TileComp { X0 = CeilDiv(t.X0, info.Dx), Y0 = CeilDiv(t.Y0, info.Dy), X1 = CeilDiv(t.X1, info.Dx), Y1 = CeilDiv(t.Y1, info.Dy) };
                t.Comps[c] = tc;
                tc.R = new Res[cod.Levels + 1];
                for (int r = 0; r <= cod.Levels; r++)
                {
                    int nl = cod.Levels - r;
                    var res = new Res { X0 = CeilShift(tc.X0, nl), Y0 = CeilShift(tc.Y0, nl), X1 = CeilShift(tc.X1, nl), Y1 = CeilShift(tc.Y1, nl), Ppx = cod.Ppx[r], Ppy = cod.Ppy[r] };
                    res.Pw = res.X1 > res.X0 ? CeilShift(res.X1, res.Ppx) - (res.X0 >> res.Ppx) : 0;
                    res.Ph = res.Y1 > res.Y0 ? CeilShift(res.Y1, res.Ppy) - (res.Y0 >> res.Ppy) : 0;
                    tc.R[r] = res;
                    res.NextLayer = new int[res.Pw * res.Ph];
                    int half = r == 0 ? 0 : 1, nb = r == 0 ? cod.Levels : nl + 1;
                    int cbw = Math.Min(cod.Xcb, res.Ppx - half), cbh = Math.Min(cod.Ycb, res.Ppy - half);
                    if (cbw < 0) cbw = 0; if (cbh < 0) cbh = 0;
                    res.Bands = new Band[r == 0 ? 1 : 3];
                    for (int b = 0; b < res.Bands.Length; b++)
                    {
                        int type = r == 0 ? 0 : b + 1, ox = type & 1, oy = type >> 1;
                        var band = new Band { Type = type };
                        if (nb == 0) { band.X0 = tc.X0; band.Y0 = tc.Y0; band.X1 = tc.X1; band.Y1 = tc.Y1; }
                        else
                        {
                            int sx = ox << (nb - 1), sy = oy << (nb - 1);
                            band.X0 = CeilShift(tc.X0 - sx, nb); band.X1 = CeilShift(tc.X1 - sx, nb); band.Y0 = CeilShift(tc.Y0 - sy, nb); band.Y1 = CeilShift(tc.Y1 - sy, nb);
                        }
                        int qi = r == 0 ? 0 : 3 * (r - 1) + b + 1, exp, man;
                        if (q.Style == 1) { exp = q.Exp[0] - (r == 0 ? 0 : r - 1); man = q.Man[0]; }
                        else { int k = Math.Min(qi, q.Exp.Length - 1); exp = q.Exp[k]; man = q.Man[k]; }
                        band.Mb = q.Guard + exp - 1;
                        int gain = type == 0 ? 0 : type == 3 ? 2 : 1;
                        band.Step = cod.Reversible ? 1 : (float)(Math.Pow(2, info.Prec + gain - exp) * (1 + man / 2048.0));
                        band.P = new Precinct[res.Pw * res.Ph];
                        for (int py = 0; py < res.Ph; py++)
                            for (int px = 0; px < res.Pw; px++)
                            {
                                int wx = ((res.X0 >> res.Ppx) + px) << (res.Ppx - half), wy = ((res.Y0 >> res.Ppy) + py) << (res.Ppy - half);
                                int x0 = Math.Max(band.X0, wx), y0 = Math.Max(band.Y0, wy);
                                int x1 = (int)Math.Min(band.X1, wx + (1L << (res.Ppx - half))), y1 = (int)Math.Min(band.Y1, wy + (1L << (res.Ppy - half)));
                                var pr = new Precinct();
                                band.P[py * res.Pw + px] = pr;
                                if (x1 <= x0 || y1 <= y0) { pr.Blocks = new Block[0]; continue; }
                                int cx0 = x0 >> cbw, cy0 = y0 >> cbh, cx1 = CeilShift(x1, cbw), cy1 = CeilShift(y1, cbh);
                                pr.Cw = cx1 - cx0; pr.Ch = cy1 - cy0;
                                pr.Blocks = new Block[checked(pr.Cw * pr.Ch)];
                                for (int y = 0; y < pr.Ch; y++)
                                    for (int x = 0; x < pr.Cw; x++)
                                        pr.Blocks[y * pr.Cw + x] = new Block
                                        {
                                            X0 = Math.Max(x0, (cx0 + x) << cbw), Y0 = Math.Max(y0, (cy0 + y) << cbh),
                                            X1 = Math.Min(x1, (cx0 + x + 1) << cbw), Y1 = Math.Min(y1, (cy0 + y + 1) << cbh)
                                        };
                                pr.Incl = new TagTree(pr.Cw, pr.Ch); pr.Zero = new TagTree(pr.Cw, pr.Ch);
                            }
                        res.Bands[b] = band;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ packets

        byte[] pd; int pp;

        void Packets(Tile t)
        {
            int total = 0;
            foreach (byte[] b in t.Parts) total += b.Length;
            pd = new byte[total]; pp = 0;
            int o = 0;
            foreach (byte[] b in t.Parts) { Buffer.BlockCopy(b, 0, pd, o, b.Length); o += b.Length; }
            int maxRes = 0;
            foreach (TileComp c in t.Comps) maxRes = Math.Max(maxRes, c.R.Length);
            if (t.Poc != null && t.Poc.Count > 0)
                foreach (int[] v in t.Poc) { if (!Progress(t, v[5], v[0], Math.Min(maxRes, v[3]), v[1], Math.Min(t.Comps.Length, v[4] == 0 ? 256 : v[4]), Math.Min(t.Layers, v[2]))) return; }
            else Progress(t, t.Order, 0, maxRes, 0, t.Comps.Length, t.Layers);
        }

        bool Progress(Tile t, int order, int r0, int r1, int c0, int c1, int layers)
        {
            switch (order)
            {
                case 0:
                    for (int l = 0; l < layers; l++) for (int r = r0; r < r1; r++) for (int c = c0; c < c1; c++)
                                if (!AllPrecincts(t, c, r, l)) return false;
                    return true;
                case 1:
                    for (int r = r0; r < r1; r++) for (int l = 0; l < layers; l++) for (int c = c0; c < c1; c++)
                                if (!AllPrecincts(t, c, r, l)) return false;
                    return true;
                case 2:
                    for (int r = r0; r < r1; r++)
                        if (!Positions(t, r, r + 1, c0, c1, layers)) return false;
                    return true;
                case 3: return Positions(t, r0, r1, c0, c1, layers);
                case 4:
                    for (int c = c0; c < c1; c++) if (!Positions(t, r0, r1, c, c + 1, layers)) return false;
                    return true;
            }
            return false;
        }

        bool AllPrecincts(Tile t, int c, int r, int l)
        {
            if (r >= t.Comps[c].R.Length) return true;
            Res res = t.Comps[c].R[r];
            for (int k = 0; k < res.Pw * res.Ph; k++) if (!Packet(t, c, r, k, l)) return false;
            return true;
        }

        /// <summary>Position driven progressions: visits precincts by their top left corner on the reference grid.</summary>
        bool Positions(Tile t, int r0, int r1, int c0, int c1, int layers)
        {
            long stepX = long.MaxValue, stepY = long.MaxValue;
            for (int c = c0; c < c1; c++)
                for (int r = r0; r < Math.Min(r1, t.Comps[c].R.Length); r++)
                {
                    int nl = t.Comps[c].R.Length - 1 - r; Res res = t.Comps[c].R[r];
                    stepX = Math.Min(stepX, (long)ci[c].Dx << (res.Ppx + nl)); stepY = Math.Min(stepY, (long)ci[c].Dy << (res.Ppy + nl));
                }
            if (stepX == long.MaxValue) return true;
            for (long y = t.Y0; y < t.Y1; y = (y / stepY + 1) * stepY)
                for (long x = t.X0; x < t.X1; x = (x / stepX + 1) * stepX)
                    for (int c = c0; c < c1; c++)
                        for (int r = r0; r < Math.Min(r1, t.Comps[c].R.Length); r++)
                        {
                            Res res = t.Comps[c].R[r];
                            if (res.Pw == 0 || res.Ph == 0) continue;
                            int nl = t.Comps[c].R.Length - 1 - r; long dx = ci[c].Dx, dy = ci[c].Dy;
                            if (!(y % (dy << (res.Ppy + nl)) == 0 || (y == t.Y0 && (((long)res.Y0 << nl) & ((1L << (res.Ppy + nl)) - 1)) != 0))) continue;
                            if (!(x % (dx << (res.Ppx + nl)) == 0 || (x == t.X0 && (((long)res.X0 << nl) & ((1L << (res.Ppx + nl)) - 1)) != 0))) continue;
                            long rx = (x + (dx << nl) - 1) / (dx << nl), ry = (y + (dy << nl) - 1) / (dy << nl);
                            int k = (int)((rx >> res.Ppx) - (res.X0 >> res.Ppx)) + (int)((ry >> res.Ppy) - (res.Y0 >> res.Ppy)) * res.Pw;
                            if (k < 0 || k >= res.Pw * res.Ph) continue;
                            for (int l = 0; l < layers; l++) if (!Packet(t, c, r, k, l)) return false;
                        }
            return true;
        }

        /// <summary>Reads one packet. False when the data is used up.</summary>
        bool Packet(Tile t, int c, int r, int k, int layer)
        {
            Res res = t.Comps[c].R[r];
            if (res.NextLayer[k] > layer) return true;       // already delivered by an earlier progression
            res.NextLayer[k] = layer + 1;
            if (pp >= pd.Length) return false;
            if (pp + 6 <= pd.Length && pd[pp] == 0xFF && pd[pp + 1] == 0x91) pp += 6;
            var b = new PacketBits(pd, pp);
            int style = t.Cod[c].Style;
            var included = new List<Block>();
            if (b.Read() != 0)
                foreach (Band band in res.Bands)
                {
                    Precinct pr = band.P[k];
                    for (int i = 0; i < pr.Blocks.Length; i++)
                    {
                        Block cb = pr.Blocks[i]; int x = i % pr.Cw, y = i / pr.Cw;
                        if (!cb.Included)
                        {
                            if (!pr.Incl.Decode(b, x, y, layer + 1)) continue;
                            cb.Included = true;
                            cb.ZeroPlanes = pr.Zero.Value(b, x, y);
                        }
                        else if (b.Read() == 0) continue;
                        int n;
                        if (b.Read() == 0) n = 1;
                        else if (b.Read() == 0) n = 2;
                        else
                        {
                            n = b.Read(2);
                            if (n < 3) n += 3;
                            else { n = b.Read(5); if (n < 31) n += 6; else n = b.Read(7) + 37; }
                        }
                        while (b.Read() != 0) { cb.LBlock++; if (cb.LBlock > 60) return false; }
                        while (n > 0)
                        {
                            Segment s = cb.Segs.Count > 0 ? cb.Segs[cb.Segs.Count - 1] : null;
                            if (s == null || s.Passes + s.Pending >= s.MaxPasses)
                            {
                                int max = 1 << 20;
                                if ((style & 4) != 0) max = 1;
                                else if ((style & 1) != 0) max = s == null ? 10 : s.MaxPasses == 1 || s.MaxPasses == 10 ? 2 : 1;
                                s = new Segment { MaxPasses = max };
                                cb.Segs.Add(s);
                            }
                            int take = Math.Min(n, s.MaxPasses - s.Passes - s.Pending);
                            int bits = cb.LBlock + FloorLog2(take);
                            s.PendingLen = bits > 31 ? int.MaxValue : b.Read(bits);
                            s.Pending = take;
                            n -= take;
                        }
                        included.Add(cb);
                    }
                }
            b.Align();
            pp = b.P;
            if (pp + 2 <= pd.Length && pd[pp] == 0xFF && pd[pp + 1] == 0x92) pp += 2;
            foreach (Block cb in included)
                foreach (Segment s in cb.Segs)
                {
                    if (s.Pending == 0) continue;
                    int len = Math.Min(s.PendingLen, pd.Length - pp);
                    if (len > 0) s.Data.Add(new ArraySegment<byte>(pd, pp, len));
                    s.Passes += s.Pending; s.Pending = 0;
                    if (len < s.PendingLen) { pp = pd.Length; return false; }
                    pp += len;
                }
            return true;
        }

        // ------------------------------------------------------------------ code block decoding (Annex D)

        static readonly byte[][] ZeroCtx = MakeZeroContexts();

        // Neighbour summary: bits 0-2 diagonal count, 3-4 vertical count, 5-6 horizontal count.
        static byte[][] MakeZeroContexts()
        {
            var r = new byte[4][];
            for (int t = 0; t < 4; t++)
            {
                r[t] = new byte[128];
                for (int i = 0; i < 128; i++)
                {
                    int dg = i & 7, v = (i >> 3) & 3, h = i >> 5, c;
                    if (t == 3)
                    {
                        int hv = h + v;
                        c = dg >= 3 ? 8 : dg == 2 ? (hv >= 1 ? 7 : 6) : dg == 1 ? (hv >= 2 ? 5 : hv == 1 ? 4 : 3) : hv >= 2 ? 2 : hv;
                    }
                    else
                    {
                        if (t == 1) { int s = h; h = v; v = s; }
                        c = h >= 2 ? 8 : h == 1 ? (v >= 1 ? 7 : dg >= 1 ? 6 : 5) : v >= 2 ? 4 : v == 1 ? 3 : dg >= 2 ? 2 : dg;
                    }
                    r[t][i] = (byte)c;
                }
            }
            return r;
        }

        sealed class RawBits
        {
            readonly byte[] d; int p, cur, left; bool ff;
            public RawBits(byte[] data) { d = data; }
            public int Read()
            {
                if (left == 0) { cur = p < d.Length ? d[p] : 0xFF; p++; left = ff ? 7 : 8; ff = cur == 0xFF; }
                return (cur >> --left) & 1;
            }
        }

        sealed class T1
        {
            readonly int w, h, st; readonly byte[] nb, sig, neg, seen, refined; public readonly int[] Mag;
            readonly byte[] zc; readonly bool causal; readonly byte[] cx = new byte[19];
            MqDecoder mq; RawBits raw; int one;

            public T1(int width, int height, int bandType, bool verticalCausal)
            {
                w = width; h = height; st = w + 2; causal = verticalCausal; zc = ZeroCtx[bandType];
                int n = st * (h + 2);
                nb = new byte[n]; sig = new byte[n]; neg = new byte[n]; seen = new byte[n]; refined = new byte[n]; Mag = new int[n];
                Reset();
            }

            void Reset() { Array.Clear(cx, 0, 19); cx[0] = 4 << 1; cx[17] = 3 << 1; cx[18] = 46 << 1; }

            public int Index(int x, int y) { return (y + 1) * st + x + 1; }
            public bool Negative(int i) { return neg[i] != 0; }

            void Significant(int i, int y, int sign)
            {
                sig[i] = 1; neg[i] = (byte)sign; Mag[i] = one;
                nb[i - 1] += 32; nb[i + 1] += 32;
                nb[i + st] += 8; nb[i + st - 1]++; nb[i + st + 1]++;
                if (!causal || (y & 3) != 0) { nb[i - st] += 8; nb[i - st - 1]++; nb[i - st + 1]++; }
            }

            int Sign(int i, int y)
            {
                if (raw != null) return raw.Read();
                int hc = Contribution(i - 1) + Contribution(i + 1), vc = Contribution(i - st) + (causal && (y & 3) == 3 ? 0 : Contribution(i + st));
                hc = hc > 1 ? 1 : hc < -1 ? -1 : hc; vc = vc > 1 ? 1 : vc < -1 ? -1 : vc;
                int flip = 0;
                if (hc < 0 || (hc == 0 && vc < 0)) { flip = 1; hc = -hc; vc = -vc; }
                int c = hc == 0 ? (vc == 0 ? 9 : 10) : 12 + vc;
                return mq.Decode(cx, c) ^ flip;
            }

            int Contribution(int i) { return sig[i] == 0 ? 0 : neg[i] != 0 ? -1 : 1; }

            public void Run(Block cb, int style, int planes)
            {
                int bp = planes - 1 - cb.ZeroPlanes, pass = 2, done = 0;
                foreach (Segment s in cb.Segs)
                {
                    if (s.Passes == 0) continue;
                    int len = 0;
                    foreach (var a in s.Data) len += a.Count;
                    var buf = new byte[len]; int o = 0;
                    foreach (var a in s.Data) { Buffer.BlockCopy(a.Array, a.Offset, buf, o, a.Count); o += a.Count; }
                    bool rawSeg = (style & 1) != 0 && done >= 10 && pass != 2;
                    if (rawSeg) { raw = new RawBits(buf); mq = null; } else { mq = new MqDecoder(buf, 0, len); raw = null; }
                    for (int k = 0; k < s.Passes; k++)
                    {
                        if (bp < 0 || bp > 30) return;
                        one = 1 << bp;
                        if (pass == 0) SigProp(); else if (pass == 1) MagRef(); else Cleanup((style & 32) != 0);
                        done++;
                        if ((style & 2) != 0) Reset();
                        if (++pass == 3) { pass = 0; bp--; Last = bp + 1; } else Last = bp;
                    }
                }
            }

            /// <summary>Lowest bit plane touched, used for mid-point reconstruction.</summary>
            public int Last;

            void SigProp()
            {
                for (int y0 = 0; y0 < h; y0 += 4)
                    for (int x = 0; x < w; x++)
                        for (int y = y0; y < y0 + 4 && y < h; y++)
                        {
                            int i = Index(x, y);
                            if (sig[i] != 0 || nb[i] == 0) continue;
                            int bit = raw != null ? raw.Read() : mq.Decode(cx, zc[nb[i]]);
                            if (bit != 0) Significant(i, y, Sign(i, y));
                            seen[i] = 1;
                        }
            }

            void MagRef()
            {
                for (int y0 = 0; y0 < h; y0 += 4)
                    for (int x = 0; x < w; x++)
                        for (int y = y0; y < y0 + 4 && y < h; y++)
                        {
                            int i = Index(x, y);
                            if (sig[i] == 0 || seen[i] != 0) continue;
                            int bit = raw != null ? raw.Read() : mq.Decode(cx, refined[i] != 0 ? 16 : nb[i] != 0 ? 15 : 14);
                            if (bit != 0) Mag[i] |= one;
                            refined[i] = 1;
                        }
            }

            void Cleanup(bool segSymbols)
            {
                for (int y0 = 0; y0 < h; y0 += 4)
                    for (int x = 0; x < w; x++)
                    {
                        int y = y0, i = Index(x, y0);
                        if (y0 + 4 <= h && nb[i] == 0 && nb[i + st] == 0 && nb[i + 2 * st] == 0 && nb[i + 3 * st] == 0
                            && sig[i] == 0 && sig[i + st] == 0 && sig[i + 2 * st] == 0 && sig[i + 3 * st] == 0
                            && seen[i] == 0 && seen[i + st] == 0 && seen[i + 2 * st] == 0 && seen[i + 3 * st] == 0)
                        {
                            if (mq.Decode(cx, 17) == 0) continue;
                            int run = (mq.Decode(cx, 18) << 1) | mq.Decode(cx, 18);
                            y = y0 + run; i += run * st;
                            Significant(i, y, Sign(i, y));
                            y++;
                        }
                        for (; y < y0 + 4 && y < h; y++)
                        {
                            i = Index(x, y);
                            if (seen[i] != 0) { seen[i] = 0; continue; }
                            if (sig[i] != 0) continue;
                            if (mq.Decode(cx, zc[nb[i]]) != 0) Significant(i, y, Sign(i, y));
                        }
                    }
                if (segSymbols) for (int k = 0; k < 4; k++) mq.Decode(cx, 18);
            }
        }

        // ------------------------------------------------------------------ wavelet synthesis (Annex F)

        void Reconstruct(Tile t, int c)
        {
            TileComp tc = t.Comps[c]; Coding cod = t.Cod[c];
            int w = tc.X1 - tc.X0, h = tc.Y1 - tc.Y0;
            bool rev = cod.Reversible;
            if (w <= 0 || h <= 0) { if (rev) tc.I = new int[0]; else tc.F = new float[0]; return; }
            float[] f = rev ? null : new float[w * h]; int[] n = rev ? new int[w * h] : null;

            // Coefficients are written to where they end up after interleaving level by level.
            var jobs = new List<Action>();
            for (int r = 0; r < tc.R.Length; r++)
            {
                Res res = tc.R[r];
                foreach (Band bandLoop in res.Bands)
                {
                    Band band = bandLoop;
                    int lowW = r == 0 ? 0 : tc.R[r - 1].X1 - tc.R[r - 1].X0, lowH = r == 0 ? 0 : tc.R[r - 1].Y1 - tc.R[r - 1].Y0;
                    int ox = (band.Type & 1) != 0 ? lowW : 0, oy = (band.Type & 2) != 0 ? lowH : 0;
                    foreach (Precinct pr in band.P)
                        foreach (Block cbLoop in pr.Blocks)
                        {
                            Block cb = cbLoop;
                            if (cb.Segs.Count == 0) continue;
                            jobs.Add(delegate
                            {
                                int bw = cb.X1 - cb.X0, bh = cb.Y1 - cb.Y0;
                                var t1 = new T1(bw, bh, band.Type, (cod.Style & 8) != 0);
                                try { t1.Run(cb, cod.Style, band.Mb); } catch (IndexOutOfRangeException) { }
                                int half = t1.Last > 0 ? 1 << (t1.Last - 1) : 0;
                                for (int y = 0; y < bh; y++)
                                {
                                    int o = (cb.Y0 - band.Y0 + oy + y) * w + cb.X0 - band.X0 + ox, i = t1.Index(0, y);
                                    for (int x = 0; x < bw; x++, i++)
                                    {
                                        int m = t1.Mag[i];
                                        if (m == 0) continue;
                                        if (rev) { m += half; n[o + x] = t1.Negative(i) ? -m : m; }
                                        else { float v = (m + (half > 0 ? half : 0.5f)) * band.Step; f[o + x] = t1.Negative(i) ? -v : v; }
                                    }
                                }
                            });
                        }
                }
            }
            Parallel.ForEach(jobs, delegate(Action a) { a(); });

            for (int r = 1; r < tc.R.Length; r++)
            {
                Res hi = tc.R[r], lo = tc.R[r - 1];
                int rw = hi.X1 - hi.X0, rh = hi.Y1 - hi.Y0, lw = lo.X1 - lo.X0, lh = lo.Y1 - lo.Y0;
                if (rw <= 0 || rh <= 0) continue;
                int px = hi.X0 & 1, py = hi.Y0 & 1;
                if (rev)
                {
                    Parallel.For(0, rh, () => new int[rw + 8], delegate(int y, ParallelLoopState ls, int[] line)
                    {
                        Interleave(n, y * w, 1, rw, lw, px, line); Synth53(line, rw, px); for (int x = 0; x < rw; x++) n[y * w + x] = line[4 + x]; return line;
                    }, delegate { });
                    Parallel.For(0, rw, () => new int[rh + 8], delegate(int x, ParallelLoopState ls, int[] line)
                    {
                        Interleave(n, x, w, rh, lh, py, line); Synth53(line, rh, py); for (int y = 0; y < rh; y++) n[y * w + x] = line[4 + y]; return line;
                    }, delegate { });
                }
                else
                {
                    Parallel.For(0, rh, () => new float[rw + 8], delegate(int y, ParallelLoopState ls, float[] line)
                    {
                        Interleave(f, y * w, 1, rw, lw, px, line); Synth97(line, rw, px); for (int x = 0; x < rw; x++) f[y * w + x] = line[4 + x]; return line;
                    }, delegate { });
                    Parallel.For(0, rw, () => new float[rh + 8], delegate(int x, ParallelLoopState ls, float[] line)
                    {
                        Interleave(f, x, w, rh, lh, py, line); Synth97(line, rh, py); for (int y = 0; y < rh; y++) f[y * w + x] = line[4 + y]; return line;
                    }, delegate { });
                }
            }
            tc.F = f; tc.I = n;
        }

        /// <summary>Merges low and high halves. The low-pass samples sit on even absolute positions.</summary>
        static void Interleave<TV>(TV[] src, int o, int step, int n, int low, int parity, TV[] line)
        {
            for (int i = 0, k = parity; i < low; i++, k += 2) line[4 + k] = src[o + i * step];
            for (int i = low, k = 1 - parity; i < n; i++, k += 2) line[4 + k] = src[o + i * step];
        }

        static void Extend<TV>(TV[] a, int n)
        {
            // Whole-sample symmetric extension by four samples on both sides.
            int period = 2 * (n - 1);
            for (int i = 1; i <= 4; i++)
            {
                int l = i % period, r = (n - 1 + i) % period;
                if (l >= n) l = period - l; if (r >= n) r = period - r;
                a[4 - i] = a[4 + l]; a[4 + n - 1 + i] = a[4 + r];
            }
        }

        static void Synth53(int[] a, int n, int parity)
        {
            if (n == 1) { if (parity == 1) a[4] >>= 1; return; }
            Extend(a, n);
            // Low-pass samples sit on even absolute positions, which start at index 4 (or 3 when the line starts odd).
            for (int i = 4 - parity; i <= n + 4; i += 2) a[i] -= (a[i - 1] + a[i + 1] + 2) >> 2;
            for (int i = 5 - parity; i < n + 4; i += 2) a[i] += (a[i - 1] + a[i + 1]) >> 1;
        }

        static void Synth97(float[] a, int n, int parity)
        {
            const float A = -1.586134342059924f, B = -0.052980118572961f, G = 0.882911075530934f, D = 0.443506852043971f, K = 1.230174104914001f;
            if (n == 1) { if (parity == 1) a[4] *= 0.5f; return; }
            Extend(a, n);
            int even = 4 + parity, odd = 4 + 1 - parity;           // first even / odd absolute position inside the line
            for (int i = even - 4; i < n + 8; i += 2) if (i >= 0) a[i] *= K;
            for (int i = odd - 4; i < n + 8; i += 2) if (i >= 0) a[i] *= 1 / K;
            for (int i = even - 4; i < n + 7; i += 2) if (i >= 1) a[i] -= D * (a[i - 1] + a[i + 1]);
            for (int i = odd - 4; i < n + 6; i += 2) if (i >= 2) a[i] -= G * (a[i - 1] + a[i + 1]);
            for (int i = even - 4; i < n + 5; i += 2) if (i >= 3) a[i] -= B * (a[i - 1] + a[i + 1]);
            for (int i = odd; i < n + 4; i += 2) a[i] -= A * (a[i - 1] + a[i + 1]);
        }

        // ------------------------------------------------------------------ output

        void Assemble()
        {
            int nc = ci.Length;
            Width = xs - xo; Height = ys - yo;
            if ((long)Width * Height > 500000000) throw new FormatException("JPEG 2000 image too large");
            var planes = new byte[nc][]; var cw = new int[nc]; var chh = new int[nc]; var cx = new int[nc]; var cy = new int[nc];
            for (int c = 0; c < nc; c++)
            {
                cx[c] = CeilDiv(xo, ci[c].Dx); cy[c] = CeilDiv(yo, ci[c].Dy);
                cw[c] = CeilDiv(xs, ci[c].Dx) - cx[c]; chh[c] = CeilDiv(ys, ci[c].Dy) - cy[c];
                planes[c] = new byte[Math.Max(1, cw[c] * chh[c])];
            }
            foreach (Tile t in tiles.Values)
            {
                for (int c = 0; c < nc; c++) Reconstruct(t, c);
                if (t.Mct != 0 && nc >= 3)
                {
                    TileComp a = t.Comps[0], b = t.Comps[1], e = t.Comps[2];
                    if (a.I != null && b.I != null && e.I != null && a.I.Length == b.I.Length && a.I.Length == e.I.Length)
                        for (int i = 0; i < a.I.Length; i++)
                        {
                            int y = a.I[i], u = b.I[i], v = e.I[i], g = y - ((u + v) >> 2);
                            a.I[i] = v + g; b.I[i] = g; e.I[i] = u + g;
                        }
                    else if (a.F != null && b.F != null && e.F != null && a.F.Length == b.F.Length && a.F.Length == e.F.Length)
                        for (int i = 0; i < a.F.Length; i++)
                        {
                            float y = a.F[i], u = b.F[i], v = e.F[i];
                            a.F[i] = y + 1.402f * v; b.F[i] = y - 0.344136f * u - 0.714136f * v; e.F[i] = y + 1.772f * u;
                        }
                }
                for (int c = 0; c < nc; c++)
                {
                    TileComp tc = t.Comps[c]; int w = tc.X1 - tc.X0, h = tc.Y1 - tc.Y0, prec = ci[c].Prec;
                    int shift = ci[c].Signed ? 0 : 1 << (prec - 1), max = (1 << Math.Min(30, prec)) - 1;
                    for (int y = 0; y < h; y++)
                    {
                        int o = (tc.Y0 - cy[c] + y) * cw[c] + tc.X0 - cx[c];
                        for (int x = 0; x < w; x++)
                        {
                            int v = tc.I != null ? tc.I[y * w + x] : (int)Math.Floor(tc.F[y * w + x] + 0.5f);
                            v += shift;
                            if (ci[c].Signed) v += 1 << (prec - 1);
                            v = v < 0 ? 0 : v > max ? max : v;
                            planes[c][o + x] = (byte)(prec == 8 ? v : prec > 8 ? v >> (prec - 8) : palette != null ? v : v * 255 / max);
                        }
                    }
                    tc.F = null; tc.I = null; tc.R = null;
                }
            }

            int nOut = palette != null && cmap != null ? cmap.Length : nc;
            Components = nOut;
            Data = new byte[checked(Width * Height * nOut)];
            for (int k = 0; k < nOut; k++)
            {
                int c = k; int[] lut = null;
                if (palette != null && cmap != null) { c = Math.Min(nc - 1, (int)cmap[k][0]); if (cmap[k][1] == 1 && cmap[k][2] < palette.Length) lut = palette[cmap[k][2]]; }
                byte[] pl = planes[c]; int dx = ci[c].Dx, dy = ci[c].Dy;
                for (int y = 0; y < Height; y++)
                {
                    int sy = Math.Min(chh[c] - 1, (yo + y) / dy - cy[c]); if (sy < 0) sy = 0;
                    int o = (y * Width) * nOut + k;
                    for (int x = 0; x < Width; x++, o += nOut)
                    {
                        int sx = dx == 1 ? x : Math.Max(0, Math.Min(cw[c] - 1, (xo + x) / dx - cx[c]));
                        int v = pl[sy * cw[c] + sx];
                        Data[o] = (byte)(lut == null ? v : lut[Math.Min(lut.Length - 1, v)]);
                    }
                }
            }
            if (ColorSpace == 18 && Components >= 3)
                for (int i = 0; i + 2 < Data.Length; i += nOut)
                {
                    double y = Data[i], u = Data[i + 1] - 128, v = Data[i + 2] - 128;
                    Data[i] = Clamp(y + 1.402 * v); Data[i + 1] = Clamp(y - 0.344136 * u - 0.714136 * v); Data[i + 2] = Clamp(y + 1.772 * u);
                }
        }

        static byte Clamp(double v) { return (byte)(v < 0 ? 0 : v > 255 ? 255 : v + 0.5); }
    }
}
