using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace TriView
{
    /// <summary>
    /// East Asian fonts have other glyphs for brackets, commas and dashes in vertical lines. They are
    /// listed in the font's GSUB table under the feature "vert".
    /// </summary>
    static class VerticalForms
    {
        static readonly ConditionalWeakTable<SfntFont, Dictionary<int, int>> known = new ConditionalWeakTable<SfntFont, Dictionary<int, int>>();

        public static int Of(SfntFont f, int glyph)
        {
            if (f == null) return glyph; int r; return known.GetValue(f, Read).TryGetValue(glyph, out r) ? r : glyph;
        }

        static Dictionary<int, int> Read(SfntFont f)
        {
            var r = new Dictionary<int, int>(); byte[] d = f.Raw("GSUB"); if (d == null || d.Length < 10) return r;
            try
            {
                int features = U16(d, 6), lookups = U16(d, 8), n = U16(d, features); var use = new SortedSet<int>();
                foreach (string tag in new[] { "vert", "vrt2" })
                {
                    for (int i = 0; i < n; i++)
                    {
                        int p = features + 2 + i * 6; bool same = true; for (int k = 0; k < 4; k++) if (d[p + k] != tag[k]) same = false; if (!same) continue;
                        int q = features + U16(d, p + 4), count = U16(d, q + 2); for (int k = 0; k < count; k++) use.Add(U16(d, q + 4 + 2 * k));
                    }
                    if (use.Count > 0) break;
                }
                int all = U16(d, lookups);
                foreach (int i in use)
                {
                    if (i >= all) continue; int p = lookups + U16(d, lookups + 2 + 2 * i), type = U16(d, p), subs = U16(d, p + 4);
                    for (int k = 0; k < subs; k++)
                    {
                        int s = p + U16(d, p + 6 + 2 * k), t = type; if (t == 7) { t = U16(d, s + 2); s += (U16(d, s + 4) << 16) | U16(d, s + 6); } if (t != 1) continue; int format = U16(d, s); List<int> cover = Coverage(d, s + U16(d, s + 2));
                        for (int c = 0; c < cover.Count; c++) { if (r.ContainsKey(cover[c])) continue; if (format == 1) r[cover[c]] = (cover[c] + U16(d, s + 4)) & 0xFFFF; else if (format == 2 && c < U16(d, s + 4)) r[cover[c]] = U16(d, s + 6 + 2 * c); }
                    }
                }
            }
            catch (IndexOutOfRangeException x) { Fault.Note(x); }
            return r;
        }

        static int U16(byte[] d, int p) { return d[p] << 8 | d[p + 1]; }

        static List<int> Coverage(byte[] d, int p)
        {
            var r = new List<int>(); int format = U16(d, p), n = U16(d, p + 2);
            if (format == 1) for (int i = 0; i < n; i++) r.Add(U16(d, p + 4 + 2 * i)); else if (format == 2) for (int i = 0; i < n; i++) { int a = U16(d, p + 4 + 6 * i), b = U16(d, p + 6 + 6 * i); for (int g = a; g <= b; g++) r.Add(g); }
            return r;
        }
    }
}
