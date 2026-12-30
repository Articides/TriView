using System;
using System.Collections.Generic;

namespace TriView.Pdf
{
    /// <summary>Soft mask from an ExtGState, evaluated when something is painted through it.</summary>
    sealed class SoftMask
    {
        public PdfDict Dict; public Mat Ctm; public PdfDict Resources;
        public AlphaMask Mask; public bool Done;
    }

    sealed class GState
    {
        public Mat Ctm; public Clip Clip;
        public ColorSpace FillCs = ColorSpace.Gray, StrokeCs = ColorSpace.Gray;
        public double[] FillC = { 0 }, StrokeC = { 0 };
        public uint FillRgb, StrokeRgb;
        public object FillPattern, StrokePattern;            // PdfDict or PdfStream when a pattern is selected
        public StrokeStyle Line = new StrokeStyle();         // replaced, never modified
        public PdfFont Font; public double Size, CharSpace, WordSpace, HScale = 1, Leading, Rise; public int TextMode;
        public double FillAlpha = 1, StrokeAlpha = 1; public Blend Blend; public SoftMask Soft;
        public GState Clone() { return (GState)MemberwiseClone(); }
    }

    /// <summary>
    /// Executes content streams (ISO 32000-1, chapters 8, 9 and 11). Marks are painted on a surface,
    /// text is reported to a collector; either one may be missing.
    /// </summary>
    sealed class PdfRenderer
    {
        readonly PdfDocument doc; readonly PdfFile file;
        Surface surf; readonly TextCollector text; readonly Func<bool> cancelled;

        readonly Rasterizer ras = new Rasterizer(); readonly Stroker stroker = new Stroker();
        readonly FlatPath flat = new FlatPath(); readonly FillSink sink = new FillSink();

        GState g; readonly Stack<GState> stack = new Stack<GState>();
        PdfDict res; Mat baseMatrix;                         // CTM at the start of the current page, form or pattern
        PathData path = new PathData(); int pendingClip;     // 1 non-zero, 2 even-odd
        Mat tm, tlm; PathData textClip;
        int depth; bool fixedColor;                          // colour operators are ignored (uncoloured patterns, d1 glyphs)
        int hidden; readonly Stack<int> marks = new Stack<int>();   // optional content nesting; 1 = hides, 2 = ActualText, 0 = other
        readonly HashSet<int> active;

        const int MaxDepth = 24;

        /// <summary>
        /// Whether nested content is left out. A small file can make the work multiply with every level, by using
        /// a form twice in the next one and so on. Real pages stay far below these numbers.
        /// </summary>
        bool TooMuch() { return depth >= MaxDepth || depth >= 8 && ++doc.DeepRuns > 2000 || depth >= 3 && ++doc.NestedRuns > 300000; }

        public PdfRenderer(PdfDocument d, Surface target, TextCollector collector, Func<bool> cancel)
            : this(d, target, collector, cancel, new HashSet<int>(), 0) { }

        PdfRenderer(PdfDocument d, Surface target, TextCollector collector, Func<bool> cancel, HashSet<int> open, int nesting)
        {
            doc = d; file = d.File; surf = target; text = collector; cancelled = cancel; active = open; depth = nesting;
        }

        GState Fresh(Mat ctm, Clip clip) { return new GState { Ctm = ctm, Clip = clip }; }

        public void RunPage(byte[] content, PdfDict resources, Mat ctm, Clip clip) { RunPage(content, resources, ctm, clip, Blend.Normal); }

        public void RunPage(byte[] content, PdfDict resources, Mat ctm, Clip clip, Blend blend)
        {
            g = Fresh(ctm, clip); g.Blend = blend; baseMatrix = ctm; res = resources; stack.Clear();
            Run(content);
        }

        /// <summary>Draws a single form XObject, used for annotation appearances.</summary>
        public void RunForm(PdfStream form, Mat ctm, Clip clip, Blend blend)
        {
            g = Fresh(ctm, clip); g.Blend = blend; baseMatrix = ctm; res = new PdfDict(file); stack.Clear();
            DrawForm(form);
        }

        // ------------------------------------------------------------------ interpreter loop

        readonly double[] num = new double[64]; readonly object[] obj = new object[64]; int argc;

        double N(int i) { return i < argc && obj[i] == null ? num[i] : i < argc && obj[i] is double ? (double)obj[i] : 0; }

        void Push(double v, object o)
        {
            if (argc == 64) { Array.Copy(num, 1, num, 0, 63); Array.Copy(obj, 1, obj, 0, 63); argc = 63; }
            num[argc] = v; obj[argc++] = o;
        }

        /// <summary>Moves the last n operands to the front, for operators that were given too many.</summary>
        void Last(int n) { int d = argc - n; if (d <= 0) return; for (int i = 0; i < n; i++) { num[i] = num[d + i]; obj[i] = obj[d + i]; } argc = n; }

        void Run(byte[] content)
        {
            var lx = new PdfLexer(content, 0, content.Length);
            int ops = 0, baseDepth = stack.Count;
            argc = 0;
            while (true)
            {
                Tk t = lx.Next();
                if (t == Tk.Num) { Push(lx.N, null); continue; }
                if (t == Tk.Eof) break;
                if (t != Tk.Kw)
                {
                    if (t == Tk.ArrayEnd || t == Tk.DictEnd) continue;
                    Push(0, lx.Parse(t, null, null, 0, 0, 0) ?? "null");
                    continue;
                }
                string op = lx.S;
                if (op == "true" || op == "false") { Push(0, op == "true"); continue; }
                if (op == "null") { Push(0, "null"); continue; }
                if ((++ops & 63) == 0 && cancelled != null && cancelled()) throw new OperationCanceledException();
                try { Execute(op, lx, baseDepth); }
                catch (IndexOutOfRangeException) { }
                catch (FormatException) { }
                catch (ArgumentException) { }
                catch (OverflowException) { }
                catch (InvalidCastException) { }
                catch (NullReferenceException) { }
                argc = 0;
            }
            while (stack.Count > baseDepth) g = stack.Pop();
        }

