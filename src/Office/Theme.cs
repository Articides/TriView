using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace TriView
{
    /// <summary>Colours, fonts and formatting presets shared by a whole document.</summary>
    sealed class Theme
    {
        public readonly Dictionary<string, Color> Colors = new Dictionary<string, Color>();
        public string MajorLatin = "Calibri Light", MinorLatin = "Calibri", MajorEastAsia = "", MinorEastAsia = "", MajorComplex = "", MinorComplex = "";
        readonly Dictionary<string, string> majorScripts = new Dictionary<string, string>(), minorScripts = new Dictionary<string, string>();
        public List<El> Fills = new List<El>(), Lines = new List<El>(), Effects = new List<El>(), Backgrounds = new List<El>();
        public string Part;
        public El ObjectDefaults;

        public Theme()
        {
            // The colours of Office 2013 to 2022, used when a file has no theme of its own.
            string[] d = { "dk1", "000000", "lt1", "FFFFFF", "dk2", "44546A", "lt2", "E7E6E6", "accent1", "4472C4", "accent2", "ED7D31", "accent3", "A5A5A5", "accent4", "FFC000", "accent5", "5B9BD5", "accent6", "70AD47", "hlink", "0563C1", "folHlink", "954F72" };
            for (int i = 0; i < d.Length; i += 2) Colors[d[i]] = Paints.Hex(d[i + 1], System.Windows.Media.Colors.Black);
        }

        public static Theme Load(Package pkg, string part)
        {
            var t = new Theme { Part = part }; El root = pkg.Xml(part), e = root == null ? null : root.K("a:themeElements");
            if (e == null) { if (root != null) t.Read(root); return t; }
            t.ObjectDefaults = root.K("a:objectDefaults"); t.Read(e); return t;
        }

        /// <summary>This theme with those parts replaced that another part of the file brings along.</summary>
        public Theme With(Package pkg, string part)
        {
            El e = pkg.Xml(part); if (e == null) return this; if (e.K("a:themeElements") != null) e = e.K("a:themeElements"); var t = new Theme { Part = e.K("a:fmtScheme") != null ? part : Part, MajorLatin = MajorLatin, MinorLatin = MinorLatin, MajorEastAsia = MajorEastAsia, MinorEastAsia = MinorEastAsia, MajorComplex = MajorComplex, MinorComplex = MinorComplex, Fills = Fills, Lines = Lines, Effects = Effects, Backgrounds = Backgrounds, ObjectDefaults = ObjectDefaults };
            foreach (var k in Colors) t.Colors[k.Key] = k.Value; foreach (var k in majorScripts) t.majorScripts[k.Key] = k.Value; foreach (var k in minorScripts) t.minorScripts[k.Key] = k.Value; t.Read(e); return t;
        }

        void Read(El e)
        {
            Theme t = this;
            El c = e.K("a:clrScheme");
            if (c != null) foreach (El k in c.Kids) if (k.Kids.Count > 0 && k.Name.StartsWith("a:", StringComparison.Ordinal)) t.Colors[k.Name.Substring(2)] = OfficeColor.Resolve(k.Kids[0], null);
            El f = e.K("a:fontScheme");
            if (f != null)
            {
                ReadFonts(f.K("a:majorFont"), ref t.MajorLatin, ref t.MajorEastAsia, ref t.MajorComplex, t.majorScripts);
                ReadFonts(f.K("a:minorFont"), ref t.MinorLatin, ref t.MinorEastAsia, ref t.MinorComplex, t.minorScripts);
            }
            El s = e.K("a:fmtScheme");
            if (s != null)
            {
                if (s.K("a:fillStyleLst") != null) t.Fills = s.K("a:fillStyleLst").Kids;
                if (s.K("a:lnStyleLst") != null) t.Lines = s.K("a:lnStyleLst").Kids;
                if (s.K("a:effectStyleLst") != null) t.Effects = s.K("a:effectStyleLst").Kids;
                if (s.K("a:bgFillStyleLst") != null) t.Backgrounds = s.K("a:bgFillStyleLst").Kids;
            }
        }

        static void ReadFonts(El f, ref string latin, ref string ea, ref string cs, Dictionary<string, string> scripts)
        {
            if (f == null) return;
            El k = f.K("a:latin"); if (k != null && !string.IsNullOrEmpty(k.A("typeface"))) latin = k.A("typeface");
            k = f.K("a:ea"); if (k != null) ea = k.A("typeface", "");
            k = f.K("a:cs"); if (k != null) cs = k.A("typeface", "");
            foreach (El x in f.Ks("a:font")) if (x.A("script") != null) scripts[x.A("script")] = x.A("typeface", "");
        }

        /// <summary>Font of the theme for a language's script when the theme names no general one.</summary>
        public string EastAsia(bool major, string lang)
        {
            string f = major ? MajorEastAsia : MinorEastAsia;
            if (f.Length > 0) return f;
            string script = lang == null ? null : lang.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? "Jpan" : lang.StartsWith("ko", StringComparison.OrdinalIgnoreCase) ? "Hang"
                : lang.StartsWith("zh-TW", StringComparison.OrdinalIgnoreCase) || lang.StartsWith("zh-HK", StringComparison.OrdinalIgnoreCase) || lang.StartsWith("zh-Hant", StringComparison.OrdinalIgnoreCase) ? "Hant" : lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "Hans" : null;
            return script != null && (major ? majorScripts : minorScripts).TryGetValue(script, out f) ? f : "";
        }

        public string Complex(bool major, string lang)
        {
            string f = major ? MajorComplex : MinorComplex;
            if (f.Length > 0) return f;
            string script = lang == null || lang.StartsWith("ar", StringComparison.OrdinalIgnoreCase) || lang.StartsWith("fa", StringComparison.OrdinalIgnoreCase) ? "Arab" : lang.StartsWith("he", StringComparison.OrdinalIgnoreCase) ? "Hebr" : lang.StartsWith("th", StringComparison.OrdinalIgnoreCase) ? "Thai" : lang.StartsWith("hi", StringComparison.OrdinalIgnoreCase) ? "Deva" : "Arab";
            return (major ? majorScripts : minorScripts).TryGetValue(script, out f) && f.Length > 0 ? f : major ? "Times New Roman" : "Arial";
        }

        /// <summary>Resolves names such as "+mn-lt" to the theme's fonts.</summary>
        public string Font(string name, string lang)
        {
            if (string.IsNullOrEmpty(name) || name[0] != '+') return name;
            bool major = name.StartsWith("+mj", StringComparison.Ordinal);
            if (name.EndsWith("-ea", StringComparison.Ordinal)) return EastAsia(major, lang);
            if (name.EndsWith("-cs", StringComparison.Ordinal)) return Complex(major, lang);
            return major ? MajorLatin : MinorLatin;
        }
    }

    /// <summary>What names of theme colours mean at a certain place.</summary>
    sealed class ColorContext
    {
        public Theme Theme; public Dictionary<string, string> Map; public Color? Placeholder;

        public ColorContext(Theme t, El map)
        {
            Theme = t; Map = new Dictionary<string, string> { { "bg1", "lt1" }, { "tx1", "dk1" }, { "bg2", "lt2" }, { "tx2", "dk2" } };
            if (map != null) foreach (string n in new[] { "bg1", "tx1", "bg2", "tx2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink" }) if (map.A(n) != null) Map[n] = map.A(n);
        }

        public ColorContext With(Color placeholder) { var c = (ColorContext)MemberwiseClone(); c.Placeholder = placeholder; return c; }

        public Color Scheme(string name)
        {
            if (name == "phClr") return Placeholder ?? Colors.Black;
            string to; Color c;
            if (Map.TryGetValue(name, out to)) name = to;
            return Theme.Colors.TryGetValue(name, out c) ? c : Colors.Black;
        }
    }

    /// <summary>Colours as written in Office drawings, including their modifiers.</summary>
    static class OfficeColor
    {
        public static bool IsColor(El e)
        {
            switch (e.Name) { case "a:srgbClr": case "a:schemeClr": case "a:sysClr": case "a:prstClr": case "a:scrgbClr": case "a:hslClr": return true; }
            return false;
        }

        /// <summary>Colour element inside another one, for example in a:solidFill.</summary>
        public static El Child(El e)
        {
            if (e != null) foreach (El k in e.Kids) if (IsColor(k)) return k;
            return null;
        }

        public static Color Of(El parent, ColorContext ctx, Color fallback) { El c = Child(parent); return c == null ? fallback : Resolve(c, ctx); }

        static double Pct(string s, double fallback)
        {
            if (s == null) return fallback;
            if (s.EndsWith("%", StringComparison.Ordinal)) return Num.Parse(s.Substring(0, s.Length - 1), fallback * 100) / 100;
            return Num.Parse(s, fallback * 100000) / 100000;
        }

        static double Clamp(double v) { return v < 0 ? 0 : v > 1 ? 1 : v; }
        public static double ToLinear(double c) { return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        public static double FromLinear(double c) { c = Clamp(c); return c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055; }

        public static Color Resolve(El e, ColorContext ctx)
        {
            double r = 0, g = 0, b = 0, a = 1; Color c = Colors.Black; string v = e.A("val");
            switch (e.Name)
            {
                case "a:srgbClr": c = Paints.Hex(v, Colors.Black); break;
                case "a:schemeClr": if (ctx != null && v != null) c = ctx.Scheme(v); break;
                case "a:sysClr": c = Paints.Hex(e.A("lastClr"), v == "window" ? Colors.White : v == "highlight" ? Color.FromRgb(0, 120, 215) : v == "btnFace" ? Color.FromRgb(240, 240, 240) : v == "grayText" ? Color.FromRgb(109, 109, 109) : Colors.Black); break;
                case "a:prstClr": c = Preset(v); break;
                case "a:scrgbClr": c = Color.FromRgb(B(FromLinear(Pct(e.A("r"), 0))), B(FromLinear(Pct(e.A("g"), 0))), B(FromLinear(Pct(e.A("b"), 0)))); break;
                case "a:hslClr": { FromHsl(Num.Parse(e.A("hue"), 0) / 60000 / 360, Pct(e.A("sat"), 0), Pct(e.A("lum"), 0), out r, out g, out b); c = Color.FromRgb(B(r), B(g), B(b)); break; }
            }
            if (e.Kids.Count == 0) return c;
            r = c.R / 255.0; g = c.G / 255.0; b = c.B / 255.0; a = c.A / 255.0;
            foreach (El m in e.Kids)
            {
                double p = Pct(m.A("val"), 1), h, s, l;
                switch (m.Name)
                {
                    case "a:alpha": a = Clamp(p); break;
                    case "a:alphaMod": a = Clamp(a * p); break;
                    case "a:alphaOff": a = Clamp(a + p); break;
                    case "a:lumMod": ToHsl(r, g, b, out h, out s, out l); FromHsl(h, s, Clamp(l * p), out r, out g, out b); break;
                    case "a:lumOff": ToHsl(r, g, b, out h, out s, out l); FromHsl(h, s, Clamp(l + p), out r, out g, out b); break;
                    case "a:lum": ToHsl(r, g, b, out h, out s, out l); FromHsl(h, s, Clamp(p), out r, out g, out b); break;
                    case "a:satMod": ToHsl(r, g, b, out h, out s, out l); FromHsl(h, Clamp(s * p), l, out r, out g, out b); break;
                    case "a:satOff": ToHsl(r, g, b, out h, out s, out l); FromHsl(h, Clamp(s + p), l, out r, out g, out b); break;
                    case "a:sat": ToHsl(r, g, b, out h, out s, out l); FromHsl(h, Clamp(p), l, out r, out g, out b); break;
                    case "a:hueMod": ToHsl(r, g, b, out h, out s, out l); FromHsl(h * p, s, l, out r, out g, out b); break;
                    case "a:hueOff": ToHsl(r, g, b, out h, out s, out l); FromHsl(h + Num.Parse(m.A("val"), 0) / 21600000, s, l, out r, out g, out b); break;
                    case "a:hue": ToHsl(r, g, b, out h, out s, out l); FromHsl(Num.Parse(m.A("val"), 0) / 21600000, s, l, out r, out g, out b); break;
                    case "a:tint": r = FromLinear(1 - (1 - ToLinear(r)) * p); g = FromLinear(1 - (1 - ToLinear(g)) * p); b = FromLinear(1 - (1 - ToLinear(b)) * p); break;
                    case "a:shade": r = FromLinear(ToLinear(r) * p); g = FromLinear(ToLinear(g) * p); b = FromLinear(ToLinear(b) * p); break;
                    case "a:comp": ToHsl(r, g, b, out h, out s, out l); FromHsl(h + 0.5, s, l, out r, out g, out b); break;
                    case "a:inv": r = FromLinear(1 - ToLinear(r)); g = FromLinear(1 - ToLinear(g)); b = FromLinear(1 - ToLinear(b)); break;
                    case "a:gray": r = g = b = 0.299 * r + 0.587 * g + 0.114 * b; break;
                    case "a:red": r = FromLinear(p); break;
                    case "a:green": g = FromLinear(p); break;
                    case "a:blue": b = FromLinear(p); break;
                    case "a:redMod": r = FromLinear(ToLinear(r) * p); break;
                    case "a:greenMod": g = FromLinear(ToLinear(g) * p); break;
                    case "a:blueMod": b = FromLinear(ToLinear(b) * p); break;
                }
            }
            return Color.FromArgb(B(a), B(r), B(g), B(b));
        }

        static byte B(double v) { return (byte)Math.Round(Clamp(v) * 255); }

        public static void ToHsl(double r, double g, double b, out double h, out double s, out double l)
        {
            double mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), d = mx - mn;
            l = (mx + mn) / 2; h = 0; s = 0;
            if (d < 1e-9) return;
            s = l > 0.5 ? d / (2 - mx - mn) : d / (mx + mn);
            h = mx == r ? (g - b) / d + (g < b ? 6 : 0) : mx == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h /= 6;
        }

        public static void FromHsl(double h, double s, double l, out double r, out double g, out double b)
        {
            h -= Math.Floor(h);
            if (s <= 0) { r = g = b = l; return; }
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            r = Hue(p, q, h + 1.0 / 3); g = Hue(p, q, h); b = Hue(p, q, h - 1.0 / 3);
        }

        static double Hue(double p, double q, double t)
        {
            if (t < 0) t += 1; if (t > 1) t -= 1;
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            return t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }

        /// <summary>Colour by its HTML name, with the shortened spellings Office uses (dkBlue, ltGray, medOrchid).</summary>
        public static Color Preset(string n)
        {
            if (string.IsNullOrEmpty(n)) return Colors.Black;
            string s = n;
            if (s.StartsWith("dk", StringComparison.Ordinal)) s = "dark" + s.Substring(2);
            else if (s.StartsWith("lt", StringComparison.Ordinal)) s = "light" + s.Substring(2);
            else if (s.StartsWith("med", StringComparison.Ordinal) && !s.StartsWith("medium", StringComparison.Ordinal)) s = "medium" + s.Substring(3);
            s = s.Replace("Grey", "Gray").Replace("grey", "gray");
            try { object o = ColorConverter.ConvertFromString(s); if (o is Color) return (Color)o; } catch (FormatException) { }
            return Colors.Black;
        }
    }
}
