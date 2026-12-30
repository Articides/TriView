using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace TriView.Tests
{
    static partial class Tool
    {
        /// <summary>Opens randomly damaged copies of PDF files. Only DocumentException is an acceptable failure.</summary>
        static int Fuzz(string dir, int seconds, int seed)
        {
            string[] files = Directory.GetFiles(dir, "*.pdf"); var rnd = new Random(seed); var clock = Stopwatch.StartNew();
            var failures = new Dictionary<string, int>(); int runs = 0, refused = 0; long slowest = 0; string slow = "";
            Thread main = Thread.CurrentThread; long begun = 0; string what = ""; byte[] data = null;
            var guard = new Thread(() =>
            {
                while (true)
                {
                    Thread.Sleep(500);
                    if (begun == 0 || clock.ElapsedMilliseconds - begun < 12000) continue;
#pragma warning disable 618
                    main.Suspend(); string st; try { st = new StackTrace(main, false).ToString(); } finally { try { main.Resume(); } catch (ThreadStateException) { } }
#pragma warning restore 618
                    string file = Path.Combine(Path.GetTempPath(), "triview_hang_" + seed + ".pdf"); File.WriteAllBytes(file, data);
                    Console.WriteLine("seed " + seed + ": HANG in " + what + ", saved " + file + "\n" + string.Join("\n", st.Split('\n').Where(x => x.Contains("TriView")).Take(12)));
                    Console.Out.Flush(); Environment.Exit(3);
                }
            }) { IsBackground = true };
            guard.Start();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                string f = files[rnd.Next(files.Length)]; byte[] d = File.ReadAllBytes(f); int one = rnd.Next();
                Damage(d, new Random(one)); if (rnd.Next(12) == 0) Array.Resize(ref d, rnd.Next(d.Length));
                runs++; var sw = Stopwatch.StartNew(); string stage = "open"; what = Path.GetFileName(f) + " #" + one; data = d; begun = clock.ElapsedMilliseconds;
                try
                {
                    using (var doc = new Pdf.PdfDocument(d, null))
                    {
                        for (int i = 0; i < Math.Min(3, doc.PageCount); i++)
                        {
                            PageSize z = doc.GetPageSize(i); double k = Math.Min(1, 500 / Math.Max(z.W, z.H)); int w = Math.Max(1, (int)(z.W * k)), h = Math.Max(1, (int)(z.H * k));
                            stage = "render"; var t = Stopwatch.StartNew();
                            try { doc.Render(i, Mat.Scale(k, k), 0, 0, w, h, () => t.ElapsedMilliseconds > 4000); } catch (OperationCanceledException) { }
                            if (i == 0) { stage = "print"; uint[] spare = null; double q = Math.Min(1.5, 1200 / Math.Max(1, Math.Max(doc.GetPageSize(i).W, doc.GetPageSize(i).H))); int pw = Math.Max(1, (int)(doc.GetPageSize(i).W * q)), ph = Math.Max(1, (int)(doc.GetPageSize(i).H * q)); if (pw < 3000 && ph < 3000) try { TriView.App.Printing.PrintTile.Part((TriView.Pdf.PdfDocument)doc, i, pw, ph, 0, () => t.ElapsedMilliseconds > 8000, ref spare); } catch (OperationCanceledException) { } }
                            stage = "text"; string s = doc.GetText(i).Text; doc.GetLinks(i);
                        }
                        stage = "outline"; int n = doc.Outline.Count;
                    }
                }
                catch (DocumentException) { refused++; }
                catch (Exception e)
                {
                    string at = (e.StackTrace ?? "").Split('\n').Where(x => x.Contains("TriView")).Select(x => x.Trim()).FirstOrDefault() ?? "";
                    string key = stage + ": " + e.GetType().Name + " " + at; int c; failures.TryGetValue(key, out c); failures[key] = c + 1;
                    if (c == 0) File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "triview_fuzz_" + failures.Count + "_" + seed + ".pdf"), d);
                }
                if (sw.ElapsedMilliseconds > slowest) { slowest = sw.ElapsedMilliseconds; slow = Path.GetFileName(f) + " #" + one; if (slowest > 6000) File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "triview_slow_" + seed + ".pdf"), d); }
            }
            Console.WriteLine("seed " + seed + ": " + runs + " runs, " + refused + " refused, " + failures.Values.Sum() + " failures, slowest " + slowest + " ms " + slow + ", peak memory " + (Process.GetCurrentProcess().PeakWorkingSet64 >> 20) + " MB");
            foreach (var kv in failures.OrderByDescending(x => x.Value)) Console.WriteLine("  " + kv.Value + " x " + kv.Key);
            return failures.Count == 0 ? 0 : 1;
        }

        static void Damage(byte[] d, Random r)
        {
            int n = 1 + r.Next(12);
            for (int i = 0; i < n; i++)
            {
                int p = r.Next(d.Length);
                switch (r.Next(5))
                {
                    case 0: d[p] = (byte)r.Next(256); break;
                    case 1: d[p] ^= (byte)(1 << r.Next(8)); break;
                    case 2: { int len = Math.Min(r.Next(40), d.Length - p), q = r.Next(d.Length - len); Buffer.BlockCopy(d, q, d, p, len); break; }
                    case 3: { while (p < d.Length && (d[p] < '0' || d[p] > '9')) p++; if (p < d.Length) d[p] = (byte)('0' + r.Next(10)); break; }
                    default: { byte[] w = System.Text.Encoding.ASCII.GetBytes(new[] { "-1", "99999999", "null", "<<", ">>", "[", "]", " R", "0 0 R", "1 0 R", "/", "(", ")" }[r.Next(13)]); for (int k = 0; k < w.Length && p + k < d.Length; k++) d[p + k] = w[k]; break; }
                }
            }
        }
    }
}
