using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace TriView.Tests
{
    static partial class Tool
    {
        /// <summary>Draws a node to a PNG file the way the screen shows it.</summary>
        public static void SaveNode(Drawing d, double w, double h, double scale, string file)
        {
            var v = new DrawingVisual();
            using (DrawingContext dc = v.RenderOpen()) { dc.PushTransform(new ScaleTransform(scale, scale)); dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h)); dc.DrawDrawing(d); dc.Pop(); }
            var b = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96, 96, PixelFormats.Pbgra32); b.Render(v);
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(file)) e.Save(f);
        }

        static void ParaTest(string file)
        {
            var page = new Group(); double y = 10, W = 620; var back = new Group(); var front = new Group(); page.Add(back); page.Add(front);
            Action<TextPara, TextAlign> put = delegate(TextPara p, TextAlign al)
            {
                p.RightEdge = W; p.Prepare(); int i = 0;
                do
                {
                    TextLine l = p.Fill(i, i == 0 ? 0 : p.Left, W, true); y += l.Leading + l.Ascent;
                    var b = new Group(10, 0); var f = new Group(10, 0); p.Place(l, al, W, y, b, f); back.Add(b); front.Add(f);
                    y += l.Descent; i = l.End; if (l.Last) break;
                } while (true);
                y += 6;
            };
            Func<double, RunStyle> st = delegate(double s) { return new RunStyle { Ascii = "Calibri", EastAsia = "MS Gothic", Complex = "Arial", Size = s, SizeCs = s }; };
            string lorem = "The quick brown fox jumps over the lazy dog, and then the well-known story continues with an extra-long sentence that has to be wrapped over several lines to see how justified text is spread out between both margins.";
            var q = new TextPara(); q.Add(lorem, st(15)); put(q, TextAlign.Justify);
            q = new TextPara(); q.Add("Centered " + lorem.Substring(0, 120), st(15)); put(q, TextAlign.Center);
            q = new TextPara(); q.Add("Right aligned " + lorem.Substring(0, 120), st(15)); put(q, TextAlign.End);
            q = new TextPara(); q.Tabs.Add(new TabStop { Pos = 600, Align = TabAlign.Right, Leader = '.' });
            q.Add("1.1 Introduction", st(15)); q.Items.Add(new Inline { Kind = InlineKind.Tab, Style = st(15) }); q.Add("17", st(15)); put(q, TextAlign.Start);
            q = new TextPara(); q.Tabs.Add(new TabStop { Pos = 600, Align = TabAlign.Right, Leader = '.' });
            q.Add("1.2 Another chapter with a longer title", st(15)); q.Items.Add(new Inline { Kind = InlineKind.Tab, Style = st(15) }); q.Add("123", st(15)); put(q, TextAlign.Start);
            q = new TextPara(); q.Tabs.Add(new TabStop { Pos = 200, Align = TabAlign.Center }); q.Tabs.Add(new TabStop { Pos = 400, Align = TabAlign.Decimal });
            q.Add("left", st(15)); q.Items.Add(new Inline { Kind = InlineKind.Tab, Style = st(15) }); q.Add("centred here", st(15)); q.Items.Add(new Inline { Kind = InlineKind.Tab, Style = st(15) }); q.Add("1,234.56 units", st(15)); put(q, TextAlign.Start);
            q = new TextPara(); RunStyle a = st(15); a.Bold = true; q.Add("Bold ", a); a = st(15); a.Italic = true; q.Add("italic ", a); a = st(15); a.SmallCaps = true; q.Add("Small Caps ", a); a = st(15); a.Caps = true; q.Add("all caps ", a);
            q.Add("H", st(15)); a = st(15); a.Sub = true; q.Add("2", a); q.Add("O and x", st(15)); a = st(15); a.Super = true; q.Add("2", a); a = st(15); a.Spacing = 3; q.Add(" spaced ", a); a = st(15); a.ScaleX = 1.5; q.Add("wide ", a); a = st(15); a.Highlight = Brushes.Yellow; q.Add("marked", a); a = st(15); a.Border = Paints.Line(Brushes.Red, 1); q.Add(" ", st(15)); q.Add("boxed", a); put(q, TextAlign.Start);
            q = new TextPara(); foreach (string u in "single,double,thick,dotted,dash,dashLong,dotDash,dotDotDash,wave,wavyDouble,words".Split(',')) { a = st(15); a.Underline = u; q.Add(u + " text", a); q.Add("  ", st(15)); }
            a = st(15); a.Strike = true; q.Add("strike", a); q.Add(" ", st(15)); a = st(15); a.DoubleStrike = true; q.Add("double strike", a); put(q, TextAlign.Start);
            q = new TextPara(); q.Add("\u65E5\u672C\u8A9E\u306E\u6587\u7AE0\u306F\u3001\u5358\u8A9E\u306E\u9593\u306B\u7A7A\u767D\u3092\u5165\u308C\u306A\u3044\u305F\u3081\u3001\u884C\u306E\u3069\u3053\u3067\u3082\u6539\u884C\u3067\u304D\u307E\u3059\u3002\u305F\u3060\u3057\u3001\u53E5\u8AAD\u70B9\u306F\u884C\u982D\u306B\u7F6E\u3051\u307E\u305B\u3093\u3002English words 123 \u3082\u6DF7\u305C\u308B\u3053\u3068\u304C\u3067\u304D\u307E\u3059\u3002", st(15)); put(q, TextAlign.Justify);
            q = new TextPara { Rtl = true }; q.Add("\u0645\u0631\u062D\u0628\u0627 \u0628\u0627\u0644\u0639\u0627\u0644\u0645\u060C \u0647\u0630\u0627 \u0646\u0635 \u0639\u0631\u0628\u064A \u0637\u0648\u064A\u0644 \u064A\u062D\u062A\u0648\u064A \u0639\u0644\u0649 English words \u0648\u0623\u0631\u0642\u0627\u0645 123 \u0644\u0627\u062E\u062A\u0628\u0627\u0631 \u0627\u0644\u062A\u0631\u062A\u064A\u0628 \u0627\u0644\u0635\u062D\u064A\u062D \u0644\u0644\u0643\u0644\u0645\u0627\u062A (\u0628\u064A\u0646 \u0642\u0648\u0633\u064A\u0646) \u0641\u064A \u0627\u0644\u0633\u0637\u0631.", st(17)); put(q, TextAlign.Start);
            q = new TextPara { Rtl = true }; q.Add("\u05E9\u05DC\u05D5\u05DD \u05E2\u05D5\u05DC\u05DD (Hebrew) \u05E2\u05DD \u05DE\u05E1\u05E4\u05E8 42.", st(17)); put(q, TextAlign.Start);
            q = new TextPara(); q.Add("\u0E20\u0E32\u0E29\u0E32\u0E44\u0E17\u0E22\u0E40\u0E1B\u0E47\u0E19\u0E20\u0E32\u0E29\u0E32\u0E17\u0E35\u0E48\u0E21\u0E35\u0E23\u0E30\u0E14\u0E31\u0E1A\u0E40\u0E2A\u0E35\u0E22\u0E07\u0E02\u0E2D\u0E07\u0E04\u0E33\u0E41\u0E19\u0E48\u0E19\u0E2D\u0E19\u0E2B\u0E23\u0E37\u0E2D\u0E27\u0E23\u0E23\u0E13\u0E22\u0E38\u0E01\u0E15\u0E4C\u0E40\u0E0A\u0E48\u0E19\u0E40\u0E14\u0E35\u0E22\u0E27\u0E01\u0E31\u0E1A\u0E20\u0E32\u0E29\u0E32\u0E08\u0E35\u0E19 \u0E41\u0E25\u0E30\u0E2D\u0E2D\u0E01\u0E40\u0E2A\u0E35\u0E22\u0E07\u0E41\u0E22\u0E01\u0E04\u0E33\u0E15\u0E48\u0E2D\u0E04\u0E33 \u0939\u093F\u0928\u094D\u0926\u0940 \u092E\u0947\u0902 \u0932\u093F\u0916\u093E \u0939\u0941\u0906", st(17)); put(q, TextAlign.Start);
            q = new TextPara(); q.Add("Emoji \uD83D\uDE00 \uD83D\uDC4D \u2764\uFE0F \uD83D\uDE80 check \u2713 arrow \u2192 e\u0301 x\u0304 \u00BD \u20AC soft\u00ADhyphen", st(17)); put(q, TextAlign.Start);
            q = new TextPara(); a = st(15); a.Shadow = true; q.Add("Shadow ", a); a = st(15); a.Outline = Paints.Line(Brushes.Black, 0.5); a.Fill = Brushes.White; a.Size = 24; q.Add("Outline ", a); a = st(15); a.Ascii = "Wingdings"; q.Add("\uF0FC\uF0A7\uF0D8 ", a); a = st(15); a.Ascii = "Symbol"; q.Add("\uF0B7abg", a); a = st(20); a.KernFrom = 0; q.Add(" AVATAR To", a); q.Add(" AVATAR To", st(20)); put(q, TextAlign.Start);
            q = new TextPara { HangingTab = true, Left = 36 }; q.Add("1.", st(15)); q.Items.Add(new Inline { Kind = InlineKind.Tab, Style = st(15) }); q.Add(lorem, st(15)); put(q, TextAlign.Start);
            q = new TextPara(); q.Add("Averyveryveryverylongwordthatdoesnotfitintothelineandhastobebrokensomewherebecausethereisnospaceinitatallanywhereuntiltheend ok", st(15)); put(q, TextAlign.Start);
            SaveNode(Group.Record(page), W + 20, y + 10, 2, file);
            var tp = new TextPage(); page.Collect(Mat.Identity, tp, new List<LinkArea>()); File.WriteAllText(file + ".txt", tp.Text);
            Console.WriteLine("height " + y);
        }
    }
}
