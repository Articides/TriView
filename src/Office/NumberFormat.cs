using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TriView
{
    /// <summary>Shows numbers and dates by the format codes that spreadsheets use, such as #,##0.00 or mmm-yy.</summary>
    static class NumberFormat
    {
        struct Section { public string Text; public string Op; public double Limit; }

        public static string Format(string code, double v, bool from1904)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return ""; if (string.IsNullOrEmpty(code) || code.Equals("General", StringComparison.OrdinalIgnoreCase)) return General(v);
            List<Section> all = Split(code); bool minus = false; Section s;
            if (all.Exists(q => q.Op != null))
            {
                int i = all.FindIndex(q => q.Op != null && Holds(q, v)); if (i < 0) i = all.FindIndex(q => q.Op == null); if (i < 0) return General(v); s = all[i]; if (v < 0) { minus = true; if (s.Op != null && s.Op[0] == '<' && s.Limit <= 0 && i > 0) minus = false; v = -v; }
            }
            else
            {
                int i = v > 0 || all.Count == 1 ? 0 : v < 0 ? 1 : all.Count > 2 ? 2 : 0; s = all[i]; if (v < 0) { v = -v; minus = i == 0; }
            }
            if (s.Text.Trim().Length == 0 && s.Text.Length == 0) return ""; if (IsDate(s.Text)) return Date(s.Text, minus ? -v : v, from1904); string r = Number(s.Text, v); return minus && HasDigit(r) ? "-" + r : r;
        }

        static bool HasDigit(string s) { foreach (char c in s) if (c >= '1' && c <= '9') return true; return false; }

        static bool Holds(Section s, double v) { switch (s.Op) { case "<": return v < s.Limit; case "<=": return v <= s.Limit; case ">": return v > s.Limit; case ">=": return v >= s.Limit; case "=": return v == s.Limit; case "<>": return v != s.Limit; } return true; }

        /// <summary>The plain look of a number: as many digits as needed, at most eleven.</summary>
        public static string General(double v)
        {
            double a = Math.Abs(v); CultureInfo ci = CultureInfo.CurrentCulture; if (a == 0) return "0"; if (a >= 1e11 || a < 1e-9) return v.ToString("0.#####E+00", ci);
            int whole = a >= 1 ? (int)Math.Floor(Math.Log10(a)) + 1 : 1; return v.ToString("0." + new string('#', Math.Max(0, Math.Min(9, 10 - whole))), ci);
        }

        static List<Section> Split(string code)
        {
            var r = new List<Section>(); var sb = new StringBuilder(); bool quoted = false; string op = null; double limit = 0;
            for (int i = 0; i <= code.Length; i++)
            {
                if (i == code.Length || code[i] == ';' && !quoted) { r.Add(new Section { Text = sb.ToString(), Op = op, Limit = limit }); sb.Clear(); op = null; continue; }
                char c = code[i]; if (c == '\\' && i + 1 < code.Length) { sb.Append(c).Append(code[++i]); continue; } if (c == '"') quoted = !quoted;
                if (c == '[' && !quoted)
                {
                    int e = code.IndexOf(']', i); if (e < 0) { sb.Append(c); continue; } string b = code.Substring(i + 1, e - i - 1); i = e;
                    if (b.Length > 0 && "<>=".IndexOf(b[0]) >= 0) { int k = b.Length > 1 && (b[1] == '=' || b[1] == '>') ? 2 : 1; op = b.Substring(0, k); Num.TryParse(b.Substring(k), out limit); }
                    else if (b.StartsWith("$", StringComparison.Ordinal)) { int d = b.IndexOf('-'); string sign = d < 0 ? b.Substring(1) : b.Substring(1, d - 1); foreach (char q in sign) sb.Append('\\').Append(q); }
                    else if (b.Length > 0 && "hHmMsS".IndexOf(b[0]) >= 0 && b.Trim('h', 'H', 'm', 'M', 's', 'S').Length == 0) sb.Append('[').Append(b).Append(']');
                    continue;      // colours are left to the document's own format
                }
                sb.Append(c);
            }
            return r;
        }

        static bool IsDate(string s)
        {
            bool quoted = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i]; if (c == '\\' || c == '_' || c == '*') { i++; continue; } if (c == '"') { quoted = !quoted; continue; } if (quoted) continue; if (c == 'G' && string.CompareOrdinal(s, i, "General", 0, 7) == 0) { i += 6; continue; }
                if ("yYmMdDhHsS".IndexOf(c) >= 0) return true; if (c == '0' || c == '#' || c == '?') return false;
            }
            return false;
        }

        // ------------------------------------------------------------------ numbers

        static string Number(string f, double v)
        {
            // First look at the whole format, then fill in the digits.
            int whole = 0, places = 0, exponent = 0; bool point = false, group = false, digits = false, science = false, fraction = false, quoted = false, plus = false; int pending = 0, scale = 0, percent = 0;
            for (int i = 0; i < f.Length; i++)
            {
                char c = f[i]; if (c == '\\' || c == '_' || c == '*') { i++; continue; } if (c == '"') { quoted = !quoted; continue; } if (quoted) continue;
                if (c == '0' || c == '#' || c == '?') { if (science) exponent++; else if (point) places++; else { if (digits && pending > 0) group = true; pending = 0; whole++; } digits = true; if (!point) scale = 0; }
                else if (c == ',' && digits) { if (!point) pending++; scale++; } else if (c == '.' && !science) { point = true; } else if (c == '%') percent++; else if ((c == 'E' || c == 'e') && i + 1 < f.Length && (f[i + 1] == '+' || f[i + 1] == '-')) { science = true; plus = f[i + 1] == '+'; i++; } else if (c == '/' && digits) fraction = true;
            }
            if (!digits) { var lit = new StringBuilder(); Literal(f, 0, f.Length, lit, v); return lit.ToString(); }
            if (fraction) return Fraction(f, v); v *= Math.Pow(100, percent); v /= Math.Pow(1000, scale); int exp = 0;
            if (science && v != 0) { exp = (int)Math.Floor(Math.Log10(Math.Abs(v))); int step = Math.Max(1, whole); if (step > 1) exp = (int)Math.Floor(exp / (double)step) * step; v /= Math.Pow(10, exp); if (Math.Round(v, Math.Min(15, places)) >= Math.Pow(10, step)) { v /= Math.Pow(10, step); exp += step; } }
            string digitsOf = Round(v, places), left = digitsOf, right = ""; int dot = digitsOf.IndexOf('.'); if (dot >= 0) { left = digitsOf.Substring(0, dot); right = digitsOf.Substring(dot + 1); } if (left == "0") left = ""; NumberFormatInfo ni = CultureInfo.CurrentCulture.NumberFormat;
            var sb = new StringBuilder(); int at = 0, seen = 0, frac = 0; quoted = false; bool inFraction = false, exponentPart = false; int total = Math.Max(left.Length, 0), extra = Math.Max(0, total - whole);
            for (int i = 0; i < f.Length; i++)
            {
                char c = f[i]; if (c == '\\') { if (++i < f.Length) sb.Append(f[i]); continue; } if (c == '_') { i++; sb.Append(' '); continue; } if (c == '*') { i++; continue; } if (c == '"') { quoted = !quoted; continue; } if (quoted) { sb.Append(c); continue; }
                if (c == '0' || c == '#' || c == '?')
                {
                    if (exponentPart) { int n = 0; while (i < f.Length && (f[i] == '0' || f[i] == '#' || f[i] == '?')) { n++; i++; } i--; sb.Append(Math.Abs(exp).ToString(new string('0', Math.Max(1, n)), CultureInfo.InvariantCulture)); exponentPart = false; continue; }
                    if (!inFraction)
                    {
                        // The first place takes all digits for which there is no place of their own.
                        int take = seen == 0 ? extra + 1 : 1; seen++;
                        for (int k = 0; k < take; k++) { int places0 = whole - seen + (take - 1 - k), index = left.Length - 1 - places0; char d = index >= 0 ? left[index] : c == '0' ? '0' : c == '?' ? ' ' : '\0'; if (d == '\0') continue; sb.Append(d); at++; if (group && places0 > 0 && places0 % 3 == 0 && d != ' ') sb.Append(ni.NumberGroupSeparator); }
                    }
                    else { bool rest = false; for (int k = frac; k < right.Length; k++) if (right[k] != '0') rest = true; char d = frac < right.Length ? right[frac] : '0'; if (rest || c == '0') sb.Append(d); else if (c == '?') sb.Append(' '); frac++; }
                }
                else if (c == '.' && !inFraction && !exponentPart) { inFraction = true; if (places > 0) { bool any = f.IndexOf('0', i) > 0; foreach (char d in right) if (d != '0') any = true; if (any) sb.Append(ni.NumberDecimalSeparator); else if (i + 1 >= f.Length || "#?0".IndexOf(f[i + 1]) < 0) sb.Append(ni.NumberDecimalSeparator); } }
                else if (c == ',') { if (seen == 0 && !inFraction) sb.Append(','); } else if ((c == 'E' || c == 'e') && i + 1 < f.Length && (f[i + 1] == '+' || f[i + 1] == '-')) { sb.Append('E'); if (exp < 0) sb.Append('-'); else if (plus) sb.Append('+'); i++; exponentPart = true; inFraction = false; }
                else if (c == '@') sb.Append(General(v)); else sb.Append(c);
            }
            return sb.ToString();
        }

        static void Literal(string f, int from, int to, StringBuilder sb, double v)
        {
            bool quoted = false;
            for (int i = from; i < to; i++)
            {
                char c = f[i]; if (quoted) { if (c == '"') quoted = false; else sb.Append(c); continue; } if (c == '\\') { if (++i < to) sb.Append(f[i]); continue; } if (c == '_') { i++; sb.Append(' '); continue; } if (c == '*') { i++; continue; } if (c == '"') { quoted = true; continue; }
                if (c == 'G' && string.CompareOrdinal(f, i, "General", 0, 7) == 0) { sb.Append(General(v)); i += 6; continue; } if (c == '@') { sb.Append(General(v)); continue; } sb.Append(c);
            }
        }

        static string Round(double v, int places)
        {
            places = Math.Min(places, 28); if (v < 1e15 && places <= 15) return Math.Round((decimal)v, places, MidpointRounding.AwayFromZero).ToString("F" + places, CultureInfo.InvariantCulture); return v.ToString("F" + Math.Min(places, 15), CultureInfo.InvariantCulture);
        }

        static string Fraction(string f, double v)
        {
            int slash = f.IndexOf('/'), a = slash, b = slash + 1; while (a > 0 && "0#?".IndexOf(f[a - 1]) >= 0) a--; int fixedTo = 0; while (b < f.Length && ("0#?".IndexOf(f[b]) >= 0 || char.IsDigit(f[b]))) { if (char.IsDigit(f[b]) && f[b] != '0' || fixedTo > 0) fixedTo = fixedTo * 10 + (f[b] - '0'); b++; }
            bool mixed = false; for (int i = 0; i < a; i++) if ("0#?".IndexOf(f[i]) >= 0) mixed = true; double whole = mixed ? Math.Floor(v) : 0, rest = v - whole; int limit = fixedTo > 0 ? fixedTo : (int)Math.Pow(10, Math.Min(3, b - slash - 1)) - 1, best = 1; double error = double.MaxValue;
            for (int d = fixedTo > 0 ? fixedTo : 1; d <= limit; d++) { double e = Math.Abs(rest - Math.Round(rest * d) / d); if (e < error - 1e-9) { error = e; best = d; } } double n = Math.Round(rest * best); if (mixed && n == best) { whole++; n = 0; }
            string r = mixed && (whole > 0 || n == 0) ? whole.ToString("0", CultureInfo.InvariantCulture) : ""; if (n > 0 || !mixed) r += (r.Length > 0 ? " " : "") + n.ToString("0", CultureInfo.InvariantCulture) + "/" + best; return r;
        }

        // ------------------------------------------------------------------ dates

        public static DateTime ToDate(double v, bool from1904)
        {
            if (from1904) v += 1462; if (v < 61 && !from1904) v += 1;      // the spreadsheet's calendar has a 29 February 1900
            try { return DateTime.FromOADate(Math.Max(-600000, Math.Min(2958465.9999, v))); } catch (ArgumentException) { return new DateTime(1900, 1, 1); }
        }

        static string Date(string f, double v, bool from1904)
        {
            // Rounded to seconds first, otherwise 12:00 could appear as 11:59.
            bool tenths = f.IndexOf(".0", StringComparison.Ordinal) >= 0; double shown = tenths ? v : Math.Round(v * 86400) / 86400; DateTime t = ToDate(shown, from1904); if (!tenths) t = new DateTime((t.Ticks + 5000000) / 10000000 * 10000000); bool half = f.IndexOf("AM/PM", StringComparison.OrdinalIgnoreCase) >= 0 || f.IndexOf("A/P", StringComparison.OrdinalIgnoreCase) >= 0;
            var sb = new StringBuilder(); DateTimeFormatInfo names = CultureInfo.GetCultureInfo("en-US").DateTimeFormat; char last = ' ';
            for (int i = 0; i < f.Length; i++)
            {
                char c = f[i], l = char.ToLowerInvariant(c); if (c == '\\') { if (++i < f.Length) sb.Append(f[i]); continue; } if (c == '_') { i++; sb.Append(' '); continue; } if (c == '*') { i++; continue; } if (c == '"') { int e = f.IndexOf('"', i + 1); if (e < 0) e = f.Length; sb.Append(f, i + 1, e - i - 1); i = e; continue; }
                if (c == '[') { int e = f.IndexOf(']', i); if (e < 0) break; char u = char.ToLowerInvariant(f[i + 1]); double n = u == 'h' ? v * 24 : u == 'm' ? v * 1440 : v * 86400; sb.Append(Math.Floor(n + 1e-6).ToString(new string('0', e - i - 1), CultureInfo.InvariantCulture)); last = u; i = e; continue; }
                if (string.Compare(f, i, "AM/PM", 0, 5, StringComparison.OrdinalIgnoreCase) == 0) { sb.Append(t.Hour < 12 ? "AM" : "PM"); i += 4; continue; } if (string.Compare(f, i, "A/P", 0, 3, StringComparison.OrdinalIgnoreCase) == 0) { sb.Append(t.Hour < 12 ? "A" : "P"); i += 2; continue; }
                if ("ymdhs".IndexOf(l) < 0) { if (c == '.' && i + 1 < f.Length && f[i + 1] == '0') { int z = 0; while (i + 1 < f.Length && f[i + 1] == '0') { z++; i++; } sb.Append('.').Append((t.Millisecond / 1000.0).ToString("0." + new string('0', Math.Min(3, z)), CultureInfo.InvariantCulture).Substring(2)); continue; } sb.Append(c); continue; }
                int len = 1; while (i + 1 < f.Length && char.ToLowerInvariant(f[i + 1]) == l) { len++; i++; }
                switch (l)
                {
                    case 'y': sb.Append(len <= 2 ? (t.Year % 100).ToString("00") : t.Year.ToString("0000")); break;
                    case 'd': sb.Append(len == 1 ? t.Day.ToString() : len == 2 ? t.Day.ToString("00") : len == 3 ? names.GetAbbreviatedDayName(t.DayOfWeek) : names.GetDayName(t.DayOfWeek)); break;
                    case 'h': { int h = half ? (t.Hour + 11) % 12 + 1 : t.Hour; sb.Append(len == 1 ? h.ToString() : h.ToString("00")); break; }
                    case 's': sb.Append(len == 1 ? t.Second.ToString() : t.Second.ToString("00")); break;
                    case 'm':
                        {
                            // After hours and before seconds these are minutes.
                            int k = i + 1; while (k < f.Length && !char.IsLetter(f[k]) && f[k] != '[') k++; bool minutes = len <= 2 && (last == 'h' || k < f.Length && char.ToLowerInvariant(f[k]) == 's');
                            if (minutes) sb.Append(len == 1 ? t.Minute.ToString() : t.Minute.ToString("00")); else sb.Append(len == 1 ? t.Month.ToString() : len == 2 ? t.Month.ToString("00") : len == 3 ? names.GetAbbreviatedMonthName(t.Month) : len == 5 ? names.GetMonthName(t.Month).Substring(0, 1) : names.GetMonthName(t.Month)); break;
                        }
                }
                last = l;
            }
            return sb.ToString();
        }
    }
}
