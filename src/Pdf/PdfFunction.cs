using System;
using System.Collections.Generic;

namespace TriView.Pdf
{
    /// <summary>PDF function objects, types 0, 2, 3 and 4 (ISO 32000-1, 7.10).</summary>
    abstract class PdfFunction
    {
        protected double[] Domain, Range;
        public int Inputs, Outputs;

        public static PdfFunction Load(object o) { return Load(o, 0); }

        static PdfFunction Load(object o, int depth)
        {
            var s = o as PdfStream;
            PdfDict d = s != null ? s.Dict : o as PdfDict;
            if (d == null || depth > 8) return null;
            PdfFunction f = null;
            PdfArray dom = d.Arr("Domain"), rng = d.Arr("Range");
            switch (d.Int("FunctionType", -1))
            {
                case 0: if (s != null && dom != null && rng != null) f = new Sampled(s, dom.Count / 2, rng.Count / 2); break;
                case 2: f = new Exponential(d); break;
                case 3:
                    {
                        var st = new Stitching(d);
                        PdfArray fa = d.Arr("Functions");
                        if (fa == null || fa.Count == 0) return null;
                        st.Parts = new PdfFunction[fa.Count];
                        for (int i = 0; i < fa.Count; i++) if ((st.Parts[i] = Load(fa[i], depth + 1)) == null) return null;
                        st.Outputs = st.Parts[0].Outputs;
                        f = st;
                        break;
                    }
                case 4: if (s != null && rng != null) f = new PostScript(s.Decode(), rng.Count / 2); break;
            }
            if (f == null) return null;
            f.Domain = dom == null ? new double[] { 0, 1 } : dom.Numbers();
            f.Range = rng == null ? null : rng.Numbers();
            f.Inputs = f.Domain.Length / 2;
            return f;
        }

        /// <summary>Evaluates the function; x is not modified, y receives <see cref="Outputs"/> values.</summary>
        public void Eval(double[] x, double[] y)
        {
            var c = new double[Inputs];
            for (int i = 0; i < Inputs; i++) c[i] = Clamp(i < x.Length ? x[i] : 0, Domain[2 * i], Domain[2 * i + 1]);
            Run(c, y);
            if (Range != null) for (int i = 0; i < Outputs && 2 * i + 1 < Range.Length && i < y.Length; i++) y[i] = Clamp(y[i], Range[2 * i], Range[2 * i + 1]);
        }

        protected abstract void Run(double[] x, double[] y);

        protected static double Clamp(double v, double lo, double hi) { return double.IsNaN(v) ? lo : v < lo ? lo : v > hi ? hi : v; }
        protected static double Map(double v, double a0, double a1, double b0, double b1) { return a1 == a0 ? b0 : b0 + (v - a0) * (b1 - b0) / (a1 - a0); }

        sealed class Sampled : PdfFunction
        {
            readonly int[] size; readonly double[] encode, decode; readonly float[] samples;

            public Sampled(PdfStream s, int m, int n)
            {
                Outputs = n;
                PdfArray sz = s.Dict.Arr("Size"), en = s.Dict.Arr("Encode"), de = s.Dict.Arr("Decode");
                size = new int[m]; long total = n;
                for (int i = 0; i < m; i++) { size[i] = Math.Max(1, sz == null ? 1 : (int)sz.Num(i, 1)); total *= size[i]; }
                if (total > 50000000) throw new FormatException("function table too large");
                encode = new double[2 * m];
                for (int i = 0; i < m; i++) { encode[2 * i] = en == null ? 0 : en.Num(2 * i, 0); encode[2 * i + 1] = en == null ? size[i] - 1 : en.Num(2 * i + 1, size[i] - 1); }
                decode = de != null ? de.Numbers() : s.Dict.Arr("Range").Numbers();
                int bps = s.Dict.Int("BitsPerSample", 8);
                double max = Math.Pow(2, bps) - 1;
                byte[] d = s.Decode();
                samples = new float[total];
                long bit = 0;
                for (long i = 0; i < total; i++)
                {
                    double v = 0;
                    for (int b = 0; b < bps; )
                    {
                        int p = (int)(bit >> 3), have = 8 - (int)(bit & 7), take = Math.Min(have, bps - b);
                        int by = p < d.Length ? d[p] : 0;
                        v = v * (1 << take) + ((by >> (have - take)) & ((1 << take) - 1));
                        b += take; bit += take;
                    }
                    samples[i] = (float)(v / max);
                }
            }

            protected override void Run(double[] x, double[] y)
            {
                int m = Inputs;
                var lo = new int[m]; var fr = new double[m];
                for (int i = 0; i < m; i++)
                {
                    double e = Clamp(Map(x[i], Domain[2 * i], Domain[2 * i + 1], encode[2 * i], encode[2 * i + 1]), 0, size[i] - 1);
                    lo[i] = Math.Min((int)e, Math.Max(0, size[i] - 2)); fr[i] = e - lo[i];
                }
                for (int j = 0; j < Outputs; j++) y[j] = 0;
                for (int c = 0; c < 1 << m; c++)
                {
                    double w = 1; long idx = 0, stride = 1;
                    for (int i = 0; i < m; i++)
                    {
                        int hi = (c >> i) & 1;
                        w *= hi == 1 ? fr[i] : 1 - fr[i];
                        idx += Math.Min(size[i] - 1, lo[i] + hi) * stride; stride *= size[i];
                    }
                    if (w == 0) continue;
                    for (int j = 0; j < Outputs; j++) y[j] += w * samples[idx * Outputs + j];
                }
                for (int j = 0; j < Outputs; j++) y[j] = decode[2 * j] + y[j] * (decode[2 * j + 1] - decode[2 * j]);
            }
        }

