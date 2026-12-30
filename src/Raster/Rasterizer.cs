using System;

namespace TriView
{
    /// <summary>A path reduced to straight line segments.</summary>
    sealed class FlatPath
    {
        public double[] X = new double[256], Y = new double[256];
        public int N;
        public int[] Start = new int[16];
        public bool[] Closed = new bool[16];
        public int Contours;

        public void Clear() { N = 0; Contours = 0; }

        public void Begin()
        {
            if (Contours > 0 && Start[Contours - 1] == N) { Closed[Contours - 1] = false; return; }
            if (Contours == Start.Length) { Array.Resize(ref Start, Contours * 2); Array.Resize(ref Closed, Contours * 2); }
            Start[Contours] = N; Closed[Contours++] = false;
        }

        public void Add(double x, double y)
        {
            if (N == X.Length) { Array.Resize(ref X, N * 2); Array.Resize(ref Y, N * 2); }
            X[N] = x; Y[N++] = y;
        }

        public int End(int contour) { return contour + 1 < Contours ? Start[contour + 1] : N; }

        static int Steps(double dd, double k, double tol)
        {
            double n = Math.Ceiling(Math.Sqrt(k * dd / tol));
            return n < 1 || double.IsNaN(n) ? 1 : n > 256 ? 256 : (int)n;
        }

        /// <summary>Appends a path, transformed by m, with curves split until they are within tol of the true shape.</summary>
        public void Append(PathData p, Mat m, double tol)
        {
            int k = 0; double[] q = p.Pts;
            double cx = 0, cy = 0, sx = 0, sy = 0; bool open = false;
            for (int i = 0; i < p.OpCount; i++)
            {
                byte op = p.Ops[i];
                if (op == PathData.Move)
                {
                    cx = sx = m.X(q[k], q[k + 1]); cy = sy = m.Y(q[k], q[k + 1]); k += 2;
                    Begin(); Add(cx, cy); open = true;
                    continue;
                }
                if (op == PathData.Close)
                {
                    if (open) Closed[Contours - 1] = true;
                    cx = sx; cy = sy; open = false;
                    continue;
                }
                if (!open) { Begin(); Add(cx, cy); open = true; }
                if (op == PathData.Line)
                {
                    cx = m.X(q[k], q[k + 1]); cy = m.Y(q[k], q[k + 1]); k += 2;
                    Add(cx, cy);
                }
                else if (op == PathData.Quad)
                {
                    double x1 = m.X(q[k], q[k + 1]), y1 = m.Y(q[k], q[k + 1]), x2 = m.X(q[k + 2], q[k + 3]), y2 = m.Y(q[k + 2], q[k + 3]); k += 4;
                    double ax = cx - 2 * x1 + x2, ay = cy - 2 * y1 + y2;
                    int n = Steps(Math.Sqrt(ax * ax + ay * ay), 0.25, tol);
                    for (int s = 1; s < n; s++)
                    {
                        double t = (double)s / n, u = 1 - t;
                        Add(u * u * cx + 2 * u * t * x1 + t * t * x2, u * u * cy + 2 * u * t * y1 + t * t * y2);
                    }
                    Add(x2, y2); cx = x2; cy = y2;
                }
                else
                {
                    double x1 = m.X(q[k], q[k + 1]), y1 = m.Y(q[k], q[k + 1]), x2 = m.X(q[k + 2], q[k + 3]), y2 = m.Y(q[k + 2], q[k + 3]), x3 = m.X(q[k + 4], q[k + 5]), y3 = m.Y(q[k + 4], q[k + 5]); k += 6;
                    double ax = cx - 2 * x1 + x2, ay = cy - 2 * y1 + y2, bx = x1 - 2 * x2 + x3, by = y1 - 2 * y2 + y3;
                    int n = Steps(Math.Sqrt(Math.Max(ax * ax + ay * ay, bx * bx + by * by)), 0.75, tol);
                    for (int s = 1; s < n; s++)
                    {
                        double t = (double)s / n, u = 1 - t, a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t;
                        Add(a * cx + b * x1 + c * x2 + d * x3, a * cy + b * y1 + c * y2 + d * y3);
                    }
                    Add(x3, y3); cx = x3; cy = y3;
                }
            }
        }