        void Execute(string op, PdfLexer lx, int baseDepth)
        {
            switch (op)
            {
                // graphics state
                case "q": if (stack.Count < 2000) stack.Push(g.Clone()); break;
                case "Q": if (stack.Count > baseDepth) g = stack.Pop(); break;
                case "cm": Last(6); g.Ctm = new Mat(N(0), N(1), N(2), N(3), N(4), N(5)).Mul(g.Ctm); break;
                case "w": g.Line = Line(g.Line); g.Line.Width = Math.Abs(N(0)); break;
                case "J": g.Line = Line(g.Line); g.Line.Cap = (int)N(0); break;
                case "j": g.Line = Line(g.Line); g.Line.Join = (int)N(0); break;
                case "M": g.Line = Line(g.Line); g.Line.Miter = N(0); break;
                case "d": SetDash(obj[0] as PdfArray, N(1)); break;
                case "ri": case "i": break;
                case "gs": { PdfDict d = Resource("ExtGState", NameArg(0)) as PdfDict; if (d != null) ExtGState(d); break; }

                // paths
                case "m": Last(2); path.MoveTo(N(0), N(1)); break;
                case "l": Last(2); path.LineTo(N(0), N(1)); break;
                case "c": Last(6); path.CurveTo(N(0), N(1), N(2), N(3), N(4), N(5)); break;
                case "v": Last(4); path.CurveTo(path.CurX, path.CurY, N(0), N(1), N(2), N(3)); break;
                case "y": Last(4); path.CurveTo(N(0), N(1), N(2), N(3), N(2), N(3)); break;
                case "h": path.ClosePath(); break;
                case "re": Last(4); path.Rect(N(0), N(1), N(2), N(3)); break;
                case "S": PaintPath(false, false, true); break;
                case "s": path.ClosePath(); PaintPath(false, false, true); break;
                case "f": case "F": PaintPath(true, false, false); break;
                case "f*": PaintPath(true, true, false); break;
                case "B": PaintPath(true, false, true); break;
                case "B*": PaintPath(true, true, true); break;
                case "b": path.ClosePath(); PaintPath(true, false, true); break;
                case "b*": path.ClosePath(); PaintPath(true, true, true); break;
                case "n": PaintPath(false, false, false); break;
                case "W": pendingClip = 1; break;
                case "W*": pendingClip = 2; break;

                // colour
                case "CS": if (!fixedColor) { ColorSpace c = Space(NameArg(0)); if (c != null) { g.StrokeCs = c; g.StrokeC = c.Initial(); g.StrokePattern = null; g.StrokeRgb = c is PatternCs ? 0 : c.Rgb(g.StrokeC); } } break;
                case "cs": if (!fixedColor) { ColorSpace c = Space(NameArg(0)); if (c != null) { g.FillCs = c; g.FillC = c.Initial(); g.FillPattern = null; g.FillRgb = c is PatternCs ? 0 : c.Rgb(g.FillC); } } break;
                case "SC": case "SCN": if (!fixedColor) SetColor(true); break;
                case "sc": case "scn": if (!fixedColor) SetColor(false); break;
                case "G": if (!fixedColor) Device(ColorSpace.Gray, true); break;
                case "g": if (!fixedColor) Device(ColorSpace.Gray, false); break;
                case "RG": if (!fixedColor) Device(ColorSpace.DeviceRgb, true); break;
                case "rg": if (!fixedColor) Device(ColorSpace.DeviceRgb, false); break;
                case "K": if (!fixedColor) Device(ColorSpace.Cmyk, true); break;
                case "k": if (!fixedColor) Device(ColorSpace.Cmyk, false); break;

                // text
                case "BT": tm = tlm = Mat.Identity; break;
                case "ET": EndText(); break;
                case "Tc": g.CharSpace = N(0); break;
                case "Tw": g.WordSpace = N(0); break;
                case "Tz": g.HScale = N(0) / 100; break;
                case "TL": g.Leading = N(0); break;
                case "Tf":
                    {
                        var d = Resource("Font", NameArg(0)) as PdfDict;
                        g.Font = doc.Font(d); g.Size = N(1);
                        break;
                    }
                case "Tr": g.TextMode = (int)N(0); break;
                case "Ts": g.Rise = N(0); break;
                case "Td": Last(2); tlm = Mat.Translate(N(0), N(1)).Mul(tlm); tm = tlm; break;
                case "TD": Last(2); g.Leading = -N(1); tlm = Mat.Translate(N(0), N(1)).Mul(tlm); tm = tlm; break;
                case "Tm": Last(6); tm = tlm = new Mat(N(0), N(1), N(2), N(3), N(4), N(5)); break;
                case "T*": NextLine(); break;
                case "Tj": Show(obj[argc - 1]); break;
                case "'": NextLine(); Show(obj[argc - 1]); break;
                case "\"": Last(3); g.WordSpace = N(0); g.CharSpace = N(1); NextLine(); Show(obj[2]); break;
                case "TJ": Show(obj[argc - 1]); break;
                case "d0": break;
                case "d1": fixedColor = true; break;

                // objects
                case "Do": DoObject(NameArg(0)); break;
                case "sh": PaintShading(NameArg(0)); break;
                case "BI": InlineImage(lx); break;

                // marked content
                case "BMC": marks.Push(0); break;
                case "BDC": BeginMarked(); break;
                case "EMC": EndMarked(); break;
            }
        }

        static StrokeStyle Line(StrokeStyle s) { return new StrokeStyle { Width = s.Width, Cap = s.Cap, Join = s.Join, Miter = s.Miter, Dash = s.Dash, DashPhase = s.DashPhase }; }

        void SetDash(PdfArray a, double phase)
        {
            g.Line = Line(g.Line);
            g.Line.Dash = a == null || a.Count == 0 ? null : a.Numbers(); g.Line.DashPhase = phase;
        }

        string NameArg(int i) { var n = i < argc ? obj[i] as PdfName : null; return n == null ? null : n.V; }

        object Resource(string kind, string name)
        {
            PdfDict d = res == null || name == null ? null : res.Dict(kind);
            return d == null ? null : d[name];
        }

