using System;
using System.Collections.Generic;

namespace TriView.Pdf
{
    /// <summary>
    /// File structure of a PDF: cross-reference data, indirect objects, object streams and
    /// encryption. Files with a broken structure are repaired by scanning for objects.
    /// </summary>
    sealed class PdfFile
    {
        struct Entry { public byte Kind; public long Pos; public int Gen; }   // 1: file offset, 2: object stream number + index

        readonly byte[] data; readonly int header;
        readonly Dictionary<int, Entry> xref = new Dictionary<int, Entry>();
        readonly Dictionary<int, object> cache = new Dictionary<int, object>();
        readonly Dictionary<int, object[]> objStreams = new Dictionary<int, object[]>();
        readonly HashSet<int> loading = new HashSet<int>();
        PdfCrypt crypt; int encryptNum = -1; bool rebuilt;

        public PdfDict Trailer { get; private set; }
        public bool Repaired { get { return rebuilt; } }
        public bool Encrypted { get { return crypt != null; } }

        public PdfFile(byte[] bytes, string password)
        {
            data = bytes;
            header = Math.Max(0, Find("%PDF-", 0, Math.Min(data.Length, 4096)));
            if (Find("%PDF-", 0, Math.Min(data.Length, 4096)) < 0 && Find("obj", 0, data.Length) < 0) throw new DocumentException("This file is not a PDF document.");
            bool ok = false;
            try { ok = ReadXrefChain() && Trailer != null && Trailer.Raw("Root") != null; }
            catch (Exception e) { if (e is DocumentException) throw; }
            if (!ok) Rebuild();
            SetUpEncryption(password);
            PdfDict root = Trailer.Dict("Root");
            if ((root == null || root.Dict("Pages") == null) && !rebuilt) { Rebuild(); SetUpEncryption(password); }
            if (packed != null) AddPackedObjects();
        }

        void SetUpEncryption(string password)
        {
            crypt = null; encryptNum = -1;
            object raw = Trailer.Raw("Encrypt");
            PdfDict e = Trailer.Dict("Encrypt");
            if (e == null) return;
            if (raw is PdfRef) encryptNum = ((PdfRef)raw).Num;
            PdfArray id = Trailer.Arr("ID");
            var id0 = id == null ? null : id[0] as PdfString;
            var c = new PdfCrypt(e, id0 == null ? new byte[0] : id0.B, password);
            // Objects read so far may hold strings that were not decrypted.
            object keep; cache.TryGetValue(encryptNum, out keep);
            cache.Clear(); objStreams.Clear();
            if (keep != null) cache[encryptNum] = keep;
            crypt = c;
        }

        // ------------------------------------------------------------------ searching

        int Find(string s, int from, int to)
        {
            for (int i = Math.Max(0, from); i + s.Length <= to; i++)
            {
                int k = 0;
                while (k < s.Length && data[i + k] == s[k]) k++;
                if (k == s.Length) return i;
            }
            return -1;
        }

        int FindLast(string s)
        {
            for (int i = data.Length - s.Length; i >= 0; i--)
            {
                int k = 0;
                while (k < s.Length && data[i + k] == s[k]) k++;
                if (k == s.Length) return i;
            }
            return -1;
        }

        bool At(int p, string s)
        {
            if (p < 0 || p + s.Length > data.Length) return false;
            for (int i = 0; i < s.Length; i++) if (data[p + i] != s[i]) return false;
            return true;
        }

        // ------------------------------------------------------------------ cross-reference data

        bool ReadXrefChain()
        {
            int sx = FindLast("startxref");
            if (sx < 0) return false;
            var lx = new PdfLexer(data, sx + 9, data.Length);
            if (lx.Next() != Tk.Num) return false;
            var todo = new Queue<long>(); var seen = new HashSet<long>();
            todo.Enqueue((long)lx.N);
            while (todo.Count > 0)
            {
                long pos = todo.Dequeue();
                if (!seen.Add(pos)) continue;
                PdfDict t = ReadXrefSection(pos);
                if (t == null && header > 0) t = ReadXrefSection(pos + header);
                if (t == null) return false;
                if (Trailer == null) Trailer = t;
                double v = t.Num_("XRefStm", -1);
                if (v >= 0) todo.Enqueue((long)v);
                v = t.Num_("Prev", -1);
                if (v >= 0) todo.Enqueue((long)v);
            }
            return xref.Count > 0;
        }