        /// <summary>
        /// True when every contour is an axis aligned rectangle. Used to snap such shapes to whole
        /// pixels so table rules and adjoining cells neither blur nor show hairline gaps.
        /// </summary>
        public bool AllRects()
        {
            if (Contours == 0 || Contours > 4096) return false;
            const double e = 0.01;
            for (int c = 0; c < Contours; c++)
            {
                int s = Start[c], n = End(c) - s;
                if (n == 5 && Math.Abs(X[s] - X[s + 4]) < e && Math.Abs(Y[s] - Y[s + 4]) < e) n = 4;
                if (n != 4) return false;
                bool h = Math.Abs(Y[s] - Y[s + 1]) < e && Math.Abs(X[s + 1] - X[s + 2]) < e && Math.Abs(Y[s + 2] - Y[s + 3]) < e && Math.Abs(X[s + 3] - X[s]) < e;
                bool v = Math.Abs(X[s] - X[s + 1]) < e && Math.Abs(Y[s + 1] - Y[s + 2]) < e && Math.Abs(X[s + 2] - X[s + 3]) < e && Math.Abs(Y[s + 3] - Y[s]) < e;
                if (!h && !v) return false;
            }
            return true;
        }

        static void Snap(ref double a, ref double b)
        {
            double lo = Math.Min(a, b), hi = Math.Max(a, b);
            double l = Math.Floor(lo + 0.5), h = Math.Floor(hi + 0.5);
            if (h <= l) { l = Math.Floor((lo + hi) / 2); h = l + 1; }
            if (a <= b) { a = l; b = h; } else { a = h; b = l; }
        }

        public void SnapRects()
        {
            for (int c = 0; c < Contours; c++)
            {
                int s = Start[c], n = End(c) - s;
                double x0 = X[s], y0 = Y[s], x1 = X[s + 2], y1 = Y[s + 2];
                bool h = Math.Abs(Y[s] - Y[s + 1]) < 0.01 && Math.Abs(X[s + 1] - X[s + 2]) < 0.01;
                Snap(ref x0, ref x1); Snap(ref y0, ref y1);
                X[s] = x0; Y[s] = y0; X[s + 2] = x1; Y[s + 2] = y1;
                if (h) { X[s + 1] = x1; Y[s + 1] = y0; X[s + 3] = x0; Y[s + 3] = y1; }
                else { X[s + 1] = x0; Y[s + 1] = y1; X[s + 3] = x1; Y[s + 3] = y0; }
                if (n == 5) { X[s + 4] = x0; Y[s + 4] = y0; }
            }
        }
    }

    interface IRowSink
    {
        /// <summary>Coverage for pixels x0..x1 of row y; cov[off] belongs to x0. The sink may overwrite the values.</summary>
        void Row(int y, int x0, int x1, byte[] cov, int off);
    }

    /// <summary>Exact-area anti-aliased polygon scan converter.</summary>
    sealed class Rasterizer
    {
        struct Edge { public double X0, Y0, Y1, Slope; public float Dir; public int Next; }

        const int BlockShift = 5, Block = 1 << BlockShift;

        Edge[] edges = new Edge[512]; int count;
        int[] head = new int[0], active = new int[64];
        float[] acc = new float[0]; byte[] cov = new byte[0]; bool[] touched = new bool[0];
        int w, h;

        void Push(double x0, double y0, double x1, double y1, float dir)
        {
            if (y1 <= y0) return;
            if (count == edges.Length) Array.Resize(ref edges, count * 2);
            int r = (int)y0;
            if (r >= h) return;
            edges[count].X0 = x0; edges[count].Y0 = y0; edges[count].Y1 = y1;
            edges[count].Slope = (x1 - x0) / (y1 - y0); edges[count].Dir = dir;
            edges[count].Next = head[r];
            head[r] = count++;
        }

        void AddEdge(double x0, double y0, double x1, double y1)
        {
            if (y0 == y1) return;
            float dir = 1;
            if (y0 > y1) { double t = x0; x0 = x1; x1 = t; t = y0; y0 = y1; y1 = t; dir = -1; }
            if (y1 <= 0 || y0 >= h) return;
            double s = (x1 - x0) / (y1 - y0);
            if (y1 > h) { x1 = x0 + s * (h - y0); y1 = h; }
            if (y0 < 0) { x0 -= s * y0; y0 = 0; }
            if (x0 >= w && x1 >= w) return;                                  // nothing to the right of the window matters
            if (x0 <= 0 && x1 <= 0) { Push(0, y0, 0, y1, dir); return; }     // everything to the left counts at the border
            if (x0 < 0) { double yc = y0 - x0 / s; Push(0, y0, 0, yc, dir); x0 = 0; y0 = yc; }
            else if (x1 < 0) { double yc = y0 - x0 / s; Push(0, yc, 0, y1, dir); x1 = 0; y1 = yc; }
            if (x0 > w) { y0 = y0 + (w - x0) / s; x0 = w; }
            else if (x1 > w) { y1 = y0 + (w - x0) / s; x1 = w; }
            Push(x0, y0, x1, y1, dir);
        }

