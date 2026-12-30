using System;
using System.Collections.Generic;

namespace TriView.Pdf
{
    enum Tk { Eof, Num, Str, Name, Kw, ArrayStart, ArrayEnd, DictStart, DictEnd }

    /// <summary>Tokenizer for PDF files and content streams.</summary>
    sealed class PdfLexer
    {
        public readonly byte[] B; public int P; public readonly int End;

        // Value of the last token.
        public double N; public bool IsInt; public string S; public byte[] Bytes;

        static readonly byte[] Cls = MakeClasses();       // 0 regular, 1 white space, 2 delimiter
        static readonly Dictionary<int, string> shortKw = new Dictionary<int, string>();

        static byte[] MakeClasses()
        {
            var c = new byte[256];
            foreach (int w in new[] { 0, 9, 10, 12, 13, 32 }) c[w] = 1;
            foreach (char d in "()<>[]{}/%") c[d] = 2;
            return c;
        }

        public PdfLexer(byte[] b, int pos, int end) { B = b; P = pos; End = Math.Min(end, b.Length); }

        public static int Hex(byte b)
        {
            if (b >= '0' && b <= '9') return b - '0';
            if (b >= 'A' && b <= 'F') return b - 'A' + 10;
            if (b >= 'a' && b <= 'f') return b - 'a' + 10;
            return -1;
        }

        public static bool IsWhite(byte b) { return Cls[b] == 1; }

        public void SkipWhite()
        {
            while (P < End)
            {
                byte b = B[P];
                if (Cls[b] == 1) { P++; continue; }
                if (b != '%') return;
                while (P < End && B[P] != 10 && B[P] != 13) P++;
            }
        }

        public Tk Next()
        {
            SkipWhite();
            if (P >= End) return Tk.Eof;
            byte b = B[P];
            if ((b >= '0' && b <= '9') || b == '-' || b == '.' || b == '+') return Number();
            switch (b)
            {
                case (byte)'/': P++; ReadName(); return Tk.Name;
                case (byte)'(': P++; ReadString(); return Tk.Str;
                case (byte)'<':
                    if (P + 1 < End && B[P + 1] == '<') { P += 2; return Tk.DictStart; }
                    P++; ReadHex(); return Tk.Str;
                case (byte)'>':
                    if (P + 1 < End && B[P + 1] == '>') { P += 2; return Tk.DictEnd; }
                    P++; return Next();
                case (byte)'[': P++; return Tk.ArrayStart;
                case (byte)']': P++; return Tk.ArrayEnd;
                case (byte)'{': case (byte)'}': S = b == '{' ? "{" : "}"; P++; return Tk.Kw;
                case (byte)')': P++; return Next();
            }
            int st = P;
            while (P < End && Cls[B[P]] == 0) P++;
            int n = P - st;
            if (n <= 3)
            {
                int key = n;
                for (int i = 0; i < n; i++) key = (key << 8) | B[st + i];
                lock (shortKw)
                {
                    if (!shortKw.TryGetValue(key, out S)) { S = Latin(st, n); if (shortKw.Count < 4096) shortKw[key] = S; }
                }
            }
            else S = Latin(st, n);
            return Tk.Kw;
        }

        string Latin(int st, int n)
        {
            var c = new char[n];
            for (int i = 0; i < n; i++) c[i] = (char)B[st + i];
            return new string(c);
        }

        static readonly double[] Pow10 = { 1, 10, 100, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18 };

        Tk Number()
        {
            int st = P; bool neg = false, digits = false; IsInt = true;
            while (P < End && (B[P] == '-' || B[P] == '+')) { if (B[P] == '-') neg = true; P++; }
            double v = 0; int frac = 0; bool dot = false;
            while (P < End)
            {
                byte b = B[P];
                if (b >= '0' && b <= '9')
                {
                    digits = true;
                    if (!dot) v = v * 10 + (b - '0');
                    else if (frac < 17) { v = v * 10 + (b - '0'); frac++; }
                }
                else if (b == '.' && !dot) { dot = true; IsInt = false; }
                else if (b == '-') { }                          // stray minus signs inside a number are ignored
                else break;
                P++;
            }
            if (!digits && P < End && Cls[B[P]] == 0)
            {
                // Something like "-abc": treat the whole run as a keyword.
                while (P < End && Cls[B[P]] == 0) P++;
                S = Latin(st, P - st);
                return Tk.Kw;
            }
            if (digits && P + 1 < End && (B[P] == 'e' || B[P] == 'E') && (B[P + 1] == '-' || B[P + 1] == '+' || (B[P + 1] >= '0' && B[P + 1] <= '9')))
            {
                int q = P + 1; bool en = B[q] == '-'; if (B[q] == '-' || B[q] == '+') q++;
                int e = 0; int es = q;
                while (q < End && B[q] >= '0' && B[q] <= '9' && q - es < 4) e = e * 10 + B[q++] - '0';
                if (q > es) { P = q; IsInt = false; v *= Math.Pow(10, en ? -e : e); }
            }
            if (frac > 0) v /= Pow10[frac];
            N = neg ? -v : v;
            return Tk.Num;
        }

