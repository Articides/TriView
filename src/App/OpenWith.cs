using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace TriView.App
{
    /// <summary>
    /// Offers TriView where Windows asks which program to open a file with. This happens only when somebody asks for it,
    /// is stored for this user alone, and can be taken back. The standard programs of Windows stay as they are.
    /// </summary>
    static class OpenWith
    {
        // Name of the entry, what the files are called, and their endings.
        static readonly string[][] kinds = { new[] { "TriView.Pdf", "PDF document", ".pdf" }, new[] { "TriView.Word", "Word document", ".docx", ".docm", ".dotx", ".dotm" }, new[] { "TriView.PowerPoint", "PowerPoint presentation", ".pptx", ".pptm", ".ppsx", ".ppsm", ".potx", ".potm" } };
        const string Classes = @"Software\Classes\", Own = @"Software\TriView", Programs = @"Software\RegisteredApplications", List = "OpenWithProgids";

        static string Exe { get { using (Process p = Process.GetCurrentProcess()) return p.MainModule.FileName; } }
        static string Line(string exe) { return "\"" + exe + "\" \"%1\""; }

        public static bool IsOn() { try { return IsOn(Registry.CurrentUser, Exe); } catch (Exception x) { if (!Usual(x)) throw; return false; } }

        static bool Usual(Exception x) { return x is SecurityException || x is UnauthorizedAccessException || x is IOException || x is Win32Exception; }

        /// <summary>True when the entry exists and leads to this copy of the program.</summary>
        public static bool IsOn(RegistryKey user, string exe) { using (RegistryKey k = user.OpenSubKey(Classes + kinds[0][0] + @"\shell\open\command")) return k != null && string.Equals(k.GetValue(null) as string, Line(exe), StringComparison.OrdinalIgnoreCase); }

        public static void Add(RegistryKey user, string exe)
        {
            string icon = "\"" + exe + "\",0";
            foreach (string[] kind in kinds)
            {
                using (RegistryKey k = user.CreateSubKey(Classes + kind[0])) { k.SetValue(null, kind[1]); using (RegistryKey i = k.CreateSubKey("DefaultIcon")) i.SetValue(null, icon); using (RegistryKey c = k.CreateSubKey(@"shell\open\command")) c.SetValue(null, Line(exe)); }
                for (int i = 2; i < kind.Length; i++) using (RegistryKey k = user.CreateSubKey(Classes + kind[i] + "\\" + List)) k.SetValue(kind[0], "");
            }
            using (RegistryKey k = user.CreateSubKey(Own + @"\Capabilities")) { k.SetValue("ApplicationName", "TriView"); k.SetValue("ApplicationDescription", "Opens PDF, Word and PowerPoint files"); k.SetValue("ApplicationIcon", icon); using (RegistryKey f = k.CreateSubKey("FileAssociations")) foreach (string[] kind in kinds) for (int i = 2; i < kind.Length; i++) f.SetValue(kind[i], kind[0]); }
            using (RegistryKey k = user.CreateSubKey(Programs)) k.SetValue("TriView", Own + @"\Capabilities");
        }

        public static void Remove(RegistryKey user)
        {
            using (RegistryKey k = user.OpenSubKey(Programs, true)) if (k != null) k.DeleteValue("TriView", false); user.DeleteSubKeyTree(Own, false);
            foreach (string[] kind in kinds)
            {
                for (int i = 2; i < kind.Length; i++) { string at = Classes + kind[i]; using (RegistryKey k = user.OpenSubKey(at + "\\" + List, true)) if (k != null) k.DeleteValue(kind[0], false); DropEmpty(user, at + "\\" + List); DropEmpty(user, at); }
                user.DeleteSubKeyTree(Classes + kind[0], false);
            }
        }

        /// <summary>Removes a key that holds nothing at all.</summary>
        static void DropEmpty(RegistryKey user, string name) { bool empty; using (RegistryKey k = user.OpenSubKey(name)) empty = k != null && k.ValueCount == 0 && k.SubKeyCount == 0; if (empty) user.DeleteSubKey(name, false); }

        /// <summary>Asks, and then adds or removes the entry.</summary>
        public static void Offer(MainWindow w)
        {
            try
            {
                if (IsOn())
                {
                    if (Dialogs.Ask(w, "Remove TriView from “Open with”?", "Windows will no longer offer TriView for PDF, Word and PowerPoint files. The program itself stays where it is.", "Remove", "Cancel") != 0) return; Remove(Registry.CurrentUser); Native.TellExplorer(); return;
                }
                if (Dialogs.Ask(w, "Show TriView in “Open with”?", "Windows will offer TriView when you right-click a PDF, Word or PowerPoint file and choose “Open with”. Your standard programs stay as they are.\n\nThe entry leads to this file:\n" + Exe + "\n\nIf you move the program, choose this again.", "Add", "Cancel") != 0) return;
                Add(Registry.CurrentUser, Exe); Native.TellExplorer(); Dialogs.Tell(w, "TriView is in the list now", "Right-click a file, choose “Open with” and then TriView.\n\nTo open a kind of file with TriView every time, choose “Open with”, “Choose another app”, TriView, and tick “Always use this app”.");
            }
            catch (Exception x) { if (!Usual(x)) throw; Log.Write(x); Dialogs.Tell(w, "Windows did not allow this", x.Message); }
        }
    }
}
