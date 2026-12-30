using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TriView.Word
{
    /// <summary>One column of text on a page.</summary>
    sealed class Column
    {
        public double X, Width, Top, Bottom; public List<Item> Items = new List<Item>(); public List<Item> Notes = new List<Item>(); public double NoteHeight; public bool Continued; public SectionProps Sec; public int Index, FirstLineNumber;
    }

    /// <summary>A page with everything that has been placed on it.</summary>
    sealed class PageLayout
    {
        public int Index, Number; public string NumberText; public SectionProps Sec; public double Left, BodyTop, BodyBottom; public bool FirstOfSection;
        public readonly List<Column> Columns = new List<Column>(); public readonly List<Float> Floats = new List<Float>(); public string Header, Footer; public double HeaderHeight, FooterHeight;
    }

    sealed class FrameBlock : Block { public List<El> Paras = new List<El>(); public El Frame; }

    sealed partial class WordDocument
    {
        readonly List<PageLayout> pages = new List<PageLayout>();

        // ------------------------------------------------------------------ the pages of the document

        sealed class Body : Host
        {
            readonly WordDocument d; public PageLayout Page; public Column Col; List<Note> carry = new List<Note>();
            public Body(WordDocument d) { this.d = d; Floats = new List<Float>(); }

            public override bool CanBreak { get { return true; } }
            public override double Bottom { get { return Col.Bottom - Col.NoteHeight; } }
            /// <summary>A section that starts in the middle of a page is not at the top; its text may still move to the next page.</summary>
            public override bool AtTop { get { return Items.Count == 0 && Col.Top <= Page.BodyTop + 0.5; } }

            void Enter(Column c)
            {
                Col = c; Items = c.Items; Width = c.Width; AreaX = c.X; AreaY = 0; Y = c.Top; Section = c.Sec; Floats = Page.Floats; Last = null; LastBox = null; Serial++;
                if (carry.Count > 0) { var l = carry; carry = new List<Note>(); c.Continued = true; foreach (Note n in l) PlaceNote(n, c.Top); }
            }

            void Columns(SectionProps s, double top)
            {
                for (int i = 0; i < s.ColX.Length; i++)
                {
                    int k = s.Bidi ? s.ColX.Length - 1 - i : i; double x = s.Bidi ? s.TextWidth - s.ColX[i] - s.ColW[i] : s.ColX[i]; if (k < 0) k = 0;
                    Page.Columns.Add(new Column { X = Page.Left + x, Width = s.ColW[i], Top = top, Bottom = Page.BodyBottom, Sec = s, Index = i });
                }
            }

            public void NewPage(SectionProps s, bool first)
            {
                Page = d.AddPage(s, first); int k = Page.Columns.Count; Columns(s, Page.BodyTop); PageNumber = Page.Number; Enter(Page.Columns[k]);
            }

            /// <summary>Starts a section in the middle of a page.</summary>
            public void Continue(SectionProps s)
            {
                ParaBlock last = Last; ParaBox box = LastBox; double y = Y; bool top = Items.Count == 0 && Col.Index == 0; int k = Page.Columns.Count;
                double after = last == null ? 0 : last.P.After; y += box == null ? 0 : box.Below;
                foreach (Column c in Page.Columns) if (c.NoteHeight > 0 && c.Sec != s) { Page.BodyBottom = Math.Min(Page.BodyBottom, c.Bottom - c.NoteHeight); }
                Columns(s, top ? y : y); Enter(Page.Columns[k]);
                if (!top) { Last = last; pendingAfter = after; }
            }
            public double pendingAfter;

            public override void NextArea(bool full)
            {
                int i = Page.Columns.IndexOf(Col); AfterFull = full;
                if (i + 1 < Page.Columns.Count && Page.Columns[i + 1].Sec == Col.Sec) Enter(Page.Columns[i + 1]);
                else NewPage(Section, false);
            }

            public override void NextPage() { AfterFull = false; NewPage(Section, false); }

            // ---------------------------------------------------------- footnotes

            double Separator { get { return d.SeparatorHeight(Section); } }

            public override bool NotesFit(List<Note> notes, double bottom)
            {
                if (notes == null) return true;
                double room = Bottom - bottom - (Col.Notes.Count == 0 ? Separator : 0);
                for (int i = 0; i < notes.Count; i++)
                {
                    d.LayoutNote(notes[i], Width, this);
                    if (notes[i].Height <= room + 0.05) { room -= notes[i].Height; continue; }
                    // A long note may continue on the next page, but not with a single line here.
                    if (i < notes.Count - 1 || notes[i].Items.Count < 4) return false;
                    return notes[i].Items[1].Bottom <= room;
                }
                return true;
            }

            public override void Add(Item it)
            {
                Items.Add(it);
                if (it.Notes != null) foreach (Note n in it.Notes) { d.LayoutNote(n, Width, this); PlaceNote(n, it.Bottom); }
            }

            void PlaceNote(Note n, double bottom)
            {
                double before = Col.Notes.Count == 0 ? Separator : 0, room = Bottom - bottom - before; if (n.Items.Count == 0) return;
                double start = n.Items[0].Top, used = Col.NoteHeight + before; int k = 0; bool any = false;
                for (; k < n.Items.Count; k++)
                {
                    Item i = n.Items[k];
                    if (i.Bottom - start > room + 0.05 && (any || carry.Count > 0 || Col.Notes.Count > 0 || bottom > Col.Top + 1)) break;
                    Col.Notes.Add(i.Moved(used + i.Top - start)); Col.NoteHeight = used + i.Bottom - start; any = true;
                }
                if (k < n.Items.Count) carry.Add(new Note { Id = n.Id, Label = n.Label, Items = n.Items.GetRange(k, n.Items.Count - k), Height = n.Items[n.Items.Count - 1].Bottom - n.Items[k].Top });
            }

            /// <summary>Notes that did not fit on the last page get pages of their own.</summary>
            public void Finish() { for (int i = 0; carry.Count > 0 && i < 200; i++) { NextArea(true); Items.Add(new Item { Top = Y, Height = 0 }); } }

            public override Item RemoveLast()
            {
                Item i = base.RemoveLast();
                if (i.Notes != null)
                {
                    // Rebuild the note area from the items that stay.
                    var keep = new List<Item>(Items); Col.Notes.Clear(); Col.NoteHeight = 0; carry.Clear(); Items.Clear(); foreach (Item k in keep) Add(k);
                }
                return i;
            }

            sealed class State
            {
                public int Pages, Column, Items, Notes, Floats, Serial; public double Y, NoteHeight, After; public ParaBlock Last; public ParaBox Box; public bool Full, Continued; public List<Note> Carry; public PageLayout Page; public SectionProps Sec;
            }

            public override object Save()
            {
                return new State { Pages = d.pages.Count, Column = Page.Columns.IndexOf(Col), Items = Items.Count, Notes = Col.Notes.Count, Floats = Page.Floats.Count, Serial = Serial, Y = Y, NoteHeight = Col.NoteHeight, Last = Last, Box = LastBox, Full = AfterFull, Carry = new List<Note>(carry), Page = Page, Continued = Col.Continued, After = pendingAfter, Sec = Section };
            }

            public override void Restore(object o)
            {
                var s = (State)o; d.pages.RemoveRange(s.Pages, d.pages.Count - s.Pages); Page = s.Page;
                for (int i = s.Column + 1; i < Page.Columns.Count; i++) { Column c = Page.Columns[i]; c.Items.Clear(); c.Notes.Clear(); c.NoteHeight = 0; c.Continued = false; }
                Col = Page.Columns[s.Column]; Items = Col.Items; Items.RemoveRange(s.Items, Items.Count - s.Items); Col.Notes.RemoveRange(s.Notes, Col.Notes.Count - s.Notes); Col.NoteHeight = s.NoteHeight; Col.Continued = s.Continued;
                Page.Floats.RemoveRange(s.Floats, Page.Floats.Count - s.Floats); Floats = Page.Floats; Width = Col.Width; AreaX = Col.X; Section = s.Sec; Y = s.Y; Last = s.Last; LastBox = s.Box; AfterFull = s.Full; carry = new List<Note>(s.Carry); PageNumber = Page.Number; pendingAfter = s.After;
                Serial++;
            }
        }

        PageLayout AddPage(SectionProps s, bool first)
        {
            var p = new PageLayout { Index = pages.Count, Sec = s, FirstOfSection = first }; int prev = pages.Count == 0 ? 0 : pages[pages.Count - 1].Number;
            p.Number = first && s.NumStart >= 0 ? s.NumStart : prev + 1;
            if (first && pages.Count > 0) { if (s.Type == "evenPage" && p.Number % 2 != 0) p.Number++; if (s.Type == "oddPage" && p.Number % 2 == 0) p.Number++; }
            p.NumberText = Numerals.Format(p.Number, s.NumFormat);
            int k = s.TitlePage && first ? 1 : evenOdd && p.Number % 2 == 0 ? 2 : 0;
            p.Header = s.Headers[k]; p.Footer = s.Footers[k];
            bool swap = mirrorMargins && p.Number % 2 == 0; p.Left = swap ? s.Right : s.Left; if (s.GutterRight == swap) p.Left += s.Gutter;
            p.HeaderHeight = HeaderHeight(p.Header, s); p.FooterHeight = HeaderHeight(p.Footer, s);
            p.BodyTop = s.TopExact || p.Header == null ? s.Top : Math.Max(s.Top, s.Header + p.HeaderHeight); p.BodyBottom = s.H - (s.BottomExact || p.Footer == null ? s.Bottom : Math.Max(s.Bottom, s.Footer + p.FooterHeight));
            if (p.BodyBottom - p.BodyTop < 40) { p.BodyTop = Math.Min(s.Top, s.H * 0.3); p.BodyBottom = Math.Max(s.H - s.Bottom, p.BodyTop + 40); }
            pages.Add(p);
            if (pages.Count > 20000) throw new DocumentException("The document has too many pages.");
            return p;
        }

        // ------------------------------------------------------------------ headers and footers

        struct HeaderKey { public string Part; public SectionProps Sec; }
        readonly Dictionary<HeaderKey, double> headerHeights = new Dictionary<HeaderKey, double>();

        double HeaderHeight(string part, SectionProps s)
        {
            if (part == null) return 0;
            var k = new HeaderKey { Part = part, Sec = s }; double h;
            if (headerHeights.TryGetValue(k, out h)) return h;
            Galley g = LayoutHeader(part, s, null, s.Header);
            return headerHeights[k] = g == null ? 0 : g.Y;
        }

        Galley LayoutHeader(string part, SectionProps s, PageLayout page, double top)
        {
            El root = pkg.Xml(part); if (root == null) return null;
            var g = new Galley(s.TextWidth, null) { Section = s, InHeader = true, AreaX = page == null ? s.Left : page.Left, AreaY = top, PageNumber = page == null ? 1 : page.Number };
            var story = new Story { Part = part, Header = true, Section = s, Host = g, Page = page == null ? "1" : page.NumberText, Pages = page == null ? "1" : pages.Count.ToString(), SectionPages = "1", SectionNumber = (s.Index + 1).ToString(), OnPage = page };
            if (page != null) { int n = 0; foreach (PageLayout q in pages) if (q.Sec == page.Sec) n++; story.SectionPages = n.ToString(); }
            LayoutBlocks(g, root.Kids, story);
            g.End();
            return g;
        }

        // ------------------------------------------------------------------ footnotes

        double SeparatorHeight(SectionProps s)
        {
            if (separatorHeight >= 0) return separatorHeight;
            // An ordinary empty paragraph that carries the line.
            El sep = null; El root = pkg.Xml(footnotePart); if (root != null) foreach (El e in root.Ks("w:footnote")) if (e.A("w:type") == "separator") sep = e.K("w:p");
            separatorHeight = 16;
            if (sep != null) { var g = new Galley(400, null) { Section = s }; ParaBlock b = BuildPara(sep, new Story { Part = footnotePart, Note = true, Section = s }, 400); PlacePara(g, b); separatorHeight = Math.Max(4, g.End() + b.P.After); }
            return separatorHeight;
        }
        double separatorHeight = -1;

        void LayoutNote(Note n, double width, Host outer)
        {
            if (n.Items != null) return;
            n.Items = new List<Item>(); El e = FindNote(n.Id, n.End); if (e == null) return;
            var g = new Galley(width, null) { Section = outer.Section, PageNumber = outer.PageNumber };
            LayoutBlocks(g, e.Kids, new Story { Part = n.End ? endnotePart : footnotePart, Note = true, NoteLabel = n.Label, Section = outer.Section, Host = g });
            double end = g.End() + (g.Last == null ? 0 : g.Last.P.After);
            n.Items = g.Items; n.Height = g.Items.Count == 0 ? 0 : end - g.Items[0].Top;
        }

        // ------------------------------------------------------------------ blocks

        /// <summary>Block elements without the wrappers around them.</summary>
        static void Flatten(List<El> kids, List<El> to)
        {
            foreach (El e in kids)
                switch (e.Name)
                {
                    case "w:p": case "w:tbl": case "w:sectPr": to.Add(e); break;
                    case "w:sdt": if (e.K("w:sdtContent") != null) Flatten(e.K("w:sdtContent").Kids, to); break;
                    case "w:customXml": case "w:ins": case "w:moveTo": case "w:smartTag": case "w:sdtContent": Flatten(e.Kids, to); break;
                    case "m:oMathPara": case "m:oMath": { var p = new El("w:p"); p.Add(Copy(e)); to.Add(p); break; }
                }
        }

        static El Copy(El e) { return Retag(e, "\u0001", ""); }

        static El FrameOf(El p) { El f = p.Path("w:pPr", "w:framePr"); return f; }
        static bool SameFrame(El a, El b)
        {
            if (a == null || b == null) return false;
            foreach (string n in new[] { "w:w", "w:h", "w:hRule", "w:x", "w:y", "w:xAlign", "w:yAlign", "w:hAnchor", "w:vAnchor", "w:wrap", "w:dropCap", "w:hSpace", "w:vSpace" }) if (a.A(n) != b.A(n)) return false;
            return true;
        }

        /// <summary>Groups a list of block elements; consecutive paragraphs of the same text frame become one block.</summary>
        List<Block> BlocksOf(List<El> list)
        {
            var r = new List<Block>();
            for (int i = 0; i < list.Count; i++)
            {
                El e = list[i];
                if (e.Name == "w:tbl") { r.Add(new TableBlock { E = e }); continue; }
                El f = e.Name == "w:p" ? FrameOf(e) : null;
                if (f != null && (f.Has("w:w") || f.Has("w:dropCap") || f.Has("w:x") || f.Has("w:y") || f.Has("w:xAlign") || f.Has("w:yAlign") || f.Has("w:hAnchor") || f.Has("w:vAnchor") || f.Has("w:h")) && f.A("w:dropCap", "") != "none" | f.A("w:dropCap") == null)
                {
                    var b = new FrameBlock { E = e, Frame = f }; b.Paras.Add(e);
                    while (i + 1 < list.Count && list[i + 1].Name == "w:p" && SameFrame(f, FrameOf(list[i + 1]))) b.Paras.Add(list[++i]);
                    r.Add(b); continue;
                }
                r.Add(new ParaBlock { E = e });
            }
            return r;
        }

        /// <summary>Lays blocks out one after the other, for everything but the main text.</summary>
        void LayoutBlocks(Host h, List<El> kids, Story s)
        {
            var list = new List<El>(); Flatten(kids, list); s.Host = h;
            foreach (Block b in BlocksOf(list)) Place(h, Prepare(b, h, s), s);
        }

        Block Prepare(Block b, Host h, Story s)
        {
            if (b is ParaBlock) return BuildPara(b.E, s, h.Width);
            var t = b as TableBlock; if (t != null) PrepareTable(t, h, s);
            return b;
        }

        void Place(Host h, Block b, Story s)
        {
            var p = b as ParaBlock; if (p != null) { if (!p.Hidden) PlacePara(h, p); return; }
            var t = b as TableBlock; if (t != null) { PlaceTable(h, t, s); return; }
            var f = b as FrameBlock; if (f != null) PlaceFrame(h, f, s);
        }

        /// <summary>Space between two paragraphs or between a paragraph and the start of the area.</summary>
        static double Gap(Host h, ParaBlock b)
        {
            ParaBlock a = h.Last; double before = b.P.Before, after = a == null ? 0 : a.P.After;
            if (a != null && a.StyleId == b.StyleId) { if (a.P.Contextual) after = 0; if (b.P.Contextual) before = 0; }
            if (a != null && a.P.AfterAuto && b.P.BeforeAuto) return Math.Max(after, before);
            if (b.P.BeforeAuto && a == null && h.Items.Count == 0) before = 0;
            if (a != null && a.P.AfterAuto && b.P.AfterAuto && a.P.NumId > 0 && b.P.NumId == a.P.NumId) return 0;
            return after + before;
        }

        sealed class Row { public List<TextLine> Parts = new List<TextLine>(); public double Top, Height, Baseline; public int End; public bool Last; public InlineKind Break; }

        void Measure(Row r, ParaProps p, Host h)
        {
            double up = 0, down = 0, text = 0;
            foreach (TextLine l in r.Parts) { up = Math.Max(up, l.Ascent + l.Leading); down = Math.Max(down, l.Descent); text = Math.Max(text, l.TextHeight); }
            double natural = up + down, line = p.Line;
            if (p.LineRule == "exact") { double v = line * Num.Twip; r.Height = v; r.Baseline = v * 0.8; return; }
            if (p.LineRule == "atLeast") { r.Height = Math.Max(natural, line * Num.Twip); r.Baseline = up; Grid(r, p, h, natural); return; }
            double f = Math.Max(0.05, line / 240); r.Height = natural; r.Baseline = up; Grid(r, p, h, natural);
            double extra = (f - 1) * (text > 0 && text < natural ? text : r.Height);
            r.Height += extra; if (extra < 0) r.Baseline += extra;
        }

        void Grid(Row r, ParaProps p, Host h, double natural)
        {
            double g = h.Section == null ? 0 : h.Section.GridPitch;
            if (g < 4 || !p.SnapToGrid || h.InTable && !gridInTables || h.InHeader && false) return;
            double n = Math.Ceiling(r.Height / g - 0.02) * g, add = n - r.Height;
            if (add > 0) { r.Height = n; r.Baseline += add / 2; }
        }

        Row NextRow(Host h, ParaBlock b, int pos, double y)
        {
            TextPara t = b.T; ParaProps p = b.P; double a = p.Left + (pos == 0 ? p.First : 0), z = h.Width - p.Right; if (z - a < 8) z = a + Math.Max(8, Math.Min(h.Width, 60));
            var r = new Row { Top = y };
            if (h.Floats.Count == 0) { TextLine l = t.Fill(pos, a, z, true); r.Parts.Add(l); r.End = l.End; r.Last = l.Last; r.Break = l.Break; Measure(r, p, h); return r; }
            double guess = Math.Max(4, t.Mark.AsciiFace.Height * t.Mark.Size), W = h.Width;
            for (int round = 0; ; round++)
            {
                double lo = p.Bidi ? W - z : a, hi = p.Bidi ? W - a : z; List<double> seg = h.Segments(y, guess, lo, hi); bool whole = seg.Count == 2 && seg[0] <= lo + 0.01 && seg[1] >= hi - 0.01 || round > 300;
                if (round > 300 && seg.Count == 0) seg = new List<double> { lo, hi };
                if (seg.Count == 0) { y = h.Below(y); continue; }
                r = new Row { Top = y }; int at = pos; bool end = false;
                for (int i = 0; i < seg.Count && !end; i += 2)
                {
                    int k = p.Bidi ? seg.Count - 2 - i : i; double s0 = p.Bidi ? W - seg[k + 1] : seg[k], s1 = p.Bidi ? W - seg[k] : seg[k + 1];
                    TextLine l = t.Fill(at, s0, s1, whole); if (l == null) continue;
                    r.Parts.Add(l); at = l.End; end = l.Last || l.Break != InlineKind.Text; r.Last = l.Last; r.Break = l.Break;
                }
                if (r.Parts.Count == 0) { y = h.Below(y); continue; }
                r.End = at; Measure(r, p, h);
                if (r.Height > guess + 0.5 && round < 200)
                {
                    List<double> again = h.Segments(y, r.Height, lo, hi); bool same = again.Count == seg.Count; for (int i = 0; same && i < seg.Count; i++) if (Math.Abs(seg[i] - again[i]) > 0.5) same = false;
                    if (!same) { guess = r.Height; continue; }
                }
                return r;
            }
        }

        static TextAlign AlignOf(ParaProps p)
        {
            switch (p.Jc)
            {
                case "center": return TextAlign.Center; case "right": case "end": return TextAlign.End;
                case "both": case "lowKashida": case "mediumKashida": case "highKashida": case "thaiDistribute": return TextAlign.Justify; case "distribute": return TextAlign.Distribute;
            }
            return TextAlign.Start;
        }

        sealed class Anchored { public Inline I; public DrawnObject O; public Float F; public double X, Y; public Item On; public Layer L; }

        void PlacePara(Host h, ParaBlock b)
        {
            ParaProps p = b.P; TextPara t = b.T;
            if (p.PageBreakBefore && h.CanBreak && !h.AtTop) { h.NextPage(); }
            bool moved = false;
        again:
            object start = h.Save(); int serial = h.Serial; bool atTop = h.AtTop;
            double gap = Gap(h, b); h.CloseBox(b.Box);
            // Space above a paragraph is dropped where a full page forces it to the next one.
            if (atTop && h.CanBreak && h.AfterFull) gap = 0;
            if (atTop && h.CanBreak && !h.AfterFull && h.Last != null) gap = Math.Max(0, gap);
            h.Y += gap; ParaBox box = b.Box; bool joined = box != null && h.Items.Count > 0 && box.Same(h.Items[h.Items.Count - 1].Box) && gap >= 0;
            if (box != null && !joined) h.Y += box.Above;
            double paraTop = h.Y; var anchors = new List<Anchored>(); PlaceAnchors(h, b, 0, paraTop, anchors);
            int pos = 0, here = 0, total = 0; Item last = null; var starts = new List<int>();
            while (true)
            {
                Row r = NextRow(h, b, pos, h.Y); List<Note> notes = NotesIn(b, pos, r.End, r.Last); double end = r.Top + r.Height;
                bool fits = !h.CanBreak || end <= h.Bottom + 0.05 && h.NotesFit(notes, end) || h.AtTop;
                if (!fits)
                {
                    bool first = h.Serial == serial;
                    if (total == 0 || p.KeepLines && first && !atTop && !moved || p.WidowControl && first && total == 1 && !atTop) { h.Restore(start); h.NextArea(true); moved = true; goto again; }
                    if (p.WidowControl && r.Last && here >= 2)
                    {
                        // Do not leave the last line alone on the next page.
                        if (here > 2 || !first) { h.RemoveLast(); here--; total--; pos = starts[starts.Count - 1]; starts.RemoveAt(starts.Count - 1); }
                        else if (!atTop) { h.Restore(start); h.NextArea(true); moved = true; goto again; }
                    }
                    Detach(h, anchors, pos); h.NextArea(true); here = 0; var rest = new List<Anchored>(); PlaceAnchors(h, b, pos, h.Y, rest); anchors = rest; continue;
                }
                var it = new Item { Top = r.Top, Height = r.Height, Box = box, First = total == 0, Last = r.Last, Notes = notes, Line = !p.NoLineNumbers && !h.InTable, Info = total == 0 ? b.Info : null, P = p };
                foreach (TextLine l in r.Parts) t.Place(l, AlignOf(p), h.Width, r.Baseline, it.Back, it.Front);
                foreach (Inline i in t.Items) { var tag = i.Tag as string; if (i.Kind == InlineKind.Anchor && tag != null && tag.StartsWith("bookmark:", StringComparison.Ordinal) && i.Start >= pos && (i.Start < r.End || r.Last)) { if (it.Marks == null) it.Marks = new List<string>(); it.Marks.Add(tag.Substring(9)); } }
                foreach (TabStop s in p.Tabs) if (s.Align == TabAlign.Bar) it.Front.Add(new RectNode(s.Pos - 0.5, 0, 1, r.Height, Paints.Black, true));
                if (here == 0) foreach (Anchored n in anchors) Attach(h, it, n);
                h.Add(it); last = it; starts.Add(pos); pos = r.End; here++; total++; h.Y = end;
                if (r.Break == InlineKind.PageBreak || r.Break == InlineKind.ColumnBreak)
                {
                    bool rest = pos < t.Length || splitPageBreak;
                    if (h.CanBreak)
                    {
                        Detach(h, anchors, pos); if (!rest) it.Last = true;
                        if (r.Break == InlineKind.PageBreak) h.NextPage(); else h.NextArea(false);
                        if (!rest) { h.Last = null; return; }
                        serial = h.Serial; atTop = true; here = 0; total = 0; starts.Clear(); var more = new List<Anchored>(); PlaceAnchors(h, b, pos, h.Y, more); anchors = more;
                        if (pos >= t.Length) { continue; }
                    }
                    continue;
                }
                if (r.Parts[r.Parts.Count - 1].Break == InlineKind.LineBreak && ClearsFloats(b, r.End - 1)) foreach (Float f in h.Floats) if (!f.TopBottom && f.Y1 > h.Y + h.AreaY && f.Y0 < h.Y + h.AreaY) h.Y = Math.Max(h.Y, f.Y1 - h.AreaY);
                if (r.Last) break;
            }
            h.LastBox = box; h.Last = b;
        }

        static bool ClearsFloats(ParaBlock b, int pos) { foreach (Inline i in b.T.Items) if (i.Kind == InlineKind.LineBreak && i.Start == pos) return i.Tag as string == "clear"; return false; }

        static List<Note> NotesIn(ParaBlock b, int from, int to, bool last)
        {
            List<Note> r = null;
            foreach (Inline i in b.T.Items) { var n = i.Tag as Note; if (n != null && !n.End && i.Start >= from && (i.Start < to || last)) { if (r == null) r = new List<Note>(); r.Add(n); } }
            return r;
        }

        // ------------------------------------------------------------------ floating objects

        void PlaceAnchors(Host h, ParaBlock b, int from, double top, List<Anchored> list)
        {
            foreach (Inline i in b.T.Items)
            {
                var o = i.Tag as DrawnObject; if (o == null || i.Kind != InlineKind.Anchor || i.Start < from) continue;
                var a = new Anchored { I = i, O = o }; Position(h, o, top, out a.X, out a.Y);
                if (o.Wrap != "none")
                {
                    var f = new Float { X0 = a.X - o.DistL - o.EffL, Y0 = a.Y - o.DistT - o.EffT, X1 = a.X + o.Width + o.DistR + o.EffR, Y1 = a.Y + o.Height + o.DistB + o.EffB, TopBottom = o.Wrap == "topAndBottom", Side = o.Side ?? "bothSides" };
                    if (o.Contour != null && (o.Wrap == "tight" || o.Wrap == "through"))
                    {
                        f.Outline = new Point[o.Contour.Length]; f.Y0 = double.MaxValue; f.Y1 = double.MinValue;
                        for (int k = 0; k < o.Contour.Length; k++) { double cx = a.X + o.Contour[k].X * o.Width, cy = a.Y + o.Contour[k].Y * o.Height; cx += o.Contour[k].X < 0.5 ? -o.DistL : o.DistR; f.Outline[k] = new Point(cx, cy); f.Y0 = Math.Min(f.Y0, cy); f.Y1 = Math.Max(f.Y1, cy); }
                    }
                    a.F = f; h.Floats.Add(f);
                }
                list.Add(a);
            }
        }

        static void Attach(Host h, Item it, Anchored a)
        {
            var g = new Group(a.X - h.AreaX, a.Y - h.AreaY - it.Top); g.Add(a.O.Node); a.On = it; a.L = new Layer { Z = a.O.Z, N = g }; it.Add(a.L, a.O.Behind);
        }

        /// <summary>Takes objects back whose place in the text has moved on to the next page.</summary>
        static void Detach(Host h, List<Anchored> list, int pos)
        {
            foreach (Anchored a in list)
            {
                if (a.I.Start < pos) continue;
                if (a.F != null) h.Floats.Remove(a.F);
                if (a.On != null) { if (a.On.Behind != null) a.On.Behind.Remove(a.L); if (a.On.Above != null) a.On.Above.Remove(a.L); }
            }
        }

        /// <summary>Position of a floating object on the page (or in its cell).</summary>
        void Position(Host h, DrawnObject o, double paraTop, out double x, out double y)
        {
            SectionProps s = h.Section ?? new SectionProps(); bool cell = h.InTable; PageLayout page = h is Body ? ((Body)h).Page : null; bool even = mirrorMargins && h.PageNumber % 2 == 0;
            double left = page != null ? page.Left : even ? s.Right : s.Left, right = left + s.TextWidth, x0 = h.AreaX, w = h.Width, W = o.Width, H = o.Height;
            if (!cell)
                switch (o.RelH)
                {
                    case "page": x0 = 0; w = s.W; break;
                    case "margin": x0 = left; w = right - left; break;
                    case "leftMargin": x0 = 0; w = left; break;
                    case "rightMargin": x0 = right; w = s.W - right; break;
                    case "insideMargin": x0 = even ? right : 0; w = even ? s.W - right : left; break;
                    case "outsideMargin": x0 = even ? 0 : right; w = even ? left : s.W - right; break;
                }
            string al = o.AlignH; if (al == "inside") al = even ? "right" : "left"; else if (al == "outside") al = even ? "left" : "right";
            x = al == "left" ? x0 : al == "center" ? x0 + (w - W) / 2 : al == "right" ? x0 + w - W : x0 + (o.PctH != null ? w * o.PctH.Value : o.OffH);
            double top = page != null ? page.BodyTop : s.Top, bottom = page != null ? page.BodyBottom : s.H - s.Bottom, y0 = paraTop + h.AreaY, hh = 0;
            if (page != null) { top = s.Top; bottom = s.H - s.Bottom; }
            if (!cell)
                switch (o.RelV)
                {
                    case "page": y0 = 0; hh = s.H; break;
                    case "margin": y0 = top; hh = bottom - top; break;
                    case "topMargin": y0 = 0; hh = top; break;
                    case "bottomMargin": y0 = bottom; hh = s.H - bottom; break;
                    case "insideMargin": case "outsideMargin": y0 = 0; hh = top; break;
                }
            else if (o.RelV == "page" || o.RelV == "margin") y0 = h.AreaY;
            al = o.AlignV; if (al == "inside" || al == "outside") al = "top";
            y = al == "top" ? y0 : al == "center" ? y0 + (hh - H) / 2 : al == "bottom" ? y0 + hh - H : y0 + (o.PctV != null ? hh * o.PctV.Value : o.OffV);
            if (page == null || cell) return;
            // Objects that move with the text stay on the page as long as they fit there.
            if (o.RelV == "paragraph" || o.RelV == "line") { if (y + H > s.H) y = Math.Max(0, s.H - H); if (y < 0) y = 0; }
            if (o.RelH == "column" || o.RelH == "character" || o.RelH == "margin") { if (x + W > s.W && W < s.W) x = s.W - W; }
        }

        /// <summary>A text frame, for example a drop cap or a page number at the side.</summary>
        void PlaceFrame(Host h, FrameBlock b, Story s)
        {
            El f = b.Frame; double width = Num.Length(f.A("w:w"), Num.Twip, 0); bool auto = width <= 0; string drop = f.A("w:dropCap"); if (drop == "none") drop = null;
            var g = new Galley(auto ? h.Width : width, h) { InTable = false }; Story inner = s.Inner(); inner.Host = g; inner.InShape = drop != null;
            var blocks = new List<ParaBlock>(); double widest = 0;
            foreach (El e in b.Paras) { ParaBlock q = BuildPara(e, inner, g.Width); if (q.Hidden) continue; blocks.Add(q); double full, word; q.T.Extent(q.P.Left + q.P.First, out full, out word); widest = Math.Max(widest, full + q.P.Right); }
            if (auto) { g.Width = Math.Min(h.Width, widest + 0.5); foreach (ParaBlock q in blocks) { q.T.RightEdge = g.Width - q.P.Right; q.Box = BoxOf(q.P, g.Width); } }
            foreach (ParaBlock q in blocks) PlacePara(g, q);
            double height = g.End(), min = Num.Length(f.A("w:h"), Num.Twip, 0); if (f.A("w:hRule") == "exact") height = min; else height = Math.Max(height, min);
            if (blocks.Count == 0) return;
            double top = h.Y + (h.Last == null ? 0 : h.Last.P.After);
            if (h.CanBreak && !h.AtTop && top + height > h.Bottom && f.A("w:vAnchor", "text") == "text") { h.NextArea(true); top = h.Y; }
            string ha = f.A("w:hAnchor", "text"), va = f.A("w:vAnchor", "text"); double hs = Num.Length(f.A("w:hSpace"), Num.Twip, 0), vs = Num.Length(f.A("w:vSpace"), Num.Twip, 0);
            var o = new DrawnObject
            {
                Width = g.Width, Height = height, RelH = ha == "page" ? "page" : ha == "margin" ? "margin" : "column", RelV = va == "page" ? "page" : va == "margin" ? "margin" : "paragraph", AlignH = f.A("w:xAlign"), AlignV = f.A("w:yAlign") == "inline" ? null : f.A("w:yAlign"),
                OffH = Num.Length(f.A("w:x"), Num.Twip, 0), OffV = Num.Length(f.A("w:y"), Num.Twip, 0), Wrap = f.A("w:wrap", "around") == "none" ? "none" : f.A("w:wrap") == "notBeside" ? "topAndBottom" : "square", DistL = hs, DistR = hs, DistT = vs, DistB = vs
            };
            if (drop == "margin") o.Wrap = "none";
            double x, y; Position(h, o, top, out x, out y);
            if (drop == "margin") x = h.AreaX - g.Width - hs;
            var it = new Item { Top = top, Height = 0, Info = blocks[0].Info }; double dx = x - h.AreaX, dy = y - h.AreaY - top; var behind = new List<Layer>(); var above = new List<Layer>();
            Commit.All(g.Items, dx, dy, behind, it.Back, it.Front, above); foreach (Layer l in behind) it.Add(l, true); foreach (Layer l in above) it.Add(l, false);
            foreach (Item k in g.Items) { if (k.Marks != null) { if (it.Marks == null) it.Marks = new List<string>(); it.Marks.AddRange(k.Marks); } if (k.Notes != null) { if (it.Notes == null) it.Notes = new List<Note>(); it.Notes.AddRange(k.Notes); } }
            if (o.Wrap != "none") h.Floats.Add(new Float { X0 = x - o.DistL, X1 = x + g.Width + o.DistR, Y0 = y - vs, Y1 = y + height + vs - (drop == null ? 0 : Math.Min(8, 0.4 * height / Math.Max(1, f.Int("w:lines", 1)))), TopBottom = o.Wrap == "topAndBottom" });
            h.CloseBox(null); h.Add(it);
        }

        // ------------------------------------------------------------------ the main text

        void LayoutBody(List<El> list, El lastSection)
        {
            // Sections end at the paragraph that carries their properties.
            var blocks = BlocksOf(list); var sections = new List<SectionProps>(); int from = 0; SectionProps prev = null;
            for (int i = 0; i < blocks.Count; i++)
            {
                El last = blocks[i] is FrameBlock ? ((FrameBlock)blocks[i]).Paras[((FrameBlock)blocks[i]).Paras.Count - 1] : blocks[i].E, sp = last.Name == "w:p" ? last.Path("w:pPr", "w:sectPr") : null; if (sp == null) continue;
                prev = SectionProps.Read(sp, pkg, main, prev); prev.FirstBlock = from; prev.EndBlock = i + 1; from = i + 1; sections.Add(prev);
            }
            if (from < blocks.Count || sections.Count == 0 || lastSection != null && lastSection.Kids.Count > 0 && from < blocks.Count) { prev = SectionProps.Read(lastSection, pkg, main, prev); prev.FirstBlock = from; prev.EndBlock = blocks.Count; sections.Add(prev); }
            var h = new Body(this); var s = new Story { Part = main, Host = h };
            for (int k = 0; k < sections.Count; k++)
            {
                SectionProps sec = sections[k]; s.Section = sec; StartNotes(sec);
                bool same = k > 0 && sec.Type == "continuous" && Math.Abs(sec.W - h.Page.Sec.W) < 1 && Math.Abs(sec.H - h.Page.Sec.H) < 1;
                if (k == 0 || !same && sec.Type != "nextColumn") { h.AfterFull = false; h.NewPage(sec, true); }
                else if (sec.Type == "nextColumn") { h.Section = sec; h.NextArea(false); }
                else h.Continue(sec);
                Run(h, blocks, sec, s);
                bool balance = sec.ColW.Length > 1 && k + 1 < sections.Count && sections[k + 1].Type == "continuous";
                if (balance) Balance(h, sec);
                if (Cancelled) return;
            }
            Endnotes(h, s);
            h.Finish();
        }

        void Run(Body h, List<Block> blocks, SectionProps sec, Story s)
        {
            int i = sec.FirstBlock, chain = -1; object save = null; bool inChain = false;
            while (i < sec.EndBlock)
            {
                if (Cancelled) return;
                Block raw = blocks[i]; Block b = raw;
                if (!prepared.Contains(raw)) { s.Page = h.Page.NumberText; b = Prepare(raw, h, s); blocks[i] = b; prepared.Add(b); }
                if (b.Hidden) { i++; continue; }
                if (b.KeepNext && !inChain) { inChain = true; if (!h.AtTop) { save = h.Save(); chain = i; } }
                int before = h.Serial; var p = b as ParaBlock;
                Column was = h.Col; int items = h.Items.Count;
                Place(h, b, s);
                // The chain is torn when this block has nothing in the column where the previous one ended.
                if (save != null && i > chain && was.Items.Count <= items && h.Serial != before && !(p != null && p.P.PageBreakBefore))
                {
                    h.Restore(save); save = null; h.NextArea(true); i = chain; continue;
                }
                if (!b.KeepNext) { inChain = false; save = null; }
                i++; Progress(blocks.Count, i);
            }
        }

        readonly HashSet<Block> prepared = new HashSet<Block>();

        /// <summary>Makes the columns of a section equally long where text continues below them.</summary>
        void Balance(Body h, SectionProps sec)
        {
            var cols = new List<Column>(); foreach (Column c in h.Page.Columns) if (c.Sec == sec) cols.Add(c);
            if (cols.Count < 2) return;
            var items = new List<Item>(); var gaps = new List<double>(); double top = cols[0].Top, total = 0;
            foreach (Column c in cols)
            {
                if (Math.Abs(c.Width - cols[0].Width) > 0.5 || c.Notes.Count > 0) { h.Y = LowestOf(cols); return; }
                double y = c.Top; foreach (Item it in c.Items) { gaps.Add(it.Top - y); items.Add(it); total += it.Bottom - y; y = it.Bottom; }
            }
            if (items.Count == 0) return;
            double limit = cols[0].Bottom - top;
            for (double H = total / cols.Count; ; H += 1)
            {
                var parts = new List<List<Item>>(); var cur = new List<Item>(); double y = 0; bool ok = true; int from = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    double g = cur.Count == 0 ? 0 : gaps[i];
                    if (cur.Count > 0 && y + g + items[i].Height > H + 0.1)
                    {
                        int cut = Cut(items, i, from); cur.RemoveRange(cut - from, cur.Count - (cut - from)); parts.Add(cur); cur = new List<Item>(); y = 0; g = 0; i = from = cut; if (parts.Count >= cols.Count) { ok = false; break; }
                    }
                    cur.Add(items[i].Moved(top + y + g)); y += g + items[i].Height;
                }
                if (!ok && H < limit) continue;
                if (!ok) break;
                parts.Add(cur); for (int k = 0; k < cols.Count; k++) { cols[k].Items.Clear(); if (k < parts.Count) cols[k].Items.AddRange(parts[k]); }
                break;
            }
            h.Y = LowestOf(cols);
        }

        /// <summary>Where a column may end when item i does not fit any more: not after a heading, and not next to a single line of a paragraph.</summary>
        static int Cut(List<Item> items, int i, int from)
        {
            for (int c = i; c > from; c--)
            {
                Item a = items[c - 1], b = items[c]; if (b.Row || b.First || b.P == null || a.P != b.P) { if (a.P == null || !a.P.KeepNext) return c; }
                else if (!b.P.KeepLines && (!b.P.WidowControl || !a.First && !b.Last)) return c;
            }
            return i;
        }

        static double LowestOf(List<Column> cols) { double y = cols[0].Top; foreach (Column c in cols) foreach (Item i in c.Items) y = Math.Max(y, i.Bottom); return y; }

        void Endnotes(Body h, Story s)
        {
            if (endnotes.Count == 0) return;
            double gap = h.Last == null ? 0 : h.Last.P.After, sep = SeparatorHeight(h.Section);
            if (h.Y + gap + sep + 20 > h.Bottom) { h.NextArea(true); gap = 0; }
            h.CloseBox(null); var line = new Item { Top = h.Y + gap, Height = sep }; line.Front.Add(new RectNode(0, sep / 2, Math.Min(192, h.Width / 3), 0.67, Paints.Black, true)); h.Add(line); h.Y = line.Bottom; h.Last = null;
            foreach (Note n in endnotes)
            {
                El e = FindNote(n.Id, true); if (e == null) continue;
                var list = new List<El>(); Flatten(e.Kids, list); var story = new Story { Part = endnotePart, Note = true, NoteLabel = n.Label, Section = h.Section, Host = h };
                foreach (Block b in BlocksOf(list)) Place(h, Prepare(b, h, story), story);
            }
        }
    }
}
