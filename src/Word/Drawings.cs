using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace TriView.Word
{
    /// <summary>A picture or shape that is ready to be placed in the text.</summary>
    sealed class DrawnObject
    {
        public bool Inline; public Node Node; public double Width, Height, DistL, DistT, DistR, DistB, EffL, EffT, EffR, EffB; public bool Behind;
        public string RelH = "column", RelV = "paragraph", AlignH, AlignV, Wrap = "none", Side; public double OffH, OffV; public double? PctH, PctV; public Point[] Contour; public long Z;
    }

    sealed partial class WordDocument
    {
        int drawingDepth;

        List<DrawnObject> ReadDrawing(El e, Story s, RunStyle st)
        {
            var r = new List<DrawnObject>(); if (drawingDepth > 6) return r; drawingDepth++;
            try
            {
                if (e.Name == "w:drawing") foreach (El k in e.Kids) { if (k.Name == "wp:inline" || k.Name == "wp:anchor") { DrawnObject o = Anchor(k, s); if (o != null) r.Add(o); } }
                else Vml(e, s, r);
            }
            catch (Exception x) { if (x is OutOfMemoryException || x is DocumentException) throw; Fault.Note(x); }
            finally { drawingDepth--; }
            return r;
        }

        DrawnObject Anchor(El k, Story s)
        {
            bool inline = k.Name == "wp:inline"; El ext = k.K("wp:extent"), doc = k.K("wp:docPr"), data = k.Path("a:graphic", "a:graphicData"); if (data == null || k.Bool("hidden", false) || doc != null && doc.Bool("hidden", false)) return null;
            double w = ext == null ? 0 : Num.Length(ext.A("cx"), Num.Emu, 0), h = ext == null ? 0 : Num.Length(ext.A("cy"), Num.Emu, 0); if (w < 0 || h < 0 || w > 20000 || h > 20000) return null;
            var o = new DrawnObject { Inline = inline, Width = w, Height = h }; El fx = k.K("wp:effectExtent"); if (fx != null) { o.EffL = Num.Length(fx.A("l"), Num.Emu, 0); o.EffT = Num.Length(fx.A("t"), Num.Emu, 0); o.EffR = Num.Length(fx.A("r"), Num.Emu, 0); o.EffB = Num.Length(fx.A("b"), Num.Emu, 0); }
            double grown = h; Node n = Graphic(data, s, w, ref grown); if (n == null) return null; o.Height = grown;
            El link = doc == null ? null : doc.K("a:hlinkClick"); Rel rel = link == null ? null : pkg.Rel(s.Part, link.A("r:id")); if (rel != null) { var g = new Group { Link = rel.Target.StartsWith("#", StringComparison.Ordinal) ? Bookmark(rel.Target.Substring(1)) : new LinkTarget { Uri = rel.Target }, LinkArea = new Rect(0, 0, w, o.Height), Tip = link.A("tooltip") ?? rel.Target }; g.Add(n); n = g; }
            if (inline)
            {
                // Effects outside of the frame take room in the line, too.
                if (o.EffL != 0 || o.EffT != 0 || o.EffR != 0 || o.EffB != 0) { var g = new Group(o.EffL, o.EffT); g.Add(n); n = g; o.Width += o.EffL + o.EffR; o.Height += o.EffT + o.EffB; }
                o.Node = n; return o;
            }
            o.Node = n; o.Behind = k.Bool("behindDoc", false); o.Z = (long)Num.Parse(k.A("relativeHeight"), 0); o.DistL = Num.Length(k.A("distL"), Num.Emu, 0); o.DistT = Num.Length(k.A("distT"), Num.Emu, 0); o.DistR = Num.Length(k.A("distR"), Num.Emu, 0); o.DistB = Num.Length(k.A("distB"), Num.Emu, 0);
            El ph = k.K("wp:positionH"), pv = k.K("wp:positionV"), sp = k.K("wp:simplePos");
            if (k.Bool("simplePos", false) && sp != null) { o.RelH = o.RelV = "page"; o.OffH = Num.Length(sp.A("x"), Num.Emu, 0); o.OffV = Num.Length(sp.A("y"), Num.Emu, 0); }
            else
            {
                if (ph != null) { o.RelH = ph.A("relativeFrom", "column"); if (ph.K("wp:align") != null) o.AlignH = ph.K("wp:align").InnerText().Trim(); if (ph.K("wp:posOffset") != null) o.OffH = Num.Length(ph.K("wp:posOffset").InnerText().Trim(), Num.Emu, 0); if (ph.K("wp14:pctPosHOffset") != null) o.PctH = Num.Parse(ph.K("wp14:pctPosHOffset").InnerText().Trim(), 0) / 100000; }
                if (pv != null) { o.RelV = pv.A("relativeFrom", "paragraph"); if (pv.K("wp:align") != null) o.AlignV = pv.K("wp:align").InnerText().Trim(); if (pv.K("wp:posOffset") != null) o.OffV = Num.Length(pv.K("wp:posOffset").InnerText().Trim(), Num.Emu, 0); if (pv.K("wp14:pctPosVOffset") != null) o.PctV = Num.Parse(pv.K("wp14:pctPosVOffset").InnerText().Trim(), 0) / 100000; }
            }
            foreach (El q in k.Kids)
                switch (q.Name)
                {
                    case "wp:wrapNone": o.Wrap = "none"; break;
                    case "wp:wrapSquare": o.Wrap = "square"; o.Side = q.A("wrapText", "bothSides"); break;
                    case "wp:wrapTopAndBottom": o.Wrap = "topAndBottom"; break;
                    case "wp:wrapTight":
                    case "wp:wrapThrough":
                        {
                            o.Wrap = q.Name == "wp:wrapTight" ? "tight" : "through"; o.Side = q.A("wrapText", "bothSides"); El poly = q.K("wp:wrapPolygon"); var pts = new List<Point>();
                            if (poly != null) foreach (El p in poly.Kids) if (p.Name == "wp:start" || p.Name == "wp:lineTo") pts.Add(new Point(p.Dbl("x", 0) / 21600, p.Dbl("y", 0) / 21600)); if (pts.Count > 2) o.Contour = pts.ToArray(); break;
                        }
                }
            return o;
        }

        /// <summary>Contents of an a:graphicData element. The height grows when a text box fits itself to its text.</summary>
        Node Graphic(El data, Story s, double w, ref double h)
        {
            foreach (El e in data.Kids)
                switch (e.Name)
                {
                    case "pic:pic": { Placement p = Placement.Read(e.Path("pic:spPr", "a:xfrm")); p.X = p.Y = 0; p.W = w; p.H = h; return Pic(e, s, p, null); }
                    case "wps:wsp": { Placement p = Placement.Read(e.Path("wps:spPr", "a:xfrm")); p.X = p.Y = 0; p.W = w; p.H = h; Node n = Wsp(e, s, ref p, null); h = p.H; return n; }
                    case "wpg:wgp": { Placement p = Placement.Read(e.Path("wpg:grpSpPr", "a:xfrm")); El x = e.Path("wpg:grpSpPr", "a:xfrm"); return Wgp(e, s, FrameFor(x, p, w, h), e.K("wpg:grpSpPr"), null); }
                    case "wpc:wpc": return Canvas(e, s, w, h);
                    case "c:chart": { Rel r = pkg.Rel(s.Part, e.A("r:id")); return r == null ? null : tree.ChartNode(r.Target, w, h, colors); }
                    case "dgm:relIds": { Node n = tree.Diagram(e, s.Part, w, h, colors); return n ?? new MissingNode(new Rect(0, 0, w, h)); }
                    case "lc:lockedCanvas": return tree.Members(e, s.Part, colors, FrameFor(e.Path("a:grpSpPr", "a:xfrm"), Placement.Read(e.Path("a:grpSpPr", "a:xfrm")), w, h));
                }
            return new MissingNode(new Rect(0, 0, w, h));
        }

        static GroupFrame FrameFor(El xfrm, Placement p, double w, double h)
        {
            El o = xfrm == null ? null : xfrm.K("a:chOff"), e = xfrm == null ? null : xfrm.K("a:chExt"); double ox = 0, oy = 0, cw = w, ch = h; if (o != null) { ox = Num.Length(o.A("x"), Num.Emu, 0); oy = Num.Length(o.A("y"), Num.Emu, 0); } if (e != null) { cw = Num.Length(e.A("cx"), Num.Emu, 0); ch = Num.Length(e.A("cy"), Num.Emu, 0); }
            p.X = p.Y = 0; p.W = w; p.H = h; return GroupFrame.Within(p, ox, oy, cw, ch);
        }

        Node Wgp(El g, Story s, GroupFrame f, El pr, Styled fill)
        {
            var r = new Group(); El own = ShapePainter.FillOf(pr); if (own != null && own.Name != "a:grpFill") fill = new Styled(own, colors, s.Part);
            foreach (El e in g.Kids)
                switch (e.Name)
                {
                    case "pic:pic": r.Add(Pic(e, s, f.Place(Placement.Read(e.Path("pic:spPr", "a:xfrm"))), fill)); break;
                    case "wps:wsp": { Placement p = f.Place(Placement.Read(e.Path("wps:spPr", "a:xfrm"))); r.Add(Wsp(e, s, ref p, fill)); break; }
                    case "wpg:grpSp": r.Add(Wgp(e, s, f.Enter(e.Path("wpg:grpSpPr", "a:xfrm")), e.K("wpg:grpSpPr"), fill)); break;
                    case "wpg:graphicFrame": { Placement p = f.Place(Placement.Read(e.K("wpg:xfrm") ?? e.K("a:xfrm"))); El d = e.Path("a:graphic", "a:graphicData"); double h = p.H; Node n = d == null ? null : Graphic(d, s, p.W, ref h); if (n != null) { var q = new Group { M = p.Shape }; q.Add(n); r.Add(q); } break; }
                }
            return r;
        }

        Node Canvas(El c, Story s, double w, double h)
        {
            var r = new Group(); El bg = ShapePainter.FillOf(c.K("wpc:bg")), whole = c.Path("wpc:whole", "a:ln"); var box = new Rect(0, 0, w, h);
            Brush b = shapes.Fill(bg == null ? null : new Styled(bg, colors, s.Part), box, 0); if (b != null) r.Add(new RectNode(0, 0, w, h, b, false));
            r.Add(Wgp(c, s, new GroupFrame(), null, null));
            if (whole != null) { Pen p = shapes.Line(new LineSpec().Apply(new Styled(whole, colors, s.Part)), box, 0); if (p != null) r.Add(new ShapeNode(ShapePainter.Box(box), null, p)); }
            return r;
        }

        Styled Specific(El pr, El style, string part, Styled group)
        {
            El f = ShapePainter.FillOf(pr); if (f != null) return f.Name == "a:grpFill" ? group : new Styled(f, colors, part);
            return ShapePainter.FillRef(style, colors);
        }

        LineSpec LineOf(El pr, El style, string part)
        {
            Styled a = ShapePainter.LineRef(style, colors); El ln = pr == null ? null : pr.K("a:ln"); if (a == null && ln == null) return null;
            return new LineSpec().Apply(a).Apply(ln == null ? null : new Styled(ln, colors, part));
        }

        Styled EffectsOf(El pr, El style, string part) { El l = pr == null ? null : pr.K("a:effectLst"); return l != null ? new Styled(l, colors, part) : ShapePainter.EffectRef(style, colors); }

        Node Pic(El e, Story s, Placement p, Styled group)
        {
            El pr = e.K("pic:spPr"), geo = pr == null ? null : pr.K("a:custGeom") ?? pr.K("a:prstGeom"); ShapeOutline o = ShapeGeometry.Make(geo, p.W, p.H); bool plain = geo == null || geo.A("prst") == "rect"; Styled fill = Specific(pr, e.K("pic:style"), s.Part, group); LineSpec line = LineOf(pr, e.K("pic:style"), s.Part);
            var g = new Group(); Brush b = shapes.Fill(fill, p.Box, p.Rot); if (b != null) shapes.Add(g, o, b, null, null);
            Geometry frame = plain || o.Paths.Count == 0 ? null : TextFace.PathGeometryOf(o.Paths[0].P, Mat.Identity, false); g.Add(shapes.PictureIn(e.K("pic:blipFill"), s.Part, colors, p.Box, frame)); Pen pen = shapes.Line(line, p.Box, p.Rot); if (pen != null) shapes.Add(g, o, null, pen, line);
            Mat m = p.Shape; var r = new Group { M = m }; r.Add(Effects.Apply(g, p.Box, EffectsOf(pr, e.K("pic:style"), s.Part), m)); return r;
        }

        /// <summary>A shape, possibly with text in it.</summary>
        Node Wsp(El e, Story s, ref Placement p, Styled group)
        {
            El pr = e.K("wps:spPr"), style = e.K("wps:style"), geo = pr == null ? null : pr.K("a:custGeom") ?? pr.K("a:prstGeom"), body = e.K("wps:bodyPr"), txt = e.Path("wps:txbx", "w:txbxContent"); Styled fill = Specific(pr, style, s.Part, group); LineSpec line = LineOf(pr, style, s.Part);
            El font = style == null ? null : style.K("a:fontRef"), fc = OfficeColor.Child(font); Color? ink = fc == null ? (Color?)null : OfficeColor.Resolve(fc, colors);
            BoxText t = null; ShapeOutline o = ShapeGeometry.Make(geo, p.W, p.H);
            if (txt != null)
            {
                t = LayoutBox(txt.Kids, s, new BoxFormat(body), p.TextArea(o.Text), ink, ink == null ? shapes.AverageColor(fill) : null, s.Host);
                if (body != null && body.K("a:spAutoFit") != null && Math.Abs(p.Rot % 180) < 0.01)
                {
                    // The box takes the height its text needs, as Word does when it opens a file.
                    double need = t.Needed + (p.H - o.Text.Height); if (need > p.H + 0.5) { p.H = need; o = ShapeGeometry.Make(geo, p.W, p.H); }
                }
            }
            Mat m = p.Shape; var r = new Group(); var g = new Group { M = m }; Group shape = shapes.Shape(o, fill, line, p.Box, p.Rot); Styled fx = EffectsOf(pr, style, s.Part);
            if (shape.Kids.Count > 0) { g.Add(Effects.Apply(shape, p.Box, fx, m)); r.Add(g); }
            if (t != null) { var q = new Group { M = p.Text }; q.Add(t.Draw(p.TextArea(o.Text))); r.Add(q); }
            return r;
        }

        // ------------------------------------------------------------------ text inside of shapes

        /// <summary>How text sits in a box.</summary>
        sealed class BoxFormat
        {
            public double L = 9.6, T = 4.8, R = 9.6, B = 4.8; public string Anchor = "t", Vert = "horz"; public bool Wrap = true;
            public BoxFormat() { }
            public BoxFormat(El b)
            {
                if (b == null) return; L = Num.Length(b.A("lIns"), Num.Emu, L); T = Num.Length(b.A("tIns"), Num.Emu, T); R = Num.Length(b.A("rIns"), Num.Emu, R); B = Num.Length(b.A("bIns"), Num.Emu, B); Anchor = b.A("anchor", "t"); Vert = b.A("vert", "horz"); Wrap = b.A("wrap", "square") != "none";
            }
            public bool Turned { get { return Vert != "horz" && Vert != "wordArtVert" && Vert != "wordArtVertRtl"; } }
        }

        sealed class BoxText
        {
            public Galley G; public BoxFormat F; public double Height;
            public double Needed { get { return Height + F.T + F.B; } }

            public Node Draw(Rect r)
            {
                var g = new Group(); double w = Math.Max(1, r.Width - F.L - F.R), h = Math.Max(1, r.Height - F.T - F.B), room = F.Turned ? w : h, free = Math.Max(0, room - Height), dy = F.Anchor == "ctr" ? free / 2 : F.Anchor == "b" ? free : 0;
                if (F.Turned) g.M = F.Vert == "vert270" ? new Mat(0, -1, 1, 0, r.X + F.L, r.Y + F.T + h) : new Mat(0, 1, -1, 0, r.X + F.L + w, r.Y + F.T); else g.M = Mat.Translate(r.X + F.L, r.Y + F.T);
                Put(g, G.Items, 0, dy);
                // Lines that do not fit into the box are not shown.
                if (Height > room + 2) { var c = new Group { Clip = ShapePainter.Box(new Rect(r.X - 400, r.Y - (dy > 0 ? 400 : 2), r.Width + 800, r.Height + 4)) }; if (F.Turned) c.Clip = ShapePainter.Box(new Rect(r.X - 2, r.Y - 400, r.Width + 4, r.Height + 800)); c.Add(g); return c; }
                return g;
            }
        }

        /// <param name="ground">Colour behind the text; automatic text becomes white on a dark one.</param>
        BoxText LayoutBox(List<El> kids, Story s, BoxFormat f, Rect area, Color? ink, Color? ground, Host outer)
        {
            double w = Math.Max(4, area.Width - f.L - f.R), h = Math.Max(4, area.Height - f.T - f.B); var g = new Galley(f.Turned ? h : w, outer) { InTable = true };
            Story t = s.Inner(); t.Cell = null; t.InShape = true; t.Ground = ground != null && ground.Value.A > 127 ? ground : null; t.Vertical = f.Vert == "eaVert" || f.Vert == "mongolianVert"; if (t.Section == null && outer != null) t.Section = outer.Section; Color? keep = shapeInk; shapeInk = ink;
            try { LayoutBlocks(g, kids, t); } finally { shapeInk = keep; }
            double end = g.End() + (g.Last == null ? 0 : g.Last.P.After); return new BoxText { G = g, F = f, Height = end };
        }

        // ------------------------------------------------------------------ VML, the drawing language of older versions

        static Dictionary<string, string> Css(string s)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); if (s != null) foreach (string p in s.Split(';')) { int c = p.IndexOf(':'); if (c > 0) d[p.Substring(0, c).Trim()] = p.Substring(c + 1).Trim(); } return d;
        }
        static string Get(Dictionary<string, string> d, string k, string fallback) { string v; return d.TryGetValue(k, out v) && v.Length > 0 ? v : fallback; }
        static double Px(string s, double unit, double fallback) { return Num.Length(s, unit, fallback); }

        void Vml(El e, Story s, List<DrawnObject> r)
        {
            var types = new Dictionary<string, El>(); foreach (El k in e.All("v:shapetype")) if (k.A("id") != null) { types["#" + k.A("id")] = k; vmlTypes["#" + k.A("id")] = k; }
            foreach (El k in e.Kids)
            {
                if (!IsVml(k.Name)) continue; Dictionary<string, string> c = Css(k.A("style")); if (Get(c, "visibility", "") == "hidden") continue;
                double w = Px(Get(c, "width", null), 1, 0), h = Px(Get(c, "height", null), 1, 0); bool line = k.Name == "v:line"; Point a = new Point(), b = new Point();
                if (e.Name == "w:object" && (w <= 0 || h <= 0)) { if (w <= 0) w = Num.Length(e.A("w:dxaOrig"), Num.Twip, 0); if (h <= 0) h = Num.Length(e.A("w:dyaOrig"), Num.Twip, 0); }
                if (line) { a = Pair(k.A("from", "0,0")); b = Pair(k.A("to", "10,10")); w = Math.Abs(a.X - b.X); h = Math.Abs(a.Y - b.Y); }
                if (k.A("o:hr") == "t")
                {
                    // Horizontal rule: a line across the column or a part of it.
                    double pct = Num.Parse(k.A("o:hrpct"), 1000) / 1000, wide = (s.Host == null ? 624 : s.Host.Width) * (w > 1 && !k.Has("o:hrpct") ? 0 : pct <= 0 ? 1 : pct); if (wide <= 0) wide = w; h = Math.Max(1, h); var g0 = new Group(); Color hc = VmlColor(k.A("fillcolor"), Color.FromRgb(0xA0, 0xA0, 0xA0)); g0.Add(new RectNode(0, 0, wide, h, Paints.Solid(hc), true)); r.Add(new DrawnObject { Inline = true, Node = g0, Width = wide, Height = h }); continue;
                }
                bool absolute = Get(c, "position", "") == "absolute" || line && Get(c, "position", "") != "static" && c.Count > 0; var o = new DrawnObject { Inline = !absolute, Width = w, Height = h };
                double pw = Num.Parse(Get(c, "mso-width-percent", "0"), 0) / 1000, ph = Num.Parse(Get(c, "mso-height-percent", "0"), 0) / 1000; SectionProps sec = s.Section; if (sec != null && pw > 0) o.Width = w = pw * (Get(c, "mso-width-relative", "page") == "margin" ? sec.TextWidth : sec.W); if (sec != null && ph > 0) o.Height = h = ph * (Get(c, "mso-height-relative", "page") == "margin" ? sec.H - sec.Top - sec.Bottom : sec.H);
                var p = new Placement(0, 0, w, h) { Rot = Angle(Get(c, "rotation", "0")) }; string flip = Get(c, "flip", k.A("flip", "")); p.FlipH = flip.IndexOf('x') >= 0; p.FlipV = flip.IndexOf('y') >= 0; if (line) { if (b.X < a.X != b.Y < a.Y) p.FlipV = !p.FlipV; }
                o.Node = VmlShape(k, s, ref p); if (o.Node == null) continue; o.Height = p.H;
                if (absolute)
                {
                    o.OffH = Px(Get(c, "margin-left", Get(c, "left", "0")), 1, 0); o.OffV = Px(Get(c, "margin-top", Get(c, "top", "0")), 1, 0); if (line) { o.OffH += Math.Min(a.X, b.X); o.OffV += Math.Min(a.Y, b.Y); }
                    string ph1 = Get(c, "mso-position-horizontal", "absolute"), pv1 = Get(c, "mso-position-vertical", "absolute"), rh = Get(c, "mso-position-horizontal-relative", "text"), rv = Get(c, "mso-position-vertical-relative", "text"); if (ph1 != "absolute") o.AlignH = ph1; if (pv1 != "absolute") o.AlignV = pv1;
                    o.RelH = rh == "page" ? "page" : rh == "margin" ? "margin" : rh == "char" ? "character" : rh == "left-margin-area" ? "leftMargin" : rh == "right-margin-area" ? "rightMargin" : "column"; o.RelV = rv == "page" ? "page" : rv == "margin" ? "margin" : rv == "line" ? "line" : rv == "top-margin-area" ? "topMargin" : rv == "bottom-margin-area" ? "bottomMargin" : "paragraph";
                    double z = Num.Parse(Get(c, "z-index", "0"), 0); o.Z = (long)z; o.Behind = z < 0; El wr = k.K("w10:wrap"); string kind = wr == null ? "none" : wr.A("type", "none"); o.Wrap = kind == "topAndBottom" ? "topAndBottom" : kind == "square" || kind == "tight" || kind == "through" ? "square" : "none"; if (wr != null) { string sd = wr.A("side"); o.Side = sd == "left" || sd == "right" || sd == "largest" ? sd : "bothSides"; if (wr.A("anchorx") == "page") o.RelH = "page"; else if (wr.A("anchorx") == "margin") o.RelH = "margin"; if (wr.A("anchory") == "page") o.RelV = "page"; else if (wr.A("anchory") == "margin") o.RelV = "margin"; }
                    o.DistL = Px(Get(c, "mso-wrap-distance-left", null), 1, 12); o.DistR = Px(Get(c, "mso-wrap-distance-right", null), 1, 12); o.DistT = Px(Get(c, "mso-wrap-distance-top", null), 1, 0); o.DistB = Px(Get(c, "mso-wrap-distance-bottom", null), 1, 0);
                }
                string href = k.A("href"); if (href != null) { var g = new Group { Link = href.StartsWith("#", StringComparison.Ordinal) ? Bookmark(href.Substring(1)) : new LinkTarget { Uri = href }, LinkArea = new Rect(0, 0, o.Width, o.Height), Tip = href }; g.Add(o.Node); o.Node = g; }
                r.Add(o);
            }
        }

        readonly Dictionary<string, El> vmlTypes = new Dictionary<string, El>();
        static bool IsVml(string n) { switch (n) { case "v:shape": case "v:rect": case "v:roundrect": case "v:oval": case "v:line": case "v:polyline": case "v:group": case "v:image": case "v:curve": case "v:arc": return true; } return false; }
        static Point Pair(string s) { string[] p = s.Split(','); return new Point(Px(p[0].Trim(), 1, 0), p.Length > 1 ? Px(p[1].Trim(), 1, 0) : 0); }
        static double Angle(string s) { return s.EndsWith("fd", StringComparison.Ordinal) ? Num.Parse(s.Substring(0, s.Length - 2), 0) / 65536 : Num.Parse(s, 0); }

        Color VmlColor(string s, Color fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback; int b = s.IndexOf('['); if (b > 0) s = s.Substring(0, b); s = s.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) { string h = s.Substring(1); if (h.Length == 3) h = "" + h[0] + h[0] + h[1] + h[1] + h[2] + h[2]; return Paints.Hex(h, fallback); }
            if (s.StartsWith("rgb(", StringComparison.Ordinal)) { string[] p = s.Substring(4).TrimEnd(')').Split(','); if (p.Length == 3) return Color.FromRgb((byte)Num.Parse(p[0], 0), (byte)Num.Parse(p[1], 0), (byte)Num.Parse(p[2], 0)); }
            string n = s.Split(' ')[0].ToLowerInvariant();
            switch (n) { case "windowtext": case "black": return Colors.Black; case "window": case "white": return Colors.White; case "fill": case "none": case "this": return fallback; case "buttonface": return Color.FromRgb(240, 240, 240); case "infobackground": return Color.FromRgb(255, 255, 225); }
            try { var c = (Color)ColorConverter.ConvertFromString(n); return c; } catch (FormatException) { return fallback; }
        }

        static double Share(string s, double fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback; if (s.EndsWith("f", StringComparison.Ordinal)) return Num.Parse(s.TrimEnd('f'), fallback * 65536) / 65536; if (s.EndsWith("%", StringComparison.Ordinal)) return Num.Parse(s.TrimEnd('%'), fallback * 100) / 100; double v = Num.Parse(s, fallback); return v > 1 && v > 100 ? v / 65536 : v;
        }

        static string Of(El k, El type, string name) { return k.A(name) ?? (type == null ? null : type.A(name)); }

        Brush VmlFill(El k, string part, Rect box, bool force)
        {
            El type; vmlTypes.TryGetValue(k.A("type", ""), out type); El f = k.K("v:fill") ?? (type == null ? null : type.K("v:fill")); string on = Of(k, type, "filled"); if (on == "f" || on == "false" || f != null && !f.Bool("on", true) && !force) return null;
            Color c = VmlColor((f == null ? null : f.A("color")) ?? Of(k, type, "fillcolor"), Colors.White); double op = Share(f == null ? null : f.A("opacity"), 1); c = Color.FromArgb((byte)Math.Round(255 * Math.Max(0, Math.Min(1, op))), c.R, c.G, c.B); string kind = f == null ? "solid" : f.A("type", "solid");
            if (kind == "gradient" || kind == "gradientRadial")
            {
                Color d = VmlColor(f.A("color2"), Colors.White); double fo = Share(f.A("focus"), 0), op2 = Share(f.A("o:opacity2"), op); d = Color.FromArgb((byte)Math.Round(255 * Math.Max(0, Math.Min(1, op2))), d.R, d.G, d.B); var st = new GradientStopCollection(); string cs = f.A("colors");
                if (cs != null) foreach (string q in cs.Split(';')) { string t = q.Trim(); int i = t.IndexOf(' '); if (i > 0) st.Add(new GradientStop(VmlColor(t.Substring(i + 1), c), Share(t.Substring(0, i), 0))); }
                if (st.Count < 2) { st.Clear(); if (Math.Abs(Math.Abs(fo) - 0.5) < 0.01) { st.Add(new GradientStop(fo > 0 ? c : d, 0)); st.Add(new GradientStop(fo > 0 ? d : c, 0.5)); st.Add(new GradientStop(fo > 0 ? c : d, 1)); } else { bool turn = Math.Abs(fo) > 0.9; st.Add(new GradientStop(turn ? d : c, 0)); st.Add(new GradientStop(turn ? c : d, 1)); } }
                double an = f.Dbl("angle", 0) * Math.PI / 180, dx = -Math.Sin(an), dy = -Math.Cos(an), half = (Math.Abs(dx) * box.Width + Math.Abs(dy) * box.Height) / 2, mx = box.X + box.Width / 2, my = box.Y + box.Height / 2; GradientBrush b;
                if (kind == "gradientRadial") b = new RadialGradientBrush(st) { GradientOrigin = new Point(0.5, 0.5) }; else b = new LinearGradientBrush(st, new Point(mx - dx * half, my - dy * half), new Point(mx + dx * half, my + dy * half)) { MappingMode = BrushMappingMode.Absolute }; b.Freeze(); return b;
            }
            if ((kind == "tile" || kind == "frame" || kind == "pattern") && f.A("r:id") != null)
            {
                Rel r = pkg.Rel(part, f.A("r:id")); Picture p = r == null || r.External ? null : shapes.Load(r.Target); ImageSource img = p == null ? null : p.Get();
                if (img != null) { var b = new ImageBrush(img) { ViewportUnits = BrushMappingMode.Absolute, Viewport = kind == "frame" ? box : new Rect(box.X, box.Y, p.Width, p.Height), TileMode = kind == "frame" ? TileMode.None : TileMode.Tile, Stretch = Stretch.Fill, Opacity = Math.Max(0, Math.Min(1, op)) }; b.Freeze(); return b; }
            }
            return Paints.Solid(c);
        }

        LineSpec VmlLine(El k, out Pen pen)
        {
            El type; vmlTypes.TryGetValue(k.A("type", ""), out type); El f = k.K("v:stroke") ?? (type == null ? null : type.K("v:stroke")); string on = Of(k, type, "stroked"); pen = null; if (on == "f" || on == "false" || f != null && f.Has("on") && !f.Bool("on", true)) return null;
            Color c = VmlColor((f == null ? null : f.A("color")) ?? Of(k, type, "strokecolor"), Colors.Black); double w = Px((f == null ? null : f.A("weight")) ?? Of(k, type, "strokeweight"), 1, 1), op = Share(f == null ? null : f.A("opacity"), 1); c = Color.FromArgb((byte)Math.Round(255 * Math.Max(0, Math.Min(1, op))), c.R, c.G, c.B);
            var l = new LineSpec { W = w, Join = f == null ? "miter" : f.A("joinstyle", "miter"), Cap = f != null && f.A("endcap") == "round" ? "rnd" : "flat" }; double[] d = null;
            if (f != null)
            {
                switch (f.A("dashstyle", "solid").ToLowerInvariant()) { case "solid": break; case "1 1": case "shortdot": d = new double[] { 1, 1 }; break; case "dot": d = new double[] { 1, 3 }; break; case "dash": d = new double[] { 4, 3 }; break; case "shortdash": d = new double[] { 3, 1 }; break; case "longdash": d = new double[] { 8, 3 }; break; case "dashdot": d = new double[] { 4, 3, 1, 3 }; break; case "shortdashdot": d = new double[] { 3, 1, 1, 1 }; break; case "longdashdot": d = new double[] { 8, 3, 1, 3 }; break; case "longdashdotdot": d = new double[] { 8, 3, 1, 3, 1, 3 }; break; case "shortdashdotdot": d = new double[] { 3, 1, 1, 1, 1, 1 }; break; }
                l.Head = VmlArrow(f, "startarrow"); l.Tail = VmlArrow(f, "endarrow"); if (f.A("linestyle", "single") != "single") l.Compound = "dbl";
            }
            var p = new Pen(Paints.Solid(c), Math.Max(0.35, w)) { LineJoin = l.Join == "round" ? PenLineJoin.Round : l.Join == "bevel" ? PenLineJoin.Bevel : PenLineJoin.Miter, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat, DashCap = PenLineCap.Flat }; if (d != null) p.DashStyle = new DashStyle(d, 0); p.Freeze(); pen = p; return l;
        }

        static El VmlArrow(El f, string name)
        {
            string v = f.A(name, "none"); if (v == "none") return null; var e = new El("a:headEnd"); string w = f.A(name + "width", "medium"), l = f.A(name + "length", "medium");
            e.SetAttributes(new[] { "type", v == "block" ? "triangle" : v == "classic" ? "stealth" : v == "open" ? "arrow" : v, "w", w == "narrow" ? "sm" : w == "wide" ? "lg" : "med", "len", l == "short" ? "sm" : l == "long" ? "lg" : "med" }); return e;
        }

        Node VmlShape(El k, Story s, ref Placement p)
        {
            var r = new Group(); El type; vmlTypes.TryGetValue(k.A("type", ""), out type); Rect box = p.Box;
            if (k.Name == "v:group")
            {
                Point co = Pair(k.A("coordorigin", "0,0")), cs = Pair(k.A("coordsize", "1000,1000")); GroupFrame f = GroupFrame.Within(p, co.X, co.Y, cs.X, cs.Y);
                foreach (El q in k.Kids)
                {
                    if (!IsVml(q.Name)) continue; Dictionary<string, string> c = Css(q.A("style")); if (Get(c, "visibility", "") == "hidden") continue; Placement z; bool line = q.Name == "v:line"; string flip = Get(c, "flip", "");
                    if (line) { Point a = Pair(q.A("from", "0,0")), b = Pair(q.A("to", "0,0")); z = new Placement(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) { FlipV = b.X < a.X != b.Y < a.Y }; }
                    else z = new Placement(Px(Get(c, "left", "0"), 1, 0), Px(Get(c, "top", "0"), 1, 0), Px(Get(c, "width", "0"), 1, 0), Px(Get(c, "height", "0"), 1, 0)) { Rot = Angle(Get(c, "rotation", "0")), FlipH = flip.IndexOf('x') >= 0, FlipV = flip.IndexOf('y') >= 0 };
                    Placement at = f.Place(z); r.Add(VmlShape(q, s, ref at));
                }
                return r;
            }
            El img = k.K("v:imagedata"), text = k.K("v:textpath"), tb = k.K("v:textbox"), content = tb == null ? null : tb.K("w:txbxContent"); Pen pen; LineSpec spec = VmlLine(k, out pen); Mat m = p.Shape; var g = new Group { M = m };
            if (img != null)
            {
                Rel rel = pkg.Rel(s.Part, img.A("r:id") ?? img.A("o:relid")); Picture pic = rel == null || rel.External ? null : shapes.Load(rel.Target); if (pic == null) return new MissingNode(box);
                double l = Share(img.A("cropleft"), 0), t = Share(img.A("croptop"), 0), rr = Share(img.A("cropright"), 0), b = Share(img.A("cropbottom"), 0), w = Math.Max(0.001, 1 - l - rr), h = Math.Max(0.001, 1 - t - b); El fx = null;
                if (img.Has("gain") || img.Has("blacklevel") || img.Bool("grayscale", false)) { fx = new El("a:blip"); if (img.Bool("grayscale", false)) fx.Add(new El("a:grayscl")); double gain = Share(img.A("gain"), 1), black = Share(img.A("blacklevel"), 0); var lum = new El("a:lum"); lum.SetAttributes(new[] { "bright", (black * 2 * 100000).ToString("0", CultureInfo.InvariantCulture), "contrast", ((gain <= 1 ? gain - 1 : 1 - 1 / gain) * 100000).ToString("0", CultureInfo.InvariantCulture) }); fx.Add(lum); }
                var q = new Group(); if (l != 0 || t != 0 || rr != 0 || b != 0) q.Clip = ShapePainter.Box(box); q.Add(new PictureNode(pic, fx, colors, new Rect(-l / w * p.W, -t / h * p.H, p.W / w, p.H / h))); g.Add(q);
                if (k.A("stroked") == "t" && pen != null) g.Add(new ShapeNode(ShapePainter.Box(box), null, pen)); r.Add(g); return r;
            }
            Brush fill = k.Name == "v:line" ? null : VmlFill(k, s.Part, box, false);
            if (text != null && text.Bool("on", true) && !string.IsNullOrEmpty(text.A("string")))
            {
                // Watermarks and old word art: the text is stretched to the frame.
                Dictionary<string, string> c = Css(text.A("style")); string fam = Get(c, "font-family", "Arial").Trim('"', '\''); TextFace face = TextFace.Get(fam, Get(c, "font-weight", "") == "bold", Get(c, "font-style", "") == "italic"); var path = new PathData(); string str = text.A("string").Replace("\r", ""); string[] lines = str.Split('\n'); double y = 0, widest = 0;
                foreach (string ln in lines) { double x = 0; foreach (char ch in ln) { int gid = face.Glyph(ch); path.Append(face.Font.Outline(gid), face.Font.GlyphMatrix(gid).Mul(new Mat(1, 0, 0, -1, x, y))); x += face.Advance(gid); } widest = Math.Max(widest, x); y += 1.2; }
                double top = -0.76, bottom = (lines.Length - 1) * 1.2 + 0.24; if (widest > 0) { Geometry geo = TextFace.PathGeometryOf(path, new Mat(p.W / widest, 0, 0, p.H / (bottom - top), 0, -top * p.H / (bottom - top)), true); g.HasText = false; g.Add(new ShapeNode(geo, fill, k.Has("stroked") && pen != null || type == null ? pen : null)); }
                r.Add(g); return r;
            }
            ShapeOutline o = VmlOutline(k, type, p); El shadow = k.K("v:shadow"); if (shadow != null && shadow.Bool("on", false) && (fill != null || pen != null)) { Point off = Pair(shadow.A("offset", "2pt,2pt")); var sh = new Group(off.X, off.Y) { Opacity = Share(shadow.A("opacity"), 1) }; Color sc = VmlColor(shadow.A("color"), Color.FromRgb(128, 128, 128)); shapes.Add(sh, o, fill == null ? null : Paints.Solid(sc), fill == null ? Paints.Line(Paints.Solid(sc), pen.Thickness) : null, null); g.Add(sh); }
            shapes.Add(g, o, fill, pen, spec); if (g.Kids.Count > 0) r.Add(g);
            if (content != null)
            {
                Dictionary<string, string> c = Css(tb.A("style")), own = Css(k.A("style")); var f = new BoxFormat(); string inset = tb.A("inset"); if (inset != null) { string[] q = inset.Split(','); if (q.Length > 0 && q[0].Trim().Length > 0) f.L = Px(q[0].Trim(), 1, f.L); if (q.Length > 1 && q[1].Trim().Length > 0) f.T = Px(q[1].Trim(), 1, f.T); if (q.Length > 2 && q[2].Trim().Length > 0) f.R = Px(q[2].Trim(), 1, f.R); if (q.Length > 3 && q[3].Trim().Length > 0) f.B = Px(q[3].Trim(), 1, f.B); }
                string an = Get(own, "v-text-anchor", "top"); f.Anchor = an.StartsWith("middle", StringComparison.Ordinal) ? "ctr" : an.StartsWith("bottom", StringComparison.Ordinal) ? "b" : "t"; if (Get(c, "layout-flow", "") == "vertical") f.Vert = Get(c, "mso-layout-flow-alt", "") == "bottom-to-top" ? "vert270" : "vert";
                var flat = fill as SolidColorBrush; BoxText t = LayoutBox(content.Kids, s, f, p.TextArea(o.Text), null, flat == null ? (Color?)null : flat.Color, s.Host); if (Get(c, "mso-fit-shape-to-text", "") == "t" && t.Needed > p.H + 0.5 && Math.Abs(p.Rot % 180) < 0.01) { p.H = t.Needed; r.Kids.Clear(); g = new Group { M = p.Shape }; o = VmlOutline(k, type, p); shapes.Add(g, o, fill, pen, spec); if (g.Kids.Count > 0) r.Add(g); }
                var q2 = new Group { M = p.Text }; q2.Add(t.Draw(p.TextArea(o.Text))); r.Add(q2);
            }
            return r;
        }

        static ShapeOutline VmlOutline(El k, El type, Placement p)
        {
            var o = new ShapeOutline { Text = p.Box }; var sp = new ShapePath(); double w = p.W, h = p.H;
            switch (k.Name)
            {
                case "v:oval": sp.P.Ellipse(w / 2, h / 2, w / 2, h / 2); o.Paths.Add(sp); double q = (1 - Math.Sqrt(0.5)) / 2; o.Text = new Rect(w * q, h * q, w * (1 - 2 * q), h * (1 - 2 * q)); return o;
                case "v:line": sp.P.MoveTo(0, 0); sp.P.LineTo(w, h); sp.Fill = "none"; o.Paths.Add(sp); return o;
                case "v:roundrect":
                    {
                        var av = new El("a:avLst"); var gd = new El("a:gd"); gd.SetAttributes(new[] { "name", "adj", "fmla", "val " + (Share(k.A("arcsize"), 0.2) * 100000).ToString("0", CultureInfo.InvariantCulture) }); av.Add(gd); var e = new El("a:prstGeom"); e.SetAttributes(new[] { "prst", "roundRect" }); e.Add(av); return ShapeGeometry.Make(e, w, h);
                    }
                case "v:polyline":
                    {
                        string[] v = k.A("points", "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries); double x0 = double.MaxValue, y0 = double.MaxValue; var pts = new List<Point>(); for (int i = 0; i + 1 < v.Length; i += 2) { var a = new Point(Px(v[i], 1, 0), Px(v[i + 1], 1, 0)); pts.Add(a); x0 = Math.Min(x0, a.X); y0 = Math.Min(y0, a.Y); }
                        double x1 = 1e-9, y1 = 1e-9; foreach (Point a in pts) { x1 = Math.Max(x1, a.X - x0); y1 = Math.Max(y1, a.Y - y0); } for (int i = 0; i < pts.Count; i++) { double x = (pts[i].X - x0) * (w > 0 ? w / x1 : 1), y = (pts[i].Y - y0) * (h > 0 ? h / y1 : 1); if (i == 0) sp.P.MoveTo(x, y); else sp.P.LineTo(x, y); } if (pts.Count > 2 && pts[0] == pts[pts.Count - 1]) sp.P.ClosePath(); o.Paths.Add(sp); return o;
                    }
            }
            string path = Of(k, type, "path"); if (k.Name == "v:rect" || string.IsNullOrEmpty(path)) { string t = k.A("type", ""); if (k.Name != "v:rect" && (t.EndsWith("t32", StringComparison.Ordinal) || t.EndsWith("t20", StringComparison.Ordinal))) { sp.P.MoveTo(0, 0); sp.P.LineTo(w, h); sp.Fill = "none"; } else sp.P.Rect(0, 0, w, h); o.Paths.Add(sp); return o; }
            VmlPath.Read(path, k, type, w, h, o); return o;
        }
    }
}
