using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;

namespace TriView
{
    /// <summary>One outline of a shape with the way it is painted.</summary>
    sealed class ShapePath { public PathData P = new PathData(); public string Fill = "norm"; public bool Stroke = true; }

    /// <summary>Shape geometry evaluated for a certain size. The origin is the shape's top left corner.</summary>
    sealed class ShapeOutline { public List<ShapePath> Paths = new List<ShapePath>(); public Rect Text; }

    /// <summary>
    /// Evaluates shapes that are described by formulas ("guides") and path commands, both the ones
    /// written into files and the predefined ones.
    /// </summary>
    sealed class ShapeGeometry
    {
        readonly Dictionary<string, double> v = new Dictionary<string, double>(); readonly double w, h;

        ShapeGeometry(double w, double h)
        {
            this.w = w; this.h = h; double ss = Math.Min(w, h);
            string[] n = { "l", "t", "r", "b", "w", "h", "hc", "vc", "ss", "ls", "cd2", "cd4", "cd8", "3cd4", "3cd8", "5cd8", "7cd8" };
            double[] x = { 0, 0, w, h, w, h, w / 2, h / 2, ss, Math.Max(w, h), 10800000, 5400000, 2700000, 16200000, 8100000, 13500000, 18900000 };
            for (int i = 0; i < n.Length; i++) v[n[i]] = x[i];
            foreach (int k in new[] { 2, 3, 4, 5, 6, 8, 10, 12, 16, 32 }) { v["wd" + k] = w / k; v["hd" + k] = h / k; v["ssd" + k] = ss / k; }
        }

        double Val(string s)
        {
            double d;
            if (v.TryGetValue(s, out d)) return d;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        static double Deg(double a) { return a / 60000 * Math.PI / 180; }

        double Eval(string f)
        {
            string[] p = f.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (p.Length == 0) return 0;
            double a = p.Length > 1 ? Val(p[1]) : 0, b = p.Length > 2 ? Val(p[2]) : 0, c = p.Length > 3 ? Val(p[3]) : 0, r;
            switch (p[0])
            {
                case "val": r = a; break;
                case "*/": r = c == 0 ? 0 : a * b / c; break;
                case "+-": r = a + b - c; break;
                case "+/": r = c == 0 ? 0 : (a + b) / c; break;
                case "?:": r = a > 0 ? b : c; break;
                case "abs": r = Math.Abs(a); break;
                case "at2": r = Math.Atan2(b, a) * 180 / Math.PI * 60000; break;
                case "cat2": r = a * Math.Cos(Math.Atan2(c, b)); break;
                case "sat2": r = a * Math.Sin(Math.Atan2(c, b)); break;
                case "cos": r = a * Math.Cos(Deg(b)); break;
                case "sin": r = a * Math.Sin(Deg(b)); break;
                case "tan": r = a * Math.Tan(Deg(b)); break;
                case "max": r = Math.Max(a, b); break;
                case "min": r = Math.Min(a, b); break;
                case "mod": r = Math.Sqrt(a * a + b * b + c * c); break;
                case "pin": r = b < a ? a : b > c ? c : b; break;
                case "sqrt": r = Math.Sqrt(Math.Max(0, a)); break;
                default: r = p.Length == 1 ? Val(p[0]) : 0; break;
            }
            return double.IsNaN(r) || double.IsInfinity(r) ? 0 : r;
        }

        void Arc(PathData p, double rx, double ry, double start, double sweep)
        {
            // Angles are those seen from the centre; circles that are squeezed need them converted.
            double a0 = Deg(start), a1 = Deg(start + sweep); rx = Math.Abs(rx); ry = Math.Abs(ry);
            double u0 = Param(a0, rx, ry), u1 = Param(a1, rx, ry); while (sweep > 0 && u1 < u0 - 1e-9) u1 += 2 * Math.PI; while (sweep < 0 && u1 > u0 + 1e-9) u1 -= 2 * Math.PI;
            if (Math.Abs(sweep) >= 21600000 - 1) u1 = u0 + Math.Sign(sweep) * 2 * Math.PI;
            double cx = p.CurX - rx * Math.Cos(u0), cy = p.CurY - ry * Math.Sin(u0); int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(u1 - u0) / (Math.PI / 2) - 1e-6)); double step = (u1 - u0) / n, k = 4.0 / 3 * Math.Tan(step / 4);
            for (int i = 0; i < n; i++)
            {
                double s = u0 + i * step, e = s + step, c0 = Math.Cos(s), s0 = Math.Sin(s), c1 = Math.Cos(e), s1 = Math.Sin(e);
                p.CurveTo(cx + rx * (c0 - k * s0), cy + ry * (s0 + k * c0), cx + rx * (c1 + k * s1), cy + ry * (s1 - k * c1), cx + rx * c1, cy + ry * s1);
            }
        }

