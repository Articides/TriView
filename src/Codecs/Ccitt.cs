using System;
using System.Collections.Generic;

namespace TriView
{
    /// <summary>
    /// CCITT Group 3 (T.4, one and two dimensional) and Group 4 (T.6) fax decoder.
    /// Output is packed one bit per pixel, rows byte aligned, 1 = black.
    /// </summary>
    sealed class CcittDecoder
    {
        // Codes are listed as strings so they can be compared with the tables of the recommendation.
        static readonly string[] WhiteTerm =
        {
            "00110101", "000111", "0111", "1000", "1011", "1100", "1110", "1111", "10011", "10100", "00111", "01000", "001000", "000011", "110100", "110101",
            "101010", "101011", "0100111", "0001100", "0001000", "0010111", "0000011", "0000100", "0101000", "0101011", "0010011", "0100100", "0011000", "00000010", "00000011", "00011010",
            "00011011", "00010010", "00010011", "00010100", "00010101", "00010110", "00010111", "00101000", "00101001", "00101010", "00101011", "00101100", "00101101", "00000100", "00000101", "00001010",
            "00001011", "01010010", "01010011", "01010100", "01010101", "00100100", "00100101", "01011000", "01011001", "01011010", "01011011", "01001010", "01001011", "00110010", "00110011", "00110100"
        };
        static readonly string[] BlackTerm =
        {
            "0000110111", "010", "11", "10", "011", "0011", "0010", "00011", "000101", "000100", "0000100", "0000101", "0000111", "00000100", "00000111", "000011000",
            "0000010111", "0000011000", "0000001000", "00001100111", "00001101000", "00001101100", "00000110111", "00000101000", "00000010111", "00000011000", "000011001010", "000011001011", "000011001100", "000011001101", "000001101000", "000001101001",
            "000001101010", "000001101011", "000011010010", "000011010011", "000011010100", "000011010101", "000011010110", "000011010111", "000001101100", "000001101101", "000011011010", "000011011011", "000001010100", "000001010101", "000001010110", "000001010111",
            "000001100100", "000001100101", "000001010010", "000001010011", "000000100100", "000000110111", "000000111000", "000000100111", "000000101000", "000001011000", "000001011001", "000000101011", "000000101100", "000001011010", "000001100110", "000001100111"
        };
        // Make-up codes for 64, 128 ... 1728.
        static readonly string[] WhiteMake =
        {
            "11011", "10010", "010111", "0110111", "00110110", "00110111", "01100100", "01100101", "01101000", "01100111", "011001100", "011001101", "011010010", "011010011",
            "011010100", "011010101", "011010110", "011010111", "011011000", "011011001", "011011010", "011011011", "010011000", "010011001", "010011010", "011000", "010011011"
        };
        static readonly string[] BlackMake =
        {
            "0000001111", "000011001000", "000011001001", "000001011011", "000000110011", "000000110100", "000000110101", "0000001101100", "0000001101101", "0000001001010", "0000001001011", "0000001001100", "0000001001101", "0000001110010",
            "0000001110011", "0000001110100", "0000001110101", "0000001110110", "0000001110111", "0000001010010", "0000001010011", "0000001010100", "0000001010101", "0000001011010", "0000001011011", "0000001100100", "0000001100101"
        };
        // Extended make-up codes for 1792, 1856 ... 2560, shared by both colours.
        static readonly string[] ExtMake =
        {
            "00000001000", "00000001100", "00000001101", "000000010010", "000000010011", "000000010100", "000000010101", "000000010110", "000000010111", "000000011100", "000000011101", "000000011110", "000000011111"
        };

        const int TableBits = 13;
        static ushort[] whiteTable, blackTable;       // run << 4 | code length, 0 = invalid

        static ushort[] Build(string[] term, string[] make)
        {
            var t = new ushort[1 << TableBits];
            for (int i = 0; i < term.Length; i++) Put(t, term[i], i);
            for (int i = 0; i < make.Length; i++) Put(t, make[i], (i + 1) * 64);
            for (int i = 0; i < ExtMake.Length; i++) Put(t, ExtMake[i], 1792 + i * 64);
            return t;
        }

