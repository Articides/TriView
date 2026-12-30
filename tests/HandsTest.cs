using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TriView.App;

namespace TriView.Tests
{
    static partial class Tool
    {
        const BindingFlags Inside = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>Where a point of a page is in the view.</summary>
        static Point InView(PageView v, int page, double x, double y)
        {
            var place = (Rect[])typeof(PageView).GetField("place", Inside).GetValue(v); PageSize z = v.Doc.Turned(page, 0); Rect r = place[page]; PageSize t = v.Doc.Turned(page, v.Turn); double k = r.Width / t.W, l = r.Height / t.H, a, b; switch (v.Turn) { case 1: a = z.H - y; b = x; break; case 2: a = z.W - x; b = z.H - y; break; case 3: a = y; b = z.W - x; break; default: a = x; b = y; break; }
            return new Point(r.X + a * k - v.OffsetX, r.Y + b * l - v.OffsetY);
        }

        static TextPage TextOf(DocumentPane p, int page) { TextPage t = null; p.Doc.Ask(null, "text", 1, delegate(Document d, Job j) { return Session.WordsOf(d, page).Text; }, delegate(TextPage x) { t = x; }); Wait(delegate { return t != null; }, 5000); return t; }

        static string Selected(PageView v) { string s = null; Spot a, b; if (!v.Selection(out a, out b)) return ""; v.GetSelectedText(delegate(string x) { s = x; }); Wait(delegate { return s != null; }, 5000); return s; }

        /// <summary>A place just inside the first or the last letter of a piece of text.</summary>
        static Point Edge(PageView v, int page, TextPage t, int pos, bool end)
        {
            Quad q = new Quad(); foreach (Quad x in t.Quads(pos, pos + 1)) q = x; double k = end ? 0.85 : 0.15, x0 = q.X0 + (q.X1 - q.X0) * k, y0 = q.Y0 + (q.Y1 - q.Y0) * k, x1 = q.X3 + (q.X2 - q.X3) * k, y1 = q.Y3 + (q.Y2 - q.Y3) * k; return InView(v, page, (x0 + x1) / 2, (y0 + y1) / 2);
        }

        static void SelectIn(DocumentPane p, int page, string words)
        {
            PageView v = p.View; TextPage t = TextOf(p, page); int from = -1, to = -1; foreach (int[] f in t.Find(words, true, false)) { from = f[0]; to = f[1]; break; } Check("“" + words + "” is on page " + (page + 1), from >= 0); if (from < 0) return;
            foreach (bool two in new[] { false, true }) for (int turn = 0; turn < 4; turn++)
            {
                v.SetPairs(two); v.SetTurn(turn); v.GoTo(page); Rect box = Rect.Empty; foreach (Quad q in t.Quads(from, to)) { box.Union(new Point(q.X0, q.Y0)); box.Union(new Point(q.X2, q.Y2)); } v.Reveal(page, box); Check("sharp", Wait(delegate { return v.IsSharp; }, 5000)); string how = " (turned " + turn * 90 + "°" + (two ? ", two pages)" : ")");
                Point a = Edge(v, page, t, from, false), b = Edge(v, page, t, to - 1, true); v.Press(a, 1, false); v.Drag(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2)); v.Drag(b); v.Release(b); string s = Selected(v); Check("dragging selects “" + words + "” and not “" + s + "”" + how, s == words);
                v.Press(b, 1, false); v.Drag(a); v.Release(a); s = Selected(v); Check("dragging backwards selects it too, not “" + s + "”" + how, s == words); v.Press(a, 1, false); v.Release(a); Check("a click selects nothing" + how, !v.HasSelection); v.Press(a, 1, false); v.Release(a); v.Press(b, 1, true); v.Release(b);
                int w0, w1; t.Word(from, out w0, out w1); v.Press(a, 2, false); v.Release(a); s = Selected(v); Check("double click selects the word “" + t.Substring(w0, w1) + "” and not “" + s + "”" + how, s == t.Substring(w0, w1)); t.Line(from, out w0, out w1); v.Press(a, 3, false); v.Release(a); s = Selected(v); Check("three clicks select the line “" + t.Substring(w0, w1) + "” and not “" + s + "”" + how, s == t.Substring(w0, w1));
            }
            v.SetPairs(false); v.SetTurn(0); v.SelectAll(); string all = Selected(v); Check("everything", all.Contains(words) && all.Length >= t.Text.Length); v.ClearSelection();
        }

