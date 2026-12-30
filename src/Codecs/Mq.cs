namespace TriView
{
    /// <summary>The adaptive binary arithmetic decoder shared by JBIG2 (T.88 Annex E) and JPEG 2000 (T.800 Annex C).</summary>
    sealed class MqDecoder
    {
        static readonly ushort[] Qe =
        {
            0x5601, 0x3401, 0x1801, 0x0AC1, 0x0521, 0x0221, 0x5601, 0x5401, 0x4801, 0x3801, 0x3001, 0x2401, 0x1C01, 0x1601, 0x5601, 0x5401,
            0x5101, 0x4801, 0x3801, 0x3401, 0x3001, 0x2801, 0x2401, 0x2201, 0x1C01, 0x1801, 0x1601, 0x1401, 0x1201, 0x1101, 0x0AC1, 0x09C1,
            0x08A1, 0x0521, 0x0441, 0x02A1, 0x0221, 0x0141, 0x0111, 0x0085, 0x0049, 0x0025, 0x0015, 0x0009, 0x0005, 0x0001, 0x5601
        };
        static readonly byte[] NextMps =
        {
            1, 2, 3, 4, 5, 38, 7, 8, 9, 10, 11, 12, 13, 29, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32,
            33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 45, 46
        };
        static readonly byte[] NextLps =
        {
            1, 6, 9, 12, 29, 33, 6, 14, 14, 14, 17, 18, 20, 21, 14, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29,
            30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 46
        };

        readonly byte[] d; readonly int end; int bp;
        uint c; uint a; int ct;

        /// <summary>Byte position reached so far, for data that follows the coded part.</summary>
        public int Position { get { return bp; } }

        public MqDecoder(byte[] data, int start, int stop)
        {
            d = data; bp = start; end = stop < data.Length ? stop : data.Length;
            c = (uint)At(bp) << 16;
            ByteIn();
            c <<= 7; ct -= 7; a = 0x8000;
        }

        int At(int p) { return p < end ? d[p] : 0xFF; }

        void ByteIn()
        {
            if (At(bp) == 0xFF)
            {
                int b1 = At(bp + 1);
                if (b1 > 0x8F) { c += 0xFF00; ct = 8; }
                else { bp++; c += (uint)b1 << 9; ct = 7; }
            }
            else { bp++; c += (uint)At(bp) << 8; ct = 8; }
        }

        /// <summary>Decodes one decision. A context byte holds the state index in the upper bits and the MPS in bit 0.</summary>
        public int Decode(byte[] cx, int i)
        {
            int st = cx[i], idx = st >> 1, mps = st & 1, bit;
            uint q = Qe[idx];
            a -= q;
            if (c >> 16 < q)
            {
                if (a < q) { bit = mps; idx = NextMps[idx]; }
                else { bit = 1 - mps; if (idx == 0 || idx == 6 || idx == 14) mps = bit; idx = NextLps[idx]; }
                a = q;
            }
            else
            {
                c -= q << 16;
                if ((a & 0x8000) != 0) return mps;
                if (a < q) { bit = 1 - mps; if (idx == 0 || idx == 6 || idx == 14) mps = bit; idx = NextLps[idx]; }
                else { bit = mps; idx = NextMps[idx]; }
            }
            do
            {
                if (ct == 0) ByteIn();
                a <<= 1; c <<= 1; ct--;
            } while ((a & 0x8000) == 0);
            cx[i] = (byte)((idx << 1) | mps);
            return bit;
        }
    }
}
