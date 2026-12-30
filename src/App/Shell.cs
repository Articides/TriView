using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace TriView.App
{
    /// <summary>Follows links that lead out of a document.</summary>
    static class Shell
    {
        /// <summary>Hands an address to the standard browser or mail program. Tests put something else here.</summary>
        public static Action<string> Start = delegate(string address) { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } };

        public static void Follow(MainWindow w, string address, string from)
        {
            string u = address.Trim(); if (u.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) u = "http://" + u; Uri a;
            if (Uri.TryCreate(u, UriKind.Absolute, out a) && (a.Scheme == "http" || a.Scheme == "https" || a.Scheme == "mailto")) { try { Start(a.AbsoluteUri); } catch (Win32Exception x) { Dialogs.Tell(w, "The link cannot be opened", x.Message); } return; }
            // Other documents open here; anything else, programs above all, is never started from a document.
            string file = null; try { file = a != null && a.IsFile ? a.LocalPath : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(from), Uri.UnescapeDataString(u.Split('#')[0]))); } catch (ArgumentException) { } catch (NotSupportedException) { } catch (PathTooLongException) { }
            if (file != null && !file.StartsWith(@"\\", StringComparison.Ordinal) && Look.KindOf(file) != "" && File.Exists(file)) { w.Open(file); return; }
            if (Dialogs.Ask(w, "This link leads somewhere else", u + "\n\nTriView opens web addresses and PDF, Word and PowerPoint files on this computer.", "Copy address", "Close") == 0) DocumentPane.ToClipboard(u);
        }
    }
}