        void ExtGState(PdfDict d)
        {
            foreach (string k in d.Keys)
            {
                object v = d[k];
                switch (k)
                {
                    case "LW": g.Line = Line(g.Line); g.Line.Width = d.Num_(k, 1); break;
                    case "LC": g.Line = Line(g.Line); g.Line.Cap = d.Int(k, 0); break;
                    case "LJ": g.Line = Line(g.Line); g.Line.Join = d.Int(k, 0); break;
                    case "ML": g.Line = Line(g.Line); g.Line.Miter = d.Num_(k, 10); break;
                    case "D": { var a = v as PdfArray; if (a != null) SetDash(a[0] as PdfArray, a.Num(1, 0)); break; }
                    case "Font": { var a = v as PdfArray; if (a != null) { g.Font = doc.Font(a.Dict(0)); g.Size = a.Num(1, 1); } break; }
                    case "ca": g.FillAlpha = Math.Max(0, Math.Min(1, d.Num_(k, 1))); break;
                    case "CA": g.StrokeAlpha = Math.Max(0, Math.Min(1, d.Num_(k, 1))); break;
                    case "BM":
                        {
                            var a = v as PdfArray; g.Blend = Blend.Normal;
                            for (int i = 0; i < (a == null ? 1 : a.Count); i++)
                            {
                                string n = a == null ? d.Name(k) : a.Name(i); Blend b;
                                if (n == "Compatible") n = "Normal";
                                if (n != null && Enum.TryParse(n, out b)) { g.Blend = b; break; }
                            }
                            break;
                        }
                    case "SMask":
                        if (v is PdfDict) g.Soft = new SoftMask { Dict = (PdfDict)v, Ctm = g.Ctm, Resources = res };
                        else g.Soft = null;
                        break;
                }
            }
        }

        // ------------------------------------------------------------------ colour

        ColorSpace Space(string name)
        {
            return name == null ? null : doc.Space(name, res);
        }

        void Device(ColorSpace cs, bool stroke)
        {
            Last(cs.N);
            var c = new double[cs.N];
            for (int i = 0; i < c.Length; i++) c[i] = N(i);
            if (stroke) { g.StrokeCs = cs; g.StrokeC = c; g.StrokeRgb = cs.Rgb(c); g.StrokePattern = null; }
            else { g.FillCs = cs; g.FillC = c; g.FillRgb = cs.Rgb(c); g.FillPattern = null; }
        }

        void SetColor(bool stroke)
        {
            ColorSpace cs = stroke ? g.StrokeCs : g.FillCs; object pat = null; int n = argc;
            if (argc > 0 && obj[argc - 1] is PdfName)
            {
                pat = Resource("Pattern", NameArg(argc - 1)); n--;
                if (pat == null) pat = new PdfDict(null);
            }
            var c = new double[Math.Max(n, cs.N)];
            for (int i = 0; i < n; i++) c[i] = N(i);
            uint rgb = cs is PatternCs && ((PatternCs)cs).Under == null ? 0 : cs.Rgb(c);
            if (stroke) { g.StrokeC = c; g.StrokeRgb = rgb; g.StrokePattern = pat; } else { g.FillC = c; g.FillRgb = rgb; g.FillPattern = pat; }
        }

        // ------------------------------------------------------------------ painting

        static int Alpha(double a) { return (int)(a * 255 + 0.5); }

        bool Visible { get { return surf != null && hidden == 0 && !g.Clip.Empty; } }

        /// <summary>Paints the contents of <see cref="flat"/> with the current fill or stroke colour.</summary>
        void FillFlat(bool evenOdd, bool stroke)
        {
            object pat = stroke ? g.StrokePattern : g.FillPattern; ColorSpace cs = stroke ? g.StrokeCs : g.FillCs;
            int alpha = Alpha(stroke ? g.StrokeAlpha : g.FillAlpha);
            if (alpha == 0 || cs.Invisible) return;
            Paint p; Clip clip = g.Clip;
            if (pat != null)
            {
                Clip area = Area(flat, g.Clip);
                if (area.Empty) return;
                p = PatternPaint(pat, area, stroke);
                if (p == null) return;
                var sp = p as ShadingPaint;
                if (sp != null && sp.BBox != null) { var keep = Copy(flat); clip = Intersect(clip, sp.BBox, PatternMatrix(pat), false); Restore(keep); }
            }
            else p = new SolidPaint(stroke ? g.StrokeRgb : g.FillRgb);
            Fill(evenOdd, p, alpha, clip);
        }

        void Fill(bool evenOdd, Paint p, int alpha, Clip clip)
        {
            sink.Target = surf; sink.Clip = clip; sink.Paint = p; sink.Alpha = alpha; sink.Mode = g.Blend; sink.Soft = Soft(g.Soft);
            ras.Fill(flat, evenOdd, clip.X0, clip.Y0, clip.X1, clip.Y1, sink);
        }

        static double[][] Copy(FlatPath f) { var x = new double[f.N]; var y = new double[f.N]; Array.Copy(f.X, x, f.N); Array.Copy(f.Y, y, f.N); var s = new double[f.Contours]; for (int i = 0; i < f.Contours; i++) s[i] = f.Start[i]; return new[] { x, y, s }; }
        void Restore(double[][] k) { flat.Clear(); int c = 0; for (int i = 0; i < k[0].Length; i++) { if (c < k[2].Length && (int)k[2][c] == i) { flat.Begin(); c++; } flat.Add(k[0][i], k[1][i]); } }

        /// <summary>The part of a clip region that a shape can touch.</summary>
        static Clip Area(FlatPath f, Clip c)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            for (int i = 0; i < f.N; i++) { x0 = Math.Min(x0, f.X[i]); x1 = Math.Max(x1, f.X[i]); y0 = Math.Min(y0, f.Y[i]); y1 = Math.Max(y1, f.Y[i]); }
            return Limit(c, x0, y0, x1, y1);
        }

        static Clip Limit(Clip c, double x0, double y0, double x1, double y1)
        {
            if (!(x1 >= x0) || !(y1 >= y0)) return new Clip(0, 0, 0, 0);
            const double m = 1e8;
            return c.WithRect((int)Math.Floor(Math.Max(-m, Math.Min(m, x0))), (int)Math.Floor(Math.Max(-m, Math.Min(m, y0))), (int)Math.Ceiling(Math.Max(-m, Math.Min(m, x1))), (int)Math.Ceiling(Math.Max(-m, Math.Min(m, y1))));
        }

        void PaintPath(bool fill, bool evenOdd, bool stroke)
        {
            if (!path.IsEmpty)
            {
                if (Visible && fill && stroke && (g.FillAlpha < 0.999 || g.StrokeAlpha < 0.999 || g.Blend != Blend.Normal)) FillAndStroke(evenOdd);
                else if (Visible)
                {
                    if (fill)
                    {
                        flat.Clear(); flat.Append(path, g.Ctm, 0.1);
                        if (flat.AllRects()) flat.SnapRects();
                        FillFlat(evenOdd, false);
                    }
                    if (stroke) { stroker.Stroke(path, g.Ctm, g.Line, 1, true, flat); FillFlat(false, true); }
                }
                if (pendingClip != 0) g.Clip = Intersect(g.Clip, path, g.Ctm, pendingClip == 2);
            }
            pendingClip = 0;
            path = new PathData();
        }

