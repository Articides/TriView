using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TriView.Pdf
{
    /// <summary>A PDF opened for viewing: pages, resources, navigation and rendering.</summary>
    sealed class PdfDocument : Document
    {
        sealed class Page
        {
            public PdfDict Dict, Resources; public double X0, Y0, X1, Y1, Unit = 1; public int Rotate;
            public double W { get { return (Rotate % 180 == 0 ? X1 - X0 : Y1 - Y0) * Unit * 96 / 72; } }
            public double H { get { return (Rotate % 180 == 0 ? Y1 - Y0 : X1 - X0) * Unit * 96 / 72; } }

            /// <summary>User space to page space (DIP, origin top left, y down).</summary>
            public Mat ToView()
            {
                double k = Unit * 96 / 72;
                switch (Rotate)
                {
                    case 90: return new Mat(0, k, k, 0, -Y0 * k, -X0 * k);
                    case 180: return new Mat(-k, 0, 0, k, X1 * k, -Y0 * k);
                    case 270: return new Mat(0, -k, -k, 0, Y1 * k, X1 * k);
                    default: return new Mat(k, 0, 0, -k, -X0 * k, Y1 * k);
                }
            }
        }

        public readonly PdfFile File;
        readonly PdfDict root; readonly List<Page> pages = new List<Page>();
        readonly Dictionary<int, int> pageOfObject = new Dictionary<int, int>();
        readonly object gate = new object();

        public PdfDocument(byte[] data, string password)
        {
            Kind = "PDF";
            File = new PdfFile(data, password);
            root = File.Trailer.Dict("Root");
            if (root == null) root = new PdfDict(File);
            var seen = new HashSet<object>();
            PdfDict tree = root.Dict("Pages");
            if (tree != null) Collect(tree, null, null, null, 0, 0, seen);
            if (pages.Count == 0)
            {
                // The page tree is unusable, so collect every page object in the file.
                foreach (int i in File.ObjectNumbers())
                {
                    var d = File.GetObject(i) as PdfDict;
                    if (d != null && d.Name("Type") == "Page") Collect(d, null, null, null, 0, 0, seen);
                }
                if (pages.Count > 0) Notes.Add("Parts of the file are missing. These are the pages that could be recovered.");
            }
            if (pages.Count == 0) throw new DocumentException("This PDF does not contain any pages, or it is too damaged to read them.");
            ReadLayers();
            PdfDict info = File.Trailer.Dict("Info");
            string t = info == null ? null : info.Str("Title");
            Title = string.IsNullOrWhiteSpace(t) ? "" : t.Trim();
            if (File.Repaired && Notes.Count == 0) Notes.Add("The file is damaged and was repaired for viewing.");
            GetPageLabel(0);
        }

        // ------------------------------------------------------------------ pages

        void Collect(PdfDict n, PdfDict res, PdfArray media, PdfArray crop, int rotate, int depth, HashSet<object> seen)
        {
            if (n == null || depth > 60 || !seen.Add(n) || pages.Count > 200000) return;
            res = n.Dict("Resources") ?? res;
            PdfArray mb = n.Arr("MediaBox") ?? media, cb = n.Arr("CropBox") ?? crop;
            object ro = n["Rotate"];
            if (ro is double) rotate = (int)(double)ro;
            PdfArray kids = n.Arr("Kids");
            if (kids != null && n.Name("Type") != "Page")
            {
                for (int i = 0; i < kids.Count; i++)
                {
                    PdfDict k = kids.Dict(i);
                    if (k == null) continue;
                    var r = kids.Raw(i) as PdfRef;
                    if (r != null && k.Num == 0) k.Num = r.Num;
                    Collect(k, res, mb, cb, rotate, depth + 1, seen);
                }
                return;
            }
            var p = new Page { Dict = n, Resources = res ?? new PdfDict(File), Rotate = ((rotate % 360) + 360) % 360 / 90 * 90, Unit = Math.Max(0.01, Math.Min(1000, n.Num_("UserUnit", 1))) };
            double[] m = Box(mb) ?? new double[] { 0, 0, 612, 792 }, c = Box(cb);
            if (c != null)
            {
                double x0 = Math.Max(m[0], c[0]), y0 = Math.Max(m[1], c[1]), x1 = Math.Min(m[2], c[2]), y1 = Math.Min(m[3], c[3]);
                if (x1 - x0 > 1 && y1 - y0 > 1) m = new[] { x0, y0, x1, y1 };
            }
            p.X0 = m[0]; p.Y0 = m[1]; p.X1 = m[2]; p.Y1 = m[3];
            if (n.Num != 0) pageOfObject[n.Num] = pages.Count;
            pages.Add(p);
        }

        static double[] Box(PdfArray a)
        {
            if (a == null || a.Count < 4) return null;
            double x0 = Math.Min(a.Num(0, 0), a.Num(2, 0)), x1 = Math.Max(a.Num(0, 0), a.Num(2, 0)), y0 = Math.Min(a.Num(1, 0), a.Num(3, 0)), y1 = Math.Max(a.Num(1, 0), a.Num(3, 0));
            return x1 - x0 < 0.5 || y1 - y0 < 0.5 || x1 - x0 > 1e6 || y1 - y0 > 1e6 ? null : new[] { x0, y0, x1, y1 };
        }

        public override int PageCount { get { return pages.Count; } }
        public override PageSize GetPageSize(int i) { return new PageSize(pages[i].W, pages[i].H); }

        byte[] PageContent(Page p)
        {
            object c = p.Dict["Contents"];
            var s = c as PdfStream;
            if (s != null) return Content(s);
            var a = c as PdfArray;
            if (a == null) return new byte[0];
            var ms = new MemoryStream();
            for (int i = 0; i < a.Count; i++)
            {
                var part = a[i] as PdfStream;
                if (part == null) continue;
                byte[] b = Content(part);
                ms.Write(b, 0, b.Length); ms.WriteByte(10);
            }
            return ms.ToArray();
        }

        // ------------------------------------------------------------------ shared resources

        readonly Dictionary<object, PdfFont> fonts = new Dictionary<object, PdfFont>();
        PdfFont defaultFont;

        public PdfFont Font(PdfDict d)
        {
            if (d == null)
            {
                if (defaultFont == null) { var h = new PdfDict(File); h.Set("Subtype", PdfName.Get("Type1")); h.Set("BaseFont", PdfName.Get("Helvetica")); defaultFont = PdfFont.Load(h); }
                return defaultFont;
            }
            PdfFont f;
            if (!fonts.TryGetValue(d, out f)) fonts[d] = f = PdfFont.Load(d);
            return f;
        }

        readonly Dictionary<PdfDict, Dictionary<string, ColorSpace>> spaces = new Dictionary<PdfDict, Dictionary<string, ColorSpace>>();

        public ColorSpace Space(string name, PdfDict res)
        {
            PdfDict key = res ?? root;
            Dictionary<string, ColorSpace> d; ColorSpace c;
            if (!spaces.TryGetValue(key, out d)) spaces[key] = d = new Dictionary<string, ColorSpace>();
            if (!d.TryGetValue(name, out c)) d[name] = c = ColorSpace.Load(PdfName.Get(name), res);
            return c;
        }

        // Decoded images and streams are kept for a while: zooming and scrolling need them again.
        sealed class Cached { public object Value; public long Bytes, Used; }
        readonly Dictionary<PdfStream, Cached> cache = new Dictionary<PdfStream, Cached>(); long cacheBytes, clock;
        const long CacheLimit = 160L << 20;

        void Remember(PdfStream key, object v, long bytes)
        {
            if (bytes > CacheLimit / 2) return;
            cache[key] = new Cached { Value = v, Bytes = bytes, Used = ++clock }; cacheBytes += bytes;
            while (cacheBytes > CacheLimit)
            {
                PdfStream old = null; long min = long.MaxValue;
                foreach (var kv in cache) if (kv.Value.Used < min) { min = kv.Value.Used; old = kv.Key; }
                if (old == null || old == key) break;
                cacheBytes -= cache[old].Bytes; cache.Remove(old);
            }
        }

        public PdfImage Image(PdfStream s, PdfDict res)
        {
            Cached c;
            if (cache.TryGetValue(s, out c)) { c.Used = ++clock; return c.Value as PdfImage; }
            PdfImage im = null;
            try { im = PdfImage.Load(s, res); }
            catch (FormatException) { }
            catch (IndexOutOfRangeException) { }
            catch (OverflowException) { }
            catch (ArgumentException) { }
            Remember(s, im, im == null ? 1 : im.Bytes);
            return im;
        }

        public byte[] Content(PdfStream s)
        {
            Cached c;
            if (cache.TryGetValue(s, out c)) { c.Used = ++clock; return (byte[])c.Value; }
            byte[] b = s.Decode();
            Remember(s, b, b.Length);
            return b;
        }

        readonly Dictionary<PdfDict, bool> blends = new Dictionary<PdfDict, bool>();

        /// <summary>True when anything reachable from the resources uses a blend mode other than Normal.</summary>
        public bool UsesBlendModes(PdfDict res)
        {
            if (res == null) return false;
            bool r;
            if (blends.TryGetValue(res, out r)) return r;
            blends[res] = false;
            PdfDict gs = res.Dict("ExtGState"), xo = res.Dict("XObject"), pt = res.Dict("Pattern");
            if (gs != null)
                foreach (string k in gs.Keys)
                {
                    PdfDict d = gs.Dict(k); object bm = d == null ? null : d["BM"];
                    var a = bm as PdfArray; string n = a != null ? a.Name(0) : bm is PdfName ? ((PdfName)bm).V : null;
                    if (n != null && n != "Normal" && n != "Compatible") r = true;
                }
            if (!r && xo != null) foreach (string k in xo.Keys) { PdfDict d = xo.Dict(k); if (d != null && d.Name("Subtype") == "Form" && UsesBlendModes(d.Dict("Resources"))) { r = true; break; } }
            if (!r && pt != null) foreach (string k in pt.Keys) { PdfDict d = pt.Dict(k); if (d != null && UsesBlendModes(d.Dict("Resources"))) { r = true; break; } }
            return blends[res] = r;
        }

        // ------------------------------------------------------------------ optional content (layers)

        // Layers that are switched off, on the screen and on paper; and whether a page is being drawn for paper.
        readonly HashSet<PdfDict> offOnScreen = new HashSet<PdfDict>(), offOnPaper = new HashSet<PdfDict>(); bool paper;

        void ReadLayers()
        {
            HashSet<PdfDict> layersOff = offOnScreen;
            PdfDict oc = root.Dict("OCProperties");
            if (oc == null) return;
            PdfDict d = oc.Dict("D"); PdfArray all = oc.Arr("OCGs");
            if (d == null) return;
            if (d.Name("BaseState") == "OFF" && all != null) for (int i = 0; i < all.Count; i++) if (all.Dict(i) != null) layersOff.Add(all.Dict(i));
            PdfArray on = d.Arr("ON"), off = d.Arr("OFF"), au = d.Arr("AS");
            if (on != null) for (int i = 0; i < on.Count; i++) if (on.Dict(i) != null) layersOff.Remove(on.Dict(i));
            if (off != null) for (int i = 0; i < off.Count; i++) if (off.Dict(i) != null) layersOff.Add(off.Dict(i));
            Automatic(au, "View", offOnScreen); offOnPaper.UnionWith(offOnScreen); Automatic(au, "Print", offOnPaper);
        }

        /// <summary>Switches the layers that have a setting of their own for looking at the document or for printing it.</summary>
        static void Automatic(PdfArray rules, string what, HashSet<PdfDict> off)
        {
            if (rules == null) return;
            for (int i = 0; i < rules.Count; i++)
            {
                PdfDict u = rules.Dict(i);
                if (u == null || u.Name("Event") != what || u.Arr("OCGs") == null) continue;
                for (int k = 0; k < u.Arr("OCGs").Count; k++)
                {
                    PdfDict g = u.Arr("OCGs").Dict(k), us = g == null ? null : g.Dict("Usage"), v = us == null ? null : us.Dict(what);
                    if (v == null) continue;
                    if (v.Name(what + "State") == "OFF") off.Add(g); else if (v.Name(what + "State") == "ON") off.Remove(g);
                }
            }
        }

        public bool IsVisible(object oc)
        {
            var d = oc as PdfDict; HashSet<PdfDict> layersOff = paper ? offOnPaper : offOnScreen;
            if (d == null) return true;
            if (d.Name("Type") != "OCMD") return !layersOff.Contains(d);
            if (d.Arr("VE") != null) return Expression(d.Arr("VE"), 0);
            object g = d["OCGs"]; var one = g as PdfDict; var a = g as PdfArray;
            if (one != null) { bool v = !layersOff.Contains(one); string p1 = d.Name("P"); return p1 == "AllOff" || p1 == "AnyOff" ? !v : v; }
            if (a == null || a.Count == 0) return true;
            int on = 0, off = 0;
            for (int i = 0; i < a.Count; i++) if (a.Dict(i) != null) { if (layersOff.Contains(a.Dict(i))) off++; else on++; }
            switch (d.Name("P")) { case "AllOn": return off == 0; case "AnyOff": return off > 0; case "AllOff": return on == 0; default: return on > 0 || off == 0; }
        }

        bool Expression(PdfArray a, int depth)
        {
            if (depth > 20) return true;
            string op = a.Name(0); bool r = op == "And";
            for (int i = 1; i < a.Count; i++)
            {
                object o = a[i]; bool v = o is PdfArray ? Expression((PdfArray)o, depth + 1) : IsVisible(o);
                if (op == "Not") return !v;
                if (op == "And") r &= v; else r |= v;
            }
            return r;
        }

        // ------------------------------------------------------------------ rendering

        /// <summary>
        /// Draws a page or a part of it on white. The matrix maps page space (DIP) to pixels of the result,
        /// whose top left corner is (x0, y0). Some layers and annotations are only meant for the screen or for paper.
        /// The picture may use the memory of an earlier one that is no longer needed.
        /// </summary>
        public Surface Render(int index, Mat view, int x0, int y0, int w, int h, Func<bool> cancelled, bool forPaper = false, uint[] spare = null)
        {
            lock (gate) { paper = forPaper; try { return Draw(index, view, x0, y0, w, h, cancelled, spare); } finally { paper = false; } }
        }

        /// <summary>How often content nested in other content was drawn for the current page; see PdfRenderer.TooMuch.</summary>
        internal int NestedRuns, DeepRuns;

        Surface Draw(int index, Mat view, int x0, int y0, int w, int h, Func<bool> cancelled, uint[] spare)
        {
            Page p = pages[index]; NestedRuns = DeepRuns = 0;
            var s = new Surface(x0, y0, w, h, spare);
            bool blend = UsesBlendModes(p.Resources);
            s.Clear(blend ? 0u : 0xFFFFFFFF);
            Mat ctm = p.ToView().Mul(view); var clip = new Clip(x0, y0, x0 + w, y0 + h);
            new PdfRenderer(this, s, null, cancelled).RunPage(PageContent(p), p.Resources, ctm, clip);
            if (blend) Flatten(s);
            Annotations(p, s, null, ctm, clip, cancelled);
            return s;
        }

        static void Flatten(Surface s)
        {
            uint[] d = s.P;
            for (int i = 0; i < d.Length; i++)
            {
                uint c = d[i], a = c >> 24;
                if (a == 255) continue;
                uint k = 255 - a;
                d[i] = 0xFF000000 | (Math.Min(255, ((c >> 16) & 255) + k) << 16) | (Math.Min(255, ((c >> 8) & 255) + k) << 8) | Math.Min(255, (c & 255) + k);
            }
        }

        void Annotations(Page p, Surface s, TextCollector text, Mat ctm, Clip clip, Func<bool> cancelled)
        {
            PdfArray a = p.Dict.Arr("Annots");
            if (a == null) return;
            for (int i = 0; i < a.Count; i++)
            {
                PdfDict d = a.Dict(i);
                if (d == null) continue;
                try { Annotation(d, s, text, ctm, clip, cancelled); }
                catch (IndexOutOfRangeException) { }
                catch (FormatException) { }
                catch (ArgumentException) { }
                catch (NullReferenceException) { }
            }
        }

        void Annotation(PdfDict d, Surface s, TextCollector text, Mat ctm, Clip clip, Func<bool> cancelled)
        {
            int flags = d.Int("F", 0); string type = d.Name("Subtype");
            if ((flags & 2) != 0 || (paper ? (flags & 4) == 0 : (flags & 32) != 0) || type == "Popup" || type == "Link" && d.Dict("AP") == null || !IsVisible(d["OC"])) return;
            double[] r = Box(d.Arr("Rect"));
            PdfDict ap = d.Dict("AP"); object n = ap == null ? null : ap["N"]; var form = n as PdfStream;
            if (form == null && n is PdfDict)
            {
                var states = (PdfDict)n; string st = d.Name("AS");
                if (st == null) { PdfDict parent = d.Dict("Parent"); st = d.Name("V") ?? (parent == null ? null : parent.Name("V")) ?? "Off"; }
                form = states[st] as PdfStream;
            }
            if (r == null) return;
            if (form == null) { FormField.DrawMissing(this, d, r, s, text, ctm, clip, cancelled); return; }
            double[] bb = Box(form.Dict.Arr("BBox"));
            if (bb == null) return;
            // Fit the transformed appearance box into the annotation rectangle (12.5.5, algorithm 8.1).
            double x0, y0, x1, y1;
            PdfArray.Matrix(form.Dict.Arr("Matrix")).Bounds(bb[0], bb[1], bb[2], bb[3], out x0, out y0, out x1, out y1);
            if (x1 - x0 <= 0 || y1 - y0 <= 0) return;
            double sx = (r[2] - r[0]) / (x1 - x0), sy = (r[3] - r[1]) / (y1 - y0);
            Mat fit = new Mat(sx, 0, 0, sy, r[0] - x0 * sx, r[1] - y0 * sy);
            var rd = new PdfRenderer(this, s, text, cancelled);
            rd.RunForm(form, fit.Mul(ctm), clip, type == "Highlight" ? Blend.Multiply : Blend.Normal);
        }

        // ------------------------------------------------------------------ text, links, navigation

        readonly Dictionary<int, TextPage> texts = new Dictionary<int, TextPage>();

        public override TextPage GetText(int index)
        {
            lock (gate)
            {
                TextPage t;
                if (texts.TryGetValue(index, out t)) return t;
                Page p = pages[index]; var c = new TextCollector(); NestedRuns = DeepRuns = 0;
                Mat m = p.ToView(); var clip = new Clip(-100000000, -100000000, 100000000, 100000000);
                try
                {
                    new PdfRenderer(this, null, c, null).RunPage(PageContent(p), p.Resources, m, clip);
                    Annotations(p, null, c, m, clip, null);
                }
                catch (InvalidOperationException) { }
                return texts[index] = c.Finish();
            }
        }

        public override List<LinkArea> GetLinks(int index)
        {
            var l = new List<LinkArea>();
            lock (gate)
            {
                Page p = pages[index]; PdfArray a = p.Dict.Arr("Annots"); Mat m = p.ToView();
                if (a == null) return l;
                for (int i = 0; i < a.Count; i++)
                {
                    PdfDict d = a.Dict(i);
                    if (d == null || d.Name("Subtype") != "Link") continue;
                    double[] r = Box(d.Arr("Rect")); LinkTarget t = Target(d);
                    if (r == null || t == null) continue;
                    double x0, y0, x1, y1; m.Bounds(r[0], r[1], r[2], r[3], out x0, out y0, out x1, out y1);
                    l.Add(new LinkArea { X = x0, Y = y0, W = x1 - x0, H = y1 - y0, Target = t, Tip = t.Uri ?? "Page " + GetPageLabel(t.Page) });
                }
            }
            return l;
        }

        /// <summary>Target of a link annotation or an outline entry.</summary>
        LinkTarget Target(PdfDict d)
        {
            object dest = d["Dest"];
            if (dest == null)
            {
                PdfDict a = d.Dict("A");
                if (a == null) return null;
                switch (a.Name("S"))
                {
                    case "GoTo": dest = a["D"]; break;
                    case "URI": { string u = a.Str("URI"); return string.IsNullOrWhiteSpace(u) ? null : new LinkTarget { Uri = Address(u.Trim()) }; }
                    case "Named":
                        {
                            string n = a.Name("N");
                            return n == "FirstPage" ? new LinkTarget { Page = 0 } : n == "LastPage" ? new LinkTarget { Page = pages.Count - 1 } : null;
                        }
                    default: return null;
                }
            }
            return Destination(dest, 0);
        }

        static string Address(string u) { return u.IndexOf(':') < 0 && u.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "http://" + u : u; }

        LinkTarget Destination(object o, int depth)
        {
            if (o == null || depth > 4) return null;
            string key = o is PdfString ? ((PdfString)o).Key : o is PdfName ? ((PdfName)o).V : null;
            if (key != null)
            {
                object r = null; PdfDict old = root.Dict("Dests");
                if (old != null) r = old[key];
                if (r == null) { PdfDict names = root.Dict("Names"); r = names == null ? null : FindName(names.Dict("Dests"), key, 0); }
                return Destination(r, depth + 1);
            }
            var d = o as PdfDict;
            if (d != null) return Destination(d["D"], depth + 1);
            var a = o as PdfArray;
            if (a == null || a.Count == 0) return null;
            int page = -1; var pr = a.Raw(0) as PdfRef; object first = a[0];
            if (pr != null) { if (!pageOfObject.TryGetValue(pr.Num, out page)) page = -1; }
            else if (first is double) page = (int)(double)first;
            if (page < 0 || page >= pages.Count) return null;
            var t = new LinkTarget { Page = page };
            Page pg = pages[page]; Mat m = pg.ToView(); string fit = a.Name(1);
            double x = double.NaN, y = double.NaN;
            if (fit == "XYZ") { if (a[2] is double) x = a.Num(2, 0); if (a[3] is double) y = a.Num(3, 0); }
            else if (fit == "FitH" || fit == "FitBH") { if (a[2] is double) y = a.Num(2, 0); }
            else if (fit == "FitV" || fit == "FitBV") { if (a[2] is double) x = a.Num(2, 0); }
            else if (fit == "FitR") { x = a.Num(2, 0); y = a.Num(5, 0); }
            if (!double.IsNaN(x) || !double.IsNaN(y))
            {
                double ux = double.IsNaN(x) ? pg.X0 : x, uy = double.IsNaN(y) ? pg.Y1 : y;
                t.X = m.X(ux, uy); t.Y = m.Y(ux, uy);
                if (pg.Rotate == 0) { if (double.IsNaN(x)) t.X = double.NaN; if (double.IsNaN(y)) t.Y = double.NaN; }
            }
            return t;
        }

        object FindName(PdfDict node, string key, int depth)
        {
            if (node == null || depth > 40) return null;
            PdfArray names = node.Arr("Names"), kids = node.Arr("Kids");
            if (names != null) for (int i = 0; i + 1 < names.Count; i += 2) { var s = names[i] as PdfString; if (s != null && s.Key == key) return names[i + 1]; }
            if (kids != null)
                for (int i = 0; i < kids.Count; i++)
                {
                    PdfDict k = kids.Dict(i);
                    if (k == null) continue;
                    PdfArray lim = k.Arr("Limits");
                    if (lim != null && lim[0] is PdfString && lim[1] is PdfString && (string.CompareOrdinal(key, ((PdfString)lim[0]).Key) < 0 || string.CompareOrdinal(key, ((PdfString)lim[1]).Key) > 0)) continue;
                    object r = FindName(k, key, depth + 1);
                    if (r != null) return r;
                }
            return null;
        }

        List<OutlineItem> outline;

        public override List<OutlineItem> Outline
        {
            get
            {
                lock (gate)
                {
                    if (outline != null) return outline;
                    outline = new List<OutlineItem>();
                    PdfDict o = root.Dict("Outlines");
                    if (o != null) ReadOutline(o.Dict("First"), outline, new HashSet<PdfDict>(), 0);
                    return outline;
                }
            }
        }

        void ReadOutline(PdfDict d, List<OutlineItem> into, HashSet<PdfDict> seen, int depth)
        {
            for (; d != null && depth < 40 && seen.Add(d) && seen.Count < 50000; d = d.Dict("Next"))
            {
                var it = new OutlineItem { Title = Clean(d.Str("Title")), Target = Target(d), Open = d.Int("Count", 0) > 0 };
                into.Add(it);
                ReadOutline(d.Dict("First"), it.Children, seen, depth + 1);
            }
        }

        static string Clean(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(c < 32 ? ' ' : c);
            return sb.ToString().Trim();
        }

        string[] labels;

        public override string GetPageLabel(int page)
        {
            if (labels == null)
            {
                var l = new string[pages.Count];
                for (int i = 0; i < l.Length; i++) l[i] = (i + 1).ToString();
                try
                {
                    var map = new SortedDictionary<int, PdfDict>();
                    ReadNumbers(root.Dict("PageLabels"), map, 0);
                    foreach (var kv in map)
                    {
                        string prefix = kv.Value.Str("P") ?? "", style = kv.Value.Name("S"); int st = kv.Value.Int("St", 1);
                        for (int i = Math.Max(0, kv.Key); i < l.Length; i++) l[i] = prefix + Number(style, st + i - kv.Key);
                    }
                }
                catch (Exception) { }
                labels = l;
            }
            return page >= 0 && page < labels.Length && labels[page].Length > 0 ? labels[page] : (page + 1).ToString();
        }

        static void ReadNumbers(PdfDict n, SortedDictionary<int, PdfDict> map, int depth)
        {
            if (n == null || depth > 20) return;
            PdfArray nums = n.Arr("Nums"), kids = n.Arr("Kids");
            if (nums != null) for (int i = 0; i + 1 < nums.Count; i += 2) if (nums.Dict(i + 1) != null) map[(int)nums.Num(i, 0)] = nums.Dict(i + 1);
            if (kids != null) for (int i = 0; i < kids.Count; i++) ReadNumbers(kids.Dict(i), map, depth + 1);
        }

        static string Number(string style, int n)
        {
            switch (style)
            {
                case "D": return n.ToString();
                case "R": return Numerals.Roman(n);
                case "r": return Numerals.Roman(n).ToLowerInvariant();
                case "A": return Numerals.Letters(n, 'A');
                case "a": return Numerals.Letters(n, 'a');
            }
            return "";
        }
    }

    /// <summary>Displays form fields and annotations that come without a finished appearance.</summary>
    static class FormField
    {
        static object Inherited(PdfDict d, string key)
        {
            for (int i = 0; d != null && i < 20; i++) { object o = d[key]; if (o != null) return o; d = d.Dict("Parent"); }
            return null;
        }

        static string F(double v) { return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture); }

        public static void DrawMissing(PdfDocument doc, PdfDict d, double[] r, Surface s, TextCollector text, Mat ctm, Clip clip, Func<bool> cancelled)
        {
            var sb = new StringBuilder(); var res = new PdfDict(doc.File); double w = r[2] - r[0], h = r[3] - r[1];
            string type = d.Name("Subtype");
            PdfArray c = d.Arr("C"); string col = Color(c, false);
            double bw = 1; PdfDict bs = d.Dict("BS"); PdfArray border = d.Arr("Border");
            if (bs != null) bw = bs.Num_("W", 1); else if (border != null) bw = border.Num(2, 1);
            if (type == "Widget")
            {
                if (!Field(doc, d, w, h, sb, ref res)) return;
            }
            else if (type == "Highlight" || type == "Underline" || type == "StrikeOut" || type == "Squiggly")
            {
                PdfArray q = d.Arr("QuadPoints");
                if (q == null || col == null) return;
                for (int i = 0; i + 7 < q.Count; i += 8)
                {
                    double x0 = q.Num(i, 0) - r[0], y0 = q.Num(i + 1, 0) - r[1], x1 = q.Num(i + 2, 0) - r[0], y1 = q.Num(i + 3, 0) - r[1], x2 = q.Num(i + 4, 0) - r[0], y2 = q.Num(i + 5, 0) - r[1], x3 = q.Num(i + 6, 0) - r[0], y3 = q.Num(i + 7, 0) - r[1];
                    if (type == "Highlight") sb.Append(Color(c, true)).Append(F(x0) + " " + F(y0) + " m " + F(x1) + " " + F(y1) + " l " + F(x3) + " " + F(y3) + " l " + F(x2) + " " + F(y2) + " l f\n");
                    else
                    {
                        double t = type == "StrikeOut" ? 0.45 : 0.08;
                        sb.Append(col).Append("1 w " + F(x2 + (x0 - x2) * t) + " " + F(y2 + (y0 - y2) * t) + " m " + F(x3 + (x1 - x3) * t) + " " + F(y3 + (y1 - y3) * t) + " l S\n");
                    }
                }
            }
            else if (type == "Square" || type == "Circle")
            {
                string fill = Color(d.Arr("IC"), true); double i = bw / 2;
                if (fill != null) sb.Append(fill); if (col != null) sb.Append(col); sb.Append(F(bw) + " w ");
                if (type == "Square") sb.Append(F(i) + " " + F(i) + " " + F(w - bw) + " " + F(h - bw) + " re ");
                else
                {
                    var p = new PathData(); p.Ellipse(w / 2, h / 2, w / 2 - i, h / 2 - i); double[] q = p.Pts;
                    sb.Append(F(q[0]) + " " + F(q[1]) + " m "); for (int k = 2; k + 5 < p.PtCount; k += 6) { for (int j = 0; j < 6; j++) sb.Append(F(q[k + j]) + " "); sb.Append("c "); }
                    sb.Append("h ");
                }
                sb.Append(fill != null ? col != null && bw > 0 ? "B" : "f" : col != null && bw > 0 ? "S" : "n");
            }
            else if (type == "Line" || type == "Ink" || type == "PolyLine" || type == "Polygon")
            {
                if (col == null) return;
                sb.Append(col).Append(F(bw) + " w ");
                PdfArray l = d.Arr("L") ?? d.Arr("Vertices"), ink = d.Arr("InkList");
                for (int k = 0; k < (ink == null ? 1 : ink.Count); k++)
                {
                    PdfArray a = ink == null ? l : ink[k] as PdfArray;
                    if (a == null) continue;
                    for (int i = 0; i + 1 < a.Count; i += 2) sb.Append(F(a.Num(i, 0) - r[0]) + " " + F(a.Num(i + 1, 0) - r[1]) + (i == 0 ? " m " : " l "));
                    sb.Append(type == "Polygon" ? "s\n" : "S\n");
                }
            }
            else return;
            byte[] data = new byte[sb.Length];
            for (int i = 0; i < data.Length; i++) data[i] = (byte)sb[i];
            var rd = new PdfRenderer(doc, s, text, cancelled);
            rd.RunPage(data, res, Mat.Translate(r[0], r[1]).Mul(ctm), clip, type == "Highlight" ? Blend.Multiply : Blend.Normal);
        }

        static string Color(PdfArray c, bool fill)
        {
            if (c == null || c.Count == 0) return null;
            var sb = new StringBuilder();
            for (int i = 0; i < c.Count; i++) sb.Append(F(c.Num(i, 0)) + " ");
            return sb + (c.Count == 1 ? fill ? "g " : "G " : c.Count == 3 ? fill ? "rg " : "RG " : fill ? "k " : "K ");
        }

        /// <summary>Text and choice fields: shows the value in the font named by the default appearance.</summary>
        static bool Field(PdfDocument doc, PdfDict d, double w, double h, StringBuilder sb, ref PdfDict res)
        {
            object ft = Inherited(d, "FT"); string kind = ft is PdfName ? ((PdfName)ft).V : null;
            if (kind != "Tx" && kind != "Ch") return false;
            object v = Inherited(d, "V"); if (v is PdfArray) v = ((PdfArray)v)[0];
            string s = v is PdfString ? ((PdfString)v).Text : null;
            if (string.IsNullOrEmpty(s)) return false;
            PdfDict root = doc.File.Trailer.Dict("Root"), form = root.Dict("AcroForm");
            var da = Inherited(d, "DA") as PdfString; if (da == null && form != null) da = form["DA"] as PdfString;
            string look = da == null ? "/Helv 0 Tf 0 g" : da.Key; res = (form == null ? null : form.Dict("DR")) ?? res;
            int flags = 0; object ff = Inherited(d, "Ff"); if (ff is double) flags = (int)(double)ff;
            bool multi = (flags & 4096) != 0, secret = (flags & 8192) != 0;
            if (secret) s = new string('*', s.Length);
            double size = 0; string[] tok = look.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 2; i < tok.Length; i++) if (tok[i] == "Tf") double.TryParse(tok[i - 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out size);
            if (size <= 0)
            {
                size = multi ? 12 : Math.Max(4, Math.Min(12, h * 0.7));
                look = System.Text.RegularExpressions.Regex.Replace(look, @"(\S+)\s+Tf", F(size) + " Tf");
            }
            string[] lines = multi ? s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n') : new[] { s.Replace('\r', ' ').Replace('\n', ' ') };
            sb.Append("q 1 1 " + F(w - 2) + " " + F(h - 2) + " re W n BT " + look + " " + F(size * 1.15) + " TL 2 " + F(multi ? h - size - 1 : (h - size * 0.72) / 2) + " Td ");
            foreach (string line in lines)
            {
                sb.Append('(');
                foreach (char ch in line)
                {
                    byte[] b = Encoding.GetEncoding(1252).GetBytes(ch.ToString()); char o = (char)b[0];
                    if (o == '(' || o == ')' || o == '\\') sb.Append('\\');
                    sb.Append(o);
                }
                sb.Append(") Tj T* ");
            }
            sb.Append("ET Q");
            return true;
        }
    }
}
