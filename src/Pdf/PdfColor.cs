using System;
using System.Collections.Generic;

namespace TriView.Pdf
{
    /// <summary>Colour spaces (ISO 32000-1, 8.6). Colours are converted to 0xRRGGBB.</summary>
    abstract class ColorSpace
    {
        public int N = 1;
        public abstract uint Rgb(double[] c);
        public virtual double[] Initial() { return new double[N]; }
        public virtual double[] DefaultDecode(int bpc)
        {
            var d = new double[2 * N];
            for (int i = 0; i < N; i++) d[2 * i + 1] = 1;
            return d;
        }

        public static readonly ColorSpace Gray = new GrayCs(), DeviceRgb = new RgbCs(), Cmyk = new CmykCs();

        protected static uint Byte(double v) { return v <= 0 || double.IsNaN(v) ? 0u : v >= 1 ? 255u : (uint)(v * 255 + 0.5); }
        protected static uint Pack(double r, double g, double b) { return (Byte(r) << 16) | (Byte(g) << 8) | Byte(b); }

        public static ColorSpace Load(object o, PdfDict resources) { return Load(o, resources, 0); }

        static ColorSpace Load(object o, PdfDict res, int depth)
        {
            if (depth > 8) return null;
            var name = o as PdfName;
            if (name != null)
            {
                switch (name.V)
                {
                    case "DeviceGray": case "G": case "CalGray": return Default(res, "DefaultGray", Gray, depth);
                    case "DeviceRGB": case "RGB": case "CalRGB": return Default(res, "DefaultRGB", DeviceRgb, depth);
                    case "DeviceCMYK": case "CMYK": return Default(res, "DefaultCMYK", Cmyk, depth);
                    case "Pattern": return new PatternCs(null);
                }
                PdfDict cs = res == null ? null : res.Dict("ColorSpace");
                object v = cs == null ? null : cs[name.V];
                return v == null || (v is PdfName && ((PdfName)v).V == name.V) ? null : Load(v, res, depth + 1);
            }
            var a = o as PdfArray;
            if (a == null || a.Count == 0)
            {
                var st = o as PdfStream;                       // some files point straight at the ICC stream
                return st != null && st.Dict.Has("N") ? ByCount(st.Dict.Int("N", 3)) : null;
            }
            switch (a.Name(0))
            {
                case "DeviceGray": case "G": case "CalGray": return Gray;
                case "DeviceRGB": case "RGB": case "CalRGB": return DeviceRgb;
                case "DeviceCMYK": case "CMYK": return Cmyk;
                case "Lab": return new LabCs(a.Dict(1));
                case "ICCBased":
                    {
                        PdfDict d = a.Dict(1);
                        if (d == null) return null;
                        int n = d.Int("N", 0);
                        ColorSpace alt = d.Has("Alternate") ? Load(d["Alternate"], res, depth + 1) : null;
                        if (alt != null && alt.N == n && !(alt is PatternCs)) return alt;
                        return ByCount(n);
                    }
                case "Indexed": case "I":
                    {
                        ColorSpace b = Load(a[1], res, depth + 1);
                        if (b == null || b is PatternCs) return null;
                        object t = a[3];
                        byte[] table = t is PdfString ? ((PdfString)t).B : t is PdfStream ? ((PdfStream)t).Decode() : new byte[0];
                        return new IndexedCs(b, (int)a.Num(2, 255), table);
                    }
                case "Separation":
                case "DeviceN":
                    {
                        ColorSpace alt = Load(a[2], res, depth + 1);
                        FunctionSet f = FunctionSet.Load(a[3]);
                        var names = new List<string>();
                        if (a[1] is PdfArray) { var na = (PdfArray)a[1]; for (int i = 0; i < na.Count; i++) names.Add(na.Name(i)); }
                        else names.Add(a.Name(1));
                        return new TintCs(names, alt ?? Gray, f);
                    }
                case "Pattern": return new PatternCs(a.Count > 1 ? Load(a[1], res, depth + 1) : null);
            }
            return a.Count == 1 ? Load(a[0], res, depth + 1) : null;
        }

        static ColorSpace Default(PdfDict res, string key, ColorSpace device, int depth)
        {
            PdfDict cs = res == null ? null : res.Dict("ColorSpace");
            if (cs == null || !cs.Has(key)) return device;
            ColorSpace d = Load(cs[key], null, depth + 1);
            return d != null && d.N == device.N && !(d is PatternCs) ? d : device;
        }

        static ColorSpace ByCount(int n) { return n == 1 ? Gray : n == 3 ? DeviceRgb : n == 4 ? Cmyk : null; }

        sealed class GrayCs : ColorSpace
        {
            public override uint Rgb(double[] c) { return Byte(c[0]) * 0x010101; }
        }

        sealed class RgbCs : ColorSpace
        {
            public RgbCs() { N = 3; }
            public override uint Rgb(double[] c) { return Pack(c[0], c[1], c[2]); }
        }

        /// <summary>
        /// Process colours. The sixteen solid ink overprints have known on-paper colours (SWOP coated);
        /// everything in between is interpolated the way halftone dots mix them (Neugebauer model).
        /// </summary>
        sealed class CmykCs : ColorSpace
        {
            public CmykCs() { N = 4; }
            public override double[] Initial() { return new double[] { 0, 0, 0, 1 }; }
            public override uint Rgb(double[] c) { return ToRgb(Q(c[0]), Q(c[1]), Q(c[2]), Q(c[3])); }
            static int Q(double v) { return (int)Byte(v); }
        }

