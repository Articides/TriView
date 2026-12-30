using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace TriView.Word
{
    /// <summary>Character formatting as collected from styles and direct formatting.</summary>
    sealed class RunProps
    {
        // Properties that styles switch on and off again: bold inside a bold style becomes normal.
        public const int Bold = 0, Italic = 1, Caps = 2, SmallCaps = 3, Strike = 4, DoubleStrike = 5, Emboss = 6, Imprint = 7, Outline = 8, Shadow = 9, Vanish = 10, BoldCs = 11, ItalicCs = 12, ToggleCount = 13;
        static readonly Dictionary<string, int> toggles = new Dictionary<string, int>
        {
            { "w:b", Bold }, { "w:i", Italic }, { "w:caps", Caps }, { "w:smallCaps", SmallCaps }, { "w:strike", Strike }, { "w:dstrike", DoubleStrike }, { "w:emboss", Emboss }, { "w:imprint", Imprint },
            { "w:outline", Outline }, { "w:shadow", Shadow }, { "w:vanish", Vanish }, { "w:bCs", BoldCs }, { "w:iCs", ItalicCs }
        };

        public bool[] T = new bool[ToggleCount];
        public string Ascii, HAnsi, EastAsia, Complex; public string AsciiTheme, HAnsiTheme, EastAsiaTheme, ComplexTheme; public bool HintEastAsia, HintComplex;
        public double Size = 10, SizeCs = 10;                 // points
        public El Color, Highlight, Underline, Border, Shade, TextFill, TextOutline, W14Shadow;
        public double Spacing, Position, Scale = 1, Kern;
        public string Align, Emphasis, Lang, LangEa, LangCs;
        public bool Rtl, Cs, SpecVanish, WebHidden, SnapToGrid = true, OMath;
        public double FitWidth; public int FitId;

        public RunProps Clone() { var r = (RunProps)MemberwiseClone(); r.T = (bool[])T.Clone(); return r; }

        static bool On(El e) { return e.Bool("w:val", true); }

        /// <summary>Applies direct formatting.</summary>
        public void Apply(El rPr)
        {
            if (rPr == null) return;
            foreach (El e in rPr.Kids) { int t; if (toggles.TryGetValue(e.Name, out t)) T[t] = On(e); else One(e); }
        }

        /// <summary>Applies one style: a chain of definitions, the most general one first.</summary>
        public void ApplyStyle(List<El> chain)
        {
            var on = new bool[ToggleCount];
            foreach (El rPr in chain)
                foreach (El e in rPr.Kids) { int t; if (toggles.TryGetValue(e.Name, out t)) on[t] = On(e); else One(e); }
            for (int i = 0; i < ToggleCount; i++) T[i] ^= on[i];
        }

        void One(El e)
        {
            switch (e.Name)
            {
                case "w:rFonts":
                    Font(e, "w:ascii", "w:asciiTheme", ref Ascii, ref AsciiTheme); Font(e, "w:hAnsi", "w:hAnsiTheme", ref HAnsi, ref HAnsiTheme);
                    Font(e, "w:eastAsia", "w:eastAsiaTheme", ref EastAsia, ref EastAsiaTheme); Font(e, "w:cs", "w:cstheme", ref Complex, ref ComplexTheme);
                    if (e.Has("w:hint")) { HintEastAsia = e.A("w:hint") == "eastAsia"; HintComplex = e.A("w:hint") == "cs"; }
                    break;
                case "w:sz": Size = Math.Max(0.5, Num.Length(e.A("w:val"), 0.5, Size * 2 * 0.5)); if (HasUnit(e.A("w:val"))) Size *= 0.75; break;
                case "w:szCs": SizeCs = Math.Max(0.5, Num.Length(e.A("w:val"), 0.5, SizeCs)); if (HasUnit(e.A("w:val"))) SizeCs *= 0.75; break;
                case "w:color": Color = e; break;
                case "w:highlight": Highlight = e; break;
                case "w:u": Underline = e; break;
                case "w:bdr": Border = e; break;
                case "w:shd": Shade = e; break;
                case "w:spacing": Spacing = Num.Length(e.A("w:val"), Num.Twip, 0); break;
                case "w:position": Position = Num.Length(e.A("w:val"), 96.0 / 144, 0); break;
                case "w:w": { string v = e.A("w:val"); if (v != null) Scale = Math.Max(0.01, Math.Min(6, Num.Parse(v.TrimEnd('%'), 100) / 100)); break; }
                case "w:kern": Kern = Num.Length(e.A("w:val"), 0.5, 0); break;
                case "w:vertAlign": Align = e.A("w:val"); break;
                case "w:em": Emphasis = e.A("w:val"); break;
                case "w:lang": if (e.Has("w:val")) Lang = e.A("w:val"); if (e.Has("w:eastAsia")) LangEa = e.A("w:eastAsia"); if (e.Has("w:bidi")) LangCs = e.A("w:bidi"); break;
                case "w:rtl": Rtl = On(e); break;
                case "w:cs": Cs = On(e); break;
                case "w:specVanish": SpecVanish = On(e); break;
                case "w:webHidden": WebHidden = On(e); break;
                case "w:snapToGrid": SnapToGrid = On(e); break;
                case "w:oMath": OMath = On(e); break;
                case "w:fitText": FitWidth = Num.Length(e.A("w:val"), Num.Twip, 0); FitId = e.Int("w:id", 0); break;
                case "w14:textFill": TextFill = e; break;
                case "w14:textOutline": TextOutline = e; break;
                case "w14:shadow": W14Shadow = e; break;
            }
        }

        static bool HasUnit(string s) { return !string.IsNullOrEmpty(s) && char.IsLetter(s[s.Length - 1]); }

        static void Font(El e, string name, string theme, ref string font, ref string fontTheme)
        {
            if (e.Has(theme)) { fontTheme = e.A(theme); if (e.Has(name)) font = e.A(name); }
            else if (e.Has(name)) { font = e.A(name); fontTheme = null; }
        }
    }

    /// <summary>Paragraph formatting. Lengths are DIP.</summary>
    sealed class ParaProps
    {
        public string StyleId; public bool KeepNext, KeepLines, PageBreakBefore, WidowControl = true, Contextual, Bidi, SnapToGrid = true, Kinsoku = true, WordWrap = true, HangPunctuation = true, SpaceLatin = true, SpaceDigits = true, MirrorIndents, NoLineNumbers;
        public double Before, After, Line = 240, BeforeLines, AfterLines; public string LineRule = "auto"; public bool BeforeAuto, AfterAuto;
        public double Left, Right, First; public double LeftChars, RightChars, FirstChars;
        public List<TabStop> Tabs = new List<TabStop>();
        public El Top, Bottom, LeftBorder, RightBorder, Between, Bar, Shade, Frame;
        public string Jc = "left", TextDirection, TextAlignment;
        public int Outline = 9; public int NumId, Level;

        public ParaProps Clone() { var p = (ParaProps)MemberwiseClone(); p.Tabs = new List<TabStop>(Tabs); return p; }

        static bool On(El e) { return e.Bool("w:val", true); }

        public void Apply(El pPr)
        {
            if (pPr == null) return;
            foreach (El e in pPr.Kids)
                switch (e.Name)
                {
                    case "w:keepNext": KeepNext = On(e); break;
                    case "w:keepLines": KeepLines = On(e); break;
                    case "w:pageBreakBefore": PageBreakBefore = On(e); break;
                    case "w:widowControl": WidowControl = On(e); break;
                    case "w:contextualSpacing": Contextual = On(e); break;
                    case "w:bidi": Bidi = On(e); break;
                    case "w:snapToGrid": SnapToGrid = On(e); break;
                    case "w:kinsoku": Kinsoku = On(e); break;
                    case "w:wordWrap": WordWrap = On(e); break;
                    case "w:overflowPunct": HangPunctuation = On(e); break;
                    case "w:autoSpaceDE": SpaceLatin = On(e); break;
                    case "w:autoSpaceDN": SpaceDigits = On(e); break;
                    case "w:mirrorIndents": MirrorIndents = On(e); break;
                    case "w:suppressLineNumbers": NoLineNumbers = On(e); break;
                    case "w:spacing":
                        if (e.Has("w:before")) { Before = Num.Length(e.A("w:before"), Num.Twip, 0); if (!e.Has("w:beforeAutospacing")) BeforeAuto = false; if (!e.Has("w:beforeLines")) BeforeLines = 0; }
                        if (e.Has("w:after")) { After = Num.Length(e.A("w:after"), Num.Twip, 0); if (!e.Has("w:afterAutospacing")) AfterAuto = false; if (!e.Has("w:afterLines")) AfterLines = 0; }
                        if (e.Has("w:beforeLines")) BeforeLines = e.Dbl("w:beforeLines", 0) / 100;
                        if (e.Has("w:afterLines")) AfterLines = e.Dbl("w:afterLines", 0) / 100;
                        if (e.Has("w:beforeAutospacing")) BeforeAuto = e.Bool("w:beforeAutospacing", false);
                        if (e.Has("w:afterAutospacing")) AfterAuto = e.Bool("w:afterAutospacing", false);
                        if (e.Has("w:lineRule")) LineRule = e.A("w:lineRule"); else if (e.Has("w:line")) LineRule = "auto";
                        if (e.Has("w:line")) { string v = e.A("w:line"); double d; Line = Num.TryParse(v, out d) ? d : Num.Length(v, 1, 16) * 15; }
                        break;
                    case "w:ind":
                        if (e.Has("w:left") || e.Has("w:start")) { Left = Num.Length(e.A("w:start") ?? e.A("w:left"), Num.Twip, 0); if (!e.Has("w:leftChars") && !e.Has("w:startChars")) LeftChars = 0; }
                        if (e.Has("w:right") || e.Has("w:end")) { Right = Num.Length(e.A("w:end") ?? e.A("w:right"), Num.Twip, 0); if (!e.Has("w:rightChars") && !e.Has("w:endChars")) RightChars = 0; }
                        if (e.Has("w:hanging")) { First = -Num.Length(e.A("w:hanging"), Num.Twip, 0); if (!e.Has("w:hangingChars")) FirstChars = 0; }
                        else if (e.Has("w:firstLine")) { First = Num.Length(e.A("w:firstLine"), Num.Twip, 0); if (!e.Has("w:firstLineChars")) FirstChars = 0; }
                        if (e.Has("w:leftChars") || e.Has("w:startChars")) LeftChars = Num.Parse(e.A("w:startChars") ?? e.A("w:leftChars"), 0) / 100;
                        if (e.Has("w:rightChars") || e.Has("w:endChars")) RightChars = Num.Parse(e.A("w:endChars") ?? e.A("w:rightChars"), 0) / 100;
                        if (e.Has("w:hangingChars")) FirstChars = -e.Dbl("w:hangingChars", 0) / 100; else if (e.Has("w:firstLineChars")) FirstChars = e.Dbl("w:firstLineChars", 0) / 100;
                        break;
                    case "w:tabs":
                        foreach (El t in e.Ks("w:tab"))
                        {
                            double pos = Num.Length(t.A("w:pos"), Num.Twip, 0); string v = t.A("w:val", "left");
                            Tabs.RemoveAll(delegate(TabStop s) { return Math.Abs(s.Pos - pos) < 0.05; });
                            if (v == "clear") continue;
                            string l = t.A("w:leader", "none");
                            Tabs.Add(new TabStop
                            {
                                Pos = pos, Align = v == "center" ? TabAlign.Center : v == "right" || v == "end" ? TabAlign.Right : v == "decimal" ? TabAlign.Decimal : v == "bar" ? TabAlign.Bar : TabAlign.Left,
                                Leader = l == "dot" ? '.' : l == "hyphen" ? '-' : l == "underscore" || l == "heavy" ? '_' : l == "middleDot" ? '\u00B7' : '\0'
                            });
                        }
                        break;
                    case "w:pBdr":
                        foreach (El b in e.Kids)
                            switch (b.Name)
                            {
                                case "w:top": Top = b; break; case "w:bottom": Bottom = b; break; case "w:between": Between = b; break; case "w:bar": Bar = b; break;
                                case "w:left": case "w:start": LeftBorder = b; break; case "w:right": case "w:end": RightBorder = b; break;
                            }
                        break;
                    case "w:shd": Shade = e; break;
                    case "w:framePr": Frame = e; break;
                    case "w:jc": Jc = e.A("w:val", "left"); break;
                    case "w:textDirection": TextDirection = e.A("w:val"); break;
                    case "w:textAlignment": TextAlignment = e.A("w:val"); break;
                    case "w:outlineLvl": Outline = e.Int("w:val", 9); break;
                    case "w:numPr":
                        if (e.K("w:numId") != null) NumId = e.K("w:numId").Int("w:val", 0);
                        if (e.K("w:ilvl") != null) Level = Math.Max(0, Math.Min(8, e.K("w:ilvl").Int("w:val", 0)));
                        break;
                }
        }
    }

    sealed class Style
    {
        public string Id, Type, Name = "", BasedOn; public El E; public bool Default;
        public El PPr, RPr, TblPr, TrPr, TcPr; public Dictionary<string, El> Conditional = new Dictionary<string, El>();
        internal List<Style> chain;
    }

    sealed class Styles
    {
        readonly Dictionary<string, Style> byId = new Dictionary<string, Style>();
        public El DefaultRun, DefaultPara; public Style DefaultParagraph, DefaultTable, DefaultCharacter;

        public Styles(El root)
        {
            if (root == null) return;
            El d = root.K("w:docDefaults");
            if (d != null) { DefaultRun = d.Path("w:rPrDefault", "w:rPr"); DefaultPara = d.Path("w:pPrDefault", "w:pPr"); }
            foreach (El e in root.Ks("w:style"))
            {
                var s = new Style { Id = e.A("w:styleId", ""), Type = e.A("w:type", "paragraph"), E = e, Default = e.Bool("w:default", false) };
                foreach (El k in e.Kids)
                    switch (k.Name)
                    {
                        case "w:name": s.Name = k.A("w:val", ""); break; case "w:basedOn": s.BasedOn = k.A("w:val"); break;
                        case "w:pPr": s.PPr = k; break; case "w:rPr": s.RPr = k; break; case "w:tblPr": s.TblPr = k; break; case "w:trPr": s.TrPr = k; break; case "w:tcPr": s.TcPr = k; break;
                        case "w:tblStylePr": s.Conditional[k.A("w:type", "")] = k; break;
                    }
                byId[s.Id] = s;
                if (!s.Default) continue;
                if (s.Type == "paragraph") DefaultParagraph = s; else if (s.Type == "table") DefaultTable = s; else if (s.Type == "character") DefaultCharacter = s;
            }
        }

        public Style Get(string id, string type)
        {
            Style s;
            return id != null && byId.TryGetValue(id, out s) && s.Type == type ? s : null;
        }

        /// <summary>The style and everything it is based on, the most general one first.</summary>
        public List<Style> Chain(Style s)
        {
            if (s.chain != null) return s.chain;
            var l = new List<Style>(); Style c = s;
            while (c != null && !l.Contains(c)) { l.Insert(0, c); c = c.BasedOn == null ? null : Get(c.BasedOn, s.Type); }
            return s.chain = l;
        }

        public List<El> RunChain(Style s)
        {
            var l = new List<El>(); foreach (Style c in Chain(s)) if (c.RPr != null) l.Add(c.RPr);
            return l;
        }
    }

    sealed class NumLevel
    {
        public int Start = 1, Restart = -1, Index; public string Format = "decimal", Text = "", Suffix = "tab", Jc = "left", PStyle; public El PPr, RPr; public bool Legal; public string PicBullet;
    }

    sealed class NumList
    {
        public int Id; public string AbstractId; public NumLevel[] Levels = new NumLevel[9]; public bool[] StartOverride = new bool[9]; public int[] StartValue = new int[9];
    }

    /// <summary>Lists and their counters.</summary>
    sealed class Numbering
    {
        readonly Dictionary<int, NumList> lists = new Dictionary<int, NumList>();
        readonly Dictionary<string, El> abstracts = new Dictionary<string, El>();
        public readonly Dictionary<string, El> Pictures = new Dictionary<string, El>();
        Dictionary<string, int[]> counters = new Dictionary<string, int[]>(); HashSet<string> started = new HashSet<string>();

        public Numbering(El root, Styles styles)
        {
            if (root == null) return;
            foreach (El e in root.Ks("w:numPicBullet")) Pictures[e.A("w:numPicBulletId", "")] = e;
            foreach (El e in root.Ks("w:abstractNum")) abstracts[e.A("w:abstractNumId", "")] = e;
            foreach (El e in root.Ks("w:num"))
            {
                int id = e.Int("w:numId", 0); El a = e.K("w:abstractNumId"); if (a == null) continue;
                var n = new NumList { Id = id, AbstractId = a.A("w:val", "") };
                El ab = Find(root, n.AbstractId, styles, 0); if (ab == null) continue;
                n.AbstractId = ab.A("w:abstractNumId", "");
                foreach (El l in ab.Ks("w:lvl")) Read(n, l);
                foreach (El o in e.Ks("w:lvlOverride"))
                {
                    int i = o.Int("w:ilvl", 0); if (i < 0 || i > 8) continue;
                    if (o.K("w:lvl") != null) Read(n, o.K("w:lvl"));
                    if (o.K("w:startOverride") != null) { n.StartOverride[i] = true; n.StartValue[i] = o.K("w:startOverride").Int("w:val", 1); }
                }
                lists[id] = n;
            }
        }

        El Find(El root, string id, Styles styles, int depth)
        {
            El a; if (!abstracts.TryGetValue(id, out a)) return null;
            El link = a.K("w:numStyleLink");
            if (link == null || depth > 5) return a;
            // The list is defined by a style; look for the definition that belongs to it.
            string style = link.A("w:val");
            foreach (El b in abstracts.Values) if (b.K("w:styleLink") != null && b.K("w:styleLink").A("w:val") == style) return b;
            Style s = styles.Get(style, "numbering"); El num = s == null || s.PPr == null ? null : s.PPr.Path("w:numPr", "w:numId");
            if (num != null) foreach (El e in root.Ks("w:num")) if (e.A("w:numId") == num.A("w:val") && e.K("w:abstractNumId") != null && e.K("w:abstractNumId").A("w:val") != id) return Find(root, e.K("w:abstractNumId").A("w:val", ""), styles, depth + 1);
            return a;
        }

        static void Read(NumList n, El l)
        {
            int i = l.Int("w:ilvl", 0); if (i < 0 || i > 8) return;
            var v = new NumLevel { Index = i };
            foreach (El k in l.Kids)
                switch (k.Name)
                {
                    case "w:start": v.Start = k.Int("w:val", 1); break;
                    case "w:numFmt": v.Format = k.A("w:val", "decimal"); if (v.Format == "custom") v.Format = k.A("w:format", "decimal"); break;
                    case "w:lvlRestart": v.Restart = k.Int("w:val", -1); break;
                    case "w:pStyle": v.PStyle = k.A("w:val"); break;
                    case "w:isLgl": v.Legal = k.Bool("w:val", true); break;
                    case "w:suff": v.Suffix = k.A("w:val", "tab"); break;
                    case "w:lvlText": v.Text = k.A("w:val", ""); break;
                    case "w:lvlPicBulletId": v.PicBullet = k.A("w:val"); break;
                    case "w:lvlJc": v.Jc = k.A("w:val", "left"); break;
                    case "w:pPr": v.PPr = k; break;
                    case "w:rPr": v.RPr = k; break;
                }
            n.Levels[i] = v;
        }

        public NumList Get(int id) { NumList n; return id > 0 && lists.TryGetValue(id, out n) ? n : null; }

        public NumLevel Level(int id, int level) { NumList n = Get(id); return n == null ? null : n.Levels[level]; }

        /// <summary>Level that a paragraph style is attached to.</summary>
        public int LevelOfStyle(int id, string style, int fallback)
        {
            NumList n = Get(id);
            if (n != null && style != null) for (int i = 0; i < 9; i++) if (n.Levels[i] != null && n.Levels[i].PStyle == style) return i;
            return fallback;
        }

        /// <summary>Counts one more item and returns the text of its label.</summary>
        public string Next(int id, int level, out NumLevel lv)
        {
            NumList n = Get(id); lv = n == null ? null : n.Levels[level];
            if (lv == null) return "";
            int[] c;
            if (!counters.TryGetValue(n.AbstractId, out c)) { c = new int[9]; for (int i = 0; i < 9; i++) c[i] = int.MinValue; counters[n.AbstractId] = c; } else counters[n.AbstractId] = c = (int[])c.Clone();
            string key = n.Id + "/" + level;
            if (n.StartOverride[level] && !started.Contains(key)) { c[level] = n.StartValue[level]; started = new HashSet<string>(started) { key }; }
            else c[level] = c[level] == int.MinValue ? lv.Start : c[level] + 1;
            for (int i = 0; i < level; i++) if (c[i] == int.MinValue) c[i] = n.StartOverride[i] ? n.StartValue[i] : n.Levels[i] == null ? 1 : n.Levels[i].Start;
            for (int i = level + 1; i < 9; i++)
            {
                NumLevel x = n.Levels[i]; int r = x == null ? -1 : x.Restart;
                if (r == 0 || r > 0 && level + 1 > r) continue;         // never restarts, or only after a higher level
                c[i] = int.MinValue;
            }
            if (lv.Format == "bullet" || lv.Format == "none" && lv.Text.IndexOf('%') < 0) return lv.Text;
            var sb = new System.Text.StringBuilder(); string t = lv.Text;
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i] == '%' && i + 1 < t.Length && t[i + 1] >= '1' && t[i + 1] <= '9')
                {
                    int k = t[++i] - '1'; NumLevel q = n.Levels[k];
                    if (q != null && c[k] != int.MinValue) sb.Append(Numerals.Format(c[k], lv.Legal && k != level ? "decimal" : q.Format));
                }
                else sb.Append(t[i]);
            }
            return sb.ToString();
        }

        public struct State { public Dictionary<string, int[]> C; public HashSet<string> S; }
        /// <summary>The counters, for returning to an earlier point of the document.</summary>
        public State Save() { return new State { C = new Dictionary<string, int[]>(counters), S = started }; }
        public void Restore(State s) { counters = new Dictionary<string, int[]>(s.C); started = s.S; }
    }
}