        /// <summary>Selecting text with the mouse in all three kinds of files: select folder-with-test-files</summary>
        static int SelectTest(string dir)
        {
            MainWindow w = StartWindow("triview_select"); DocumentPane p = OpenAndWait(w, dir + "/docx/01_text.docx"); SelectIn(p, 0, "Character formats"); SelectIn(p, 0, "minim veniam, quis"); SelectIn(p, 1, "Line below"); Console.WriteLine("  Word: selecting checked"); p = OpenAndWait(w, dir + "/pptx/01_placeholders.pptx"); SelectIn(p, 1, "Third level"); SelectIn(p, 0, "bold"); Console.WriteLine("  PowerPoint: selecting checked"); p = OpenAndWait(w, dir + "/pdf/fonts.pdf"); SelectIn(p, 0, "Bold: Hamburgefonstiv"); SelectIn(p, 1, "not embedded"); SelectIn(p, 1, "Rotated 30"); SelectIn(p, 1, "Vertical up"); Console.WriteLine("  PDF: selecting checked");
            w.Close(); Console.WriteLine(wrong == 0 ? "select: all fine" : "select: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }

        /// <summary>Links, password, dropped files, keys: hands folder-with-test-files</summary>
        static int Hands(string dir)
        {
            MainWindow w = StartWindow("triview_hands"); var web = new List<string>(); Shell.Start = web.Add;
            foreach (string f in new[] { "/pdf/nav.pdf", "/pptx/01_placeholders.pptx", "/docx/02_lists.docx" }) Links(w, OpenAndWait(w, dir + f), web); foreach (string s in web) Console.WriteLine("  to the browser: " + s);
            // Addresses that lead elsewhere.
            string from = Path.GetFullPath(dir + "/docx/01_text.docx"); said.Clear(); web.Clear(); Shell.Follow(w, "02_lists.docx#here", from); Check("link to a neighbour opens it", w.Active.Name == "02_lists.docx" && said.Count == 0); foreach (string bad in new[] { "calc.exe", "file:///C:/Windows/System32/calc.exe", @"\\server\share\x.docx", "file://server/share/x.pdf", "javascript:alert(1)", "ms-settings:display", "nothere.docx", "C:\\Windows\\win.ini", "mailto", "" }) { int n = said.Count; Shell.Follow(w, bad, from); Check("“" + bad + "” is not opened", said.Count == n + 1 && web.Count == 0); } Shell.Follow(w, "www.example.com/a b", from); Shell.Follow(w, "mailto:a@example.com", from); Check("web and mail", web.Count == 2 && web[0] == "http://www.example.com/a%20b"); web.Clear();
            Locked(w, dir); Dropped(w, dir); Keys(w); Aside(w, dir); while (w.Active != null) w.Do("close"); w.Close(); Console.WriteLine(wrong == 0 ? "hands: all fine" : "hands: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }

        [DllImport("user32.dll", EntryPoint = "SendMessageW")] static extern IntPtr Send(IntPtr h, int m, IntPtr w, IntPtr l);

        /// <summary>Scrolling to the side, with the message that a touchpad or a tilting wheel causes.</summary>
        static void Aside(MainWindow w, string dir)
        {
            PageView v = OpenAndWait(w, dir + "/pdf/nav.pdf").View; v.SetZoom(4); v.ScrollTo(100, 100); double x = v.OffsetX, y = v.OffsetY; Point c = v.PointToScreen(new Point(v.ActualWidth / 2, v.ActualHeight / 2)), o = w.PointToScreen(new Point(5, 5)); IntPtr h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            Func<Point, IntPtr> at = delegate(Point p) { return new IntPtr(((long)(ushort)(short)p.Y << 16) | (ushort)(short)p.X); }; Send(h, 0x020E, new IntPtr(240L << 16), at(c)); Func<double, bool> near = delegate(double t) { return Math.Abs(v.OffsetX - t) < 1; }; Check("to the right", near(x + 240) && v.OffsetY == y);
            Send(h, 0x020E, new IntPtr(0xFFE20000L), at(c)); Check("back by 30", near(x + 210)); Send(h, 0x020E, new IntPtr(240L << 16), at(o)); Check("only over the page", near(x + 210)); Send(h, 0x020E, new IntPtr((long)unchecked((ushort)-1200) << 16), at(c)); Check("ends at the edge", v.OffsetX == 0); Console.WriteLine("  scrolling to the side checked, from " + x);
        }

        [DllImport("user32.dll")] static extern IntPtr GetProcessWindowStation();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr h, int what, StringBuilder s, int bytes, out int need);

        /// <summary>Copies text. Only where there is a clipboard of its own, never that of the user: clip file words</summary>
        static int Clip(string file, string words)
        {
            var name = new StringBuilder(200); int need; GetUserObjectInformation(GetProcessWindowStation(), 2, name, 400, out need); if (name.Length == 0 || string.Equals(name.ToString(), "WinSta0", StringComparison.OrdinalIgnoreCase)) { Console.WriteLine("refused: this is the clipboard of the user"); return 1; }
            MainWindow w = StartWindow("triview_clip"); DocumentPane p = OpenAndWait(w, file); if (p.View == null) return 1; TextPage t = TextOf(p, 0); int[] f = t.Find(words, true, false)[0]; PageView v = p.View; Point a = Edge(v, 0, t, f[0], false), b = Edge(v, 0, t, f[1] - 1, true); Clipboard.SetText("before"); v.Press(a, 1, false); v.Drag(b); v.Release(b); w.Do("copy"); Wait(delegate { return Clipboard.GetText() != "before"; }, 3000); Check("copied “" + words + "”, got “" + Clipboard.GetText() + "”", Clipboard.GetText() == words);
            Clipboard.SetText("before"); v.ClearSelection(); w.Do("copy"); Pause(300); Check("copying nothing leaves the clipboard alone", Clipboard.GetText() == "before"); w.Do("all"); w.Do("copy"); Wait(delegate { return Clipboard.GetText() != "before"; }, 3000); string all = Clipboard.GetText(); Check("everything", all.Contains(words) && all.Length >= t.Text.Length); Console.WriteLine("  " + name + ": copied " + all.Length + " characters"); w.Close(); Console.WriteLine(wrong == 0 ? "clip: all fine" : "clip: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }

        static void Links(MainWindow w, DocumentPane p, List<string> web)
        {
            PageView v = p.View; int inner = 0, outer = 0; for (int i = 0; i < v.PageCount; i++)
            {
                int page = i; List<LinkArea> links = null; p.Doc.Ask(null, "links", 1, delegate(Document d, Job j) { return Session.WordsOf(d, page).Links; }, delegate(List<LinkArea> l) { links = l; }); Wait(delegate { return links != null; }, 5000);
                foreach (LinkArea l in links)
                {
                    v.GoTo(page); v.Reveal(page, new Rect(l.X, l.Y, l.W, l.H)); Wait(delegate { return v.IsSharp; }, 5000); Point c = InView(v, page, l.X + l.W / 2, l.Y + l.H / 2); int before = web.Count, asked = said.Count; double was = v.OffsetY; v.Press(c, 1, false); v.Release(c);
                    if (l.Target.Page >= 0) { inner++; Check(p.Name + ", page " + (page + 1) + ": link to page " + (l.Target.Page + 1) + " went to " + (v.Current + 1), v.Current == l.Target.Page); } else { outer++; Check(p.Name + ": link " + l.Target.Uri, web.Count == before + 1 || said.Count == asked + 1); }
                    // Pressing on a link and letting go elsewhere does nothing.
                    v.GoTo(page); v.Reveal(page, new Rect(l.X, l.Y, l.W, l.H)); c = InView(v, page, l.X + l.W / 2, l.Y + l.H / 2); before = web.Count; int at = v.Current; v.Press(c, 1, false); v.Release(new Point(c.X, c.Y + 400)); Check("letting go beside a link", web.Count == before && v.Current == at);
                }
            }
            Console.WriteLine("  " + p.Name + ": " + inner + " links inside, " + outer + " to the outside"); Check(p.Name + " has links", inner + outer > 0);
        }

        static void Locked(MainWindow w, string dir)
        {
            var asked = new List<bool>(); string[] say = { "nonsense", "" }; Dialogs.AnswerPassword = delegate(string f, bool again) { asked.Add(again); return asked.Count <= 2 ? say[asked.Count - 1] : null; }; string file = dir + "/pdf/encpw_aes-256-r6.pdf"; w.Open(file); DocumentPane p = w.Active; Wait(delegate { return p.State != PaneState.Loading; }, 8000); Check("gives up without a password, asked " + asked.Count + " times", p.State == PaneState.Failed && asked.Count == 3 && !asked[0] && asked[1] && asked[2]);
            Dialogs.AnswerPassword = delegate(string f, bool again) { return again ? null : "secret"; }; p.Reload(); Wait(delegate { return p.State != PaneState.Loading; }, 8000); Check("opens with the password", p.State == PaneState.Ready && Wait(delegate { return p.View.IsSharp; }, 5000)); Console.WriteLine("  password: asked " + asked.Count + " times, then " + p.State);
            // The same with a Word file, which is encrypted in a different way.
            asked.Clear(); Dialogs.AnswerPassword = delegate(string f, bool again) { asked.Add(again); return asked.Count == 1 ? "nonsense" : asked.Count == 2 ? null : "Gr\u00FCn & \u6F22\u5B57 1!"; }; w.Open(dir + "/locked/01_text_2016.docx"); p = w.Active; Wait(delegate { return p.State != PaneState.Loading; }, 8000); Check("Word: gives up after a wrong password", p.State == PaneState.Failed && asked.Count == 2 && !asked[0] && asked[1]);
            p.Reload(); Wait(delegate { return p.State != PaneState.Loading; }, 8000); Check("Word: opens with the password", p.State == PaneState.Ready && p.Doc.Sizes.Length == 2 && Wait(delegate { return p.View.IsSharp; }, 5000)); Console.WriteLine("  password of a Word file: asked " + asked.Count + " times, then " + p.State);
        }

        static void Dropped(MainWindow w, string dir)
        {
            string a = Path.GetFullPath(dir + "/docx/03_tables.docx"), b = Path.GetFullPath(dir + "/pdf/vector.pdf"); var data = new DataObject(DataFormats.FileDrop, new[] { a, Path.GetTempPath(), b }); ConstructorInfo make = typeof(DragEventArgs).GetConstructors(Inside)[0]; var e = (DragEventArgs)make.Invoke(new object[] { data, DragDropKeyStates.None, DragDropEffects.All, w, new Point(50, 50) }); e.RoutedEvent = DragDrop.DragOverEvent; w.RaiseEvent(e); Check("files may be dropped", e.Effects == DragDropEffects.Copy && e.Handled);
            e = (DragEventArgs)make.Invoke(new object[] { new DataObject(DataFormats.UnicodeText, "text"), DragDropKeyStates.None, DragDropEffects.All, w, new Point(50, 50) }); e.RoutedEvent = DragDrop.DragOverEvent; w.RaiseEvent(e); Check("text may not", e.Effects == DragDropEffects.None); e = (DragEventArgs)make.Invoke(new object[] { data, DragDropKeyStates.None, DragDropEffects.All, w, new Point(50, 50) }); e.RoutedEvent = DragDrop.DropEvent; w.RaiseEvent(e); DocumentPane p = w.Active; Check("dropped files are open", string.Equals(p.File, b, StringComparison.OrdinalIgnoreCase) && Wait(delegate { return p.View != null && p.View.IsSharp; }, 5000)); w.Do("close"); Check("both of them", string.Equals(w.Active.File, a, StringComparison.OrdinalIgnoreCase)); Console.WriteLine("  dropped files: checked");
        }

        static void Keys(MainWindow w)
        {
            string[] want = { "Oc open", "Wc close", "F4c close", "F4 sidebar", "Tabc tab", "Tabcs tab-back", "Fc find", "F3 find-next", "F3s find-previous", "Gc page", "Rc rotate", "Rcs rotate-back", "Pc print", "F5 present", "F5s present-here", "F11 full", "OemPlusc zoom-in", "OemPluscs zoom-in", "Subtractc zoom-out", "D0c zoom-100", "D1c fit-width", "D2c fit-page", "Lefta back", "Righta forward", "Cc copy", "Ac all", "A ", "Left ", "Os ", "F4a " };
            foreach (string s in want) { string[] x = s.Split(' '); string k = x[0]; bool c = false, sh = false, al = false; string name = k; Key key; while (!Enum.TryParse(name, out key) || !Enum.IsDefined(typeof(Key), name)) { char m = name[name.Length - 1]; if (m == 'c') c = true; else if (m == 's') sh = true; else if (m == 'a') al = true; name = name.Substring(0, name.Length - 1); } Check("key " + k, (MainWindow.Command(key, c, sh, al, false) ?? "") == x[1]); } Check("Ctrl+C in a text field", MainWindow.Command(Key.C, true, false, false, true) == null);
            DocumentPane d = w.Active; Wait(delegate { return d.View != null && d.View.IsSharp; }, 5000); PageView v = d.View; v.SetFit(Fit.Page); Wait(delegate { return v.IsSharp; }, 5000); int n = v.PageCount; v.Press(Key.Home, false, false); Check("Home", v.Current == 0); if (n > 1) { v.Press(Key.PageDown, false, false); Check("Page down", v.Current == 1); v.Press(Key.Space, false, true); Check("Shift+Space", v.Current == 0); v.Press(Key.Right, false, false); Check("Right", v.Current == 1); v.Press(Key.End, false, false); Check("End", v.Current == n - 1); } Console.WriteLine("  keys: checked");
        }
    }
}
