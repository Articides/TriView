using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TriView.App
{
    /// <summary>The window: tabs, toolbar, and the open documents or the start page.</summary>
    sealed class MainWindow : Window
    {
        readonly StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal }; readonly ScrollViewer tabRow, startPage = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false }; readonly Grid body = new Grid(), start = new Grid(); readonly Border bar = new Border(), strip = new Border(), hint = new Border { Visibility = Visibility.Collapsed };
        readonly List<DocumentPane> panes = new List<DocumentPane>(); readonly Dictionary<DocumentPane, Border> heads = new Dictionary<DocumentPane, Border>(); readonly TextBox pageBox = new TextBox { Width = 50, Height = 32, FontSize = 14, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, BorderThickness = new Thickness(1, 0, 1, 0) }; readonly TextBlock pageCount = Look.Words("", 14, "Dim"), zoomText = Look.Words("", 13, "Text");
        DispatcherTimer tidy; readonly DockPanel tools = new DockPanel { LastChildFill = false }; readonly List<FrameworkElement> needsFile = new List<FrameworkElement>(), spare = new List<FrameworkElement>(), extra = new List<FrameworkElement>(); readonly List<Button> worded = new List<Button>(); readonly System.Windows.Shapes.Rectangle progress = new System.Windows.Shapes.Rectangle { Height = 3, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, SnapsToDevicePixels = true }; Button more, notes, present; bool typing, full, ending; WindowState before; Slideshow show;

        public DocumentPane Active { get; private set; }
        /// <summary>The slideshow that is running, or null.</summary>
        public Slideshow Presenting { get { return show; } }

        public MainWindow()
        {
            Title = "TriView"; MinWidth = 560; MinHeight = 360; FontFamily = Look.Face; FontSize = 13; UseLayoutRounding = true; AllowDrop = true; Icon = Look.AppIcon(); SetResourceReference(BackgroundProperty, "Canvas"); SetResourceReference(ForegroundProperty, "Text");
            Rect r = Settings.Window, screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight); if (!r.IsEmpty && screen.Contains(new Point(r.X + r.Width / 2, r.Y + 20))) { WindowStartupLocation = WindowStartupLocation.Manual; Left = r.X; Top = r.Y; Width = r.Width; Height = r.Height; } else { WindowStartupLocation = WindowStartupLocation.CenterScreen; Width = Math.Min(1240, SystemParameters.WorkArea.Width * 0.92); Height = Math.Min(860, SystemParameters.WorkArea.Height * 0.92); } if (Settings.Maximized) WindowState = WindowState.Maximized;
            tabRow = new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }; tabRow.PreviewMouseWheel += delegate(object o, MouseWheelEventArgs e) { tabRow.ScrollToHorizontalOffset(tabRow.HorizontalOffset - e.Delta); e.Handled = true; };
            strip.Child = tabRow; strip.Padding = new Thickness(8, 7, 8, 0); strip.SetResourceReference(Border.BackgroundProperty, "Strip"); var under = new Grid(); under.Children.Add(Tools()); under.Children.Add(progress); bar.Child = under; bar.BorderThickness = new Thickness(0, 0, 0, 1); bar.SizeChanged += delegate { Squeeze(); Progress(); }; bar.SetResourceReference(Border.BackgroundProperty, "Bar"); bar.SetResourceReference(Border.BorderBrushProperty, "Line");
            Button menu = null; menu = Look.Tool("more", "Menu", delegate { Menu(menu); }); menu.HorizontalAlignment = HorizontalAlignment.Right; menu.VerticalAlignment = VerticalAlignment.Top; menu.Margin = new Thickness(0, 46, 30, 0); start.Children.Add(startPage); start.Children.Add(menu); TextBlock t = Look.Words("Esc or F11 ends full screen", 13, "Text"); hint.Child = t; hint.Padding = new Thickness(14, 7, 14, 8); hint.HorizontalAlignment = HorizontalAlignment.Center; hint.VerticalAlignment = VerticalAlignment.Top; hint.IsHitTestVisible = false; hint.SetResourceReference(Border.BackgroundProperty, "Bar"); Panel.SetZIndex(hint, 10);
            var all = new DockPanel(); DockPanel.SetDock(strip, Dock.Top); DockPanel.SetDock(bar, Dock.Top); all.Children.Add(strip); all.Children.Add(bar); body.Children.Add(start); body.Children.Add(hint); all.Children.Add(body); Content = all; Look.Changed += Recolor; Refresh();
        }

        protected override void OnSourceInitialized(EventArgs e) { base.OnSourceInitialized(e); Native.DarkTitle(this, true); var s = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource; if (s != null) s.AddHook(Sideways); }

        /// <summary>Scrolling to the side with a touchpad or a tilting wheel: Windows reports it in a message that WPF does not pass on.</summary>
        IntPtr Sideways(IntPtr h, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message != 0x020E || Active == null || Active.View == null || !Active.View.IsVisible) return IntPtr.Zero; PageView v = Active.View; long at = l.ToInt64(); Point p = v.PointFromScreen(new Point((short)at, (short)(at >> 16)));
            if (p.X < 0 || p.Y < 0 || p.X > v.ActualWidth || p.Y > v.ActualHeight) return IntPtr.Zero; v.ScrollBy((short)(w.ToInt64() >> 16), 0); handled = true; return IntPtr.Zero;
        }

        void Recolor() { Native.DarkTitle(this, true); foreach (DocumentPane p in panes) p.Recolor(); }

        /// <summary>The toolbar: on the left where the reader is, on the right what can be done.</summary>
        FrameworkElement Tools()
        {
            tools.Margin = new Thickness(8, 7, 8, 9); var left = new StackPanel { Orientation = Orientation.Horizontal }; var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); tools.Children.Add(right); tools.Children.Add(left);
            left.Children.Add(Need(Look.Tool("sidebar", "Sidebar (F4)", delegate { Do("sidebar"); }))); left.Children.Add(Word(Look.ToolWord("Tool", "open", "Open", "Open (Ctrl+O)", delegate { Do("open"); })));
            // The page number and its two arrows are one control.
            System.Windows.Automation.AutomationProperties.SetName(pageBox, "Page"); pageCount.VerticalAlignment = VerticalAlignment.Center; pageCount.Margin = new Thickness(10, 0, 10, 0); pageCount.TextWrapping = TextWrapping.NoWrap; Button up = Look.Tool("up", "Previous page", delegate { Do("previous"); }), down = Look.Tool("down", "Next page", delegate { Do("next"); }); up.Margin = down.Margin = new Thickness(0); up.MinWidth = down.MinWidth = 32;
            var place = new StackPanel { Orientation = Orientation.Horizontal }; place.Children.Add(up); place.Children.Add(pageBox); place.Children.Add(pageCount); place.Children.Add(down); var frame = new Border { Child = place, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2), Margin = new Thickness(10, 0, 0, 0), Height = 34 }; frame.SetResourceReference(Border.BorderBrushProperty, "Line"); frame.SetResourceReference(Border.BackgroundProperty, "Input"); left.Children.Add(Need(frame));
            var zoom = new Button { Style = Look.Style("Tool"), Content = zoomText, MinWidth = 58, ToolTip = "Zoom" }; System.Windows.Automation.AutomationProperties.SetName(zoom, "Zoom"); zoom.Click += delegate { ZoomMenu(zoom); }; right.Children.Add(Spare(Need(Look.Tool("minus", "Smaller (Ctrl+-)", delegate { Do("zoom-out"); })))); right.Children.Add(Need(zoom)); right.Children.Add(Spare(Need(Look.Tool("plus", "Larger (Ctrl++)", delegate { Do("zoom-in"); })))); right.Children.Add(Look.Divider());
            right.Children.Add(Extra(Need(Look.Tool("rotate", "Turn right (Ctrl+R)", delegate { Do("rotate"); })))); right.Children.Add(Extra(Need(Look.Tool("pairs", "Two pages side by side", delegate { Do("pairs"); })))); right.Children.Add(notes = Word(Look.ToolWord("Tool", "notes", "Notes", "Speaker notes", delegate { Do("notes"); })));
            right.Children.Add(Need(Word(Look.ToolWord("Tool", "search", "Find", "Find (Ctrl+F)", delegate { Do("find"); })))); right.Children.Add(Need(Word(Look.ToolWord("Tool", "print", "Print", "Print (Ctrl+P)", delegate { Do("print"); })))); right.Children.Add(present = Word(Look.ToolWord("ToolPrimary", "present", "Present", "Slideshow (F5)", delegate { Do("present"); }))); more = Look.Tool("more", "Menu", delegate { Menu(more); }); right.Children.Add(more);
            pageBox.GotKeyboardFocus += delegate { typing = true; pageBox.SelectAll(); }; pageBox.LostKeyboardFocus += delegate { typing = false; Refresh(); }; pageBox.KeyDown += delegate(object o, KeyEventArgs e) { if (e.Key == Key.Enter) { GoToTyped(); e.Handled = true; } else if (e.Key == Key.Escape && Active != null && Active.View != null) { Active.View.Focus(); e.Handled = true; } }; return tools;
        }

        T Need<T>(T e) where T : FrameworkElement { needsFile.Add(e); return e; }
        T Spare<T>(T e) where T : FrameworkElement { spare.Add(e); return e; }
        T Extra<T>(T e) where T : FrameworkElement { extra.Add(e); return e; }
        Button Word(Button b) { worded.Add(b); return b; }

        /// <summary>A narrow window first loses the words on the buttons, then the buttons that the menu has as well.</summary>
        void Squeeze()
        {
            double w = bar.ActualWidth; if (w < 1) return; foreach (Button b in worded) ((TextBlock)b.Tag).Visibility = w >= 900 ? Visibility.Visible : Visibility.Collapsed; foreach (FrameworkElement e in extra) e.Visibility = w >= 720 ? Visibility.Visible : Visibility.Collapsed; foreach (FrameworkElement e in spare) e.Visibility = w >= 640 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>The line under the toolbar: how much of the file lies behind the reader, in the colour of its kind.</summary>
        void Progress()
        {
            PageView v = Active == null ? null : Active.View; if (v == null || v.ExtentHeight < 1) { progress.Width = 0; return; } double part = Math.Max(0, Math.Min(1, (v.OffsetY + v.ActualHeight) / v.ExtentHeight)); progress.Width = Math.Round(bar.ActualWidth * part); progress.Fill = new SolidColorBrush(Look.ColorOf(Active.Kind));
        }

        void GoToTyped() { if (Active == null || Active.View == null) return; string t = pageBox.Text.Trim(); int p = Array.FindIndex(Active.Doc.Labels, delegate(string l) { return string.Equals(l, t, StringComparison.OrdinalIgnoreCase); }), n; if (p < 0 && int.TryParse(t, out n)) p = Math.Max(1, Math.Min(Active.View.PageCount, n)) - 1; if (p >= 0) Active.Jump(new LinkTarget { Page = p }); Active.View.Focus(); }

        // ------------------------------------------------------------------ menus

        void ZoomMenu(Button b)
        {
            if (Active == null || Active.View == null) return; PageView v = Active.View; var m = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom }; Fit[] fits = { Fit.Auto, Fit.Width, Fit.Page }; string[] names = { "Automatic", "Fit width", "Fit page" }, keys = { "", "Ctrl+1", "Ctrl+2" }; for (int i = 0; i < 3; i++) { Fit f = fits[i]; MenuItem e = DocumentPane.Entry(names[i], keys[i], true, delegate { v.SetFit(f); }); e.IsChecked = v.Fit == f; m.Items.Add(e); } m.Items.Add(new Separator());
            foreach (int z in new[] { 50, 75, 100, 125, 150, 200, 300, 400 }) { int k = z; MenuItem e = DocumentPane.Entry(k + " %", k == 100 ? "Ctrl+0" : "", true, delegate { v.SetZoom(k / 100.0); }); e.IsChecked = v.Fit == Fit.Free && Math.Abs(v.Zoom * 100 - k) < 0.5; m.Items.Add(e); } m.IsOpen = true;
        }

        void Menu(Button b) { ContextMenu m = MakeMenu(); m.PlacementTarget = b; m.Placement = PlacementMode.Bottom; m.IsOpen = true; }

        MenuItem Command(string text, string keys, string what, bool enabled, bool marked = false) { MenuItem e = DocumentPane.Entry(text, keys, enabled, delegate { Do(what); }); e.IsChecked = marked; return e; }

        /// <summary>The menu with everything that has no button, and what is worth finding by name.</summary>
        public ContextMenu MakeMenu()
        {
            DocumentPane p = Active; PageView v = p == null ? null : p.View; bool some = v != null; var m = new ContextMenu(); m.Items.Add(Command("Open…", "Ctrl+O", "open", true)); var recent = new MenuItem { Header = "Recent files", IsEnabled = Settings.Recent.Count > 0 };
            for (int i = 0; i < Settings.Recent.Count && i < 12; i++) { string f = Settings.Recent[i].File; MenuItem e = DocumentPane.Entry(Path.GetFileName(f), "", true, delegate { Open(f); }); e.ToolTip = f; recent.Items.Add(e); } m.Items.Add(recent); m.Items.Add(new Separator());
            m.Items.Add(Command("Print…", "Ctrl+P", "print", some)); m.Items.Add(Command("Slideshow", "F5", "present", some)); m.Items.Add(Command("Slideshow from this page", "Shift+F5", "present-here", some)); m.Items.Add(Command("Full screen", "F11", "full", true, full)); m.Items.Add(new Separator());
            m.Items.Add(Command("Turn right", "Ctrl+R", "rotate", some)); m.Items.Add(Command("Turn left", "Ctrl+Shift+R", "rotate-back", some)); m.Items.Add(Command("Two pages side by side", "", "pairs", some, some && v.Pairs)); m.Items.Add(new Separator());
            m.Items.Add(Command("Show in folder", "", "folder", p != null)); m.Items.Add(Command("Read the file again", "", "reload", p != null && p.State != PaneState.Loading)); m.Items.Add(Command("Properties", "", "facts", some)); m.Items.Add(new Separator());
            var theme = new MenuItem { Header = "Theme" }; string[] names = { "Like Windows", "Light", "Dark" }, values = { "system", "light", "dark" }; for (int i = 0; i < 3; i++) { string t = values[i]; MenuItem e = DocumentPane.Entry(names[i], "", true, delegate { SetTheme(t); }); e.IsChecked = Settings.Theme == t; theme.Items.Add(e); } m.Items.Add(theme);
            m.Items.Add(Command(OpenWith.IsOn() ? "Remove from “Open with”…" : "Show in “Open with”…", "", "open-with", true)); m.Items.Add(Command("About TriView", "", "about", true)); return m;
        }

        static void SetTheme(string t) { Settings.Theme = t; Look.Refresh(); Settings.Save(); }

        // ------------------------------------------------------------------ files

        public void Open(string file)
        {
            try { file = Path.GetFullPath(file); } catch (Exception x) { if (!(x is ArgumentException || x is NotSupportedException || x is PathTooLongException)) throw; Dialogs.Tell(this, "This is not a file name", file); return; }
            DocumentPane p = panes.Find(delegate(DocumentPane q) { return string.Equals(q.File, file, StringComparison.OrdinalIgnoreCase); }); if (p == null) { p = new DocumentPane(this, file); panes.Add(p); p.Visibility = Visibility.Collapsed; body.Children.Add(p); p.Changed += Refresh; MakeHead(p); } Activate(p);
        }

        void Browse() { var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Filter = "PDF, Word and PowerPoint files|*.pdf;*.docx;*.docm;*.dotx;*.dotm;*.pptx;*.pptm;*.ppsx;*.ppsm;*.potx;*.potm|All files|*.*" }; if (d.ShowDialog(this) == true) foreach (string f in d.FileNames) Open(f); }

        public void Activate(DocumentPane p) { Active = p; foreach (DocumentPane q in panes) { q.Visibility = q == p ? Visibility.Visible : Visibility.Collapsed; if (q != p && q.View != null && q.View.Hide() > 16 << 20) Tidy(); } if (p != null) { p.Shown(); if (p.View != null) p.View.Unhide(); } Refresh(); if (p == null) { Focus(); return; } if (p.View != null) p.View.Focus(); Border h; if (heads.TryGetValue(p, out h)) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(h.BringIntoView)); }
        public void Opened(DocumentPane p) { Settings.Save(); }
        /// <summary>Closes a file. False when somebody would rather keep it open.</summary>
        public bool Close(DocumentPane p)
        {
            int i = panes.IndexOf(p); if (i < 0) return true; if (!p.MayClose()) return false; i = panes.IndexOf(p); if (i < 0) return true; p.Close(); panes.RemoveAt(i); body.Children.Remove(p); tabs.Children.Remove(heads[p]); heads.Remove(p); Settings.Save(); Tidy(); if (panes.Count == 0) SetFull(false); if (Active == p) Activate(panes.Count == 0 ? null : panes[Math.Min(i, panes.Count - 1)]); return true;
        }

        /// <summary>Gives the memory of closed files and dropped pictures back to Windows after a moment.</summary>
        void Tidy()
        {
            if (tidy == null) { tidy = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(2) }; tidy.Tick += delegate { tidy.Stop(); GC.Collect(2, GCCollectionMode.Forced, false); }; } tidy.Stop(); tidy.Start();
        }

        void MakeHead(DocumentPane p)
        {
            TextBlock t = Look.Words(p.Name, 14, "StripText"); t.FontStretch = FontStretches.SemiCondensed; t.TextWrapping = TextWrapping.NoWrap; t.TextTrimming = TextTrimming.CharacterEllipsis; t.MaxWidth = 210; t.VerticalAlignment = VerticalAlignment.Center; t.Margin = new Thickness(9, 0, 8, 0); Button x = Look.Tool("close", "Close (Ctrl+W)", delegate { Close(p); }); x.MinWidth = 22; x.Height = 22; x.Padding = new Thickness(3, 0, 3, 0);
            var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(Look.Badge(Look.KindOf(p.File), 16)); row.Children.Add(t); row.Children.Add(x); var h = new Border { Child = row, Padding = new Thickness(9, 6, 7, 7), Margin = new Thickness(0, 0, 3, 0), CornerRadius = new CornerRadius(1, 11, 0, 0), ToolTip = p.File }; h.MouseDown += delegate(object o, MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Middle) Close(p); else if (e.ChangedButton == MouseButton.Left) Activate(p); }; heads[p] = h; tabs.Children.Add(h); h.MouseEnter += delegate { Mark(p, h); }; h.MouseLeave += delegate { Mark(p, h); };
            h.MouseRightButtonUp += delegate(object o, MouseButtonEventArgs e)
            {
                e.Handled = true; var m = new ContextMenu { PlacementTarget = h }; m.Items.Add(DocumentPane.Entry("Close", "Ctrl+W", true, delegate { Close(p); })); m.Items.Add(DocumentPane.Entry("Close the others", "", panes.Count > 1, delegate { foreach (DocumentPane q in panes.ToArray()) if (q != p && !Close(q)) return; Activate(p); })); m.Items.Add(new Separator()); m.Items.Add(DocumentPane.Entry("Show in folder", "", true, delegate { ShowInFolder(p.File); })); m.Items.Add(DocumentPane.Entry("Copy path", "", true, delegate { DocumentPane.ToClipboard(p.File); })); m.IsOpen = true;
            };
        }

        /// <summary>The tab in front has the colour of the toolbar, as if both were one sheet.</summary>
        void Mark(DocumentPane p, Border h)
        {
            bool front = p == Active; h.SetResourceReference(Border.BackgroundProperty, front ? "Bar" : h.IsMouseOver ? "TabHot" : "Tab"); var row = (StackPanel)h.Child; var t = (TextBlock)row.Children[1]; t.SetResourceReference(TextBlock.ForegroundProperty, front ? "Text" : "StripText"); t.FontWeight = front ? FontWeights.SemiBold : FontWeights.Normal; ((Button)row.Children[2]).SetResourceReference(ForegroundProperty, front ? "Text" : "StripText");
        }

        void ShowInFolder(string file)
        {
            string folder = Path.GetDirectoryName(file); if (!File.Exists(file) && !Directory.Exists(folder)) { Dialogs.Tell(this, "The folder does not exist any more", folder); return; }
            try { Process.Start(new ProcessStartInfo("explorer.exe", File.Exists(file) ? "/select,\"" + file + "\"" : "\"" + folder + "\"") { UseShellExecute = false }); } catch (System.ComponentModel.Win32Exception x) { Dialogs.Tell(this, "The folder cannot be shown", x.Message); }
        }

        // ------------------------------------------------------------------ what the window shows

        void Refresh()
        {
            bool some = panes.Count > 0; strip.Visibility = bar.Visibility = some && !full ? Visibility.Visible : Visibility.Collapsed; start.Visibility = some ? Visibility.Collapsed : Visibility.Visible; if (!some) startPage.Content = StartPage(); foreach (KeyValuePair<DocumentPane, Border> h in heads) Mark(h.Key, h.Value);
            Title = Active == null ? "TriView" : Active.Name + " – TriView"; PageView v = Active == null ? null : Active.View; foreach (FrameworkElement e in needsFile) e.IsEnabled = v != null; Progress(); present.Visibility = v != null && Active.Kind == "PowerPoint" ? Visibility.Visible : Visibility.Collapsed; notes.Visibility = Active != null && Active.HasNotes ? Visibility.Visible : Visibility.Collapsed; if (v == null) { pageCount.Text = zoomText.Text = pageBox.Text = ""; return; }
            string label = Active.Doc.Labels[v.Current], number = (v.Current + 1).ToString(); if (!typing) pageBox.Text = label; pageCount.Text = label == number ? "of " + v.PageCount : "(" + number + " of " + v.PageCount + ")"; zoomText.Text = Math.Round(v.Zoom * 100) + " %";
        }

        /// <summary>The window without a file: the front of the cabinet, and beside it what was read last.</summary>
        UIElement StartPage()
        {
            var all = new Grid(); all.SetBinding(MinHeightProperty, new System.Windows.Data.Binding("ViewportHeight") { Source = startPage }); all.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.36, GridUnitType.Star), MinWidth = 220, MaxWidth = 340 }); all.ColumnDefinitions.Add(new ColumnDefinition());
            var front = new StackPanel { Margin = new Thickness(32, 44, 28, 32) }; TextBlock a = Look.Words("TriView", 46, "StripText"); a.FontWeight = FontWeights.Bold; a.FontStretch = FontStretches.Condensed; front.Children.Add(a);
            var kinds = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 34) }; foreach (string k in new[] { "Word", "PowerPoint", "PDF" }) { FrameworkElement l = Look.Badge(k, 20); l.Margin = new Thickness(0, 0, 5, 0); kinds.Children.Add(l); } front.Children.Add(kinds);
            Button o = Look.ToolWord("Primary", "open", "Open a file", "Open (Ctrl+O)", Browse); o.HorizontalAlignment = HorizontalAlignment.Stretch; o.Height = 44; o.FontSize = 16; front.Children.Add(o); TextBlock b = Look.Words("Or drop files anywhere in this window.", 13, "StripText"); b.Opacity = 0.8; b.Margin = new Thickness(0, 12, 0, 0); front.Children.Add(b); var cabinet = new Border { Child = front }; cabinet.SetResourceReference(Border.BackgroundProperty, "Strip"); all.Children.Add(cabinet); var sheet = new Border(); sheet.SetResourceReference(Border.BackgroundProperty, "Bar"); Grid.SetColumn(sheet, 1); all.Children.Add(sheet);
            var p = new StackPanel { Margin = new Thickness(36, 50, 36, 32), MaxWidth = 1000 }; Grid.SetColumn(p, 1); all.Children.Add(p); var head = new DockPanel { Margin = new Thickness(0, 0, 40, 12) }; TextBlock c = Look.Words(Settings.Recent.Count == 0 ? "Nothing opened yet" : "Recently opened", 22, "Text"); c.FontWeight = FontWeights.SemiBold; c.FontStretch = FontStretches.SemiCondensed;
            if (Settings.Recent.Count == 0) { head.Children.Add(c); p.Children.Add(head); p.Children.Add(Look.Words("Your files will be listed here with the page you stopped at. Open one again and you are back on that page.", 14, "Dim")); return all; }
            Button none = Look.Labelled("Tool", "Clear list", delegate { Settings.Recent.Clear(); Settings.Save(); Refresh(); }); DockPanel.SetDock(none, Dock.Right); head.Children.Add(none); head.Children.Add(c); p.Children.Add(head); DateTime today = DateTime.Today;
            foreach (RecentFile f in Settings.Recent)
            {
                RecentFile r = f; string file = f.File; var row = new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); FrameworkElement k = Look.Badge(r.Kind.Length > 0 ? r.Kind : Look.KindOf(file), 22); row.Children.Add(k);
                var two = new StackPanel { Margin = new Thickness(14, 0, 16, 0) }; TextBlock n = Look.Words(Path.GetFileName(file), 15, "Text"), d = Look.Words(Path.GetDirectoryName(file), 12, "Dim"); n.FontWeight = FontWeights.SemiBold; n.TextTrimming = d.TextTrimming = TextTrimming.CharacterEllipsis; n.TextWrapping = d.TextWrapping = TextWrapping.NoWrap; d.Margin = new Thickness(0, 2, 0, 0); two.Children.Add(n); two.Children.Add(d); Grid.SetColumn(two, 1); row.Children.Add(two);
                DateTime day = r.When.ToLocalTime(); string when = r.When.Ticks == 0 ? "" : day.Date == today ? "Today, " + day.ToString("t") : day.Date == today.AddDays(-1) ? "Yesterday" : day.ToString("d MMM" + (day.Year == today.Year ? "" : " yyyy")); var at = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; TextBlock w1 = Look.Words(when, 13, "Text"), w2 = Look.Words((r.Kind == "PowerPoint" ? "Slide " : "Page ") + (r.Page + 1), 12, "Dim"); w1.TextAlignment = w2.TextAlignment = TextAlignment.Right; w2.Margin = new Thickness(0, 2, 0, 0); at.Children.Add(w1); at.Children.Add(w2); Grid.SetColumn(at, 2); row.Children.Add(at);
                var e = new Button { Style = Look.Style("Row"), Content = row, Margin = new Thickness(-12, 0, -12, 0), Padding = new Thickness(12, 9, 12, 10) }; System.Windows.Automation.AutomationProperties.SetName(e, Path.GetFileName(file)); e.Click += delegate { Open(file); }; var line = new Border { Child = e, BorderThickness = new Thickness(0, 1, 0, 0) }; line.SetResourceReference(Border.BorderBrushProperty, "Line"); p.Children.Add(line);
                e.MouseRightButtonUp += delegate(object x, MouseButtonEventArgs y) { y.Handled = true; var m = new ContextMenu { PlacementTarget = e }; m.Items.Add(DocumentPane.Entry("Open", "", true, delegate { Open(file); })); m.Items.Add(DocumentPane.Entry("Show in folder", "", true, delegate { ShowInFolder(file); })); m.Items.Add(DocumentPane.Entry("Remove from this list", "", true, delegate { Settings.Recent.Remove(r); Settings.Save(); Refresh(); })); m.IsOpen = true; };
            }
            return all;
        }

        /// <summary>Shows the pages on the whole screen, without tabs and toolbar.</summary>
        public void SetFull(bool on)
        {
            if (on == full || on && Active == null) return; full = on;
            if (on)
            {
                before = WindowState; WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal; WindowState = WindowState.Maximized; hint.Visibility = Visibility.Visible; var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) }; t.Tick += delegate { t.Stop(); hint.Visibility = Visibility.Collapsed; }; t.Start();
            }
            else { hint.Visibility = Visibility.Collapsed; WindowState = WindowState.Normal; WindowStyle = WindowStyle.SingleBorderWindow; ResizeMode = ResizeMode.CanResize; if (before == WindowState.Maximized) WindowState = WindowState.Maximized; }
            Refresh(); if (Active != null && Active.View != null) Active.View.Focus();
        }

        void Present(bool fromStart)
        {
            if (show != null) return; DocumentPane p = Active; show = new Slideshow(this, p, true) { Owner = this }; if (fromStart) show.Press(Key.Home); show.Closed += delegate { int page = show.Page; show = null; if (p.View != null && p.View.Current != page) p.View.GoTo(page); Activate(); if (p.View != null) p.View.Focus(); }; show.Show();
        }

        /// <summary>Another start of the program handed over its files.</summary>
        public void ComeForward() { if (show != null) show.Close(); if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this); Activate(); Native.ToFront(this); }

        // ------------------------------------------------------------------ commands

        public void Do(string what)
        {
            switch (what)
            {
                case "open": Browse(); return; case "theme": SetTheme(Look.Dark ? "light" : "dark"); return; case "full": SetFull(!full); return; case "open-with": OpenWith.Offer(this); Refresh(); return;
                case "about": Dialogs.Tell(this, "TriView " + GetType().Assembly.GetName().Version.ToString(2), "Opens Word, PowerPoint and PDF files in one window.\n\nSettings and the list of recent files are kept in\n" + Settings.Folder); return;
            }
            if (Active == null) return; if (what == "close") { Close(Active); return; } if (what == "tab" || what == "tab-back") { int i = panes.IndexOf(Active) + (what == "tab" ? 1 : panes.Count - 1); Activate(panes[i % panes.Count]); return; } if (what == "folder") { ShowInFolder(Active.File); return; } if (what == "reload") { if (Active.State != PaneState.Loading) Active.Reload(); return; }
            PageView v = Active.View; if (v == null) return; switch (what)
            {
                case "sidebar": Settings.Sidebar = !Settings.Sidebar; foreach (DocumentPane p in panes) p.ShowSidebar(Settings.Sidebar); break;
                case "previous": v.Step(-1); break; case "next": v.Step(1); break; case "zoom-in": v.ZoomIn(); break; case "zoom-out": v.ZoomOut(); break; case "zoom-100": v.SetZoom(1); break; case "fit-width": v.SetFit(Fit.Width); break; case "fit-page": v.SetFit(Fit.Page); break;
                case "rotate": v.SetTurn(v.Turn + 1); break; case "rotate-back": v.SetTurn(v.Turn + 3); break; case "pairs": v.SetPairs(!v.Pairs); break; case "notes": Active.ShowNotes(!Active.ShowsNotes); break; case "find": Active.ShowFind(); return; case "find-next": Active.FindStep(1); return; case "find-previous": Active.FindStep(-1); return; case "page": SetFull(false); pageBox.Focus(); return; case "copy": Active.Copy(); break; case "all": v.SelectAll(); break; case "back": Active.GoBack(); break; case "forward": Active.GoForth(); break;
                case "print": Active.Print(); break; case "present": Present(true); return; case "present-here": Present(false); return; case "facts": Active.ShowFacts(); return;
            }
            v.Focus();
        }

        /// <summary>What a key does, or null.</summary>
        public static string Command(Key k, bool ctrl, bool shift, bool alt, bool inText)
        {
            if (alt) return ctrl || shift ? null : k == Key.Left ? "back" : k == Key.Right ? "forward" : null; if (k == Key.F3) return shift ? "find-previous" : "find-next"; if (!ctrl) return k == Key.F4 ? "sidebar" : k == Key.F5 ? (shift ? "present-here" : "present") : k == Key.F11 ? "full" : null;
            if (shift) return k == Key.R ? "rotate-back" : k == Key.Tab ? "tab-back" : k == Key.OemPlus ? "zoom-in" : k == Key.OemMinus ? "zoom-out" : null;
            switch (k) { case Key.O: return "open"; case Key.W: case Key.F4: return "close"; case Key.P: return "print"; case Key.Tab: return "tab"; case Key.F: return "find"; case Key.G: return "page"; case Key.R: return "rotate"; case Key.OemPlus: case Key.Add: return "zoom-in"; case Key.OemMinus: case Key.Subtract: return "zoom-out"; case Key.D0: case Key.NumPad0: return "zoom-100"; case Key.D1: case Key.NumPad1: return "fit-width"; case Key.D2: case Key.NumPad2: return "fit-page"; case Key.C: return inText ? null : "copy"; case Key.A: return inText ? null : "all"; } return null;
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e); ModifierKeys m = Keyboard.Modifiers; string c = Command(e.Key == Key.System ? e.SystemKey : e.Key, (m & ModifierKeys.Control) != 0, (m & ModifierKeys.Shift) != 0, (m & ModifierKeys.Alt) != 0, Keyboard.FocusedElement is TextBox); if (c != null) { e.Handled = true; if (!e.IsRepeat || c.StartsWith("zoom") || c.StartsWith("find-") || c.StartsWith("tab")) Do(c); }
        }

        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.Handled || e.Key != Key.Escape) return; if (Active != null && Active.IsFinding) { Active.HideFind(); e.Handled = true; } else if (full) { SetFull(false); e.Handled = true; } else if (Active != null && Active.View != null && Active.View.HasSelection) { Active.View.ClearSelection(); e.Handled = true; } }

        protected override void OnDragOver(DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
        protected override void OnDrop(DragEventArgs e) { var f = e.Data.GetData(DataFormats.FileDrop) as string[]; e.Handled = true; if (f == null) return; Activate(); foreach (string x in f) if (File.Exists(x)) Open(x); }

        /// <summary>Writes down where everything is, before the window goes away.</summary>
        public void Remember() { ending = true; foreach (DocumentPane p in panes) p.Remember(); Settings.Maximized = (full ? before : WindowState) == WindowState.Maximized; if (!RestoreBounds.IsEmpty) Settings.Window = RestoreBounds; Settings.Save(); }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e); if (e.Cancel) return; if (!ending) foreach (DocumentPane p in panes.ToArray()) if (!p.MayClose()) { e.Cancel = true; return; } if (show != null) show.Close(); Remember(); foreach (DocumentPane p in panes) p.Close(); Look.Changed -= Recolor;
        }
    }
}