        /// <summary>
        /// Fill and stroke with transparency act as one object: the stroke hides the fill below it (11.7.4.4).
        /// </summary>
        void FillAndStroke(bool evenOdd)
        {
            stroker.Stroke(path, g.Ctm, g.Line, 1, true, flat);
            Clip c = Area(flat, g.Clip); double top = Math.Max(g.FillAlpha, g.StrokeAlpha);
            if (c.Empty || top <= 0) return;
            GState outer = g; Surface target = surf; var layer = new Surface(c.X0, c.Y0, c.X1 - c.X0, c.Y1 - c.Y0);
            try
            {
                g = g.Clone(); g.Clip = new Clip(c.X0, c.Y0, c.X1, c.Y1); g.FillAlpha /= top; g.StrokeAlpha /= top; g.Blend = Blend.Normal; g.Soft = null; surf = layer;
                flat.Clear(); flat.Append(path, g.Ctm, 0.1);
                if (flat.AllRects()) flat.SnapRects();
                FillFlat(evenOdd, false);
                stroker.Stroke(path, g.Ctm, g.Line, 1, true, flat);
                if (g.StrokeAlpha < 0.999) ras.Fill(flat, false, c.X0, c.Y0, c.X1, c.Y1, new EraseSink { Target = layer });
                FillFlat(false, true);
            }
            finally { surf = target; g = outer; }
            Composite(layer, c, Alpha(top), g.Blend, Soft(g.Soft));
        }

        Clip Intersect(Clip c, PathData p, Mat m, bool evenOdd)
        {
            if (c.Empty) return c;
            flat.Clear(); flat.Append(p, m, 0.1);
            bool rects = flat.AllRects();
            if (rects) flat.SnapRects();
            Clip r = Area(flat, c);
            if (r.Empty || (rects && flat.Contours == 1) || surf == null) return r;
            int w = r.X1 - r.X0, h = r.Y1 - r.Y0;
            var ms = new MaskSink { Outer = c, Data = new byte[checked(w * h)], X0 = r.X0, Y0 = r.Y0, W = w };
            ras.Fill(flat, evenOdd, r.X0, r.Y0, r.X1, r.Y1, ms);
            r.Mask = ms.Data; r.MaskX = r.X0; r.MaskY = r.Y0; r.MaskW = w;
            return r;
        }

        // ------------------------------------------------------------------ patterns

        Mat PatternMatrix(object pat)
        {
            var s = pat as PdfStream; PdfDict d = s != null ? s.Dict : (PdfDict)pat;
            return PdfArray.Matrix(d.Arr("Matrix")).Mul(baseMatrix);
        }

        Paint PatternPaint(object pat, Clip area, bool stroke)
        {
            var s = pat as PdfStream; PdfDict d = s != null ? s.Dict : (PdfDict)pat;
            int type = d.Int("PatternType", 0);
            Mat m = PatternMatrix(pat);
            if (type == 2) return ShadingPaint.Create(d["Shading"], m, res, area, true);
            if (type == 1 && s != null && !TooMuch()) return Tiles(s, m, area, stroke);
            return null;
        }