        void ReadName()
        {
            int st = P; bool esc = false;
            while (P < End && Cls[B[P]] == 0) { if (B[P] == '#') esc = true; P++; }
            if (!esc) { S = Latin(st, P - st); return; }
            var sb = new System.Text.StringBuilder();
            for (int i = st; i < P; i++)
            {
                if (B[i] == '#' && i + 2 < P && Hex(B[i + 1]) >= 0 && Hex(B[i + 2]) >= 0) { sb.Append((char)(Hex(B[i + 1]) * 16 + Hex(B[i + 2]))); i += 2; }
                else sb.Append((char)B[i]);
            }
            S = sb.ToString();
        }

        byte[] buf = new byte[256];

        void ReadString()
        {
            int n = 0, depth = 1;
            while (P < End)
            {
                byte b = B[P++];
                if (b == '(') depth++;
                else if (b == ')') { if (--depth == 0) break; }
                else if (b == '\\')
                {
                    if (P >= End) break;
                    b = B[P++];
                    switch (b)
                    {
                        case (byte)'n': b = 10; break;
                        case (byte)'r': b = 13; break;
                        case (byte)'t': b = 9; break;
                        case (byte)'b': b = 8; break;
                        case (byte)'f': b = 12; break;
                        case 13: if (P < End && B[P] == 10) P++; continue;
                        case 10: continue;
                        default:
                            if (b >= '0' && b <= '7')
                            {
                                int v = b - '0';
                                for (int i = 0; i < 2 && P < End && B[P] >= '0' && B[P] <= '7'; i++) v = v * 8 + B[P++] - '0';
                                b = (byte)v;
                            }
                            break;
                    }
                }
                else if (b == 13) { if (P < End && B[P] == 10) P++; b = 10; }
                if (n == buf.Length) Array.Resize(ref buf, n * 2);
                buf[n++] = b;
            }
            Bytes = new byte[n];
            Buffer.BlockCopy(buf, 0, Bytes, 0, n);
        }

        void ReadHex()
        {
            int n = 0, hi = -1;
            while (P < End)
            {
                byte b = B[P++];
                if (b == '>') break;
                int v = Hex(b);
                if (v < 0) continue;
                if (hi < 0) { hi = v; continue; }
                if (n == buf.Length) Array.Resize(ref buf, n * 2);
                buf[n++] = (byte)(hi * 16 + v); hi = -1;
            }
            if (hi >= 0) { if (n == buf.Length) Array.Resize(ref buf, n * 2); buf[n++] = (byte)(hi * 16); }
            Bytes = new byte[n];
            Buffer.BlockCopy(buf, 0, Bytes, 0, n);
        }

        // ------------------------------------------------------------------ objects

        /// <summary>Marks a keyword where an object was expected.</summary>
        internal sealed class Keyword { public string S; }

        /// <summary>Parses the object that starts at the current position. Null objects and the end of data give null.</summary>
        public object ReadObject(PdfFile f, PdfCrypt crypt, int num, int gen) { return Parse(Next(), f, crypt, num, gen, 0); }

        public object Parse(Tk t, PdfFile f, PdfCrypt crypt, int num, int gen, int depth)
        {
            if (depth > 250) return null;
            switch (t)
            {
                case Tk.Num:
                    {
                        double v = N;
                        if (!IsInt || v < 0 || f == null) return v;
                        // "12 0 R" is a reference.
                        int save = P;
                        if (Next() == Tk.Num && IsInt && N >= 0)
                        {
                            double g = N;
                            SkipWhite();
                            if (P < End && B[P] == 'R' && (P + 1 >= End || Cls[B[P + 1]] != 0)) { P++; return new PdfRef((int)Math.Min(v, int.MaxValue), (int)Math.Min(g, 65535)); }
                        }
                        P = save;
                        return v;
                    }
                case Tk.Str:
                    {
                        byte[] b = Bytes;
                        if (crypt != null) b = crypt.DecryptString(b, num, gen);
                        return new PdfString(b);
                    }
                case Tk.Name: return PdfName.Get(S);
                case Tk.ArrayStart:
                    {
                        var a = new PdfArray(f);
                        while (true)
                        {
                            t = Next();
                            if (t == Tk.ArrayEnd || t == Tk.Eof) break;
                            if (t == Tk.DictEnd) continue;
                            if (t == Tk.Kw && (S == "endobj" || S == "endstream")) { P -= S.Length; break; }
                            object o = Parse(t, f, crypt, num, gen, depth + 1);
                            if (o is Keyword) continue;
                            a.Add(o);
                        }
                        return a;
                    }
                case Tk.DictStart:
                    {
                        var d = new PdfDict(f);
                        while (true)
                        {
                            t = Next();
                            if (t == Tk.DictEnd || t == Tk.Eof) break;
                            if (t == Tk.Kw && (S == "endobj" || S == "stream" || S == "endstream")) { P -= S.Length; break; }
                            if (t != Tk.Name) continue;
                            string key = S;
                            int save = P;
                            t = Next();
                            if (t == Tk.DictEnd || t == Tk.Eof) break;
                            object o = Parse(t, f, crypt, num, gen, depth + 1);
                            var kw = o as Keyword;
                            if (kw != null) { if (kw.S == "endobj" || kw.S == "stream") { P = save; break; } continue; }
                            if (o != null && !d.Has(key)) d.Set(key, o);
                        }
                        return d;
                    }
                case Tk.Kw:
                    if (S == "true") return true;
                    if (S == "false") return false;
                    if (S == "null") return null;
                    return new Keyword { S = S };
            }
            return null;
        }
    }
}
