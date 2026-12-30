using System;
using System.Collections.Generic;

namespace TriView
{
    sealed class Rel
    {
        public string Id, Type, Target;
        public bool External;

        /// <summary>Last segment of the relationship type, e.g. "image" or "slideLayout".</summary>
        public string Kind
        {
            get { int i = Type.LastIndexOf('/'); return i < 0 ? Type : Type.Substring(i + 1); }
        }
    }

    /// <summary>Open Packaging Conventions: the parts of an Office file and the relationships between them.</summary>
    sealed class Package
    {
        readonly ZipFile zip;
        readonly Dictionary<string, Dictionary<string, Rel>> relCache = new Dictionary<string, Dictionary<string, Rel>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, El> xmlCache = new Dictionary<string, El>(StringComparer.OrdinalIgnoreCase);

        public Package(byte[] file) { zip = new ZipFile(file); }

        public bool Has(string part) { return zip.Has(part); }
        public byte[] Bytes(string part) { return part == null ? null : zip.Read(part); }
        public IEnumerable<string> Parts { get { return zip.Names; } }

        public El Xml(string part)
        {
            if (part == null) return null;
            El e;
            if (xmlCache.TryGetValue(part, out e)) return e;
            byte[] b = Bytes(part);
            if (b != null && b.Length > 0)
            {
                try { e = El.Parse(b); }
                catch (System.Xml.XmlException) { e = null; }
            }
            xmlCache[part] = e;
            return e;
        }

        /// <summary>Forget a parsed part that is not needed any more.</summary>
        public void Release(string part) { if (part != null) xmlCache.Remove(part); }

        public Dictionary<string, Rel> Rels(string part)
        {
            Dictionary<string, Rel> d;
            if (relCache.TryGetValue(part, out d)) return d;
            d = new Dictionary<string, Rel>();
            int slash = part.LastIndexOf('/');
            string dir = slash < 0 ? "" : part.Substring(0, slash + 1), file = part.Substring(slash + 1);
            byte[] b = Bytes(dir + "_rels/" + file + ".rels");
            El root = null;
            if (b != null && b.Length > 0)
            {
                try { root = El.Parse(b); }
                catch (System.Xml.XmlException) { }
            }
            if (root != null)
                foreach (El r in root.Kids)
                {
                    string id = r.A("Id"), target = r.A("Target");
                    if (id == null || target == null) continue;
                    bool ext = r.A("TargetMode") == "External";
                    d[id] = new Rel { Id = id, Type = r.A("Type", ""), External = ext, Target = ext ? target : Resolve(dir, target) };
                }
            relCache[part] = d;
            return d;
        }

        public Rel Rel(string part, string id)
        {
            if (id == null) return null;
            Rel r;
            return Rels(part).TryGetValue(id, out r) ? r : null;
        }

        /// <summary>Target part of the first relationship of the given kind, or null.</summary>
        public string RelByKind(string part, string kind)
        {
            foreach (Rel r in Rels(part).Values) if (!r.External && r.Kind == kind) return r.Target;
            return null;
        }

        static string Resolve(string dir, string target)
        {
            int hash = target.IndexOf('#');
            if (hash >= 0) target = target.Substring(0, hash);
            try { target = Uri.UnescapeDataString(target); } catch (UriFormatException) { }
            target = target.Replace('\\', '/');
            string full = target.StartsWith("/") ? target.Substring(1) : dir + target;
            var outp = new List<string>();
            foreach (string seg in full.Split('/'))
            {
                if (seg == "." || seg.Length == 0) continue;
                if (seg == "..") { if (outp.Count > 0) outp.RemoveAt(outp.Count - 1); }
                else outp.Add(seg);
            }
            return string.Join("/", outp.ToArray());
        }

        public string MainPart()
        {
            string p = RelByKind("", "officeDocument");
            if (p != null && Has(p)) return p;
            foreach (string guess in new[] { "word/document.xml", "ppt/presentation.xml" }) if (Has(guess)) return guess;
            return null;
        }
    }
}