        static void Put(ushort[] t, string code, int run)
        {
            int v = Convert.ToInt32(code, 2) << (TableBits - code.Length);
            ushort e = (ushort)((run << 4) | code.Length);
            for (int i = 0; i < 1 << (TableBits - code.Length); i++) t[v + i] = e;
        }

        readonly byte[] d; readonly int end; int bp;           // bp counts bits
        readonly int columns;

        CcittDecoder(byte[] data, int offset, int length, int cols)
        {
            d = data; bp = offset * 8; end = (offset + length) * 8; columns = cols;
            if (whiteTable == null) { blackTable = Build(BlackTerm, BlackMake); whiteTable = Build(WhiteTerm, WhiteMake); }
        }

        int Peek(int n)
        {
            int v = 0, p = bp >> 3, have = 8 - (bp & 7);
            v = p < d.Length ? d[p] & ((1 << have) - 1) : 0;
            while (have < n) { p++; v = (v << 8) | (p < d.Length && p * 8 < end ? d[p] : 0); have += 8; }
            return v >> (have - n);
        }

        /// <summary>Run length of the given colour, or -1 on a bad code.</summary>
        int Run(bool black)
        {
            ushort[] t = black ? blackTable : whiteTable;
            int total = 0;
            while (true)
            {
                int e = t[Peek(TableBits)];
                if (e == 0) return -1;
                bp += e & 15;
                int run = e >> 4;
                total += run;
                if (run < 64) return total;
                if (total > columns + 2560) return -1;
            }
        }

        /// <summary>Decodes a PDF CCITTFaxDecode stream.</summary>
        public static byte[] Decode(byte[] data, int k, int columns, int rows, bool byteAlign, bool blackIs1, bool endOfBlock)
        {
            int used;
            byte[] r = Decode(data, 0, data.Length, k, columns, rows, byteAlign, out used);
            // The filter delivers 0 for black unless BlackIs1 is set.
            if (!blackIs1) for (int i = 0; i < r.Length; i++) r[i] = (byte)~r[i];
            return r;
        }

        public static byte[] Decode(byte[] data, int offset, int length, int k, int columns, int rows, bool byteAlign, out int used)
        {
            if (columns < 1 || columns > 200000) columns = 1728;
            var c = new CcittDecoder(data, offset, length, columns);
            int stride = (columns + 7) / 8;
            var lines = new List<byte[]>();
            var refl = new int[columns + 4]; var cur = new int[columns + 4];
            int refN = 0;                                       // colour change positions of the reference line
            Terminate(refl, refN, columns);
            int bad = 0;
            while ((rows <= 0 || lines.Count < rows) && c.bp < c.end && lines.Count < 100000)
            {
                if (byteAlign) c.bp = (c.bp + 7) & ~7;
                bool twoD = k < 0;
                int save = c.bp;
                bool eol = c.SkipEol(k < 0);
                if (k < 0 && eol) break;                        // EOFB
                if (k >= 0)
                {
                    if (eol)
                    {
                        if (k > 0) { twoD = c.Peek(1) == 0; c.bp++; }
                        // Several EOL codes in a row mark the end of the page.
                        int again = 0;
                        while (c.SkipEol(false)) { if (k > 0) c.bp++; again++; }
                        if (again >= 2) break;
                    }
                    else if (k > 0) { twoD = c.Peek(1) == 0; c.bp++; }
                    if (c.bp >= c.end) break;
                }
                int n = 0;
                bool ok = twoD ? c.Row2D(refl, cur, out n) : c.Row1D(cur, out n);
                if (!ok)
                {
                    if (c.bp >= c.end && n == 0) break;
                    if (k < 0) { if (++bad > 0) { if (n > 0) lines.Add(Pack(cur, n, columns, stride)); break; } }
                    else if (!c.FindEol()) { lines.Add(Pack(cur, n, columns, stride)); break; }
                }
                lines.Add(Pack(cur, n, columns, stride));
                Terminate(cur, n, columns);
                int[] t = refl; refl = cur; cur = t; refN = n;
                if (c.bp == save) break;
            }
            int h = rows > 0 ? rows : lines.Count;
            var o = new byte[checked(h * stride)];
            for (int y = 0; y < h && y < lines.Count; y++) Buffer.BlockCopy(lines[y], 0, o, y * stride, stride);
            if (k < 0) c.SkipEol(true);
            used = Math.Min(length, (c.bp + 7) / 8 - offset);
            return o;
        }

