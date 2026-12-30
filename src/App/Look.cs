using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Shapes = System.Windows.Shapes;

namespace TriView.App
{
    /// <summary>Colours, icons and control styles of the program.</summary>
    static class Look
    {
        public static bool Dark { get; private set; }
        /// <summary>The colours were exchanged.</summary>
        public static event Action Changed;

        static ResourceDictionary colors;

        /// <summary>The lettering of the program: the typeface of German road signs, which Windows brings along.</summary>
        public static readonly FontFamily Face = new FontFamily("Bahnschrift, Segoe UI");

        // The model is a steel filing cabinet: painted green, with printed labels, and white sheets on a grey-green desk.
        // Yellow is kept for the one thing to press and for what was found; blue, orange and red only say which kind a file is.
        static readonly string[] names = { "Strip", "StripText", "Tab", "TabHot", "Bar", "Canvas", "Panel", "Text", "Dim", "Line", "Hover", "Press", "Accent", "AccentText", "Signal", "SignalHot", "SignalText", "Selected", "Input", "Scroll", "ScrollHot", "PageEdge", "Shadow", "Warn", "Mark", "MarkNow", "MarkText" };
        static readonly string[] light = { "#1D3A32", "#DCE8E1", "#2A4C42", "#365D51", "#F5F7F4", "#CBD4CE", "#E4EAE5", "#14201B", "#4F5F57", "#B4C1B9", "#141D3A32", "#2A1D3A32", "#1F6650", "#FFFFFF", "#F5BD1F", "#FFCF48", "#1B1A10", "#C5DDD2", "#FFFFFF", "#8A5F7469", "#D03F564B", "#551D3A32", "#121D3A32", "#FBE7AE", "#66FFD21F", "#A0FF9A00", "#50299A76" };
        static readonly string[] dark = { "#0C1714", "#B9CBC2", "#16261F", "#20362D", "#1C2924", "#0F1714", "#16211C", "#E8EFEA", "#9CAFA5", "#33463D", "#18DDF5E8", "#2CDDF5E8", "#79CBA9", "#0B1512", "#F0BC2C", "#FFD057", "#1B1A10", "#284A3D", "#101A16", "#80809A8D", "#D0A3BBAF", "#80000000", "#30000000", "#4B3C10", "#66FFD21F", "#A0FF9A00", "#50299A76" };

        /// <summary>Loads the styles. Call once before the first window is made.</summary>
        public static void Start(ResourceDictionary target)
        {
            using (Stream s = typeof(Look).Assembly.GetManifestResourceStream("styles.xaml")) target.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(s));
            colors = new ResourceDictionary(); target.MergedDictionaries.Add(colors); Paint(WantsDark());
            SystemEvents.UserPreferenceChanged += delegate(object o, UserPreferenceChangedEventArgs e) { Application a = Application.Current; if (e.Category == UserPreferenceCategory.General && a != null) a.Dispatcher.BeginInvoke(new Action(Refresh)); };
        }

        /// <summary>Applies the theme chosen in the settings, or that of Windows.</summary>
        public static void Refresh() { bool d = WantsDark(); if (d != Dark) Paint(d); }

        static bool WantsDark() { return Settings.Theme == "dark" || Settings.Theme != "light" && WindowsIsDark(); }

