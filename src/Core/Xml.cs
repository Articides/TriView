using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;

namespace TriView
{
    /// <summary>
    /// Small XML element tree for Office files. Names carry a fixed prefix per namespace
    /// ("w:p", "a:off" ...) no matter which prefix the file used, and the "strict" and
    /// "transitional" flavours of the Office namespaces map to the same prefix.
    /// </summary>
    sealed class El
    {
        /// <summary>What is nested deeper than this is left out. Real files stay far below; without a limit a manipulated file could exhaust the stack.</summary>
        const int MaxLevel = 256;

        static readonly List<El> None = new List<El>(0);
        static readonly string[] NoAttr = new string[0];

        public readonly string Name;
        public El Parent;
        public List<El> Kids = None;
        public string Text;          // text directly inside this element, null if there is none
        string[] attr = NoAttr;      // name, value, name, value ...

        public El(string name) { Name = name; }

        internal void SetAttributes(string[] pairs) { attr = pairs; }

        /// <summary>All attributes as name, value, name, value ... with a prefix removed from the names.</summary>
        internal string[] Attributes(string prefix)
        {
            var r = (string[])attr.Clone();
            for (int i = 0; i < r.Length; i += 2) if (r[i].StartsWith(prefix, StringComparison.Ordinal)) r[i] = string.Intern(r[i].Substring(prefix.Length));
            return r;
        }

        public void Add(El child)
        {
            if (Kids == None) Kids = new List<El>();
            child.Parent = this;
            Kids.Add(child);
        }

        /// <summary>Attribute value, or null.</summary>
        public string A(string name)
        {
            for (int i = 0; i < attr.Length; i += 2) if (attr[i] == name) return attr[i + 1];
            return null;
        }

        public string A(string name, string fallback) { return A(name) ?? fallback; }
        public bool Has(string name) { return A(name) != null; }

        public int Int(string name, int fallback)
        {
            double d;
            return Num.TryParse(A(name), out d) ? (d > int.MaxValue ? int.MaxValue : d < int.MinValue ? int.MinValue : (int)Math.Round(d)) : fallback;
        }

        public double Dbl(string name, double fallback)
        {
            double d;
            return Num.TryParse(A(name), out d) ? d : fallback;
        }

        public bool Bool(string name, bool fallback) { return Num.Bool(A(name), fallback); }

        /// <summary>First child with this name, or null.</summary>
        public El K(string name)
        {
            for (int i = 0; i < Kids.Count; i++) if (Kids[i].Name == name) return Kids[i];
            return null;
        }

        /// <summary>Follows a chain of first children; null as soon as one is missing.</summary>
        public El Path(params string[] names)
        {
            El e = this;
            for (int i = 0; i < names.Length && e != null; i++) e = e.K(names[i]);
            return e;
        }

        public List<El> List(string name) { return new List<El>(Ks(name)); }

        public IEnumerable<El> Ks(string name)
        {
            for (int i = 0; i < Kids.Count; i++) if (Kids[i].Name == name) yield return Kids[i];
        }

        /// <summary>First descendant with this name in document order, or null.</summary>
        public El Find(string name)
        {
            for (int i = 0; i < Kids.Count; i++)
            {
                if (Kids[i].Name == name) return Kids[i];
                El f = Kids[i].Find(name);
                if (f != null) return f;
            }
            return null;
        }

        public IEnumerable<El> All(string name)
        {
            for (int i = 0; i < Kids.Count; i++)
            {
                if (Kids[i].Name == name) yield return Kids[i];
                foreach (El f in Kids[i].All(name)) yield return f;
            }
        }

        public string InnerText()
        {
            if (Kids.Count == 0) return Text ?? "";
            var sb = new StringBuilder(Text);
            foreach (El k in Kids) sb.Append(k.InnerText());
            return sb.ToString();
        }

        public override string ToString() { return "<" + Name + ">"; }

        // ------------------------------------------------------------------ loading

