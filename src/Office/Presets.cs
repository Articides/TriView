using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace TriView
{
    /// <summary>Definitions of the predefined shapes, see <see cref="ShapeGeometry"/> for the notation.</summary>
    static class Presets
    {
        static Dictionary<string, string> all; static readonly object gate = new object();

        public static IEnumerable<string> Names { get { Load(); return all.Keys; } }

        public static string Get(string name)
        {
            Load(); string s;
            return all.TryGetValue(name, out s) ? s : null;
        }

        static void Load()
        {
            lock (gate)
            {
                if (all != null) return;
                var d = new Dictionary<string, string>();
                using (var r = new StreamReader(typeof(Presets).Assembly.GetManifestResourceStream("presets.txt"), Encoding.UTF8))
                    for (string l = r.ReadLine(); l != null; l = r.ReadLine()) { int i = l.IndexOf('~'); if (i > 0) d[l.Substring(0, i)] = l.Substring(i + 1); }
                d["straightConnector1"] = d["line"];
                Star(d, "star10", 10, 42533, 105146); Star(d, "star12", 12, 37500, 100000); Star(d, "star16", 16, 37500, 100000); Star(d, "star24", 24, 37500, 100000); Star(d, "star32", 32, 37500, 100000);
                Gear(d, "gear6", 6, 15000, 3526); Gear(d, "gear9", 9, 10000, 1763);
                d["ribbon2"] = Flip(d["ribbon"]); d["ellipseRibbon"] = CurvedRibbon(); d["ellipseRibbon2"] = Flip(d["ellipseRibbon"]);
                all = d;
            }
        }

        static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }

        static void Star(Dictionary<string, string> d, string name, int points, int adj, int hf)
        {
            var g = new StringBuilder("a:pin 0 adj 50000;ow:*/ wd2 hf 100000;iw:*/ ow a 50000;ih:*/ hd2 a 50000"); var p = new StringBuilder();
            for (int i = 0; i < 2 * points; i++)
            {
                double ang = (270 + 180.0 * i / points) % 360 * 60000; bool o = i % 2 == 0;
                g.Append(";dx" + i + ":cos " + (o ? "ow " : "iw ") + N(ang) + ";dy" + i + ":sin " + (o ? "hd2 " : "ih ") + N(ang) + ";x" + i + ":+- hc dx" + i + " 0;y" + i + ":+- vc dy" + i + " 0");
                p.Append(i == 0 ? "M " : i == 1 ? " L " : " ").Append("x" + i + " y" + i);
            }
            g.Append(";ex:cos iw 2700000;ey:sin ih 2700000;il:+- hc 0 ex;ir:+- hc ex 0;it:+- vc 0 ey;ib:+- vc ey 0");
            d[name] = "adj=" + adj + " hf=" + hf + "|" + g + "|il it ir ib|" + p + " Z";
        }

        static void Gear(Dictionary<string, string> d, string name, int teeth, int adj1, int adj2)
        {
            // Teeth with slightly sloping sides on a circle.
            var g = new StringBuilder("a1:pin 0 adj1 20000;a2:pin 0 adj2 5358;th:*/ ss a1 100000;rw:+- wd2 0 th;rh:+- hd2 0 th"); var p = new StringBuilder(); double step = 360.0 / teeth, half = step * 0.29;
            for (int i = 0; i < teeth; i++)
            {
                double c = 270 + i * step; double[] at = { c - half, c - half * 0.62, c + half * 0.62, c + half };
                for (int k = 0; k < 4; k++)
                {
                    bool o = k == 1 || k == 2; string n = i + "_" + k; double ang = (at[k] % 360) * 60000;
                    g.Append(";dx" + n + ":cos " + (o ? "wd2 " : "rw ") + N(ang) + ";dy" + n + ":sin " + (o ? "hd2 " : "rh ") + N(ang) + ";x" + n + ":+- hc dx" + n + " 0;y" + n + ":+- vc dy" + n + " 0");
                    if (i == 0 && k == 0) p.Append("M x0_0 y0_0"); else if (k == 0) p.Append(" A rw rh " + N(((c - step + half) % 360) * 60000) + " " + N((step - 2 * half) * 60000)); else p.Append(" L x" + n + " y" + n);
                }
            }
            p.Append(" A rw rh " + N(((270 - step + half) % 360 + 360) % 360 * 60000) + " " + N((step - 2 * half) * 60000) + " Z");
            g.Append(";ex:cos rw 2700000;ey:sin rh 2700000;il:+- hc 0 ex;ir:+- hc ex 0;it:+- vc 0 ey;ib:+- vc ey 0");
            d[name] = "adj1=" + adj1 + " adj2=" + adj2 + "|" + g + "|il it ir ib|" + p;
        }

        static string CurvedRibbon()
        {
            // A banner whose middle part sags like a hanging ribbon.
            const string outline = "M l t Q cx1 ya x5 yb L x5 yc Q hc yd x6 yc L x6 yb Q cx2 ya r t L x10 ym r yn Q cx3 yo x9 yp L x9 yq Q hc b2 x2 yq L x2 yp Q cx4 yo l yn L wd8 ym Z";
            return "adj1=25000 adj2=50000 adj3=12500|a1:pin 0 adj1 100000;a2:pin 25000 adj2 75000;a3:pin 0 adj3 50000;dx2:*/ w a2 200000;x2:+- hc 0 dx2;x9:+- hc dx2 0;x5:+- x2 wd8 0;x6:+- x9 0 wd8;x10:+- r 0 wd8;s:*/ h a3 100000;th:*/ h a1 200000;hh:*/ h 60000 100000;cx1:+/ l x5 2;cx2:+/ x6 r 2;cx3:+/ x9 r 2;cx4:+/ l x2 2;"
                + "ya:*/ s 3 4;yb:*/ s 1 1;yc:+- yb th 0;yd:+- yc s 0;yn:+- hh 0 0;ym:*/ yn 1 2;yo:+- yn ya 0;yp:+- yn yb 0;q1:+- b 0 s;yq:+- q1 0 0;b2:+- b s 0|x2 yc x9 yq|" + outline + "|none " + outline + " M x5 yc L x2 yc x2 yp M x6 yc L x9 yc x9 yp";
        }

        /// <summary>Turns a definition upside down.</summary>
        static string Flip(string def) { return def + "|^"; }
    }
}
