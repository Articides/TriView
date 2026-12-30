using System;

namespace TriView
{
    enum Blend { Normal, Multiply, Screen, Overlay, Darken, Lighten, ColorDodge, ColorBurn, HardLight, SoftLight, Difference, Exclusion, Hue, Saturation, Color, Luminosity }

    /// <summary>Clip region: pixel bounds plus an optional coverage mask.</summary>
    sealed class Clip
    {
        public int X0, Y0, X1, Y1;
        public byte[] Mask; public int MaskX, MaskY, MaskW;

        public Clip(int x0, int y0, int x1, int y1) { X0 = x0; Y0 = y0; X1 = Math.Max(x0, x1); Y1 = Math.Max(y0, y1); }
        public bool Empty { get { return X1 <= X0 || Y1 <= Y0; } }

        public Clip WithRect(int x0, int y0, int x1, int y1)
        {
            var c = new Clip(Math.Max(X0, x0), Math.Max(Y0, y0), Math.Min(X1, x1), Math.Min(Y1, y1));
            c.Mask = Mask; c.MaskX = MaskX; c.MaskY = MaskY; c.MaskW = MaskW;
            return c;
        }

        public void Apply(int y, int x0, int x1, byte[] cov, int off)
        {
            if (Mask == null) return;
            int m = (y - MaskY) * MaskW + x0 - MaskX;
            for (int i = off, e = off + x1 - x0; i < e; i++, m++)
            {
                int c = cov[i];
                if (c == 0) continue;
                int k = Mask[m];
                if (k != 255) cov[i] = c == 255 ? (byte)k : (byte)Surface.Mul(c, k);
            }
        }
    }

    /// <summary>Per pixel opacity from a PDF soft mask group.</summary>
    sealed class AlphaMask
    {
        public byte[] Data; public int X0, Y0, W, H; public byte Outside;

        public void Apply(int y, int x0, int x1, byte[] cov, int off)
        {
            int ry = y - Y0;
            for (int i = off, x = x0 - X0; x < x1 - X0; i++, x++)
            {
                if (cov[i] == 0) continue;
                int k = ry >= 0 && ry < H && x >= 0 && x < W ? Data[ry * W + x] : Outside;
                if (k != 255) cov[i] = (byte)Surface.Mul(cov[i], k);
            }
        }
    }

    /// <summary>Source of colour for a fill. Rows are premultiplied ARGB.</summary>
    abstract class Paint
    {
        public abstract void Row(int y, int x0, int n, uint[] dst);
    }

    sealed class SolidPaint : Paint
    {
        public readonly uint Rgb;
        public SolidPaint(uint rgb) { Rgb = rgb | 0xFF000000; }
        public override void Row(int y, int x0, int n, uint[] dst) { for (int i = 0; i < n; i++) dst[i] = Rgb; }
    }

    /// <summary>Pixel buffer of premultiplied ARGB values with its origin somewhere in device space.</summary>
    sealed class Surface
    {
        public readonly int X0, Y0, W, H;
        public readonly uint[] P;

        public Surface(int x0, int y0, int w, int h)
        {
            X0 = x0; Y0 = y0; W = Math.Max(1, w); H = Math.Max(1, h);
            P = new uint[checked(W * H)];
        }

        /// <summary>Uses memory that is there already, if it has the right size.</summary>
        public Surface(int x0, int y0, int w, int h, uint[] spare)
        {
            X0 = x0; Y0 = y0; W = Math.Max(1, w); H = Math.Max(1, h); int n = checked(W * H);
            P = spare != null && spare.Length == n ? spare : new uint[n];
        }

        public void Clear(uint argb) { for (int i = 0; i < P.Length; i++) P[i] = argb; }

        public static int Mul(int a, int b) { int t = a * b + 128; return (t + (t >> 8)) >> 8; }

        static uint Scale(uint c, int k)
        {
            uint rb = (c & 0xFF00FF) * (uint)k + 0x800080, ag = ((c >> 8) & 0xFF00FF) * (uint)k + 0x800080;
            rb = ((rb + ((rb >> 8) & 0xFF00FF)) >> 8) & 0xFF00FF;
            ag = (ag + ((ag >> 8) & 0xFF00FF)) & 0xFF00FF00;
            return rb | ag;
        }

