using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TriView.App
{
    /// <summary>A piece of work for the thread that owns a document.</summary>
    sealed class Job
    {
        // The smaller the number, the sooner the work is done.
        public const int Page = 10, Words = 20, Thumb = 30, Find = 40, Ahead = 50, Rest = 60;

        public readonly object Owner, Key; public readonly int Priority; readonly Action<Document, Job> run; volatile bool cancelled;

        public Job(object owner, object key, int priority, Action<Document, Job> run) { Owner = owner; Key = key; Priority = priority; this.run = run; }

        public bool Cancelled { get { return cancelled; } }
        public bool IsCancelled() { return cancelled; }
        public void Cancel() { cancelled = true; }
        public void Run(Document d) { if (!cancelled) run(d, this); }

        Action give;

        /// <summary>
        /// Hands over the result, as soon as the job no longer counts as under way. In the other order somebody could
        /// use the result, drop it, ask for it again and be told that it is still coming.
        /// </summary>
        public void Give(Action a) { give = a; }
        public void Deliver() { if (give != null) give(); }
    }

    /// <summary>
    /// The thread that opens a document and does everything with it, one thing after the other and the most urgent
    /// first. So the window never waits for a page, and the engines never see two threads. The thread keeps its normal
    /// priority even for work that nobody waits for: with a lower one it gets no time on a busy computer, and then the
    /// window stands still as well, because collecting unused memory has to wait until every thread can be stopped.
    /// </summary>
    sealed class Worker
    {
        readonly object gate = new object(); readonly List<Job> queue = new List<Job>(); Job running; bool closing; readonly Func<Worker, Document> open; readonly Thread thread;

        public Worker(string name, Func<Worker, Document> open)
        {
            this.open = open; thread = new Thread(Loop, 4 << 20) { IsBackground = true, Name = name }; thread.SetApartmentState(ApartmentState.STA); thread.Start();
        }

        public bool Closing { get { lock (gate) return closing; } }

        void Loop()
        {
            Document d = null;
            try
            {
                d = open(this);
                while (d != null)
                {
                    Job j; lock (gate) { while (queue.Count == 0 && !closing) Monitor.Wait(gate); if (closing) break; int best = 0; for (int i = 1; i < queue.Count; i++) if (queue[i].Priority < queue[best].Priority) best = i; j = queue[best]; queue.RemoveAt(best); running = j; }
                    try { j.Run(d); } catch (OperationCanceledException) { } catch (Exception x) { Log.Write(x); }
                    lock (gate) running = null; try { j.Deliver(); } catch (Exception x) { Log.Write(x); }
                }
            }
            catch (Exception x) { Log.Write(x); }
            try { if (d != null) d.Dispose(); } catch (Exception x) { Log.Write(x); }
            Dispatcher own = Dispatcher.FromThread(Thread.CurrentThread); if (own != null) own.InvokeShutdown();
        }

        public void Post(Job j) { lock (gate) { if (closing) return; queue.Add(j); Monitor.Pulse(gate); } }

        /// <summary>Exchanges all waiting work of one owner. What is under way goes on if it is still wanted.</summary>
        public void Replace(object owner, List<Job> jobs)
        {
            lock (gate)
            {
                if (closing) return; queue.RemoveAll(delegate(Job j) { return j.Owner == owner; });
                if (running != null && running.Owner == owner && !running.Cancelled) { int same = jobs.FindIndex(delegate(Job j) { return j.Key.Equals(running.Key); }); if (same >= 0) jobs.RemoveAt(same); else running.Cancel(); }
                queue.AddRange(jobs); Monitor.Pulse(gate);
            }
        }

        public void Close() { lock (gate) { closing = true; queue.Clear(); if (running != null) running.Cancel(); Monitor.Pulse(gate); } }
    }

    /// <summary>Text and links of a page, ready for the thread of the window.</summary>
    sealed class PageWords { public TextPage Text; public List<LinkArea> Links; }

    /// <summary>
    /// An open document as the window sees it: facts that never change, and a queue for everything that takes time.
    /// All events arrive on the thread of the window.
    /// </summary>
    sealed class Session
    {
        public readonly string File; public string Title = "", Kind = ""; public PageSize[] Sizes = new PageSize[0]; public string[] Labels = new string[0]; public bool[] Hidden = new bool[0]; public List<string> Warnings = new List<string>(); public long Bytes;
        public bool IsReady { get; private set; }
        public bool IsClosed { get; private set; }
        public event Action<double> Progress; public event Action Ready; public event Action<string, bool> Failed;

        readonly Dispatcher ui; readonly Worker worker; readonly Func<bool, string> password;
        // Belongs to the worker's thread: pages of Word documents and slides that were drawn last.
        readonly LinkedList<KeyValuePair<int, Drawing>> drawings = new LinkedList<KeyValuePair<int, Drawing>>();

        /// <param name="password">Asks for a password on the window's thread; the argument is true after a wrong one, null gives up.</param>
        public Session(string file, Dispatcher ui, Func<bool, string> password) { File = file; this.ui = ui; this.password = password; worker = new Worker("Document " + Path.GetFileName(file), Open); }

        void Tell(Action a) { ui.BeginInvoke(new Action(delegate { if (!IsClosed) a(); })); }

        Document Open(Worker w)
        {
            string problem; bool locked = false; Document d = null;
            try
            {
                byte[] data = ReadAll(File); double last = -1;
                d = Opener.Open(data, wrong => w.Closing ? null : (string)ui.Invoke(new Func<string>(() => IsClosed ? null : password(wrong))), delegate(double p) { if (p - last < 0.01) return; last = p; Tell(delegate { if (Progress != null) Progress(p); }); }, () => w.Closing);
                int n = d.PageCount; if (n == 0) throw new DocumentException("This file has no pages."); var sizes = new PageSize[n]; var labels = new string[n]; var hidden = new bool[n]; var show = d as Slides.PresentationDocument;
                for (int i = 0; i < n; i++) { sizes[i] = d.GetPageSize(i); labels[i] = d.GetPageLabel(i) ?? (i + 1).ToString(); hidden[i] = show != null && show.IsHidden(i); }
                var warnings = new List<string>(d.Notes); string title = d.Title ?? "", kind = d.Kind; long bytes = data.LongLength;
                Tell(delegate { Sizes = sizes; Labels = labels; Hidden = hidden; Warnings = warnings; Title = title; Kind = kind; Bytes = bytes; IsReady = true; if (Ready != null) Ready(); }); return d;
            }
            catch (OperationCanceledException) { problem = null; }
            catch (PasswordException) { problem = "This file is protected with a password."; locked = true; }
            catch (Exception x) { problem = Explain(x); if (!(x is DocumentException) && !(x is IOException) && !(x is UnauthorizedAccessException)) Log.Write(x); }
            if (d != null) d.Dispose(); if (problem != null) Tell(delegate { if (Failed != null) Failed(problem, locked); }); return null;
        }

        static byte[] ReadAll(string file)
        {
            // Other programs may have the file open, even for writing.
            using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            {
                long n = f.Length; if (n > 0x7FFF0000) throw new DocumentException("This file is larger than 2 GB. That is more than TriView can open."); var b = new byte[n]; int got = 0;
                while (got < b.Length) { int k = f.Read(b, got, Math.Min(1 << 20, b.Length - got)); if (k <= 0) break; got += k; } if (got < b.Length) Array.Resize(ref b, got); return b;
            }
        }

        static string Explain(Exception x)
        {
            if (x is DocumentException) return x.Message; if (x is FileNotFoundException || x is DirectoryNotFoundException) return "This file does not exist any more. It may have been moved, renamed or deleted.";
            if (x is UnauthorizedAccessException) return "Windows does not allow TriView to read this file."; if (x is OutOfMemoryException) return "There is not enough memory to open this file."; if (x is IOException) return "This file cannot be read. " + x.Message;
            return "This file is damaged and cannot be opened.";
        }

        public void Close() { IsClosed = true; worker.Close(); }

        // ------------------------------------------------------------------ work

        public void Post(Job j) { worker.Post(j); }
        public void Replace(object owner, List<Job> jobs) { worker.Replace(owner, jobs); }

        /// <summary>Does something with the document in the background and hands the result to the window.</summary>
        public void Ask<T>(object owner, object key, int priority, Func<Document, Job, T> work, Action<T> done)
        {
            worker.Post(new Job(owner, key, priority, delegate(Document d, Job j) { T r = work(d, j); if (!j.Cancelled) j.Give(delegate { Tell(delegate { done(r); }); }); }));
        }

        /// <summary>Size of a page after turning it.</summary>
        public PageSize Turned(int page, int turn) { PageSize z = Sizes[page]; return (turn & 1) == 0 ? z : new PageSize(z.H, z.W); }

        /// <summary>Worker only: text and links. The text is put together here, so that both threads can read it later.</summary>
        public static PageWords WordsOf(Document d, int page)
        {
            var w = new PageWords(); try { w.Text = d.GetText(page); int n = w.Text.Text.Length; } catch (Exception x) { if (x is OutOfMemoryException) throw; Log.Write(x); w.Text = new TextPage(); }
            try { w.Links = d.GetLinks(page); } catch (Exception x) { if (x is OutOfMemoryException) throw; Log.Write(x); w.Links = new List<LinkArea>(); } return w;
        }

        /// <summary>Worker only: a Word page or a slide as text and shapes.</summary>
        public Drawing DrawingOf(Document d, int page)
        {
            for (LinkedListNode<KeyValuePair<int, Drawing>> n = drawings.First; n != null; n = n.Next) if (n.Value.Key == page) { drawings.Remove(n); drawings.AddFirst(n); return n.Value.Value; }
            Drawing g = d.GetDrawing(page); drawings.AddFirst(new KeyValuePair<int, Drawing>(page, g)); if (drawings.Count > 12) drawings.RemoveLast(); return g;
        }

        /// <summary>Leads from the page to a picture of it with w by h pixels, turned to the right by quarter turns.</summary>
        public static Mat View(PageSize z, int turn, double w, double h)
        {
            Mat m = Mat.Identity; double pw = z.W, ph = z.H;
            switch (turn & 3) { case 1: m = new Mat(0, 1, -1, 0, z.H, 0); pw = z.H; ph = z.W; break; case 2: m = new Mat(-1, 0, 0, -1, z.W, z.H); break; case 3: m = new Mat(0, -1, 1, 0, 0, z.W); pw = z.H; ph = z.W; break; }
            return m.Mul(Mat.Scale(w / pw, h / ph));
        }

        /// <summary>Worker only: paints a part of a page that has w by h pixels as a whole.</summary>
        public BitmapSource Paint(Document d, int page, int turn, int w, int h, Int32Rect part, Func<bool> cancelled)
        {
            Mat m = View(d.GetPageSize(page), turn, w, h); var pdf = d as Pdf.PdfDocument;
            if (pdf != null) { Surface s = pdf.Render(page, m, part.X, part.Y, part.Width, part.Height, cancelled); BitmapSource b = BitmapSource.Create(s.W, s.H, 96, 96, PixelFormats.Bgr32, null, s.P, s.W * 4); b.Freeze(); return b; }
            Drawing g = DrawingOf(d, page); if (cancelled()) throw new OperationCanceledException(); var v = new DrawingVisual(); RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
            using (DrawingContext dc = v.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, part.Width, part.Height)); dc.PushTransform(new MatrixTransform(m.A, m.B, m.C, m.D, m.E - part.X, m.F - part.Y)); dc.DrawDrawing(g); dc.Pop(); }
            var r = new RenderTargetBitmap(part.Width, part.Height, 96, 96, PixelFormats.Pbgra32); r.Render(v); r.Freeze(); return r;
        }
    }
}