        PdfDict ReadXrefSection(long at)
        {
            if (at < 0 || at >= data.Length) return null;
            var lx = new PdfLexer(data, (int)at, data.Length);
            lx.SkipWhite();
            if (At(lx.P, "xref")) { lx.P += 4; return ReadTable(lx); }
            if (lx.Next() != Tk.Num || !lx.IsInt) return null;
            int num = (int)lx.N;
            if (lx.Next() != Tk.Num || lx.Next() != Tk.Kw || lx.S != "obj") return null;
            var s = ReadBody(lx, num, 0, null) as PdfStream;
            if (s == null || s.Dict.Name("Type") != "XRef") return null;
            ReadXrefStream(s);
            return s.Dict;
        }

        PdfDict ReadTable(PdfLexer lx)
        {
            while (true)
            {
                Tk t = lx.Next();
                if (t == Tk.Kw && lx.S == "trailer") return lx.ReadObject(this, null, 0, 0) as PdfDict;
                if (t != Tk.Num) return null;
                int first = (int)lx.N;
                if (lx.Next() != Tk.Num) return null;
                int count = (int)lx.N;
                for (int i = 0; i < count; i++)
                {
                    int save = lx.P;
                    Tk a = lx.Next();
                    if (a == Tk.Kw && lx.S == "trailer") { lx.P = save; break; }
                    if (a != Tk.Num) return null;
                    long off = (long)lx.N;
                    if (lx.Next() != Tk.Num) return null;
                    int gen = (int)lx.N;
                    if (lx.Next() != Tk.Kw) return null;
                    bool used = lx.S == "n";
                    if (!used && lx.S != "f") return null;
                    // Some writers number the free head of the list 1 instead of 0.
                    if (i == 0 && first == 1 && !used && gen == 65535) first = 0;
                    if (!xref.ContainsKey(first + i)) xref[first + i] = new Entry { Kind = (byte)(used && off > 0 ? 1 : 0), Pos = off, Gen = gen };
                }
            }
        }

        void ReadXrefStream(PdfStream s)
        {
            PdfArray w = s.Dict.Arr("W");
            if (w == null || w.Count < 3) throw new FormatException("bad xref stream");
            int w0 = (int)w.Num(0, 0), w1 = (int)w.Num(1, 0), w2 = (int)w.Num(2, 0);
            PdfArray index = s.Dict.Arr("Index");
            if (index == null) { index = new PdfArray(this); index.Add(0.0); index.Add((double)s.Dict.Int("Size", 0)); }
            byte[] d = s.Decode(); int p = 0;
            for (int k = 0; k + 1 < index.Count; k += 2)
            {
                int first = (int)index.Num(k, 0), count = (int)index.Num(k + 1, 0);
                for (int i = 0; i < count && p + w0 + w1 + w2 <= d.Length; i++)
                {
                    long type = w0 == 0 ? 1 : 0, a = 0, b = 0;
                    for (int j = 0; j < w0; j++) type = (type << 8) | d[p++];
                    for (int j = 0; j < w1; j++) a = (a << 8) | d[p++];
                    for (int j = 0; j < w2; j++) b = (b << 8) | d[p++];
                    if (!xref.ContainsKey(first + i)) xref[first + i] = new Entry { Kind = (byte)(type == 1 || type == 2 ? type : 0), Pos = a, Gen = (int)b };
                }
            }
        }

        // ------------------------------------------------------------------ repair