        static double Param(double a, double rx, double ry)
        {
            double turns = Math.Floor(a / (2 * Math.PI) + 1e-12) * 2 * Math.PI, r = a - turns, u = Math.Atan2(rx * Math.Sin(r), ry * Math.Cos(r)); if (u < -1e-12) u += 2 * Math.PI;
            return u + turns;
        }

        // ------------------------------------------------------------------ geometry written into the file

        static ShapeOutline Custom(El g, double w, double h)
        {
            var s = new ShapeGeometry(w, h); var o = new ShapeOutline { Text = new Rect(0, 0, w, h) };
            foreach (string list in new[] { "a:avLst", "a:gdLst" }) { El l = g.K(list); if (l != null) foreach (El e in l.Ks("a:gd")) if (e.A("name") != null) s.v[e.A("name")] = s.Eval(e.A("fmla", "")); }
            El rc = g.K("a:rect"); if (rc != null) o.Text = s.RectOf(rc.A("l", "l"), rc.A("t", "t"), rc.A("r", "r"), rc.A("b", "b"));
            El paths = g.K("a:pathLst"); if (paths == null) return o;
            foreach (El pe in paths.Ks("a:path"))
            {
                double pw = pe.Dbl("w", 0), ph = pe.Dbl("h", 0), sx = pw > 0 ? w / pw : 1, sy = ph > 0 ? h / ph : 1; bool scaled = pw > 0 || ph > 0;
                // Without a coordinate system of its own the path uses EMU, like the guides do.
                double emu = scaled ? 1 : 1;
                var sp = new ShapePath { Fill = pe.A("fill", "norm"), Stroke = pe.Bool("stroke", true) }; PathData p = sp.P;
                foreach (El c in pe.Kids)
                {
                    var pts = new List<Point>(); foreach (El q in c.Ks("a:pt")) pts.Add(new Point(s.Val(q.A("x", "0")) * sx * emu, s.Val(q.A("y", "0")) * sy * emu));
                    switch (c.Name)
                    {
                        case "a:moveTo": if (pts.Count > 0) p.MoveTo(pts[0].X, pts[0].Y); break;
                        case "a:lnTo": if (pts.Count > 0) p.LineTo(pts[0].X, pts[0].Y); break;
                        case "a:cubicBezTo": if (pts.Count > 2) p.CurveTo(pts[0].X, pts[0].Y, pts[1].X, pts[1].Y, pts[2].X, pts[2].Y); break;
                        case "a:quadBezTo": if (pts.Count > 1) p.QuadTo(pts[0].X, pts[0].Y, pts[1].X, pts[1].Y); break;
                        case "a:arcTo": s.Arc(p, s.Val(c.A("wR", "0")) * sx * emu, s.Val(c.A("hR", "0")) * sy * emu, s.Val(c.A("stAng", "0")), s.Val(c.A("swAng", "0"))); break;
                        case "a:close": p.ClosePath(); break;
                    }
                }
                o.Paths.Add(sp);
            }
            return o;
        }

        Rect RectOf(string l, string t, string r, string b)
        {
            double x0 = Val(l), y0 = Val(t), x1 = Val(r), y1 = Val(b);
            if (x1 < x0) { double q = x0; x0 = x1; x1 = q; } if (y1 < y0) { double q = y0; y0 = y1; y1 = q; }
            return new Rect(x0, y0, x1 - x0, y1 - y0);
        }

        // ------------------------------------------------------------------ predefined shapes