        sealed class Exponential : PdfFunction
        {
            readonly double[] c0, c1; readonly double n;
            public Exponential(PdfDict d)
            {
                PdfArray a = d.Arr("C0"), b = d.Arr("C1");
                c0 = a == null ? new double[] { 0 } : a.Numbers(); c1 = b == null ? new double[] { 1 } : b.Numbers();
                n = d.Num_("N", 1); Outputs = Math.Min(c0.Length, c1.Length);
            }
            protected override void Run(double[] x, double[] y)
            {
                double p = n == 1 ? x[0] : Math.Pow(x[0], n);
                for (int i = 0; i < Outputs; i++) y[i] = c0[i] + p * (c1[i] - c0[i]);
            }
        }

        sealed class Stitching : PdfFunction
        {
            public PdfFunction[] Parts; readonly double[] bounds, encode;
            public Stitching(PdfDict d)
            {
                PdfArray b = d.Arr("Bounds"), e = d.Arr("Encode");
                bounds = b == null ? new double[0] : b.Numbers(); encode = e == null ? new double[0] : e.Numbers();
            }
            protected override void Run(double[] x, double[] y)
            {
                int k = 0, n = Parts.Length;
                while (k < n - 1 && k < bounds.Length && x[0] >= bounds[k]) k++;
                double lo = k == 0 ? Domain[0] : bounds[k - 1], hi = k < bounds.Length && k < n - 1 ? bounds[k] : Domain[1];
                double e0 = 2 * k + 1 < encode.Length ? encode[2 * k] : 0, e1 = 2 * k + 1 < encode.Length ? encode[2 * k + 1] : 1;
                Parts[k].Eval(new[] { Map(x[0], lo, hi, e0, e1) }, y);
            }
        }

        sealed class PostScript : PdfFunction
        {
            readonly List<object> code;             // double, string (operator) or List<object> (procedure)

            public PostScript(byte[] src, int outputs)
            {
                Outputs = outputs;
                var lx = new PdfLexer(src, 0, src.Length);
                while (true)
                {
                    Tk t = lx.Next();
                    if (t == Tk.Eof) throw new FormatException("empty calculator function");
                    if (t == Tk.Kw && lx.S == "{") break;
                }
                code = Block(lx, 0);
            }

            static List<object> Block(PdfLexer lx, int depth)
            {
                var l = new List<object>();
                if (depth > 32) throw new FormatException("calculator function nested too deeply");
                while (true)
                {
                    Tk t = lx.Next();
                    if (t == Tk.Eof) return l;
                    if (t == Tk.Num) l.Add(lx.N);
                    else if (t == Tk.Kw)
                    {
                        if (lx.S == "{") l.Add(Block(lx, depth + 1));
                        else if (lx.S == "}") return l;
                        else l.Add(lx.S);
                    }
                }
            }

            protected override void Run(double[] x, double[] y)
            {
                var st = new double[128]; int sp = 0;
                foreach (double v in x) st[sp++] = v;
                try { Exec(code, st, ref sp); } catch (IndexOutOfRangeException) { }
                for (int i = Outputs - 1; i >= 0; i--) y[i] = sp > 0 ? st[--sp] : 0;
            }

            static double B(bool v) { return v ? 1 : 0; }

