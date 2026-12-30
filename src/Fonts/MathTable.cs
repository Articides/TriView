using System;
using System.Collections.Generic;

namespace TriView
{
    /// <summary>Measures for setting formulas, in the order of the font table.</summary>
    enum MathValue
    {
        MathLeading, AxisHeight, AccentBaseHeight, FlattenedAccentBaseHeight, SubscriptShiftDown, SubscriptTopMax, SubscriptBaselineDropMin, SuperscriptShiftUp, SuperscriptShiftUpCramped, SuperscriptBottomMin, SuperscriptBaselineDropMax, SubSuperscriptGapMin, SuperscriptBottomMaxWithSubscript, SpaceAfterScript,
        UpperLimitGapMin, UpperLimitBaselineRiseMin, LowerLimitGapMin, LowerLimitBaselineDropMin, StackTopShiftUp, StackTopDisplayStyleShiftUp, StackBottomShiftDown, StackBottomDisplayStyleShiftDown, StackGapMin, StackDisplayStyleGapMin, StretchStackTopShiftUp, StretchStackBottomShiftDown, StretchStackGapAboveMin, StretchStackGapBelowMin,
        FractionNumeratorShiftUp, FractionNumeratorDisplayStyleShiftUp, FractionDenominatorShiftDown, FractionDenominatorDisplayStyleShiftDown, FractionNumeratorGapMin, FractionNumDisplayStyleGapMin, FractionRuleThickness, FractionDenominatorGapMin, FractionDenomDisplayStyleGapMin, SkewedFractionHorizontalGap, SkewedFractionVerticalGap,
        OverbarVerticalGap, OverbarRuleThickness, OverbarExtraAscender, UnderbarVerticalGap, UnderbarRuleThickness, UnderbarExtraDescender, RadicalVerticalGap, RadicalDisplayStyleVerticalGap, RadicalRuleThickness, RadicalExtraAscender, RadicalKernBeforeDegree, RadicalKernAfterDegree
    }

    /// <summary>One piece of a sign that is put together from several glyphs. Lengths in em.</summary>
    struct GlyphPart { public int Glyph; public double Start, End, Full; public bool Extender; }

    /// <summary>Sizes of a sign: ready-made bigger glyphs and the parts for even bigger ones.</summary>
    sealed class GlyphSizes { public int[] Glyphs = new int[0]; public double[] Lengths = new double[0]; public GlyphPart[] Parts; }

    /// <summary>The OpenType MATH table: what a font knows about setting formulas.</summary>
    sealed class MathTable
    {
        // Cambria Math's values, used for fonts without such a table.
        static readonly short[] usual = { 300, 585, 976, 1250, 418, 760, 320, 750, 615, 239, 460, 300, 765, 85, 133, 500, 133, 1240, 940, 1550, 770, 1370, 400, 660, 1600, 1180, 133, 133, 1200, 1550, 1030, 1370, 133, 260, 133, 133, 260, 800, 133, 345, 133, 133, 345, 133, 133, 166, 345, 133, 133, 133, -640 };

        readonly double[] values = new double[51]; readonly byte[] d; readonly double em = 2048;
        readonly Dictionary<int, double> italic = new Dictionary<int, double>(), accent = new Dictionary<int, double>(); readonly Dictionary<int, GlyphSizes> tall = new Dictionary<int, GlyphSizes>(), wide = new Dictionary<int, GlyphSizes>();
        public readonly double Script = 0.73, ScriptScript = 0.6, SubFormulaHeight = 1.46, DisplayOperator = 1.22, DegreeRaise = 0.65, Overlap = 0.1; public readonly bool Present;

        public double this[MathValue v] { get { return values[(int)v]; } }