        /// <summary>Adds the signed area to the right of a segment that lies inside one pixel row.</summary>
        void Accumulate(double xa, double xb, float d)
        {
            if (xa > xb) { double t = xa; xa = xb; xb = t; }
            if (xa < 0) xa = 0; else if (xa > w) xa = w;
            if (xb < xa) xb = xa; else if (xb > w) xb = w;
            int i0 = (int)xa;
            int i1 = (int)xb; if (i1 < xb) i1++;                             // ceiling
            touched[i0 >> BlockShift] = true;
            if (i1 <= i0 + 1)
            {
                float f = (float)((xa + xb) * 0.5 - i0);
                acc[i0] += d - d * f;
                acc[i0 + 1] += d * f;
                touched[(i0 + 1) >> BlockShift] = true;
                return;
            }
            double s = 1 / (xb - xa), fa = xa - i0, fb = xb - i1 + 1;
            double a0 = 0.5 * s * (1 - fa) * (1 - fa), am = 0.5 * s * fb * fb;
            acc[i0] += (float)(d * a0);
            if (i1 == i0 + 2) acc[i0 + 1] += (float)(d * (1 - a0 - am));
            else
            {
                double a1 = s * (1.5 - fa);
                acc[i0 + 1] += (float)(d * (a1 - a0));
                float ds = (float)(d * s);
                for (int i = i0 + 2; i < i1 - 1; i++) acc[i] += ds;
                double a2 = a1 + (i1 - i0 - 3) * s;
                acc[i1 - 1] += (float)(d * (1 - a2 - am));
            }
            acc[i1] += (float)(d * am);
            for (int b = (i0 >> BlockShift) + 1; b <= i1 >> BlockShift; b++) touched[b] = true;
        }

        static byte Cover(float run, bool evenOdd)
        {
            if (run < 0) run = -run;
            if (evenOdd)
            {
                run -= 2 * (float)Math.Floor(run * 0.5f);
                if (run > 1) run = 2 - run;
            }
            int v = (int)(run * 255 + 0.5f);
            return (byte)(v > 255 ? 255 : v);
        }

        /// <summary>Scan converts a path; every contour is treated as closed. The clip window is in pixels.</summary>
        public void Fill(FlatPath p, bool evenOdd, int cx0, int cy0, int cx1, int cy1, IRowSink sink)
        {
            if (p.N < 2) return;
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int i = 0; i < p.N; i++)
            {
                double x = p.X[i], y = p.Y[i];
                if (!(x > -1e8 && x < 1e8 && y > -1e8 && y < 1e8))
                {
                    p.X[i] = x = double.IsNaN(x) ? 0 : Math.Max(-1e8, Math.Min(1e8, x));
                    p.Y[i] = y = double.IsNaN(y) ? 0 : Math.Max(-1e8, Math.Min(1e8, y));
                }
                if (x < minX) minX = x; if (x > maxX) maxX = x;
                if (y < minY) minY = y; if (y > maxY) maxY = y;
            }
            int wx0 = Math.Max(cx0, (int)Math.Floor(minX)), wy0 = Math.Max(cy0, (int)Math.Floor(minY));
            int wx1 = Math.Min(cx1, (int)Math.Ceiling(maxX)), wy1 = Math.Min(cy1, (int)Math.Ceiling(maxY));
            w = wx1 - wx0; h = wy1 - wy0;
            if (w <= 0 || h <= 0) return;

            if (head.Length < h) head = new int[Math.Max(h, 256)];
            for (int i = 0; i < h; i++) head[i] = -1;
            if (acc.Length < w + 4) { acc = new float[Math.Max(w + 4, 512)]; cov = new byte[acc.Length + Block]; touched = new bool[(acc.Length >> BlockShift) + 2]; }
            count = 0;

