using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TriView.Tests
{
    static partial class Tool
    {
        static Document Open(string file)
        {
            Fault.Seen = delegate(Exception x) { Console.WriteLine("  FAULT " + x.GetType().Name + ": " + x.Message + "\n" + string.Join("\n", x.StackTrace.Split('\n'), 0, Math.Min(4, x.StackTrace.Split('\n').Length))); };
            return Opener.Open(File.ReadAllBytes(file), null, null, null);
        }

        /// <summary>Renders Word documents and presentations: office in.docx outprefix scale [from-to]</summary>
        static int Office(string file, string prefix, double scale, string range)
        {
            var sw = Stopwatch.StartNew(); SystemFonts.Start();
            using (Document d = Open(file))
            {
                Console.WriteLine(Path.GetFileName(file) + ": " + d.PageCount + " pages, opened in " + sw.ElapsedMilliseconds + " ms" + (d.Notes.Count > 0 ? " [" + string.Join("; ", d.Notes) + "]" : ""));
                string[] r = range.Split('-'); int from = int.Parse(r[0]) - 1, to = r.Length > 1 ? int.Parse(r[1]) : from + 1;
                for (int i = from; i < Math.Min(to, d.PageCount); i++)
                {
                    PageSize z = d.GetPageSize(i); sw.Restart(); Drawing g = d.GetDrawing(i); long t0 = sw.ElapsedMilliseconds; SaveNode(g, z.W, z.H, scale, prefix + "_" + (i + 1) + ".png");
                    Console.WriteLine("  page " + (i + 1) + ": " + z.W.ToString("0") + "x" + z.H.ToString("0") + " built " + t0 + " ms, drawn " + (sw.ElapsedMilliseconds - t0) + " ms");
                }
            }
            return 0;
        }

        static int OfficeText(string file)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            using (Document d = Open(file))
            {
                for (int i = 0; i < d.PageCount; i++)
                {
                    Console.WriteLine("--- page " + d.GetPageLabel(i)); Console.WriteLine(d.GetText(i).Text); string n = d.GetNotes(i); if (n != null) Console.WriteLine("  notes: " + n);
                    foreach (LinkArea l in d.GetLinks(i)) Console.WriteLine("  link " + l.X.ToString("0") + "," + l.Y.ToString("0") + " " + l.W.ToString("0") + "x" + l.H.ToString("0") + " -> " + (l.Target.Uri ?? "page " + (l.Target.Page + 1) + " y=" + l.Target.Y.ToString("0")));
                }
                Dump(d.Outline, 1);
            }
            return 0;
        }
    }
}
