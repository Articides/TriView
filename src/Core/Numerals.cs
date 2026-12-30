using System;
using System.Text;

namespace TriView
{
    /// <summary>Number formats used by page labels, lists and page fields.</summary>
    static class Numerals
    {
        public static string Roman(int n)
        {
            if (n <= 0 || n > 9999) return n.ToString();
            int[] v = { 1000, 900, 500, 400, 100, 90, 50, 40, 10, 9, 5, 4, 1 };
            string[] s = { "M", "CM", "D", "CD", "C", "XC", "L", "XL", "X", "IX", "V", "IV", "I" };
            var sb = new StringBuilder();
            for (int i = 0; i < v.Length; i++) while (n >= v[i]) { sb.Append(s[i]); n -= v[i]; }
            return sb.ToString();
        }

        /// <summary>A, B ... Z, AA, BB ... as word processors and PDF page labels count.</summary>
        public static string Letters(int n, char first)
        {
            if (n <= 0) return n.ToString();
            return new string((char)(first + (n - 1) % 26), Math.Min(100, (n - 1) / 26 + 1));
        }

        static readonly string[] ones = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
        static readonly string[] tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };
        static readonly string[] ordinals = { "zeroth", "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth", "ninth", "tenth", "eleventh", "twelfth" };

        static string Words(int n)
        {
            if (n < 0) return "minus " + Words(-n);
            if (n < 20) return ones[n];
            if (n < 100) return tens[n / 10] + (n % 10 > 0 ? "-" + ones[n % 10] : "");
            if (n < 1000) return ones[n / 100] + " hundred" + (n % 100 > 0 ? " " + Words(n % 100) : "");
            if (n < 1000000) return Words(n / 1000) + " thousand" + (n % 1000 > 0 ? " " + Words(n % 1000) : "");
            return n.ToString();
        }

        static string OrdinalWords(int n)
        {
            if (n >= 0 && n <= 12) return ordinals[n];
            string w = Words(n); int cut = Math.Max(w.LastIndexOf(' '), w.LastIndexOf('-')) + 1; string last = w.Substring(cut);
            int k = Array.IndexOf(ones, last);
            if (k > 0 && k <= 12) last = ordinals[k]; else if (last.EndsWith("y", StringComparison.Ordinal)) last = last.Substring(0, last.Length - 1) + "ieth"; else last += "th";
            return w.Substring(0, cut) + last;
        }

