using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TriView
{
    /// <summary>A piece of text on one baseline.</summary>
    sealed class TextSpan
    {
        public string Text;
        /// <summary>Caret positions along the baseline, one more than there are characters.</summary>
        public double[] X;
        /// <summary>Span space (x along the baseline, y downwards) to page space in DIP.</summary>
        public Mat M;
        public double Ascent, Descent;               // distance above and below the baseline, both positive
        public bool NewLine;                         // starts a new line
        public bool Space;                           // separated from the previous span by a gap

        // Filled in by TextPage: position of the first character in the page's text.
        public int Start;
        public int End { get { return Start + Text.Length; } }
    }

    struct Quad { public double X0, Y0, X1, Y1, X2, Y2, X3, Y3; }

    /// <summary>All text of a page with positions: the basis for selecting, copying and searching.</summary>
    sealed class TextPage
    {
        public readonly List<TextSpan> Spans = new List<TextSpan>();
        string text;

        public void Add(TextSpan s) { if (s.Text.Length > 0) { Spans.Add(s); text = null; } }

        /// <summary>The page as plain text; lines end with a line feed.</summary>
        public string Text
        {
            get
            {
                if (text == null)
                {
                    var sb = new StringBuilder();
                    foreach (TextSpan s in Spans)
                    {
                        if (sb.Length > 0)
                        {
                            char last = sb[sb.Length - 1];
                            if (s.NewLine) sb.Append('\n');
                            else if (s.Space && last != ' ' && s.Text[0] != ' ') sb.Append(' ');
                        }
                        s.Start = sb.Length;
                        sb.Append(s.Text);
                    }
                    text = sb.ToString();
                }
                return text;
            }
        }

        public string Substring(int from, int to)
        {
            string t = Text;
            from = Math.Max(0, Math.Min(from, t.Length)); to = Math.Max(from, Math.Min(to, t.Length));
            return t.Substring(from, to - from).Replace("\u00AD\n", "").Replace("\u00AD", "").Replace("\n", Environment.NewLine);
        }

        /// <summary>Highlight areas for a range of characters.</summary>
        public List<Quad> Quads(int from, int to)
        {
            var r = new List<Quad>(); string t = Text;
            foreach (TextSpan s in Spans)
            {
                int a = Math.Max(from, s.Start) - s.Start, b = Math.Min(to, s.End) - s.Start;
                if (b <= a) continue;
                double x0 = Math.Min(s.X[a], s.X[b]), x1 = Math.Max(s.X[a], s.X[b]);
                Mat m = s.M;
                r.Add(new Quad
                {
                    X0 = m.X(x0, -s.Ascent), Y0 = m.Y(x0, -s.Ascent), X1 = m.X(x1, -s.Ascent), Y1 = m.Y(x1, -s.Ascent),
                    X2 = m.X(x1, s.Descent), Y2 = m.Y(x1, s.Descent), X3 = m.X(x0, s.Descent), Y3 = m.Y(x0, s.Descent)
                });
            }
            return r;
        }

        /// <summary>Character position closest to a point. <paramref name="inside"/> tells whether the point is on text.</summary>
        public int HitTest(double px, double py, out bool inside)
        {
            string t = Text;
            double best = double.MaxValue; int pos = -1; inside = false;
            foreach (TextSpan s in Spans)
            {
                Mat inv;
                if (!s.M.Invert(out inv)) continue;
                double x = inv.X(px, py), y = inv.Y(px, py), scale = s.M.MeanScale;
                double lo = Math.Min(s.X[0], s.X[s.X.Length - 1]), hi = Math.Max(s.X[0], s.X[s.X.Length - 1]);
                double dx = x < lo ? lo - x : x > hi ? x - hi : 0, dy = y < -s.Ascent ? -s.Ascent - y : y > s.Descent ? y - s.Descent : 0;
                // Being on the right line matters more than being near horizontally.
                double d = (dy * 4 + dx) * scale;
                if (d >= best) continue;
                best = d;
                int k = 0; double bd = double.MaxValue;
                for (int i = 0; i < s.X.Length; i++) { double e = Math.Abs(s.X[i] - x); if (e < bd) { bd = e; k = i; } }
                pos = s.Start + k;
                inside = dx == 0 && dy == 0;
            }
            return pos;
        }

        /// <summary>Range of the word around a character position.</summary>
        public void Word(int pos, out int from, out int to)
        {
            string t = Text;
            from = to = Math.Max(0, Math.Min(pos, t.Length));
            if (t.Length == 0) return;
            if (from == t.Length || (!IsWord(t[from]) && from > 0 && IsWord(t[from - 1]))) from--;
            to = from;
            if (!IsWord(t[from])) { to = from + 1; return; }
            while (from > 0 && IsWord(t[from - 1])) from--;
            while (to < t.Length && IsWord(t[to])) to++;
        }

        static bool IsWord(char c) { return char.IsLetterOrDigit(c) || c == '_' || c == '\'' || c == '\u2019' || c == '\u00AD' || char.IsSurrogate(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark; }

        public void Line(int pos, out int from, out int to)
        {
            string t = Text;
            pos = Math.Max(0, Math.Min(pos, t.Length));
            from = pos == 0 ? 0 : t.LastIndexOf('\n', pos - 1) + 1;
            to = t.IndexOf('\n', pos); if (to < 0) to = t.Length;
        }

        /// <summary>Positions (start, end) of all matches. White space in the query matches any run of white space.</summary>
        public List<int[]> Find(string query, bool matchCase, bool wholeWord)
        {
            var r = new List<int[]>();
            var map = new List<int>(); string hay = Fold(Text, matchCase, map), q = Fold(query, matchCase, null).Trim(' ');
            if (q.Length == 0) return r;
            for (int i = hay.IndexOf(q, StringComparison.Ordinal); i >= 0; i = hay.IndexOf(q, i + 1, StringComparison.Ordinal))
            {
                int a = map[i], b = map[i + q.Length - 1] + 1;
                if (wholeWord && ((i > 0 && char.IsLetterOrDigit(hay[i - 1])) || (i + q.Length < hay.Length && char.IsLetterOrDigit(hay[i + q.Length])))) continue;
                r.Add(new[] { a, b });
                i += q.Length - 1;
                if (i + 1 >= hay.Length) break;
            }
            return r;
        }

        /// <summary>Folds case, ligatures, quotes, dashes and white space so that search finds what people type.</summary>
        static string Fold(string s, bool matchCase, List<int> map)
        {
            var sb = new StringBuilder(s.Length); bool space = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i]; string add;
                if (c == '\u00AD') continue;
                if (char.IsWhiteSpace(c) || c == '\u200B') { if (space) continue; space = true; add = " "; }
                else
                {
                    space = false;
                    if (c == '\u2018' || c == '\u2019' || c == '\u201B') add = "'";
                    else if (c == '\u201C' || c == '\u201D' || c == '\u201E') add = "\"";
                    else if (c == '\u2010' || c == '\u2011' || c == '\u2012' || c == '\u2013' || c == '\u2014' || c == '\u2212') add = "-";
                    else if (c >= '\uFB00' && c <= '\uFB06') add = c.ToString().Normalize(NormalizationForm.FormKD);
                    else add = c.ToString();
                    if (!matchCase) add = add.ToLowerInvariant();
                }
                sb.Append(add);
                if (map != null) for (int k = 0; k < add.Length; k++) map.Add(i);
            }
            return sb.ToString();
        }
    }
}
