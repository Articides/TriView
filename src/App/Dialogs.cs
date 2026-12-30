using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;

namespace TriView.App
{
    /// <summary>Small windows for messages, questions and passwords.</summary>
    static class Dialogs
    {
        /// <summary>Answers questions in place of a person. For tests.</summary>
        public static Func<string, string, string[], int> Answer; public static Func<string, bool, string> AnswerPassword;

        static Window Make(Window owner, string title, UIElement body, IList<Button> buttons, double width)
        {
            var words = Look.Words(title, 18, "StripText"); words.FontFamily = Look.Face; words.FontWeight = FontWeights.SemiBold; words.FontStretch = FontStretches.SemiCondensed; var head = new Border { Child = words, Padding = new Thickness(22, 13, 22, 13) }; head.SetResourceReference(Border.BackgroundProperty, "Strip"); var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
            foreach (Button b in buttons) { b.FontFamily = Look.Face; b.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(b); }
            var inner = new StackPanel { Margin = new Thickness(22, 18, 22, 20) }; inner.Children.Add(body); inner.Children.Add(row); var all = new StackPanel(); all.Children.Add(head); all.Children.Add(inner); var frame = new Border { Child = all, BorderThickness = new Thickness(1) }; frame.SetResourceReference(Border.BackgroundProperty, "Bar"); frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            var w = new Window { Title = "TriView", Content = frame, Width = width, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = owner == null, UseLayoutRounding = true, FontFamily = new FontFamily("Segoe UI"), FontSize = 13, Icon = Look.AppIcon() };
            w.WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner; if (owner != null && owner.IsVisible) w.Owner = owner; w.SetResourceReference(Control.ForegroundProperty, "Text"); w.SetResourceReference(Control.BackgroundProperty, "Bar");
            WindowChrome.SetWindowChrome(w, new WindowChrome { CaptionHeight = 46, ResizeBorderThickness = new Thickness(0), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false }); return w;
        }

        /// <summary>Asks a question and returns the number of the button; closing the window counts as the last one.</summary>
        public static int Ask(Window owner, string title, string text, params string[] choices)
        {
            if (Answer != null) return Answer(title, text, choices); int r = choices.Length - 1; Window w = null; var buttons = new List<Button>();
            for (int i = 0; i < choices.Length; i++) { int k = i; Button b = Look.Labelled(i == 0 ? "Primary" : "Plain", choices[i], delegate { r = k; w.Close(); }); b.IsDefault = i == 0; b.IsCancel = i == choices.Length - 1; buttons.Add(b); }
            var body = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(-2, 0, 0, 0), FontSize = 13, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = false }; w = Make(owner, title, body, buttons, 440); w.Loaded += delegate { buttons[0].Focus(); }; w.ShowDialog(); return r;
        }

        public static void Tell(Window owner, string title, string text) { Ask(owner, title, text, "OK"); }

        /// <summary>Asks for the password of a file. Null when the person gives up.</summary>
        public static string Password(Window owner, string file, bool wrong)
        {
            if (AnswerPassword != null) return AnswerPassword(file, wrong); string r = null; Window w = null; var box = new PasswordBox { Height = 32, Margin = new Thickness(0, 12, 0, 0) }; System.Windows.Automation.AutomationProperties.SetName(box, "Password"); var body = new StackPanel(); body.Children.Add(Look.Words(wrong ? "That password was not right. Please try again." : "“" + file + "” is protected. Enter its password to open it.", 13, "Text")); body.Children.Add(box);
            Button ok = Look.Labelled("Primary", "Open", delegate { r = box.Password; w.Close(); }), no = Look.Labelled("Plain", "Cancel", delegate { w.Close(); }); ok.IsDefault = true; no.IsCancel = true; w = Make(owner, "Password needed", body, new[] { ok, no }, 420); w.Loaded += delegate { box.Focus(); Keyboard.Focus(box); }; w.ShowDialog(); return r;
        }

        /// <summary>Shows pairs of names and values.</summary>
        public static void Facts(Window owner, string title, IList<string[]> facts)
        {
            if (Answer != null) { var l = new List<string>(); foreach (string[] f in facts) l.Add(f[0] + ": " + f[1]); Answer(title, string.Join("\n", l), new[] { "Close" }); return; }
            var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < facts.Count; i++)
            {
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); TextBlock a = Look.Words(facts[i][0], 13, "Dim"); a.Margin = new Thickness(0, 4, 18, 4); a.TextWrapping = TextWrapping.NoWrap; Grid.SetRow(a, i); g.Children.Add(a);
                var b = new TextBox { Text = facts[i][1], IsReadOnly = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0), Margin = new Thickness(-2, 4, 0, 4), FontSize = 13 }; Grid.SetRow(b, i); Grid.SetColumn(b, 1); g.Children.Add(b);
            }
            Window w = null; Button ok = Look.Labelled("Primary", "Close", delegate { w.Close(); }); ok.IsDefault = ok.IsCancel = true; w = Make(owner, title, g, new[] { ok }, 480); w.Loaded += delegate { ok.Focus(); }; w.ShowDialog();
        }
    }
}
