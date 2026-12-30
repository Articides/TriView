using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TriView.Pdf
{
    /// <summary>Assembles the glyphs of a page into lines and words.</summary>
    sealed class TextCollector
    {
        public readonly TextPage Page = new TextPage();

        // Span being built
        readonly StringBuilder sb = new StringBuilder(); readonly List<double> xs = new List<double>();
        Mat m, inv; double size, asc, desc; bool open, newLine, space, any;
        // Position after the last glyph, also across spans
        double lastX, lastY, startX, startY, dirX = 1, dirY, lastSize, lastTrack; bool rtl;

        // Text drawn twice with a tiny offset imitates bold type.
        readonly HashSet<long> seen = new HashSet<long>();

        string actual; bool actualHas; Mat actualM; double actualEnd, actualAsc, actualDesc, actualTrack;

        public void BeginActual(string s) { if (actual == null) { actual = s; actualHas = false; } }

        public void EndActual()
        {
            string s = actual; actual = null;
            if (s == null || !actualHas || s.Length == 0) return;
            Add(s, actualM, actualEnd, actualAsc, actualDesc, actualTrack);
        }

        /// <param name="em">Glyph space (1 unit = font size, y up) to page space in DIP (y down).</param>
        /// <param name="track">Extra space after every character, in units of the font size.</param>
        public void Glyph(PdfGlyph g, Mat em, PdfFont f, double track)
        {
            double w = g.Width, a = f.Ascent, d = f.Descent;
            if (f.Vertical)
            {
                // The line runs downwards through the middle of the characters.
                em = new Mat(0, -1, 1, 0, g.VX, g.VY).Mul(em); w = Math.Abs(g.WY); a = d = 0.5; track = -track;
            }
            if (actual != null)
            {
                if (!actualHas) { actualHas = true; actualM = em; actualEnd = w; actualAsc = a; actualDesc = d; actualTrack = track; }
                else
                {
                    Mat ai; if (actualM.Invert(out ai)) actualEnd = Math.Max(actualEnd, ai.X(em.X(w, 0), em.Y(w, 0)));
                }
                return;
            }
            string s = g.Text;
            if (string.IsNullOrEmpty(s)) return;
            if (s.Length == 1 && (s[0] < 32 && s[0] != 9 || s[0] == 0x7F)) return;
            Add(s, em, w, a, d, track);
        }

        void Add(string s, Mat em, double w, double a, double d, double track)
        {
            double sx = Math.Sqrt(em.A * em.A + em.B * em.B), sy = Math.Sqrt(em.C * em.C + em.D * em.D);
            if (sx < 1e-6 || sy < 1e-6 || double.IsNaN(sx + sy)) return;
            double dx = em.A / sx, dy = em.B / sx, ox = em.E, oy = em.F, width = w * sx;
            bool blank = string.IsNullOrWhiteSpace(s), right = false;
            if (!blank && s[0] >= 0x590 && Bidi.Needed(s))
            {
                // Right-to-left text is collected in visual order and sorted out line by line at the end.
                rtl = right = true;
                if (s.Any(c => c >= 0xFB1D && c <= 0xFDFF || c >= 0xFE70 && c <= 0xFEFC)) s = s.Normalize(NormalizationForm.FormKC);
                if (s.Length > 1) { char[] r = s.ToCharArray(); Array.Reverse(r); s = new string(r); }
            }
            if (!blank)
            {
                // Ignore a repeat of the same character at the same place.
                double q = Math.Max(0.5, sy * 0.12); long cx = (long)Math.Round(ox / q), cy = (long)Math.Round(oy / q); int h = s.GetHashCode() & 0xFFFF; bool dup = false;
                for (int i = -1; i <= 1 && !dup; i++) for (int k = -1; k <= 1 && !dup; k++) dup = seen.Contains(((cx + i) << 40) ^ (((cy + k) & 0xFFFFFF) << 16) ^ (uint)h);
                if (dup) return;
                seen.Add((cx << 40) ^ ((cy & 0xFFFFFF) << 16) ^ (uint)h);
            }
            bool join = false, line = true, gap = false;
            if (any)
            {
                double relX = (ox - lastX) * dirX + (oy - lastY) * dirY - lastTrack, relY = -(ox - lastX) * dirY + (oy - lastY) * dirX;
                double big = Math.Max(sy, lastSize), small = Math.Min(sy, lastSize);
                if (dx * dirX + dy * dirY > 0.985 && Math.Abs(relY) < 0.6 * big && relX > -0.6 * big)
                {
                    line = false; gap = relX > 0.16 * small;
                    join = open && Math.Abs(relY) < 0.05 * big && Math.Abs(sy - size) < 0.05 * size && relX > -0.35 * big && relX < 1.2 * small;
                }
                else if (rtl && dx * dirX + dy * dirY > 0.985 && Math.Abs(relY) < 0.6 * big)
                {
                    // The next character to the left of the last one.
                    double left = (startX - ox) * dirX + (startY - oy) * dirY - width;
                    if (left > -0.6 * big && left < 2 * big && (right || blank || left < 0.6 * big)) line = false;
                }
            }
            if (blank)
            {
                if (join) { SetEnd(ox, oy); sb.Append(' '); xs.Add(inv.X(ox + dx * width, oy + dy * width)); }
                else
                {
                    // A blank never starts a span; it only says how the next one is separated from the last.
                    Flush();
                    if (any && line) pendingLine = true; else if (any) pendingSpace = true;
                }
                any = true;
                Remember(ox, oy, dx, dy, width, sy, track * sx);
                return;
            }
            if (!join)
            {
                Flush();
                m = new Mat(dx, dy, -dy, dx, ox, oy); m.Invert(out inv);
                size = sy; asc = a * sy; desc = d * sy; open = true; newLine = any && (line || pendingLine); space = gap || pendingSpace;
                xs.Clear(); sb.Length = 0; xs.Add(0);
            }
            else
            {
                if (gap && sb[sb.Length - 1] != ' ') { sb.Append(' '); xs.Add(0); }
                SetEnd(ox, oy);
                asc = Math.Max(asc, a * sy); desc = Math.Max(desc, d * sy);
            }
            pendingSpace = pendingLine = false;
            double x0 = xs[xs.Count - 1], x1 = inv.X(ox + dx * width, oy + dy * width);
            for (int i = 0; i < s.Length; i++) { sb.Append(s[i]); xs.Add(x0 + (x1 - x0) * (i + 1) / s.Length); }
            any = true;
            Remember(ox, oy, dx, dy, width, sy, track * sx);
        }

        bool pendingSpace, pendingLine;

        void SetEnd(double ox, double oy) { xs[xs.Count - 1] = inv.X(ox, oy); }

        void Remember(double ox, double oy, double dx, double dy, double width, double sy, double track)
        {
            startX = ox; startY = oy; lastX = ox + dx * width; lastY = oy + dy * width; dirX = dx; dirY = dy; lastSize = sy; lastTrack = track;
        }

        void Flush()
        {
            if (!open) return;
            open = false;
            string t = sb.ToString();
            if (t.Length == 0) return;
            Page.Add(new TextSpan { Text = t, X = xs.ToArray(), M = m, Ascent = asc, Descent = desc, NewLine = newLine, Space = space });
        }

        // ------------------------------------------------------------------ right-to-left lines

        sealed class Cell { public char C; public double P0, P1, Q, Asc, Desc; public bool Gap; }

        public TextPage Finish()
        {
            Flush();
            if (!rtl) return Page;
            var r = new TextPage(); List<TextSpan> l = Page.Spans;
            for (int i = 0, j; i < l.Count; i = j)
            {
                for (j = i + 1; j < l.Count && !l[j].NewLine; ) j++;
                bool any = false;
                for (int k = i; k < j && !any; k++) any = Bidi.Needed(l[k].Text);
                if (any) Logical(l, i, j, r); else for (int k = i; k < j; k++) r.Add(l[k]);
            }
            return r;
        }

        /// <summary>Puts the characters of a line, given by their positions, into reading order.</summary>
        static void Logical(List<TextSpan> l, int from, int to, TextPage into)
        {
            Mat m = l[from].M; double dx = m.A, dy = m.B; var cells = new List<Cell>();
            for (int k = from; k < to; k++)
            {
                TextSpan s = l[k]; double p = s.M.E * dx + s.M.F * dy, q = -s.M.E * dy + s.M.F * dx;
                for (int i = 0; i < s.Text.Length; i++) cells.Add(new Cell { C = s.Text[i], P0 = p + Math.Min(s.X[i], s.X[i + 1]), P1 = p + Math.Max(s.X[i], s.X[i + 1]), Q = q, Asc = s.Ascent, Desc = s.Descent });
            }
            cells = cells.OrderBy(c => c.P0 + c.P1).ToList();
            for (int i = 1; i < cells.Count; i++)
            {
                Cell a = cells[i - 1], b = cells[i];
                if (a.C != ' ' && b.C != ' ' && b.P0 - a.P1 > 0.16 * Math.Min(a.Asc + a.Desc, b.Asc + b.Desc)) cells.Insert(i, new Cell { C = ' ', Gap = true, P0 = a.P1, P1 = b.P0, Q = a.Q });
            }
            int r = 0, w = 0; var sb = new StringBuilder();
            foreach (Cell c in cells) { sb.Append(c.C); if (Bidi.IsRtl(c.C)) r++; else if (char.IsLetter(c.C)) w++; }
            byte[] lv = Bidi.Levels(sb.ToString(), r >= w ? 1 : 0, null); int[] order = Bidi.Order(lv);
            bool first = true, space = false;
            for (int i = 0, j; i < order.Length; i = j)
            {
                Cell c = cells[order[i]]; j = i + 1;
                if (c.Gap) { space = true; continue; }
                bool back = lv[order[i]] % 2 == 1; int step = back ? -1 : 1;
                while (j < order.Length && order[j] == order[j - 1] + step && lv[order[j]] % 2 == (back ? 1 : 0) && !cells[order[j]].Gap && Math.Abs(cells[order[j]].Q - c.Q) < 0.1 * c.Asc && Math.Abs(cells[order[j]].Asc - c.Asc) < 0.1 * c.Asc) j++;
                double org = back ? c.P1 : c.P0; var t = new StringBuilder(); var x = new double[j - i + 1];
                for (int k = i; k < j; k++) { Cell e = cells[order[k]]; t.Append(back ? Bidi.Mirror(e.C) : e.C); x[k - i + 1] = (back ? e.P0 : e.P1) - org; }
                into.Add(new TextSpan { Text = t.ToString(), X = x, M = new Mat(dx, dy, -dy, dx, org * dx - c.Q * dy, org * dy + c.Q * dx), Ascent = c.Asc, Descent = c.Desc, NewLine = first && l[from].NewLine, Space = space });
                first = space = false;
            }
        }
    }
}