        void Rebuild()
        {
            rebuilt = true;
            xref.Clear(); cache.Clear(); objStreams.Clear(); loading.Clear();
            var trailers = new List<PdfDict>(); var streams = new List<int>();
            PdfDict oldTrailer = Trailer;
            int n = data.Length;
            for (int i = 0; i < n; i++)
            {
                byte b = data[i];
                if (b == 't' && At(i, "trailer"))
                {
                    try
                    {
                        var lx = new PdfLexer(data, i + 7, n);
                        var t = lx.ReadObject(this, null, 0, 0) as PdfDict;
                        if (t != null) trailers.Add(t);
                    }
                    catch (Exception) { }
                    i += 6;
                    continue;
                }
                if (b != 'o' || !At(i, "obj") || (i > 0 && data[i - 1] == 'd')) continue;
                // Walk back over "<num> <gen> ".
                int p = i - 1;
                while (p >= 0 && PdfLexer.IsWhite(data[p])) p--;
                int ge = p;
                while (p >= 0 && data[p] >= '0' && data[p] <= '9') p--;
                if (p == ge || p < 0 || !PdfLexer.IsWhite(data[p])) continue;
                int gs = p + 1;
                while (p >= 0 && PdfLexer.IsWhite(data[p])) p--;
                int ne = p;
                while (p >= 0 && data[p] >= '0' && data[p] <= '9') p--;
                if (p == ne || ne - p > 9 || ge - gs > 4) continue;
                int num = 0, gen = 0;
                for (int k = p + 1; k <= ne; k++) num = num * 10 + data[k] - '0';
                for (int k = gs; k <= ge; k++) gen = gen * 10 + data[k] - '0';
                xref[num] = new Entry { Kind = 1, Pos = p + 1, Gen = gen };
                // Look at the start of the dictionary for the types that carry structure.
                int stop = Math.Min(n, i + 400);
                int ty = Find("/ObjStm", i, stop), xr = Find("/XRef", i, stop), eo = Find("endobj", i, stop);
                if (ty > 0 && (eo < 0 || ty < eo)) streams.Add(num);
                if (xr > 0 && (eo < 0 || xr < eo))
                    try
                    {
                        var lx = new PdfLexer(data, i + 3, n);
                        var t = lx.ReadObject(this, null, 0, 0) as PdfDict;
                        if (t != null && t.Raw("Root") != null) trailers.Add(t);
                    }
                    catch (Exception) { }
                i += 2;
            }
            Trailer = null;
            for (int i = trailers.Count - 1; i >= 0 && Trailer == null; i--)
                if (trailers[i].Raw("Root") != null && trailers[i].Dict("Root") != null) Trailer = trailers[i];
            if (Trailer == null) for (int i = trailers.Count - 1; i >= 0 && Trailer == null; i--) if (trailers[i].Raw("Root") != null) Trailer = trailers[i];
            if (Trailer == null) Trailer = oldTrailer ?? new PdfDict(this);
            if (Trailer.Raw("Encrypt") == null)
                foreach (PdfDict t in trailers) if (t.Raw("Encrypt") != null) { Trailer.Set("Encrypt", t.Raw("Encrypt")); if (Trailer.Raw("ID") == null) Trailer.Set("ID", t.Raw("ID")); break; }
            packed = streams;
            if (Trailer.Raw("Encrypt") == null) AddPackedObjects();

            PdfDict root = Trailer.Dict("Root");
            if (root == null || (root.Name("Type") != "Catalog" && root.Raw("Pages") == null))
                foreach (int num in new List<int>(xref.Keys))
                {
                    var d = GetObject(num) as PdfDict;
                    if (d != null && d.Name("Type") == "Catalog") Trailer.Set("Root", new PdfRef(num, 0));
                }
        }

        List<int> packed;

        /// <summary>Registers the contents of object streams found while scanning.</summary>
        void AddPackedObjects()
        {
            if (packed == null) return;
            List<int> list = packed; packed = null;
            foreach (int num in list)
                try
                {
                    var s = GetObject(num) as PdfStream;
                    if (s == null) continue;
                    var lx = new PdfLexer(s.Decode(), 0, int.MaxValue);
                    int count = s.Dict.Int("N", 0);
                    for (int i = 0; i < count; i++)
                    {
                        if (lx.Next() != Tk.Num) break;
                        int on = (int)lx.N;
                        if (lx.Next() != Tk.Num) break;
                        Entry e;
                        if (!xref.TryGetValue(on, out e) || e.Kind != 1) xref[on] = new Entry { Kind = 2, Pos = num, Gen = i };
                    }
                }
                catch (Exception) { }
        }

        // ------------------------------------------------------------------ objects

        public object Resolve(object o)
        {
            for (int i = 0; i < 32; i++)
            {
                var r = o as PdfRef;
                if (r == null) return o;
                o = GetObject(r.Num);
            }
            return null;
        }

        /// <summary>Numbers of all objects in ascending order.</summary>
        public List<int> ObjectNumbers() { var l = new List<int>(xref.Keys); l.Sort(); return l; }

        public object GetObject(int num)
        {
            object o;
            if (cache.TryGetValue(num, out o)) return o;
            if (packed != null && crypt != null) AddPackedObjects();
            Entry e;
            if (!xref.TryGetValue(num, out e) || e.Kind == 0) return null;
            if (!loading.Add(num)) return null;
            try
            {
                o = e.Kind == 2 ? FromObjectStream((int)e.Pos, num, e.Gen) : FromFile(num, e);
            }
            catch (IndexOutOfRangeException) { o = null; }
            catch (FormatException) { o = null; }
            finally { loading.Remove(num); }
            cache[num] = o;
            return o;
        }