            static void Exec(List<object> code, double[] st, ref int sp)
            {
                for (int i = 0; i < code.Count; i++)
                {
                    object o = code[i];
                    if (o is double) { st[sp++] = (double)o; continue; }
                    var block = o as List<object>;
                    if (block != null)
                    {
                        // "{..} if" or "{..} {..} ifelse"
                        if (i + 1 < code.Count && (code[i + 1] as string) == "if") { if (st[--sp] != 0) Exec(block, st, ref sp); i++; }
                        else if (i + 2 < code.Count && (code[i + 2] as string) == "ifelse") { if (st[--sp] != 0) Exec(block, st, ref sp); else Exec((List<object>)code[i + 1], st, ref sp); i += 2; }
                        continue;
                    }
                    double a, b;
                    switch ((string)o)
                    {
                        case "abs": st[sp - 1] = Math.Abs(st[sp - 1]); break;
                        case "add": b = st[--sp]; st[sp - 1] += b; break;
                        case "sub": b = st[--sp]; st[sp - 1] -= b; break;
                        case "mul": b = st[--sp]; st[sp - 1] *= b; break;
                        case "div": b = st[--sp]; st[sp - 1] = b == 0 ? 0 : st[sp - 1] / b; break;
                        case "idiv": b = Math.Truncate(st[--sp]); st[sp - 1] = b == 0 ? 0 : Math.Truncate(Math.Truncate(st[sp - 1]) / b); break;
                        case "mod": b = Math.Truncate(st[--sp]); st[sp - 1] = b == 0 ? 0 : Math.Truncate(st[sp - 1]) % b; break;
                        case "neg": st[sp - 1] = -st[sp - 1]; break;
                        case "ceiling": st[sp - 1] = Math.Ceiling(st[sp - 1]); break;
                        case "floor": st[sp - 1] = Math.Floor(st[sp - 1]); break;
                        case "round": st[sp - 1] = Math.Floor(st[sp - 1] + 0.5); break;
                        case "truncate": case "cvi": st[sp - 1] = Math.Truncate(st[sp - 1]); break;
                        case "cvr": break;
                        case "sqrt": st[sp - 1] = Math.Sqrt(Math.Max(0, st[sp - 1])); break;
                        case "sin": st[sp - 1] = Math.Sin(st[sp - 1] * Math.PI / 180); break;
                        case "cos": st[sp - 1] = Math.Cos(st[sp - 1] * Math.PI / 180); break;
                        case "atan": b = st[--sp]; a = Math.Atan2(st[sp - 1], b) * 180 / Math.PI; st[sp - 1] = a < 0 ? a + 360 : a; break;
                        case "exp": b = st[--sp]; st[sp - 1] = Math.Pow(st[sp - 1], b); break;
                        case "ln": st[sp - 1] = Math.Log(st[sp - 1]); break;
                        case "log": st[sp - 1] = Math.Log10(st[sp - 1]); break;
                        case "eq": b = st[--sp]; st[sp - 1] = B(st[sp - 1] == b); break;
                        case "ne": b = st[--sp]; st[sp - 1] = B(st[sp - 1] != b); break;
                        case "gt": b = st[--sp]; st[sp - 1] = B(st[sp - 1] > b); break;
                        case "ge": b = st[--sp]; st[sp - 1] = B(st[sp - 1] >= b); break;
                        case "lt": b = st[--sp]; st[sp - 1] = B(st[sp - 1] < b); break;
                        case "le": b = st[--sp]; st[sp - 1] = B(st[sp - 1] <= b); break;
                        case "and": b = st[--sp]; st[sp - 1] = (int)st[sp - 1] & (int)b; break;
                        case "or": b = st[--sp]; st[sp - 1] = (int)st[sp - 1] | (int)b; break;
                        case "xor": b = st[--sp]; st[sp - 1] = (int)st[sp - 1] ^ (int)b; break;
                        case "not": st[sp - 1] = st[sp - 1] == 0 ? 1 : st[sp - 1] == 1 ? 0 : ~(int)st[sp - 1]; break;
                        case "bitshift": b = st[--sp]; st[sp - 1] = b >= 0 ? (int)st[sp - 1] << (int)b : (int)st[sp - 1] >> (int)-b; break;
                        case "true": st[sp++] = 1; break;
                        case "false": st[sp++] = 0; break;
                        case "pop": sp--; break;
                        case "exch": a = st[sp - 1]; st[sp - 1] = st[sp - 2]; st[sp - 2] = a; break;
                        case "dup": st[sp] = st[sp - 1]; sp++; break;
                        case "copy": { int n = (int)st[--sp]; for (int k = 0; k < n; k++) st[sp + k] = st[sp - n + k]; sp += n; break; }
                        case "index": { int n = (int)st[sp - 1]; st[sp - 1] = st[sp - 2 - n]; break; }
                        case "roll":
                            {
                                int j = (int)st[--sp], n = (int)st[--sp];
                                if (n <= 0 || n > sp) break;
                                var t = new double[n];
                                for (int k = 0; k < n; k++) t[(((k + j) % n) + n) % n] = st[sp - n + k];
                                Array.Copy(t, 0, st, sp - n, n);
                                break;
                            }
                    }
                }
            }
        }
    }

    /// <summary>Either one function with several outputs or an array of functions with one output each.</summary>
    sealed class FunctionSet
    {
        readonly PdfFunction[] f;
        public readonly int Outputs;
        readonly double[] tmp = new double[64];

        FunctionSet(PdfFunction[] fs) { f = fs; foreach (PdfFunction x in fs) Outputs += x.Outputs; }

        public static FunctionSet Load(object o)
        {
            var a = o as PdfArray;
            var l = new List<PdfFunction>();
            if (a != null) { for (int i = 0; i < a.Count; i++) { PdfFunction x = PdfFunction.Load(a[i]); if (x == null) return null; l.Add(x); } }
            else { PdfFunction x = PdfFunction.Load(o); if (x == null) return null; l.Add(x); }
            return l.Count == 0 ? null : new FunctionSet(l.ToArray());
        }

        public void Eval(double[] x, double[] y)
        {
            int k = 0;
            foreach (PdfFunction fn in f)
            {
                fn.Eval(x, tmp);
                for (int i = 0; i < fn.Outputs && k < y.Length; i++) y[k++] = tmp[i];
            }
        }
    }
}
