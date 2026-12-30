using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;

namespace TriView.App
{
    enum PaneState { Loading, Ready, Failed }

    /// <summary>One open file: its pages, the sidebar, the search bar and the notes.</summary>
    sealed class DocumentPane : Grid
    {
        public readonly string File; public new readonly string Name; readonly MainWindow window;
        public PaneState State { get; private set; }
        public Session Doc { get; private set; }
        public PageView View { get; private set; }
        public Finder Finder { get; private set; }
        public bool HasNotes { get; private set; }
        public bool HasOutline { get; private set; }
        public bool ShowsNotes { get; private set; }
        public string Kind { get { return Doc != null && Doc.IsReady ? Doc.Kind : Look.KindOf(File); } }
        /// <summary>Something that the toolbar shows is different now.</summary>
        public event Action Changed;

        readonly ColumnDefinition sideColumn = new ColumnDefinition(), splitColumn = new ColumnDefinition { Width = GridLength.Auto }; readonly RowDefinition notesRow = new RowDefinition { Height = new GridLength(0) };
        readonly Grid side = new Grid(), main = new Grid(), stage = new Grid(); readonly GridSplitter split = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeBehavior = GridResizeBehavior.PreviousAndNext }; readonly ScrollBar upright = new ScrollBar(), level = new ScrollBar { Orientation = Orientation.Horizontal };
        Thumbs thumbs; OutlineTree outline; ToggleButton showPages, showOutline; Border findBar, chip, notesFrame; TextBox findBox, notesBox; TextBlock findCount, chipText; ToggleButton findCase, findWord; DispatcherTimer findDelay; bool syncing;
        readonly StackPanel notices = new StackPanel(); Printing printing; bool known; FrameworkElement cover; readonly List<double[]> back = new List<double[]>(), forth = new List<double[]>();

