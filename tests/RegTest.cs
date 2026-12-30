using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using TriView.App;

namespace TriView.Tests
{
    static partial class Tool
    {
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] static extern int RegLoadAppKey(string file, out IntPtr key, int access, int options, int reserved);

        static void Dump(RegistryKey k, string at, StringBuilder s)
        {
            string[] v = k.GetValueNames(); Array.Sort(v, StringComparer.Ordinal); s.Append(at).Append("\\\n"); foreach (string n in v) s.Append("    ").Append(at).Append(" : ").Append(n.Length == 0 ? "(default)" : n).Append(" = ").Append(k.GetValue(n)).Append('\n'); string[] c = k.GetSubKeyNames(); Array.Sort(c, StringComparer.Ordinal); foreach (string n in c) using (RegistryKey x = k.OpenSubKey(n)) Dump(x, at + "\\" + n, s);
        }

        static string Dump(RegistryKey k) { var s = new StringBuilder(); Dump(k, "", s); return s.ToString(); }

        /// <summary>Adds and removes the "Open with" entries in a registry file of its own; the registry of the user is not touched: openwith folder</summary>
        static int OpenWithTest(string folder)
        {
            string file = Path.Combine(folder, "hive" + System.Diagnostics.Process.GetCurrentProcess().Id + ".dat"); IntPtr h; int e = RegLoadAppKey(file, out h, 0xF003F, 0, 0); if (e != 0) { Console.WriteLine("no private registry: " + e); return 1; }
            using (RegistryKey user = RegistryKey.FromHandle(new SafeRegistryHandle(h, true)))
            {
                // What other programs may have left there.
                using (RegistryKey k = user.CreateSubKey(@"Software\Classes\.pdf\OpenWithProgids")) k.SetValue("Other.Pdf", ""); using (RegistryKey k = user.CreateSubKey(@"Software\Classes\.docx")) k.SetValue(null, "Word.Document.12"); using (RegistryKey k = user.CreateSubKey(@"Software\Classes\Other.Pdf\shell\open\command")) k.SetValue(null, "other.exe"); using (RegistryKey k = user.CreateSubKey(@"Software\RegisteredApplications")) k.SetValue("Other", "x");
                string before = Dump(user), exe = @"C:\Some folder\TriView.exe"; Check("not there at first", !OpenWith.IsOn(user, exe)); OpenWith.Add(user, exe); string with = Dump(user); Console.WriteLine(with); Check("there after adding", OpenWith.IsOn(user, exe)); Check("does not count for another copy", !OpenWith.IsOn(user, @"D:\TriView.exe")); OpenWith.Add(user, exe); Check("adding twice changes nothing", Dump(user) == with);
                OpenWith.Remove(user); Check("everything as before after removing", Dump(user) == before); if (Dump(user) != before) Console.WriteLine("BEFORE\n" + before + "\nAFTER\n" + Dump(user)); OpenWith.Remove(user); Check("removing twice", Dump(user) == before); Check("not there at the end", !OpenWith.IsOn(user, exe));
            }
            Console.WriteLine(wrong == 0 ? "open with: all fine" : "open with: " + wrong + " problems"); return wrong == 0 ? 0 : 1;
        }
    }
}