        static readonly Dictionary<string, string> Prefixes = new Dictionary<string, string>
        {
            { "", "" },
            { "http://www.w3.org/XML/1998/namespace", "xml" },
            { "http://schemas.openxmlformats.org/wordprocessingml/2006/main", "w" },
            { "http://purl.oclc.org/ooxml/wordprocessingml/main", "w" },
            { "http://schemas.openxmlformats.org/drawingml/2006/main", "a" },
            { "http://purl.oclc.org/ooxml/drawingml/main", "a" },
            { "http://schemas.openxmlformats.org/officeDocument/2006/relationships", "r" },
            { "http://purl.oclc.org/ooxml/officeDocument/relationships", "r" },
            { "http://schemas.openxmlformats.org/presentationml/2006/main", "p" },
            { "http://purl.oclc.org/ooxml/presentationml/main", "p" },
            { "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing", "wp" },
            { "http://purl.oclc.org/ooxml/drawingml/wordprocessingDrawing", "wp" },
            { "http://schemas.openxmlformats.org/drawingml/2006/picture", "pic" },
            { "http://purl.oclc.org/ooxml/drawingml/picture", "pic" },
            { "http://schemas.openxmlformats.org/drawingml/2006/chart", "c" },
            { "http://purl.oclc.org/ooxml/drawingml/chart", "c" },
            { "http://schemas.openxmlformats.org/drawingml/2006/chartDrawing", "cdr" },
            { "http://schemas.openxmlformats.org/drawingml/2006/diagram", "dgm" },
            { "http://purl.oclc.org/ooxml/drawingml/diagram", "dgm" },
            { "http://schemas.microsoft.com/office/drawing/2008/diagram", "dsp" },
            { "http://schemas.openxmlformats.org/drawingml/2006/lockedCanvas", "lc" },
            { "http://schemas.openxmlformats.org/markup-compatibility/2006", "mc" },
            { "http://schemas.openxmlformats.org/officeDocument/2006/math", "m" },
            { "http://purl.oclc.org/ooxml/officeDocument/math", "m" },
            { "urn:schemas-microsoft-com:vml", "v" },
            { "urn:schemas-microsoft-com:office:office", "o" },
            { "urn:schemas-microsoft-com:office:word", "w10" },
            { "http://schemas.microsoft.com/office/word/2010/wordprocessingShape", "wps" },
            { "http://schemas.microsoft.com/office/word/2010/wordprocessingGroup", "wpg" },
            { "http://schemas.microsoft.com/office/word/2010/wordprocessingCanvas", "wpc" },
            { "http://schemas.microsoft.com/office/word/2010/wordprocessingInk", "wpi" },
            { "http://schemas.microsoft.com/office/word/2010/wordprocessingDrawing", "wp14" },
            { "http://schemas.microsoft.com/office/word/2010/wordml", "w14" },
            { "http://schemas.microsoft.com/office/word/2012/wordml", "w15" },
            { "http://schemas.microsoft.com/office/word/2018/wordml", "w16" },
            { "http://schemas.microsoft.com/office/word/2015/wordml/symex", "w16se" },
            { "http://schemas.microsoft.com/office/drawing/2010/main", "a14" },
            { "http://schemas.microsoft.com/office/powerpoint/2010/main", "p14" },
            { "http://schemas.microsoft.com/office/powerpoint/2012/main", "p15" },
            { "http://schemas.microsoft.com/office/drawing/2016/SVG/main", "asvg" },
            { "http://schemas.microsoft.com/office/drawing/2012/chart", "c15" },
            { "http://schemas.microsoft.com/office/drawing/2014/chart", "c16" },
            { "http://schemas.microsoft.com/office/drawing/2014/chartex", "cx" },
            { "http://schemas.openxmlformats.org/package/2006/relationships", "rel" },
            { "http://schemas.openxmlformats.org/package/2006/content-types", "ct" },
            { "http://schemas.openxmlformats.org/package/2006/metadata/core-properties", "cp" },
            { "http://purl.org/dc/elements/1.1/", "dc" },
            { "http://purl.org/dc/terms/", "dcterms" },
        };

        // Extension vocabularies whose content this program can draw. Anything else inside
        // mc:AlternateContent takes the fallback branch.
        static readonly HashSet<string> Understood = new HashSet<string> { "w", "a", "p", "r", "wp", "pic", "c", "wps", "wpg", "wp14", "w14", "w15", "a14", "p14", "p15", "m", "v", "o", "asvg", "c15", "c16", "w16se" };

        static string Prefix(string uri)
        {
            string p;
            return Prefixes.TryGetValue(uri, out p) ? p : "x";
        }