        // Index bits: 1 cyan, 2 magenta, 4 yellow, 8 black.
        static readonly int[] InkR = { 255, 0, 236, 46, 255, 0, 237, 56, 35, 0, 30, 0, 30, 0, 28, 0 };
        static readonly int[] InkG = { 255, 174, 0, 49, 242, 166, 28, 53, 31, 15, 0, 0, 27, 14, 0, 0 };
        static readonly int[] InkB = { 255, 239, 140, 146, 0, 81, 36, 53, 32, 22, 10, 6, 0, 6, 0, 0 };

        /// <summary>CMYK (0-255 each) to 0xRRGGBB.</summary>
        public static uint ToRgb(int c, int m, int y, int k)
        {
            return (Mix(InkR, c, m, y, k) << 16) | (Mix(InkG, c, m, y, k) << 8) | Mix(InkB, c, m, y, k);
        }

        static uint Mix(int[] t, int c, int m, int y, int k)
        {
            int ic = 255 - c, im = 255 - m;
            int a0 = (t[0] * ic + t[1] * c) * im + (t[2] * ic + t[3] * c) * m, a1 = (t[4] * ic + t[5] * c) * im + (t[6] * ic + t[7] * c) * m;
            int b0 = (t[8] * ic + t[9] * c) * im + (t[10] * ic + t[11] * c) * m, b1 = (t[12] * ic + t[13] * c) * im + (t[14] * ic + t[15] * c) * m;
            // a* and b* are up to 255^3, continue in floating point.
            float fy = y / 255f, fk = k / 255f;
            float v = ((a0 + (a1 - a0) * fy) * (1 - fk) + (b0 + (b1 - b0) * fy) * fk) / 65025f;
            return (uint)(v + 0.5f);
        }

        sealed class LabCs : ColorSpace
        {
            readonly double aMin = -100, aMax = 100, bMin = -100, bMax = 100;
            public LabCs(PdfDict d)
            {
                N = 3;
                PdfArray r = d == null ? null : d.Arr("Range");
                if (r != null && r.Count >= 4) { aMin = r.Num(0, -100); aMax = r.Num(1, 100); bMin = r.Num(2, -100); bMax = r.Num(3, 100); }
            }
            public override double[] DefaultDecode(int bpc) { return new[] { 0, 100, aMin, aMax, bMin, bMax }; }
            static double G(double t) { return t > 6.0 / 29 ? t * t * t : (t - 4.0 / 29) * 108 / 841; }
            static double Gamma(double v) { return v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055; }
            public override uint Rgb(double[] c)
            {
                double m = (Math.Max(0, Math.Min(100, c[0])) + 16) / 116;
                double l = m + Math.Max(aMin, Math.Min(aMax, c[1])) / 500, n = m - Math.Max(bMin, Math.Min(bMax, c[2])) / 200;
                // Relative to the white point, then through the sRGB primaries with their own white.
                double x = G(l) * 0.95047, y = G(m), z = G(n) * 1.08883;
                return Pack(Gamma(3.2406 * x - 1.5372 * y - 0.4986 * z), Gamma(-0.9689 * x + 1.8758 * y + 0.0415 * z), Gamma(0.0557 * x - 0.2040 * y + 1.0570 * z));
            }
        }

        sealed class IndexedCs : ColorSpace
        {
            readonly uint[] colors;
            public IndexedCs(ColorSpace b, int hival, byte[] t)
            {
                hival = Math.Max(0, Math.Min(255, hival));
                colors = new uint[hival + 1];
                double[] dec = b.DefaultDecode(8); var c = new double[b.N];
                for (int i = 0; i <= hival; i++)
                {
                    for (int k = 0; k < b.N; k++)
                    {
                        int p = i * b.N + k;
                        c[k] = dec[2 * k] + (p < t.Length ? t[p] : 0) / 255.0 * (dec[2 * k + 1] - dec[2 * k]);
                    }
                    colors[i] = b.Rgb(c);
                }
            }
            public override double[] DefaultDecode(int bpc) { return new double[] { 0, (1 << bpc) - 1 }; }
            public override uint Rgb(double[] c)
            {
                int i = double.IsNaN(c[0]) ? 0 : (int)Math.Max(0, Math.Min(colors.Length - 1, c[0]));
                return colors[i];
            }
        }

        /// <summary>Separation and DeviceN: spot colours expressed through a tint transform.</summary>
        sealed class TintCs : ColorSpace
        {
            readonly ColorSpace alt; readonly FunctionSet f; readonly double[] y; readonly bool all;
            public readonly bool None;
            public TintCs(List<string> names, ColorSpace a, FunctionSet fn)
            {
                N = Math.Max(1, names.Count); alt = a; f = fn; y = new double[Math.Max(alt.N, fn == null ? 1 : fn.Outputs)];
                None = names.TrueForAll(delegate(string s) { return s == "None"; });
                all = names.Count == 1 && names[0] == "All";
            }
            public override double[] Initial() { var c = new double[N]; for (int i = 0; i < N; i++) c[i] = 1; return c; }
            public override uint Rgb(double[] c)
            {
                if (f == null) return Byte(1 - c[0]) * 0x010101;
                if (all) return Byte(1 - c[0]) * 0x010101;
                lock (y) { f.Eval(c, y); return alt.Rgb(y); }
            }
            public override bool Invisible { get { return None; } }
        }

        /// <summary>True for the "None" colorant, which must not leave any marks.</summary>
        public virtual bool Invisible { get { return false; } }
    }

    sealed class PatternCs : ColorSpace
    {
        public readonly ColorSpace Under;
        public PatternCs(ColorSpace u) { Under = u; N = u == null ? 0 : u.N; }
        public override uint Rgb(double[] c) { return Under == null ? 0 : Under.Rgb(c); }
    }
}