        static void Terminate(int[] a, int n, int columns)
        {
            for (int i = n; i < Math.Min(a.Length, n + 4); i++) a[i] = columns;
        }

        /// <summary>Skips fill bits and an EOL code (Group 3) or the EOFB pair (Group 4).</summary>
        bool SkipEol(bool g4)
        {
            if (g4)
            {
                if (Peek(12) != 1) return false;
                bp += 12;
                if (Peek(12) == 1) bp += 12;
                return true;
            }
            int save = bp, zeros = 0;
            while (bp < end && Peek(1) == 0) { zeros++; bp++; }
            if (zeros >= 11 && bp < end) { bp++; return true; }
            bp = save;
            return false;
        }

        bool FindEol()
        {
            int zeros = 0;
            for (int p = bp; p < end; p++)
            {
                if ((d[p >> 3] >> (7 - (p & 7)) & 1) == 0) { zeros++; continue; }
                if (zeros >= 11) { bp = p - 11; return true; }
                zeros = 0;
            }
            return false;
        }

        bool Row1D(int[] cur, out int n)
        {
            n = 0; int a = 0; bool black = false;
            while (a < columns)
            {
                int r = Run(black);
                if (r < 0) return false;
                a = Math.Min(columns, a + r);
                cur[n++] = a;
                black = !black;
                if (n >= cur.Length - 2) break;
            }
            return true;
        }

        /// <summary>
        /// Two dimensional row. Lines are kept as positions of colour changes: entry 0 is the first
        /// white-to-black change, entry 1 the next change back, and so on.
        /// </summary>
        bool Row2D(int[] r, int[] cur, out int n)
        {
            n = 0;
            int a0 = 0, b = 0; bool black = false, start = true;
            while (a0 < columns)
            {
                // b1: first change on the reference line right of a0 with the opposite colour of a0.
                while (b > 0 && r[b - 1] > a0) b--;
                while (r[b] < columns && (r[b] < a0 || (r[b] == a0 && !start) || ((b & 1) == 1) != black)) b++;
                int b1 = r[b], b2 = b1 < columns ? r[b + 1] : columns;
                int v = Peek(7);
                int a1;
                if ((v & 0x40) != 0) { bp += 1; a1 = b1; }
                else if (v >> 4 == 3) { bp += 3; a1 = b1 + 1; }
                else if (v >> 4 == 2) { bp += 3; a1 = b1 - 1; }
                else if (v >> 4 == 1)
                {
                    bp += 3;
                    int r1 = Run(black); if (r1 < 0) return false;
                    int r2 = Run(!black); if (r2 < 0) return false;
                    int p1 = Math.Min(columns, a0 + r1), p2 = Math.Min(columns, p1 + r2);
                    if (n + 2 >= cur.Length) return false;
                    cur[n++] = p1; cur[n++] = p2;
                    a0 = p2; start = false;
                    continue;
                }
                else if (v >> 3 == 1) { bp += 4; a0 = b2; start = false; continue; }     // pass
                else if (v >> 1 == 3) { bp += 6; a1 = b1 + 2; }
                else if (v >> 1 == 2) { bp += 6; a1 = b1 - 2; }
                else if (v == 3) { bp += 7; a1 = b1 + 3; }
                else if (v == 2) { bp += 7; a1 = b1 - 3; }
                else return false;
                a1 = Math.Max(a0, Math.Min(columns, a1));
                if (n + 1 >= cur.Length) return false;
                cur[n++] = a1;
                a0 = a1; black = !black; start = false;
            }
            return true;
        }

        static byte[] Pack(int[] changes, int n, int columns, int stride)
        {
            var o = new byte[stride];
            for (int i = 0; i < n; i += 2)
            {
                int x0 = changes[i], x1 = i + 1 < n ? changes[i + 1] : columns;
                for (int x = x0; x < x1; )
                {
                    if ((x & 7) == 0 && x1 - x >= 8) { o[x >> 3] = 255; x += 8; }
                    else { o[x >> 3] |= (byte)(0x80 >> (x & 7)); x++; }
                }
            }
            return o;
        }
    }
}