        static string Capital(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>Counting with a list of signs, repeated when it is exhausted.</summary>
        static string From(string signs, int n) { return n < 1 ? n.ToString() : new string(signs[(n - 1) % signs.Length], Math.Min(100, (n - 1) / signs.Length + 1)); }

        static string Digits(int n, string digits)
        {
            var sb = new StringBuilder(); foreach (char c in n.ToString()) sb.Append(c >= '0' && c <= '9' ? digits[c - '0'] : c);
            return sb.ToString();
        }

        /// <summary>East Asian numbers with signs for ten, hundred, thousand and ten thousand.</summary>
        static string Counting(int n, string digits, string units, bool dropOne)
        {
            if (n <= 0 || n >= 100000000) return Digits(n, digits);
            if (n >= 10000) { string r = Counting(n / 10000, digits, units, dropOne) + units[3]; int rest = n % 10000; return rest == 0 ? r : r + (rest < 1000 && !dropOne ? digits[0].ToString() : "") + Counting(rest, digits, units, false); }
            var sb = new StringBuilder(); bool zero = false; int[] p = { 1000, 100, 10, 1 };
            for (int i = 0; i < 4; i++)
            {
                int d = n / p[i] % 10;
                if (d == 0) { zero = sb.Length > 0; continue; }
                if (zero && !dropOne) sb.Append(digits[0]);
                zero = false;
                if (!(d == 1 && i < 3 && (dropOne || i == 2 && sb.Length == 0))) sb.Append(digits[d]);
                if (i < 3) sb.Append(units[2 - i]);
            }
            return sb.ToString();
        }

        static string Hebrew(int n)
        {
            if (n < 1 || n > 999) return n.ToString();
            var sb = new StringBuilder();
            while (n >= 400) { sb.Append('\u05EA'); n -= 400; }
            if (n >= 100) { sb.Append("\u05E7\u05E8\u05E9"[n / 100 - 1]); n %= 100; }
            if (n == 15) return sb.Append("\u05D8\u05D5").ToString();
            if (n == 16) return sb.Append("\u05D8\u05D6").ToString();
            if (n >= 10) { sb.Append("\u05D9\u05DB\u05DC\u05DE\u05E0\u05E1\u05E2\u05E4\u05E6"[n / 10 - 1]); n %= 10; }
            if (n > 0) sb.Append((char)(0x05D0 + n - 1));
            return sb.ToString();
        }

        /// <summary>A number in one of the formats known to word processing files.</summary>
        public static string Format(int n, string format)
        {
            const string cn = "\u3007\u4E00\u4E8C\u4E09\u56DB\u4E94\u516D\u4E03\u516B\u4E5D";
            switch (format)
            {
                case "none": return "";
                case "bullet": return "\u2022";
                case "upperRoman": return Roman(n);
                case "lowerRoman": return Roman(n).ToLowerInvariant();
                case "upperLetter": return Letters(n, 'A');
                case "lowerLetter": return Letters(n, 'a');
                case "decimalZero": return n >= 0 && n < 10 ? "0" + n : n.ToString();
                case "ordinal": { int t = n % 100, o = n % 10; return n + (t >= 11 && t <= 13 ? "th" : o == 1 ? "st" : o == 2 ? "nd" : o == 3 ? "rd" : "th"); }
                case "cardinalText": return Capital(Words(n));
                case "ordinalText": return Capital(OrdinalWords(n));
                case "hex": return n.ToString("X");
                case "chicago": return n < 1 ? n.ToString() : new string("*\u2020\u2021\u00A7"[(n - 1) % 4], Math.Min(20, (n - 1) / 4 + 1));
                case "numberInDash": return "- " + n + " -";
                case "decimalFullWidth": case "decimalFullWidth2": return Digits(n, "\uFF10\uFF11\uFF12\uFF13\uFF14\uFF15\uFF16\uFF17\uFF18\uFF19");
                case "decimalEnclosedCircle": case "decimalEnclosedCircleChinese": return n >= 1 && n <= 20 ? ((char)(0x2460 + n - 1)).ToString() : n >= 21 && n <= 35 ? ((char)(0x3251 + n - 21)).ToString() : n >= 36 && n <= 50 ? ((char)(0x32B1 + n - 36)).ToString() : n.ToString();
                case "decimalEnclosedParen": return n >= 1 && n <= 20 ? ((char)(0x2474 + n - 1)).ToString() : "(" + n + ")";
                case "decimalEnclosedFullstop": return n >= 1 && n <= 20 ? ((char)(0x2488 + n - 1)).ToString() : n + ".";
                case "ideographEnclosedCircle": return n >= 1 && n <= 10 ? ((char)(0x3280 + n - 1)).ToString() : n.ToString();
                case "japaneseCounting": return Counting(n, cn, "\u5341\u767E\u5343\u4E07", true);
                case "chineseCounting": case "taiwaneseCounting": case "chineseCountingThousand": case "taiwaneseCountingThousand": return Counting(n, cn, "\u5341\u767E\u5343\u4E07", false);
                case "ideographDigital": case "japaneseDigitalTenThousand": case "taiwaneseDigital": return Digits(n, cn);
                case "chineseLegalSimplified": return Counting(n, "\u96F6\u58F9\u8D30\u53C1\u8086\u4F0D\u9646\u67D2\u634C\u7396", "\u62FE\u4F70\u4EDF\u4E07", false);
                case "ideographLegalTraditional": return Counting(n, "\u96F6\u58F9\u8CB3\u53C3\u8086\u4F0D\u9678\u67D2\u634C\u7396", "\u62FE\u4F70\u4EDF\u842C", false);
                case "japaneseLegal": return Counting(n, "\u96F6\u58F1\u5F10\u53C2\u56DB\u4F0D\u516D\u4E03\u516B\u4E5D", "\u62FE\u767E\u9621\u842C", false);
                case "ideographTraditional": return From("\u7532\u4E59\u4E19\u4E01\u620A\u5DF1\u5E9A\u8F9B\u58EC\u7678", n);
                case "ideographZodiac": return From("\u5B50\u4E11\u5BC5\u536F\u8FB0\u5DF3\u5348\u672A\u7533\u9149\u620C\u4EA5", n);
                case "aiueo": case "aiueoFullWidth": return From("\u30A2\u30A4\u30A6\u30A8\u30AA\u30AB\u30AD\u30AF\u30B1\u30B3\u30B5\u30B7\u30B9\u30BB\u30BD\u30BF\u30C1\u30C4\u30C6\u30C8\u30CA\u30CB\u30CC\u30CD\u30CE\u30CF\u30D2\u30D5\u30D8\u30DB\u30DE\u30DF\u30E0\u30E1\u30E2\u30E4\u30E6\u30E8\u30E9\u30EA\u30EB\u30EC\u30ED\u30EF\u30F2\u30F3", n);
                case "iroha": case "irohaFullWidth": return From("\u30A4\u30ED\u30CF\u30CB\u30DB\u30D8\u30C8\u30C1\u30EA\u30CC\u30EB\u30F2\u30EF\u30AB\u30E8\u30BF\u30EC\u30BD\u30C4\u30CD\u30CA\u30E9\u30E0\u30A6\u30F0\u30CE\u30AA\u30AF\u30E4\u30DE\u30B1\u30D5\u30B3\u30A8\u30C6\u30A2\u30B5\u30AD\u30E6\u30E1\u30DF\u30B7\u30F1\u30D2\u30E2\u30BB\u30B9\u30F3", n);
                case "ganada": return From("\uAC00\uB098\uB2E4\uB77C\uB9C8\uBC14\uC0AC\uC544\uC790\uCC28\uCE74\uD0C0\uD30C\uD558", n);
                case "chosung": return From("\u3131\u3134\u3137\u3139\u3141\u3142\u3145\u3147\u3148\u314A\u314B\u314C\u314D\u314E", n);
                case "koreanDigital": return Digits(n, "\uC601\uC77C\uC774\uC0BC\uC0AC\uC624\uC721\uCE60\uD314\uAD6C");
                case "koreanCounting": return Counting(n, "\uC601\uC77C\uC774\uC0BC\uC0AC\uC624\uC721\uCE60\uD314\uAD6C", "\uC2ED\uBC31\uCC9C\uB9CC", true);
                case "russianLower": return From("\u0430\u0431\u0432\u0433\u0434\u0435\u0436\u0437\u0438\u043A\u043B\u043C\u043D\u043E\u043F\u0440\u0441\u0442\u0443\u0444\u0445\u0446\u0447\u0448\u0449\u044B\u044D\u044E\u044F", n);
                case "russianUpper": return From("\u0410\u0411\u0412\u0413\u0414\u0415\u0416\u0417\u0418\u041A\u041B\u041C\u041D\u041E\u041F\u0420\u0421\u0422\u0423\u0424\u0425\u0426\u0427\u0428\u0429\u042B\u042D\u042E\u042F", n);
                case "hebrew1": return Hebrew(n);
                case "hebrew2": return From("\u05D0\u05D1\u05D2\u05D3\u05D4\u05D5\u05D6\u05D7\u05D8\u05D9\u05DB\u05DC\u05DE\u05E0\u05E1\u05E2\u05E4\u05E6\u05E7\u05E8\u05E9\u05EA", n);
                case "arabicAlpha": return From("\u0623\u0628\u062A\u062B\u062C\u062D\u062E\u062F\u0630\u0631\u0632\u0633\u0634\u0635\u0636\u0637\u0638\u0639\u063A\u0641\u0642\u0643\u0644\u0645\u0646\u0647\u0648\u064A", n);
                case "arabicAbjad": return From("\u0623\u0628\u062C\u062F\u0647\u0648\u0632\u062D\u0637\u064A\u0643\u0644\u0645\u0646\u0633\u0639\u0641\u0635\u0642\u0631\u0634\u062A\u062B\u062E\u0630\u0636\u0638\u063A", n);
                case "thaiNumbers": return Digits(n, "\u0E50\u0E51\u0E52\u0E53\u0E54\u0E55\u0E56\u0E57\u0E58\u0E59");
                case "thaiLetters": return From("\u0E01\u0E02\u0E04\u0E07\u0E08\u0E09\u0E0A\u0E0B\u0E0C\u0E0D\u0E0E\u0E0F\u0E10\u0E11\u0E12\u0E13\u0E14\u0E15\u0E16\u0E17\u0E18\u0E19\u0E1A\u0E1B\u0E1C\u0E1D\u0E1E\u0E1F\u0E20\u0E21\u0E22\u0E23\u0E25\u0E27\u0E28\u0E29\u0E2A\u0E2B\u0E2C\u0E2D\u0E2E", n);
                case "hindiNumbers": return Digits(n, "\u0966\u0967\u0968\u0969\u096A\u096B\u096C\u096D\u096E\u096F");
            }
            return n.ToString();
        }
    }
}
