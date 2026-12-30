using System;
using System.Collections.Generic;
using System.Text;

namespace TriView.Pdf
{
    sealed class PdfName
    {
        public readonly string V;
        PdfName(string v) { V = v; }
        static readonly Dictionary<string, PdfName> pool = new Dictionary<string, PdfName>();
        public static PdfName Get(string s)
        {
            lock (pool)
            {
                PdfName n;
                if (!pool.TryGetValue(s, out n)) pool[s] = n = new PdfName(s);
                return n;
            }
        }
        public override string ToString() { return "/" + V; }
    }

    sealed class PdfRef
    {
        public readonly int Num, Gen;
        public PdfRef(int n, int g) { Num = n; Gen = g; }
        public override string ToString() { return Num + " " + Gen + " R"; }
    }

    sealed class PdfString
    {
        public byte[] B;
        public PdfString(byte[] b) { B = b; }

        static readonly char[] DocEncoding = MakeDocEncoding();
        static char[] MakeDocEncoding()
        {
            var t = new char[256];
            for (int i = 0; i < 256; i++) t[i] = (char)i;
            const string a = "\u02D8\u02C7\u02C6\u02D9\u02DD\u02DB\u02DA\u02DC";
            for (int i = 0; i < a.Length; i++) t[0x18 + i] = a[i];
            const string b = "\u2022\u2020\u2021\u2026\u2014\u2013\u0192\u2044\u2039\u203A\u2212\u2030\u201E\u201C\u201D\u2018\u2019\u201A\u2122\uFB01\uFB02\u0141\u0152\u0160\u0178\u017D\u0131\u0142\u0153\u0161\u017E";
            for (int i = 0; i < b.Length; i++) t[0x80 + i] = b[i];
            t[0xA0] = '\u20AC';
            return t;
        }

