using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TriView.Word
{
    /// <summary>
    /// A Word document. All text is laid out into pages when the document is opened; the pages
    /// are put together when they are shown for the first time.
    /// </summary>
    sealed partial class WordDocument : Document
    {
        readonly Package pkg; readonly string main; readonly Theme theme; readonly ColorContext colors; readonly Styles styles; readonly Numbering numbering; readonly ShapePainter shapes; readonly DrawingTree tree;
        readonly string numberingPart, footnotePart, endnotePart; string themeLangEa, themeLangCs;
        double defaultTab = 48; bool evenOdd, mirrorMargins, gridInTables, splitPageBreak, styleRefs, surroundHeader = true, surroundFooter = true; int compat = 12; El footnotePr, endnotePr, background; Color? shapeInk;
        readonly List<Note> endnotes = new List<Note>(); readonly Action<double> progress; readonly Func<bool> cancelled;

        bool Cancelled { get { return cancelled != null && cancelled(); } }
        void Progress(int total, int done) { if (progress != null) progress(total == 0 ? 1 : (double)done / total); }

        /// <param name="progress">Is told the finished share of the work.</param>
        public WordDocument(Package pkg, Action<double> progress, Func<bool> cancelled)
        {
            this.pkg = pkg; this.progress = progress; this.cancelled = cancelled; Kind = "Word"; main = pkg.MainPart(); El root = pkg.Xml(main), body = root == null ? null : root.K("w:body");
            if (body == null) throw new DocumentException("This Word document is damaged: its text could not be read.");
            theme = Theme.Load(pkg, pkg.RelByKind(main, "theme")); shapes = new ShapePainter(pkg); tree = new DrawingTree(pkg, shapes);
            styles = new Styles(pkg.Xml(pkg.RelByKind(main, "styles"))); numberingPart = pkg.RelByKind(main, "numbering"); numbering = new Numbering(pkg.Xml(numberingPart), styles);
            footnotePart = pkg.RelByKind(main, "footnotes"); endnotePart = pkg.RelByKind(main, "endnotes");
            El map = Settings(pkg.Xml(pkg.RelByKind(main, "settings"))); colors = new ColorContext(theme, map); Embedded(pkg.RelByKind(main, "fontTable"));
            background = root.K("w:background"); El core = pkg.Xml(pkg.RelByKind("", "core-properties")), title = core == null ? null : core.K("dc:title"); if (title != null) Title = title.InnerText().Trim();
            foreach (Rel r in pkg.Rels(main).Values) if ((r.Kind == "header" || r.Kind == "footer") && !r.External) { El h = pkg.Xml(r.Target); if (h != null) foreach (El i in h.All("w:instrText")) if (i.Text != null && i.Text.IndexOf("STYLEREF", StringComparison.OrdinalIgnoreCase) >= 0) styleRefs = true; if (h != null) foreach (El i in h.All("w:fldSimple")) if (i.A("w:instr", "").IndexOf("STYLEREF", StringComparison.OrdinalIgnoreCase) >= 0) styleRefs = true; }
            var list = new List<El>(); Flatten(body.Kids, list); El last = null; for (int i = list.Count - 1; i >= 0; i--) if (list[i].Name == "w:sectPr") { if (last == null) last = list[i]; list.RemoveAt(i); }
            LayoutBody(list, last);
            if (Cancelled) return;
            Resolve();
        }

        El Settings(El s)
        {
            if (s == null) return null;
            El map = null;
            foreach (El e in s.Kids)
                switch (e.Name)
                {
                    case "w:evenAndOddHeaders": evenOdd = e.Bool("w:val", true); break;
                    case "w:mirrorMargins": mirrorMargins = e.Bool("w:val", true); break;
                    case "w:defaultTabStop": defaultTab = Math.Max(2, Num.Length(e.A("w:val"), Num.Twip, 48)); break;
                    case "w:footnotePr": footnotePr = e; break;
                    case "w:endnotePr": endnotePr = e; break;
                    case "w:bordersDoNotSurroundHeader": surroundHeader = !e.Bool("w:val", true); break;
                    case "w:bordersDoNotSurroundFooter": surroundFooter = !e.Bool("w:val", true); break;
                    case "w:themeFontLang": themeLangEa = e.A("w:eastAsia"); themeLangCs = e.A("w:bidi"); break;
                    case "w:compat":
                        foreach (El c in e.Kids)
                        {
                            if (c.Name == "w:compatSetting" && c.A("w:name") == "compatibilityMode") compat = c.Int("w:val", 12);
                            else if (c.Name == "w:adjustLineHeightInTable") gridInTables = c.Bool("w:val", true);
                            else if (c.Name == "w:splitPgBreakAndParaMark") splitPageBreak = c.Bool("w:val", true);
                        }
                        break;
                    case "w:clrSchemeMapping":
                        {
                            map = new El("a:clrMap"); var l = new List<string>();
                            foreach (string[] p in new[] { new[] { "w:bg1", "bg1" }, new[] { "w:t1", "tx1" }, new[] { "w:bg2", "bg2" }, new[] { "w:t2", "tx2" }, new[] { "w:accent1", "accent1" }, new[] { "w:accent2", "accent2" }, new[] { "w:accent3", "accent3" }, new[] { "w:accent4", "accent4" }, new[] { "w:accent5", "accent5" }, new[] { "w:accent6", "accent6" }, new[] { "w:hyperlink", "hlink" }, new[] { "w:followedHyperlink", "folHlink" } })
                            {
                                string v = e.A(p[0]); if (v == null) continue;
                                v = v == "light1" ? "lt1" : v == "dark1" ? "dk1" : v == "light2" ? "lt2" : v == "dark2" ? "dk2" : v == "hyperlink" ? "hlink" : v == "followedHyperlink" ? "folHlink" : v; l.Add(p[1]); l.Add(v);
                            }
                            map.SetAttributes(l.ToArray()); break;
                        }
                }
            return map;
        }

        /// <summary>Fonts can travel inside the document; their first bytes are scrambled with a key.</summary>
        void Embedded(string part)
        {
            El root = pkg.Xml(part); if (root == null) return;
            foreach (El f in root.Ks("w:font"))
            {
                string name = f.A("w:name"); if (name == null || SystemFonts.Installed(name)) continue;
                Substitute(f, name);
                foreach (El e in f.Kids)
                {
                    if (!e.Name.StartsWith("w:embed", StringComparison.Ordinal)) continue;
                    try
                    {
                        Rel r = pkg.Rel(part, e.A("r:id")); byte[] d = r == null || r.External ? null : pkg.Bytes(r.Target); if (d == null || d.Length < 64) continue; d = (byte[])d.Clone();
                        string k = e.A("w:fontKey", "").Replace("{", "").Replace("}", "").Replace("-", "");
                        if (k.Length == 32) for (int i = 0; i < 32; i++) d[i] ^= Convert.ToByte(k.Substring(2 * (15 - i % 16), 2), 16);
                        TextFace.Register(name, e.Name.IndexOf("Bold", StringComparison.Ordinal) > 0, e.Name.IndexOf("Italic", StringComparison.Ordinal) > 0, d);
                    }
                    catch (Exception x) { if (x is OutOfMemoryException) throw; Fault.Note(x); }
                }
            }
        }

        /// <summary>The font table describes the fonts of the document, which helps to replace a missing one.</summary>
        static void Substitute(El f, string name)
        {
            El alt = f.K("w:altName"), kind = f.K("w:family"), pitch = f.K("w:pitch");
            if (alt != null) foreach (string a in alt.A("w:val", "").Split(',')) if (SystemFonts.Installed(a.Trim())) { TextFace.Replace(name, a.Trim()); return; }
            if (SystemFonts.Known(name)) return; string k = kind == null ? "auto" : kind.A("w:val", "auto"); bool even = pitch != null && pitch.A("w:val") == "fixed";
            string to = even || k == "modern" ? "Courier New" : k == "roman" ? "Times New Roman" : k == "swiss" ? "Arial" : k == "script" ? "Segoe Script" : null; if (to != null) TextFace.Replace(name, to);
        }

        // ------------------------------------------------------------------ footnotes and endnotes

        readonly Dictionary<string, El>[] notes = new Dictionary<string, El>[2]; readonly int[] noteCount = { 0, 0 }; readonly string[] noteFormat = { "decimal", "lowerRoman" }; string noteRestart = "continuous"; PageLayout notePage; readonly Dictionary<string, Note> known = new Dictionary<string, Note>();

        El FindNote(string id, bool end)
        {
            int k = end ? 1 : 0;
            if (notes[k] == null)
            {
                notes[k] = new Dictionary<string, El>(); El root = pkg.Xml(end ? endnotePart : footnotePart);
                if (root != null) foreach (El e in root.Ks(end ? "w:endnote" : "w:footnote")) notes[k][e.A("w:id", "")] = e;
            }
            El r; return notes[k].TryGetValue(id, out r) ? r : null;
        }

        static string Setting(El section, El document, string name, string fallback)
        {
            foreach (El e in new[] { section, document }) if (e != null && e.K(name) != null) return e.K(name).A("w:val", fallback);
            return fallback;
        }

        void StartNotes(SectionProps s)
        {
            noteRestart = Setting(s.FootnotePr, footnotePr, "w:numRestart", "continuous"); noteFormat[0] = Setting(s.FootnotePr, footnotePr, "w:numFmt", "decimal"); noteFormat[1] = Setting(s.EndnotePr, endnotePr, "w:numFmt", "lowerRoman");
            int start0 = (int)Num.Parse(Setting(s.FootnotePr, footnotePr, "w:numStart", "1"), 1), start1 = (int)Num.Parse(Setting(s.EndnotePr, endnotePr, "w:numStart", "1"), 1);
            if (s.Index == 0 || noteRestart == "eachSect") noteCount[0] = start0 - 1; if (s.Index == 0 || Setting(s.EndnotePr, endnotePr, "w:numRestart", "continuous") == "eachSect") noteCount[1] = start1 - 1;
        }

        Note NewNote(string id, bool end, bool customMark, Story s)
        {
            if (FindNote(id, end) == null || s.Header || s.Note) return null;
            string key = (end ? "e" : "f") + id; Note n; if (known.TryGetValue(key, out n)) return n;
            int k = end ? 1 : 0; var body = s.Host as Body;
            if (!end && noteRestart == "eachPage" && body != null && notePage != body.Page) { notePage = body.Page; noteCount[0] = 0; }
            n = new Note { Id = id, End = end }; if (!customMark) n.Label = Numerals.Format(++noteCount[k], noteFormat[k]); known[key] = n; if (end) endnotes.Add(n); return n;
        }

        // ------------------------------------------------------------------ places in the document

        readonly Dictionary<string, LinkTarget> marks = new Dictionary<string, LinkTarget>(StringComparer.OrdinalIgnoreCase); readonly List<OutlineItem> outline = new List<OutlineItem>();

        LinkTarget Bookmark(string name) { LinkTarget t; if (!marks.TryGetValue(name, out t)) marks[name] = t = new LinkTarget(); return t; }

        /// <summary>After everything has its place: finds bookmarks and headings and numbers the lines.</summary>
        void Resolve()
        {
            var path = new List<KeyValuePair<int, OutlineItem>>(); int line = 0; SectionProps sec = null;
            foreach (PageLayout p in pages)
            {
                bool top = true;
                foreach (Column c in p.Columns)
                {
                    El ln = c.Sec.LineNumbers; if (ln != null) { string restart = ln.A("w:restart", "newPage"); if (restart == "newPage" && top || restart == "newSection" && c.Sec != sec || sec == null) line = ln.Int("w:start", 0); sec = c.Sec; } c.FirstLineNumber = line; top = false;
                    foreach (Item i in c.Items)
                    {
                        if (i.Line && ln != null) line++; if (i.Marks != null) foreach (string m in i.Marks) { LinkTarget t = Bookmark(m); if (t.Page < 0) { t.Page = p.Index; t.X = c.X; t.Y = i.Top; } }
                        if (i.Info == null || i.Info.Outline >= 9 || string.IsNullOrEmpty(i.Info.Text)) continue;
                        var o = new OutlineItem { Title = i.Info.Text.Length > 300 ? i.Info.Text.Substring(0, 300) : i.Info.Text, Target = new LinkTarget { Page = p.Index, X = c.X, Y = i.Top }, Open = i.Info.Outline == 0 };
                        while (path.Count > 0 && path[path.Count - 1].Key >= i.Info.Outline) path.RemoveAt(path.Count - 1);
                        (path.Count == 0 ? outline : path[path.Count - 1].Value.Children).Add(o); path.Add(new KeyValuePair<int, OutlineItem>(i.Info.Outline, o));
                    }
                    foreach (Item i in c.Notes) if (i.Marks != null) foreach (string m in i.Marks) { LinkTarget t = Bookmark(m); if (t.Page < 0) { t.Page = p.Index; t.X = c.X; t.Y = p.BodyBottom - 40; } }
                }
            }
            if (!marks.ContainsKey("_top")) marks["_top"] = new LinkTarget(); if (marks["_top"].Page < 0) { marks["_top"].Page = 0; marks["_top"].Y = 0; }
        }

        /// <summary>Text of the paragraph that a STYLEREF field in a header refers to.</summary>
        string StyleRef(string name, PageLayout page, bool last)
        {
            string wanted = name; int level; if (int.TryParse(name, out level) && level >= 1 && level <= 9) wanted = "heading " + level;
            string found = null; foreach (Item i in On(page)) if (Is(i, wanted)) { found = i.Info.Text; if (!last) break; }
            if (found != null) return found;
            for (int k = page.Index - 1; k >= 0; k--) { foreach (Item i in On(pages[k])) if (Is(i, wanted)) found = i.Info.Text; if (found != null) return found; }
            for (int k = page.Index + 1; k < pages.Count; k++) foreach (Item i in On(pages[k])) if (Is(i, wanted)) return i.Info.Text;
            return null;
        }
        static bool Is(Item i, string style) { return i.Info != null && !string.IsNullOrEmpty(i.Info.Text) && (string.Equals(i.Info.StyleName, style, StringComparison.OrdinalIgnoreCase) || string.Equals(i.Info.StyleId, style, StringComparison.OrdinalIgnoreCase)); }
        static IEnumerable<Item> On(PageLayout p) { foreach (Column c in p.Columns) foreach (Item i in c.Items) yield return i; }

        InlineObject BulletPicture(string id, double size)
        {
            El e; if (!numbering.Pictures.TryGetValue(id, out e)) return null; El img = e.Find("v:imagedata"), blip = e.Find("a:blip"); string rid = img != null ? img.A("r:id") : blip != null ? blip.A("r:embed") : null; Rel r = rid == null ? null : pkg.Rel(numberingPart, rid); Picture p = r == null || r.External ? null : shapes.Load(r.Target);
            if (p == null || p.Bad) return null; double h = size * 0.75, w = h * p.Width / Math.Max(1, p.Height); return Standing(new PictureNode(p, null, colors, new Rect(0, 0, w, h)), w, h);
        }

        // ------------------------------------------------------------------ finished pages

        sealed class Finished { public int Index; public Group Top = new Group(), Body = new Group(), Bottom = new Group(), Under = new Group(), Over = new Group(); }
        readonly List<Finished> recent = new List<Finished>();

        public override int PageCount { get { return pages.Count; } }
        public override PageSize GetPageSize(int page) { SectionProps s = pages[page].Sec; return new PageSize(s.W, s.H); }
        public override string GetPageLabel(int page) { return pages[page].NumberText; }
        public override List<OutlineItem> Outline { get { return outline; } }

        public override Drawing GetDrawing(int page)
        {
            Finished f = Finish(page); var all = new Group { HasText = true }; all.Add(f.Under); all.Add(f.Top); all.Add(f.Bottom); all.Add(f.Body); all.Add(f.Over); PageLayout p = pages[page]; all.Clip = ShapePainter.Box(new Rect(0, 0, p.Sec.W, p.Sec.H)); return Group.Record(all);
        }

        public override TextPage GetText(int page) { var t = new TextPage(); Finished f = Finish(page); f.Top.Collect(Mat.Identity, t, null); f.Body.Collect(Mat.Identity, t, null); f.Bottom.Collect(Mat.Identity, t, null); return t; }

        public override List<LinkArea> GetLinks(int page)
        {
            var l = new List<LinkArea>(); Finished f = Finish(page); f.Top.Collect(Mat.Identity, null, l); f.Body.Collect(Mat.Identity, null, l); f.Bottom.Collect(Mat.Identity, null, l); l.RemoveAll(delegate(LinkArea a) { return a.Target.Uri == null && a.Target.Page < 0; }); return l;
        }

        Finished Finish(int index)
        {
            for (int i = 0; i < recent.Count; i++) if (recent[i].Index == index) { Finished r = recent[i]; recent.RemoveAt(i); recent.Add(r); return r; }
            var f = new Finished { Index = index }; PageLayout p = pages[index]; SectionProps s = p.Sec;
            Color? paper = background == null ? null : ColorOf(background, "w:color", "w:themeColor", "w:themeTint", "w:themeShade");
            if (background != null) { El v = background.K("v:background"); Brush b = v == null ? null : VmlFill(v, main, new Rect(0, 0, s.W, s.H), true); if (b != null) f.Under.Add(new RectNode(0, 0, s.W, s.H, b, false)); else if (paper != null) f.Under.Add(new RectNode(0, 0, s.W, s.H, Paints.Solid(paper.Value), false)); }
            // Headers and footers lie behind the text.
            NumLevelGuard(delegate
            {
                if (p.Header != null) { Galley g = LayoutHeader(p.Header, s, p, s.Header); if (g != null) Put(f.Top, g.Items, p.Left, s.Header); }
                if (p.Footer != null) { Galley g = LayoutHeader(p.Footer, s, p, s.H - s.Footer - p.FooterHeight); if (g != null) Put(f.Bottom, g.Items, p.Left, s.H - s.Footer - g.Y); }
            });
            var behind = new List<Layer>(); var above = new List<Layer>(); Group back = new Group(), front = new Group(); double shift = VerticalShift(p);
            foreach (Column c in p.Columns)
            {
                Commit.All(c.Items, c.X, shift, behind, back, front, above);
                if (c.Sec.LineNumbers != null) LineNumbers(front, c, c.Sec.LineNumbers, shift, c.FirstLineNumber);
                if (c.Notes.Count > 0)
                {
                    double top = NotesTop(c, shift), w = c.Continued ? c.Width : Math.Min(192, c.Width); double sep = c.Notes[0].Top; front.Add(new RectNode(c.X + (s.Bidi && !c.Continued ? c.Width - w : 0), top + Math.Max(1, sep * 0.55), w, 0.67, Paints.Black, true)); Commit.All(c.Notes, c.X, top, behind, back, front, above);
                }
            }
            Separators(p, front); Commit.Stack(behind, f.Body); f.Body.Add(back); f.Body.Add(front); Commit.Stack(above, f.Body); Borders(p, f);
            recent.Add(f); if (recent.Count > 6) recent.RemoveAt(0); return f;
        }

        /// <summary>Positions of all lines of a page, for the tests.</summary>
        public string Describe(int page)
        {
            var sb = new StringBuilder(); PageLayout p = pages[page]; sb.AppendFormat(CultureInfo.InvariantCulture, "page {0} body {1:0.00}..{2:0.00} left {3:0.00}\n", page + 1, p.BodyTop, p.BodyBottom, p.Left);
            foreach (Column c in p.Columns)
            {
                sb.AppendFormat(CultureInfo.InvariantCulture, " column x {0:0.00} w {1:0.00} top {2:0.00} bottom {3:0.00} notes {4:0.00}\n", c.X, c.Width, c.Top, c.Bottom, c.NoteHeight);
                foreach (Item i in c.Items) { var t = new TextPage(); i.Front.Collect(Mat.Identity, t, null); string x = t.Text.Replace('\n', '|'); sb.AppendFormat(CultureInfo.InvariantCulture, "  {0,8:0.00} {1,7:0.00} {2}{3}\n", i.Top, i.Height, i.Row ? "[row] " : "", x.Length > 90 ? x.Substring(0, 90) : x); }
            }
            return sb.ToString();
        }

        double NotesTop(Column c, double shift)
        {
            double top = c.Bottom - c.NoteHeight; El pos = c.Sec.FootnotePr == null ? null : c.Sec.FootnotePr.K("w:pos"); if (pos == null && footnotePr != null) pos = footnotePr.K("w:pos");
            if (pos != null && pos.A("w:val") == "beneathText") { double y = c.Top; foreach (Item i in c.Items) y = Math.Max(y, i.Bottom); top = Math.Min(top, y + shift); } return top;
        }

        /// <summary>Laying out headers must not touch the counters of the lists in the text.</summary>
        void NumLevelGuard(Action a) { Numbering.State st = numbering.Save(); try { a(); } finally { numbering.Restore(st); } }

        static void Put(Group to, List<Item> items, double x, double y)
        {
            var behind = new List<Layer>(); var above = new List<Layer>(); Group back = new Group(), front = new Group(); Commit.All(items, x, y, behind, back, front, above); Commit.Stack(behind, to); to.Add(back); to.Add(front); Commit.Stack(above, to);
        }

        double VerticalShift(PageLayout p)
        {
            if (p.Sec.VAlign != "center" && p.Sec.VAlign != "bottom") return 0;
            double low = p.BodyTop; foreach (Column c in p.Columns) { if (c.Sec != p.Sec || c.Notes.Count > 0) return 0; foreach (Item i in c.Items) low = Math.Max(low, i.Bottom); } double free = Math.Max(0, p.BodyBottom - low); return p.Sec.VAlign == "center" ? free / 2 : free;
        }

        void Separators(PageLayout p, Group to)
        {
            for (int i = 0; i < p.Columns.Count; )
            {
                SectionProps s = p.Columns[i].Sec; int j = i; double low = p.Columns[i].Top; while (j < p.Columns.Count && p.Columns[j].Sec == s) { foreach (Item it in p.Columns[j].Items) low = Math.Max(low, it.Bottom); j++; }
                if (s.ColumnLine) for (int k = i + 1; k < j; k++) { Column a = p.Columns[k - 1], b = p.Columns[k]; double x = a.X < b.X ? (a.X + a.Width + b.X) / 2 : (b.X + b.Width + a.X) / 2; if (low > a.Top) to.Add(new RectNode(x - 0.33, a.Top, 0.67, low - a.Top, Paints.Black, true)); }
                i = j;
            }
        }

        void LineNumbers(Group to, Column c, El e, double shift, int line)
        {
            int by = Math.Max(1, e.Int("w:countBy", 1)); double dist = Num.Length(e.A("w:distance"), Num.Twip, 0); if (dist <= 0) dist = 24; RunProps rp = BaseRun(styles.DefaultParagraph, null).Clone(); Style ls = styles.Get("LineNumber", "character"); if (ls != null) rp.ApplyStyle(styles.RunChain(ls)); RunStyle st = StyleOf(rp, null);
            foreach (Item i in c.Items)
            {
                if (!i.Line) continue; line++; if (line % by != 0) continue; var t = new TextPara(); t.Add(line.ToString(CultureInfo.InvariantCulture), st); t.Prepare(); TextLine l = t.Fill(0, 0, 1000, true); double w, q; t.Extent(0, out w, out q); var g = new Group(c.X - dist - w, shift + i.Top) { HasText = false };
                t.Place(l, TextAlign.Start, 0, Math.Min(i.Height - l.Descent, i.Height * 0.8), g, g); to.Add(g);
            }
        }

        void Borders(PageLayout p, Finished f)
        {
            El b = p.Sec.Borders; if (b == null) return; string show = b.A("w:display", "allPages"); if (show == "firstPage" && !p.FirstOfSection || show == "notFirstPage" && p.FirstOfSection) return;
            Edge t = EdgePainter.Read(b.K("w:top"), BorderColor), l = EdgePainter.Read(b.K("w:left"), BorderColor), m = EdgePainter.Read(b.K("w:bottom"), BorderColor), r = EdgePainter.Read(b.K("w:right"), BorderColor); SectionProps s = p.Sec; double x0, y0, x1, y1; bool page = b.A("w:offsetFrom", "text") == "page";
            if (page) { x0 = l == null ? 0 : l.Space; y0 = t == null ? 0 : t.Space; x1 = s.W - (r == null ? 0 : r.Space); y1 = s.H - (m == null ? 0 : m.Space); }
            else
            {
                double top = surroundHeader && p.Header != null ? Math.Min(s.Header, p.BodyTop) : p.BodyTop, bottom = surroundFooter && p.Footer != null ? Math.Max(s.H - s.Footer, p.BodyBottom) : p.BodyBottom;
                x0 = p.Left - (l == null ? 0 : l.Space + l.Total); x1 = p.Left + s.TextWidth + (r == null ? 0 : r.Space + r.Total); y0 = top - (t == null ? 0 : t.Space + t.Total); y1 = bottom + (m == null ? 0 : m.Space + m.Total);
            }
            Group to = b.A("w:zOrder", "front") == "back" ? f.Under : f.Over;
            if (t != null) EdgePainter.Horizontal(to, t, x0, x1, y0, true); if (m != null) EdgePainter.Horizontal(to, m, x0, x1, y1 - m.Total, false); if (l != null) EdgePainter.Vertical(to, l, x0, y0, y1, true); if (r != null) EdgePainter.Vertical(to, r, x1 - r.Total, y0, y1, false);
        }
    }
}