        /// <summary>Renders the visible part of a tiling pattern.</summary>
        Paint Tiles(PdfStream s, Mat m, Clip area, bool stroke)
        {
            PdfArray bb = s.Dict.Arr("BBox");
            if (bb == null) return null;
            double x0 = Math.Min(bb.Num(0, 0), bb.Num(2, 0)), x1 = Math.Max(bb.Num(0, 0), bb.Num(2, 0)), y0 = Math.Min(bb.Num(1, 0), bb.Num(3, 0)), y1 = Math.Max(bb.Num(1, 0), bb.Num(3, 0));
            double sx = Math.Abs(s.Dict.Num_("XStep", x1 - x0)), sy = Math.Abs(s.Dict.Num_("YStep", y1 - y0));
            if (sx == 0) sx = x1 - x0; if (sy == 0) sy = y1 - y0;
            Mat inv;
            if (x1 <= x0 || y1 <= y0 || sx <= 0 || sy <= 0 || !m.Invert(out inv)) return null;
            double ux0, uy0, ux1, uy1;
            inv.Bounds(area.X0, area.Y0, area.X1, area.Y1, out ux0, out uy0, out ux1, out uy1);
            double fi0 = Math.Floor((ux0 - x1) / sx), fi1 = Math.Ceiling((ux1 - x0) / sx), fj0 = Math.Floor((uy0 - y1) / sy), fj1 = Math.Ceiling((uy1 - y0) / sy);
            double count = (fi1 - fi0 + 1) * (fj1 - fj0 + 1);
            if (!(count >= 1)) return null;
            uint rgb = stroke ? g.StrokeRgb : g.FillRgb; bool colored = s.Dict.Int("PaintType", 1) != 2;
            byte[] content = s.Decode(); PdfDict r = s.Dict.Dict("Resources") ?? res;
            var cell = new PathData(); cell.Rect(x0, y0, x1 - x0, y1 - y0);

            double cw, ch, cx, cy; m.Bounds(x0, y0, x1, y1, out cx, out cy, out cw, out ch); cw -= cx; ch -= cy;
            bool upright = Math.Abs(m.B) + Math.Abs(m.C) < 1e-6 * (Math.Abs(m.A) + Math.Abs(m.D)) || Math.Abs(m.A) + Math.Abs(m.D) < 1e-6 * (Math.Abs(m.B) + Math.Abs(m.C));
            var target = new Surface(area.X0, area.Y0, area.X1 - area.X0, area.Y1 - area.Y0);
            var full = new Clip(area.X0, area.Y0, area.X1, area.Y1);
            // Cells are run one by one as long as that is cheap.
            int budget = (int)Math.Max(1, Math.Min(400, 60000 / (content.Length + 100)));
            if (count <= Math.Max(6, budget) || (!upright && count <= 1500))
            {
                for (double j = fj0; j <= fj1; j++)
                    for (double i = fi0; i <= fi1; i++) RunCell(target, content, r, Mat.Translate(i * sx, j * sy).Mul(m), m, cell, full, colored, rgb);
                return new SurfacePaint(target);
            }
            if (count > 4e6) return null;
            double vix = sx * m.A, viy = sx * m.B, vjx = sy * m.C, vjy = sy * m.D;
            int ni = 1, nj = 1;
            if (upright)
            {
                // A block of cells whose size is close to whole pixels repeats without visible seams.
                ni = Repeat(Math.Abs(vix) + Math.Abs(viy), Math.Min(20, budget)); nj = Repeat(Math.Abs(vjx) + Math.Abs(vjy), Math.Min(20, budget / ni));
            }
            double wide = cw + (ni - 1) * Math.Abs(vix) + (nj - 1) * Math.Abs(vjx), high = ch + (ni - 1) * Math.Abs(viy) + (nj - 1) * Math.Abs(vjy);
            if (upright && wide * high < 40e6)
            {
                int tw = (int)Math.Ceiling(wide) + 1, th = (int)Math.Ceiling(high) + 1;
                int ox = (int)Math.Floor(cx + Math.Min(0, (ni - 1) * vix) + Math.Min(0, (nj - 1) * vjx)), oy = (int)Math.Floor(cy + Math.Min(0, (ni - 1) * viy) + Math.Min(0, (nj - 1) * vjy));
                var tile = new Surface(ox, oy, tw, th); var tc = new Clip(ox, oy, ox + tw, oy + th);
                for (int j = 0; j < nj; j++) for (int i = 0; i < ni; i++) RunCell(tile, content, r, Mat.Translate(i * sx, j * sy).Mul(m), m, cell, tc, colored, rgb);
                for (double j = fj0; j <= fj1; j += nj)
                {
                    if (cancelled != null && cancelled()) throw new OperationCanceledException();
                    for (double i = fi0; i <= fi1; i += ni)
                    {
                        int px = (int)Math.Round(i * vix + j * vjx) + tile.X0, py = (int)Math.Round(i * viy + j * vjy) + tile.Y0;
                        int a = Math.Max(px, area.X0), b = Math.Min(px + tw, area.X1);
                        if (a >= b) continue;
                        for (int y = Math.Max(py, area.Y0), e = Math.Min(py + th, area.Y1); y < e; y++) target.BlendRow(y, a, b - a, null, 0, tile.P, (y - py) * tw + a - px, 255, Blend.Normal);
                    }
                }
                return new SurfacePaint(target);
            }
            // Many rotated cells: sample one rendered period.
            double scale = m.MeanScale; int pw = (int)Math.Max(1, Math.Min(2000, Math.Ceiling(sx * scale))), ph = (int)Math.Max(1, Math.Min(2000, Math.Ceiling(sy * scale)));
            var period = new Surface(0, 0, pw, ph); Mat pm = Mat.Scale(pw / sx, ph / sy);
            int ri = (int)Math.Min(4, Math.Ceiling(Math.Max(Math.Abs(x0), Math.Abs(x1)) / sx)), rj = (int)Math.Min(4, Math.Ceiling(Math.Max(Math.Abs(y0), Math.Abs(y1)) / sy));
            for (int j = -rj; j <= rj; j++) for (int i = -ri; i <= ri; i++) RunCell(period, content, r, Mat.Translate(i * sx, j * sy).Mul(pm), pm, cell, new Clip(0, 0, pw, ph), colored, rgb);
            return new PeriodPaint(period, inv.Mul(pm));
        }

        /// <summary>The number of steps whose total length comes closest to whole pixels.</summary>
        static int Repeat(double step, int limit)
        {
            int best = 1; double err = 1;
            for (int n = 1; n <= limit && err > 0.02; n++)
            {
                double e = Math.Abs(n * step - Math.Round(n * step));
                if (e < err - 1e-6) { err = e; best = n; }
            }
            return best;
        }

        void RunCell(Surface target, byte[] content, PdfDict r, Mat ctm, Mat pattern, PathData cell, Clip full, bool colored, uint rgb)
        {
            double bx0, by0, bx1, by1, x0, y0, x1, y1;
            cell.Bounds(out x0, out y0, out x1, out y1); ctm.Bounds(x0, y0, x1, y1, out bx0, out by0, out bx1, out by1);
            if (bx1 < full.X0 || by1 < full.Y0 || bx0 > full.X1 || by0 > full.Y1) return;
            var p = new PdfRenderer(doc, target, null, cancelled, active, depth + 1);
            p.g = Fresh(ctm, full); p.baseMatrix = pattern; p.res = r;
            if (!colored) { p.fixedColor = true; p.g.FillRgb = p.g.StrokeRgb = rgb; }
            p.g.Clip = p.Intersect(full, cell, ctm, false);
            p.Run(content);
        }

        sealed class SurfacePaint : Paint
        {
            readonly Surface s;
            public SurfacePaint(Surface x) { s = x; }
            public override void Row(int y, int x0, int n, uint[] dst) { Array.Copy(s.P, (y - s.Y0) * s.W + x0 - s.X0, dst, 0, n); }
        }

        sealed class PeriodPaint : Paint
        {
            readonly Surface s; readonly Mat m;
            public PeriodPaint(Surface x, Mat toCell) { s = x; m = toCell; }
            public override void Row(int y, int x0, int n, uint[] dst)
            {
                for (int i = 0; i < n; i++)
                {
                    double u = m.X(x0 + i + 0.5, y + 0.5), v = m.Y(x0 + i + 0.5, y + 0.5);
                    int a = (int)(u - Math.Floor(u / s.W) * s.W), b = (int)(v - Math.Floor(v / s.H) * s.H);
                    dst[i] = s.P[Math.Min(b, s.H - 1) * s.W + Math.Min(a, s.W - 1)];
                }
            }
        }

        void PaintShading(string name)
        {
            if (!Visible) return;
            ShadingPaint p = ShadingPaint.Create(Resource("Shading", name), g.Ctm, res, g.Clip, false);
            if (p == null) return;
            Clip c = p.BBox == null ? g.Clip : Intersect(g.Clip, p.BBox, g.Ctm, false);
            if (c.Empty) return;
            flat.Clear(); flat.Begin(); flat.Add(c.X0, c.Y0); flat.Add(c.X1, c.Y0); flat.Add(c.X1, c.Y1); flat.Add(c.X0, c.Y1);
            Fill(false, p, Alpha(g.FillAlpha), c);
        }

