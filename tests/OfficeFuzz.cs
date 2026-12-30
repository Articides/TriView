using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

namespace TriView.Tests
{
    static partial class Tool
    {
        static readonly string[] odd = { "-1", "0", "1", "999999999", "2147483648", "-2147483649", "99999999999999999999", "1e300", "NaN", "", "abc", "100%", "-50%", "true", "off", "#REF!", "rId1", "auto", "nil", "none", "00000000", "FFFFFF", "0.0001" };

        /// <summary>Opens randomly changed copies of Office files.</summary>
        static int OfficeFuzz(string dir, int seconds, int seed)
        {
            string[] files = Directory.GetFiles(dir, "*.*x"); var rnd = new Random(seed); var clock = Stopwatch.StartNew(); SystemFonts.Start(); var failures = new Dictionary<string, int>(); var noted = new Dictionary<string, int>(); int runs = 0, refused = 0; long slowest = 0; string slow = "";
            Thread main = Thread.CurrentThread; long begun = 0; string what = ""; byte[] data = null;
            var guard = new Thread(() =>
            {
                while (true)
                {
                    Thread.Sleep(500); if (begun == 0 || clock.ElapsedMilliseconds - begun < 20000) continue;
#pragma warning disable 618
                    main.Suspend(); string st; try { st = new StackTrace(main, false).ToString(); } finally { try { main.Resume(); } catch (ThreadStateException) { } }
#pragma warning restore 618
                    string file = Path.Combine(Path.GetTempPath(), "triview_hang_" + seed + Path.GetExtension(what.Split(' ')[0])); File.WriteAllBytes(file, data); Console.WriteLine("seed " + seed + ": HANG in " + what + ", saved " + file + "\n" + string.Join("\n", st.Split('\n').Where(x => x.Contains("TriView")).Take(12))); Console.Out.Flush(); Environment.Exit(3);
                }
            }) { IsBackground = true };
            guard.Start(); Fault.Seen = x => { string k = x.GetType().Name + " " + Where(x); int c; noted.TryGetValue(k, out c); noted[k] = c + 1; }; var packs = files.ToDictionary(f => f, f => Unpack(f));
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                string f = files[rnd.Next(files.Length)]; int one = rnd.Next(); byte[] d = Change(packs[f], new Random(one)); runs++; var sw = Stopwatch.StartNew(); string stage = "open"; what = Path.GetFileName(f) + " #" + one; data = d; begun = clock.ElapsedMilliseconds;
                try
                {
                    using (Document doc = Opener.Open(d, null, null, null))
                    {
                        for (int i = 0; i < Math.Min(3, doc.PageCount); i++)
                        {
                            PageSize z = doc.GetPageSize(i); stage = "drawing"; Drawing g = doc.GetDrawing(i); stage = "for the printer"; if ((runs & 1) == 0) g = TriView.App.Printing.ForPrinter(g); stage = "render"; double k = Math.Min(1, 400 / Math.Max(z.W, z.H)); var v = new DrawingVisual(); using (DrawingContext dc = v.RenderOpen()) { dc.PushTransform(new ScaleTransform(k, k)); dc.DrawDrawing(g); } var b = new RenderTargetBitmap(Math.Max(1, (int)(z.W * k)), Math.Max(1, (int)(z.H * k)), 96, 96, PixelFormats.Pbgra32); b.Render(v);
                            stage = "text"; TextPage t = doc.GetText(i); int n = t.Text.Length; doc.GetLinks(i); doc.GetNotes(i); doc.GetPageLabel(i);
                        }
                        stage = "outline"; int o = doc.Outline.Count;
                    }
                }
                catch (DocumentException) { refused++; }
                catch (Exception e)
                {
                    string key = stage + ": " + e.GetType().Name + " " + Where(e); int c; failures.TryGetValue(key, out c); failures[key] = c + 1; if (c == 0) File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "triview_fuzz_" + failures.Count + "_" + seed + Path.GetExtension(f)), d);
                }
                if (sw.ElapsedMilliseconds > slowest) { slowest = sw.ElapsedMilliseconds; slow = what; if (slowest > 9000) File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "triview_slow_" + seed + Path.GetExtension(f)), d); }
            }
            Console.WriteLine("seed " + seed + ": " + runs + " runs, " + refused + " refused, " + failures.Values.Sum() + " failures, slowest " + slowest + " ms " + slow + ", peak memory " + (Process.GetCurrentProcess().PeakWorkingSet64 >> 20) + " MB");
            foreach (var kv in failures.OrderByDescending(x => x.Value)) Console.WriteLine("  FAILED " + kv.Value + " x " + kv.Key); foreach (var kv in noted.OrderByDescending(x => x.Value).Take(14)) Console.WriteLine("  noted " + kv.Value + " x " + kv.Key); return failures.Count == 0 ? 0 : 1;
        }

        static string Where(Exception e) { return string.Join(" < ", (e.StackTrace ?? "").Split('\n').Where(x => x.Contains("TriView")).Take(3).Select(x => x.Trim().Split('(')[0].Replace("at TriView.", ""))); }

        sealed class Part { public string Name; public byte[] Data; public XDocument Xml; }

        static List<Part> Unpack(string file)
        {
            var r = new List<Part>(); using (var z = new ZipArchive(File.OpenRead(file), ZipArchiveMode.Read)) foreach (ZipArchiveEntry e in z.Entries) { var m = new MemoryStream(); using (Stream s = e.Open()) s.CopyTo(m); var p = new Part { Name = e.FullName, Data = m.ToArray() }; if (p.Name.EndsWith(".xml") || p.Name.EndsWith(".rels") || p.Name.EndsWith(".vml")) try { p.Xml = XDocument.Parse(Encoding.UTF8.GetString(p.Data)); } catch (System.Xml.XmlException) { } r.Add(p); } return r;
        }

        static byte[] Change(List<Part> parts, Random r)
        {
            var changed = new Dictionary<Part, byte[]>(); int n = 1 + r.Next(3);
            for (int i = 0; i < n; i++)
            {
                Part p = parts[r.Next(parts.Count)]; if (r.Next(3) == 0 || p.Xml == null && r.Next(3) > 0) p = parts.Where(q => q.Xml != null).OrderByDescending(q => q.Data.Length).ElementAt(r.Next(Math.Min(4, parts.Count(q => q.Xml != null))));
                if (p.Xml == null || r.Next(25) == 0) { var d = (byte[])p.Data.Clone(); if (d.Length > 0) Damage(d, r); changed[p] = d; continue; }
                var x = new XDocument(p.Xml); int k = 1 + r.Next(8); for (int j = 0; j < k; j++) { List<XElement> all = x.Descendants().ToList(); if (all.Count > 0) Twist(all[r.Next(all.Count)], all, r); } if (x.Root != null) changed[p] = Encoding.UTF8.GetBytes(x.ToString(SaveOptions.DisableFormatting));
            }
            var m = new MemoryStream(); using (var z = new ZipArchive(m, ZipArchiveMode.Create, true)) foreach (Part p in parts) { if (r.Next(300) == 0) continue; byte[] d; if (!changed.TryGetValue(p, out d)) d = p.Data; using (Stream s = z.CreateEntry(p.Name, CompressionLevel.Fastest).Open()) s.Write(d, 0, d.Length); }
            byte[] b = m.ToArray(); if (r.Next(40) == 0) Damage(b, r); return b;
        }

        static void Twist(XElement e, List<XElement> all, Random r)
        {
            switch (r.Next(9))
            {
                case 0: if (e.Parent != null) e.Remove(); break;
                case 1: if (e.Parent != null) e.AddAfterSelf(new XElement(e)); break;
                case 2: { XElement o = all[r.Next(all.Count)]; if (o.Descendants().Count() < 400) e.Add(new XElement(o)); break; }
                case 3: { XElement o = all[r.Next(all.Count)]; if (e.Parent != null && o.Descendants().Count() < 400) e.ReplaceWith(new XElement(o)); break; }
                case 4: if (e.HasAttributes) { List<XAttribute> l = e.Attributes().Where(a => !a.IsNamespaceDeclaration).ToList(); if (l.Count > 0) l[r.Next(l.Count)].Remove(); } break;
                case 5: { XElement o = all[r.Next(all.Count)]; if (o.HasAttributes) { XAttribute a = o.Attributes().ElementAt(r.Next(o.Attributes().Count())); if (!a.IsNamespaceDeclaration) e.SetAttributeValue(a.Name, a.Value); } break; }
                case 6: if (!e.HasElements) e.Value = odd[r.Next(odd.Length)]; break;
                default: { List<XAttribute> l = e.Attributes().Where(q => !q.IsNamespaceDeclaration && q.Name.Namespace != XNamespace.Xml).ToList(); if (l.Count == 0) break; XAttribute a = l[r.Next(l.Count)]; long v; a.Value = long.TryParse(a.Value, out v) && r.Next(2) == 0 ? (r.Next(3) == 0 ? -v : r.Next(2) == 0 ? v * 1000 : v / 100).ToString() : odd[r.Next(odd.Length)]; break; }
            }
        }
    }
}