            for (int c = 0; c < p.Contours; c++)
            {
                int s = p.Start[c], e = p.End(c);
                if (e - s < 2) continue;
                double px = p.X[e - 1] - wx0, py = p.Y[e - 1] - wy0;
                for (int i = s; i < e; i++)
                {
                    double x = p.X[i] - wx0, y = p.Y[i] - wy0;
                    AddEdge(px, py, x, y);
                    px = x; py = y;
                }
            }
            if (count == 0) return;
            if (active.Length < count) active = new int[Math.Max(count, active.Length * 2)];

            int na = 0, blocks = (w + Block - 1) >> BlockShift;
            for (int r = 0; r < h; r++)
            {
                for (int e = head[r]; e >= 0; e = edges[e].Next) active[na++] = e;
                if (na == 0) continue;
                for (int i = 0; i < na; i++)
                {
                    int k = active[i];
                    double y0 = edges[k].Y0, y1 = edges[k].Y1, sl = edges[k].Slope, x0 = edges[k].X0;
                    double ya = y0 > r ? y0 : r, yb = y1 < r + 1 ? y1 : r + 1;
                    if (yb > ya) Accumulate(x0 + (ya - y0) * sl, x0 + (yb - y0) * sl, (float)(yb - ya) * edges[k].Dir);
                    if (y1 <= r + 1) { active[i] = active[--na]; i--; }
                }

                float run = 0; int seg = -1;
                for (int b = 0; b < blocks; b++)
                {
                    int bs = b << BlockShift, be = Math.Min(w, bs + Block);
                    if (!touched[b])
                    {
                        byte c = Cover(run, evenOdd);
                        if (c == 0)
                        {
                            if (seg >= 0) { sink.Row(wy0 + r, wx0 + seg, wx0 + bs, cov, seg); seg = -1; }
                            continue;
                        }
                        if (seg < 0) seg = bs;
                        for (int x = bs; x < be; x++) cov[x] = c;
                        continue;
                    }
                    touched[b] = false;
                    if (seg < 0) seg = bs;
                    for (int x = bs; x < be; x++)
                    {
                        float a = acc[x];
                        if (a != 0) { run += a; acc[x] = 0; }
                        cov[x] = Cover(run, evenOdd);
                    }
                }
                if (seg >= 0) sink.Row(wy0 + r, wx0 + seg, wx0 + w, cov, seg);
                // Contributions that fell just past the right border.
                for (int x = w; x < w + 3 && x < acc.Length; x++) acc[x] = 0;
                for (int b = blocks; b <= (w + 2) >> BlockShift; b++) touched[b] = false;
            }
        }
    }

    /// <summary>Line style for <see cref="Stroker"/>.</summary>
    sealed class StrokeStyle
    {
        public double Width = 1, Miter = 10, DashPhase;
        public int Cap, Join;                    // 0 butt/miter, 1 round, 2 square/bevel
        public double[] Dash;
    }

    /// <summary>Turns stroked paths into polygons for the non-zero fill rule.</summary>
    sealed class Stroker
    {
        readonly FlatPath src = new FlatPath(), dashed = new FlatPath();
        FlatPath dst; Mat pen; double hw; int cap, join; double miter; double arcStep;

        /// <param name="minPixels">Thinnest line to draw, in device pixels.</param>
        public void Stroke(PathData path, Mat m, StrokeStyle st, double minPixels, bool snap, FlatPath output)
        {
            dst = output; dst.Clear(); src.Clear();
            double scale = m.MeanScale;
            if (!(scale > 1e-9) || path.IsEmpty) return;
            double wdev = Math.Max(st.Width * scale, minPixels);
            cap = st.Cap; join = st.Join; miter = st.Miter < 1 ? 1 : st.Miter;

            // With uniform scaling all work happens in pixels; otherwise the pen is an ellipse on
            // screen, so outline in user space and transform the result.
            double la = Math.Sqrt(m.A * m.A + m.B * m.B), lb = Math.Sqrt(m.C * m.C + m.D * m.D);
            bool similar = Math.Abs(la - lb) < 0.001 * (la + lb) && Math.Abs(m.A * m.C + m.B * m.D) < 0.001 * la * lb;
            double unit;                                                     // user space length -> working length
            if (similar) { pen = Mat.Identity; hw = wdev / 2; unit = scale; src.Append(path, m, 0.1); }
            else { pen = m; hw = wdev / 2 / scale; unit = 1; src.Append(path, Mat.Identity, 0.1 / Math.Max(la, lb)); }
            arcStep = Math.Max(0.02, 2 * Math.Acos(Math.Max(0.2, 1 - 0.12 / Math.Max(0.13, similar ? hw : hw * scale))));

            if (similar && snap && wdev < 4 && AxisAligned(src))
            {
                double iw = Math.Max(1, Math.Round(wdev)), off = ((int)iw & 1) != 0 ? 0.5 : 0;
                hw = iw / 2;
                for (int i = 0; i < src.N; i++) { src.X[i] = Math.Round(src.X[i] - off) + off; src.Y[i] = Math.Round(src.Y[i] - off) + off; }
            }

            FlatPath f = src;
            if (st.Dash != null && st.Dash.Length > 0 && MakeDashes(st, unit)) f = dashed;
            for (int c = 0; c < f.Contours; c++) Contour(f, f.Start[c], f.End(c), f.Closed[c]);
        }

        static bool AxisAligned(FlatPath f)
        {
            for (int c = 0; c < f.Contours; c++)
            {
                int s = f.Start[c], e = f.End(c);
                for (int i = s + 1; i < e; i++) if (Math.Abs(f.X[i] - f.X[i - 1]) > 0.02 && Math.Abs(f.Y[i] - f.Y[i - 1]) > 0.02) return false;
                if (f.Closed[c] && Math.Abs(f.X[s] - f.X[e - 1]) > 0.02 && Math.Abs(f.Y[s] - f.Y[e - 1]) > 0.02) return false;
            }
            return true;
        }

        bool MakeDashes(StrokeStyle st, double unit)
        {
            double total = 0; int n = st.Dash.Length;
            foreach (double v in st.Dash) { if (v < 0 || double.IsNaN(v)) return false; total += v; }
            total *= unit;
            if (total < 0.05 / Math.Max(1e-9, unit == 1 ? pen.MeanScale : 1)) return false;          // too fine to see: draw solid
            if ((n & 1) != 0) total *= 2;
            dashed.Clear(); double count = 0;
            for (int c = 0; c < src.Contours; c++)
            {
                int s = src.Start[c], e = src.End(c);
                int segs = src.Closed[c] ? e - s : e - s - 1;
                double length = 0;
                for (int i = 0; i < segs; i++) { int a = s + i, b = s + (i + 1) % (e - s); length += Dist(src, a, b); }
                if (!((count += length / total) < 50000)) return false;

                double phase = st.DashPhase * unit % total; if (phase < 0) phase += total;
                int k = 0;
                while (phase >= st.Dash[k % n] * unit)
                {
                    phase -= st.Dash[k % n] * unit; k++;
                    if (k > 2 * n + 2) break;
                }
                double left = st.Dash[k % n] * unit - phase; bool on = (k & 1) == 0;
                if (on) { dashed.Begin(); dashed.Add(src.X[s], src.Y[s]); }
                for (int i = 0; i < segs; i++)
                {
                    int a = s + i, b = s + (i + 1) % (e - s);
                    double len = Dist(src, a, b), pos = 0;
                    if (len <= 0) continue;
                    double dx = (src.X[b] - src.X[a]) / len, dy = (src.Y[b] - src.Y[a]) / len;
                    int guard = 0;
                    while (len - pos > left && guard++ < 100000)
                    {
                        pos += left;
                        double x = src.X[a] + dx * pos, y = src.Y[a] + dy * pos;
                        if (on) dashed.Add(x, y); else { dashed.Begin(); dashed.Add(x, y); }
                        on = !on; k++; left = st.Dash[k % n] * unit;
                        if (on && left <= 0)
                        {
                            // A zero length dash still paints its caps; nudge it so the direction is known.
                            dashed.Add(x + dx * 1e-4, y + dy * 1e-4); on = false; k++; left = st.Dash[k % n] * unit;
                        }
                    }
                    left -= len - pos;
                    if (on) dashed.Add(src.X[b], src.Y[b]);
                }
            }
            return true;
        }

        static double Dist(FlatPath f, int a, int b)
        {
            double dx = f.X[b] - f.X[a], dy = f.Y[b] - f.Y[a];
            return Math.Sqrt(dx * dx + dy * dy);
        }

        void Emit(double x, double y) { dst.Add(pen.X(x, y), pen.Y(x, y)); }

        void Contour(FlatPath f, int s, int e, bool closed)
        {
            // Drop repeated points first, they have no direction.
            int n = e - s;
            if (n <= 0) return;
            var x = new double[n]; var y = new double[n]; int m = 0;
            for (int i = s; i < e; i++)
            {
                if (m > 0 && Math.Abs(f.X[i] - x[m - 1]) < 1e-9 && Math.Abs(f.Y[i] - y[m - 1]) < 1e-9) continue;
                x[m] = f.X[i]; y[m++] = f.Y[i];
            }
            if (closed && m > 1 && Math.Abs(x[0] - x[m - 1]) < 1e-9 && Math.Abs(y[0] - y[m - 1]) < 1e-9) m--;
            if (m == 1)
            {
                if (cap == 1) { Fan(x[0], y[0], hw, 0, Math.PI * 2); }
                else if (cap == 2 && n > 1) { dst.Begin(); Emit(x[0] - hw, y[0] - hw); Emit(x[0] - hw, y[0] + hw); Emit(x[0] + hw, y[0] + hw); Emit(x[0] + hw, y[0] - hw); }
                return;
            }
            int segs = closed ? m : m - 1;
            var dx = new double[segs]; var dy = new double[segs];
            for (int i = 0; i < segs; i++)
            {
                int j = (i + 1) % m;
                double ex = x[j] - x[i], ey = y[j] - y[i], l = Math.Sqrt(ex * ex + ey * ey);
                dx[i] = ex / l; dy[i] = ey / l;
                double nx = -dy[i] * hw, ny = dx[i] * hw;
                dst.Begin();
                Emit(x[i] + nx, y[i] + ny); Emit(x[j] + nx, y[j] + ny); Emit(x[j] - nx, y[j] - ny); Emit(x[i] - nx, y[i] - ny);
            }
            for (int i = closed ? 0 : 1; i < segs; i++) Join(x[i], y[i], dx[(i + segs - 1) % segs], dy[(i + segs - 1) % segs], dx[i], dy[i]);
            if (!closed)
            {
                Cap(x[0], y[0], -dx[0], -dy[0]);
                Cap(x[m - 1], y[m - 1], dx[segs - 1], dy[segs - 1]);
            }
        }

        void Join(double px, double py, double ax, double ay, double bx, double by)
        {
            double cross = ax * by - ay * bx, dot = ax * bx + ay * by;
            if (Math.Abs(cross) < 1e-6 && dot > 0) return;
            double sgn = cross > 0 ? -1 : 1;                                 // the gap is on the outside of the turn
            double ox0 = -ay * hw * sgn, oy0 = ax * hw * sgn, ox1 = -by * hw * sgn, oy1 = bx * hw * sgn;
            if (cross > 0) { double t = ox0; ox0 = ox1; ox1 = t; t = oy0; oy0 = oy1; oy1 = t; }
            if (join == 1)
            {
                double a0 = Math.Atan2(oy0, ox0), a1 = Math.Atan2(oy1, ox1);
                if (a1 > a0) a1 -= 2 * Math.PI;
                Fan(px, py, hw, a0, a1);
                return;
            }
            dst.Begin();
            Emit(px, py); Emit(px + ox0, py + oy0);
            if (join == 0 && dot > -0.9999 && 1 / Math.Sqrt((1 + dot) / 2) <= miter)
                Emit(px + (ox0 + ox1) / (1 + dot), py + (oy0 + oy1) / (1 + dot));
            Emit(px + ox1, py + oy1);
        }

        void Cap(double px, double py, double dx, double dy)
        {
            if (cap == 0) return;
            double nx = -dy * hw, ny = dx * hw;
            if (cap == 2)
            {
                dst.Begin();
                Emit(px + nx, py + ny); Emit(px + nx + dx * hw, py + ny + dy * hw); Emit(px - nx + dx * hw, py - ny + dy * hw); Emit(px - nx, py - ny);
                return;
            }
            double a = Math.Atan2(ny, nx);
            Fan(px, py, hw, a, a - Math.PI);
        }

        /// <summary>Pie slice from angle a0 to a1 with the same winding direction as the segment quads.</summary>
        void Fan(double cx, double cy, double r, double a0, double a1)
        {
            if (a1 > a0) { double t = a0; a0 = a1; a1 = t; }
            int n = Math.Max(1, (int)Math.Ceiling((a0 - a1) / arcStep));
            dst.Begin();
            if (a0 - a1 < 2 * Math.PI - 1e-6) Emit(cx, cy);
            for (int i = 0; i <= n; i++)
            {
                double a = a0 + (a1 - a0) * i / n;
                Emit(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
            }
        }
    }
}