        /// <summary>Paints one row of coverage with a solid colour.</summary>
        public void BlendSolid(int y, int x0, int n, byte[] cov, int off, uint rgb, int alpha, Blend mode)
        {
            int p = (y - Y0) * W + x0 - X0;
            rgb |= 0xFF000000;
            if (mode != Blend.Normal)
            {
                for (int i = 0; i < n; i++, p++)
                {
                    int a = cov[off + i];
                    if (a == 0) continue;
                    if (alpha != 255) a = Mul(a, alpha);
                    P[p] = BlendPixel(P[p], rgb, a, mode);
                }
                return;
            }
            uint srb = rgb & 0xFF00FF, sag = (rgb >> 8) & 0xFF00FF;
            for (int i = 0; i < n; i++, p++)
            {
                int a = cov[off + i];
                if (a == 0) continue;
                if (alpha != 255) a = Mul(a, alpha);
                if (a == 255) { P[p] = rgb; continue; }
                uint d = P[p], ua = (uint)a, ia = 255 - ua;
                uint rb = (d & 0xFF00FF) * ia + srb * ua + 0x800080, ag = ((d >> 8) & 0xFF00FF) * ia + sag * ua + 0x800080;
                P[p] = (((rb + ((rb >> 8) & 0xFF00FF)) >> 8) & 0xFF00FF) | ((ag + ((ag >> 8) & 0xFF00FF)) & 0xFF00FF00);
            }
        }

        /// <summary>Paints one row with per pixel premultiplied colours. A null coverage array means fully covered.</summary>
        public void BlendRow(int y, int x0, int n, byte[] cov, int off, uint[] src, int srcOff, int alpha, Blend mode)
        {
            int p = (y - Y0) * W + x0 - X0;
            for (int i = 0; i < n; i++, p++)
            {
                int k = cov == null ? 255 : cov[off + i];
                if (k == 0) continue;
                uint s = src[srcOff + i];
                if (s < 0x01000000) continue;
                if (alpha != 255) k = Mul(k, alpha);
                if (mode != Blend.Normal)
                {
                    uint sa = s >> 24;
                    uint c = s;
                    if (sa != 255) c = 0xFF000000 | (Un((s >> 16) & 255, sa) << 16) | (Un((s >> 8) & 255, sa) << 8) | Un(s & 255, sa);
                    P[p] = BlendPixel(P[p], c, Mul((int)sa, k), mode);
                    continue;
                }
                if (k != 255) s = Scale(s, k);
                uint a = s >> 24;
                if (a == 255) P[p] = s;
                else if (a != 0) P[p] = s + Scale(P[p], 255 - (int)a);
            }
        }

        /// <summary>Removes what lies under a row of coverage.</summary>
        public void EraseRow(int y, int x0, int n, byte[] cov, int off)
        {
            int p = (y - Y0) * W + x0 - X0;
            for (int i = 0; i < n; i++, p++) if (cov[off + i] != 0) P[p] = Scale(P[p], 255 - cov[off + i]);
        }

        static uint Un(uint c, uint a) { uint v = (c * 255 + a / 2) / a; return v > 255 ? 255 : v; }

        /// <summary>PDF compositing of an unpremultiplied source colour with opacity sa over a premultiplied backdrop.</summary>
        static uint BlendPixel(uint d, uint s, int sa, Blend mode)
        {
            if (sa == 0) return d;
            uint da = d >> 24;
            int sr = (int)(s >> 16) & 255, sg = (int)(s >> 8) & 255, sb = (int)s & 255;
            int br = 0, bg = 0, bb = 0;
            if (da != 0)
            {
                int cr = (int)Un((d >> 16) & 255, da), cg = (int)Un((d >> 8) & 255, da), cb = (int)Un(d & 255, da);
                if (mode < Blend.Hue) { br = Sep(cr, sr, mode); bg = Sep(cg, sg, mode); bb = Sep(cb, sb, mode); }
                else NonSep(cr, cg, cb, sr, sg, sb, mode, out br, out bg, out bb);
            }
            int ab = (int)da, iab = 255 - ab;
            int mr = Mul(sr, iab) + Mul(br, ab), mg = Mul(sg, iab) + Mul(bg, ab), mb = Mul(sb, iab) + Mul(bb, ab);
            int isa = 255 - sa;
            int ra = Math.Min(255, sa + Mul(ab, isa));
            int r = Math.Min(ra, Mul(mr, sa) + Mul((int)(d >> 16) & 255, isa));
            int g = Math.Min(ra, Mul(mg, sa) + Mul((int)(d >> 8) & 255, isa));
            int b = Math.Min(ra, Mul(mb, sa) + Mul((int)d & 255, isa));
            return (uint)((ra << 24) | (r << 16) | (g << 8) | b);
        }

        static int Sep(int b, int s, Blend mode)
        {
            switch (mode)
            {
                case Blend.Multiply: return Mul(b, s);
                case Blend.Screen: return b + s - Mul(b, s);
                case Blend.Overlay: return Hard(s, b);
                case Blend.Darken: return Math.Min(b, s);
                case Blend.Lighten: return Math.Max(b, s);
                case Blend.ColorDodge: return b == 0 ? 0 : s >= 255 ? 255 : Math.Min(255, b * 255 / (255 - s));
                case Blend.ColorBurn: return b == 255 ? 255 : s <= 0 ? 0 : 255 - Math.Min(255, (255 - b) * 255 / s);
                case Blend.HardLight: return Hard(b, s);
                case Blend.SoftLight:
                    {
                        double cb = b / 255.0, cs = s / 255.0, r;
                        if (cs <= 0.5) r = cb - (1 - 2 * cs) * cb * (1 - cb);
                        else
                        {
                            double dd = cb <= 0.25 ? ((16 * cb - 12) * cb + 4) * cb : Math.Sqrt(cb);
                            r = cb + (2 * cs - 1) * (dd - cb);
                        }
                        return Math.Max(0, Math.Min(255, (int)(r * 255 + 0.5)));
                    }
                case Blend.Difference: return Math.Abs(b - s);
                case Blend.Exclusion: return b + s - 2 * Mul(b, s);
            }
            return s;
        }

