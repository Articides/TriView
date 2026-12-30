using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TriView.Tests
{
    static partial class Tool
    {
        static byte[] Hex(string s) { var r = new byte[s.Length / 2]; for (int i = 0; i < r.Length; i++) r[i] = Convert.ToByte(s.Substring(2 * i, 2), 16); return r; }

        /// <summary>
        /// Office files with a password. The fixed values come from files that Office itself has written; they are
        /// published in the documentation of msoffcrypto-tool (MIT licence). Then: all files of a folder made by gen_locked.py.
        /// </summary>
        static int Locks(string folder, string originals)
        {
            const string real = "Password1234_";
            byte[] old = OfficeLock.StandardKey(real, Hex("e88266490c5bd1eebd2b4394e3f830ef"), 128, null); Check("Office 2007: key from the password", BitConverter.ToString(old) == BitConverter.ToString(Hex("40b13a71f90b966e375408f2d181a1aa")));
            byte[] input = Hex("516f732e966fac17b1c5d7d8cc36c928"), proof = Hex("2b6168dabe2911ad2bd37c1746745c14d3cf1bb140a48f4e6f3d23880872b16a"); Check("Office 2007: right password accepted", OfficeLock.Fits(old, input, proof)); old[3] ^= 1; Check("Office 2007: wrong key refused", !OfficeLock.Fits(old, input, proof));
            OfficeLock.Recipe e = Recipe("cbca1c999343fbad92075634150034b0", "39eea54e26e514798c284bc7714d38ac", "14376d6d817334e6b0ff4fd8221a7c678e5d8a784e8f999f4c188930c36a4b29c5b333605b5cd403b05003adcf18cca8cbab8debe373c65604a0becfae5c0ad0", "");
            foreach (string word in new[] { real, "Password1234", "password1234_", "" }) { byte[] a, b, k; OfficeLock.ReadKey(e, word, null, out a, out b, out k); Check("Office 2010 and later: " + (word == real ? "right password accepted" : "wrong password refused"), OfficeLock.Right(e, a, b) == (word == real)); }
            { byte[] a, b, k; OfficeLock.ReadKey(Recipe("4c725d45dc610f939412a04da7910466", "", "", "a16cd5165a7ab9d271113ed386a78cf49692e8e527b0c5fc0055ed080b7cb94b"), real, null, out a, out b, out k); Check("Office 2010 and later: key of the contents", BitConverter.ToString(k) == BitConverter.ToString(Hex("40206609d9faadf24b076aebf2c435b74292c8b8a7aa81bc679be89711b02ac2"))); }
            Console.WriteLine("  published values: " + (wrong == 0 ? "all right" : "WRONG"));
            foreach (string f in Directory.GetFiles(folder))
            {
                string name = Path.GetFileName(f), plain = null; foreach (string g in Directory.GetFiles(originals)) if (name.StartsWith(Path.GetFileNameWithoutExtension(g) + "_", StringComparison.Ordinal)) plain = g;
                byte[] d = File.ReadAllBytes(f); var asked = new List<bool>(); string[] say = { "wrong", "Gr\u00FCn & \u6F22\u5B57 1", "Gr\u00FCn & \u6F22\u5B57 1!" }; var clock = System.Diagnostics.Stopwatch.StartNew();
                byte[] open = OfficeLock.Find(d).Open(say[2], null); long ms = clock.ElapsedMilliseconds; byte[] want = File.ReadAllBytes(plain); bool same = open.Length == want.Length; for (int i = 0; same && i < want.Length; i++) same = open[i] == want[i];
                using (Document x = Opener.Open(d, delegate(bool again) { asked.Add(again); return say[asked.Count - 1]; }, null, null)) { bool good = same && x.PageCount > 0 && asked.Count == 3 && !asked[0] && asked[1] && asked[2]; Check(name, good); Console.WriteLine("  " + name + ": " + (good ? "same bytes, the third answer opens it, " + x.PageCount + " pages, unlocked in " + ms + " ms" : "asked " + asked.Count + ", same " + same)); }
                bool refused = false; try { Opener.Open(d, delegate { return null; }, null, null); } catch (PasswordException) { refused = true; } Check(name + ": giving up", refused);
            }
            Console.WriteLine(wrong == 0 ? "all fine" : wrong + " WRONG"); return wrong;
        }

        /// <summary>Damaged locked files: every one must be opened or refused with a message, and quickly.</summary>
        static int LockFuzz(string folder, int seconds, int seed)
        {
            string[] files = Array.FindAll(Directory.GetFiles(folder), x => new FileInfo(x).Length > 1024); var rnd = new Random(seed); var all = System.Diagnostics.Stopwatch.StartNew(); int runs = 0, opened = 0, refused = 0, word = 0, stopped = 0, failed = 0; long slowest = 0;
            while (all.ElapsedMilliseconds < seconds * 1000)
            {
                string f = files[rnd.Next(files.Length)]; byte[] d = File.ReadAllBytes(f); int one = rnd.Next(); var r = new Random(one); runs++;
                if (r.Next(6) == 0) Array.Resize(ref d, 512 + r.Next(d.Length - 512));
                else
                    for (int n = 1 + r.Next(12); n > 0; n--)
                    {
                        // The header, the first bytes of any sector (tables, folder, descriptions) or anywhere.
                        int at = r.Next(3) == 0 ? 24 + r.Next(80) : r.Next(2) == 0 ? r.Next(d.Length / 512) * 512 + r.Next(140) : r.Next(d.Length); if (at >= d.Length) continue; d[at] = r.Next(3) == 0 ? (byte)255 : r.Next(3) == 0 ? (byte)(d[at] ^ 1 << r.Next(8)) : (byte)r.Next(256);
                    }
                var t = System.Diagnostics.Stopwatch.StartNew(); int asked = 0;
                try { using (Document x = Opener.Open(d, delegate { return asked++ == 0 ? "Gr\u00FCn & \u6F22\u5B57 1!" : null; }, null, delegate { return t.ElapsedMilliseconds > 2500; })) { if (x.PageCount > 0) opened++; } }
                catch (PasswordException) { word++; } catch (DocumentException) { refused++; } catch (OperationCanceledException) { stopped++; } catch (Exception e) { failed++; Console.WriteLine("  FAILED " + Path.GetFileName(f) + " #" + one + ": " + e.ToString().Split('\n')[0]); Console.WriteLine(e.StackTrace.Split('\n')[0]); }
                slowest = Math.Max(slowest, t.ElapsedMilliseconds);
            }
            Console.WriteLine("seed " + seed + ": " + runs + " runs, " + opened + " opened, " + refused + " refused, " + word + " wrong password, " + stopped + " stopped, " + failed + " failures, slowest " + slowest + " ms"); return failed;
        }

        static OfficeLock.Recipe Recipe(string salt, string input, string proof, string key)
        {
            Func<string, string> b = delegate(string hex) { return Convert.ToBase64String(Hex(hex)); };
            return new OfficeLock.Recipe(El.Parse(Encoding.UTF8.GetBytes("<encryptedKey spinCount='100000' saltSize='16' blockSize='16' keyBits='256' hashSize='64' cipherAlgorithm='AES' cipherChaining='ChainingModeCBC' hashAlgorithm='SHA512' saltValue='" + b(salt) + "' encryptedVerifierHashInput='" + b(input) + "' encryptedVerifierHashValue='" + b(proof) + "' encryptedKeyValue='" + b(key) + "'/>")));
        }
    }
}
