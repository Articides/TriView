using System;
using System.Collections.Generic;

namespace TriView.Pdf
{
    /// <summary>Smooth colour transitions, shading types 1 to 7 (ISO 32000-1, 8.7.4.5).</summary>
    abstract class ShadingPaint : Paint
    {
        /// <summary>Area that the shading may paint, in shading space, or null.</summary>
        public PathData BBox;
        protected Mat Inv; protected uint Background;            // 0 = leave the page unchanged

        /// <param name="m">Shading space to device pixels.</param>
        /// <param name="area">Device area that is going to be painted.</param>
        public static ShadingPaint Create(object o, Mat m, PdfDict res, Clip area, bool pattern)
        {
            var s = o as PdfStream; PdfDict d = s != null ? s.Dict : o as PdfDict;
            if (d == null) return null;
            ColorSpace cs = ColorSpace.Load(d.Either("ColorSpace", "CS"), res);
            if (cs == null || cs is PatternCs) return null;
            FunctionSet f = d.Has("Function") ? FunctionSet.Load(d["Function"]) : null;
            ShadingPaint p = null; Mat inv;
            if (!m.Invert(out inv)) return null;
            int type = d.Int("ShadingType", 0);
            switch (type)
            {
                case 1: if (f != null) p = new FunctionShading(d, cs, f); break;
                case 2: case 3: if (f != null && d.Arr("Coords") != null) p = new Gradient(d, cs, f, type == 3); break;
                case 4: case 5: case 6: case 7: if (s != null) p = new Mesh(s, type, cs, f, m, area); break;
            }
            if (p == null) return null;
            p.Inv = inv;
            PdfArray bg = d.Arr("Background");
            if (pattern && bg != null && bg.Count >= cs.N) p.Background = 0xFF000000 | cs.Rgb(bg.Numbers());
            PdfArray bb = d.Arr("BBox");
            if (bb != null && bb.Count >= 4) { p.BBox = new PathData(); p.BBox.Rect(bb.Num(0, 0), bb.Num(1, 0), bb.Num(2, 0) - bb.Num(0, 0), bb.Num(3, 0) - bb.Num(1, 0)); }
            return p;
        }

        /// <summary>Colours along the parametric variable, ready for lookup.</summary>
        static uint[] Ramp(ColorSpace cs, FunctionSet f, double t0, double t1, int n)
        {
            var r = new uint[n]; var x = new double[1]; var y = new double[Math.Max(cs.N, f.Outputs)];
            for (int i = 0; i < n; i++) { x[0] = t0 + (t1 - t0) * i / (n - 1); f.Eval(x, y); r[i] = 0xFF000000 | cs.Rgb(y); }
            return r;
        }

        sealed class FunctionShading : ShadingPaint
        {
            readonly ColorSpace cs; readonly FunctionSet f; readonly double x0 = 0, x1 = 1, y0 = 0, y1 = 1; readonly Mat toDomain; readonly bool ok;
            readonly double[] c, xy = new double[2];
            public FunctionShading(PdfDict d, ColorSpace space, FunctionSet fn)
            {
                cs = space; f = fn; c = new double[Math.Max(cs.N, f.Outputs)];
                PdfArray dom = d.Arr("Domain");
                if (dom != null) { x0 = dom.Num(0, 0); x1 = dom.Num(1, 1); y0 = dom.Num(2, 0); y1 = dom.Num(3, 1); }
                ok = PdfArray.Matrix(d.Arr("Matrix")).Invert(out toDomain);
            }
            public override void Row(int y, int px, int n, uint[] dst)
            {
                for (int i = 0; i < n; i++)
                {
                    double ux = Inv.X(px + i + 0.5, y + 0.5), uy = Inv.Y(px + i + 0.5, y + 0.5);
                    xy[0] = toDomain.X(ux, uy); xy[1] = toDomain.Y(ux, uy);
                    if (!ok || xy[0] < x0 || xy[0] > x1 || xy[1] < y0 || xy[1] > y1) { dst[i] = Background; continue; }
                    f.Eval(xy, c);
                    dst[i] = 0xFF000000 | cs.Rgb(c);
                }
            }
        }

        sealed class Gradient : ShadingPaint
        {
            readonly bool radial, e0, e1; readonly double x0, y0, r0, dx, dy, dr, len; readonly uint[] ramp; const int N = 1024;
            public Gradient(PdfDict d, ColorSpace cs, FunctionSet f, bool rad)
            {
                radial = rad;
                double[] c = d.Arr("Coords").Numbers();
                Array.Resize(ref c, rad ? 6 : 4);
                x0 = c[0]; y0 = c[1];
                if (rad) { r0 = c[2]; dx = c[3] - c[0]; dy = c[4] - c[1]; dr = c[5] - c[2]; len = dx * dx + dy * dy - dr * dr; }
                else { dx = c[2] - c[0]; dy = c[3] - c[1]; len = dx * dx + dy * dy; }
                PdfArray dom = d.Arr("Domain"), ex = d.Arr("Extend");
                ramp = Ramp(cs, f, dom == null ? 0 : dom.Num(0, 0), dom == null ? 1 : dom.Num(1, 1), N);
                e0 = ex != null && ex[0] is bool && (bool)ex[0]; e1 = ex != null && ex[1] is bool && (bool)ex[1];
            }

