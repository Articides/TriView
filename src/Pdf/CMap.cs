using System;
using System.Collections.Generic;
using System.Text;

namespace TriView.Pdf
{
    /// <summary>Character code mapping for composite fonts, and code to Unicode maps.</summary>
    sealed class CMap
    {
        struct Space { public int Len; public uint Lo, Hi; }

        readonly List<Space> spaces = new List<Space>();
        int[] one, two;                                   // code -> CID for one and two byte codes, -1 = undefined
        List<uint[]> wide;                                // length, first, last, CID for three and four byte codes
        readonly Dictionary<int, string> uni = new Dictionary<int, string>();
        public bool Vertical, Identity;

        // Predefined legacy CMaps: text is decoded through a Windows code page.
        Encoding legacy; int legacyKind;                  // 0 none, 1 code page, 2 UTF-16BE, 3 JIS row/cell
        int asciiCid = 1;


        public static CMap Load(object o)
        {
            var n = o as PdfName;
            if (n != null) return Predefined(n.V);
            var s = o as PdfStream;
            if (s == null) return null;
            var m = new CMap();
            object b = s.Dict["UseCMap"];
            if (b != null) m.Use(Load(b));
            if (s.Dict.Int("WMode", 0) == 1) m.Vertical = true;
            m.Parse(s.Decode());
            return m;
        }

        static CMap Predefined(string name)
        {
            var m = new CMap { Vertical = name == "V" || name.EndsWith("-V", StringComparison.Ordinal) };
            int cp = 0;
            if (name.StartsWith("Identity", StringComparison.Ordinal)) { m.Identity = true; return m; }
            if (name.Contains("UCS2") || name.Contains("UTF16")) m.legacyKind = 2;
            else if (name.Contains("RKSJ")) cp = 932;
            else if (name.StartsWith("GB", StringComparison.Ordinal)) cp = 936;
            else if (name.Contains("B5") || name.StartsWith("HK", StringComparison.Ordinal) || name.StartsWith("ET", StringComparison.Ordinal)) cp = 950;
            else if (name.StartsWith("KSC", StringComparison.Ordinal)) cp = 949;
            else if (name.StartsWith("EUC", StringComparison.Ordinal)) cp = 20932;
            else if (name == "H" || name == "V" || name.StartsWith("Ext-", StringComparison.Ordinal) || name.StartsWith("Add-", StringComparison.Ordinal)) { m.legacyKind = 3; cp = 932; }
            else return null;
            if (cp != 0)
            {
                try { m.legacy = Encoding.GetEncoding(cp); } catch (Exception) { return null; }
                if (m.legacyKind == 0) m.legacyKind = 1;
            }
            if ((cp == 932 && !name.Contains("msp")) || name.Contains("-HW-")) m.asciiCid = cp == 949 ? 8094 : 231;
            if (cp == 936 && !name.Contains("p-") && !name.Contains("2K") && !name.Contains("pc")) m.asciiCid = 814;
            if (cp == 950 && !name.Contains("ms") && !name.Contains("pc")) m.asciiCid = 13648;
            return m;
        }

        void Use(CMap b)
        {
            if (b == null) return;
            spaces.AddRange(b.spaces); Vertical |= b.Vertical;
            if (b.Identity) { spaces.Add(new Space { Len = 2, Lo = 0, Hi = 0xFFFF }); Map(2, 0, 0xFFFF, 0); }
            if (b.one != null) one = (int[])b.one.Clone();
            if (b.two != null) two = (int[])b.two.Clone();
            if (b.wide != null) wide = new List<uint[]>(b.wide);
            if (b.legacyKind != 0) { legacy = b.legacy; legacyKind = b.legacyKind; asciiCid = b.asciiCid; }
        }

        static uint Code(byte[] b) { uint v = 0; for (int i = 0; i < b.Length && i < 4; i++) v = (v << 8) | b[i]; return v; }

        void Map(int len, uint lo, uint hi, int cid)
        {
            if (hi < lo) return;
            if (len == 1) { if (one == null) one = Fresh(256); for (uint c = lo; c <= hi && c < 256; c++) one[c] = cid + (int)(c - lo); }
            else if (len == 2) { if (two == null) two = Fresh(65536); for (uint c = lo; c <= hi && c < 65536; c++) two[c] = cid + (int)(c - lo); }
            else { if (wide == null) wide = new List<uint[]>(); wide.Add(new[] { (uint)len, lo, hi, (uint)cid }); }
        }

