using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>Everything that decides how a piece of Office text looks. Lengths are DIP.</summary>
    sealed class RunStyle
    {
        public string Ascii = "Calibri", HAnsi, EastAsia, Complex, Symbol;
        public bool Bold, Italic, BoldCs, ItalicCs, ForceComplex, HintEastAsia;
        public double Size = 14.67, SizeCs;
        public Brush Fill = Paints.Black; public Pen Outline;
        public Brush Highlight, Shade;
        public string Underline; public Brush UnderlineFill; public bool Strike, DoubleStrike;
        public bool Caps, SmallCaps, Super, Sub, Rtl, Shadow, Emboss, Imprint;
        /// <summary>Size factor and shift of superscripts and subscripts in slides; zero for the usual values.</summary>
        public double ScriptShift;
        public double Spacing, ScaleX = 1, Raise;
        /// <summary>Pair kerning applies from this size on; negative turns it off.</summary>
        public double KernFrom = -1;
        public double FitWidth; public int FitId;            // squeeze or stretch the text to a given width
        public LinkTarget Link; public string Tip;
        public Pen Border; public double BorderSpace;
        public string Emphasis;
        public string Lang;

        TextFace ascii, hansi, eastAsia, complex, symbol;

        public RunStyle Clone()
        {
            var r = (RunStyle)MemberwiseClone();
            r.ascii = r.hansi = r.eastAsia = r.complex = r.symbol = null;
            return r;
        }

        public TextFace AsciiFace { get { return ascii ?? (ascii = TextFace.Get(Ascii, Bold, Italic)); } }
        public TextFace HAnsiFace { get { return hansi ?? (hansi = HAnsi == null || HAnsi == Ascii ? AsciiFace : TextFace.Get(HAnsi, Bold, Italic)); } }
        public TextFace EastAsiaFace { get { return eastAsia ?? (eastAsia = string.IsNullOrEmpty(EastAsia) ? HAnsiFace : TextFace.Get(EastAsia, Bold, Italic)); } }
        public TextFace ComplexFace { get { return complex ?? (complex = string.IsNullOrEmpty(Complex) ? AsciiFace : TextFace.Get(Complex, ForceComplex || Rtl ? BoldCs : Bold, ForceComplex || Rtl ? ItalicCs : Italic)); } }
        public TextFace SymbolFace { get { return symbol ?? (symbol = string.IsNullOrEmpty(Symbol) ? AsciiFace : TextFace.Get(Symbol, Bold, Italic)); } }

        public const double ScriptSize = 0.65, SuperShift = 0.33, SubShift = 0.14, SmallCapSize = 0.8;
    }

    /// <summary>Character properties needed for choosing fonts and breaking lines.</summary>
    static class Chars
    {
        public static bool IsMark(int c)
        {
            if (c < 0x300) return false;
            return c <= 0x36F || c >= 0x483 && c <= 0x489 || c >= 0x1AB0 && c <= 0x1AFF || c >= 0x1DC0 && c <= 0x1DFF || c >= 0x20D0 && c <= 0x20FF || c >= 0xFE20 && c <= 0xFE2F || c == 0x3099 || c == 0x309A;
        }

        /// <summary>Characters without a look of their own.</summary>
        public static bool IsInvisible(int c)
        {
            return c < 32 || c == 0xAD || c >= 0x200B && c <= 0x200F || c >= 0x202A && c <= 0x202E || c >= 0x2060 && c <= 0x206F || c == 0xFEFF || c >= 0xFE00 && c <= 0xFE0F || c >= 0x7F && c <= 0x9F || c >= 0xE0000 && c <= 0xE01EF || c == 0x61C || c == 0x180E;
        }

        /// <summary>Scripts whose letters change shape or position depending on their neighbours.</summary>
        public static bool IsComplex(int c)
        {
            if (c < 0x590) return false;
            return c >= 0x591 && c <= 0x5C7 && c != 0x5BE && c != 0x5C0 && c != 0x5C3 && c != 0x5C6 || c >= 0x600 && c <= 0x10FF && !(c >= 0x10A0) || c >= 0x135D && c <= 0x135F || c >= 0x1700 && c <= 0x18AF || c >= 0x1900 && c <= 0x1C7F || c >= 0x1CD0 && c <= 0x1CFF
                || c >= 0xA800 && c <= 0xA95F && c != 0xA95F || c >= 0xA980 && c <= 0xABFF || c >= 0xFB1D && c <= 0xFB1E || c >= 0xFB50 && c <= 0xFDFF || c >= 0xFE70 && c <= 0xFEFE || c >= 0x10A00 && c <= 0x11FFF || c >= 0x1E900 && c <= 0x1E95F;
        }

        /// <summary>Fonts for complex scripts apply to these.</summary>
        public static bool UsesComplexFont(int c)
        {
            return c >= 0x590 && c <= 0x7BF || c >= 0x860 && c <= 0x109F || c >= 0x1780 && c <= 0x18AF || c >= 0x1900 && c <= 0x1C7F || c >= 0xFB1D && c <= 0xFDFF || c >= 0xFE70 && c <= 0xFEFE || c >= 0xA800 && c <= 0xABFF && !(c >= 0xA960 && c <= 0xA97F);
        }

        /// <summary>Scripts written without spaces between words.</summary>
        public static bool NeedsDictionary(int c) { return c >= 0xE00 && c <= 0xEFF || c >= 0x1000 && c <= 0x109F || c >= 0x1780 && c <= 0x17FF || c >= 0x1950 && c <= 0x19DF || c >= 0x1A20 && c <= 0x1AAF || c >= 0xAA60 && c <= 0xAA7F; }

        public static bool IsHangul(int c) { return c >= 0xAC00 && c <= 0xD7A3 || c >= 0x1100 && c <= 0x11FF || c >= 0x3130 && c <= 0x318F || c >= 0xA960 && c <= 0xA97F || c >= 0xD7B0 && c <= 0xD7FF; }

        /// <summary>Ideographs and other East Asian characters between which lines may be broken.</summary>
        public static bool IsIdeographic(int c)
        {
            return c >= 0x2E80 && c <= 0x312F || c >= 0x3190 && c <= 0x4DBF || c >= 0x4E00 && c <= 0xA4CF || c >= 0xF900 && c <= 0xFAFF || c >= 0xFE30 && c <= 0xFE4F || c >= 0xFF01 && c <= 0xFF60 || c >= 0xFFE0 && c <= 0xFFE6 || c >= 0xFF61 && c <= 0xFF9F || c >= 0x20000 && c <= 0x3FFFF;
        }

        public static bool UsesEastAsianFont(int c, bool hint)
        {
            if (c < 0x100) return hint && (c == 0xA1 || c == 0xA4 || c == 0xA7 || c == 0xA8 || c == 0xAA || c == 0xAD || c == 0xAF || c >= 0xB0 && c <= 0xB4 || c >= 0xB6 && c <= 0xBA || c >= 0xBC && c <= 0xBF || c == 0xD7 || c == 0xF7);
            if (c >= 0x1100 && c <= 0x11FF || c >= 0x2E80 && c <= 0xD7FF || c >= 0xF900 && c <= 0xFAFF || c >= 0xFE30 && c <= 0xFE6F || c >= 0xFF00 && c <= 0xFFEF || c > 0xFFFF) return !(c >= 0xA4D0 && c <= 0xA95F || c >= 0xA980 && c <= 0xABFF);
            return hint && (c >= 0x2C7 && c <= 0x2DD || c >= 0x370 && c <= 0x4FF || c >= 0x2010 && c <= 0x2BFF || c >= 0xE000 && c <= 0xF8FF);
        }

        const string noStart = "!%),.:;?]}\u00A2\u00B0\u00B7\u2019\u201D\u2020\u2021\u203A\u2103\u2236\u3001\u3002\u3003\u3006\u3015\u3017\u301E\u300B\u3009\u300D\u300F\u3011\uFE5A\uFE5C\uFF01\uFF02\uFF05\uFF07\uFF09\uFF0C\uFF0E\uFF1A\uFF1B\uFF1F\uFF3D\uFF40\uFF5C\uFF5D\uFF5E\u309B\u309C\u309D\u309E\u30FB\u30FD\u30FE\uFF61\uFF63\uFF64\uFF65\u2026\u2025";
        const string noEnd = "$([{\u00A3\u00A5\u2018\u201C\u3008\u300A\u300C\u300E\u3010\u3014\u3016\u301D\uFE59\uFE5B\uFF04\uFF08\uFF0E\uFF3B\uFF5B\uFFE1\uFFE5\uFF62";
        const string hanging = ",.\u3001\u3002\uFF0C\uFF0E\uFF61\uFF64";

        public static bool NoLineStart(char c) { return noStart.IndexOf(c) >= 0; }
        public static bool NoLineEnd(char c) { return noEnd.IndexOf(c) >= 0 && c != '\uFF0E'; }
        public static bool MayHang(char c) { return hanging.IndexOf(c) >= 0; }

        public static bool IsBreakingSpace(char c) { return c == ' ' || c == '\u3000' || c == '\u1680' || c >= '\u2000' && c <= '\u200A' && c != '\u2007' || c == '\u205F'; }

        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr ubrk_open(int type, [MarshalAs(UnmanagedType.LPStr)] string locale, [MarshalAs(UnmanagedType.LPWStr)] string text, int length, ref int status);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int ubrk_next(IntPtr it);
        [DllImport("icu.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern void ubrk_close(IntPtr it);
        static bool noIcu;

        /// <summary>Places inside a text without spaces (Thai, Lao, Khmer ...) where a new word starts.</summary>
        public static List<int> WordStarts(string s)
        {
            var r = new List<int>();
            if (!noIcu)
                try
                {
                    int status = 0; IntPtr it = ubrk_open(2, "th", s, s.Length, ref status);
                    if (it != IntPtr.Zero && status <= 0)
                    {
                        for (int p = ubrk_next(it); p > 0 && p < s.Length; p = ubrk_next(it)) r.Add(p);
                        ubrk_close(it);
                        return r;
                    }
                }
                catch (DllNotFoundException) { noIcu = true; }
                catch (EntryPointNotFoundException) { noIcu = true; }
            // Without a dictionary: between syllables, as far as the letters show them.
            int last = 0;
            for (int i = 1; i < s.Length; i++)
            {
                char c = s[i]; bool lead = c >= '\u0E40' && c <= '\u0E44' || c >= '\u0EC0' && c <= '\u0EC4';
                if (lead && i - last >= 2 || i - last >= 8 && char.IsLetter(c) && !(s[i - 1] >= '\u0E40' && s[i - 1] <= '\u0E44') && s[i - 1] != '\u17D2') { r.Add(i); last = i; }
            }
            return r;
        }
    }
}
