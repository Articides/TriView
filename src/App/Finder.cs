using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;

namespace TriView.App
{
    /// <summary>Searches a document in the background, beginning at the page in view, and steps through what was found.</summary>
    sealed class Finder
    {
        const int Most = 50000;
        readonly Session doc; readonly PageView view; object round = new object(); int start, searched, pending;

        public string Query { get; private set; }
        public int Count { get; private set; }
        public bool Busy { get; private set; }
        public event Action Changed;

        public Finder(Session doc, PageView view) { this.doc = doc; this.view = view; Query = ""; }

        void Tell() { if (Changed != null) Changed(); }

        public void Clear() { round = new object(); doc.Replace(this, new List<Job>()); Query = ""; Count = 0; Busy = false; pending = 0; view.Hits = null; view.Chosen = null; view.ShowMarks(); Tell(); }

        public void Search(string query, bool matchCase, bool wholeWord)
        {
            Clear(); if (query == null || query.Trim().Length == 0) return; Query = query; view.Hits = new Dictionary<int, List<Hit>>(); Busy = true; pending = 1; searched = 0; start = view.Current; Go(round, query, matchCase, wholeWord); Tell();
        }

        void Go(object now, string query, bool matchCase, bool wholeWord)
        {
            int n = doc.Sizes.Length, from = searched, first = start;
            doc.Ask(this, "find", Job.Find, delegate(Document d, Job j)
            {
                // Several pages at a time, but never so long that the window has to wait for a page.
                var r = new List<List<Hit>>(); var w = Stopwatch.StartNew(); for (int i = from; i < n && !j.Cancelled && w.ElapsedMilliseconds < 40; i++) r.Add(OnPage(d, (first + i) % n, query, matchCase, wholeWord)); return r;
            }, delegate(List<List<Hit>> r)
            {
                if (now != round) return; bool some = false;
                foreach (List<Hit> l in r) { searched++; if (l.Count == 0) continue; view.Hits[l[0].Page] = l; Count += l.Count; some = true; }
                if (searched >= n || Count >= Most) Busy = false; else Go(now, query, matchCase, wholeWord); if (some) view.ShowMarks(); if (pending != 0) Choose(); Tell();
            });
        }

        static List<Hit> OnPage(Document d, int page, string query, bool matchCase, bool wholeWord)
        {
            var r = new List<Hit>(); TextPage t; try { t = d.GetText(page); } catch (DocumentException) { return r; }
            foreach (int[] f in t.Find(query, matchCase, wholeWord))
            {
                double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                foreach (Quad q in t.Quads(f[0], f[1])) { x0 = Math.Min(x0, Math.Min(Math.Min(q.X0, q.X1), Math.Min(q.X2, q.X3))); x1 = Math.Max(x1, Math.Max(Math.Max(q.X0, q.X1), Math.Max(q.X2, q.X3))); y0 = Math.Min(y0, Math.Min(Math.Min(q.Y0, q.Y1), Math.Min(q.Y2, q.Y3))); y1 = Math.Max(y1, Math.Max(Math.Max(q.Y0, q.Y1), Math.Max(q.Y2, q.Y3))); }
                r.Add(new Hit { Page = page, From = f[0], To = f[1], Box = x1 >= x0 ? new Rect(x0, y0, x1 - x0, y1 - y0) : new Rect() });
            }
            return r;
        }

        /// <summary>Goes to the next place (+1) or the one before (-1).</summary>
        public void Step(int by) { if (Query.Length == 0) return; pending = by; Choose(); Tell(); }

        void Choose()
        {
            Dictionary<int, List<Hit>> all = view.Hits; if (all == null || Count == 0) { if (!Busy) pending = 0; return; } int n = doc.Sizes.Length, by = pending; Hit h = view.Chosen;
            if (h == null) { for (int i = 0; i < n; i++) { List<Hit> l; if (all.TryGetValue((start + i) % n, out l)) { h = by > 0 ? l[0] : l[l.Count - 1]; break; } } }
            else
            {
                List<Hit> l = all[h.Page]; int k = l.IndexOf(h) + by;
                if (k >= 0 && k < l.Count) h = l[k];
                else
                {
                    // Pages that were not searched yet may hold the one that is wanted.
                    for (int i = 1; i <= n; i++) { int p = ((h.Page + by * i) % n + n) % n; if (Busy && (p - start + n) % n >= searched) return; if (all.TryGetValue(p, out l)) { h = by > 0 ? l[0] : l[l.Count - 1]; break; } }
                }
            }
            pending = 0; view.Chosen = h; view.ShowMarks(); if (h != null) view.Reveal(h.Page, h.Box);
        }

        /// <summary>Number of the chosen place in the order of the document, from 1; 0 when there is none.</summary>
        public int Index
        {
            get { Hit h = view.Chosen; if (h == null || view.Hits == null) return 0; int c = 0; foreach (KeyValuePair<int, List<Hit>> k in view.Hits) if (k.Key < h.Page) c += k.Value.Count; return c + view.Hits[h.Page].IndexOf(h) + 1; }
        }
    }
}