        static int Hard(int b, int s) { return s <= 127 ? Mul(b, 2 * s) : b + (2 * s - 255) - Mul(b, 2 * s - 255); }

        static double Lum(double r, double g, double b) { return 0.3 * r + 0.59 * g + 0.11 * b; }

        static void SetLum(double r, double g, double b, double l, out int or, out int og, out int ob)
        {
            double d = l - Lum(r, g, b);
            r += d; g += d; b += d;
            double lum = Lum(r, g, b), n = Math.Min(r, Math.Min(g, b)), x = Math.Max(r, Math.Max(g, b));
            if (n < 0 && lum > n) { double k = lum / (lum - n); r = lum + (r - lum) * k; g = lum + (g - lum) * k; b = lum + (b - lum) * k; }
            if (x > 255 && x > lum) { double k = (255 - lum) / (x - lum); r = lum + (r - lum) * k; g = lum + (g - lum) * k; b = lum + (b - lum) * k; }
            or = Clamp(r); og = Clamp(g); ob = Clamp(b);
        }

        static int Clamp(double v) { return v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5); }

        static void SetSat(ref double r, ref double g, ref double b, double s)
        {
            double n = Math.Min(r, Math.Min(g, b)), x = Math.Max(r, Math.Max(g, b));
            if (x <= n) { r = g = b = 0; return; }
            double k = s / (x - n);
            r = (r - n) * k; g = (g - n) * k; b = (b - n) * k;
        }

        static void NonSep(int br, int bg, int bb, int sr, int sg, int sb, Blend mode, out int r, out int g, out int b)
        {
            double satB = Math.Max(br, Math.Max(bg, bb)) - Math.Min(br, Math.Min(bg, bb));
            double satS = Math.Max(sr, Math.Max(sg, sb)) - Math.Min(sr, Math.Min(sg, sb));
            double x, y, z;
            switch (mode)
            {
                case Blend.Hue: x = sr; y = sg; z = sb; SetSat(ref x, ref y, ref z, satB); SetLum(x, y, z, Lum(br, bg, bb), out r, out g, out b); return;
                case Blend.Saturation: x = br; y = bg; z = bb; SetSat(ref x, ref y, ref z, satS); SetLum(x, y, z, Lum(br, bg, bb), out r, out g, out b); return;
                case Blend.Color: SetLum(sr, sg, sb, Lum(br, bg, bb), out r, out g, out b); return;
                default: SetLum(br, bg, bb, Lum(sr, sg, sb), out r, out g, out b); return;
            }
        }
    }

    /// <summary>Sends rasterizer coverage through clip and soft mask into a surface.</summary>
    sealed class FillSink : IRowSink
    {
        public Surface Target; public Clip Clip; public AlphaMask Soft; public Paint Paint; public int Alpha = 255; public Blend Mode;
        uint[] row = new uint[0];

        public void Row(int y, int x0, int x1, byte[] cov, int off)
        {
            Clip.Apply(y, x0, x1, cov, off);
            if (Soft != null) Soft.Apply(y, x0, x1, cov, off);
            int n = x1 - x0;
            var solid = Paint as SolidPaint;
            if (solid != null) { Target.BlendSolid(y, x0, n, cov, off, solid.Rgb, Alpha, Mode); return; }
            // Skip the uncovered ends, evaluating shadings and images is comparatively costly.
            while (n > 0 && cov[off] == 0) { off++; x0++; n--; }
            while (n > 0 && cov[off + n - 1] == 0) n--;
            if (n == 0) return;
            if (row.Length < n) row = new uint[Math.Max(n, 1024)];
            Paint.Row(y, x0, n, row);
            Target.BlendRow(y, x0, n, cov, off, row, 0, Alpha, Mode);
        }
    }

    sealed class EraseSink : IRowSink
    {
        public Surface Target;
        public void Row(int y, int x0, int x1, byte[] cov, int off) { Target.EraseRow(y, x0, x1 - x0, cov, off); }
    }

    /// <summary>Writes coverage into a new clip mask, multiplied with the mask of the enclosing clip.</summary>
    sealed class MaskSink : IRowSink
    {
        public Clip Outer; public byte[] Data; public int X0, Y0, W;

        public void Row(int y, int x0, int x1, byte[] cov, int off)
        {
            Outer.Apply(y, x0, x1, cov, off);
            Buffer.BlockCopy(cov, off, Data, (y - Y0) * W + x0 - X0, x1 - x0);
        }
    }
}