        static int[] Fresh(int n) { var a = new int[n]; for (int i = 0; i < n; i++) a[i] = -1; return a; }

        static string Utf16(byte[] b)
        {
            if (b.Length == 1) return ((char)b[0]).ToString();
            return Encoding.BigEndianUnicode.GetString(b, 0, b.Length & ~1);
        }

        static string Plus(string s, uint k)
        {
            if (k == 0 || s.Length == 0) return s;
            if (s.Length >= 2 && char.IsSurrogatePair(s, s.Length - 2)) { int cp = char.ConvertToUtf32(s, s.Length - 2) + (int)k; return cp <= 0x10FFFF ? s.Substring(0, s.Length - 2) + char.ConvertFromUtf32(cp) : s; }
            return s.Substring(0, s.Length - 1) + (char)(s[s.Length - 1] + k);
        }

        void Parse(byte[] d)
        {
            var lx = new PdfLexer(d, 0, d.Length); string lastName = null; bool wmode = false; int work = 0;
            while (true)
            {
                Tk t = lx.Next();
                if (t == Tk.Eof) return;
                if (t == Tk.Name) { wmode = lx.S == "WMode"; lastName = lx.S; continue; }
                if (t == Tk.Num) { if (wmode) Vertical = lx.N == 1; wmode = false; continue; }
                if (t != Tk.Kw) continue;
                switch (lx.S)
                {
                    case "usecmap": if (lastName != null) Use(Predefined(lastName)); break;
                    case "begincodespacerange":
                        while (lx.Next() == Tk.Str)
                        {
                            byte[] a = lx.Bytes;
                            if (lx.Next() != Tk.Str) break;
                            if (a.Length > 0 && a.Length <= 4) spaces.Add(new Space { Len = a.Length, Lo = Code(a), Hi = Code(lx.Bytes) });
                        }
                        break;
                    case "begincidrange":
                        while (lx.Next() == Tk.Str)
                        {
                            byte[] a = lx.Bytes;
                            if (lx.Next() != Tk.Str) break;
                            uint hi = Code(lx.Bytes);
                            if (lx.Next() != Tk.Num) break;
                            Map(a.Length, Code(a), hi, (int)lx.N);
                        }
                        break;
                    case "begincidchar":
                        while (lx.Next() == Tk.Str)
                        {
                            byte[] a = lx.Bytes;
                            if (lx.Next() != Tk.Num) break;
                            Map(a.Length, Code(a), Code(a), (int)lx.N);
                        }
                        break;
                    case "beginbfchar":
                        while (lx.Next() == Tk.Str)
                        {
                            byte[] a = lx.Bytes;
                            t = lx.Next();
                            if (t == Tk.Str) uni[(int)Code(a)] = Utf16(lx.Bytes);
                            else if (t == Tk.Name) { string u = Encodings.NameToUnicode(lx.S); if (u != null) uni[(int)Code(a)] = u; }
                            else break;
                        }
                        break;
                    case "beginbfrange":
                        while (lx.Next() == Tk.Str)
                        {
                            uint lo = Code(lx.Bytes);
                            if (lx.Next() != Tk.Str) break;
                            uint hi = Math.Min(Code(lx.Bytes), lo + 65535);
                            t = lx.Next();
                            if (t == Tk.Str)
                            {
                                string s = Utf16(lx.Bytes);
                                for (uint c = lo; c <= hi && c >= lo && (work += 1) < 400000; c++) uni[(int)c] = Plus(s, c - lo);
                            }
                            else if (t == Tk.ArrayStart)
                            {
                                uint c = lo;
                                while ((t = lx.Next()) != Tk.ArrayEnd && t != Tk.Eof)
                                {
                                    if (t == Tk.Str) uni[(int)c] = Utf16(lx.Bytes);
                                    c++;
                                }
                            }
                            else break;
                        }
                        break;
                }
            }
        }