        // ------------------------------------------------------------------ text

        void NextLine() { tlm = Mat.Translate(0, -g.Leading).Mul(tlm); tm = tlm; }

        void Show(object o)
        {
            if (g.Font == null) return;
            var s = o as PdfString; var a = o as PdfArray;
            flat.Clear();
            if (s != null) ShowString(s.B);
            else if (a != null)
                for (int i = 0; i < a.Count; i++)
                {
                    object e = a[i];
                    if (e is PdfString) ShowString(((PdfString)e).B);
                    else if (e is double)
                    {
                        double t = -(double)e / 1000 * g.Size;
                        if (g.Font.Vertical) tm = Mat.Translate(0, t).Mul(tm); else tm = Mat.Translate(t * g.HScale, 0).Mul(tm);
                    }
                }
            FlushText();
        }

        /// <summary>Paints glyphs gathered in <see cref="flat"/>.</summary>
        void FlushText()
        {
            if (flat.N > 0 && surf != null) FillFlat(false, false);
            flat.Clear();
        }

        void ShowString(byte[] s)
        {
            PdfFont f = g.Font; int p = 0;
            while (p < s.Length)
            {
                PdfGlyph gl = f.Next(s, ref p);
                double adv = f.Vertical ? gl.WY * g.Size + g.CharSpace + (gl.WordSpace ? g.WordSpace : 0) : (gl.Width * g.Size + g.CharSpace + (gl.WordSpace ? g.WordSpace : 0)) * g.HScale;
                Mat em = new Mat(g.Size * g.HScale, 0, 0, g.Size, 0, g.Rise).Mul(tm).Mul(g.Ctm);
                if (f.Vertical) em = Mat.Translate(-gl.VX, -gl.VY).Mul(em);
                if (text != null && hidden == 0) text.Glyph(gl, em, f, g.Size == 0 ? 0 : g.CharSpace / g.Size);
                if (surf != null && hidden == 0 && !gl.Blank)
                {
                    if (f.Type3) Type3(f, gl);
                    else DrawGlyph(f, gl, em);
                }
                tm = f.Vertical ? Mat.Translate(0, adv).Mul(tm) : Mat.Translate(adv, 0).Mul(tm);
            }
        }

        void DrawGlyph(PdfFont f, PdfGlyph gl, Mat em)
        {
            int mode = g.TextMode & 7;
            PathData o = f.Outline(gl);
            if (o.IsEmpty) return;
            double px = em.MeanScale;
            if (!(px > 0.01) || px > 1e6) return;
            // Upright text sits on whole pixels vertically, which keeps lines of text even and sharp.
            if (px < 60)
            {
                if (Math.Abs(em.B) < 1e-4 * px && Math.Abs(em.C) < 0.5 * px) em.F = Math.Round(em.F);
                else if (Math.Abs(em.A) < 1e-4 * px && Math.Abs(em.D) < 0.5 * px) em.E = Math.Round(em.E);
            }
            double reach = 3 * px;
            if (mode != 7 && (em.E + reach < g.Clip.X0 || em.E - reach > g.Clip.X1 || em.F + reach < g.Clip.Y0 || em.F - reach > g.Clip.Y1) && mode < 4) return;
            bool fill = mode == 0 || mode == 2 || mode == 4 || mode == 6, stroke = mode == 1 || mode == 2 || mode == 5 || mode == 6;
            if (fill && !g.Clip.Empty)
            {
                flat.Append(o, em, Math.Max(0.02, Math.Min(0.1, px * 0.004)));
                if (f.FakeBold)
                {
                    FlushText();
                    stroker.Stroke(o, em, new StrokeStyle { Width = 0.028, Join = 1 }, 0, false, flat);
                    FlushText();
                }
                if (flat.N > 20000) FlushText();
            }
            if (stroke && !g.Clip.Empty)
            {
                FlushText();
                Mat inv;
                if (em.Mul(Mat.Identity).Invert(out inv))
                {
                    // The pen lives in user space, the outline in glyph space.
                    PathData up = o.Transform(em); Mat toUser;
                    if (g.Ctm.Invert(out toUser)) { stroker.Stroke(up.Transform(toUser), g.Ctm, g.Line, 0.7, false, flat); FillFlat(false, true); }
                }
                flat.Clear();
            }
            if (mode >= 4) { if (textClip == null) textClip = new PathData(); textClip.Append(o, em); }
        }

        void EndText()
        {
            if (textClip == null) return;
            PathData p = textClip; textClip = null;
            g.Clip = Intersect(g.Clip, p, Mat.Identity, false);
        }

        void Type3(PdfFont f, PdfGlyph gl)
        {
            if (g.TextMode == 3 || TooMuch() || !active.Add(-gl.Proc.Num - 1)) return;
            FlushText();
            GState saved = g; PdfDict r = res; bool fix = fixedColor; Mat stm = tm, stlm = tlm; Mat bm = baseMatrix; PathData sp = path;
            try
            {
                g = g.Clone();
                g.Ctm = f.FontMatrix.Mul(new Mat(g.Size * g.HScale, 0, 0, g.Size, 0, g.Rise)).Mul(tm).Mul(g.Ctm);
                g.StrokeCs = g.FillCs; g.StrokeRgb = g.FillRgb; g.StrokePattern = g.FillPattern; g.StrokeC = g.FillC; g.TextMode = 0;
                res = f.Resources ?? res; path = new PathData(); depth++;
                SubRun(doc.Content(gl.Proc));
            }
            finally { flat.Clear(); g = saved; res = r; fixedColor = fix; tm = stm; tlm = stlm; baseMatrix = bm; path = sp; depth--; active.Remove(-gl.Proc.Num - 1); }
        }

        /// <summary>Runs a nested stream without disturbing the operands of the current operator.</summary>
        void SubRun(byte[] content)
        {
            var n = (double[])num.Clone(); var o = (object[])obj.Clone(); int c = argc, h = hidden, k = marks.Count;
            try { Run(content); }
            finally
            {
                Array.Copy(n, num, 64); Array.Copy(o, obj, 64); argc = c; hidden = h; pendingClip = 0;
                while (marks.Count > k) marks.Pop();
            }
        }

        // ------------------------------------------------------------------ XObjects

