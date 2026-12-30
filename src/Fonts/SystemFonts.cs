using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace TriView
{
    /// <summary>One face of an installed font file.</summary>
    sealed class FontFace
    {
        public string File; public int Index;
        public string Family = "", Full = "", PostScript = "";
        public string[] Names = new string[0];          // every family name, all languages
        public bool Bold, Italic, Symbol; public int Weight = 400;
        public uint CodePages;

        SfntFont font; bool failed;
        static readonly Dictionary<string, WeakReference> files = new Dictionary<string, WeakReference>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The parsed font, or null when the file cannot be read.</summary>
        public SfntFont Font
        {
            get
            {
                lock (this)
                {
                    if (font != null || failed) return font;
                    try
                    {
                        byte[] d = null;
                        lock (files)
                        {
                            WeakReference w;
                            if (files.TryGetValue(File, out w)) d = w.Target as byte[];
                            if (d == null) { d = System.IO.File.ReadAllBytes(File); files[File] = new WeakReference(d); }
                        }
                        font = new SfntFont(d, Index);
                        if (font.GlyphCount == 0 || (!font.HasGlyf && font.Cff == null)) { font = null; failed = true; }
                    }
                    catch (Exception) { failed = true; }
                    return font;
                }
            }
        }

        public override string ToString() { return Family + (Bold ? " Bold" : "") + (Italic ? " Italic" : ""); }
    }

    /// <summary>A face together with the styles that have to be imitated.</summary>
    struct FontMatch
    {
        public FontFace Face; public bool FakeBold, FakeItalic;
        /// <summary>False when the requested family is not installed and another one stands in.</summary>
        public bool Exact;
    }

    /// <summary>Index of all fonts installed for this user, built once in the background and cached on disk.</summary>
    static class SystemFonts
    {
        static Task loading;
        static readonly object gate = new object();
        static List<FontFace> faces = new List<FontFace>();
        static Dictionary<string, List<FontFace>> byFamily = new Dictionary<string, List<FontFace>>();
        static Dictionary<string, FontFace> byFull = new Dictionary<string, FontFace>();

        /// <summary>Starts building the index; returns immediately.</summary>
        public static void Start()
        {
            lock (gate) if (loading == null) loading = Task.Factory.StartNew(Build, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        static void Wait() { Start(); loading.Wait(); }

        public static List<FontFace> All { get { Wait(); return faces; } }

        static string CacheFile { get { return Path.Combine(AppPaths.Data, "fonts.txt"); } }
        const string CacheVersion = "TriView fonts 3";

        static void Build()
        {
            var found = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            AddFolder(found, win);
            AddFolder(found, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft\\Windows\\Fonts"));
            AddRegistry(found, Registry.LocalMachine, win);
            AddRegistry(found, Registry.CurrentUser, win);

            Dictionary<string, List<FontFace>> cached = ReadCache();
            var todo = new List<FileInfo>(); var result = new Dictionary<string, List<FontFace>>();
            foreach (FileInfo f in found.Values)
            {
                List<FontFace> l;
                if (cached.TryGetValue(Key(f), out l)) result[Key(f)] = l; else todo.Add(f);
            }
            if (todo.Count > 0)
                Parallel.ForEach(todo, new ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate(FileInfo f)
                {
                    List<FontFace> l;
                    try { l = ReadHeaders(f.FullName); } catch (Exception) { l = new List<FontFace>(); }
                    lock (result) result[Key(f)] = l;
                });

            var all = new List<FontFace>();
            foreach (var l in result.Values) all.AddRange(l);
            all.Sort(delegate(FontFace a, FontFace b) { int c = string.CompareOrdinal(a.Family, b.Family); return c != 0 ? c : string.CompareOrdinal(a.File + a.Index, b.File + b.Index); });
            var fam = new Dictionary<string, List<FontFace>>(); var full = new Dictionary<string, FontFace>();
            foreach (FontFace f in all)
            {
                foreach (string n in f.Names) Add(fam, Norm(n), f);
                string k = Norm(f.Full); if (k.Length > 0 && !full.ContainsKey(k)) full[k] = f;
                k = Norm(f.PostScript); if (k.Length > 0 && !full.ContainsKey(k)) full[k] = f;
            }
            faces = all; byFamily = fam; byFull = full;
            if (todo.Count > 0 || cached.Count != result.Count) WriteCache(result);
        }

        static void Add(Dictionary<string, List<FontFace>> d, string k, FontFace f)
        {
            List<FontFace> l;
            if (!d.TryGetValue(k, out l)) d[k] = l = new List<FontFace>();
            if (!l.Contains(f)) l.Add(f);
        }

        static string Key(FileInfo f) { return f.FullName + "|" + f.Length.ToString(CultureInfo.InvariantCulture) + "|" + f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture); }

        static bool IsFont(string path)
        {
            string e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".ttf" || e == ".otf" || e == ".ttc" || e == ".otc";
        }

        static void AddFolder(Dictionary<string, FileInfo> d, string dir)
        {
            try
            {
                var di = new DirectoryInfo(dir);
                if (!di.Exists) return;
                foreach (FileInfo f in di.GetFiles()) if (IsFont(f.Name)) d[f.FullName] = f;
            }
            catch (Exception) { }
        }

        static void AddRegistry(Dictionary<string, FileInfo> d, RegistryKey root, string win)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey("SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Fonts"))
                {
                    if (k == null) return;
                    foreach (string n in k.GetValueNames())
                    {
                        string v = k.GetValue(n) as string;
                        if (string.IsNullOrEmpty(v) || !IsFont(v)) continue;
                        if (!Path.IsPathRooted(v)) v = Path.Combine(win, v);
                        if (d.ContainsKey(v)) continue;
                        var f = new FileInfo(v);
                        if (f.Exists) d[f.FullName] = f;
                    }
                }
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ reading headers

        static List<FontFace> ReadHeaders(string path)
        {
            var r = new List<FontFace>();
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096))
            {
                byte[] h = Read(s, 0, 12);
                var offsets = new List<long>();
                if (h[0] == 't' && h[1] == 't' && h[2] == 'c' && h[3] == 'f')
                {
                    int n = (int)Math.Min(256, U32(h, 8));
                    byte[] t = Read(s, 12, 4 * n);
                    for (int i = 0; i < n; i++) offsets.Add(U32(t, 4 * i));
                }
                else offsets.Add(0);
                for (int i = 0; i < offsets.Count; i++)
                {
                    FontFace f = ReadFace(s, offsets[i]);
                    if (f == null) continue;
                    f.File = path; f.Index = i;
                    r.Add(f);
                }
            }
            return r;
        }

        static byte[] Read(Stream s, long pos, int n)
        {
            var b = new byte[n]; int got = 0;
            s.Position = pos;
            while (got < n) { int k = s.Read(b, got, n - got); if (k <= 0) break; got += k; }
            return b;
        }

        static uint U32(byte[] b, int p) { return ((uint)b[p] << 24) | ((uint)b[p + 1] << 16) | ((uint)b[p + 2] << 8) | b[p + 3]; }
        static int U16(byte[] b, int p) { return (b[p] << 8) | b[p + 1]; }

        static FontFace ReadFace(Stream s, long off)
        {
            int n = U16(Read(s, off, 12), 4);
            byte[] dir = Read(s, off + 12, n * 16);
            byte[] name = null, os2 = null, head = null, cmap = null;
            for (int i = 0; i < n; i++)
            {
                string tag = Encoding.ASCII.GetString(dir, i * 16, 4); long o = U32(dir, i * 16 + 8), l = U32(dir, i * 16 + 12);
                if (tag == "name") name = Read(s, o, (int)Math.Min(l, 200000));
                else if (tag == "OS/2") os2 = Read(s, o, (int)Math.Min(l, 100));
                else if (tag == "head") head = Read(s, o, 54);
                else if (tag == "cmap") cmap = Read(s, o, 4 + 8 * 16);
            }
            if (name == null || name.Length < 6) return null;
            var f = new FontFace(); var fams = new List<string>(); string typo = null;
            int cnt = U16(name, 2), so = U16(name, 4);
            for (int i = 0; i < cnt; i++)
            {
                int p = 6 + i * 12;
                if (p + 12 > name.Length) break;
                int pid = U16(name, p), lang = U16(name, p + 4), id = U16(name, p + 6), len = U16(name, p + 8), o = so + U16(name, p + 10);
                if (o + len > name.Length || (id != 1 && id != 4 && id != 6 && id != 16)) continue;
                string v = (pid == 1 ? Encoding.GetEncoding(1252).GetString(name, o, len) : Encoding.BigEndianUnicode.GetString(name, o, len)).Trim('\0', ' ');
                if (v.Length == 0) continue;
                bool english = pid == 3 ? lang == 0x409 : lang == 0;
                if (id == 1) { if (!fams.Contains(v)) fams.Add(v); if (f.Family.Length == 0 || (english && pid == 3)) f.Family = v; }
                else if (id == 4) { if (f.Full.Length == 0 || (english && pid == 3)) f.Full = v; }
                else if (id == 6) { if (f.PostScript.Length == 0) f.PostScript = v; }
                else if (id == 16) { if (typo == null || (english && pid == 3)) typo = v; if (!fams.Contains(v)) fams.Add(v); }
            }
            if (f.Family.Length == 0) return null;
            f.Names = fams.ToArray();
            if (os2 != null && os2.Length >= 64)
            {
                f.Weight = U16(os2, 4); int sel = U16(os2, 62);
                f.Bold = (sel & 32) != 0; f.Italic = (sel & 1) != 0;
                if (os2.Length >= 82) f.CodePages = U32(os2, 78);
            }
            if (head != null) { int mac = U16(head, 44); f.Bold |= (mac & 1) != 0; f.Italic |= (mac & 2) != 0; }
            if (f.Weight <= 9) f.Weight *= 100;
            if (f.Weight < 100) f.Weight = f.Bold ? 700 : 400;
            if (cmap != null)
            {
                bool sym = false, uni = false;
                for (int i = 0; i < Math.Min(16, U16(cmap, 2)); i++) { int pid = U16(cmap, 4 + 8 * i), eid = U16(cmap, 6 + 8 * i); if (pid == 3 && eid == 0) sym = true; if (pid == 3 && (eid == 1 || eid == 10)) uni = true; }
                f.Symbol = sym && !uni;
            }
            return f;
        }

        // ------------------------------------------------------------------ cache

        static Dictionary<string, List<FontFace>> ReadCache()
        {
            var r = new Dictionary<string, List<FontFace>>();
            try
            {
                if (!File.Exists(CacheFile)) return r;
                string[] lines = File.ReadAllLines(CacheFile, Encoding.UTF8);
                if (lines.Length == 0 || lines[0] != CacheVersion) return r;
                List<FontFace> cur = null; string path = null;
                for (int i = 1; i < lines.Length; i++)
                {
                    if (lines[i].StartsWith("*", StringComparison.Ordinal)) { string key = lines[i].Substring(1); path = key.Substring(0, key.IndexOf('|')); r[key] = cur = new List<FontFace>(); continue; }
                    string[] p = lines[i].Split('\t');
                    if (cur == null || p.Length != 8) continue;
                    int fl = int.Parse(p[1], CultureInfo.InvariantCulture);
                    cur.Add(new FontFace
                    {
                        File = path, Index = int.Parse(p[0], CultureInfo.InvariantCulture), Bold = (fl & 1) != 0, Italic = (fl & 2) != 0, Symbol = (fl & 4) != 0,
                        Weight = int.Parse(p[2], CultureInfo.InvariantCulture), CodePages = uint.Parse(p[3], CultureInfo.InvariantCulture),
                        Family = p[4], Full = p[5], PostScript = p[6], Names = p[7].Split('\u0001')
                    });
                }
            }
            catch (Exception) { r.Clear(); }
            return r;
        }

        static string Clean(string s) { return s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }

        static void WriteCache(Dictionary<string, List<FontFace>> d)
        {
            try
            {
                var sb = new StringBuilder(CacheVersion + "\n");
                foreach (var kv in d)
                {
                    sb.Append('*').Append(kv.Key).Append('\n');
                    foreach (FontFace f in kv.Value)
                        sb.Append(f.Index).Append('\t').Append((f.Bold ? 1 : 0) | (f.Italic ? 2 : 0) | (f.Symbol ? 4 : 0)).Append('\t').Append(f.Weight).Append('\t').Append(f.CodePages.ToString(CultureInfo.InvariantCulture)).Append('\t')
                          .Append(Clean(f.Family)).Append('\t').Append(Clean(f.Full)).Append('\t').Append(Clean(f.PostScript)).Append('\t').Append(Clean(string.Join("\u0001", f.Names))).Append('\n');
                }
                Directory.CreateDirectory(AppPaths.Data);
                string tmp = CacheFile + "." + System.Diagnostics.Process.GetCurrentProcess().Id + ".tmp";
                try
                {
                    File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
                    if (File.Exists(CacheFile)) File.Delete(CacheFile);
                    File.Move(tmp, CacheFile);
                }
                finally { File.Delete(tmp); }                       // still there when another program was quicker
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ lookup

        static string Norm(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) if (c != ' ' && c != '-' && c != '_') sb.Append(char.ToLowerInvariant(c >= '\uFF01' && c <= '\uFF5E' ? (char)(c - 0xFEE0) : c));
            return sb.ToString();
        }

        /// <summary>Stand-ins for families that are often used but not part of Windows. First installed one wins.</summary>
        static readonly Dictionary<string, string> alias = MakeAliases();

        static Dictionary<string, string> MakeAliases()
        {
            var d = new Dictionary<string, string>();
            Action<string, string> a = delegate(string names, string to) { foreach (string n in names.Split(',')) d[Norm(n)] = to; };
            a("Helvetica,Helvetica Neue,HelveticaNeue,Helvetica LT,Liberation Sans,Arimo,Nimbus Sans,Nimbus Sans L,FreeSans,Albany,Swiss,Swiss 721,MS Sans Serif,ArialMT,Akzidenz Grotesk,Geneva,Univers,TeX Gyre Heros,San Francisco,.SF NS Text,SF Pro Text,SF Pro Display", "Arial");
            a("Arial MT,Arial Unicode MS", "Arial,Segoe UI");
            a("Helvetica Narrow,Helvetica Condensed,Liberation Sans Narrow", "Arial Narrow,Arial");
            a("Times,Times Roman,TimesNewRomanPS,TimesNewRomanPSMT,Liberation Serif,Tinos,Nimbus Roman,Nimbus Roman No9 L,FreeSerif,Thorndale,TeX Gyre Termes,CG Times,Tms Rmn,MS Serif,STIX,STIX Two Text,Computer Modern,CMU Serif,Latin Modern Roman", "Times New Roman");
            a("Courier,CourierNewPS,CourierNewPSMT,CourierStd,Liberation Mono,Cousine,Nimbus Mono,Nimbus Mono L,FreeMono,Cumberland,TeX Gyre Cursor", "Courier New");
            a("Aptos,Aptos Narrow,Aptos Display,Aptos Light,Aptos SemiBold,Carlito,Lato,Myriad,Myriad Pro,Gill Sans Nova,Bierstadt,Grandview,Seaford,Skeena,Tenorite", "Calibri,Segoe UI,Arial");
            a("Aptos Serif", "Cambria,Times New Roman"); a("Aptos Mono", "Consolas,Courier New");
            a("Caladea", "Cambria,Times New Roman"); a("Cambria", "Times New Roman"); a("Calibri,Calibri Light,Candara,Corbel", "Calibri,Segoe UI,Arial");
            a("Roboto,Open Sans,Noto Sans,Source Sans Pro,Source Sans 3,Inter,Montserrat,Poppins,Nunito,Raleway,Ubuntu,Oxygen,Cantarell,Google Sans,Product Sans,Work Sans,DM Sans,Segoe UI Variable,Segoe UI Variable Text,Segoe UI Variable Display,Proxima Nova,Gotham,Avenir,Avenir Next,Frutiger,Lucida Grande,Droid Sans,PT Sans,Fira Sans,IBM Plex Sans,system-ui,Franklin Gothic Book", "Segoe UI,Arial");
            a("DejaVu Sans,Bitstream Vera Sans,Tahoma,Verdana", "Verdana,Segoe UI,Arial");
            a("DejaVu Serif,Bitstream Vera Serif", "Georgia,Times New Roman");
            a("DejaVu Sans Mono,Bitstream Vera Sans Mono,Menlo,Monaco,SF Mono,Roboto Mono,Source Code Pro,Fira Code,Fira Mono,Cascadia Code,Cascadia Mono,Ubuntu Mono,Lucida Console,Inconsolata,JetBrains Mono,IBM Plex Mono,Letter Gothic,Andale Mono", "Consolas,Courier New");
            a("Garamond,EB Garamond,Adobe Garamond,Adobe Garamond Pro,Minion,Minion Pro,Palatino,Palatino LT,Book Antiqua,Bookman Old Style,Century Schoolbook,New Century Schoolbook,Baskerville,Caslon,Goudy Old Style,Perpetua,Sabon,Bembo,Hoefler Text,Merriweather,Lora,Playfair Display,PT Serif,Noto Serif,Source Serif Pro,Libre Baskerville,Crimson Text", "Palatino Linotype,Georgia,Times New Roman");
            a("Century Gothic,Futura,Futura Std,ITC Avant Garde Gothic,Avant Garde,Tw Cen MT,Gill Sans,Gill Sans MT,Trebuchet MS,Optima", "Trebuchet MS,Segoe UI,Arial");
            a("Comic Sans,Comic Neue,Chalkboard,Marker Felt", "Comic Sans MS"); a("Impact,Anton,Bebas Neue,Haettenschweiler,Oswald", "Impact,Arial Black,Arial");
            a("Brush Script MT,Lucida Handwriting,Monotype Corsiva,Zapf Chancery,Edwardian Script ITC,Freestyle Script,Vivaldi", "Segoe Script,Gabriola,Segoe Print");
            a("Wingdings 2,Wingdings 3,Webdings,ZapfDingbats,Zapf Dingbats,OpenSymbol,StarSymbol", "Segoe UI Symbol");
            a("Symbol", "Segoe UI Symbol"); a("Wingdings", "Segoe UI Symbol");
            a("Apple Color Emoji,Noto Color Emoji,Twemoji", "Segoe UI Emoji,Segoe UI Symbol");
            a("SimSun,\u5B8B\u4F53,NSimSun,Songti SC,STSong,FangSong,\u4EFF\u5B8B,KaiTi,\u6977\u4F53,Noto Serif CJK SC,Source Han Serif SC,STFangsong,STKaiti", "SimSun,NSimSun,Microsoft YaHei,MS Gothic");
            a("SimHei,\u9ED1\u4F53,Heiti SC,PingFang SC,STHeiti,DengXian,\u7B49\u7EBF,\u5FAE\u8F6F\u96C5\u9ED1,Noto Sans CJK SC,Source Han Sans SC,Noto Sans SC", "Microsoft YaHei,SimSun,MS Gothic");
            a("PMingLiU,MingLiU,\u65B0\u7D30\u660E\u9AD4,\u7D30\u660E\u9AD4,DFKai-SB,\u6A19\u6977\u9AD4,PingFang TC,Heiti TC,\u5FAE\u8EDF\u6B63\u9ED1\u9AD4,Noto Sans TC", "Microsoft JhengHei,MingLiU-ExtB,SimSun");
            a("MS Mincho,MS PMincho,\uFF2D\uFF33 \u660E\u671D,\uFF2D\uFF33 \uFF30\u660E\u671D,Yu Mincho,\u6E38\u660E\u671D,Hiragino Mincho ProN,Ryumin-Light,HeiseiMin-W3,KozMinPr6N-Regular,KozMinPro-Regular,Noto Serif JP,Noto Serif CJK JP", "Yu Mincho,MS Mincho,MS PMincho,MS Gothic,Yu Gothic");
            a("MS Gothic,MS PGothic,\uFF2D\uFF33 \u30B4\u30B7\u30C3\u30AF,\uFF2D\uFF33 \uFF30\u30B4\u30B7\u30C3\u30AF,Yu Gothic,\u6E38\u30B4\u30B7\u30C3\u30AF,Meiryo,\u30E1\u30A4\u30EA\u30AA,Hiragino Sans,Hiragino Kaku Gothic ProN,GothicBBB-Medium,HeiseiKakuGo-W5,KozGoPr6N-Medium,Noto Sans JP,Noto Sans CJK JP,Osaka", "MS Gothic,MS PGothic,Yu Gothic,Meiryo");
            a("Batang,\uBC14\uD0D5,BatangChe,Gungsuh,HYSMyeongJo-Medium,HY\uC2E0\uBA85\uC870,\uD55C\uCEF4\uBC14\uD0D5,Nanum Myeongjo,Noto Serif KR", "Batang,Malgun Gothic");
            a("Gulim,\uAD74\uB9BC,Dotum,\uB3CB\uC6C0,DotumChe,HYGoThic-Medium,\uB9D1\uC740 \uACE0\uB515,Nanum Gothic,Apple SD Gothic Neo,Noto Sans KR", "Malgun Gothic,Gulim");
            return d;
        }

        static FontFace Best(List<FontFace> l, bool bold, bool italic)
        {
            FontFace best = null; int score = int.MaxValue;
            foreach (FontFace f in l)
            {
                int w = bold ? 700 : 400, s = Math.Abs(f.Weight - w) + (f.Italic != italic ? 1500 : 0) + (f.Bold != bold ? 200 : 0);
                if (s < score) { score = s; best = f; }
            }
            return best;
        }

        static bool Try(string key, bool bold, bool italic, out FontMatch m)
        {
            m = new FontMatch();
            List<FontFace> l;
            if (byFamily.TryGetValue(key, out l)) m.Face = Best(l, bold, italic);
            else { FontFace f; if (byFull.TryGetValue(key, out f)) m.Face = f; }
            if (m.Face == null) return false;
            m.FakeBold = bold && !m.Face.Bold && m.Face.Weight < 600;
            m.FakeItalic = italic && !m.Face.Italic;
            m.Exact = true;
            return true;
        }

        public static bool Installed(string family) { Wait(); FontMatch m; return family != null && Try(Norm(family), false, false, out m); }

        /// <summary>Whether the font is installed or a good replacement for it is known.</summary>
        public static bool Known(string family) { return Installed(family) || family != null && alias.ContainsKey(Norm(family)); }

        /// <summary>Exact family or full name only. False when it is not installed.</summary>
        public static bool TryFind(string family, bool bold, bool italic, out FontMatch m)
        {
            Wait();
            m = new FontMatch();
            return !string.IsNullOrEmpty(family) && Try(Norm(family), bold, italic, out m);
        }

        public static FontFace ByPostScript(string name)
        {
            Wait();
            FontFace f;
            return name != null && byFull.TryGetValue(Norm(name), out f) ? f : null;
        }

        /// <summary>Best face for a family name, falling back to a similar installed family.</summary>
        public static FontMatch Find(string family, bool bold, bool italic)
        {
            Wait();
            FontMatch m;
            if (!string.IsNullOrEmpty(family))
            {
                string k = Norm(family);
                if (Try(k, bold, italic, out m)) return m;
                string to;
                if (alias.TryGetValue(k, out to) && FirstOf(to, bold, italic, out m)) return m;
                // "Family Light", "Family Condensed Bold" and the like: retry without the trailing words.
                string s = family.Trim();
                int sp;
                while ((sp = Math.Max(s.LastIndexOf(' '), s.LastIndexOf('-'))) > 0)
                {
                    string tail = Norm(s.Substring(sp + 1)); s = s.Substring(0, sp).Trim();
                    bool b = bold || tail.Contains("bold") || tail == "black" || tail == "heavy", i = italic || tail.Contains("italic") || tail.Contains("oblique");
                    if (Try(Norm(s), b, i, out m)) { m.Exact = false; return m; }
                    if (alias.TryGetValue(Norm(s), out to) && FirstOf(to, b, i, out m)) return m;
                }
            }
            if (FirstOf("Segoe UI,Arial,Tahoma,Verdana,Times New Roman", bold, italic, out m)) return m;
            m = new FontMatch { Face = faces.Count > 0 ? faces[0] : null };
            return m;
        }

        static bool FirstOf(string list, bool bold, bool italic, out FontMatch m)
        {
            foreach (string n in list.Split(',')) if (Try(Norm(n), bold, italic, out m)) { m.Exact = false; return true; }
            m = new FontMatch();
            return false;
        }

        // ------------------------------------------------------------------ fallback by character

        static readonly string[] FallbackOrder =
        {
            "Segoe UI", "Arial", "Segoe UI Symbol", "Cambria Math", "MS Gothic", "Yu Gothic", "Meiryo", "Microsoft YaHei", "SimSun", "Microsoft JhengHei", "Malgun Gothic", "Nirmala UI", "Leelawadee UI", "Ebrima", "Gadugi",
            "Segoe UI Historic", "Segoe UI Emoji", "Myanmar Text", "Microsoft Himalaya", "Mongolian Baiti", "Microsoft Yi Baiti", "Javanese Text", "Sylfaen", "MV Boli", "SimSun-ExtB", "MingLiU-ExtB", "Times New Roman", "Arial Unicode MS"
        };
        static readonly Dictionary<int, FontFace> charCache = new Dictionary<int, FontFace>();

        /// <summary>An installed font that has a glyph for the character, or null. The hint names a preferred East Asian font.</summary>
        public static FontFace ForChar(int cp, string hint)
        {
            Wait();
            FontMatch m;
            if (hint != null && Try(Norm(hint), false, false, out m) && m.Face.Font != null && m.Face.Font.GlyphForChar(cp) != 0) return m.Face;
            lock (charCache)
            {
                FontFace f;
                if (charCache.TryGetValue(cp, out f)) return f;
                foreach (string n in FallbackOrder)
                    if (Try(Norm(n), false, false, out m) && m.Face.Font != null && m.Face.Font.GlyphForChar(cp) != 0) { f = m.Face; break; }
                charCache[cp] = f;
                return f;
            }
        }
    }

    /// <summary>Folders used by the program.</summary>
    static class AppPaths
    {
        public static string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TriView");
    }
}
