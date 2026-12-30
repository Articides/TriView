using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TriView.Tests
{
    /// <summary>Command line access to the engines, used by the test scripts.</summary>
    static partial class Tool
    {
        [STAThread]
        static int Main(string[] a)
        {
            string own = Environment.GetEnvironmentVariable("TRIVIEW_FOLDER"); if (!string.IsNullOrEmpty(own)) AppPaths.Data = App.Settings.Folder = Path.GetFullPath(own);
            try
            {
                switch (a.Length == 0 ? "" : a[0])
                {
                    case "codecs": return Codecs(a[1]);
                    case "glyphs": return Glyphs(a[1], int.Parse(a[2]), a[3], a[4]);
                    case "mq": return Mq();
                    case "fuzz": return Fuzz(a[1], int.Parse(a[2]), int.Parse(a[3]));
                    case "pdf": return PdfRender(a[1], a[2], double.Parse(a[3], CultureInfo.InvariantCulture), a.Length > 4 ? int.Parse(a[4]) : 1000, a.Length > 5 ? a[5] : null);
                    case "para": ParaTest(a[1]); return 0;
                    case "ui": return Ui(a);
                    case "print": return Print(a[1], a[2], a.Length > 3 && a[3] == "cancel", a.Length > 3 && a[3] != "cancel" ? int.Parse(a[3]) : 1000);
                    case "show": return Show(a[1], a[2]);
                    case "menus": return Menus(a[1]);
                    case "printwin": return PrintWin(a[1], a[2], int.Parse(a[3]));
                    case "kept": return Kept(a[1], double.Parse(a[2]), a.Length > 3 ? int.Parse(a[3]) : 0);
                    case "paper": return Paper(a[1]);
                    case "tiles": return Tiles(a[1], int.Parse(a[2]) - 1, double.Parse(a[3]));
                    case "printcheck": return PrintCheck(a[1], a[2], a.Length > 3 ? a[3] : null);
                    case "long": return Long(a[1], a[2]);
                    case "many": return Many(a);
                    case "tabs": return Tabs(a[1], a[2]);
                    case "churn": return Churn(a[1], int.Parse(a[2]), int.Parse(a[3]));
                    case "stack": return Stack(a);
                    case "hands": return Hands(a[1]);
                    case "clip": return Clip(a[1], a[2]);
                    case "select": return SelectTest(a[1]);
                    case "openwith": return OpenWithTest(a[1]);
                    case "look": return LookAt(a);
                    case "locks": return Locks(a[1], a[2]);
                    case "lockfuzz": return LockFuzz(a[1], int.Parse(a[2]), int.Parse(a[3]));
                    case "cover": return Cover(a[1]);
                    case "officefuzz": return OfficeFuzz(a[1], int.Parse(a[2]), int.Parse(a[3]));
                    case "office": return Office(a[1], a[2], double.Parse(a[3], CultureInfo.InvariantCulture), a.Length > 4 ? a[4] : "1-1000");
                    case "breaks":
                        Console.OutputEncoding = new UTF8Encoding(false);
                        for (int q = 0; q < a.Length - 2; q++)
                        {
                            Word.WordDocument.Tightest = double.Parse(a[2 + q], CultureInfo.InvariantCulture); var wd = (Word.WordDocument)Open(a[1]); Console.WriteLine("squeeze " + a[2 + q] + ": " + wd.PageCount + " pages");
                            for (int i = 0; i < wd.PageCount; i++) { string t = wd.GetText(i).Text.Trim(); Console.WriteLine("  " + (i + 1) + ": " + t.Substring(0, Math.Min(60, t.Length)).Replace('\n', '|')); }
                        }
                        return 0;
                    case "items": Console.OutputEncoding = new UTF8Encoding(false); Console.WriteLine(((Word.WordDocument)Open(a[1])).Describe(int.Parse(a[2]) - 1)); return 0;
                    case "officetext": return OfficeText(a[1]);
                    case "pdftext": return PdfText(a[1], a.Length > 2 ? a[2] : null);
                }
                Console.Error.WriteLine("unknown command");
                return 2;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        public static void SavePng(uint[] p, int w, int h, string file)
        {
            BitmapSource b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, p, w * 4);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(b));
            using (FileStream s = File.Create(file)) enc.Save(s);
        }

        /// <summary>Reads "list.txt" (type, input, output, arguments) and decodes every entry.</summary>
        static int Codecs(string dir)
        {
            foreach (string line in File.ReadAllLines(Path.Combine(dir, "list.txt")))
            {
                string[] f = line.Split('\t');
                byte[] d = File.ReadAllBytes(Path.Combine(dir, f[1])), o = null;
                var sw = Stopwatch.StartNew(); string info = "";
                try
                {
                    bool ok = true;
                    switch (f[0])
                    {
                        case "zlib": o = Inflate.Zlib(d, 0, d.Length, out ok); info = "ok=" + ok; break;
                        case "jpeg": { JpegDecoder j = JpegDecoder.Decode(d, -1); o = j.Data; info = j.Width + "x" + j.Height + "x" + j.Components; break; }
                        case "jpx": { JpxDecoder j = JpxDecoder.Decode(d); o = j.Data; info = j.Width + "x" + j.Height + "x" + j.Components + " cs=" + j.ColorSpace + " alpha=" + j.Alpha; break; }
                        case "ccitt": o = CcittDecoder.Decode(d, int.Parse(f[3]), int.Parse(f[4]), int.Parse(f[5]), false, false, true); break;
                        case "lzw": o = Pdf.Filter.Lzw(d, 1); break;
                        case "a85": o = Pdf.Filter.Ascii85(d); break;
                    }
                }
                catch (Exception e) { info = "EXCEPTION " + e.GetType().Name + ": " + e.Message; }
                File.WriteAllBytes(Path.Combine(dir, f[2]), o ?? new byte[0]);
                Console.WriteLine(f[1] + "\t" + sw.ElapsedMilliseconds + " ms\t" + info);
            }
            Console.WriteLine("jbig2 standard tables complete: " + Jbig2Decoder.TablesAreComplete());
            return 0;
        }

        /// <summary>Renders the pages of a PDF: pdf in.pdf outprefix scale [maxpages] [password]</summary>
        static int PdfRender(string file, string prefix, double scale, int max, string password)
        {
            var sw = Stopwatch.StartNew();
            using (var d = new Pdf.PdfDocument(File.ReadAllBytes(file), password))
            {
                Console.WriteLine(Path.GetFileName(file) + ": " + d.PageCount + " pages, opened in " + sw.ElapsedMilliseconds + " ms" + (d.Notes.Count > 0 ? " [" + string.Join("; ", d.Notes) + "]" : ""));
                for (int i = 0; i < Math.Min(max, d.PageCount); i++)
                {
                    PageSize z = d.GetPageSize(i); int w = Math.Max(1, (int)Math.Round(z.W * scale)), h = Math.Max(1, (int)Math.Round(z.H * scale));
                    sw.Restart();
                    Surface s = d.Render(i, Mat.Scale(w / z.W, h / z.H), 0, 0, w, h, null);
                    long ms = sw.ElapsedMilliseconds;
                    SavePng(s.P, w, h, prefix + "_" + (i + 1) + ".png");
                    Console.WriteLine("  page " + (i + 1) + ": " + w + "x" + h + " " + ms + " ms");
                }
            }
            return 0;
        }

        static int PdfText(string file, string password)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            using (var d = new Pdf.PdfDocument(File.ReadAllBytes(file), password))
            {
                for (int i = 0; i < d.PageCount; i++)
                {
                    Console.WriteLine("--- page " + d.GetPageLabel(i)); Console.WriteLine(d.GetText(i).Text);
                    foreach (LinkArea l in d.GetLinks(i)) Console.WriteLine("  link " + l.X.ToString("0") + "," + l.Y.ToString("0") + " " + l.W.ToString("0") + "x" + l.H.ToString("0") + " -> " + (l.Target.Uri ?? "page " + (l.Target.Page + 1) + " y=" + l.Target.Y.ToString("0")));
                }
                Dump(d.Outline, 1);
            }
            return 0;
        }

        static void Dump(List<OutlineItem> l, int depth)
        {
            foreach (OutlineItem o in l) { Console.WriteLine(new string(' ', depth * 2) + "* " + o.Title + (o.Target == null ? "" : " -> " + (o.Target.Uri ?? "page " + (o.Target.Page + 1)))); Dump(o.Children, depth + 1); }
        }

        static int Mq()
        {
            byte[] d = HexBytes("84C73BFCE1A1430402200000410DBB86F4317FFF88FF37471ADB6ADFFFAC"), want = HexBytes("00020051000000C003 52872AAAAAAAAA82C02000FCD79EF6BF7FED904F46A3BF".Replace(" ", ""));
            var mq = new MqDecoder(d, 0, d.Length); var cx = new byte[1];
            bool good = true;
            foreach (byte w in want)
            {
                int v = 0;
                for (int i = 0; i < 8; i++) v = (v << 1) | mq.Decode(cx, 0);
                if (v != w) good = false;
            }
            Console.WriteLine("mq " + (good ? "PASS" : "FAIL"));
            return good ? 0 : 1;
        }

        static byte[] HexBytes(string s) { var r = new byte[s.Length / 2]; for (int i = 0; i < r.Length; i++) r[i] = Convert.ToByte(s.Substring(2 * i, 2), 16); return r; }

        /// <summary>Draws a line of text with the program's own outline reader and rasterizer.</summary>
        static int Glyphs(string font, int face, string text, string png)
        {
            byte[] d = File.ReadAllBytes(font);
            IGlyphSource g; SfntFont sf = null;
            if (d[0] == 1 && d[1] == 0 && d[2] < 10 && d[3] <= 4 && d[2] >= 4) g = new CffFont(d);
            else if (d[0] == '%' || d[0] == 0x80) g = new Type1Font(d);
            else g = sf = new SfntFont(d, face);
            const int W = 1100, H = 260;
            var s = new Surface(0, 0, W, H); s.Clear(0xFFFFFFFF);
            var ras = new Rasterizer(); var flat = new FlatPath();
            var sink = new FillSink { Target = s, Clip = new Clip(0, 0, W, H), Paint = new SolidPaint(0) };
            double y = 60;
            foreach (double size in new[] { 48.0, 24, 14, 11 })
            {
                double x = 10;
                foreach (char c in text)
                {
                    int gid = sf != null ? sf.GlyphForChar(c) : 0;
                    if (sf == null) { string n = null; for (int i = 0; i < 256; i++) if (Encodings.Standard[i] != null && Encodings.NameToCodePoint(Encodings.Standard[i]) == c) { n = Encodings.Standard[i]; break; } gid = n == null ? 0 : Math.Max(0, g.GlyphByName(n)); }
                    flat.Clear();
                    flat.Append(g.Outline(gid), g.GlyphMatrix(gid).Mul(new Mat(size, 0, 0, -size, x, y)), 0.1);
                    ras.Fill(flat, false, 0, 0, W, H, sink);
                    x += Math.Max(0, g.Advance(gid)) * size;
                }
                y += size * 1.6;
            }
            // Stroke samples: caps, joins, dashes.
            var st = new Stroker(); var p = new PathData();
            p.MoveTo(620, 200); p.LineTo(680, 150); p.LineTo(740, 200); p.LineTo(740, 160);
            st.Stroke(p, Mat.Identity, new StrokeStyle { Width = 12, Cap = 1, Join = 1 }, 1, true, flat); ras.Fill(flat, false, 0, 0, W, H, sink);
            st.Stroke(p, Mat.Translate(150, 0), new StrokeStyle { Width = 12, Cap = 0, Join = 0 }, 1, true, flat); ras.Fill(flat, false, 0, 0, W, H, sink);
            st.Stroke(p, Mat.Translate(300, 0), new StrokeStyle { Width = 3, Cap = 2, Join = 2, Dash = new double[] { 10, 6 } }, 1, true, flat); ras.Fill(flat, false, 0, 0, W, H, sink);
            SavePng(s.P, W, H, png);
            return 0;
        }
    }
}