        object FromFile(int num, Entry e)
        {
            object o;
            if (TryAt(e.Pos, num, e.Gen, out o)) return o;
            if (header > 0 && TryAt(e.Pos + header, num, e.Gen, out o)) return o;
            if (rebuilt) return null;
            // The table points to the wrong place: scan the file once and use what is really there.
            PdfCrypt c = crypt; PdfDict t = Trailer;
            Rebuild();
            crypt = c;
            if (t != null && t.Raw("Root") != null) Trailer = t;
            if (packed != null) AddPackedObjects();
            Entry n;
            if (!xref.TryGetValue(num, out n) || n.Kind == 0) return null;
            if (n.Kind == 2) return FromObjectStream((int)n.Pos, num, n.Gen);
            return TryAt(n.Pos, num, n.Gen, out o) ? o : null;
        }

        bool TryAt(long pos, int num, int gen, out object o)
        {
            o = null;
            if (pos < 0 || pos >= data.Length) return false;
            var lx = new PdfLexer(data, (int)pos, data.Length);
            if (lx.Next() != Tk.Num || !lx.IsInt || (int)lx.N != num) return false;
            if (lx.Next() != Tk.Num) return false;
            int g = (int)lx.N;
            if (lx.Next() != Tk.Kw || !lx.S.StartsWith("obj", StringComparison.Ordinal)) return false;
            if (lx.S.Length > 3) lx.P -= lx.S.Length - 3;
            o = ReadBody(lx, num, g, num == encryptNum ? null : crypt);
            return true;
        }

        object ReadBody(PdfLexer lx, int num, int gen, PdfCrypt c)
        {
            object o = lx.ReadObject(this, c, num, gen);
            var d = o as PdfDict;
            if (d == null) return o is PdfLexer.Keyword ? null : o;
            d.Num = num;
            lx.SkipWhite();
            if (!At(lx.P, "stream")) return d;
            int p = lx.P + 6;
            if (p < data.Length && data[p] == ' ') while (p < data.Length && data[p] == ' ') p++;
            if (p < data.Length && data[p] == 13) { p++; if (p < data.Length && data[p] == 10) p++; }
            else if (p < data.Length && data[p] == 10) p++;
            int len = d.Int("Length", -1);
            if (len < 0 || (long)p + len > data.Length || !EndsAt(p + len))
            {
                int e = Find("endstream", p, data.Length);
                if (e < 0) { e = Find("endobj", p, data.Length); if (e < 0) e = data.Length; }
                len = e - p;
                if (len > 0 && data[p + len - 1] == 10) len--;
                if (len > 0 && data[p + len - 1] == 13) len--;
            }
            string type = d.Name("Type");
            return new PdfStream(d, data, p, Math.Max(0, len), type == "XRef" ? null : c, num, gen);
        }

        bool EndsAt(int p)
        {
            int limit = Math.Min(data.Length, p + 8);
            while (p < limit && PdfLexer.IsWhite(data[p])) p++;
            return At(p, "endstream") || At(p, "endobj");
        }

        object FromObjectStream(int stream, int num, int index)
        {
            object[] pack;
            if (!objStreams.TryGetValue(stream, out pack))
            {
                var s = GetObject(stream) as PdfStream;
                if (s == null) return null;
                byte[] d = s.Decode();
                int n = Math.Min(s.Dict.Int("N", 0), 1000000), first = s.Dict.Int("First", 0);
                var lx = new PdfLexer(d, 0, d.Length);
                var nums = new int[n]; var offs = new int[n];
                for (int i = 0; i < n; i++)
                {
                    if (lx.Next() != Tk.Num) { n = i; break; }
                    nums[i] = (int)lx.N;
                    if (lx.Next() != Tk.Num) { n = i; break; }
                    offs[i] = (int)lx.N;
                }
                pack = new object[] { d, nums, offs, first, n };
                objStreams[stream] = pack;
            }
            var ns = (int[])pack[1]; var os = (int[])pack[2]; int count = (int)pack[4];
            int k = index >= 0 && index < count && ns[index] == num ? index : -1;
            for (int i = 0; i < count && k < 0; i++) if (ns[i] == num) k = i;
            if (k < 0) return null;
            var body = (byte[])pack[0];
            object o = new PdfLexer(body, (int)pack[3] + os[k], body.Length).ReadObject(this, null, num, 0);
            var dict = o as PdfDict;
            if (dict != null) dict.Num = num;
            return o is PdfLexer.Keyword ? null : o;
        }
    }
}
