using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TriView.App
{
    /// <summary>Shows a presentation, or any other document, page by page on the whole screen.</summary>
    sealed class Slideshow : Window
    {
        readonly MainWindow main; readonly Session doc; readonly bool cover; readonly Grid ground = new Grid { Background = Brushes.Black }; readonly Image picture = new Image { Stretch = Stretch.Fill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        readonly Border veil = new Border { Visibility = Visibility.Collapsed }; readonly TextBlock end = new TextBlock { Text = "End of the slideshow. Click to leave.", Foreground = Brushes.White, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 0), Visibility = Visibility.Collapsed };
        readonly Dictionary<int, BitmapSource> ready = new Dictionary<int, BitmapSource>(); readonly Dictionary<int, PageWords> words = new Dictionary<int, PageWords>(); readonly DispatcherTimer rest = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) }; string typed = ""; Point mouse = new Point(-1, -1); int shown = -1;

        public int Page { get; private set; }
        /// <summary>All slides were shown and the screen is dark.</summary>
        public bool IsOver { get; private set; }
        /// <summary>The screen shows what it should.</summary>
        public bool IsSharp { get { return IsOver || shown == Page && words.ContainsKey(Page); } }

        /// <param name="cover">Fill the screen that shows the main window. Tests use a window of a given size.</param>
        public Slideshow(MainWindow main, DocumentPane pane, bool cover)
        {
            this.main = main; this.cover = cover; doc = pane.Doc; Page = pane.View.Current; Title = pane.Name + " – TriView"; Icon = Look.AppIcon(); WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.Manual; Background = Brushes.Black; UseLayoutRounding = true; FontFamily = new FontFamily("Segoe UI");
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality); end.VerticalAlignment = VerticalAlignment.Top; ground.Children.Add(picture); ground.Children.Add(end); ground.Children.Add(veil); Content = ground; rest.Tick += delegate { rest.Stop(); if (IsActive && ContextMenu == null) Cursor = Cursors.None; }; SizeChanged += delegate { ready.Clear(); shown = -1; Update(); }; Native.KeepAwake(true);
        }

        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); if (cover) { Native.SameScreen(this, main); Native.CoverScreen(this); } }
        protected override void OnContentRendered(EventArgs e) { base.OnContentRendered(e); if (cover) { Native.CoverScreen(this); Activate(); Focus(); } rest.Start(); }
        protected override void OnDpiChanged(DpiScale was, DpiScale now) { base.OnDpiChanged(was, now); ready.Clear(); shown = -1; Update(); }
        protected override void OnClosed(EventArgs e) { base.OnClosed(e); rest.Stop(); Native.KeepAwake(false); doc.Replace(this, new List<Job>()); }

        void Update()
        {
            if (ActualWidth < 1 || ActualHeight < 1 || doc.IsClosed) return; end.Visibility = IsOver ? Visibility.Visible : Visibility.Collapsed; picture.Visibility = IsOver ? Visibility.Hidden : Visibility.Visible;
            BitmapSource b; if (ready.TryGetValue(Page, out b)) { double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; picture.Source = b; picture.Width = b.PixelWidth / dpi; picture.Height = b.PixelHeight / dpi; shown = Page; } Request();
        }

        void Request()
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; var jobs = new List<Job>(); int next = Other(Page, 1), last = Other(Page, -1); if (!ready.ContainsKey(Page)) jobs.Add(Paint(Page, dpi, Job.Page - 2)); if (!words.ContainsKey(Page)) jobs.Add(Read(Page)); if (next >= 0 && !ready.ContainsKey(next)) jobs.Add(Paint(next, dpi, Job.Words)); if (last >= 0 && !ready.ContainsKey(last)) jobs.Add(Paint(last, dpi, Job.Ahead));
            var far = new List<int>(); foreach (int i in ready.Keys) if (i != Page && i != next && i != last && ready.Count - far.Count > 6) far.Add(i); foreach (int i in far) ready.Remove(i); doc.Replace(this, jobs);
        }

        Job Paint(int page, double dpi, int priority)
        {
            PageSize z = doc.Sizes[page]; double k = Math.Min(ActualWidth / z.W, ActualHeight / z.H) * dpi; int w = Math.Max(1, (int)Math.Round(z.W * k)), h = Math.Max(1, (int)Math.Round(z.H * k));
            return new Job(this, page + ":" + w, priority, delegate(Document d, Job j)
            {
                BitmapSource b; try { b = doc.Paint(d, page, 0, w, h, new Int32Rect(0, 0, w, h), j.IsCancelled); } catch (OperationCanceledException) { return; } catch (Exception x) { Log.Write(x); b = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new[] { 0xFFFFFFFFu }, 4); b.Freeze(); }
                j.Give(delegate { Dispatcher.BeginInvoke(new Action(delegate { ready[page] = b; if (page == Page) Update(); })); });
            });
        }

        Job Read(int page) { return new Job(this, "words " + page, Job.Page - 1, delegate(Document d, Job j) { PageWords w = Session.WordsOf(d, page); j.Give(delegate { Dispatcher.BeginInvoke(new Action(delegate { words[page] = w; })); }); }); }

        // ------------------------------------------------------------------ going through the slides

        /// <summary>The next slide that is not hidden, in one direction, or -1.</summary>
        int Other(int from, int by) { for (int i = from + by; i >= 0 && i < doc.Sizes.Length; i += by) if (!doc.Hidden[i]) return i; return -1; }

        public void GoTo(int page) { if (page < 0 || page >= doc.Sizes.Length) return; IsOver = false; Lift(); Page = page; Update(); }

        public void Next() { if (Lift()) return; if (IsOver) { Close(); return; } int p = Other(Page, 1); if (p < 0) { IsOver = true; Update(); } else GoTo(p); }
        public void Previous() { if (Lift()) return; if (IsOver) { IsOver = false; Update(); return; } int p = Other(Page, -1); if (p >= 0) GoTo(p); }

        /// <summary>Takes the black or white cover away. False when there was none.</summary>
        bool Lift() { if (veil.Visibility != Visibility.Visible) return false; veil.Visibility = Visibility.Collapsed; return true; }
        void Veil(Brush b) { if (Lift()) return; veil.Background = b; veil.Visibility = Visibility.Visible; }

        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if ((Keyboard.Modifiers & (ModifierKeys.Alt | ModifierKeys.Control | ModifierKeys.Windows)) == 0) e.Handled = Press(e.Key); }

        public bool Press(Key k)
        {
            int digit = k >= Key.D0 && k <= Key.D9 ? k - Key.D0 : k >= Key.NumPad0 && k <= Key.NumPad9 ? k - Key.NumPad0 : -1; if (digit >= 0) { if (typed.Length < 6) typed += digit; return true; } string number = typed; typed = "";
            switch (k)
            {
                case Key.Enter: { int n; if (number.Length > 0 && int.TryParse(number, out n)) { int p = Array.IndexOf(doc.Labels, number); GoTo(p >= 0 ? p : Math.Max(0, Math.Min(doc.Sizes.Length, n) - 1)); } else Next(); return true; }
                case Key.Right: case Key.Down: case Key.PageDown: case Key.Space: case Key.N: Next(); return true;
                case Key.Left: case Key.Up: case Key.PageUp: case Key.Back: case Key.P: Previous(); return true;
                case Key.Home: { int p = Other(-1, 1); GoTo(p < 0 ? 0 : p); return true; }
                case Key.End: { int p = Other(doc.Sizes.Length, -1); GoTo(p < 0 ? doc.Sizes.Length - 1 : p); return true; }
                case Key.B: case Key.OemPeriod: Veil(Brushes.Black); return true;
                case Key.W: case Key.OemComma: Veil(Brushes.White); return true;
                case Key.Escape: case Key.F5: case Key.F11: Close(); return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ mouse

        LinkArea LinkAt(Point p)
        {
            PageWords w; if (IsOver || shown != Page || veil.Visibility == Visibility.Visible || !words.TryGetValue(Page, out w) || picture.ActualWidth < 1) return null; Point q = TranslatePoint(p, picture); double k = doc.Sizes[Page].W / picture.ActualWidth; q = new Point(q.X * k, q.Y * k);
            for (int i = w.Links.Count - 1; i >= 0; i--) { LinkArea l = w.Links[i]; if (q.X >= l.X && q.X <= l.X + l.W && q.Y >= l.Y && q.Y <= l.Y + l.H) return l; } return null;
        }

        public void Click(Point p) { LinkArea l = LinkAt(p); if (l == null) Next(); else if (l.Target.Page >= 0) GoTo(l.Target.Page); else if (!string.IsNullOrEmpty(l.Target.Uri)) Shell.Follow(main, l.Target.Uri, doc.File); }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { base.OnMouseLeftButtonUp(e); e.Handled = true; Click(e.GetPosition(this)); }
        protected override void OnMouseWheel(MouseWheelEventArgs e) { base.OnMouseWheel(e); e.Handled = true; if (e.Delta < 0) { if (!IsOver) Next(); } else Previous(); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            // Windows reports movements also when only the picture changes.
            base.OnMouseMove(e); Point p = e.GetPosition(this); if (mouse.X >= 0 && (p - mouse).Length < 3) return; mouse = p; Cursor = LinkAt(p) != null ? Cursors.Hand : Cursors.Arrow; rest.Stop(); rest.Start();
        }

        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e); e.Handled = true; var m = new ContextMenu(); m.Items.Add(DocumentPane.Entry("Next", "Space", true, Next)); m.Items.Add(DocumentPane.Entry("Previous", "Backspace", true, Previous)); m.Items.Add(new Separator()); m.Items.Add(DocumentPane.Entry("Black screen", "B", true, delegate { Veil(Brushes.Black); })); m.Items.Add(DocumentPane.Entry("End slideshow", "Esc", true, Close)); ContextMenu = m; m.Closed += delegate { ContextMenu = null; rest.Start(); }; m.PlacementTarget = this; m.IsOpen = true;
        }
    }
}
