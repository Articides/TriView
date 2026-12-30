using System;

namespace TriView
{
    /// <summary>Affine transform using the PDF convention: [x y 1] · M, so A.Mul(B) applies A first.</summary>
    struct Mat
    {
        public double A, B, C, D, E, F;

        public Mat(double a, double b, double c, double d, double e, double f) { A = a; B = b; C = c; D = d; E = e; F = f; }

        public static readonly Mat Identity = new Mat(1, 0, 0, 1, 0, 0);
        public static Mat Translate(double x, double y) { return new Mat(1, 0, 0, 1, x, y); }
        public static Mat Scale(double x, double y) { return new Mat(x, 0, 0, y, 0, 0); }

        public static Mat Rotate(double degrees)
        {
            double r = degrees * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return new Mat(c, s, -s, c, 0, 0);
        }

        public Mat Mul(Mat o)
        {
            return new Mat(A * o.A + B * o.C, A * o.B + B * o.D, C * o.A + D * o.C, C * o.B + D * o.D, E * o.A + F * o.C + o.E, E * o.B + F * o.D + o.F);
        }

        public double X(double x, double y) { return x * A + y * C + E; }
        public double Y(double x, double y) { return x * B + y * D + F; }
        public double Det { get { return A * D - B * C; } }

        /// <summary>Average length scale of the transform.</summary>
        public double MeanScale { get { return Math.Sqrt(Math.Abs(Det)); } }

        public bool Invert(out Mat inv)
        {
            double d = Det;
            if (Math.Abs(d) < 1e-300 || double.IsNaN(d) || double.IsInfinity(d)) { inv = Identity; return false; }
            inv = new Mat(D / d, -B / d, -C / d, A / d, (C * F - D * E) / d, (B * E - A * F) / d);
            return true;
        }

        /// <summary>Bounding box of a transformed rectangle.</summary>
        public void Bounds(double x0, double y0, double x1, double y1, out double bx0, out double by0, out double bx1, out double by1)
        {
            double ax = X(x0, y0), ay = Y(x0, y0), bx = X(x1, y0), by = Y(x1, y0), cx = X(x0, y1), cy = Y(x0, y1), dx = X(x1, y1), dy = Y(x1, y1);
            bx0 = Math.Min(Math.Min(ax, bx), Math.Min(cx, dx)); bx1 = Math.Max(Math.Max(ax, bx), Math.Max(cx, dx));
            by0 = Math.Min(Math.Min(ay, by), Math.Min(cy, dy)); by1 = Math.Max(Math.Max(ay, by), Math.Max(cy, dy));
        }
    }

    /// <summary>Vector path made of lines and Bézier curves.</summary>
    sealed class PathData
    {
        public const byte Move = 0, Line = 1, Cubic = 2, Close = 3, Quad = 4;

        public byte[] Ops = new byte[16];
        public double[] Pts = new double[32];
        public int OpCount, PtCount;           // PtCount counts doubles, i.e. two per point
        double startX, startY;
        public double CurX, CurY;

        public bool IsEmpty { get { return OpCount == 0; } }

        void Op(byte op, int doubles)
        {
            if (OpCount == Ops.Length) Array.Resize(ref Ops, OpCount * 2);
            Ops[OpCount++] = op;
            if (PtCount + doubles > Pts.Length) Array.Resize(ref Pts, Math.Max(Pts.Length * 2, PtCount + doubles));
        }

        public void MoveTo(double x, double y)
        {
            Op(Move, 2); Pts[PtCount++] = x; Pts[PtCount++] = y;
            CurX = startX = x; CurY = startY = y;
        }

        public void LineTo(double x, double y)
        {
            if (OpCount == 0) { MoveTo(x, y); return; }
            Op(Line, 2); Pts[PtCount++] = x; Pts[PtCount++] = y;
            CurX = x; CurY = y;
        }

        public void CurveTo(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            if (OpCount == 0) MoveTo(x1, y1);
            Op(Cubic, 6);
            Pts[PtCount++] = x1; Pts[PtCount++] = y1; Pts[PtCount++] = x2; Pts[PtCount++] = y2; Pts[PtCount++] = x3; Pts[PtCount++] = y3;
            CurX = x3; CurY = y3;
        }

        public void QuadTo(double x1, double y1, double x2, double y2)
        {
            if (OpCount == 0) MoveTo(x1, y1);
            Op(Quad, 4);
            Pts[PtCount++] = x1; Pts[PtCount++] = y1; Pts[PtCount++] = x2; Pts[PtCount++] = y2;
            CurX = x2; CurY = y2;
        }

        public void ClosePath()
        {
            if (OpCount == 0 || Ops[OpCount - 1] == Close) return;
            Op(Close, 0);
            CurX = startX; CurY = startY;
        }

        public void Rect(double x, double y, double w, double h)
        {
            MoveTo(x, y); LineTo(x + w, y); LineTo(x + w, y + h); LineTo(x, y + h); ClosePath();
        }

        public void Ellipse(double cx, double cy, double rx, double ry)
        {
            const double k = 0.5522847498307936;
            MoveTo(cx + rx, cy);
            CurveTo(cx + rx, cy + k * ry, cx + k * rx, cy + ry, cx, cy + ry);
            CurveTo(cx - k * rx, cy + ry, cx - rx, cy + k * ry, cx - rx, cy);
            CurveTo(cx - rx, cy - k * ry, cx - k * rx, cy - ry, cx, cy - ry);
            CurveTo(cx + k * rx, cy - ry, cx + rx, cy - k * ry, cx + rx, cy);
            ClosePath();
        }

        public void Append(PathData o, Mat m)
        {
            int p = 0;
            for (int i = 0; i < o.OpCount; i++)
            {
                double[] q = o.Pts;
                switch (o.Ops[i])
                {
                    case Move: MoveTo(m.X(q[p], q[p + 1]), m.Y(q[p], q[p + 1])); p += 2; break;
                    case Line: LineTo(m.X(q[p], q[p + 1]), m.Y(q[p], q[p + 1])); p += 2; break;
                    case Quad:
                        QuadTo(m.X(q[p], q[p + 1]), m.Y(q[p], q[p + 1]), m.X(q[p + 2], q[p + 3]), m.Y(q[p + 2], q[p + 3])); p += 4; break;
                    case Cubic:
                        CurveTo(m.X(q[p], q[p + 1]), m.Y(q[p], q[p + 1]), m.X(q[p + 2], q[p + 3]), m.Y(q[p + 2], q[p + 3]), m.X(q[p + 4], q[p + 5]), m.Y(q[p + 4], q[p + 5])); p += 6; break;
                    default: ClosePath(); break;
                }
            }
        }

        public PathData Transform(Mat m) { var r = new PathData(); r.Append(this, m); return r; }

        /// <summary>Bounding box of all control points. False when the path is empty.</summary>
        public bool Bounds(out double x0, out double y0, out double x1, out double y1)
        {
            x0 = y0 = double.MaxValue; x1 = y1 = double.MinValue;
            for (int i = 0; i < PtCount; i += 2)
            {
                double x = Pts[i], y = Pts[i + 1];
                if (x < x0) x0 = x; if (x > x1) x1 = x;
                if (y < y0) y0 = y; if (y > y1) y1 = y;
            }
            return PtCount > 0;
        }
    }
}