        /// <summary>Reads the next character code from a string.</summary>
        public int Next(byte[] s, ref int p, out int len)
        {
            int left = s.Length - p;
            if (Identity || (spaces.Count == 0 && legacyKind == 0))
            {
                len = Math.Min(2, left);
                int v = len == 2 ? (s[p] << 8) | s[p + 1] : s[p];
                p += len;
                return v;
            }
            if (spaces.Count == 0)
            {
                byte b = s[p];
                if (legacyKind == 2) len = left >= 4 && b >= 0xD8 && b <= 0xDB ? 4 : 2;
                else if (legacyKind == 3) len = 2;
                else if (legacy.CodePage == 932) len = (b >= 0x81 && b <= 0x9F) || (b >= 0xE0 && b <= 0xFC) ? 2 : 1;
                else len = b >= 0x81 && b != 0xFF ? 2 : 1;
                len = Math.Min(len, left);
                int v = 0;
                for (int i = 0; i < len; i++) v = (v << 8) | s[p + i];
                p += len;
                return v;
            }
            uint c = 0; int shortest = 4;
            for (int n = 1; n <= 4 && n <= left; n++)
            {
                c = (c << 8) | s[p + n - 1];
                foreach (Space r in spaces)
                {
                    if (r.Len < shortest) shortest = r.Len;
                    if (r.Len != n) continue;
                    bool ok = true;
                    for (int sh = 0; sh < n * 8 && ok; sh += 8) { uint x = (c >> sh) & 255; ok = x >= ((r.Lo >> sh) & 255) && x <= ((r.Hi >> sh) & 255); }
                    if (ok) { len = n; p += n; return (int)c; }
                }
            }
            len = Math.Min(shortest, left); c = 0;
            for (int i = 0; i < len; i++) c = (c << 8) | s[p + i];
            p += len;
            return (int)c;
        }

        /// <summary>CID for a character code.</summary>
        public int Cid(int code, int len)
        {
            if (Identity) return code;
            int v = -1;
            if (len == 1 && one != null) v = one[code & 255];
            else if (len == 2 && two != null) v = two[code & 65535];
            else if (wide != null) foreach (uint[] w in wide) if (w[0] == len && (uint)code >= w[1] && (uint)code <= w[2]) { v = (int)(w[3] + (uint)code - w[1]); break; }
            if (v < 0 && legacyKind != 0) v = LegacyCid(code, len);
            return v < 0 ? (one == null && two == null && wide == null && legacyKind == 0 ? code : 0) : v;
        }

        /// <summary>Text for a code according to the ToUnicode data of this map, or null.</summary>
        public string Unicode(int code)
        {
            string s;
            return uni.TryGetValue(code, out s) ? s : null;
        }

        // ------------------------------------------------------------------ legacy encodings

        /// <summary>Text for a code of a predefined legacy CMap, or null.</summary>
        public string LegacyText(int code, int len)
        {
            if (legacyKind == 2) return len == 4 ? new string(new[] { (char)(code >> 16), (char)code }) : ((char)code).ToString();
            if (legacyKind == 3) { code = JisToSjis(code); len = 2; }
            if (legacy == null) return null;
            string s = legacy.GetString(len == 1 ? new[] { (byte)code } : new[] { (byte)(code >> 8), (byte)code });
            return s.Length == 0 || s[0] == '\uFFFD' ? null : s;
        }

        static int JisToSjis(int j)
        {
            int hi = (j >> 8) - 0x21, lo = (j & 255) - 0x21;
            if (hi < 0 || lo < 0) return 0x20;
            int s1 = hi / 2 + (hi / 2 < 31 ? 0x81 : 0xC1), s2 = (hi & 1) == 0 ? lo + (lo < 63 ? 0x40 : 0x41) : lo + 0x9F;
            return (s1 << 8) | s2;
        }