            uint At(double s) { int i = (int)(s * (N - 1) + 0.5); return ramp[i < 0 ? 0 : i >= N ? N - 1 : i]; }

            public override void Row(int y, int px, int n, uint[] dst)
            {
                double ux = Inv.X(px + 0.5, y + 0.5), uy = Inv.Y(px + 0.5, y + 0.5);
                if (!radial)
                {
                    if (len <= 0) { uint v = e1 ? ramp[N - 1] : Background; for (int i = 0; i < n; i++) dst[i] = v; return; }
                    double s = ((ux - x0) * dx + (uy - y0) * dy) / len, ds = (Inv.A * dx + Inv.B * dy) / len;
                    for (int i = 0; i < n; i++, s += ds) dst[i] = s < 0 ? (e0 ? ramp[0] : Background) : s > 1 ? (e1 ? ramp[N - 1] : Background) : At(s);
                    return;
                }
                for (int i = 0; i < n; i++, ux += Inv.A, uy += Inv.B)
                {
                    double qx = ux - x0, qy = uy - y0, b = qx * dx + qy * dy + r0 * dr, c = qx * qx + qy * qy - r0 * r0;
                    uint v = Background;
                    if (Math.Abs(len) < 1e-12) { if (Math.Abs(b) > 1e-12) Try(c / (2 * b), ref v); }
                    else
                    {
                        double disc = b * b - len * c;
                        if (disc >= 0)
                        {
                            double q = Math.Sqrt(disc), s1 = (b + q) / len, s2 = (b - q) / len;
                            if (!Try(Math.Max(s1, s2), ref v)) Try(Math.Min(s1, s2), ref v);
                        }
                    }
                    dst[i] = v;
                }
            }

            bool Try(double s, ref uint v)
            {
                if (r0 + s * dr < 0 || double.IsNaN(s)) return false;
                if (s < 0) { if (!e0) return false; v = ramp[0]; return true; }
                if (s > 1) { if (!e1) return false; v = ramp[N - 1]; return true; }
                v = At(s);
                return true;
            }
        }

        /// <summary>Triangle meshes and Coons / tensor patches, drawn into a bitmap that covers the painted area.</summary>
        sealed class Mesh : ShadingPaint
        {
            struct Vertex { public double X, Y; public double C0, C1, C2; }     // colour as RGB 0..255, or C0 = function parameter

            readonly Bitmap32 bmp; readonly int bx, by;
            readonly ColorSpace cs; readonly uint[] ramp; readonly double t0 = 0, t1 = 1; readonly Mat m;
            readonly byte[] d; long bit; readonly int bc, bk, bf; readonly double[] dec; readonly int comps;

            public Mesh(PdfStream s, int type, ColorSpace space, FunctionSet f, Mat toDevice, Clip area)
            {
                cs = space; m = toDevice; bx = area.X0; by = area.Y0;
                bmp = new Bitmap32(Math.Max(1, area.X1 - area.X0), Math.Max(1, area.Y1 - area.Y0));
                d = s.Decode(); bc = s.Dict.Int("BitsPerCoordinate", 8); bk = s.Dict.Int("BitsPerComponent", 8); bf = s.Dict.Int("BitsPerFlag", 8);
                comps = f != null ? 1 : cs.N;
                PdfArray da = s.Dict.Arr("Decode");
                dec = da == null ? new double[0] : da.Numbers();
                if (dec.Length < 4 + 2 * comps || bc < 1 || bc > 32 || bk < 1 || bk > 16) return;
                if (f != null) { t0 = dec[4]; t1 = dec[5]; ramp = Ramp(cs, f, t0, t1, 1024); }
                if (type == 4) FreeForm(); else if (type == 5) Lattice(Math.Max(2, s.Dict.Int("VerticesPerRow", 2))); else Patches(type == 7);
            }

            public override void Row(int y, int x0, int n, uint[] dst)
            {
                for (int i = 0; i < n; i++)
                {
                    int x = x0 + i - bx, r = y - by;
                    uint v = x >= 0 && r >= 0 && x < bmp.W && r < bmp.H ? bmp.P[r * bmp.W + x] : 0;
                    dst[i] = v == 0 ? Background : v;
                }
            }

