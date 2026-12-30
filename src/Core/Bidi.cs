using System;
using System.Collections.Generic;
using System.Globalization;

namespace TriView
{
    /// <summary>
    /// The Unicode bidirectional algorithm (UAX #9) for one paragraph or line, without explicit
    /// embeddings: resolves the direction of every character and the visual order of a line.
    /// </summary>
    static class Bidi
    {
        const byte L = 0, R = 1, AL = 2, EN = 3, AN = 4, ES = 5, ET = 6, CS = 7, NSM = 8, BN = 9, S = 10, WS = 11, ON = 12;

        public static bool IsRtl(int c)
        {
            if (c < 0x590) return false;
            if (c <= 0x8FF || c >= 0xFB1D && c <= 0xFDFF || c >= 0xFE70 && c <= 0xFEFC) { byte k = Class(c); return k == R || k == AL; }
            return c == 0x200F || c >= 0x10800 && c <= 0x10FFF || c >= 0x1E800 && c <= 0x1EFFF;
        }

        /// <summary>True when a text contains anything that may be laid out from right to left.</summary>
        public static bool Needed(string s)
        {
            foreach (char c in s) if (c >= 0x590 && (c <= 0x8FF || c == 0x200F || c == 0x202B || c == 0x202E || c >= 0xFB1D && c <= 0xFDFF || c >= 0xFE70 && c <= 0xFEFC || c == 0xD802 || c == 0xD803 || c == 0xD83A || c == 0xD83B)) return true;
            return false;
        }

        static byte Class(int c)
        {
            if (c < 0x80)
            {
                if (c >= '0' && c <= '9') return EN;
                if (c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z') return L;
                switch (c)
                {
                    case '+': case '-': return ES;
                    case '#': case '$': case '%': return ET;
                    case ',': case '.': case '/': case ':': return CS;
                    case 9: case 11: case 13: case 10: return S;
                    case ' ': case 12: return WS;
                }
                return c < 32 ? BN : ON;
            }
            if (c >= 0x590 && c <= 0x8FF || c >= 0xFB1D && c <= 0xFDFF || c >= 0xFE70 && c <= 0xFEFC || c >= 0x10800 && c <= 0x10FFF || c >= 0x1E800 && c <= 0x1EFFF)
            {
                if (c >= 0x660 && c <= 0x669 || c == 0x66B || c == 0x66C || c == 0x6DD || c >= 0x600 && c <= 0x605) return AN;
                if (c >= 0x6F0 && c <= 0x6F9) return EN;
                if (c == 0x60C) return CS;
                if (c == 0x66A || c == 0x609 || c == 0x60A) return ET;
                if (c == 0xFB29) return ES;
                if (c == 0x606 || c == 0x607 || c == 0x60E || c == 0x60F || c == 0x6DE || c == 0x6E9 || c == 0xFD3E || c == 0xFD3F) return ON;
                UnicodeCategory uc = c < 0x10000 ? CharUnicodeInfo.GetUnicodeCategory((char)c) : CharUnicodeInfo.GetUnicodeCategory(char.ConvertFromUtf32(c), 0);
                if (uc == UnicodeCategory.NonSpacingMark) return NSM;
                return c >= 0x600 && c <= 0x7BF || c >= 0x860 && c <= 0x8FF || c >= 0xFB50 && c < 0xFEFF || c >= 0x1EE00 && c <= 0x1EEFF ? AL : R;
            }
            switch (c)
            {
                case 0xA0: case 0x202F: case 0x2044: case 0xFE50: case 0xFE52: case 0xFE55: case 0xFF0C: case 0xFF0E: case 0xFF0F: case 0xFF1A: return CS;
                case 0xB2: case 0xB3: case 0xB9: return EN;
                case 0xB0: case 0xB1: case 0xA2: case 0xA3: case 0xA4: case 0xA5: case 0x212E: case 0x2213: return ET;
                case 0x2212: case 0x207A: case 0x207B: case 0x208A: case 0x208B: case 0xFF0B: case 0xFF0D: return ES;
                case 0x200E: return L;
                case 0x200F: return R;
                case 0xAD: case 0x200B: case 0x200C: case 0x200D: case 0xFEFF: return BN;
                case 0x2028: case 0x3000: case 0x205F: case 0x1680: return WS;
                case 0x2029: case 0x85: return S;
            }
            if (c >= 0x2000 && c <= 0x200A) return WS;
            if (c >= 0x202A && c <= 0x202E || c >= 0x2060 && c <= 0x206F) return BN;
            if (c >= 0x2030 && c <= 0x2034 || c >= 0x20A0 && c <= 0x20CF) return ET;
            if (c >= 0x2070 && c <= 0x2079 || c >= 0x2080 && c <= 0x2089 || c >= 0xFF10 && c <= 0xFF19 || c >= 0x2488 && c <= 0x249B) return EN;
            switch (c < 0x10000 ? CharUnicodeInfo.GetUnicodeCategory((char)c) : CharUnicodeInfo.GetUnicodeCategory(char.ConvertFromUtf32(c), 0))
            {
                case UnicodeCategory.UppercaseLetter: case UnicodeCategory.LowercaseLetter: case UnicodeCategory.TitlecaseLetter: case UnicodeCategory.ModifierLetter:
                case UnicodeCategory.OtherLetter: case UnicodeCategory.SpacingCombiningMark: case UnicodeCategory.LetterNumber: case UnicodeCategory.DecimalDigitNumber:
                case UnicodeCategory.PrivateUse: case UnicodeCategory.OtherNotAssigned: return L;
                case UnicodeCategory.NonSpacingMark: case UnicodeCategory.EnclosingMark: return NSM;
                case UnicodeCategory.OtherNumber: return c >= 0x2460 && c <= 0x24FF ? ON : L;
                case UnicodeCategory.Format: case UnicodeCategory.Control: return BN;
            }
            return ON;
        }

        static int CodePoint(string s, int i)
        {
            char c = s[i];
            if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) return char.ConvertToUtf32(c, s[i + 1]);
            return c;
        }

