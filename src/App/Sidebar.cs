using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TriView.App
{
    /// <summary>A small picture of a page. It is painted when it comes into view.</summary>
    sealed class Thumb : INotifyPropertyChanged
    {
        readonly Thumbs owner; public readonly int Page; ImageSource image;

        public Thumb(Thumbs owner, int page, PageSize z, string label, bool hidden)
        {
            this.owner = owner; Page = page; double k = Math.Min(150 / z.W, 172 / z.H); Width = Math.Max(8, Math.Round(z.W * k)) + 2; Height = Math.Max(8, Math.Round(z.H * k)) + 2; Label = hidden ? label + "  (hidden)" : label; Strength = hidden ? 0.45 : 1;
        }

        public string Label { get; private set; }
        public double Width { get; private set; }
        public double Height { get; private set; }
        public double Strength { get; private set; }
        public ImageSource Image { get { if (image == null) owner.Need(this); return image; } }
        public ImageSource Ready { get { return image; } }
        public event PropertyChangedEventHandler PropertyChanged;

        public void Give(ImageSource i) { image = i; PropertyChangedEventHandler h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs("Image")); }
        public void Drop() { image = null; }
        public override string ToString() { return "Page " + Label; }
    }

    /// <summary>The list of all pages.</summary>
    sealed class Thumbs : ListBox
    {
        readonly Session doc; readonly List<Thumb> all = new List<Thumb>(); readonly LinkedList<Thumb> wanted = new LinkedList<Thumb>(); bool planned, following; int kept;
        public event Action<int> Chosen;

        public Thumbs(Session doc)
        {
            this.doc = doc; Style = Look.Style("Thumbs"); VirtualizingPanel.SetCacheLength(this, new VirtualizationCacheLength(0.5)); System.Windows.Automation.AutomationProperties.SetName(this, "Pages"); for (int i = 0; i < doc.Sizes.Length; i++) all.Add(new Thumb(this, i, doc.Sizes[i], doc.Labels[i], doc.Hidden[i])); ItemsSource = all;
        }

        public ImageSource Ready(int page) { return all[page].Ready; }

        protected override void OnSelectionChanged(SelectionChangedEventArgs e) { base.OnSelectionChanged(e); if (!following && SelectedIndex >= 0 && Chosen != null) Chosen(SelectedIndex); }
        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            // A click on the page that is already selected goes to its top as well.
            base.OnPreviewMouseLeftButtonUp(e); var c = ItemsControl.ContainerFromElement(this, (DependencyObject)e.OriginalSource) as ListBoxItem; if (c != null && c.IsSelected && Chosen != null) Chosen(SelectedIndex);
        }

        /// <summary>Selects the page that is in view.</summary>
        public void Follow(int page) { if (page == SelectedIndex || page >= all.Count) return; following = true; SelectedIndex = page; following = false; if (IsVisible) ScrollIntoView(all[page]); }

        public void Need(Thumb t)
        {
            if (wanted.Contains(t)) return; wanted.AddFirst(t); if (wanted.Count > 120) wanted.RemoveLast(); if (planned) return; planned = true; Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Plan));
        }

        void Plan()
        {
            planned = false; double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX; var jobs = new List<Job>(); var order = new List<Thumb>(wanted); order.Sort(delegate(Thumb a, Thumb b) { return a.Page.CompareTo(b.Page); });
            foreach (Thumb x in order)
            {
                Thumb t = x; int w = Math.Max(1, (int)Math.Round((t.Width - 2) * dpi)), h = Math.Max(1, (int)Math.Round((t.Height - 2) * dpi));
                jobs.Add(new Job(this, t.Page, Job.Thumb, delegate(Document d, Job j)
                {
                    BitmapSource b; try { b = doc.Paint(d, t.Page, 0, w, h, new Int32Rect(0, 0, w, h), j.IsCancelled); } catch (OperationCanceledException) { return; } catch (Exception e) { Log.Write(e); b = Empty(); }
                    j.Give(delegate { Dispatcher.BeginInvoke(new Action(delegate { wanted.Remove(t); if (t.Ready == null) kept++; t.Give(b); Thin(); })); });
                }));
            }
            doc.Replace(this, jobs);
        }

        static BitmapSource Empty() { BitmapSource b = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgr32, null, new[] { 0xFFF4F4F4u }, 4); b.Freeze(); return b; }

        void Thin()
        {
            if (kept <= 400) return; int c = Math.Max(0, SelectedIndex); var l = all.FindAll(delegate(Thumb t) { return t.Ready != null; }); l.Sort(delegate(Thumb a, Thumb b) { return Math.Abs(b.Page - c).CompareTo(Math.Abs(a.Page - c)); }); for (int i = 0; i < 150 && i < l.Count; i++) { l[i].Drop(); kept--; }
        }
    }

    /// <summary>An entry of the table of contents as the tree shows it.</summary>
    sealed class OutlineNode : INotifyPropertyChanged
    {
        bool open, current; public readonly LinkTarget Target; readonly List<OutlineNode> children = new List<OutlineNode>();

        public OutlineNode(OutlineItem i, int depth) { string t = (i.Title ?? "").Trim(); Title = t.Length == 0 ? "–" : t; Target = i.Target; open = i.Open; if (depth < 60) foreach (OutlineItem k in i.Children) children.Add(new OutlineNode(k, depth + 1)); }

        public string Title { get; private set; }
        public List<OutlineNode> Children { get { return children; } }
        public bool IsOpen { get { return open; } set { open = value; Tell("IsOpen"); } }
        public bool IsCurrent { get { return current; } set { if (current == value) return; current = value; Tell("IsCurrent"); } }
        public event PropertyChangedEventHandler PropertyChanged;
        void Tell(string name) { PropertyChangedEventHandler h = PropertyChanged; if (h != null) h(this, new PropertyChangedEventArgs(name)); }
        public override string ToString() { return Title; }
    }

    /// <summary>The table of contents.</summary>
    sealed class OutlineTree : TreeView
    {
        readonly List<OutlineNode> flat = new List<OutlineNode>(); OutlineNode here; public event Action<LinkTarget> Chosen;

        public OutlineTree(List<OutlineItem> items)
        {
            Style = Look.Style("Outline"); System.Windows.Automation.AutomationProperties.SetName(this, "Contents"); var top = new List<OutlineNode>(); foreach (OutlineItem i in items) top.Add(new OutlineNode(i, 0)); if (top.Count == 1) top[0].IsOpen = true; foreach (OutlineNode n in top) Flatten(n); ItemsSource = top;
        }

        void Flatten(OutlineNode n) { if (n.Target != null && n.Target.Page >= 0) flat.Add(n); foreach (OutlineNode k in n.Children) Flatten(k); }

        /// <summary>Marks the entry that covers a place of the document.</summary>
        public void Follow(int page, double y)
        {
            OutlineNode best = null; foreach (OutlineNode n in flat) { double at = double.IsNaN(n.Target.Y) ? 0 : n.Target.Y; if (n.Target.Page > page || n.Target.Page == page && at > y) continue; if (best == null || n.Target.Page > best.Target.Page || n.Target.Page == best.Target.Page && at >= (double.IsNaN(best.Target.Y) ? 0 : best.Target.Y)) best = n; }
            if (best == here) return; if (here != null) here.IsCurrent = false; here = best; if (here != null) here.IsCurrent = true;
        }

        void Choose(OutlineNode n) { if (n != null && n.Target != null && Chosen != null) Chosen(n.Target); }

        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonUp(e); var d = e.OriginalSource as DependencyObject;
            while (d != null && !(d is TreeViewItem)) { if (d is ToggleButton || d is ScrollBar) return; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d); } var i = d as TreeViewItem; if (i != null) Choose(i.DataContext as OutlineNode);
        }

        protected override void OnKeyDown(KeyEventArgs e) { if (e.Key == Key.Enter) { Choose(SelectedItem as OutlineNode); e.Handled = true; } else base.OnKeyDown(e); }
    }
}