        int LegacyCid(int code, int len)
        {
            if (legacyKind == 2)
            {
                if (len == 2 && code >= 0x20 && code < 0x7F) return code - 0x20 + asciiCid;
                return -1;
            }
            if (len == 1)
            {
                if (code >= 0x20 && code < 0x7F) return code - 0x20 + asciiCid;
                if (legacy.CodePage == 932 && code >= 0xA1 && code <= 0xDF) return code - 0xA1 + 327;
                return -1;
            }
            int row, cell;
            if (legacyKind == 3) { row = (code >> 8) - 0x20; cell = (code & 255) - 0x20; return Japan1(row, cell); }
            if (legacy.CodePage == 932)
            {
                int hi = code >> 8, lo = code & 255;
                hi -= hi >= 0xE0 ? 0xC1 : 0x81;
                row = hi * 2 + 1; cell = lo - (lo >= 0x80 ? 0x41 : 0x40) + 1;
                if (cell > 94) { row++; cell -= 94; }
                return Japan1(row, cell);
            }
            row = (code >> 8) - 0xA0; cell = (code & 255) - 0xA0;
            if (legacy.CodePage == 20932) return Japan1(row, cell);
            if (cell < 1 || cell > 94) return -1;
            if (legacy.CodePage == 936 && row >= 16 && row <= 87) return row <= 55 ? 939 + (row - 16) * 94 + cell - 1 : 4694 + (row - 56) * 94 + cell - 1;
            if (legacy.CodePage == 936 && row == 1) return 95 + cell;
            if (legacy.CodePage == 936 && row == 3) return 261 + cell;
            if (legacy.CodePage == 949 && row >= 16 && row <= 40) return 1086 + (row - 16) * 94 + cell - 1;
            return -1;
        }

        // Filled cells of the non-kanji rows of JIS X 0208: row, first cell, last cell, first CID.
        static readonly int[][] JisRows =
        {
            new[] { 1, 1, 94, 633 }, new[] { 2, 1, 14, 727 }, new[] { 2, 26, 33, 741 }, new[] { 2, 42, 48, 749 }, new[] { 2, 60, 74, 756 }, new[] { 2, 82, 89, 771 }, new[] { 2, 94, 94, 779 },
            new[] { 3, 16, 25, 780 }, new[] { 3, 33, 58, 790 }, new[] { 3, 65, 90, 816 }, new[] { 4, 1, 83, 842 }, new[] { 5, 1, 86, 925 }, new[] { 6, 1, 24, 1011 }, new[] { 6, 33, 56, 1035 },
            new[] { 7, 1, 33, 1059 }, new[] { 7, 49, 81, 1092 }
        };

        static int Japan1(int row, int cell)
        {
            foreach (int[] r in JisRows) if (r[0] == row && cell >= r[1] && cell <= r[2]) return r[3] + cell - r[1];
            if (row >= 16 && row <= 47 && cell >= 1 && cell <= 94) return 1125 + (row - 16) * 94 + cell - 1;
            if (row >= 48 && row <= 84 && cell >= 1 && cell <= 94) return 4090 + (row - 48) * 94 + cell - 1;
            return -1;
        }

        static readonly Dictionary<string, Dictionary<int, int>> cidText = new Dictionary<string, Dictionary<int, int>>();

        /// <summary>Unicode value for a CID of an Adobe character collection as far as it can be derived, or 0.</summary>
        public static int CidToUnicode(string ordering, int cid)
        {
            Dictionary<int, int> d;
            lock (cidText)
            {
                if (!cidText.TryGetValue(ordering, out d))
                {
                    d = new Dictionary<int, int>();
                    string name = ordering == "Japan1" ? "90ms-RKSJ-H" : ordering == "GB1" ? "GBK-EUC-H" : ordering == "Korea1" ? "KSCms-UHC-H" : null;
                    if (name != null)
                    {
                        CMap m = Predefined(name);
                        if (m != null)
                        {
                            for (int c = 0x20; c < 0x7F; c++) { d[c - 0x1F] = c; d[c - 0x20 + m.asciiCid] = c; }
                            for (int hi = 0x81; hi < 0xFE; hi++)
                                for (int lo = 0x40; lo < 0xFF; lo++)
                                {
                                    int code = (hi << 8) | lo, k = m.LegacyCid(code, 2);
                                    if (k <= 0 || d.ContainsKey(k)) continue;
                                    string s = m.LegacyText(code, 2);
                                    if (!string.IsNullOrEmpty(s) && s[0] != '?' && (s[0] != '\u30FB' || code == 0x8145)) d[k] = s[0];   // undefined cells decode to a middle dot
                                }
                            for (int c = 0xA1; c <= 0xDF && ordering == "Japan1"; c++) d[c - 0xA1 + 327] = 0xFF61 + c - 0xA1;
                        }
                    }
                    cidText[ordering] = d;
                }
            }
            int u;
            return d.TryGetValue(cid, out u) ? u : 0;
        }
    }
}