        public static El Parse(byte[] bytes)
        {
            if (bytes == null) return null;
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                CheckCharacters = false,
                CloseInput = true
            };
            El root = null, cur = null;
            var names = new Dictionary<string, string>();
            var pairs = new List<string>();
            var required = new Dictionary<El, bool>();      // mc:Choice -> can we draw it?
            int level = 0, beyond = 0;                      // open elements that were taken over, and those that lie too deep
            using (var r = XmlReader.Create(new MemoryStream(bytes, false), settings))
            {
                try
                {
                    while (r.Read())
                    {
                        switch (r.NodeType)
                        {
                            case XmlNodeType.Element:
                                {
                                    if (beyond > 0 || level >= MaxLevel) { if (!r.IsEmptyElement) beyond++; break; }
                                    string pre = Prefix(r.NamespaceURI);
                                    string full = pre.Length == 0 ? r.LocalName : pre + ":" + r.LocalName;
                                    string interned;
                                    if (!names.TryGetValue(full, out interned)) names[full] = interned = string.Intern(full);
                                    var e = new El(interned);
                                    bool empty = r.IsEmptyElement;
                                    if (interned == "mc:Choice")
                                    {
                                        bool ok = true;
                                        foreach (string q in (r.GetAttribute("Requires") ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                                        {
                                            string uri = r.LookupNamespace(q);
                                            if (uri == null || !Understood.Contains(Prefix(uri))) ok = false;
                                        }
                                        required[e] = ok;
                                    }
                                    if (r.MoveToFirstAttribute())
                                    {
                                        pairs.Clear();
                                        do
                                        {
                                            if (r.Prefix == "xmlns" || (r.Prefix.Length == 0 && r.LocalName == "xmlns")) continue;
                                            string an = r.LocalName;
                                            if (r.Prefix.Length > 0) an = Prefix(r.NamespaceURI) + ":" + an;
                                            string ai;
                                            if (!names.TryGetValue(an, out ai)) names[an] = ai = string.Intern(an);
                                            pairs.Add(ai); pairs.Add(r.Value);
                                        } while (r.MoveToNextAttribute());
                                        if (pairs.Count > 0) e.SetAttributes(pairs.ToArray());
                                        r.MoveToElement();
                                    }
                                    if (cur == null) { if (root == null) root = e; } else cur.Add(e);
                                    if (!empty) { cur = e; level++; }
                                    break;
                                }
                            case XmlNodeType.EndElement:
                                if (beyond > 0) { beyond--; break; }
                                if (cur != null)
                                {
                                    level--;
                                    if (cur.Name == "mc:AlternateContent") ResolveAlternate(cur, required);
                                    cur = cur.Parent;
                                }
                                break;
                            case XmlNodeType.Text:
                            case XmlNodeType.CDATA:
                            case XmlNodeType.SignificantWhitespace:
                            case XmlNodeType.Whitespace:
                                if (cur != null && beyond == 0) cur.Text = cur.Text == null ? r.Value : cur.Text + r.Value;
                                break;
                        }
                    }
                }
                catch (XmlException)
                {
                    // Keep whatever was read before the damage; an unusable root is reported by the caller.
                    if (root == null) throw;
                }
            }
            return root;
        }

        /// <summary>Replaces an mc:AlternateContent element by the branch this program can show.</summary>
        static void ResolveAlternate(El alt, Dictionary<El, bool> required)
        {
            El pick = null;
            foreach (El k in alt.Kids)
            {
                bool ok;
                if (k.Name == "mc:Choice" && required.TryGetValue(k, out ok) && ok) { pick = k; break; }
            }
            if (pick == null) pick = alt.K("mc:Fallback");
            El parent = alt.Parent;
            if (parent == null) return;
            parent.Kids.RemoveAt(parent.Kids.Count - 1);
            if (pick != null) foreach (El k in pick.Kids) parent.Add(k);
        }
    }

    /// <summary>Culture independent number parsing, including the unit suffixes used by "strict" files.</summary>
    static class Num
    {
        public static bool TryParse(string s, out double v)
        {
            v = 0;
            if (string.IsNullOrEmpty(s)) return false;
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        public static double Parse(string s, double fallback)
        {
            double v;
            return TryParse(s, out v) ? v : fallback;
        }

        public static bool Bool(string s, bool fallback)
        {
            if (s == null) return fallback;
            switch (s)
            {
                case "1": case "true": case "on": case "t": case "True": return true;
                case "0": case "false": case "off": case "f": case "False": return false;
            }
            return fallback;
        }

        /// <summary>
        /// Length given either as a bare number (multiplied by <paramref name="unit"/>) or with a suffix.
        /// The result is in device independent pixels (1/96 inch).
        /// </summary>
        public static double Length(string s, double unit, double fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            double v;
            if (TryParse(s, out v)) return v * unit;
            if (s.Length > 2)
            {
                string suffix = s.Substring(s.Length - 2), num = s.Substring(0, s.Length - 2).Trim();
                if (TryParse(num, out v))
                    switch (suffix)
                    {
                        case "pt": return v * 96 / 72;
                        case "in": return v * 96;
                        case "cm": return v * 96 / 2.54;
                        case "mm": return v * 96 / 25.4;
                        case "pc": case "pi": return v * 16;
                        case "px": return v;
                    }
            }
            return fallback;
        }

        public const double Emu = 1.0 / 9525;     // EMU -> DIP
        public const double Twip = 1.0 / 15;      // 1/20 pt -> DIP
        public const double Pt = 96.0 / 72;       // point -> DIP
    }
}