        public MathTable(SfntFont f)
        {
            for (int i = 0; i < 51; i++) values[i] = usual[i] / 2048.0;
            d = f.Raw("MATH"); if (d == null || d.Length < 10) return;
            em = Math.Max(1, f.UnitsPerEm);
            try
            {
                int c = U16(4), g = U16(6), v = U16(8);
                if (c > 0)
                {
                    if (S16(c) > 0) Script = S16(c) / 100.0; if (S16(c + 2) > 0) ScriptScript = S16(c + 2) / 100.0; SubFormulaHeight = U16(c + 4) / em; DisplayOperator = U16(c + 6) / em;
                    for (int i = 0; i < 51; i++) values[i] = S16(c + 8 + i * 4) / em; DegreeRaise = S16(c + 8 + 51 * 4) / 100.0;
                }
                if (g > 0) { if (U16(g) > 0) Records(g + U16(g), italic); if (U16(g + 2) > 0) Records(g + U16(g + 2), accent); }
                if (v > 0)
                {
                    Overlap = U16(v) / em; int nv = U16(v + 6), nh = U16(v + 8);
                    if (U16(v + 2) > 0) Sizes(v, Coverage(v + U16(v + 2)), v + 10, nv, tall); if (U16(v + 4) > 0) Sizes(v, Coverage(v + U16(v + 4)), v + 10 + nv * 2, nh, wide);
                }
                Present = true;
            }
            catch (IndexOutOfRangeException x) { Fault.Note(x); }
        }

        int U16(int p) { return d[p] << 8 | d[p + 1]; }
        int S16(int p) { return (short)(d[p] << 8 | d[p + 1]); }

        List<int> Coverage(int p)
        {
            var r = new List<int>(); int fmt = U16(p), n = U16(p + 2);
            if (fmt == 1) for (int i = 0; i < n; i++) r.Add(U16(p + 4 + i * 2));
            else if (fmt == 2) for (int i = 0; i < n; i++) { int s = U16(p + 4 + i * 6), e = U16(p + 6 + i * 6); for (int g = s; g <= e; g++) r.Add(g); }
            return r;
        }

        void Records(int p, Dictionary<int, double> to)
        {
            List<int> cov = Coverage(p + U16(p)); int n = U16(p + 2);
            for (int i = 0; i < n && i < cov.Count; i++) to[cov[i]] = S16(p + 4 + i * 4) / em;
        }

        void Sizes(int v, List<int> cov, int list, int n, Dictionary<int, GlyphSizes> to)
        {
            for (int i = 0; i < n && i < cov.Count; i++)
            {
                int q = v + U16(list + i * 2), a = U16(q), m = U16(q + 2); var s = new GlyphSizes { Glyphs = new int[m], Lengths = new double[m] };
                for (int k = 0; k < m; k++) { s.Glyphs[k] = U16(q + 4 + k * 4); s.Lengths[k] = U16(q + 6 + k * 4) / em; }
                if (a > 0)
                {
                    int b = q + a, parts = U16(b + 4); s.Parts = new GlyphPart[parts];
                    for (int k = 0; k < parts; k++) { int z = b + 6 + k * 10; s.Parts[k] = new GlyphPart { Glyph = U16(z), Start = U16(z + 2) / em, End = U16(z + 4) / em, Full = U16(z + 6) / em, Extender = (U16(z + 8) & 1) != 0 }; }
                }
                to[cov[i]] = s;
            }
        }

        /// <summary>How far a slanted glyph leans over its advance width.</summary>
        public double Italic(int g) { double v; return italic.TryGetValue(g, out v) ? v : 0; }
        /// <summary>Where the middle of an accent above the glyph belongs, NaN when the font does not say.</summary>
        public double Accent(int g) { double v; return accent.TryGetValue(g, out v) ? v : double.NaN; }
        public GlyphSizes Tall(int g) { GlyphSizes s; return tall.TryGetValue(g, out s) ? s : null; }
        public GlyphSizes Wide(int g) { GlyphSizes s; return wide.TryGetValue(g, out s) ? s : null; }
    }
}