        static bool WindowsIsDark()
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")) { object v = k == null ? null : k.GetValue("AppsUseLightTheme"); return v is int && (int)v == 0; } }
            catch (System.Security.SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static void Paint(bool d)
        {
            Dark = d; string[] v = d ? dark : light; for (int i = 0; i < names.Length; i++) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(v[i])); b.Freeze(); colors[names[i]] = b; }
            Action c = Changed; if (c != null) c();
        }

        public static Brush Brush(string name) { return (Brush)colors[name]; }
        public static Style Style(string name) { return (Style)Application.Current.FindResource(name); }

        // ------------------------------------------------------------------ icons, drawn on a field of 16 by 16

        static readonly Dictionary<string, string> icons = new Dictionary<string, string>
        {
            { "open", "M1.5,13 V3.5 H6 L7.5,5 H13 V7 M1.5,13 L3.9,7 H15 L12.6,13 Z" },
            { "sidebar", "M1.5,2.5 H14.5 V13.5 H1.5 Z M5.5,2.5 V13.5" },
            { "up", "M3,10.5 L8,5.5 L13,10.5" }, { "down", "M3,5.5 L8,10.5 L13,5.5" }, { "left", "M10.5,3 L5.5,8 L10.5,13" },
            { "minus", "M3,8 H13" }, { "plus", "M3,8 H13 M8,3 V13" }, { "close", "M4,4 L12,12 M12,4 L4,12" },
            { "search", "M11.8,6.8 A5,5 0 1 1 1.8,6.8 A5,5 0 1 1 11.8,6.8 Z M10.4,10.4 L14.4,14.4" },
            { "print", "M4,6 V1.8 H12 V6 M4,12 H1.8 V6 H14.2 V12 H12 M4,9.5 H12 V14.3 H4 Z" },
            { "rotate", "M13.5,8 A5.5,5.5 0 1 1 11.7,3.9 M11.9,0.9 V4.1 H8.7" },
            { "present", "M1.5,2.5 H14.5 V11 H1.5 Z M8,11 V14 M5,14 H11 M6.7,4.8 V8.7 L10,6.75 Z" },
            { "more", "M3,7.9 V8.1 M8,7.9 V8.1 M13,7.9 V8.1" },
            { "pages", "M2.5,2.5 H6.5 V6.5 H2.5 Z M9.5,2.5 H13.5 V6.5 H9.5 Z M2.5,9.5 H6.5 V13.5 H2.5 Z M9.5,9.5 H13.5 V13.5 H9.5 Z" },
            { "outline", "M2,3.5 H2.8 M5.5,3.5 H14 M4,8 H4.8 M7.5,8 H14 M4,12.5 H4.8 M7.5,12.5 H14" },
            { "pairs", "M1.5,3 H7.5 V13 H1.5 Z M8.5,3 H14.5 V13 H8.5 Z" },
            { "width", "M1.5,2.5 V13.5 M14.5,2.5 V13.5 M4,8 H12 M6,6 L4,8 L6,10 M10,6 L12,8 L10,10" },
            { "page", "M3,1.5 H13 V14.5 H3 Z M8,4.2 V11.8 M6.2,6 L8,4.2 L9.8,6 M6.2,10 L8,11.8 L9.8,10" },
            { "notes", "M2.5,2 H13.5 V11 L10.5,14 H2.5 Z M10.5,14 V11 H13.5 M5,5.5 H11 M5,8.5 H9" },
            { "warning", "M8,1.8 L15,14 H1 Z M8,6 V10 M8,12 V12.2" },
            { "lock", "M3,7 H13 V14 H3 Z M5,7 V5 A3,3 0 0 1 11,5 V7" },
        };

        /// <summary>A line icon in the text colour of the control that holds it.</summary>
        public static FrameworkElement Icon(string name, double size = 16)
        {
            var p = new Shapes.Path { Data = Geometry.Parse(icons[name]), StrokeThickness = name == "more" ? 2.4 : 1.5, StrokeLineJoin = PenLineJoin.Miter, StrokeStartLineCap = PenLineCap.Square, StrokeEndLineCap = PenLineCap.Square, Width = 16, Height = 16 };
            p.SetBinding(Shapes.Shape.StrokeProperty, new Binding("Foreground") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1) });
            return size == 16 ? (FrameworkElement)p : new Viewbox { Child = p, Width = size, Height = size };
        }

        public static Color ColorOf(string kind) { return kind == "PDF" ? Color.FromRgb(0xB4, 0x23, 0x2B) : kind == "Word" ? Color.FromRgb(0x25, 0x5C, 0x99) : kind == "PowerPoint" ? Color.FromRgb(0xC4, 0x50, 0x1B) : Color.FromRgb(0x5B, 0x6B, 0x63); }

        /// <summary>What a file seems to be, going by its name only.</summary>
        public static string KindOf(string file)
        {
            string e = ""; try { e = Path.GetExtension(file).ToLowerInvariant(); } catch (ArgumentException) { }
            if (e == ".pdf") return "PDF"; if (e == ".docx" || e == ".docm" || e == ".dotx" || e == ".dotm" || e == ".doc") return "Word"; if (e == ".pptx" || e == ".pptm" || e == ".ppsx" || e == ".ppsm" || e == ".potx" || e == ".potm" || e == ".ppt") return "PowerPoint"; return "";
        }

        /// <summary>A printed label that tells the three kinds of files apart.</summary>
        public static FrameworkElement Badge(string kind, double height)
        {
            string t = kind == "Word" ? "DOC" : kind == "PowerPoint" ? "PPT" : kind == "PDF" ? "PDF" : "FILE"; var words = new TextBlock { Text = t, FontFamily = Face, FontWeight = FontWeights.Bold, FontStretch = FontStretches.Condensed, FontSize = Math.Round(height * 0.74), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, Math.Max(1, Math.Round(height * 0.11)), 0, 0) };
            return new Border { Child = words, Width = Math.Round(height * 1.75), Height = height, CornerRadius = new CornerRadius(1), Background = new SolidColorBrush(ColorOf(kind)), SnapsToDevicePixels = true, VerticalAlignment = VerticalAlignment.Center };
        }

        public static ImageSource AppIcon()
        {
            using (Stream s = typeof(Look).Assembly.GetManifestResourceStream("app.ico")) return s == null ? null : BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }

        // ------------------------------------------------------------------ small helpers for building controls

        public static Button Tool(string icon, string tip, Action click)
        {
            var b = new Button { Style = Style("Tool"), Content = Icon(icon), ToolTip = tip }; System.Windows.Automation.AutomationProperties.SetName(b, tip); b.Click += delegate { click(); }; return b;
        }

        /// <summary>A button with an icon and a word beside it. The word goes when the window is narrow.</summary>
        public static Button ToolWord(string style, string icon, string text, string tip, Action click)
        {
            var t = new TextBlock { Text = text, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; var row = new StackPanel { Orientation = Orientation.Horizontal }; row.Children.Add(Icon(icon)); row.Children.Add(t);
            var b = new Button { Style = Style(style), Content = row, ToolTip = tip, Tag = t }; System.Windows.Automation.AutomationProperties.SetName(b, tip); b.Click += delegate { click(); }; return b;
        }

        public static Button Labelled(string style, string text, Action click) { var b = new Button { Style = Style(style), Content = text }; b.Click += delegate { click(); }; return b; }

        public static TextBlock Words(string text, double size, string color)
        {
            var t = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap }; t.SetResourceReference(TextBlock.ForegroundProperty, color); return t;
        }

        /// <summary>A thin upright line between groups of buttons.</summary>
        public static FrameworkElement Divider() { var r = new Shapes.Rectangle { Width = 1, Height = 20, Margin = new Thickness(7, 0, 7, 0), SnapsToDevicePixels = true }; r.SetResourceReference(Shapes.Shape.FillProperty, "Line"); return r; }
    }
}