            bool More { get { return (bit + 7) >> 3 < d.Length; } }
            double Bits(int n)
            {
                double v = 0;
                while (n > 0)
                {
                    int p = (int)(bit >> 3), have = 8 - (int)(bit & 7), take = Math.Min(have, n), b = p < d.Length ? d[p] : 0;
                    v = v * (1 << take) + ((b >> (have - take)) & ((1 << take) - 1));
                    bit += take; n -= take;
                }
                return v;
            }
            void Align() { bit = (bit + 7) & ~7L; }

            void Point(out double x, out double y)
            {
                double max = Math.Pow(2, bc) - 1;
                double ux = dec[0] + Bits(bc) * (dec[1] - dec[0]) / max, uy = dec[2] + Bits(bc) * (dec[3] - dec[2]) / max;
                x = m.X(ux, uy) - bx; y = m.Y(ux, uy) - by;
            }

            void Colour(ref Vertex v)
            {
                double max = Math.Pow(2, bk) - 1; var c = new double[Math.Max(comps, cs.N)];
                for (int i = 0; i < comps; i++) c[i] = dec[4 + 2 * i] + Bits(bk) * (dec[5 + 2 * i] - dec[4 + 2 * i]) / max;
                if (ramp != null) { v.C0 = t1 == t0 ? 0 : (c[0] - t0) / (t1 - t0) * 1023; return; }
                uint rgb = cs.Rgb(c);
                v.C0 = (rgb >> 16) & 255; v.C1 = (rgb >> 8) & 255; v.C2 = rgb & 255;
            }

            void FreeForm()
            {
                Vertex a = new Vertex(), b = new Vertex(), c = new Vertex(); int have = 0;
                while (More)
                {
                    int flag = (int)Bits(bf); var v = new Vertex();
                    Point(out v.X, out v.Y); Colour(ref v); Align();
                    if (have < 3 && have > 0) flag = 0;
                    if (flag == 0)
                    {
                        if (have >= 3) have = 0;
                        if (have == 0) a = v; else if (have == 1) b = v; else c = v;
                        if (++have < 3) continue;
                    }
                    else { if (flag == 1) a = b; b = c; c = v; }
                    Triangle(a, b, c);
                }
            }

            void Lattice(int cols)
            {
                Vertex[] prev = null;
                while (More)
                {
                    var row = new Vertex[cols];
                    for (int i = 0; i < cols; i++) { if (!More) return; Point(out row[i].X, out row[i].Y); Colour(ref row[i]); Align(); }
                    if (prev != null) for (int i = 0; i + 1 < cols; i++) { Triangle(prev[i], prev[i + 1], row[i]); Triangle(prev[i + 1], row[i + 1], row[i]); }
                    prev = row;
                }
            }

            // Stream order of the control points as (row, column) of the 4 x 4 grid.
            static readonly int[] Pr = { 0, 0, 0, 0, 1, 2, 3, 3, 3, 3, 2, 1, 1, 1, 2, 2 }, Pc = { 0, 1, 2, 3, 3, 3, 3, 2, 1, 0, 0, 0, 1, 2, 2, 1 };

            void Patches(bool tensor)
            {
                var px = new double[4, 4]; var py = new double[4, 4]; var c = new Vertex[4]; bool first = true;
                while (More)
                {
                    int flag = (int)Bits(bf) & 3, start = 0, cstart = 0;
                    if (first && flag != 0) flag = 0;
                    first = false;
                    if (flag != 0)
                    {
                        // The new patch continues from one edge of the previous one.
                        var ex = new double[4]; var ey = new double[4]; int o = flag * 3;
                        for (int i = 0; i < 4; i++) { int k = (o + i) % 12; ex[i] = px[Pr[k], Pc[k]]; ey[i] = py[Pr[k], Pc[k]]; }
                        for (int i = 0; i < 4; i++) { px[Pr[i], Pc[i]] = ex[i]; py[Pr[i], Pc[i]] = ey[i]; }
                        Vertex ca = c[flag], cb = c[(flag + 1) & 3];
                        c[0] = ca; c[1] = cb; start = 4; cstart = 2;
                    }
                    for (int i = start; i < (tensor ? 16 : 12); i++) { double x, y; Point(out x, out y); px[Pr[i], Pc[i]] = x; py[Pr[i], Pc[i]] = y; }
                    for (int i = cstart; i < 4; i++) Colour(ref c[i]);
                    Align();
                    if (!tensor) { Inner(px); Inner(py); }
                    Patch(px, py, c);
                }
            }

