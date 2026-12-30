using System;

namespace TriView
{
    /// <summary>Image that can deliver its rows as premultiplied ARGB, top row first.</summary>
    interface IRowSource
    {
        int Width { get; }
        int Height { get; }
        void ReadRow(int y, uint[] dst);
    }

    /// <summary>Plain premultiplied ARGB image in memory.</summary>
    sealed class Bitmap32 : IRowSource
    {
        public readonly int W, H; public readonly uint[] P;
        public Bitmap32(int w, int h) { W = w; H = h; P = new uint[checked(w * h)]; }
        public Bitmap32(int w, int h, uint[] p) { W = w; H = h; P = p; }
        public int Width { get { return W; } }
        public int Height { get { return H; } }
        public void ReadRow(int y, uint[] dst) { Array.Copy(P, y * W, dst, 0, W); }

        /// <summary>
        /// Shrinks an image by averaging all source pixels that fall on a target pixel. Axes that would
        /// have to grow keep their source size (the sampler interpolates those).
        /// </summary>
        public static Bitmap32 Reduce(IRowSource src, int tw, int th)
        {
            int sw = src.Width, sh = src.Height;
            tw = Math.Max(1, Math.Min(tw, sw)); th = Math.Max(1, Math.Min(th, sh));
            var line = new uint[sw];
            var dst = new Bitmap32(tw, th);
            if (tw == sw && th == sh)
            {
                for (int y = 0; y < sh; y++) { src.ReadRow(y, line); Array.Copy(line, 0, dst.P, y * tw, tw); }
                return dst;
            }
            double sx = (double)sw / tw, sy = (double)sh / th;
            var first = new int[tw]; var last = new int[tw]; var wFirst = new float[tw]; var wLast = new float[tw];
            for (int x = 0; x < tw; x++)
            {
                double a = x * sx, b = (x + 1) * sx;
                int i0 = (int)a, i1 = (int)Math.Ceiling(b - 1e-9) - 1;
                if (i1 >= sw) i1 = sw - 1; if (i1 < i0) i1 = i0;
                first[x] = i0; last[x] = i1;
                wFirst[x] = (float)(Math.Min(b, i0 + 1) - a); wLast[x] = i1 > i0 ? (float)(b - i1) : 0;
            }
            var acc = new float[tw * 4]; var cur = new float[tw * 4];
            float norm = (float)(1 / (sx * sy));
            int ty = 0; double bottom = sy;
            for (int y = 0; y < sh; y++)
            {
                src.ReadRow(y, line);
                for (int x = 0, o = 0; x < tw; x++, o += 4)
                {
                    int i0 = first[x], i1 = last[x];
                    uint p = line[i0]; float w = wFirst[x];
                    float a = (p >> 24) * w, r = ((p >> 16) & 255) * w, g = ((p >> 8) & 255) * w, b = (p & 255) * w;
                    if (i1 > i0)
                    {
                        uint ia = 0, ir = 0, ig = 0, ib = 0;
                        for (int i = i0 + 1; i < i1; i++) { p = line[i]; ia += p >> 24; ir += (p >> 16) & 255; ig += (p >> 8) & 255; ib += p & 255; }
                        p = line[i1]; w = wLast[x];
                        a += ia + (p >> 24) * w; r += ir + ((p >> 16) & 255) * w; g += ig + ((p >> 8) & 255) * w; b += ib + (p & 255) * w;
                    }
                    cur[o] = a; cur[o + 1] = r; cur[o + 2] = g; cur[o + 3] = b;
                }
                // Distribute the row over the one or two target rows it touches.
                double top = y, end = y + 1;
                while (ty < th)
                {
                    double part = Math.Min(end, bottom) - top;
                    if (part > 0) { float w = (float)part; for (int i = 0; i < acc.Length; i++) acc[i] += cur[i] * w; }
                    if (end < bottom - 1e-9 && y < sh - 1) break;
                    int d = ty * tw;
                    for (int x = 0, o = 0; x < tw; x++, o += 4)
                    {
                        uint a = Q(acc[o] * norm), r = Q(acc[o + 1] * norm), g = Q(acc[o + 2] * norm), b = Q(acc[o + 3] * norm);
                        dst.P[d + x] = (a << 24) | (r << 16) | (g << 8) | b;
                    }
                    Array.Clear(acc, 0, acc.Length);
                    top = bottom; ty++; bottom = (ty + 1) * sy;
                    if (top >= end) break;
                }
            }
            return dst;
        }