        public DocumentPane(MainWindow window, string file)
        {
            this.window = window; File = file; Name = Path.GetFileName(file); ColumnDefinitions.Add(sideColumn); ColumnDefinitions.Add(splitColumn); ColumnDefinitions.Add(new ColumnDefinition()); main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); main.RowDefinitions.Add(new RowDefinition()); main.RowDefinitions.Add(notesRow);
            SetColumn(split, 1); SetColumn(main, 2); SetRow(stage, 1); main.Children.Add(stage); main.Children.Add(notices); Children.Add(side); Children.Add(split); Children.Add(main); side.SetResourceReference(BackgroundProperty, "Panel"); split.SetResourceReference(Control.BackgroundProperty, "Panel"); stage.SetResourceReference(BackgroundProperty, "Canvas"); split.DragCompleted += delegate { Settings.SidebarWidth = Math.Max(140, sideColumn.ActualWidth); }; ShowSidebar(false); Open();
        }

        void Tell() { if (Changed != null) Changed(); }

        // ------------------------------------------------------------------ opening

        void Open()
        {
            State = PaneState.Loading; ShowLoading(); Doc = new Session(File, Dispatcher, delegate(bool wrong) { window.Activate(this); return Dialogs.Password(window, Name, wrong); }); Doc.Ready += Ready; Doc.Failed += Failed; Doc.Progress += delegate(double p) { if (bar != null) bar.Width = Math.Max(4, Math.Min(1, p) * 220); }; Tell();
        }

        Shapes.Rectangle bar;

        void Cover(FrameworkElement e) { if (cover != null) stage.Children.Remove(cover); cover = e; if (e != null) stage.Children.Add(e); }

        void ShowLoading()
        {
            var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 320, Visibility = Visibility.Hidden }; FrameworkElement b = Look.Badge(Look.KindOf(File), 34); b.HorizontalAlignment = HorizontalAlignment.Center; p.Children.Add(b);
            TextBlock t = Look.Words("Opening " + Name, 14, "Text"); t.TextAlignment = TextAlignment.Center; t.Margin = new Thickness(0, 16, 0, 16); t.TextTrimming = TextTrimming.CharacterEllipsis; t.TextWrapping = TextWrapping.NoWrap; p.Children.Add(t);
            var track = new Grid { Width = 220, Height = 4 }; var ground = new Shapes.Rectangle(); ground.SetResourceReference(Shapes.Shape.FillProperty, "Line"); bar = new Shapes.Rectangle { HorizontalAlignment = HorizontalAlignment.Left, Width = 4, Fill = new SolidColorBrush(Look.ColorOf(Look.KindOf(File))) }; track.Children.Add(ground); track.Children.Add(bar); p.Children.Add(track); Cover(p);
            // Most files are open before anybody could read this.
            var late = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) }; late.Tick += delegate { late.Stop(); p.Visibility = Visibility.Visible; }; late.Start();
        }

        void Failed(string message, bool locked)
        {
            State = PaneState.Failed; var p = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 440 }; var icon = new ContentControl { Content = Look.Icon(locked ? "lock" : "warning", 44), HorizontalAlignment = HorizontalAlignment.Center, Focusable = false }; icon.SetResourceReference(Control.ForegroundProperty, "Dim"); p.Children.Add(icon);
            TextBlock a = Look.Words(locked ? "“" + Name + "” is protected" : "“" + Name + "” cannot be opened", 18, "Text"); a.FontWeight = FontWeights.SemiBold; a.TextAlignment = TextAlignment.Center; a.Margin = new Thickness(0, 16, 0, 8); p.Children.Add(a); TextBlock b = Look.Words(message, 14, "Dim"); b.TextAlignment = TextAlignment.Center; p.Children.Add(b);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) }; Button again = Look.Labelled("Primary", locked ? "Enter password" : "Try again", Reload), close = Look.Labelled("Plain", "Close", delegate { window.Close(this); }); close.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(again); row.Children.Add(close); p.Children.Add(row); Cover(p); Tell();
        }

        /// <summary>Reads the file again and stays at the same place.</summary>
        public void Reload() { if (!MayClose()) return; Remember(); Doc.Close(); Clear(); Open(); }

        void Clear()
        {
            main.Children.Clear(); stage.Children.Clear(); notices.Children.Clear(); cover = null; main.Children.Add(stage); main.Children.Add(notices); side.Children.Clear(); thumbs = null; outline = null; View = null; Finder = null; findBar = null; chip = null; notesFrame = null; HasNotes = HasOutline = ShowsNotes = false; notesRow.Height = new GridLength(0); back.Clear(); forth.Clear(); ShowSidebar(false);
        }

        public void Close() { Remember(); if (findDelay != null) findDelay.Stop(); Doc.Close(); }

        /// <summary>Asks before a file is closed that is still being printed.</summary>
        public bool MayClose()
        {
            if (printing == null) return true; window.Activate(this); if (Dialogs.Ask(window, "Printing is not finished", "“" + Name + "” is still being sent to the printer. If you close it now, nothing or only a part of it is printed.", "Stop printing", "Keep open") != 0) return false; if (printing != null) printing.Cancel(); return true;
        }

        /// <summary>Notes where the reader is, for the next time.</summary>
        public void Remember()
        {
            if (State != PaneState.Ready || View == null) return; RecentFile r = Settings.Find(File); if (r == null) return; int p; double o; View.GetPosition(out p, out o); r.Page = p; r.Offset = Math.Abs(o) < 1.5 ? o : 0; r.Fit = View.Fit; r.Zoom = View.Zoom; r.Turn = View.Turn; r.Pairs = View.Pairs; r.Kind = Doc.Kind;
        }

        void Ready()
        {
            State = PaneState.Ready; known = Settings.Find(File) != null; Settings.Touch(File, Doc.Kind); window.Opened(this); if (window.Active == this) Build(); else Tell();
        }

        /// <summary>The tab comes to the front. What it shows is only made when somebody looks at it: that keeps the window quick when many files are opened at once.</summary>
        public void Shown() { if (State == PaneState.Ready && View == null) Build(); }

        void Build()
        {
            Cover(null); View = new PageView(Doc); thumbs = new Thumbs(Doc); View.Preview = thumbs.Ready; Finder = new Finder(Doc, View); stage.ColumnDefinitions.Clear(); stage.ColumnDefinitions.Add(new ColumnDefinition()); stage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); SetColumn(upright, 1); level.VerticalAlignment = VerticalAlignment.Bottom;
            stage.Children.Add(View); stage.Children.Add(upright); stage.Children.Add(level); upright.Scroll -= Dragged; upright.Scroll += Dragged; level.Scroll -= Dragged; level.Scroll += Dragged; MakeFindBar(); MakeChip(); MakeSide(); if (Doc.Warnings.Count > 0) MakeWarning();
            View.Moved += Sync; View.Turned += Turned; View.Followed += Follow; View.Hovered += delegate(LinkArea l) { chip.Visibility = l == null ? Visibility.Collapsed : Visibility.Visible; if (l != null) chipText.Text = Describe(l); }; View.Selected += delegate { Tell(); }; View.MouseRightButtonUp += Menu; thumbs.Chosen += delegate(int p) { Jump(new LinkTarget { Page = p }); }; Finder.Changed += ShowCount;
            RecentFile r = Settings.Find(File); if (known && r != null) { View.SetLook(r.Zoom, r.Fit, r.Turn, r.Pairs); int page = r.Page; double offset = r.Offset; View.Begin(delegate { View.SetPosition(page, offset); }); }
            thumbs.Follow(View.Current); ShowSidebar(Settings.Sidebar); if (window.Active == this) View.Focus(); Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Later)); Tell();
        }

        /// <summary>What can wait until the first page is on the screen.</summary>
        void Later()
        {
            Session s = Doc; if (View == null) return; s.Ask(this, "outline", Job.Words + 1, delegate(Document d, Job j) { return d.Outline; }, delegate(List<OutlineItem> l) { if (s != Doc || l == null || l.Count == 0) return; HasOutline = true; outline = new OutlineTree(l); outline.Chosen += Jump; outline.Visibility = Visibility.Collapsed; SetRow(outline, 1); side.Children.Add(outline); showOutline.Visibility = Visibility.Visible; Tell(); });
            if (s.Kind == "PowerPoint") s.Ask(this, "notes?", Job.Rest, delegate(Document d, Job j) { for (int i = 0; i < d.PageCount && !j.Cancelled; i++) if (!string.IsNullOrWhiteSpace(d.GetNotes(i))) return true; return false; }, delegate(bool b) { if (s != Doc || !b) return; HasNotes = true; Tell(); });
        }

        // ------------------------------------------------------------------ parts of the window

        void MakeSide()
        {
            side.Children.Clear(); side.RowDefinitions.Clear(); side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); side.RowDefinitions.Add(new RowDefinition()); var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 4, 4) };
            showPages = WordToggle("Pages", delegate { ShowSide(false); }); showOutline = WordToggle("Contents", delegate { ShowSide(true); }); showOutline.Visibility = Visibility.Collapsed; showPages.IsChecked = true; head.Children.Add(showPages); head.Children.Add(showOutline); SetRow(thumbs, 1); side.Children.Add(head); side.Children.Add(thumbs);
        }

        static ToggleButton WordToggle(string text, Action click) { var b = new ToggleButton { Style = Look.Style("ToolToggle"), Content = text, Height = 28 }; System.Windows.Automation.AutomationProperties.SetName(b, text); b.Click += delegate { click(); }; return b; }

        /// <summary>Shows the table of contents or the small pages.</summary>
        public void ShowSide(bool contents)
        {
            if (thumbs == null) return; contents = contents && outline != null; showPages.IsChecked = !contents; showOutline.IsChecked = contents; thumbs.Visibility = contents ? Visibility.Collapsed : Visibility.Visible; if (outline != null) outline.Visibility = contents ? Visibility.Visible : Visibility.Collapsed; if (!contents) thumbs.Follow(View.Current); MarkOutline();
        }

        public void ShowSidebar(bool on)
        {
            on = on && State == PaneState.Ready; side.Visibility = split.Visibility = on ? Visibility.Visible : Visibility.Collapsed; sideColumn.MinWidth = on ? 140 : 0; sideColumn.MaxWidth = on ? 600 : 0; sideColumn.Width = new GridLength(on ? Settings.SidebarWidth : 0); if (on && thumbs != null) { int p = View.Current; Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { if (thumbs != null && thumbs.IsVisible && p < thumbs.Items.Count) thumbs.ScrollIntoView(thumbs.Items[p]); })); }
        }

        void MakeChip()
        {
            chipText = Look.Words("", 12, "Text"); chipText.TextWrapping = TextWrapping.NoWrap; chipText.TextTrimming = TextTrimming.CharacterEllipsis; chip = new Border { Child = chipText, Padding = new Thickness(9, 4, 9, 5), BorderThickness = new Thickness(0, 1, 1, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 620, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            chip.SetResourceReference(Border.BackgroundProperty, "Bar"); chip.SetResourceReference(Border.BorderBrushProperty, "Line"); stage.Children.Add(chip);
        }

        void MakeWarning() { Border b = null; b = Notice("warning", "Warn", Look.Words(string.Join(" ", Doc.Warnings), 13, "Text"), Look.Tool("close", "Hide this message", delegate { notices.Children.Remove(b); })); }

        /// <summary>Shows a line of text above the pages, with a button at its end.</summary>
        Border Notice(string icon, string color, TextBlock t, Button b)
        {
            t.VerticalAlignment = VerticalAlignment.Center; var g = new DockPanel { Margin = new Thickness(14, 6, 8, 6) }; var frame = new Border { Child = g, BorderThickness = new Thickness(0, 0, 0, 1) }; frame.SetResourceReference(Border.BackgroundProperty, color); frame.SetResourceReference(Border.BorderBrushProperty, "Line"); DockPanel.SetDock(b, Dock.Right); g.Children.Add(b);
            var i = new ContentControl { Content = Look.Icon(icon), Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Focusable = false }; i.SetResourceReference(Control.ForegroundProperty, "Text"); DockPanel.SetDock(i, Dock.Left); g.Children.Add(i); g.Children.Add(t); notices.Children.Add(frame); return frame;
        }

        // ------------------------------------------------------------------ printing and facts

        public bool IsPrinting { get { return printing != null; } }

        public void Print()
        {
            if (View == null) return; if (printing != null) { Dialogs.Tell(window, "Printing is not finished", "“" + Name + "” is still being sent to the printer."); return; } Printing p;
            try { p = Printing.Ask(Doc, Name, View.Current); } catch (Exception x) { if (x is OutOfMemoryException) throw; Log.Write(x); Dialogs.Tell(window, "Printing is not possible", x.Message); return; } if (p != null) Print(p);
        }

        /// <summary>Prints in the background and shows how far it is.</summary>
        public void Print(Printing p)
        {
            printing = p; TextBlock t = Look.Words("Preparing to print…", 13, "Text"); Button stop = null; stop = Look.Labelled("Plain", "Cancel", delegate { p.Cancel(); stop.IsEnabled = false; t.Text = "Stopping…"; }); stop.Height = 28; Border b = Notice("print", "Panel", t, stop); bool stopping = false; stop.Click += delegate { stopping = true; };
            p.Progress += delegate(int i, int n) { if (!stopping) t.Text = "Printing page " + i + " of " + n + "…"; }; p.Waiting += delegate { if (!stopping) t.Text = "Waiting for the printer…"; }; p.Ended += delegate(string problem) { notices.Children.Remove(b); if (printing == p) printing = null; if (problem != null) Dialogs.Tell(window, "“" + Name + "” was not printed", problem); }; p.Start();
        }

        public void ShowFacts()
        {
            if (View == null) return; int page = View.Current; Doc.Ask(this, "facts", Job.Words, delegate(Document d, Job j) { return d.Kind == "PDF" ? new List<string>() : TextFace.Missing(); }, delegate(List<string> missing)
            {
                var f = new List<string[]>(); f.Add(new[] { "File", Name }); f.Add(new[] { "Folder", Path.GetDirectoryName(File) }); if (Doc.Title.Trim().Length > 0) f.Add(new[] { "Title", Doc.Title.Trim() }); f.Add(new[] { "Kind", Kind == "PDF" ? "PDF document" : Kind == "Word" ? "Word document" : "PowerPoint presentation" });
                f.Add(new[] { "Size", Size(Doc.Bytes) }); try { f.Add(new[] { "Changed", System.IO.File.GetLastWriteTime(File).ToString("f") }); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                int hidden = 0; foreach (bool h in Doc.Hidden) if (h) hidden++; f.Add(new[] { Kind == "PowerPoint" ? "Slides" : "Pages", Doc.Sizes.Length.ToString("N0") + (hidden > 0 ? " (" + hidden + " hidden)" : "") }); PageSize z = Doc.Sizes[page]; bool metric = System.Globalization.RegionInfo.CurrentRegion.IsMetric; double k = metric ? 25.4 / 96 : 1 / 96.0; string form = metric ? "0" : "0.##"; f.Add(new[] { Kind == "PowerPoint" ? "Slide size" : "Page size", (z.W * k).ToString(form) + " × " + (z.H * k).ToString(form) + (metric ? " mm" : " in") });
                if (missing.Count > 0) f.Add(new[] { "Fonts", "Not on this computer: " + string.Join(", ", missing) }); Dialogs.Facts(window, "Properties", f);
            });
        }

        /// <summary>A number of bytes the way people write it.</summary>
        public static string Size(long n) { string[] u = { "bytes", "KB", "MB", "GB" }; double v = n; int i = 0; while (v >= 1000 && i < 3) { v /= 1024; i++; } return i == 0 ? n.ToString("N0") + " bytes" : v.ToString(v < 10 ? "0.0" : "0") + " " + u[i] + " (" + n.ToString("N0") + " bytes)"; }

        void MakeFindBar()
        {
            findBox = new TextBox { Width = 210, Height = 30, FontSize = 13 }; System.Windows.Automation.AutomationProperties.SetName(findBox, "Find"); findCount = Look.Words("", 12, "Dim"); findCount.TextWrapping = TextWrapping.NoWrap; findCount.MinWidth = 72; findCount.Margin = new Thickness(10, 0, 4, 0); findCount.VerticalAlignment = VerticalAlignment.Center;
            findCase = TextToggle("Aa", "Match upper and lower case"); findWord = TextToggle("ab|", "Whole words only"); var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(findBox); row.Children.Add(findCount); row.Children.Add(Look.Tool("up", "Previous (Shift+F3)", delegate { FindStep(-1); })); row.Children.Add(Look.Tool("down", "Next (F3)", delegate { FindStep(1); })); row.Children.Add(findCase); row.Children.Add(findWord); row.Children.Add(Look.Tool("close", "Close (Esc)", HideFind));
            findBar = new Border { Child = row, Padding = new Thickness(8, 6, 6, 6), BorderThickness = new Thickness(1, 0, 1, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 24, 0), Visibility = Visibility.Collapsed, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 8, ShadowDepth = 3, Direction = 300, Opacity = 0.25 } }; findBar.SetResourceReference(Border.BackgroundProperty, "Bar"); findBar.SetResourceReference(Border.BorderBrushProperty, "Line"); stage.Children.Add(findBar);
            findDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) }; findDelay.Tick += delegate { FindNow(); }; findBox.TextChanged += delegate { findDelay.Stop(); findDelay.Start(); };
            findBar.PreviewKeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Escape) { HideFind(); e.Handled = true; } else if (e.Key == Key.Enter && e.OriginalSource == findBox) { FindStep((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1); e.Handled = true; } };
        }

        ToggleButton TextToggle(string text, string tip) { var b = new ToggleButton { Style = Look.Style("ToolToggle"), Content = new TextBlock { Text = text, FontSize = 13 }, ToolTip = tip }; System.Windows.Automation.AutomationProperties.SetName(b, tip); b.Click += delegate { FindNow(); }; return b; }

        // ------------------------------------------------------------------ finding

        public void ShowFind(string text = null)
        {
            if (View == null) return; findBar.Visibility = Visibility.Visible; if (text != null) { findBox.Text = text; FindNow(); } Focus(findBox); findBox.SelectAll(); Spot a, b; if (text != null || !View.Selection(out a, out b) || a.Page != b.Page || b.Pos - a.Pos > 100) return;
            View.GetSelectedText(delegate(string s) { if (s.Length > 0 && s.IndexOf('\n') < 0 && findBar.Visibility == Visibility.Visible) { findBox.Text = s.Trim(); findBox.SelectAll(); FindNow(); } });
        }

        void Focus(UIElement e) { e.Focus(); Keyboard.Focus(e); }

        public void HideFind() { if (findBar == null || findBar.Visibility != Visibility.Visible) return; findBar.Visibility = Visibility.Collapsed; findDelay.Stop(); Finder.Clear(); View.Focus(); }
        public bool IsFinding { get { return findBar != null && findBar.Visibility == Visibility.Visible; } }

        void FindNow() { findDelay.Stop(); Finder.Search(findBox.Text, findCase.IsChecked == true, findWord.IsChecked == true); }

        public void FindStep(int by) { if (View == null) return; if (!IsFinding) { ShowFind(); return; } if (findDelay.IsEnabled || Finder.Query != findBox.Text) FindNow(); else Finder.Step(by); }

        void ShowCount()
        {
            bool none = Finder.Query.Length > 0 && Finder.Count == 0 && !Finder.Busy; findCount.Text = Finder.Query.Length == 0 ? "" : none ? "Not found" : Finder.Count == 0 ? "Searching…" : Finder.Index.ToString("N0") + " of " + Finder.Count.ToString("N0") + (Finder.Busy ? "…" : "");
        }

        // ------------------------------------------------------------------ following the view

        void Dragged(object o, ScrollEventArgs e) { if (!syncing && View != null) View.ScrollTo(level.Value, upright.Value); }

        void Sync()
        {
            syncing = true; double h = Math.Max(0, View.ExtentHeight - View.ActualHeight), w = Math.Max(0, View.ExtentWidth - View.ActualWidth); upright.Maximum = h; upright.ViewportSize = View.ActualHeight; upright.LargeChange = Math.Max(1, View.ActualHeight - 48); upright.SmallChange = 48; upright.Value = View.OffsetY; upright.Visibility = h > 0.5 ? Visibility.Visible : Visibility.Hidden;
            level.Maximum = w; level.ViewportSize = View.ActualWidth; level.LargeChange = Math.Max(1, View.ActualWidth - 48); level.SmallChange = 48; level.Value = View.OffsetX; level.Visibility = w > 0.5 ? Visibility.Visible : Visibility.Collapsed; syncing = false; MarkOutline(); Tell();
        }

        void MarkOutline() { if (outline == null || !outline.IsVisible) return; int p; double o; View.GetPosition(out p, out o); if (View.Current != p) { p = View.Current; o = 0; } PageSize z = Doc.Sizes[p]; outline.Follow(p, Math.Max(0, o) * z.H + 40 / View.Zoom); }

        void Turned() { thumbs.Follow(View.Current); if (ShowsNotes) LoadNotes(); Tell(); }

        // ------------------------------------------------------------------ notes of slides

        public void ShowNotes(bool on)
        {
            on = on && HasNotes; if (on == ShowsNotes) return; ShowsNotes = on;
            if (on && notesFrame == null)
            {
                notesBox = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Top, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(12, 8, 6, 8), FontFamily = new FontFamily("Segoe UI"), FontSize = 14 }; System.Windows.Automation.AutomationProperties.SetName(notesBox, "Notes");
                var grip = new GridSplitter { Height = 5, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Stretch, ResizeDirection = GridResizeDirection.Rows, ResizeBehavior = GridResizeBehavior.PreviousAndCurrent }; var g = new Grid(); g.Children.Add(notesBox); notesFrame = new Border { Child = g, BorderThickness = new Thickness(0, 1, 0, 0) }; notesFrame.SetResourceReference(Border.BackgroundProperty, "Panel"); notesFrame.SetResourceReference(Border.BorderBrushProperty, "Line"); SetRow(notesFrame, 2); SetRow(grip, 2); main.Children.Add(notesFrame); main.Children.Add(grip); notesFrame.Tag = grip; grip.DragCompleted += delegate { Settings.NotesHeight = Math.Max(60, notesRow.ActualHeight); };
            }
            notesFrame.Visibility = on ? Visibility.Visible : Visibility.Collapsed; ((UIElement)notesFrame.Tag).Visibility = notesFrame.Visibility; notesRow.MinHeight = on ? 60 : 0; notesRow.Height = new GridLength(on ? Settings.NotesHeight : 0); if (on) LoadNotes(); Tell();
        }


        void LoadNotes() { int p = View.Current; Doc.Ask(this, "notes", Job.Words, delegate(Document d, Job j) { return d.GetNotes(p); }, delegate(string s) { if (View != null && View.Current == p && notesBox != null) { notesBox.Text = string.IsNullOrWhiteSpace(s) ? "No notes for this slide." : s; notesBox.ScrollToHome(); } }); }

        // ------------------------------------------------------------------ moving through the document

        double[] Here() { int p; double o; View.GetPosition(out p, out o); return new[] { p, o }; }

        /// <summary>Goes somewhere and remembers where the reader came from.</summary>
        public void Jump(LinkTarget t)
        {
            if (View == null) return; if (t.Page < 0) { if (!string.IsNullOrEmpty(t.Uri)) Follow(t); return; } double[] was = Here(); View.GoTo(t.Page, t.Y, t.X); double[] now = Here(); if (was[0] == now[0] && Math.Abs(was[1] - now[1]) < 0.02) return; back.Add(was); if (back.Count > 100) back.RemoveAt(0); forth.Clear(); Tell();
        }

        public bool CanGoBack { get { return back.Count > 0; } }
        public bool CanGoForth { get { return forth.Count > 0; } }
        public void GoBack() { Swap(back, forth); }
        public void GoForth() { Swap(forth, back); }
        void Swap(List<double[]> from, List<double[]> to) { if (View == null || from.Count == 0) return; double[] p = from[from.Count - 1]; from.RemoveAt(from.Count - 1); to.Add(Here()); View.SetPosition((int)p[0], p[1]); Tell(); }

        void Follow(LinkTarget t) { if (t.Page >= 0) Jump(t); else if (!string.IsNullOrEmpty(t.Uri)) Shell.Follow(window, t.Uri, File); }

        string Describe(LinkArea l) { if (l.Target.Uri != null) return string.IsNullOrEmpty(l.Tip) || l.Tip == l.Target.Uri ? l.Target.Uri : l.Tip + "  –  " + l.Target.Uri; return l.Target.Page >= 0 && l.Target.Page < Doc.Labels.Length ? "Go to page " + Doc.Labels[l.Target.Page] : l.Tip ?? ""; }

        // ------------------------------------------------------------------ menu and clipboard

        void Menu(object o, MouseButtonEventArgs e)
        {
            LinkArea l = View.LinkUnderMouse(); var m = new ContextMenu(); m.Items.Add(Entry("Copy", "Ctrl+C", View.HasSelection, Copy)); m.Items.Add(Entry("Select all", "Ctrl+A", true, View.SelectAll)); if (l != null && l.Target.Uri != null) m.Items.Add(Entry("Copy link address", "", true, delegate { ToClipboard(l.Target.Uri); }));
            m.Items.Add(new Separator()); m.Items.Add(Entry("Find…", "Ctrl+F", true, delegate { ShowFind(); })); m.Items.Add(Entry("Print…", "Ctrl+P", true, Print)); m.Items.Add(new Separator()); m.Items.Add(Entry("Back", "Alt+Left", CanGoBack, GoBack)); m.Items.Add(Entry("Forward", "Alt+Right", CanGoForth, GoForth)); m.PlacementTarget = View; m.IsOpen = true; e.Handled = true;
        }

        public static MenuItem Entry(string text, string keys, bool enabled, Action click) { var i = new MenuItem { Header = text, InputGestureText = keys, IsEnabled = enabled }; i.Click += delegate { click(); }; return i; }

        public void Copy() { if (View != null) View.GetSelectedText(ToClipboard); }

        public static void ToClipboard(string s)
        {
            if (string.IsNullOrEmpty(s)) return;
            // Another program may be using the clipboard at this moment.
            for (int i = 0; i < 6; i++) { try { Clipboard.SetDataObject(new DataObject(DataFormats.UnicodeText, s), true); return; } catch (System.Runtime.InteropServices.COMException) { System.Threading.Thread.Sleep(40); } }
        }

        public void Recolor() { if (View != null) View.Recolor(); }
    }
}
