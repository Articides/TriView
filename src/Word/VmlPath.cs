using System;
using System.Collections.Generic;
using System.Windows;

namespace TriView.Word
{
    /// <summary>Paths of old Office shapes: single letter commands, numbers and references to formulas.</summary>
    static class VmlPath
    {
        public static void Read(string path, El shape, El type, double w, double h, ShapeOutline o)
        {
            string size = shape.A("coordsize") ?? (type == null ? null : type.A("coordsize")) ?? "1000,1000", origin = shape.A("coordorigin") ?? (type == null ? null : type.A("coordorigin")) ?? "0,0"; string[] z = size.Split(','), q = origin.Split(',');
            double cw = Num.Parse(z[0], 1000), ch = z.Length > 1 ? Num.Parse(z[1], 1000) : 1000, ox = Num.Parse(q[0], 0), oy = q.Length > 1 ? Num.Parse(q[1], 0) : 0, sx = w / Math.Max(1e-9, cw), sy = h / Math.Max(1e-9, ch);
            double[] g = Formulas(shape, type, w, h, cw, ch); var p = new ShapePath(); double cx = 0, cy = 0; int i = 0; string cmd = ""; var n = new List<double>(); Func<double, double> X = v => (v - ox) * sx, Y = v => (v - oy) * sy; bool open = false;
            Action run = delegate
            {
                switch (cmd)
                {
                    case "m": for (int k = 0; k + 1 < Math.Max(2, n.Count); k += 2) { cx = At(n, k); cy = At(n, k + 1); if (k == 0) p.P.MoveTo(X(cx), Y(cy)); else p.P.LineTo(X(cx), Y(cy)); } open = true; break;
                    case "t": cx += At(n, 0); cy += At(n, 1); p.P.MoveTo(X(cx), Y(cy)); open = true; break;
                    case "l": for (int k = 0; k + 1 < n.Count + 1 && k < n.Count; k += 2) { cx = At(n, k); cy = At(n, k + 1); p.P.LineTo(X(cx), Y(cy)); } break;
                    case "r": for (int k = 0; k < n.Count; k += 2) { cx += At(n, k); cy += At(n, k + 1); p.P.LineTo(X(cx), Y(cy)); } break;
                    case "c": for (int k = 0; k < n.Count; k += 6) { p.P.CurveTo(X(At(n, k)), Y(At(n, k + 1)), X(At(n, k + 2)), Y(At(n, k + 3)), X(At(n, k + 4)), Y(At(n, k + 5))); cx = At(n, k + 4); cy = At(n, k + 5); } break;
                    case "v": for (int k = 0; k < n.Count; k += 6) { p.P.CurveTo(X(cx + At(n, k)), Y(cy + At(n, k + 1)), X(cx + At(n, k + 2)), Y(cy + At(n, k + 3)), X(cx + At(n, k + 4)), Y(cy + At(n, k + 5))); cx += At(n, k + 4); cy += At(n, k + 5); } break;
                    case "x": p.P.ClosePath(); break;
                    case "e": if (open && !p.P.IsEmpty) o.Paths.Add(p); p = new ShapePath(); open = false; break;
                    case "nf": p.Fill = "none"; break;
                    case "ns": p.Stroke = false; break;
                    case "qx": case "qy":
                        for (int k = 0; k < n.Count; k += 2)
                        {
                            // A quarter of an ellipse that leaves horizontally (qx) or vertically (qy), in turns.
                            double x = At(n, k), y = At(n, k + 1); const double c = 0.5522847498; bool hor = (cmd == "qx") == (k / 2 % 2 == 0);
                            if (hor) p.P.CurveTo(X(cx + (x - cx) * c), Y(cy), X(x), Y(y - (y - cy) * c), X(x), Y(y)); else p.P.CurveTo(X(cx), Y(cy + (y - cy) * c), X(x - (x - cx) * c), Y(y), X(x), Y(y)); cx = x; cy = y;
                        }
                        break;
                    case "at": case "ar": case "wa": case "wr":
                        for (int k = 0; k < n.Count; k += 8)
                        {
                            double l = At(n, k), t = At(n, k + 1), r = At(n, k + 2), b = At(n, k + 3), mx = (l + r) / 2, my = (t + b) / 2, rx = Math.Max(1e-6, Math.Abs(r - l) / 2), ry = Math.Max(1e-6, Math.Abs(b - t) / 2), a0 = Math.Atan2((At(n, k + 5) - my) / ry, (At(n, k + 4) - mx) / rx), a1 = Math.Atan2((At(n, k + 7) - my) / ry, (At(n, k + 6) - mx) / rx);
                            bool clock = cmd[0] == 'w'; if (clock) { while (a1 <= a0 + 1e-9) a1 += 2 * Math.PI; } else while (a1 >= a0 - 1e-9) a1 -= 2 * Math.PI;
                            Arc(p.P, mx, my, rx, ry, a0, a1, X, Y, cmd == "at" || cmd == "wa"); cx = mx + rx * Math.Cos(a1); cy = my + ry * Math.Sin(a1);
                        }
                        break;
                    case "al": case "ae":
                        for (int k = 0; k < n.Count; k += 6) { double mx = At(n, k), my = At(n, k + 1), rx = At(n, k + 2), ry = At(n, k + 3), a0 = -At(n, k + 4) / 65536 * Math.PI / 180, a1 = a0 - At(n, k + 5) / 65536 * Math.PI / 180; Arc(p.P, mx, my, rx, ry, a0, a1, X, Y, cmd == "ae"); cx = mx + rx * Math.Cos(a1); cy = my + ry * Math.Sin(a1); }
                        break;
                }
                n.Clear();
            };
            bool wantValue = false;
            while (i < path.Length)
            {
                char c = path[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == ',') { if (wantValue) n.Add(0); wantValue = true; i++; continue; }
                if (c == '@' || c == '-' || c == '+' || c == '.' || char.IsDigit(c))
                {
                    if (c == '@') { int j = i + 1; while (j < path.Length && char.IsDigit(path[j])) j++; int k; n.Add(int.TryParse(path.Substring(i + 1, j - i - 1), out k) && k < g.Length ? g[k] : 0); i = j; }
                    else { int j = i + 1; while (j < path.Length && (char.IsDigit(path[j]) || path[j] == '.')) j++; n.Add(Num.Parse(path.Substring(i, j - i), 0)); i = j; }
                    wantValue = false; continue;
                }
                if (wantValue) { n.Add(0); wantValue = false; }
                if (cmd.Length > 0) run();
                string two = i + 1 < path.Length ? path.Substring(i, 2) : "";
                if (two == "nf" || two == "ns" || two == "qx" || two == "qy" || two == "qb" || two == "at" || two == "ar" || two == "wa" || two == "wr" || two == "al" || two == "ae" || two == "ha" || two == "hb" || two == "hc" || two == "hd" || two == "he" || two == "hf" || two == "hg" || two == "hh" || two == "hi") { cmd = two; i += 2; } else { cmd = c.ToString(); i++; }
                wantValue = i < path.Length && path[i] == ',';
            }
            if (wantValue) n.Add(0); if (cmd.Length > 0) run(); if (open && !p.P.IsEmpty) o.Paths.Add(p);
            El pe = shape.K("v:path") ?? (type == null ? null : type.K("v:path")); string tr = pe == null ? null : pe.A("textboxrect"); if (tr == null) return;
            string[] v4 = tr.Split(';')[0].Split(','); if (v4.Length < 4) return; var e4 = new double[4]; for (int k = 0; k < 4; k++) { string s = v4[k].Trim(); int f; e4[k] = s.StartsWith("@", StringComparison.Ordinal) ? int.TryParse(s.Substring(1), out f) && f < g.Length ? g[f] : 0 : Num.Parse(s, 0); }
            if (e4[2] > e4[0] && e4[3] > e4[1]) o.Text = new Rect(X(e4[0]), Y(e4[1]), (e4[2] - e4[0]) * sx, (e4[3] - e4[1]) * sy);
        }