        /// <summary>
        /// Geometry of an a:prstGeom or a:custGeom element. Lengths inside geometries are EMU, so the
        /// shape is evaluated in that unit and scaled afterwards.
        /// </summary>
        public static ShapeOutline Make(El g, double w, double h)
        {
            double W = Math.Max(0, w) * 9525, H = Math.Max(0, h) * 9525; ShapeOutline o;
            if (g != null && g.Name == "a:custGeom") o = Custom(g, W, H);
            else o = Preset(g == null ? "rect" : g.A("prst", "rect"), g == null ? null : g.K("a:avLst"), W, H);
            const double k = 1 / 9525.0;
            foreach (ShapePath p in o.Paths) for (int i = 0; i < p.P.PtCount; i++) p.P.Pts[i] *= k;
            o.Text = new Rect(o.Text.X * k, o.Text.Y * k, o.Text.Width * k, o.Text.Height * k);
            return o;
        }

        static ShapeOutline Preset(string name, El av, double w, double h)
        {
            string def = Presets.Get(name) ?? Presets.Get("rect"); string[] part = def.Split('|'); var s = new ShapeGeometry(w, h); var o = new ShapeOutline();
            foreach (string a in part[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) { string[] q = a.Split('='); s.v[q[0]] = double.Parse(q[1], CultureInfo.InvariantCulture); }
            if (av != null)
                foreach (El e in av.Ks("a:gd"))
                {
                    string n = e.A("name"), f = e.A("fmla"); if (n == null || f == null) continue;
                    s.v[n] = s.Eval(f); if (n == "adj" && !s.v.ContainsKey("adj1")) s.v["adj1"] = s.v[n]; if (n == "adj1") s.v["adj"] = s.v[n];
                }
            foreach (string g in part[1].Split(';')) { int c = g.IndexOf(':'); if (c > 0) s.v[g.Substring(0, c).Trim()] = s.Eval(g.Substring(c + 1)); }
            string[] rc = part[2].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); o.Text = rc.Length == 4 ? s.RectOf(rc[0], rc[1], rc[2], rc[3]) : new Rect(0, 0, w, h);
            for (int i = 3; i < part.Length; i++) if (part[i] != "^") o.Paths.Add(s.Path(part[i]));
            if (part[part.Length - 1] == "^")
            {
                o.Text = new Rect(o.Text.X, h - o.Text.Bottom, o.Text.Width, o.Text.Height);
                foreach (ShapePath p in o.Paths) for (int i = 1; i < p.P.PtCount; i += 2) p.P.Pts[i] = h - p.P.Pts[i];
            }
            return o;
        }

        /// <summary>Path commands: M x y, L x y, C (three points), Q (two points), A rx ry start sweep, Z. In front of them may
        /// stand "none", "lighten", "darken" and so on for the filling, "-" for no outline and "@w,h" for a coordinate system.</summary>
        ShapePath Path(string d)
        {
            var sp = new ShapePath(); PathData p = sp.P; string[] t = d.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); double sx = 1, sy = 1;
            for (int i = 0; i < t.Length; )
            {
                string c = t[i++];
                switch (c)
                {
                    case "M": p.MoveTo(Val(t[i]) * sx, Val(t[i + 1]) * sy); i += 2; break;
                    case "L": do { p.LineTo(Val(t[i]) * sx, Val(t[i + 1]) * sy); i += 2; } while (i < t.Length && !IsCommand(t[i])); break;
                    case "C": do { p.CurveTo(Val(t[i]) * sx, Val(t[i + 1]) * sy, Val(t[i + 2]) * sx, Val(t[i + 3]) * sy, Val(t[i + 4]) * sx, Val(t[i + 5]) * sy); i += 6; } while (i < t.Length && !IsCommand(t[i])); break;
                    case "Q": do { p.QuadTo(Val(t[i]) * sx, Val(t[i + 1]) * sy, Val(t[i + 2]) * sx, Val(t[i + 3]) * sy); i += 4; } while (i < t.Length && !IsCommand(t[i])); break;
                    case "A": do { Arc(p, Val(t[i]) * sx, Val(t[i + 1]) * sy, Val(t[i + 2]), Val(t[i + 3])); i += 4; } while (i < t.Length && !IsCommand(t[i])); break;
                    case "Z": p.ClosePath(); break;
                    case "-": sp.Stroke = false; break;
                    default:
                        if (c[0] == '@') { string[] q = c.Substring(1).Split(','); sx = w / double.Parse(q[0], CultureInfo.InvariantCulture); sy = h / double.Parse(q[1], CultureInfo.InvariantCulture); }
                        else sp.Fill = c;
                        break;
                }
            }
            return sp;
        }

        static bool IsCommand(string s) { return s.Length == 1 && "MLCQAZ".IndexOf(s[0]) >= 0; }
    }
}