            /// <summary>Interior control points that make a tensor patch equal to a Coons patch.</summary>
            static void Inner(double[,] p)
            {
                p[1, 1] = (-4 * p[0, 0] + 6 * (p[0, 1] + p[1, 0]) - 2 * (p[0, 3] + p[3, 0]) + 3 * (p[3, 1] + p[1, 3]) - p[3, 3]) / 9;
                p[1, 2] = (-4 * p[0, 3] + 6 * (p[0, 2] + p[1, 3]) - 2 * (p[0, 0] + p[3, 3]) + 3 * (p[3, 2] + p[1, 0]) - p[3, 0]) / 9;
                p[2, 1] = (-4 * p[3, 0] + 6 * (p[3, 1] + p[2, 0]) - 2 * (p[3, 3] + p[0, 0]) + 3 * (p[0, 1] + p[2, 3]) - p[0, 3]) / 9;
                p[2, 2] = (-4 * p[3, 3] + 6 * (p[3, 2] + p[2, 3]) - 2 * (p[3, 0] + p[0, 3]) + 3 * (p[0, 2] + p[2, 0]) - p[0, 0]) / 9;
            }

            void Patch(double[,] px, double[,] py, Vertex[] c)
            {
                double lx = double.MaxValue, ly = double.MaxValue, hx = double.MinValue, hy = double.MinValue;
                for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) { lx = Math.Min(lx, px[i, j]); hx = Math.Max(hx, px[i, j]); ly = Math.Min(ly, py[i, j]); hy = Math.Max(hy, py[i, j]); }
                if (hx < 0 || hy < 0 || lx > bmp.W || ly > bmp.H) return;
                int n = (int)Math.Max(4, Math.Min(40, Math.Max(hx - lx, hy - ly) / 6));
                Vertex[] prev = null; var w = new double[4];
                for (int i = 0; i <= n; i++)
                {
                    double u = (double)i / n; double[] bu = Bern(u); var row = new Vertex[n + 1];
                    for (int j = 0; j <= n; j++)
                    {
                        double v = (double)j / n; double[] bv = Bern(v); double x = 0, y = 0;
                        for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) { double k = bu[a] * bv[b]; x += k * px[a, b]; y += k * py[a, b]; }
                        // Colours belong to the corners (0,0) (0,3) (3,3) (3,0).
                        w[0] = (1 - u) * (1 - v); w[1] = (1 - u) * v; w[2] = u * v; w[3] = u * (1 - v);
                        row[j].X = x; row[j].Y = y;
                        for (int k = 0; k < 4; k++) { row[j].C0 += w[k] * c[k].C0; row[j].C1 += w[k] * c[k].C1; row[j].C2 += w[k] * c[k].C2; }
                    }
                    if (prev != null) for (int j = 0; j < n; j++) { Triangle(prev[j], prev[j + 1], row[j]); Triangle(prev[j + 1], row[j + 1], row[j]); }
                    prev = row;
                }
            }

            static double[] Bern(double t) { double u = 1 - t; return new[] { u * u * u, 3 * u * u * t, 3 * u * t * t, t * t * t }; }

            void Triangle(Vertex a, Vertex b, Vertex c)
            {
                double det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (Math.Abs(det) < 1e-9 || double.IsNaN(det)) return;
                int y0 = (int)Math.Max(0, Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - 0.5)), y1 = (int)Math.Min(bmp.H - 1, Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))));
                int x0 = (int)Math.Max(0, Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)) - 0.5)), x1 = (int)Math.Min(bmp.W - 1, Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))));
                const double e = -1e-3;
                // Slightly enlarged so that neighbouring triangles leave no gaps.
                double k1 = (c.Y - a.Y) / det, k2 = -(c.X - a.X) / det, k3 = -(b.Y - a.Y) / det, k4 = (b.X - a.X) / det;
                for (int y = y0; y <= y1; y++)
                {
                    int o = y * bmp.W;
                    for (int x = x0; x <= x1; x++)
                    {
                        double dx = x + 0.5 - a.X, dy = y + 0.5 - a.Y, u = dx * k1 + dy * k2, v = dx * k3 + dy * k4, w = 1 - u - v;
                        if (u < e || v < e || w < e) continue;
                        double c0 = w * a.C0 + u * b.C0 + v * c.C0;
                        if (ramp != null) { int i = (int)(c0 + 0.5); bmp.P[o + x] = ramp[i < 0 ? 0 : i > 1023 ? 1023 : i]; continue; }
                        double c1 = w * a.C1 + u * b.C1 + v * c.C1, c2 = w * a.C2 + u * b.C2 + v * c.C2;
                        bmp.P[o + x] = 0xFF000000 | (Q(c0) << 16) | (Q(c1) << 8) | Q(c2);
                    }
                }
            }

            static uint Q(double v) { return v <= 0 ? 0u : v >= 255 ? 255u : (uint)(v + 0.5); }
        }
    }
}
