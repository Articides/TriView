using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace TriView
{
    /// <summary>Glyph names, single byte encodings and their Unicode values.</summary>
    static partial class Encodings
    {
        static Dictionary<string, string> glyphList;
        static readonly object gate = new object();

        static Dictionary<string, string> GlyphList
        {
            get
            {
                lock (gate)
                {
                    if (glyphList != null) return glyphList;
                    var d = new Dictionary<string, string>(4500);
                    using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("glyphlist.txt"))
                    using (var r = new StreamReader(s))
                    {
                        string line;
                        while ((line = r.ReadLine()) != null)
                        {
                            int eq = line.IndexOf('=');
                            if (eq <= 0 || line[0] == '#') continue;
                            string u = "";
                            foreach (string h in line.Substring(eq + 1).Split(' ')) u += char.ConvertFromUtf32(int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            d[line.Substring(0, eq)] = u;
                        }
                    }
                    for (int c = 33; c < 256; c++) if (ZapfDingbats[c] != null && ZapfUnicode[c] != 0) d[ZapfDingbats[c]] = char.ConvertFromUtf32(ZapfUnicode[c]);
                    return glyphList = d;
                }
            }
        }

        static bool Hex(string s, int at, int n, out int v)
        {
            v = 0;
            if (at + n > s.Length) return false;
            for (int i = 0; i < n; i++)
            {
                char c = s[at + i];
                int k = c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
                if (k < 0) return false;
                v = v * 16 + k;
            }
            return true;
        }

        /// <summary>Unicode text for a glyph name following the Adobe Glyph List rules, or null.</summary>
        public static string NameToUnicode(string name)
        {
            if (string.IsNullOrEmpty(name) || name == ".notdef") return null;
            string u;
            if (name == "Omega") return "\u03A9";
            if (name == "Delta") return "\u0394";
            if (GlyphList.TryGetValue(name, out u)) return u.Length == 1 && u[0] >= 0xE000 && u[0] <= 0xF8FF ? Regular(name) ?? u : u;
            int dot = name.IndexOf('.');
            if (dot > 0) return NameToUnicode(name.Substring(0, dot));
            if (name.IndexOf('_') > 0)
            {
                string r = "";
                foreach (string part in name.Split('_')) r += NameToUnicode(part);
                return r.Length > 0 ? r : null;
            }
            int v;
            if (name.StartsWith("uni", StringComparison.Ordinal) && name.Length >= 7)
            {
                string r = "";
                for (int i = 3; i + 4 <= name.Length && Hex(name, i, 4, out v); i += 4) if (v < 0xD800 || v > 0xDFFF) r += (char)v;
                if (r.Length > 0) return r;
            }
            if (name[0] == 'u' && name.Length >= 5 && name.Length <= 7 && Hex(name, 1, name.Length - 1, out v) && v <= 0x10FFFF && (v < 0xD800 || v > 0xDFFF))
                return char.ConvertFromUtf32(v);
            return null;
        }

        /// <summary>Adobe's private use characters expressed with ordinary ones.</summary>
        static string Regular(string name)
        {
            if (name.StartsWith("registers", StringComparison.Ordinal)) return "\u00AE";
            foreach (string tail in new[] { "small", "oldstyle", "serif", "sans" })
                if (name.Length > tail.Length && name.EndsWith(tail, StringComparison.Ordinal)) return NameToUnicode(name.Substring(0, name.Length - tail.Length));
            int i = Array.IndexOf(Pieces, name);
            return i >= 0 ? ((char)(0x239B + i)).ToString() : name == "arrowhorizex" ? "\u23AF" : name == "arrowvertex" ? "\u23D0" : name == "radicalex" ? "\u203E" : null;
        }

        static readonly string[] Pieces =
        {
            "parenlefttp", "parenleftex", "parenleftbt", "parenrighttp", "parenrightex", "parenrightbt", "bracketlefttp", "bracketleftex", "bracketleftbt",
            "bracketrighttp", "bracketrightex", "bracketrightbt", "bracelefttp", "braceleftmid", "braceleftbt", "braceex", "bracerighttp", "bracerightmid", "bracerightbt", "integralex"
        };

        /// <summary>First code point for a glyph name, or 0.</summary>
        public static int NameToCodePoint(string name)
        {
            string s = NameToUnicode(name);
            return string.IsNullOrEmpty(s) ? 0 : char.ConvertToUtf32(s, 0);
        }

        static Dictionary<string, int> macCodes;

        /// <summary>Mac OS Roman code for a glyph name, or -1.</summary>
        public static int MacCode(string name)
        {
            lock (gate)
            {
                if (macCodes == null)
                {
                    macCodes = new Dictionary<string, int>();
                    for (int i = 255; i >= 32; i--) if (MacRoman[i] != null) macCodes[MacRoman[i]] = i;
                }
                int c;
                return macCodes.TryGetValue(name, out c) ? c : -1;
            }
        }
    }
}
