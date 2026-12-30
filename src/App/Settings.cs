using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security;
using System.Text;
using System.Windows;

namespace TriView.App
{
    /// <summary>A file that was opened before, and where its reader left off.</summary>
    sealed class RecentFile
    {
        public string File = "", Kind = ""; public DateTime When; public int Page; public double Offset, Zoom = 1; public Fit Fit = Fit.Auto; public int Turn; public bool Pairs;
    }

    /// <summary>What the program remembers between two runs.</summary>
    static class Settings
    {
        const int Most = 30;
        public static string Theme = "system"; public static bool Sidebar = true, Maximized; public static double SidebarWidth = 210, NotesHeight = 120; public static Rect Window = Rect.Empty;
        public static readonly List<RecentFile> Recent = new List<RecentFile>();
        /// <summary>Folder of the settings; tests use their own.</summary>
        public static string Folder = AppPaths.Data;

        static string FileName { get { return Path.Combine(Folder, "settings.xml"); } }

        public static void Load()
        {
            try
            {
                if (!File.Exists(FileName)) return; El r = El.Parse(File.ReadAllBytes(FileName)); if (r == null) return;
                string t = r.A("theme", "system"); Theme = t == "light" || t == "dark" ? t : "system"; Sidebar = r.Bool("sidebar", true); Maximized = r.Bool("maximized", false); SidebarWidth = Within(r.Dbl("sidebarWidth", 210), 140, 600); NotesHeight = Within(r.Dbl("notesHeight", 120), 60, 600);
                double w = r.Dbl("width", 0), h = r.Dbl("height", 0); if (w >= 200 && h >= 200 && w < 20000 && h < 20000) Window = new Rect(Within(r.Dbl("left", 0), -30000, 30000), Within(r.Dbl("top", 0), -30000, 30000), w, h);
                Recent.Clear();
                foreach (El e in r.Ks("file"))
                {
                    var f = new RecentFile { File = e.A("path", ""), Kind = e.A("kind", ""), Page = Math.Max(0, e.Int("page", 0)), Offset = Within(e.Dbl("offset", 0), -2, 2), Zoom = Within(e.Dbl("zoom", 1), PageView.MinZoom, PageView.MaxZoom), Turn = e.Int("turn", 0) & 3, Pairs = e.Bool("pairs", false) };
                    long ticks; if (long.TryParse(e.A("when", "0"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks) f.When = new DateTime(ticks, DateTimeKind.Utc); Fit fit; if (Enum.TryParse(e.A("fit", "Auto"), out fit) && Enum.IsDefined(typeof(Fit), fit)) f.Fit = fit;
                    if (f.File.Length > 0 && Recent.Count < Most) Recent.Add(f);
                }
            }
            catch (Exception x) { if (x is OutOfMemoryException) throw; Log.Write(x); }       // damaged settings are no reason not to start
        }

        static double Within(double v, double a, double b) { return double.IsNaN(v) ? a : Math.Max(a, Math.Min(b, v)); }

        public static void Save()
        {
            try
            {
                var s = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<triview"); Put(s, "theme", Theme); Put(s, "sidebar", Sidebar ? "1" : "0"); Put(s, "sidebarWidth", N(SidebarWidth)); Put(s, "notesHeight", N(NotesHeight)); Put(s, "maximized", Maximized ? "1" : "0");
                if (!Window.IsEmpty) { Put(s, "left", N(Window.X)); Put(s, "top", N(Window.Y)); Put(s, "width", N(Window.Width)); Put(s, "height", N(Window.Height)); } s.Append(">\r\n");
                foreach (RecentFile f in Recent) { s.Append("  <file"); Put(s, "path", f.File); Put(s, "kind", f.Kind); Put(s, "when", f.When.Ticks.ToString(CultureInfo.InvariantCulture)); Put(s, "page", f.Page.ToString(CultureInfo.InvariantCulture)); Put(s, "offset", N(f.Offset)); Put(s, "fit", f.Fit.ToString()); Put(s, "zoom", N(f.Zoom)); Put(s, "turn", f.Turn.ToString(CultureInfo.InvariantCulture)); Put(s, "pairs", f.Pairs ? "1" : "0"); s.Append("/>\r\n"); }
                s.Append("</triview>\r\n"); Directory.CreateDirectory(Folder); string next = FileName + ".new"; File.WriteAllText(next, s.ToString(), new UTF8Encoding(false));
                if (File.Exists(FileName)) File.Replace(next, FileName, null); else File.Move(next, FileName);
            }
            catch (IOException x) { Log.Write(x); }
            catch (UnauthorizedAccessException x) { Log.Write(x); }
        }

        static string N(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }
        static void Put(StringBuilder s, string name, string value)
        {
            s.Append(' ').Append(name).Append("=\""); foreach (char c in SecurityElement.Escape(value) ?? "") if (c >= ' ') s.Append(c); s.Append('"');
        }

        public static RecentFile Find(string file) { return Recent.Find(delegate(RecentFile r) { return string.Equals(r.File, file, StringComparison.OrdinalIgnoreCase); }); }

        /// <summary>Puts a file at the top of the list and returns its entry.</summary>
        public static RecentFile Touch(string file, string kind)
        {
            RecentFile r = Find(file) ?? new RecentFile { File = file }; Recent.Remove(r); Recent.Insert(0, r); r.Kind = kind; r.When = DateTime.UtcNow; if (Recent.Count > Most) Recent.RemoveRange(Most, Recent.Count - Most); return r;
        }
    }

    /// <summary>Unexpected errors go to a small file next to the settings.</summary>
    static class Log
    {
        static readonly object gate = new object();

        public static void Write(Exception x)
        {
            lock (gate)
            {
                try { Directory.CreateDirectory(Settings.Folder); string f = Path.Combine(Settings.Folder, "errors.log"); if (File.Exists(f) && new FileInfo(f).Length > 300000) File.Delete(f); File.AppendAllText(f, DateTime.Now.ToString("s") + "  " + x + "\r\n\r\n"); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