        /// <summary>
        /// Embedding level of every character. The optional hints give characters without a direction
        /// of their own one: 1 = right to left, -1 = left to right, 0 = undecided.
        /// </summary>
        public static byte[] Levels(string s, int baseLevel, sbyte[] hints)
        {
            int n = s.Length; var t = new byte[n]; var original = new byte[n];
            for (int i = 0; i < n; i++)
            {
                int c = CodePoint(s, i); byte k = Class(c);
                if (hints != null && hints[i] != 0 && (k == ON || k == WS || k == ES || k == ET || k == CS)) k = hints[i] > 0 ? R : L;
                t[i] = original[i] = k;
                if (c > 0xFFFF) { i++; t[i] = original[i] = k; }
            }
            byte sos = baseLevel % 2 == 0 ? L : R;

            // W1 to W3
            byte prev = sos, strong = sos;
            for (int i = 0; i < n; i++)
            {
                if (t[i] == BN) continue;
                if (t[i] == NSM) t[i] = prev;
                prev = t[i];
                if (t[i] == L || t[i] == R || t[i] == AL) strong = t[i];
                else if (t[i] == EN && strong == AL) t[i] = AN;
            }
            for (int i = 0; i < n; i++) if (t[i] == AL) t[i] = R;
            // W4
            for (int i = 1; i + 1 < n; i++)
            {
                if (t[i] != ES && t[i] != CS) continue;
                byte a = t[i - 1], b = t[i + 1];
                if (a == b && (a == EN || a == AN && t[i] == CS)) t[i] = a;
            }
            // W5
            for (int i = 0; i < n; i++)
            {
                if (t[i] != ET) continue;
                int j = i; while (j < n && (t[j] == ET || t[j] == BN)) j++;
                bool number = i > 0 && t[i - 1] == EN || j < n && t[j] == EN;
                for (int k = i; k < j; k++) if (number && t[k] == ET) t[k] = EN;
                i = j - 1;
            }
            // W6, W7
            strong = sos;
            for (int i = 0; i < n; i++)
            {
                if (t[i] == ES || t[i] == ET || t[i] == CS) t[i] = ON;
                if (t[i] == L || t[i] == R) strong = t[i];
                else if (t[i] == EN && strong == L) t[i] = L;
            }
            // N1, N2: spaces and symbols follow their surroundings
            for (int i = 0; i < n; i++)
            {
                if (t[i] < S && t[i] != BN) continue;
                int j = i; while (j < n && (t[j] >= S || t[j] == BN)) j++;
                byte a = i == 0 ? sos : t[i - 1] == L ? L : R, b = j == n ? sos : t[j] == L ? L : R;
                for (int k = i; k < j; k++) t[k] = a == b ? a : sos;
                i = j - 1;
            }
            var lv = new byte[n];
            for (int i = 0; i < n; i++) lv[i] = (byte)(baseLevel % 2 == 0 ? t[i] == L ? baseLevel : t[i] == R ? baseLevel + 1 : baseLevel + 2 : t[i] == R ? baseLevel : baseLevel + 1);
            // L1: separators and the blanks before them keep the paragraph level
            bool trail = true;
            for (int i = n - 1; i >= 0; i--)
            {
                byte k = original[i];
                if (k == S) trail = true; else if (k != WS && k != BN) trail = false;
                if (trail) lv[i] = (byte)baseLevel;
            }
            return lv;
        }

        /// <summary>Rule L2 for a line: element i of the result is the item shown at position i from the left.</summary>
        public static int[] Order(IList<byte> levels)
        {
            int n = levels.Count; var o = new int[n]; int max = 0, min = 255;
            for (int i = 0; i < n; i++) { o[i] = i; max = Math.Max(max, levels[i]); if (levels[i] % 2 == 1) min = Math.Min(min, levels[i]); }
            for (int k = max; k >= min; k--)
                for (int i = 0; i < n; i++)
                {
                    if (levels[o[i]] < k) continue;
                    int j = i; while (j < n && levels[o[j]] >= k) j++;
                    Array.Reverse(o, i, j - i);
                    i = j;
                }
            return o;
        }

        const string Pairs = "()[]{}<>\u00AB\u00BB\u2039\u203A\u2264\u2265\u2308\u2309\u230A\u230B\u27E8\u27E9\u3008\u3009\u300A\u300B\u300C\u300D\u300E\u300F\u3010\u3011\u3014\u3015\u3016\u3017\u2045\u2046\u207D\u207E\u208D\u208E\u2208\u220B\u226A\u226B\u2282\u2283\u2286\u2287";

        public static char Mirror(char c)
        {
            if (c < 0x100 && c != '(' && c != ')' && c != '[' && c != ']' && c != '{' && c != '}' && c != '<' && c != '>' && c != 0xAB && c != 0xBB) return c;
            int i = Pairs.IndexOf(c);
            return i < 0 ? c : Pairs[i ^ 1];
        }
    }
}