        static double At(List<double> n, int i) { return i < n.Count ? n[i] : 0; }

        static void Arc(PathData p, double mx, double my, double rx, double ry, double a0, double a1, Func<double, double> X, Func<double, double> Y, bool join)
        {
            int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(a1 - a0) / (Math.PI / 2) - 1e-6)); double step = (a1 - a0) / n, k = 4.0 / 3 * Math.Tan(step / 4), sx = mx + rx * Math.Cos(a0), sy = my + ry * Math.Sin(a0); if (join && !p.IsEmpty) p.LineTo(X(sx), Y(sy)); else p.MoveTo(X(sx), Y(sy));
            for (int i = 0; i < n; i++)
            {
                double s = a0 + i * step, e = s + step, c0 = Math.Cos(s), s0 = Math.Sin(s), c1 = Math.Cos(e), s1 = Math.Sin(e);
                p.CurveTo(X(mx + rx * (c0 - k * s0)), Y(my + ry * (s0 + k * c0)), X(mx + rx * (c1 + k * s1)), Y(my + ry * (s1 - k * c1)), X(mx + rx * c1), Y(my + ry * s1));
            }
        }

        static double[] Formulas(El shape, El type, double w, double h, double cw, double ch)
        {
            El f = shape.K("v:formulas") ?? (type == null ? null : type.K("v:formulas")); var adj = new double[10]; string own = shape.A("adj"), base0 = type == null ? null : type.A("adj"); if (base0 != null) Fill(adj, base0); if (own != null) Fill(adj, own); if (f == null) return new double[0];
            var r = new List<double>();
            Func<string, double> val = delegate(string s)
            {
                if (s.Length == 0) return 0; if (s[0] == '@') { int k; return int.TryParse(s.Substring(1), out k) && k < r.Count ? r[k] : 0; } if (s[0] == '#') { int k; return int.TryParse(s.Substring(1), out k) && k < 10 ? adj[k] : 0; }
                switch (s) { case "width": return cw; case "height": return ch; case "xcenter": return cw / 2; case "ycenter": return ch / 2; case "pixelWidth": return w; case "pixelHeight": return h; case "emuWidth": return w * 9525; case "emuHeight": return h * 9525; case "emuWidth2": return w * 9525 / 2; case "emuHeight2": return h * 9525 / 2; case "pixelLineWidth": case "lineDrawn": return 1; }
                return Num.Parse(s, 0);
            };
            foreach (El e in f.Ks("v:f"))
            {
                string[] t = e.A("eqn", "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); double a = t.Length > 1 ? val(t[1]) : 0, b = t.Length > 2 ? val(t[2]) : 0, c = t.Length > 3 ? val(t[3]) : 0, v = 0; double rad = Math.PI / 180 / 65536;
                switch (t.Length == 0 ? "" : t[0])
                {
                    case "val": v = a; break; case "sum": v = a + b - c; break; case "prod": v = c == 0 ? 0 : a * b / c; break; case "mid": v = (a + b) / 2; break; case "abs": v = Math.Abs(a); break; case "min": v = Math.Min(a, b); break; case "max": v = Math.Max(a, b); break; case "if": v = a > 0 ? b : c; break;
                    case "mod": v = Math.Sqrt(a * a + b * b + c * c); break; case "atan2": v = Math.Atan2(b, a) / rad; break; case "sin": v = a * Math.Sin(b * rad); break; case "cos": v = a * Math.Cos(b * rad); break; case "cosatan2": v = a * Math.Cos(Math.Atan2(c, b)); break; case "sinatan2": v = a * Math.Sin(Math.Atan2(c, b)); break;
                    case "sqrt": v = Math.Sqrt(Math.Max(0, a)); break; case "sumangle": v = a + b * 65536 - c * 65536; break; case "ellipse": v = b == 0 ? 0 : c * Math.Sqrt(Math.Max(0, 1 - a / b * (a / b))); break; case "tan": v = a * Math.Tan(b * rad); break;
                }
                r.Add(double.IsNaN(v) || double.IsInfinity(v) ? 0 : v);
            }
            return r.ToArray();
        }

        static void Fill(double[] adj, string s) { string[] p = s.Split(','); for (int i = 0; i < p.Length && i < 10; i++) if (p[i].Trim().Length > 0) adj[i] = Num.Parse(p[i].Trim(), 0); }
    }
}
