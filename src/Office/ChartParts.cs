using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>Numbers or texts of a chart as they were last seen by the program that wrote the file.</summary>
    sealed class ChartData
    {
        public double[] V = new double[0]; public string[] S; public string Format; public List<string[]> Outer;
        public int Count { get { return Math.Max(V.Length, S == null ? 0 : S.Length); } }

        public static ChartData Read(El e)
        {
            if (e == null) return null; El c = null; bool text = false, levels = false;
            foreach (El k in e.Kids)
                switch (k.Name)
                {
                    case "c:numRef": c = k.K("c:numCache"); break; case "c:numLit": c = k; break; case "c:strRef": c = k.K("c:strCache"); text = true; break; case "c:strLit": c = k; text = true; break;
                    case "c:multiLvlStrRef": c = k.K("c:multiLvlStrCache"); text = levels = true; break;
                }
            if (c == null) return null; var r = new ChartData(); El pc = c.K("c:ptCount"); int n = pc == null ? 0 : pc.Int("val", 0); if (n <= 0) foreach (El p in c.All("c:pt")) n = Math.Max(n, p.Int("idx", 0) + 1); n = Math.Max(0, Math.Min(n, 200000));
            if (levels)
            {
                List<El> l = c.List("c:lvl"); r.S = l.Count > 0 ? Texts(l[0], n) : new string[n]; if (l.Count > 1) { r.Outer = new List<string[]>(); for (int i = 1; i < l.Count; i++) r.Outer.Add(Texts(l[i], n)); }
            }
            else if (text) r.S = Texts(c, n);
            else
            {
                El f = c.K("c:formatCode"); r.Format = f == null ? null : f.Text; r.V = new double[n]; for (int i = 0; i < n; i++) r.V[i] = double.NaN;
                foreach (El p in c.Ks("c:pt")) { int i = p.Int("idx", -1); El v = p.K("c:v"); double d; if (i >= 0 && i < n && v != null && Num.TryParse(v.Text, out d)) r.V[i] = d; }
            }
            return r;
        }

        static string[] Texts(El c, int n) { var r = new string[n]; foreach (El p in c.Ks("c:pt")) { int i = p.Int("idx", -1); El v = p.K("c:v"); if (i >= 0 && i < n && v != null) r[i] = v.Text; } return r; }

        /// <summary>The name in a c:tx element: a reference to a cell or a plain value.</summary>
        public static string Name(El tx)
        {
            if (tx == null) return null; El v = tx.K("c:v"); if (v != null) return v.Text; ChartData d = Read(tx); if (d == null || d.S == null) return null; var l = new List<string>(); foreach (string s in d.S) if (!string.IsNullOrEmpty(s)) l.Add(s); return l.Count == 0 ? null : string.Join(" ", l.ToArray());
        }
    }

    sealed class ChartSeries
    {
        public El E; public int Idx, Place; public string Name; public ChartData Cat, Val, X, Size; public ChartGroup G; public readonly Dictionary<int, El> Points = new Dictionary<int, El>();
        /// <summary>Where the values start and end after stacking.</summary>
        public double[] From, To;
        public int Count { get { return Val == null ? 0 : Val.Count; } }
        public double At(int i) { return Val != null && i < Val.V.Length ? Val.V[i] : double.NaN; }
        public ChartSeries(El e, ChartGroup g)
        {
            E = e; G = g; El i = e.K("c:idx"); Idx = i == null ? 0 : i.Int("val", 0); Name = ChartData.Name(e.K("c:tx")); Cat = ChartData.Read(e.K("c:cat")); Val = ChartData.Read(e.K("c:val") ?? e.K("c:yVal")); X = ChartData.Read(e.K("c:xVal")); Size = ChartData.Read(e.K("c:bubbleSize"));
            foreach (El p in e.Ks("c:dPt")) { El k = p.K("c:idx"); if (k != null) Points[k.Int("val", 0)] = p; }
        }
    }

    enum ChartKind { Bar, Line, Area, Pie, Doughnut, Scatter, Bubble, Radar, Stock }

    /// <summary>Series that are drawn in the same way and share their axes.</summary>
    sealed class ChartGroup
    {
        public El E; public ChartKind Kind; public bool Across, Stacked, Percent, Vary, Solid; public readonly List<ChartSeries> S = new List<ChartSeries>(); public ChartAxis Cat, Val; public readonly List<string> Ids = new List<string>();
        public string Get(string name, string fallback) { El k = E.K(name); return k == null ? fallback : k.A("val", fallback); }
        public double Number(string name, double fallback) { return Num.Parse(Get(name, null), fallback); }
        public bool Flag(string name, bool fallback) { El k = E.K(name); return k == null ? fallback : k.Bool("val", true); }
    }

    sealed class ChartAxis
    {
        public El E; public string Id, CrossId, Pos; public ChartAxis Cross; public bool Values, Dates, Deleted, Reverse, Log, Level, Used; public double Base = 10;
        public double Min, Max = 1, Major = 1, Minor; public int Count = 1; public bool Between = true; public string Format; public double P0, P1; public TextFormat Font; public LineSpec Line; public El Labels; public string[] Names; public double[] Days; public double FirstDay, LastDay; public string Unit = "days";
        public List<string[]> Outer; public string Side = "nextTo"; public double Thick; public double Rot; public bool FreeRot = true; public int Skip = 1; public List<double> Ticks = new List<double>();

        public ChartAxis(El e)
        {
            E = e; Id = V("c:axId"); CrossId = V("c:crossAx"); Pos = V("c:axPos") ?? "b"; Values = e.Name == "c:valAx"; Dates = e.Name == "c:dateAx"; El d = e.K("c:delete"); Deleted = d != null && d.Bool("val", true); El sc = e.K("c:scaling"); if (sc != null) { El o = sc.K("c:orientation"); Reverse = o != null && o.A("val") == "maxMin"; El l = sc.K("c:logBase"); if (l != null) { Log = true; Base = Math.Max(1.01, l.Dbl("val", 10)); } }
            Level = Pos == "b" || Pos == "t"; Side = V("c:tickLblPos") ?? "nextTo"; El nf = e.K("c:numFmt"); if (nf != null) Format = nf.Bool("sourceLinked", false) ? null : nf.A("formatCode");
        }

        public string V(string name) { El k = E.K(name); return k == null ? null : k.A("val"); }
        public double Scaling(string name) { El s = E.K("c:scaling"), k = s == null ? null : s.K(name); return k == null ? double.NaN : k.Dbl("val", double.NaN); }

        public double At(double v)
        {
            double t; if (Log) { double a = Math.Log(Math.Max(1e-300, Min), Base), b = Math.Log(Math.Max(1e-300, Max), Base); t = b > a ? (Math.Log(Math.Max(1e-300, v), Base) - a) / (b - a) : 0; } else t = Max > Min ? (v - Min) / (Max - Min) : 0; t = Math.Max(-0.0001, Math.Min(1.0001, t)); if (Reverse) t = 1 - t; return P0 + t * (P1 - P0);
        }

        /// <summary>Middle of a category.</summary>
        public double Middle(double i)
        {
            double t; if (Dates && Days != null) { double span = LastDay - FirstDay; t = Between ? (Steps(DayOf(i)) + 0.5) / (Steps(LastDay) + 1) : span > 0 ? Steps(DayOf(i)) / Math.Max(1e-9, Steps(LastDay)) : 0.5; } else t = Between || Count < 2 ? (i + 0.5) / Math.Max(1, Count) : i / (Count - 1); if (Reverse) t = 1 - t; return P0 + t * (P1 - P0);
        }

        double DayOf(double i) { int k = (int)Math.Floor(i); return k >= 0 && k < Days.Length ? Days[k] : FirstDay; }

        /// <summary>Distance from the first day in units of the axis.</summary>
        public double Steps(double day)
        {
            if (Unit == "days") return Math.Floor(day) - Math.Floor(FirstDay); DateTime a = NumberFormat.ToDate(FirstDay, false), b = NumberFormat.ToDate(day, false); double m = (b.Year - a.Year) * 12 + b.Month - a.Month; return Unit == "months" ? m : b.Year - a.Year;
        }
        public double OnDay(double day) { double t = Between ? (Steps(day) + 0.5) / (Steps(LastDay) + 1) : Steps(day) / Math.Max(1, Steps(LastDay)); if (Reverse) t = 1 - t; return P0 + t * (P1 - P0); }

        /// <summary>Distance between two categories.</summary>
        public double Pitch { get { double n = Dates && Days != null ? Steps(LastDay) + (Between ? 1 : 0) : Between ? Count : Count - 1; return Math.Abs(P1 - P0) / Math.Max(1, n); } }
    }

    /// <summary>A finished piece of text; its origin is the upper left corner.</summary>
    sealed class Caption { public Node N; public double W, H; }
}