        void DoObject(string name)
        {
            var s = Resource("XObject", name) as PdfStream;
            if (s == null || !doc.IsVisible(s.Dict["OC"])) return;
            string type = s.Dict.Name("Subtype") ?? s.Dict.Name("S");
            if (type == "Image") { if (Visible) DrawImage(doc.Image(s, res)); }
            else if (type == "Form" || s.Dict.Has("BBox")) DrawForm(s);
        }

        void DrawForm(PdfStream s)
        {
            if (TooMuch() || !active.Add(s.Num == 0 ? -1000000 - depth : s.Num)) return;
            int key = s.Num == 0 ? -1000000 - depth : s.Num;
            GState saved = g; PdfDict r = res; Mat stm = tm, stlm = tlm, bm = baseMatrix; PathData sp = path, tc = textClip; Surface target = surf;
            depth++;
            try
            {
                g = g.Clone(); path = new PathData(); textClip = null;
                g.Ctm = PdfArray.Matrix(s.Dict.Arr("Matrix")).Mul(g.Ctm);
                baseMatrix = g.Ctm;
                PdfArray bb = s.Dict.Arr("BBox");
                if (bb != null && bb.Count >= 4)
                {
                    var box = new PathData(); box.Rect(bb.Num(0, 0), bb.Num(1, 0), bb.Num(2, 0) - bb.Num(0, 0), bb.Num(3, 0) - bb.Num(1, 0));
                    g.Clip = Intersect(g.Clip, box, g.Ctm, false);
                }
                if (g.Clip.Empty && text == null) return;
                res = s.Dict.Dict("Resources") ?? res;
                PdfDict grp = s.Dict.Dict("Group");
                bool group = grp != null && grp.Name("S") == "Transparency" && surf != null && !g.Clip.Empty;
                if (group)
                {
                    bool plain = g.FillAlpha >= 0.999 && g.Blend == Blend.Normal && g.Soft == null;
                    if (plain && (!grp.Bool("I", false) || !doc.UsesBlendModes(res)) && !grp.Bool("K", false)) group = false;
                }
                byte[] content = doc.Content(s);
                if (!group) { SubRun(content); return; }

                GState outer = g; Clip c = g.Clip;
                var layer = new Surface(c.X0, c.Y0, c.X1 - c.X0, c.Y1 - c.Y0);
                g = g.Clone();
                g.Clip = new Clip(c.X0, c.Y0, c.X1, c.Y1); g.FillAlpha = g.StrokeAlpha = 1; g.Blend = Blend.Normal; g.Soft = null;
                surf = layer;
                SubRun(content);
                surf = target; g = outer;
                Composite(layer, c, Alpha(g.FillAlpha), g.Blend, Soft(g.Soft));
            }
            finally { surf = target; g = saved; res = r; tm = stm; tlm = stlm; baseMatrix = bm; path = sp; textClip = tc; depth--; active.Remove(key); }
        }

        void Composite(Surface layer, Clip c, int alpha, Blend mode, AlphaMask soft)
        {
            int n = c.X1 - c.X0; var cov = new byte[n];
            for (int y = c.Y0; y < c.Y1; y++)
            {
                for (int i = 0; i < n; i++) cov[i] = 255;
                c.Apply(y, c.X0, c.X1, cov, 0);
                if (soft != null) soft.Apply(y, c.X0, c.X1, cov, 0);
                surf.BlendRow(y, c.X0, n, cov, 0, layer.P, (y - layer.Y0) * layer.W + c.X0 - layer.X0, alpha, mode);
            }
        }

        AlphaMask Soft(SoftMask m)
        {
            if (m == null) return null;
            if (m.Done) return m.Mask;
            m.Done = true;
            var f = m.Dict.Stream("G");
            if (f == null || TooMuch()) return null;
            bool lum = m.Dict.Name("S") != "Alpha";
            var layer = new Surface(surf.X0, surf.Y0, surf.W, surf.H);
            uint back = 0; PdfDict grp = f.Dict.Dict("Group");
            if (lum)
            {
                ColorSpace cs = grp != null && grp.Has("CS") ? ColorSpace.Load(grp["CS"], f.Dict.Dict("Resources")) : null;
                PdfArray bc = m.Dict.Arr("BC");
                back = 0xFF000000;
                if (bc != null && (cs ?? (cs = bc.Count == 1 ? ColorSpace.Gray : bc.Count == 4 ? ColorSpace.Cmyk : ColorSpace.DeviceRgb)).N == bc.Count) back |= cs.Rgb(bc.Numbers());
                layer.Clear(back);
            }
            var p = new PdfRenderer(doc, layer, null, cancelled, active, depth + 1);
            p.g = Fresh(m.Ctm, new Clip(layer.X0, layer.Y0, layer.X0 + layer.W, layer.Y0 + layer.H)); p.baseMatrix = m.Ctm; p.res = m.Resources;
            p.DrawForm(f);

            var tr = new byte[256]; PdfFunction fn = m.Dict["TR"] is PdfName ? null : PdfFunction.Load(m.Dict["TR"]);
            var x = new double[1]; var o = new double[Math.Max(1, fn == null ? 1 : fn.Outputs)];
            for (int i = 0; i < 256; i++)
            {
                tr[i] = (byte)i;
                if (fn != null) { x[0] = i / 255.0; fn.Eval(x, o); tr[i] = (byte)Math.Max(0, Math.Min(255, o[0] * 255 + 0.5)); }
            }
            var a = new AlphaMask { X0 = layer.X0, Y0 = layer.Y0, W = layer.W, H = layer.H, Data = new byte[layer.P.Length] };
            for (int i = 0; i < a.Data.Length; i++) a.Data[i] = tr[lum ? Lum(layer.P[i]) : (int)(layer.P[i] >> 24)];
            a.Outside = tr[lum ? Lum(back) : 0];
            return m.Mask = a;
        }

        static int Lum(uint c) { return (int)((((c >> 16) & 255) * 77 + ((c >> 8) & 255) * 151 + (c & 255) * 28 + 128) >> 8); }

        // ------------------------------------------------------------------ images