        static uint Q(float v) { return v <= 0 ? 0u : v >= 255 ? 255u : (uint)(v + 0.5f); }
    }

    /// <summary>Paints a bitmap through an affine transform with bilinear or nearest sampling.</summary>
    sealed class BitmapPaint : Paint
    {
        readonly Bitmap32 b; readonly Mat inv; readonly bool smooth, direct;

        /// <param name="toDevice">Maps bitmap pixel coordinates (0..W, 0..H, y down) to device pixels.</param>
        public BitmapPaint(Bitmap32 bitmap, Mat toDevice, bool interpolate)
        {
            b = bitmap; smooth = interpolate;
            toDevice.Invert(out inv);
            direct = Math.Abs(inv.A - 1) < 1e-6 && Math.Abs(inv.D - 1) < 1e-6 && Math.Abs(inv.B) < 1e-9 && Math.Abs(inv.C) < 1e-9
                && Math.Abs(inv.E - Math.Round(inv.E)) < 1e-4 && Math.Abs(inv.F - Math.Round(inv.F)) < 1e-4;
        }

        public override void Row(int y, int x0, int n, uint[] dst)
        {
            int w = b.W, h = b.H; uint[] p = b.P;
            if (direct)
            {
                int sy = Math.Max(0, Math.Min(h - 1, y + (int)Math.Round(inv.F))), sx = x0 + (int)Math.Round(inv.E), o = sy * w;
                for (int i = 0; i < n; i++, sx++) dst[i] = p[o + (sx < 0 ? 0 : sx >= w ? w - 1 : sx)];
                return;
            }
            double u = inv.X(x0 + 0.5, y + 0.5), v = inv.Y(x0 + 0.5, y + 0.5);
            if (!smooth)
            {
                for (int i = 0; i < n; i++, u += inv.A, v += inv.B)
                {
                    int ix = u <= 0 ? 0 : u >= w ? w - 1 : (int)u, iy = v <= 0 ? 0 : v >= h ? h - 1 : (int)v;
                    dst[i] = p[iy * w + ix];
                }
                return;
            }
            u -= 0.5; v -= 0.5;
            for (int i = 0; i < n; i++, u += inv.A, v += inv.B)
            {
                double cu = u <= 0 ? 0 : u >= w - 1 ? w - 1 : u, cv = v <= 0 ? 0 : v >= h - 1 ? h - 1 : v;
                int ix = (int)cu, iy = (int)cv;
                uint fx = (uint)((cu - ix) * 256), fy = (uint)((cv - iy) * 256);
                int o = iy * w + ix, ox = ix + 1 < w ? 1 : 0, oy = iy + 1 < h ? w : 0;
                uint a = p[o], c = p[o + ox], d = p[o + oy], e = p[o + oy + ox];
                if (a == c && a == d && a == e) { dst[i] = a; continue; }
                dst[i] = Lerp(Lerp(a, c, fx), Lerp(d, e, fx), fy);
            }
        }

        static uint Lerp(uint a, uint b, uint f)
        {
            uint rb = ((a & 0xFF00FF) * (256 - f) + (b & 0xFF00FF) * f + 0x800080) >> 8 & 0xFF00FF;
            uint ag = (((a >> 8) & 0xFF00FF) * (256 - f) + ((b >> 8) & 0xFF00FF) * f + 0x800080) & 0xFF00FF00;
            return rb | ag;
        }
    }
}
