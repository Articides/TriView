using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TriView
{
    /// <summary>What the shapes of a drawing need to know about the document they are in.</summary>
    sealed class DrawingScope
    {
        public string Part; public ColorContext C;
        /// <summary>How many groups are around the current shape.</summary>
        public int Level;
        /// <summary>Shapes from which a shape inherits its look, from the general to the special one (placeholders of slides).</summary>
        public Func<El, List<El>> Ancestors;
        /// <summary>Text styles for a shape, from the general to the special one, without those in its ancestors.</summary>
        public Func<El, List<El>> TextStyles;
        public Func<El, LinkTarget> Link; public Func<string, string, string> Field; public Func<El, bool> Skip; public El TableStyles;
        /// <summary>Shapes can be filled with the background of the slide.</summary>
        public bool Ground;

        public DrawingScope Clone() { return (DrawingScope)MemberwiseClone(); }
        public TextPlace Place(ShapePainter p, El shape)
        {
            var t = new TextPlace { C = C, Part = Part, Paint = p, Link = Link, Field = Field }; if (TextStyles != null) t.Styles.AddRange(TextStyles(shape)); return t;
        }
    }

    /// <summary>
    /// Draws trees of DrawingML shapes: slides, SmartArt diagrams, drawings on charts. The elements have the
    /// same structure everywhere, only their namespaces differ.
    /// </summary>
    sealed class DrawingTree
    {
        readonly Package pkg; readonly ShapePainter paint;
        public DrawingTree(Package pkg, ShapePainter paint) { this.pkg = pkg; this.paint = paint; }

        static string Local(string n) { int c = n.IndexOf(':'); return c < 0 ? n : n.Substring(c + 1); }

        /// <summary>Child element by its name without the namespace.</summary>
        static El Kid(El e, string name)
        {
            if (e != null) foreach (El k in e.Kids) if (k.Name.Length == name.Length + 1 + k.Name.IndexOf(':') && k.Name.EndsWith(name, StringComparison.Ordinal)) return k;
            return null;
        }

        public Node Members(El tree, string part, ColorContext c, GroupFrame f) { return Members(tree, new DrawingScope { Part = part, C = c }, f, null); }

        public Node Members(El tree, DrawingScope s, GroupFrame f, Styled group)
        {
            var r = new Group(); if (tree == null) return r;
            foreach (El e in tree.Kids)
            {
                string n = Local(e.Name); if (n != "sp" && n != "pic" && n != "grpSp" && n != "cxnSp" && n != "graphicFrame") continue;
                try { if (Hidden(e) || s.Skip != null && s.Skip(e)) continue; r.Add(Member(e, n, s, f, group)); }
                catch (Exception x) { if (x is OutOfMemoryException) throw; Fault.Note(x); }
            }
            return r;
        }

        static bool Hidden(El e) { foreach (El k in e.Kids) if (k.Name.IndexOf(":nv", StringComparison.Ordinal) > 0) { El c = Kid(k, "cNvPr"); return c != null && c.Bool("hidden", false); } return false; }

        static El Named(El e) { foreach (El k in e.Kids) if (k.Name.IndexOf(":nv", StringComparison.Ordinal) > 0) return Kid(k, "cNvPr"); return null; }

        Node Member(El e, string kind, DrawingScope s, GroupFrame f, Styled group)
        {
            Group r = null; Placement p = new Placement();
            switch (kind)
            {
                case "sp": case "cxnSp": r = Shape(e, s, f, group, out p); break;
                case "pic": r = Pic(e, s, f, group, out p); break;
                case "graphicFrame": r = Frame(e, s, f, out p); break;
                case "grpSp":
                    {
                        El pr = Kid(e, "grpSpPr"), own = ShapePainter.FillOf(pr), x = pr == null ? null : pr.K("a:xfrm"), fx = pr == null ? null : pr.K("a:effectLst"); if (own != null && own.Name != "a:grpFill") group = new Styled(own, s.C, s.Part); Node n; s.Level++; try { n = Members(e, s, f.Enter(x), group); } finally { s.Level--; } p = f.Place(Placement.Read(x));
                        if (fx != null && fx.Kids.Count > 0 && p.W > 0 && p.H > 0 && s.Level < 10) n = Effects.Apply(n, new Rect(p.X, p.Y, p.W, p.H), new Styled(fx, s.C, s.Part), Mat.Identity); r = n as Group; if (r == null) { r = new Group(); r.Add(n); } break;
                    }
            }
            El name = Named(e), link = name == null || s.Link == null ? null : name.K("a:hlinkClick"); LinkTarget t = link == null ? null : s.Link(link);
            if (t != null && r != null) { var g = new Group { Link = t, Tip = string.IsNullOrEmpty(link.A("tooltip")) ? t.Uri : link.A("tooltip") }; double x0, y0, x1, y1; p.Shape.Bounds(0, 0, p.W, p.H, out x0, out y0, out x1, out y1); g.LinkArea = new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0)); g.Add(r); return g; }
            return r;
        }

        // ------------------------------------------------------------------ shapes

        static List<El> Line(El e, DrawingScope s) { var r = s.Ancestors == null ? new List<El>() : new List<El>(s.Ancestors(e)); r.Add(e); return r; }

        static El Last(List<El> l, Func<El, El> get) { for (int i = l.Count - 1; i >= 0; i--) { El r = get(l[i]); if (r != null) return r; } return null; }

        Styled FillFor(List<El> l, DrawingScope s, Styled group)
        {
            for (int i = l.Count - 1; i >= 0; i--)
            {
                El f = ShapePainter.FillOf(Kid(l[i], "spPr")); if (f != null) return f.Name == "a:grpFill" ? group : new Styled(f, s.C, s.Part);
                if (l[i].Bool("useBgFill", false) && s.Ground) return new Styled(new El("x:ground"), s.C, s.Part);
                Styled t = ShapePainter.FillRef(Kid(l[i], "style"), s.C); if (t != null) return t;
            }
            return null;
        }

        static LineSpec LineFor(List<El> l, DrawingScope s)
        {
            LineSpec r = null;
            foreach (El e in l)
            {
                Styled t = ShapePainter.LineRef(Kid(e, "style"), s.C); if (t != null) r = new LineSpec().Apply(t);
                El pr = Kid(e, "spPr"), ln = pr == null ? null : pr.K("a:ln"); if (ln != null) r = (r ?? new LineSpec()).Apply(new Styled(ln, s.C, s.Part));
            }
            return r;
        }

        static Styled EffectsFor(List<El> l, DrawingScope s)
        {
            for (int i = l.Count - 1; i >= 0; i--)
            {
                El pr = Kid(l[i], "spPr"), fx = pr == null ? null : pr.K("a:effectLst"); if (fx != null) return new Styled(fx, s.C, s.Part);
                Styled t = ShapePainter.EffectRef(Kid(l[i], "style"), s.C); if (t != null) return t;
            }
            return null;
        }

        Group Shape(El e, DrawingScope s, GroupFrame f, Styled group, out Placement p)
        {
            List<El> l = Line(e, s); El xf = Last(l, k => { El q = Kid(k, "spPr"); return q == null ? null : q.K("a:xfrm"); }), geo = Last(l, k => { El q = Kid(k, "spPr"); return q == null ? null : q.K("a:custGeom") ?? q.K("a:prstGeom"); });
            p = f.Place(Placement.Read(xf)); var r = new Group(); if (xf == null) return r;
            ShapeOutline o = ShapeGeometry.Make(geo, p.W, p.H); Styled fill = FillFor(l, s, group); LineSpec line = LineFor(l, s); Mat m = p.Shape; Group shape = paint.Shape(o, fill, line, p.Box, p.Rot); Styled fx = EffectsFor(l, s);
            TextBody t = null; Rect area = p.TextArea(o.Text); Placement at = p; El body = Kid(e, "txBody"), tx = Kid(e, "txXfrm");
            if (body != null && body.K("a:p") != null)
            {
                TextPlace place = s.Place(paint, e); var props = new List<El>(); foreach (El k in l) { El b = Kid(k, "txBody"); if (b == null) continue; props.Add(b.K("a:bodyPr")); place.Styles.Add(b.K("a:lstStyle")); }
                El style = Last(l, k => Kid(k, "style")), font = style == null ? null : style.K("a:fontRef"); if (font != null) { ColorContext c = s.C; place.Shape = q => { El col = OfficeColor.Child(font); if (col != null) { q.Fill = null; q.Ink = OfficeColor.Resolve(col, c); } string idx = font.A("idx", "minor"); if (idx == "major") { q.Latin = "+mj-lt"; q.EastAsia = "+mj-ea"; q.Complex = "+mj-cs"; } }; }
                t = new TextBody(body, place, props);
                if (tx != null) { Placement q = f.Place(Placement.Read(tx)); if (q.W > 0 && q.H > 0) { at = q; area = q.Box; at.FlipH = at.FlipV = false; at.Rot = q.Rot; } }
                if (t.Empty) t = null;
            }
            // Text without a visible shape around it carries the shape's shadow itself.
            bool bare = shape.Kids.Count == 0; if (!bare) { var g = new Group { M = m }; g.Add(Effects.Apply(shape, p.Box, fx, m)); r.Add(g); }
            if (t != null)
            {
                Mat turn = at.Text; if (t.Upright) turn = Mat.Translate(at.X, at.Y); if (t.Turn != 0) turn = Mat.Translate(-area.X - area.Width / 2, -area.Y - area.Height / 2).Mul(Mat.Rotate(t.Turn)).Mul(Mat.Translate(area.X + area.Width / 2, area.Y + area.Height / 2)).Mul(turn);
                var g = new Group { M = turn }; Node n = t.Warp == null ? t.Draw(area) : TextWarp.Draw(t, area, paint) ?? t.Draw(area); g.Add(bare && fx != null ? Effects.Apply(n, area, fx, turn) : n); r.Add(g);
            }
            return r;
        }

        // ------------------------------------------------------------------ pictures

        Group Pic(El e, DrawingScope s, GroupFrame f, Styled group, out Placement p)
        {
            List<El> l = Line(e, s); El xf = Last(l, k => { El q = Kid(k, "spPr"); return q == null ? null : q.K("a:xfrm"); }), pr = Kid(e, "spPr"), geo = pr == null ? null : pr.K("a:custGeom") ?? pr.K("a:prstGeom"), blip = Kid(e, "blipFill");
            p = f.Place(Placement.Read(xf)); var r = new Group(); if (xf == null || p.W <= 0 || p.H <= 0) return r; ShapeOutline o = ShapeGeometry.Make(geo, p.W, p.H); bool plain = geo == null || geo.A("prst") == "rect" && geo.Name == "a:prstGeom"; Mat m = p.Shape; var g = new Group { M = m }; var all = new Group();
            Styled fill = FillFor(l, s, group); LineSpec line = LineFor(l, s); Brush under = paint.Fill(fill, p.Box, p.Rot); if (under != null) paint.Add(all, o, under, null, null);
            Geometry frame = null; if (!plain) { var whole = new PathData(); foreach (ShapePath k in o.Paths) if (k.Fill != "none") whole.Append(k.P, Mat.Identity); if (!whole.IsEmpty) frame = TextFace.PathGeometryOf(whole, Mat.Identity, false); }
            all.Add(paint.PictureIn(blip, s.Part, s.C, p.Box, frame)); Pen pen = paint.Line(line, p.Box, p.Rot); if (pen != null) paint.Add(all, o, null, pen, line);
            Styled fx = EffectsFor(l, s); g.Add(Effects.Apply(all, p.Box, fx, m)); r.Add(g); return r;
        }

        // ------------------------------------------------------------------ frames with tables, charts, diagrams, objects

        Group Frame(El e, DrawingScope s, GroupFrame f, out Placement p)
        {
            List<El> l = Line(e, s); El xf = Last(l, k => { El x = Kid(k, "xfrm"); El q = Kid(k, "spPr"); return x ?? (q == null ? null : q.K("a:xfrm")); }); p = f.Place(Placement.Read(xf)); var r = new Group { M = p.Shape }; El d = e.Path("a:graphic", "a:graphicData"); if (d == null) return r; double w = p.W, h = p.H;
            foreach (El k in d.Kids)
                switch (k.Name)
                {
                    case "a:tbl": { var t = new SlideTable(k, s, paint, e); r.M = Mat.Translate(p.X, p.Y); r.Add(t.Draw(w, h)); return r; }
                    case "c:chart": { Rel q = pkg.Rel(s.Part, k.A("r:id")); r.Add(q == null ? new MissingNode(p.Box) : ChartNode(q.Target, w, h, s.C)); return r; }
                    case "dgm:relIds": r.Add(Diagram(k, s, w, h) ?? new MissingNode(p.Box)); return r;
                    case "p:oleObj": case "p:embed":
                        {
                            El pic = k.K("p:pic") ?? k.Find("p:pic");
                            if (pic != null) { El own = Kid(pic, "spPr"); Placement q = Placement.Read(own == null ? null : own.K("a:xfrm")); if (q.W > 0 && q.H > 0) { Placement z; var free = new Group(); free.Add(Pic(pic, s, f, null, out z)); return free; } r.Add(paint.PictureIn(Kid(pic, "blipFill"), s.Part, s.C, p.Box, null)); return r; }
                            // Older files keep the look of embedded objects in a VML drawing.
                            Node v = VmlPicture(k.A("spid"), s.Part, p.Box); r.Add(v ?? new MissingNode(p.Box)); return r;
                        }
                    case "lc:lockedCanvas": { El x = k.Path("a:grpSpPr", "a:xfrm"); r.Add(Members(k, s, Inner(x, w, h), null)); return r; }
                }
            return r;
        }

        static GroupFrame Inner(El xfrm, double w, double h)
        {
            Placement o = Placement.Read(xfrm); double x = o.X, y = o.Y, cw = o.W > 0 ? o.W : w, ch = o.H > 0 ? o.H : h; El a = xfrm == null ? null : xfrm.K("a:chOff"), b = xfrm == null ? null : xfrm.K("a:chExt"); if (a != null) { x = Num.Length(a.A("x"), Num.Emu, 0); y = Num.Length(a.A("y"), Num.Emu, 0); } if (b != null && Num.Length(b.A("cx"), Num.Emu, 0) > 0) { cw = Num.Length(b.A("cx"), Num.Emu, 0); ch = Num.Length(b.A("cy"), Num.Emu, 0); }
            return GroupFrame.Within(new Placement(0, 0, w, h), x, y, cw, ch);
        }

        Node VmlPicture(string id, string part, Rect box)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (Rel r in pkg.Rels(part).Values)
            {
                if (r.External || !r.Type.EndsWith("/vmlDrawing", StringComparison.Ordinal) || !pkg.Has(r.Target)) continue; El x; try { x = pkg.Xml(r.Target); } catch (Exception e) { Fault.Note(e); continue; }
                foreach (El v in x.Kids) { if (v.A("id") != id && v.A("o:spid") != id) continue; El i = v.K("v:imagedata"); string rid = i == null ? null : i.A("o:relid") ?? i.A("r:id"); Rel q = rid == null ? null : pkg.Rel(r.Target, rid); Picture p = q == null ? null : paint.Load(q.Target); return p == null ? null : new PictureNode(p, null, null, box); }
            }
            return null;
        }

        // ------------------------------------------------------------------ charts and diagrams

        public Node ChartNode(string part, double w, double h, ColorContext c)
        {
            if (part == null || !pkg.Has(part)) return new MissingNode(new Rect(0, 0, w, h));
            try { return new Chart(pkg, part, paint, c, this).Draw(w, h); } catch (Exception x) { if (x is OutOfMemoryException) throw; Fault.Note(x); return new MissingNode(new Rect(0, 0, w, h)); }
        }

        public Node Diagram(El relIds, string part, double w, double h, ColorContext c) { return Diagram(relIds, new DrawingScope { Part = part, C = c }, w, h); }

        Node Diagram(El ids, DrawingScope s, double w, double h)
        {
            Rel dm = pkg.Rel(s.Part, ids.A("r:dm")); if (dm == null || !pkg.Has(dm.Target)) return null; El data = pkg.Xml(dm.Target); El ext = data.Find("dsp:dataModelExt"); Rel dr = ext == null ? null : pkg.Rel(s.Part, ext.A("relId"));
            if (dr == null)
                // The drawing may still be there without a proper reference: it has the number of the data part.
                foreach (Rel r in pkg.Rels(s.Part).Values) if (r.Type.EndsWith("/diagramDrawing", StringComparison.Ordinal) && Digits(r.Target) == Digits(dm.Target)) dr = r;
            if (dr != null && pkg.Has(dr.Target)) { El tree = pkg.Xml(dr.Target).Find("dsp:spTree"); if (tree != null) { DrawingScope q = s.Clone(); q.Part = dr.Target; q.Ancestors = null; q.TextStyles = null; q.Skip = null; return Members(tree, q, Inner(tree.Path("dsp:grpSpPr", "a:xfrm"), w, h), null); } }
            return Outline(data, s, w, h);
        }

        static string Digits(string s) { string r = ""; for (int i = s.LastIndexOf('/') + 1; i < s.Length; i++) if (char.IsDigit(s[i])) r += s[i]; return r; }

        /// <summary>A diagram whose drawing was not saved: its texts in boxes side by side.</summary>
        Node Outline(El data, DrawingScope s, double w, double h)
        {
            var points = new Dictionary<string, El>(); var kids = new Dictionary<string, List<KeyValuePair<int, string>>>(); string root = null;
            foreach (El p in data.All("dgm:pt")) { string id = p.A("modelId"); if (id == null) continue; string type = p.A("type", "node"); if (type == "doc") root = id; if (type == "doc" || type == "node" || type == "asst") points[id] = p; }
            foreach (El c in data.All("dgm:cxn")) { if (c.A("type", "parOf") != "parOf") continue; string a = c.A("srcId"), b = c.A("destId"); if (a == null || b == null) continue; List<KeyValuePair<int, string>> l; if (!kids.TryGetValue(a, out l)) kids[a] = l = new List<KeyValuePair<int, string>>(); l.Add(new KeyValuePair<int, string>(c.Int("srcOrd", 0), b)); }
            List<KeyValuePair<int, string>> top; if (root == null || !kids.TryGetValue(root, out top) || top.Count == 0) return null; top.Sort((a, b) => a.Key.CompareTo(b.Key)); var r = new Group(); int n = top.Count; bool tall = h > w; double gap = 12, cw = tall ? w : (w - (n - 1) * gap) / n, ch = tall ? (h - (n - 1) * gap) / n : h; if (cw < 8 || ch < 8) return null;
            Color accent = s.C.Scheme("accent1"); Brush fill = Paints.Solid(accent), soft = Paints.Solid(Color.FromArgb(50, accent.R, accent.G, accent.B));
            for (int i = 0; i < n; i++)
            {
                double x = tall ? 0 : i * (cw + gap), y = tall ? i * (ch + gap) : 0, head = Math.Min(ch, Math.Max(36, ch * 0.3)); var lines = new List<KeyValuePair<int, El>>(); Collect(top[i].Value, 0, points, kids, lines, 0); if (lines.Count == 0) continue; if (lines.Count == 1) { head = Math.Min(ch, 120); y += tall ? 0 : (ch - head) / 2; }
                r.Add(new RectNode(x, y, cw, head, fill, false)); TextOf(lines[0].Value, s, new Rect(x, y, cw, head), Colors.White, 16, "ctr", r); if (lines.Count == 1) continue; r.Add(new RectNode(x, y + head, cw, ch - head, soft, false)); double each = (ch - head) / Math.Max(1, lines.Count - 1);
                for (int k = 1; k < lines.Count; k++) TextOf(lines[k].Value, s, new Rect(x + lines[k].Key * 8, y + head + (k - 1) * Math.Min(40, each), Math.Max(8, cw - lines[k].Key * 8), Math.Min(40, each)), s.C.Scheme("tx1"), 12, "l", r);
            }
            return r;
        }

        static void Collect(string id, int depth, Dictionary<string, El> points, Dictionary<string, List<KeyValuePair<int, string>>> kids, List<KeyValuePair<int, El>> to, int guard)
        {
            El p; if (guard > 40 || to.Count > 200 || !points.TryGetValue(id, out p)) return; to.Add(new KeyValuePair<int, El>(depth, p.K("dgm:t"))); List<KeyValuePair<int, string>> l; if (!kids.TryGetValue(id, out l)) return; l.Sort((a, b) => a.Key.CompareTo(b.Key)); foreach (var k in l) Collect(k.Value, depth + 1, points, kids, to, guard + 1);
        }

        void TextOf(El body, DrawingScope s, Rect area, Color ink, double size, string align, Group to)
        {
            if (body == null) return; var place = new TextPlace { C = s.C, Part = s.Part, Paint = paint }; var st = new El("a:lstStyle"); var lv = new El("a:lvl1pPr"); lv.SetAttributes(new[] { "algn", align }); st.Add(lv); place.Styles.Add(st); place.Shape = q => { q.Size = size; q.Ink = ink; }; var t = new TextBody(body, place, new El[0]) { Anchor = "ctr" }; if (!t.Empty) to.Add(t.Draw(area));
        }
    }
}