        void DrawImage(PdfImage im)
        {
            if (im == null) return;
            Mat m = g.Ctm; double dw = Math.Sqrt(m.A * m.A + m.B * m.B), dh = Math.Sqrt(m.C * m.C + m.D * m.D);
            if (double.IsNaN(dw + dh) || dw > 1e7 || dh > 1e7) return;
            flat.Clear(); flat.Begin();
            flat.Add(m.X(0, 0), m.Y(0, 0)); flat.Add(m.X(1, 0), m.Y(1, 0)); flat.Add(m.X(1, 1), m.Y(1, 1)); flat.Add(m.X(0, 1), m.Y(0, 1));
            bool rect = flat.AllRects();
            if (rect)
            {
                flat.SnapRects();
                m = new Mat(flat.X[1] - flat.X[0], flat.Y[1] - flat.Y[0], flat.X[3] - flat.X[0], flat.Y[3] - flat.Y[0], flat.X[0], flat.Y[0]);
                dw = Math.Abs(m.A) + Math.Abs(m.B); dh = Math.Abs(m.C) + Math.Abs(m.D);
            }
            if (Area(flat, g.Clip).Empty) return;
            int tw = (int)Math.Max(1, Math.Ceiling(dw - 0.01)), th = (int)Math.Max(1, Math.Ceiling(dh - 0.01));
            bool pattern = im.Stencil && g.FillPattern != null;
            Bitmap32 b = im.ToBitmap(tw, th, pattern ? 0xFFFFFF : g.FillRgb);
            bool magnified = dw > 3 * im.W || dh > 3 * im.H;
            // Image space has its origin at the top left with y pointing down.
            Mat toDev = new Mat(1.0 / b.W, 0, 0, -1.0 / b.H, 0, 1).Mul(m);
            Paint p = new BitmapPaint(b, toDev, !(magnified && im.FewColors && !im.Interpolate));
            if (im.Stencil && g.FillCs.Invisible) return;
            if (pattern)
            {
                Clip area = Area(flat, g.Clip);
                Paint q = PatternPaint(g.FillPattern, area, false);
                if (q == null) return;
                p = new MaskedPaint(q, p);
                flat.Clear(); flat.Begin(); flat.Add(area.X0, area.Y0); flat.Add(area.X1, area.Y0); flat.Add(area.X1, area.Y1); flat.Add(area.X0, area.Y1);
            }
            Fill(false, p, Alpha(g.FillAlpha), g.Clip);
        }

        /// <summary>A paint whose opacity comes from the alpha of another one.</summary>
        sealed class MaskedPaint : Paint
        {
            readonly Paint color, mask; uint[] t = new uint[0];
            public MaskedPaint(Paint c, Paint m) { color = c; mask = m; }
            public override void Row(int y, int x0, int n, uint[] dst)
            {
                if (t.Length < n) t = new uint[n];
                color.Row(y, x0, n, dst); mask.Row(y, x0, n, t);
                for (int i = 0; i < n; i++)
                {
                    int a = (int)(t[i] >> 24); uint c = dst[i];
                    if (a == 255) continue;
                    dst[i] = a == 0 ? 0 : ((uint)Surface.Mul((int)(c >> 24), a) << 24) | ((uint)Surface.Mul((int)(c >> 16) & 255, a) << 16) | ((uint)Surface.Mul((int)(c >> 8) & 255, a) << 8) | (uint)Surface.Mul((int)c & 255, a);
                }
            }
        }

        void InlineImage(PdfLexer lx)
        {
            var d = new PdfDict(file);
            while (true)
            {
                Tk t = lx.Next();
                if (t == Tk.Eof) return;
                if (t == Tk.Kw && lx.S == "ID") break;
                if (t != Tk.Name) continue;
                string key = lx.S; t = lx.Next();
                if (t == Tk.Kw && lx.S == "ID") break;
                object v = lx.Parse(t, null, null, 0, 0, 0);
                if (v != null && !(v is PdfLexer.Keyword)) d.Set(key, v);
            }
            int p = lx.P;
            if (p < lx.End && PdfLexer.IsWhite(lx.B[p])) { if (lx.B[p] == 13 && p + 1 < lx.End && lx.B[p + 1] == 10) p++; p++; }
            int len = -1;
            if (d.Either("Filter", "F") == null)
            {
                // Unfiltered data has a known size.
                object mask = d.Either("ImageMask", "IM"); int w = d.Has("W") ? d.Int("W", 0) : d.Int("Width", 0), h = d.Has("H") ? d.Int("H", 0) : d.Int("Height", 0);
                int bpc = mask is bool && (bool)mask ? 1 : d.Has("BPC") ? d.Int("BPC", 8) : d.Int("BitsPerComponent", 8);
                ColorSpace cs = d.Either("ColorSpace", "CS") == null ? null : ColorSpace.Load(d.Either("ColorSpace", "CS"), res);
                long n = ((long)w * bpc * (cs == null ? 1 : cs.N) + 7) / 8 * h;
                if (n <= lx.End - p) len = (int)n;
            }
            int end = len >= 0 ? p + len : p;
            for (; end < lx.End; end++)
            {
                if (lx.B[end] != 'E' || end + 1 >= lx.End || lx.B[end + 1] != 'I') continue;
                if (end + 2 < lx.End && !PdfLexer.IsWhite(lx.B[end + 2])) continue;
                if (end > p && !PdfLexer.IsWhite(lx.B[end - 1]) && len < 0) continue;
                bool text = true;
                for (int i = end + 2; i < Math.Min(lx.End, end + 12) && text; i++) { byte b = lx.B[i]; text = b >= 32 && b < 127 || PdfLexer.IsWhite(b) && b != 0; }
                if (text) break;
            }
            if (len < 0) len = Math.Max(0, Math.Min(end, lx.End) - p);
            lx.P = Math.Min(lx.End, end + 2);
            if (!Visible) return;
            DrawImage(PdfImage.Load(new PdfStream(d, lx.B, p, len, null, 0, 0), res));
        }

        // ------------------------------------------------------------------ marked content

        void BeginMarked()
        {
            object props = argc > 1 ? obj[1] : null;
            var n = props as PdfName; var d = props as PdfDict;
            if (n != null) d = Resource("Properties", n.V) as PdfDict;
            if (NameArg(0) == "OC" && d != null && !doc.IsVisible(d)) { hidden++; marks.Push(1); return; }
            var at = d == null ? null : d["ActualText"] as PdfString;
            if (at != null && text != null && hidden == 0) { text.BeginActual(at.Text); marks.Push(2); return; }
            marks.Push(0);
        }

        void EndMarked()
        {
            if (marks.Count == 0) return;
            int k = marks.Pop();
            if (k == 1) hidden--; else if (k == 2 && text != null) text.EndActual();
        }
    }
}
