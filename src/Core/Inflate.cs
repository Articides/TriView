using System;

namespace TriView
{
    /// <summary>
    /// DEFLATE (RFC 1951) and zlib (RFC 1950) decompression.
    /// Written to be forgiving: when the input is damaged or cut short it returns
    /// everything that was decoded up to that point instead of throwing.
    /// </summary>
    static class Inflate
    {
        const int MaxOutput = 1 << 30; // refuse to expand a single stream past 1 GiB

        static readonly ushort[] LenBase = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
        static readonly byte[] LenExtra = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
        static readonly ushort[] DistBase = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
        static readonly byte[] DistExtra = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
        static readonly byte[] ClOrder = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };

        static Huffman fixedLit, fixedDist;

        sealed class Huffman
        {
            const int FastBits = 10;
            readonly ushort[] fast = new ushort[1 << FastBits]; // (symbol << 4) | length, 0 = use slow path
            readonly ushort[] count = new ushort[16];
            readonly ushort[] symbol;

            public Huffman(byte[] lengths, int offset, int n)
            {
                symbol = new ushort[n];
                for (int i = 0; i < n; i++) count[lengths[offset + i]]++;
                count[0] = 0;
                var offs = new int[17];
                for (int i = 1; i < 16; i++) offs[i + 1] = offs[i] + count[i];
                for (int i = 0; i < n; i++)
                    if (lengths[offset + i] != 0) symbol[offs[lengths[offset + i]]++] = (ushort)i;

                // Build the fast table from the canonical codes.
                int code = 0, index = 0;
                for (int len = 1; len <= FastBits; len++)
                {
                    for (int k = 0; k < count[len]; k++, code++, index++)
                    {
                        if (code >= (1 << len)) return; // over-subscribed code, leave the rest to the slow path
                        int rev = 0;
                        for (int b = 0, c = code; b < len; b++, c >>= 1) rev = (rev << 1) | (c & 1);
                        ushort entry = (ushort)((symbol[index] << 4) | len);
                        for (int j = rev; j < (1 << FastBits); j += 1 << len) fast[j] = entry;
                    }
                    code <<= 1;
                }
            }

            public int Decode(ref BitReader br)
            {
                br.Need(15);
                int e = fast[(int)(br.Buf & ((1 << FastBits) - 1))];
                if (e != 0)
                {
                    int l = e & 15;
                    if (l > br.Cnt) { br.Eof = true; return -1; }
                    br.Buf >>= l; br.Cnt -= l;
                    return e >> 4;
                }
                int code = 0, first = 0, index = 0;
                for (int len = 1; len <= 15; len++)
                {
                    if (len > br.Cnt) { br.Eof = true; return -1; }
                    code |= (int)((br.Buf >> (len - 1)) & 1);
                    int c = count[len];
                    if (code - c < first)
                    {
                        br.Buf >>= len; br.Cnt -= len;
                        return symbol[index + (code - first)];
                    }
                    index += c; first += c; first <<= 1; code <<= 1;
                }
                return -1;
            }
        }

        struct BitReader
        {
            public byte[] Src; public int Pos, End;
            public ulong Buf; public int Cnt; public bool Eof;

            public void Need(int n)
            {
                while (Cnt < n && Pos < End)
                {
                    Buf |= (ulong)Src[Pos++] << Cnt;
                    Cnt += 8;
                }
            }

            public int Bits(int n)
            {
                if (n == 0) return 0;
                Need(n);
                if (Cnt < n) { Eof = true; Buf = 0; Cnt = 0; return 0; }
                int v = (int)(Buf & ((1UL << n) - 1));
                Buf >>= n; Cnt -= n;
                return v;
            }
        }

        /// <summary>Decode a zlib stream. Falls back to raw deflate when the two byte header is missing or wrong.</summary>
        public static byte[] Zlib(byte[] src, int pos, int len, out bool ok)
        {
            int end = Math.Min(src.Length, pos + len);
            // Some writers put stray line breaks in front of the data.
            int p = pos;
            while (p < end && (src[p] == 13 || src[p] == 10) && p - pos < 4) p++;
            if (end - p >= 2 && (src[p] & 0x0F) == 8 && ((src[p] << 8) | src[p + 1]) % 31 == 0)
            {
                int skip = 2;
                if ((src[p + 1] & 0x20) != 0) skip += 4;
                byte[] r = Raw(src, p + skip, end - p - skip, 0, out ok);
                if (ok || r.Length > 0) return r;
            }
            byte[] a = Raw(src, pos + 2, end - pos - 2, 0, out ok);
            if (ok) return a;
            bool ok2;
            byte[] b = Raw(src, pos, end - pos, 0, out ok2);
            if (ok2 || b.Length > a.Length) { ok = ok2; return b; }
            return a;
        }

