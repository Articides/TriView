using System;
using System.Windows;

namespace TriView
{
    /// <summary>Where a shape goes: its unturned frame, the rotation about its centre and whether it is mirrored.</summary>
    struct Placement
    {
        public double X, Y, W, H, Rot; public bool FlipH, FlipV;
        public Placement(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; Rot = 0; FlipH = FlipV = false; }
        public Rect Box { get { return new Rect(0, 0, Math.Max(0, W), Math.Max(0, H)); } }

        /// <summary>From the shape's own space, whose origin is its top left corner, to its surroundings.</summary>
        public Mat Shape { get { return Mat.Translate(-W / 2, -H / 2).Mul(Mat.Scale(FlipH ? -1 : 1, FlipV ? -1 : 1)).Mul(Mat.Rotate(Rot)).Mul(Mat.Translate(X + W / 2, Y + H / 2)); } }

        /// <summary>The same for text, which is never mirrored but stands on its head in shapes flipped vertically.</summary>
        public Mat Text { get { return Mat.Translate(-W / 2, -H / 2).Mul(Mat.Rotate(Rot + (FlipV ? 180 : 0))).Mul(Mat.Translate(X + W / 2, Y + H / 2)); } }

        /// <summary>The text area of a mirrored shape, seen from the text.</summary>
        public Rect TextArea(Rect r)
        {
            double x = FlipH != FlipV ? W - r.Right : r.X; return new Rect(x, r.Y, r.Width, r.Height);
        }

        public static Placement Read(El xfrm)
        {
            var p = new Placement(); if (xfrm == null) return p;
            El o = xfrm.K("a:off"), e = xfrm.K("a:ext"); if (o != null) { p.X = Num.Length(o.A("x"), Num.Emu, 0); p.Y = Num.Length(o.A("y"), Num.Emu, 0); } if (e != null) { p.W = Num.Length(e.A("cx"), Num.Emu, 0); p.H = Num.Length(e.A("cy"), Num.Emu, 0); }
            p.Rot = xfrm.Dbl("rot", 0) / 60000; p.FlipH = xfrm.Bool("flipH", false); p.FlipV = xfrm.Bool("flipV", false); return p;
        }
    }

    /// <summary>Coordinate system of a group. Its members are placed one by one, so that text and lines keep their proportions.</summary>
    sealed class GroupFrame
    {
        Mat m = Mat.Identity; double kx = 1, ky = 1, rot; bool fh, fv;

        /// <summary>Position of a member on the page.</summary>
        public Placement Place(Placement c)
        {
            double a = Math.Abs(Math.Sin(c.Rot * Math.PI / 180)); bool across = a > 0.7072; double cx = c.X + c.W / 2, cy = c.Y + c.H / 2, x = m.X(cx, cy), y = m.Y(cx, cy);
            var r = new Placement { W = c.W * (across ? ky : kx), H = c.H * (across ? kx : ky), Rot = (fh != fv ? -c.Rot : c.Rot) + rot, FlipH = c.FlipH != fh, FlipV = c.FlipV != fv }; r.X = x - r.W / 2; r.Y = y - r.H / 2; return r;
        }

        /// <summary>Frame for the members of a group that is itself a member of this one.</summary>
        public GroupFrame Enter(El xfrm)
        {
            Placement own = Placement.Read(xfrm), p = Place(own); El o = xfrm == null ? null : xfrm.K("a:chOff"), e = xfrm == null ? null : xfrm.K("a:chExt"); double ox = own.X, oy = own.Y, w = own.W, h = own.H;
            if (o != null) { ox = Num.Length(o.A("x"), Num.Emu, 0); oy = Num.Length(o.A("y"), Num.Emu, 0); } if (e != null) { w = Num.Length(e.A("cx"), Num.Emu, 0); h = Num.Length(e.A("cy"), Num.Emu, 0); }
            return Within(p, ox, oy, w, h);
        }

        /// <summary>Frame that maps a rectangle of member coordinates to a place on the page.</summary>
        public static GroupFrame Within(Placement p, double ox, double oy, double w, double h)
        {
            var g = new GroupFrame { kx = w > 0 ? p.W / w : 1, ky = h > 0 ? p.H / h : 1, rot = p.Rot, fh = p.FlipH, fv = p.FlipV };
            g.m = Mat.Translate(-(ox + w / 2), -(oy + h / 2)).Mul(Mat.Scale(g.kx * (p.FlipH ? -1 : 1), g.ky * (p.FlipV ? -1 : 1))).Mul(Mat.Rotate(p.Rot)).Mul(Mat.Translate(p.X + p.W / 2, p.Y + p.H / 2)); return g;
        }
    }
}