        /// <summary>The string as human readable text (PDFDocEncoding, UTF-16 or UTF-8).</summary>
        public string Text
        {
            get
            {
                if (B.Length >= 2 && B[0] == 0xFE && B[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(B, 2, B.Length - 2);
                if (B.Length >= 2 && B[0] == 0xFF && B[1] == 0xFE) return Encoding.Unicode.GetString(B, 2, B.Length - 2);
                if (B.Length >= 3 && B[0] == 0xEF && B[1] == 0xBB && B[2] == 0xBF) return Encoding.UTF8.GetString(B, 3, B.Length - 3);
                var c = new char[B.Length];
                for (int i = 0; i < c.Length; i++) c[i] = DocEncoding[B[i]];
                return new string(c);
            }
        }

        /// <summary>Bytes as Latin-1 characters, for use as a lookup key.</summary>
        public string Key { get { var c = new char[B.Length]; for (int i = 0; i < c.Length; i++) c[i] = (char)B[i]; return new string(c); } }
    }

    sealed class PdfDict
    {
        readonly Dictionary<string, object> map = new Dictionary<string, object>();
        public readonly PdfFile File;
        /// <summary>Object number when the dictionary is an indirect object, otherwise 0.</summary>
        public int Num;

        public PdfDict(PdfFile f) { File = f; }

        public void Set(string k, object v) { map[k] = v; }
        public bool Has(string k) { return map.ContainsKey(k); }
        public IEnumerable<string> Keys { get { return map.Keys; } }
        public int Count { get { return map.Count; } }

        public object Raw(string k) { object o; return map.TryGetValue(k, out o) ? o : null; }

        public object this[string k]
        {
            get
            {
                object o;
                if (!map.TryGetValue(k, out o)) return null;
                return o is PdfRef && File != null ? File.Resolve(o) : o;
            }
        }

        public object Either(string a, string b) { return this[a] ?? this[b]; }

        public PdfDict Dict(string k)
        {
            object o = this[k];
            var s = o as PdfStream;
            return s != null ? s.Dict : o as PdfDict;
        }

        public PdfArray Arr(string k) { return this[k] as PdfArray; }
        public PdfStream Stream(string k) { return this[k] as PdfStream; }
        public string Name(string k) { var n = this[k] as PdfName; return n == null ? null : n.V; }
        public double Num_(string k, double def) { object o = this[k]; return o is double ? (double)o : def; }

        public int Int(string k, int def)
        {
            object o = this[k];
            if (!(o is double)) return def;
            double d = (double)o;
            return d >= int.MaxValue ? int.MaxValue : d <= int.MinValue ? int.MinValue : (int)d;
        }

        public bool Bool(string k, bool def) { object o = this[k]; return o is bool ? (bool)o : def; }
        public string Str(string k) { var s = this[k] as PdfString; return s == null ? null : s.Text; }
    }

    sealed class PdfArray
    {
        readonly List<object> items = new List<object>();
        readonly PdfFile file;
        public PdfArray(PdfFile f) { file = f; }
        public void Add(object o) { items.Add(o); }
        public int Count { get { return items.Count; } }
        public object Raw(int i) { return i >= 0 && i < items.Count ? items[i] : null; }

        public object this[int i]
        {
            get
            {
                if (i < 0 || i >= items.Count) return null;
                object o = items[i];
                return o is PdfRef && file != null ? file.Resolve(o) : o;
            }
        }

        public double Num(int i, double def) { object o = this[i]; return o is double ? (double)o : def; }
        public string Name(int i) { var n = this[i] as PdfName; return n == null ? null : n.V; }
        public PdfDict Dict(int i) { object o = this[i]; var s = o as PdfStream; return s != null ? s.Dict : o as PdfDict; }

        public double[] Numbers()
        {
            var r = new double[Count];
            for (int i = 0; i < r.Length; i++) r[i] = Num(i, 0);
            return r;
        }

        /// <summary>Interprets six numbers as a matrix; identity when the array is unusable.</summary>
        public static Mat Matrix(PdfArray a)
        {
            return a == null || a.Count < 6 ? Mat.Identity : new Mat(a.Num(0, 1), a.Num(1, 0), a.Num(2, 0), a.Num(3, 1), a.Num(4, 0), a.Num(5, 0));
        }
    }

    sealed class PdfStream
    {
        public readonly PdfDict Dict;
        readonly byte[] src; readonly int off, len;
        readonly PdfCrypt crypt; readonly int num, gen;

        public PdfStream(PdfDict d, byte[] data, int offset, int length, PdfCrypt c, int n, int g)
        {
            Dict = d; src = data; off = offset; len = length; crypt = c; num = n; gen = g;
        }

        public int Num { get { return num; } }

        /// <summary>Names of the filters in the order they have to be undone.</summary>
        public List<string> Filters(out List<PdfDict> parms)
        {
            var names = new List<string>(); parms = new List<PdfDict>();
            object f = Dict.Either("Filter", "F"), p = Dict.Either("DecodeParms", "DP");
            var fn = f as PdfName; var fa = f as PdfArray;
            if (fn != null) { names.Add(fn.V); parms.Add(p as PdfDict ?? (p is PdfArray ? ((PdfArray)p).Dict(0) : null)); }
            else if (fa != null)
                for (int i = 0; i < fa.Count; i++)
                {
                    names.Add(fa.Name(i) ?? "");
                    var pa = p as PdfArray;
                    parms.Add(pa != null ? pa.Dict(i) : fa.Count == 1 ? p as PdfDict : null);
                }
            return names;
        }

        byte[] Raw(List<string> filters, List<PdfDict> parms)
        {
            var r = new byte[len];
            Buffer.BlockCopy(src, off, r, 0, len);
            if (crypt == null) return r;
            if (filters.Count > 0 && filters[0] == "Crypt")
            {
                string name = parms[0] == null ? "Identity" : parms[0].Name("Name") ?? "Identity";
                return crypt.DecryptWith(name, r, num, gen);
            }
            return crypt.DecryptStream(r, num, gen);
        }

        /// <summary>Fully decoded data. Image filters are left in place and reported through <paramref name="image"/>.</summary>
        public byte[] Decode(out string image, out PdfDict imageParms)
        {
            List<PdfDict> parms;
            List<string> filters = Filters(out parms);
            byte[] d = Raw(filters, parms);
            image = null; imageParms = null;
            for (int i = 0; i < filters.Count; i++)
            {
                switch (filters[i])
                {
                    case "FlateDecode": case "Fl": { bool ok; d = Filter.Predict(Inflate.Zlib(d, 0, d.Length, out ok), parms[i]); break; }
                    case "LZWDecode": case "LZW": d = Filter.Predict(Filter.Lzw(d, parms[i] == null ? 1 : parms[i].Int("EarlyChange", 1)), parms[i]); break;
                    case "ASCII85Decode": case "A85": d = Filter.Ascii85(d); break;
                    case "ASCIIHexDecode": case "AHx": d = Filter.AsciiHex(d); break;
                    case "RunLengthDecode": case "RL": d = Filter.RunLength(d); break;
                    case "Crypt": break;
                    case "DCTDecode": case "DCT": image = "DCT"; imageParms = parms[i]; return d;
                    case "JPXDecode": image = "JPX"; imageParms = parms[i]; return d;
                    case "CCITTFaxDecode": case "CCF": image = "CCITT"; imageParms = parms[i]; return d;
                    case "JBIG2Decode": image = "JBIG2"; imageParms = parms[i]; return d;
                    default: return d;
                }
            }
            return d;
        }

        public byte[] Decode() { string s; PdfDict p; return Decode(out s, out p); }
    }

    /// <summary>General purpose stream filters (ISO 32000-1, 7.4).</summary>
    static class Filter
    {
        public static byte[] AsciiHex(byte[] d)
        {
            var o = new List<byte>(d.Length / 2); int hi = -1;
            foreach (byte b in d)
            {
                int v = PdfLexer.Hex(b);
                if (v < 0) { if (b == '>') break; continue; }
                if (hi < 0) hi = v; else { o.Add((byte)(hi * 16 + v)); hi = -1; }
            }
            if (hi >= 0) o.Add((byte)(hi * 16));
            return o.ToArray();
        }

        public static byte[] Ascii85(byte[] d)
        {
            var o = new List<byte>(d.Length * 4 / 5);
            uint v = 0; int n = 0, i = 0;
            if (d.Length > 1 && d[0] == '<' && d[1] == '~') i = 2;
            for (; i < d.Length; i++)
            {
                byte b = d[i];
                if (b == '~') break;
                if (b == 'z' && n == 0) { o.Add(0); o.Add(0); o.Add(0); o.Add(0); continue; }
                if (b < '!' || b > 'u') continue;
                v = v * 85 + (uint)(b - '!');
                if (++n == 5) { o.Add((byte)(v >> 24)); o.Add((byte)(v >> 16)); o.Add((byte)(v >> 8)); o.Add((byte)v); v = 0; n = 0; }
            }
            if (n > 1)
            {
                for (int k = n; k < 5; k++) v = v * 85 + 84;
                for (int k = 0; k < n - 1; k++) o.Add((byte)(v >> (24 - 8 * k)));
            }
            return o.ToArray();
        }

        public static byte[] RunLength(byte[] d)
        {
            var o = new List<byte>(d.Length * 2);
            for (int i = 0; i < d.Length; )
            {
                int n = d[i++];
                if (n == 128) break;
                if (n < 128) for (int k = 0; k <= n && i < d.Length; k++) o.Add(d[i++]);
                else if (i < d.Length) { byte b = d[i++]; for (int k = 0; k < 257 - n; k++) o.Add(b); }
            }
            return o.ToArray();
        }

        public static byte[] Lzw(byte[] d, int early)
        {
            var o = new byte[Math.Max(256, d.Length * 4)]; int n = 0;
            var prefix = new int[4097]; var suffix = new byte[4097]; var length = new int[4097];
            for (int i = 0; i < 256; i++) { suffix[i] = (byte)i; length[i] = 1; prefix[i] = -1; }
            int next = 258, bits = 9, prev = -1; uint buf = 0; int cnt = 0, p = 0;
            while (true)
            {
                while (cnt < bits && p < d.Length) { buf = (buf << 8) | d[p++]; cnt += 8; }
                if (cnt < bits) break;
                int code = (int)(buf >> (cnt - bits)) & ((1 << bits) - 1); cnt -= bits;
                if (code == 256) { next = 258; bits = 9; prev = -1; continue; }
                if (code == 257) break;
                int len;
                if (code < next && (code < 256 || code >= 258)) len = length[code];
                else if (code == next && prev >= 0) len = length[prev] + 1;
                else break;
                if (n + len > o.Length) Array.Resize(ref o, Math.Max(o.Length * 2, n + len));
                int c = code == next ? prev : code, w = n + (code == next ? len - 1 : len);
                while (c >= 0 && w > n) { o[--w] = suffix[c]; c = prefix[c]; }
                if (code == next) o[n + len - 1] = o[n];
                if (prev >= 0 && next < 4096) { prefix[next] = prev; suffix[next] = o[n]; length[next] = length[prev] + 1; next++; }
                n += len; prev = code;
                int limit = next + early;
                bits = limit >= 2048 ? 12 : limit >= 1024 ? 11 : limit >= 512 ? 10 : 9;
            }
            Array.Resize(ref o, n);
            return o;
        }

        public static byte[] Predict(byte[] d, PdfDict p)
        {
            int pred = p == null ? 1 : p.Int("Predictor", 1);
            if (pred <= 1) return d;
            int colors = Math.Max(1, p.Int("Colors", 1)), bpc = Math.Max(1, p.Int("BitsPerComponent", 8)), cols = Math.Max(1, p.Int("Columns", 1));
            int bpp = Math.Max(1, (colors * bpc + 7) / 8), row = (int)(((long)colors * bpc * cols + 7) / 8);
            if (pred == 2)
            {
                for (int y = 0; y + 1 <= (d.Length + row - 1) / row; y++)
                {
                    int s = y * row, e = Math.Min(d.Length, s + row);
                    if (bpc == 8) for (int i = s + colors; i < e; i++) d[i] += d[i - colors];
                    else if (bpc == 16)
                        for (int i = s + 2 * colors; i + 1 < e; i += 2)
                        {
                            int v = ((d[i] << 8) | d[i + 1]) + ((d[i - 2 * colors] << 8) | d[i - 2 * colors + 1]);
                            d[i] = (byte)(v >> 8); d[i + 1] = (byte)v;
                        }
                    else
                    {
                        var last = new int[colors]; int mask = (1 << bpc) - 1;
                        for (int x = 0; x < cols * colors; x++)
                        {
                            int bit = x * bpc, b = s + (bit >> 3), sh = 8 - bpc - (bit & 7);
                            if (b >= e) break;
                            int v = (((d[b] >> sh) & mask) + last[x % colors]) & mask;
                            last[x % colors] = v;
                            d[b] = (byte)((d[b] & ~(mask << sh)) | (v << sh));
                        }
                    }
                }
                return d;
            }
            int rows = (d.Length + row) / (row + 1);
            var o = new byte[rows * row];
            for (int y = 0; y < rows; y++)
            {
                int s = y * (row + 1), t = d[s++], q = y * row, n = Math.Min(row, d.Length - s);
                for (int i = 0; i < n; i++)
                {
                    int a = i >= bpp ? o[q + i - bpp] : 0, b = y > 0 ? o[q + i - row] : 0, v = d[s + i];
                    switch (t)
                    {
                        case 1: v += a; break;
                        case 2: v += b; break;
                        case 3: v += (a + b) >> 1; break;
                        case 4:
                            {
                                int c = i >= bpp && y > 0 ? o[q + i - row - bpp] : 0;
                                int pa = Math.Abs(b - c), pb = Math.Abs(a - c), pc = Math.Abs(a + b - 2 * c);
                                v += pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
                                break;
                            }
                    }
                    o[q + i] = (byte)v;
                }
            }
            return o;
        }
    }
}