        public static byte[] Raw(byte[] src, int pos, int len, int sizeHint, out bool ok)
        {
            ok = false;
            if (len <= 0 || pos >= src.Length) return new byte[0];
            var br = new BitReader { Src = src, Pos = pos, End = Math.Min(src.Length, pos + len) };
            var o = new byte[Math.Max(256, sizeHint > 0 ? sizeHint : (int)Math.Min(1L << 26, (long)len * 4))];
            int n = 0;
            var lengths = new byte[320];
            while (true)
            {
                int final = br.Bits(1);
                int type = br.Bits(2);
                if (br.Eof) break;
                if (type == 0)
                {
                    int drop = br.Cnt & 7;
                    br.Buf >>= drop; br.Cnt -= drop;
                    int size = br.Bits(16);
                    int inv = br.Bits(16);
                    if (br.Eof || (size ^ 0xFFFF) != inv) break;
                    Grow(ref o, n, size);
                    while (size > 0 && br.Cnt >= 8) { o[n++] = (byte)br.Buf; br.Buf >>= 8; br.Cnt -= 8; size--; }
                    int take = Math.Min(size, br.End - br.Pos);
                    Buffer.BlockCopy(src, br.Pos, o, n, take);
                    n += take; br.Pos += take;
                    if (take < size) break;
                }
                else if (type == 3) break;
                else
                {
                    Huffman lit, dist;
                    if (type == 1)
                    {
                        if (fixedLit == null)
                        {
                            var l = new byte[288 + 30];
                            for (int i = 0; i < 288; i++) l[i] = (byte)(i < 144 ? 8 : i < 256 ? 9 : i < 280 ? 7 : 8);
                            for (int i = 0; i < 30; i++) l[288 + i] = 5;
                            var fd = new Huffman(l, 288, 30);
                            fixedLit = new Huffman(l, 0, 288);
                            fixedDist = fd;
                        }
                        lit = fixedLit; dist = fixedDist;
                        if (dist == null) dist = MakeFixedDist();
                    }
                    else
                    {
                        int hlit = br.Bits(5) + 257, hdist = br.Bits(5) + 1, hclen = br.Bits(4) + 4;
                        Array.Clear(lengths, 0, lengths.Length);
                        for (int i = 0; i < hclen; i++) lengths[ClOrder[i]] = (byte)br.Bits(3);
                        if (br.Eof) break;
                        var cl = new Huffman(lengths, 0, 19);
                        Array.Clear(lengths, 0, lengths.Length);
                        int k = 0; bool bad = false;
                        while (k < hlit + hdist)
                        {
                            int s = cl.Decode(ref br);
                            if (s < 0) { bad = true; break; }
                            if (s < 16) { lengths[k++] = (byte)s; continue; }
                            int prev = 0, rep;
                            if (s == 16)
                            {
                                if (k == 0) { bad = true; break; }
                                prev = lengths[k - 1]; rep = 3 + br.Bits(2);
                            }
                            else if (s == 17) rep = 3 + br.Bits(3);
                            else rep = 11 + br.Bits(7);
                            if (k + rep > hlit + hdist) { bad = true; break; }
                            while (rep-- > 0) lengths[k++] = (byte)prev;
                        }
                        if (bad) break;
                        lit = new Huffman(lengths, 0, hlit);
                        dist = new Huffman(lengths, hlit, hdist);
                    }

                    bool failed = false;
                    while (true)
                    {
                        int s = lit.Decode(ref br);
                        if (s < 0) { failed = true; break; }
                        if (s < 256)
                        {
                            if (n == o.Length) Grow(ref o, n, 1);
                            o[n++] = (byte)s;
                            continue;
                        }
                        if (s == 256) break;
                        s -= 257;
                        if (s >= 29) { failed = true; break; }
                        int length = LenBase[s] + br.Bits(LenExtra[s]);
                        int ds = dist.Decode(ref br);
                        if (ds < 0 || ds >= 30) { failed = true; break; }
                        int d = DistBase[ds] + br.Bits(DistExtra[ds]);
                        if (br.Eof || d > n) { failed = true; break; }
                        if (n + length > o.Length) Grow(ref o, n, length);
                        int from = n - d;
                        for (int i = 0; i < length; i++) o[n++] = o[from++];
                    }
                    if (failed) break;
                }
                if (n >= MaxOutput) break;
                if (final == 1) { ok = true; break; }
            }
            if (n != o.Length) Array.Resize(ref o, n);
            return o;
        }

        static Huffman MakeFixedDist()
        {
            var l = new byte[30];
            for (int i = 0; i < 30; i++) l[i] = 5;
            return new Huffman(l, 0, 30);
        }

        static void Grow(ref byte[] o, int n, int extra)
        {
            long need = (long)n + extra;
            if (need <= o.Length) return;
            if (need > int.MaxValue - 64) throw new InvalidOperationException("Decompressed data is too large.");
            long size = Math.Max(need, Math.Min((long)o.Length * 2, int.MaxValue - 64L));
            Array.Resize(ref o, (int)size);
        }
    }
}
