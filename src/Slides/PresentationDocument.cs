using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TriView.Slides
{
    /// <summary>
    /// A PowerPoint presentation. Slides inherit from their layout, this from its master, and the master
    /// from the theme; a slide is put together when it is shown.
    /// </summary>
    sealed class PresentationDocument : Document
    {
        /// <summary>A slide, a layout or a master, as far as other sheets inherit from it.</summary>
        sealed class Sheet
        {
            public string Part; public El Root; public Sheet Parent; public Theme Theme; public readonly List<El> Holders = new List<El>();
            public El Tree { get { return Root.Path("p:cSld", "p:spTree"); } }
        }

        sealed class Slide { public string Part, Id, Title; public bool Hidden, Read; }
        sealed class Finished { public int Index; public Group Under, Above; }

        readonly Package pkg; readonly string main; readonly List<Slide> slides = new List<Slide>(); readonly Dictionary<string, int> places = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase); readonly Dictionary<string, Sheet> sheets = new Dictionary<string, Sheet>(StringComparer.OrdinalIgnoreCase);
        readonly double width = 960, height = 720; readonly int first; readonly El defaults, tableStyles, root; readonly ShapePainter paint; readonly DrawingTree tree; readonly List<Finished> recent = new List<Finished>(); List<OutlineItem> outline;

        public PresentationDocument(Package pkg)
        {
            this.pkg = pkg; Kind = "PowerPoint"; main = pkg.MainPart(); root = main == null ? null : pkg.Xml(main); if (root == null || root.Name != "p:presentation") throw new DocumentException("This presentation is damaged: its list of slides could not be read.");
            El sz = root.K("p:sldSz"); if (sz != null) { width = Math.Max(10, Math.Min(20000, Num.Length(sz.A("cx"), Num.Emu, 960))); height = Math.Max(10, Math.Min(20000, Num.Length(sz.A("cy"), Num.Emu, 720))); } first = root.Int("firstSlideNum", 1); defaults = root.K("p:defaultTextStyle");
            paint = new ShapePainter(pkg); tree = new DrawingTree(pkg, paint); string ts = pkg.RelByKind(main, "tableStyles"); tableStyles = ts == null ? null : pkg.Xml(ts); El core = pkg.Xml(pkg.RelByKind("", "core-properties")), title = core == null ? null : core.K("dc:title"); if (title != null) Title = title.InnerText().Trim(); if (Title == "PowerPoint Presentation") Title = "";
            El list = root.K("p:sldIdLst"); int lost = 0; if (list != null) foreach (El e in list.Ks("p:sldId")) { Rel r = pkg.Rel(main, e.A("r:id")); if (r == null || r.External || !pkg.Has(r.Target)) { lost++; continue; } places[r.Target] = slides.Count; slides.Add(new Slide { Part = r.Target, Id = e.A("id") }); }
            if (slides.Count == 0)
            {
                // A damaged list: take the slides in the order of their numbers.
                var found = new List<string>(); foreach (string p in pkg.Parts) if (p.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase) && p.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)) found.Add(p); found.Sort((a, b) => a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b)); foreach (string p in found) { places[p] = slides.Count; slides.Add(new Slide { Part = p }); } if (found.Count > 0) lost = 1;
            }
            if (slides.Count == 0) throw new DocumentException(lost > 0 ? "This presentation is damaged: none of its slides could be found." : "This presentation has no slides."); if (lost > 0) Notes.Add("Some slides of this presentation are missing in the file.");
            Fonts();
        }

        /// <summary>Fonts that travel in the file. They are packed as EOT; those without compression can be used.</summary>
        void Fonts()
        {
            El l = root.K("p:embeddedFontLst"); if (l == null) return;
            foreach (El f in l.Ks("p:embeddedFont"))
            {
                El n = f.K("p:font"); string name = n == null ? null : n.A("typeface"); if (name == null || SystemFonts.Installed(name)) continue;
                foreach (El k in f.Kids)
                {
                    if (k == n) continue;
                    try
                    {
                        Rel r = pkg.Rel(main, k.A("r:id")); byte[] d = r == null || r.External ? null : pkg.Bytes(r.Target), font = d == null ? null : Eot(d); if (font == null) continue; string kind = k.Name.Substring(2); TextFace.Register(name, kind.StartsWith("bold", StringComparison.Ordinal), kind.IndexOf("talic", StringComparison.Ordinal) >= 0, font);
                    }
                    catch (Exception x) { if (x is OutOfMemoryException) throw; Fault.Note(x); }
                }
            }
        }

        static byte[] Eot(byte[] d)
        {
            if (d.Length > 12 && (d[0] == 0 && d[1] == 1 && d[2] == 0 && d[3] == 0 || d[0] == 'O' && d[1] == 'T' && d[2] == 'T' && d[3] == 'O')) return d; if (d.Length < 100 || BitConverter.ToUInt16(d, 34) != 0x504C) return null;
            int size = BitConverter.ToInt32(d, 4); uint flags = BitConverter.ToUInt32(d, 12); if (size <= 0 || size > d.Length || (flags & 4) != 0) return null; var r = new byte[size]; Buffer.BlockCopy(d, d.Length - size, r, 0, size); if ((flags & 0x10000000) != 0) for (int i = 0; i < size; i++) r[i] ^= 0x50; return r;
        }

        // ------------------------------------------------------------------ sheets and what they inherit

        Sheet Load(string part, string parentKind)
        {
            Sheet s; if (part == null) return null; if (sheets.TryGetValue(part, out s)) return s; El e = pkg.Xml(part); if (e == null) return null; s = new Sheet { Part = part, Root = e }; sheets[part] = s;
            if (parentKind != null) { s.Parent = Load(pkg.RelByKind(part, parentKind), parentKind == "slideLayout" ? "slideMaster" : null); } string th = pkg.RelByKind(part, "theme"), over = pkg.RelByKind(part, "themeOverride"); if (th != null) s.Theme = Theme.Load(pkg, th); if (s.Theme == null) s.Theme = s.Parent != null ? s.Parent.Theme : new Theme(); if (over != null && pkg.Has(over)) s.Theme = s.Theme.With(pkg, over);
            if (s.Tree != null) Holders(s.Tree, s.Holders); return s;
        }

        static El PlaceOf(El shape)
        {
            foreach (El k in shape.Kids) if (k.Name.StartsWith("p:nv", StringComparison.Ordinal)) { El n = k.K("p:nvPr"); return n == null ? null : n.K("p:ph"); } return null;
        }

        static void Holders(El tree, List<El> to) { foreach (El k in tree.Kids) { if (k.Name == "p:grpSp") Holders(k, to); else if (PlaceOf(k) != null) to.Add(k); } }

        /// <summary>Placeholders of a master exist once for each of these kinds.</summary>
        static string Family(string type)
        {
            switch (type) { case "title": case "ctrTitle": return "title"; case "dt": case "ftr": case "sldNum": case "hdr": return type; } return "body";
        }

        static El Match(Sheet s, El ph, bool master)
        {
            if (s == null) return null; string type = ph.A("type"), idx = ph.A("idx"); El same = null;
            if (!master)
            {
                if (idx != null) foreach (El h in s.Holders) { El q = PlaceOf(h); if (q.A("idx") == idx) { if (type == null || q.A("type", "obj") == type || Family(q.A("type", "obj")) == Family(type)) return h; same = same ?? h; } }
                foreach (El h in s.Holders) { El q = PlaceOf(h); if (type != null && q.A("type") == type && (idx == null || q.A("idx") == null)) return h; } if (type != null) foreach (El h in s.Holders) if (PlaceOf(h).A("type") == type) return h; string f = Family(type ?? "obj"); if (f != "body") foreach (El h in s.Holders) if (Family(PlaceOf(h).A("type", "obj")) == f) return h; if (same != null && type == null) return same; if (idx == null && f == "body") foreach (El h in s.Holders) if (Family(PlaceOf(h).A("type", "obj")) == f && PlaceOf(h).A("idx") == null) return h; return null;
            }
            string family = Family(type ?? "obj"); foreach (El h in s.Holders) if (Family(PlaceOf(h).A("type", "obj")) == family) return h; return null;
        }

        /// <summary>The placeholders behind a shape: that of the master first, then that of the layout.</summary>
        List<El> Chain(El shape, Sheet layout, out string family)
        {
            var r = new List<El>(); family = null; El ph = shape == null ? null : PlaceOf(shape); if (ph == null) return r; El below = Match(layout, ph, false); El kind = below == null ? ph : PlaceOf(below); if (ph.A("type") != null && kind.A("type") == null) kind = ph; family = Family(kind.A("type") ?? "obj"); El top = layout == null ? null : Match(layout.Parent, kind, true); if (top != null) r.Add(top); if (below != null) r.Add(below); return r;
        }

        El Styles(string family, Sheet master)
        {
            El t = master == null ? null : master.Root.K("p:txStyles"); return family == null || t == null ? defaults : t.K(family == "title" ? "p:titleStyle" : family == "body" ? "p:bodyStyle" : "p:otherStyle");
        }

        DrawingScope Scope(Sheet s, Sheet layout, Sheet master, ColorContext c, int index, bool slide)
        {
            var r = new DrawingScope { Part = s.Part, C = c, TableStyles = tableStyles, Ground = true }; string part = s.Part; string number = (first + index).ToString(CultureInfo.InvariantCulture); r.Link = h => Link(h, part, index); r.Field = (type, text) => type == "slidenum" ? number : text;
            if (slide) { r.Ancestors = e => { string f; return Chain(e, layout, out f); }; r.TextStyles = e => { string f; Chain(e, layout, out f); return new List<El> { Styles(f, master) }; }; } else { r.TextStyles = e => new List<El> { defaults }; r.Skip = e => PlaceOf(e) != null; } return r;
        }

        LinkTarget Link(El h, string part, int index)
        {
            string action = h.A("action", ""); int q = action.IndexOf("hlinkshowjump?jump=", StringComparison.Ordinal);
            if (q >= 0) { string to = action.Substring(q + 19); int page = to == "nextslide" ? index + 1 : to == "previousslide" ? index - 1 : to == "firstslide" ? 0 : to == "lastslide" ? slides.Count - 1 : -1; return page < 0 || page >= slides.Count ? null : new LinkTarget { Page = page }; }
            Rel r = pkg.Rel(part, h.A("r:id")); if (r == null || string.IsNullOrEmpty(r.Target)) return null; int at; if (!r.External) return places.TryGetValue(r.Target, out at) ? new LinkTarget { Page = at } : null; if (action.StartsWith("ppaction://macro", StringComparison.Ordinal) || action.StartsWith("ppaction://program", StringComparison.Ordinal)) return null; return new LinkTarget { Uri = r.Target };
        }

        // ------------------------------------------------------------------ slides

        Styled Background(Sheet s, ColorContext c)
        {
            for (; s != null; s = s.Parent)
            {
                El bg = s.Root.Path("p:cSld", "p:bg"); if (bg == null) continue; El pr = bg.K("p:bgPr"), rf = bg.K("p:bgRef"); if (pr != null) { El f = ShapePainter.FillOf(pr); return f == null ? null : new Styled(f, c, s.Part); }
                if (rf != null) { var st = new El("p:style"); var fr = new El("a:fillRef"); fr.SetAttributes(new[] { "idx", rf.A("idx", "0") }); El col = OfficeColor.Child(rf); if (col != null) { El back = col.Parent; fr.Add(col); col.Parent = back; } st.Add(fr); return ShapePainter.FillRef(st, c); }
            }
            return null;
        }

        Finished Finish(int index)
        {
            for (int i = 0; i < recent.Count; i++) if (recent[i].Index == index) { Finished r = recent[i]; recent.RemoveAt(i); recent.Add(r); return r; }
            var f = new Finished { Index = index, Under = new Group(), Above = new Group() }; var all = new Rect(0, 0, width, height); Sheet s = Load(slides[index].Part, "slideLayout"); sheets.Remove(slides[index].Part); pkg.Release(slides[index].Part);
            if (s == null || s.Tree == null) { f.Under.Add(new RectNode(0, 0, width, height, Paints.White, false)); f.Above.Add(new MissingNode(all)); Notes.Add("Slide " + (index + 1) + " is damaged."); Keep(f); return f; }
            Sheet layout = s.Parent, master = layout == null ? null : layout.Parent; El map = null; if (master != null) map = master.Root.K("p:clrMap"); foreach (Sheet q in new[] { layout, s }) { El own = q == null ? null : q.Root.Path("p:clrMapOvr", "a:overrideClrMapping"); if (own != null) map = own; }
            var c = new ColorContext(s.Theme, map); Brush under = paint.Fill(Background(s, c), all, 0) ?? Paints.White; f.Under.Add(new RectNode(0, 0, width, height, Paints.White, false)); if (under != Paints.White) f.Under.Add(new RectNode(0, 0, width, height, under, false)); paint.Ground = () => Behind(f.Under, all);
            GroupFrame whole = GroupFrame.Within(new Placement(0, 0, width, height), 0, 0, width, height); bool two = s.Root.Bool("showMasterSp", true), three = two && layout != null && layout.Root.Bool("showMasterSp", true);
            if (three && master != null) f.Above.Add(tree.Members(master.Tree, Scope(master, layout, master, c, index, false), Frame(master.Tree, whole), null)); if (two && layout != null) f.Above.Add(tree.Members(layout.Tree, Scope(layout, layout, master, c, index, false), Frame(layout.Tree, whole), null)); f.Above.Add(tree.Members(s.Tree, Scope(s, layout, master, c, index, true), Frame(s.Tree, whole), null)); paint.Ground = null; Keep(f); return f;
        }

        static Brush Behind(Group g, Rect all) { var b = new DrawingBrush(Group.Record(g)) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = all, ViewportUnits = BrushMappingMode.Absolute, Viewport = all, Stretch = Stretch.Fill }; b.Freeze(); return b; }

        /// <summary>The outermost group may have a frame of its own, like every other group.</summary>
        static GroupFrame Frame(El tree, GroupFrame whole)
        {
            El x = tree == null ? null : tree.Path("p:grpSpPr", "a:xfrm"), a = x == null ? null : x.K("a:ext"), b = x == null ? null : x.K("a:chExt"); if (a == null || b == null || Num.Parse(b.A("cx"), 0) <= 0 || Num.Parse(b.A("cy"), 0) <= 0 || Num.Parse(a.A("cx"), 0) <= 0 || Num.Parse(a.A("cy"), 0) <= 0) return whole; return whole.Enter(x);
        }

        void Keep(Finished f) { recent.Add(f); if (recent.Count > 12) recent.RemoveAt(0); }

        public override int PageCount { get { return slides.Count; } }
        public override PageSize GetPageSize(int page) { return new PageSize(width, height); }
        public override string GetPageLabel(int page) { return (first + page).ToString(CultureInfo.InvariantCulture); }

        public override Drawing GetDrawing(int page)
        {
            Finished f = Finish(page); var all = new Group { Clip = ShapePainter.Box(new Rect(0, 0, width, height)) }; all.Add(f.Under); all.Add(f.Above); return Group.Record(all);
        }

        public override TextPage GetText(int page) { var t = new TextPage(); Finish(page).Above.Collect(Mat.Identity, t, null); return t; }
        public override List<LinkArea> GetLinks(int page) { var l = new List<LinkArea>(); Finish(page).Above.Collect(Mat.Identity, null, l); return l; }

        // ------------------------------------------------------------------ titles, sections, notes

        static string Words(El body)
        {
            var sb = new StringBuilder(); if (body != null) foreach (El p in body.Ks("a:p")) { if (sb.Length > 0) sb.Append('\n'); foreach (El e in p.Kids) { if (e.Name == "a:br") sb.Append('\v'); else if (e.Name == "a:r" || e.Name == "a:fld") { El t = e.K("a:t"); if (t != null) sb.Append(t.Text); } } } return sb.ToString().Trim();
        }

        void Read(Slide s)
        {
            if (s.Read) return; s.Read = true; El e = null; try { e = pkg.Xml(s.Part); } catch (Exception x) { if (x is OutOfMemoryException) throw; Fault.Note(x); } pkg.Release(s.Part); if (e == null) return; s.Hidden = !e.Bool("show", true); El t = e.Path("p:cSld", "p:spTree"); if (t == null) return; var l = new List<El>(); Holders(t, l);
            foreach (El h in l) { string k = PlaceOf(h).A("type"); if (k == "title" || k == "ctrTitle") { string w = Words(h.K("p:txBody")).Replace('\n', ' ').Replace('\v', ' '); if (w.Length > 0) { s.Title = w.Length > 200 ? w.Substring(0, 200) : w; break; } } }
        }

        /// <summary>Hidden slides are passed over when the presentation is shown.</summary>
        public bool IsHidden(int page) { Read(slides[page]); return slides[page].Hidden; }

        public override List<OutlineItem> Outline
        {
            get
            {
                if (outline != null) return outline; outline = new List<OutlineItem>(); var by = new Dictionary<string, OutlineItem>();
                for (int i = 0; i < slides.Count; i++) { Read(slides[i]); string n = GetPageLabel(i) + (slides[i].Title == null ? "" : "  " + slides[i].Title); outline.Add(new OutlineItem { Title = n + (slides[i].Hidden ? "  (hidden)" : ""), Target = new LinkTarget { Page = i } }); if (slides[i].Id != null) by[slides[i].Id] = outline[i]; }
                El sl = root.Find("p14:sectionLst"); if (sl == null) return outline; var r = new List<OutlineItem>(); var seen = new HashSet<OutlineItem>();
                foreach (El x in sl.Ks("p14:section")) { var top = new OutlineItem { Title = x.A("name", "Section"), Open = true }; El ids = x.K("p14:sldIdLst"); if (ids != null) foreach (El q in ids.Ks("p14:sldId")) { OutlineItem o; if (by.TryGetValue(q.A("id", ""), out o) && seen.Add(o)) top.Children.Add(o); } if (top.Children.Count > 0) { top.Target = top.Children[0].Target; r.Add(top); } } if (r.Count == 0) return outline; foreach (OutlineItem o in outline) if (!seen.Contains(o)) r.Add(o); return outline = r;
            }
        }

        public override string GetNotes(int page)
        {
            string part = pkg.RelByKind(slides[page].Part, "notesSlide"); El e = part == null ? null : pkg.Xml(part); if (e == null) return null; pkg.Release(part); El t = e.Path("p:cSld", "p:spTree"); if (t == null) return null; var l = new List<El>(); Holders(t, l); var sb = new StringBuilder(); foreach (El h in l) if (PlaceOf(h).A("type") == "body") { string w = Words(h.K("p:txBody")); if (w.Length > 0) { if (sb.Length > 0) sb.Append('\n'); sb.Append(w); } } return sb.Length == 0 ? null : sb.ToString().Replace('\v', '\n');
        }
    }
}
