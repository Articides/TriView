using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>Character properties of text in shapes while they are inherited from the theme down to the single run.</summary>
    sealed class TextFormat
    {
        public double Size = 18, Spacing, Baseline, Kern = -1; public bool Bold, Italic; public string Latin = "+mn-lt", EastAsia = "+mn-ea", Complex = "+mn-cs", Symbol, Under, Strike, Caps, Lang;
        public El Fill, Line, Highlight, UnderFill, Effects; public Color? Ink; public El Link;

        public TextFormat Clone() { return (TextFormat)MemberwiseClone(); }

        public void CopyFrom(TextFormat o)
        {
            Size = o.Size; Spacing = o.Spacing; Baseline = o.Baseline; Kern = o.Kern; Bold = o.Bold; Italic = o.Italic; Latin = o.Latin; EastAsia = o.EastAsia; Complex = o.Complex; Symbol = o.Symbol; Under = o.Under; Strike = o.Strike; Caps = o.Caps; Lang = o.Lang; Fill = o.Fill; Line = o.Line; Highlight = o.Highlight; UnderFill = o.UnderFill; Effects = o.Effects; Ink = o.Ink; Link = o.Link;
        }

        public TextFormat Apply(El e)
        {
            if (e == null) return this;
            if (e.Has("sz")) Size = Math.Max(0.5, Math.Min(4000, e.Dbl("sz", 1800) / 100)); Bold = e.Bool("b", Bold); Italic = e.Bool("i", Italic); if (e.Has("u")) Under = e.A("u"); if (e.Has("strike")) Strike = e.A("strike"); if (e.Has("cap")) Caps = e.A("cap");
            if (e.Has("spc")) Spacing = Num.Length(e.A("spc"), Num.Pt / 100, 0); if (e.Has("baseline")) Baseline = Picture.Fraction(e.A("baseline"), 0); if (e.Has("kern")) Kern = e.Dbl("kern", 0) / 100; if (e.Has("lang")) Lang = e.A("lang");
            foreach (El k in e.Kids)
                switch (k.Name)
                {
                    case "a:latin": Latin = Name(k, Latin); break; case "a:ea": EastAsia = Name(k, EastAsia); break; case "a:cs": Complex = Name(k, Complex); break; case "a:sym": Symbol = Name(k, Symbol); break;
                    case "a:ln": Line = k; break; case "a:highlight": Highlight = k; break; case "a:uFill": UnderFill = k; break; case "a:uFillTx": UnderFill = null; break; case "a:effectLst": Effects = k; break; case "a:hlinkClick": Link = k; break;
                    case "a:noFill": case "a:solidFill": case "a:gradFill": case "a:blipFill": case "a:pattFill": Fill = k; break;
                }
            return this;
        }

        static string Name(El e, string old) { string n = e.A("typeface"); return string.IsNullOrEmpty(n) ? old : n; }

        static readonly Dictionary<string, string> lines = new Dictionary<string, string> { { "sng", "single" }, { "dbl", "double" }, { "heavy", "thick" }, { "dotted", "dotted" }, { "dottedHeavy", "dottedHeavy" }, { "dash", "dash" }, { "dashHeavy", "dashedHeavy" }, { "dashLong", "dashLong" }, { "dashLongHeavy", "dashLongHeavy" }, { "dotDash", "dotDash" }, { "dotDashHeavy", "dashDotHeavy" }, { "dotDotDash", "dotDotDash" }, { "dotDotDashHeavy", "dashDotDotHeavy" }, { "wavy", "wave" }, { "wavyHeavy", "wavyHeavy" }, { "wavyDbl", "wavyDouble" }, { "words", "words" } };

        /// <param name="scale">Factor of text that is shrunk to fit its box.</param>
        public RunStyle Style(TextPlace at, double scale)
        {
            Theme th = at.C.Theme; double size = Size * scale * Num.Pt;
            var s = new RunStyle { Size = size, Bold = Bold, Italic = Italic, BoldCs = Bold, ItalicCs = Italic, Ascii = th.Font(Latin, Lang), EastAsia = th.Font(EastAsia, Lang), Complex = th.Font(Complex, Lang), Symbol = Symbol == null ? null : th.Font(Symbol, Lang), Spacing = Spacing * scale, Caps = Caps == "all", SmallCaps = Caps == "small", Lang = Lang, KernFrom = Kern >= 0 ? Kern * Num.Pt - 0.01 : -1 };
            if (string.IsNullOrEmpty(s.Ascii)) s.Ascii = th.MinorLatin; if (string.IsNullOrEmpty(s.EastAsia)) s.EastAsia = null;
            if (Baseline != 0) { s.Size = size * 0.667; s.Raise = Baseline * size; }
            string u; if (Under != null && lines.TryGetValue(Under, out u)) s.Underline = u; s.Strike = Strike == "sngStrike"; s.DoubleStrike = Strike == "dblStrike";
            Color plain = Ink ?? at.C.Scheme("tx1"); s.Fill = Fill == null ? Paints.Solid(plain) : Fill.Name == "a:noFill" ? (Brush)Brushes.Transparent : at.Paint.TextFill(Fill, at.C) ?? Paints.Solid(plain);
            if (Line != null && ShapePainter.FillOf(Line) != null && ShapePainter.FillOf(Line).Name != "a:noFill") s.Outline = at.Paint.TextOutline(Line, at.C);
            if (Highlight != null) { El c = OfficeColor.Child(Highlight); if (c != null) s.Highlight = Paints.Solid(OfficeColor.Resolve(c, at.C)); }
            if (UnderFill != null) { El f = ShapePainter.FillOf(UnderFill); if (f != null) s.UnderlineFill = at.Paint.TextFill(f, at.C); }
            if (Effects != null && (Effects.K("a:outerShdw") != null || Effects.K("a:prstShdw") != null)) s.Shadow = true;
            if (Link != null)
            {
                LinkTarget t = at.Link == null ? null : at.Link(Link);
                if (t != null) { s.Link = t; s.Tip = string.IsNullOrEmpty(Link.A("tooltip")) ? t.Uri : Link.A("tooltip"); El own = Link.Find("x:hlinkClr"); if (own == null || own.A("val") != "tx") { s.Fill = Paints.Solid(at.C.Scheme("hlink")); } if (s.Underline == null) s.Underline = "single"; }
            }
            return s;
        }
    }

    /// <summary>Paragraph properties of text in shapes.</summary>
    sealed class LineFormat
    {
        public double Left, Right, First, DefaultTab = 96; public string Align = "l", FontAlign; public bool Rtl, LatinBreak, Hang = true; public El Spacing, Before, After, Tabs, Bullet, BulletColor, BulletSize, BulletFont; public TextFormat Run = new TextFormat();

        public void Apply(El e, bool run)
        {
            if (e == null) return;
            if (e.Has("marL")) Left = Num.Length(e.A("marL"), Num.Emu, 0); if (e.Has("marR")) Right = Num.Length(e.A("marR"), Num.Emu, 0); if (e.Has("indent")) First = Num.Length(e.A("indent"), Num.Emu, 0); if (e.Has("defTabSz")) DefaultTab = Math.Max(1, Num.Length(e.A("defTabSz"), Num.Emu, 96));
            if (e.Has("algn")) Align = e.A("algn"); if (e.Has("fontAlgn")) FontAlign = e.A("fontAlgn"); Rtl = e.Bool("rtl", Rtl); LatinBreak = e.Bool("latinLnBrk", LatinBreak); Hang = e.Bool("hangingPunct", Hang);
            foreach (El k in e.Kids)
                switch (k.Name)
                {
                    case "a:lnSpc": Spacing = k; break; case "a:spcBef": Before = k; break; case "a:spcAft": After = k; break; case "a:tabLst": Tabs = k; break;
                    case "a:buNone": case "a:buAutoNum": case "a:buChar": case "a:buBlip": Bullet = k; break; case "a:buClr": BulletColor = k; break; case "a:buClrTx": BulletColor = null; break;
                    case "a:buSzPct": case "a:buSzPts": BulletSize = k; break; case "a:buSzTx": BulletSize = null; break; case "a:buFont": BulletFont = k; break; case "a:buFontTx": BulletFont = null; break; case "a:defRPr": if (run) Run.Apply(k); break;
                }
        }
    }

    /// <summary>What text needs to know about the place where it stands.</summary>
    sealed class TextPlace
    {
        public ColorContext C; public string Part; public ShapePainter Paint; public Func<El, LinkTarget> Link; public Func<string, string, string> Field;
        /// <summary>List styles from the general to the special one.</summary>
        public List<El> Styles = new List<El>();
        /// <summary>Applied after the first style, before the others: font and colour that a shape style asks for.</summary>
        public Action<TextFormat> Shape;
    }
}
