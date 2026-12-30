using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace TriView
{
    /// <summary>
    /// The container of the old Office files, a small file system inside a file. Files of today use it only when
    /// they are locked with a password: the document itself then lies encrypted in one of the streams.
    /// </summary>
    sealed class CompoundFile
    {
        readonly byte[] d, names, small; readonly int size, cutoff;
        readonly List<int> next = new List<int>(), nextSmall = new List<int>();      // which sector comes after which

        public CompoundFile(byte[] file)
        {
            d = file; int shift = d.Length < 512 ? 0 : BitConverter.ToUInt16(d, 30); if (shift != 9 && shift != 12) throw Damaged();
            size = 1 << shift; cutoff = Int(d, 56); int most = d.Length / size + 1, per = size / 4;
            // The places of the table are listed in the header and, when it is large, in sectors of their own.
            var where = new List<int>(); for (int i = 0; i < 109; i++) where.Add(Int(d, 76 + 4 * i));
            for (int s = Int(d, 68); s >= 0 && where.Count <= most + 109; )
            {
                long at = (s + 1L) * size; if (at + size > d.Length) break;
                for (int i = 0; i < per - 1; i++) where.Add(Int(d, (int)at + 4 * i));
                s = Int(d, (int)at + size - 4);
            }
            foreach (int s in where)
            {
                long at = (s + 1L) * size; if (s < 0 || at + size > d.Length || next.Count >= most) break;
                for (int i = 0; i < per; i++) next.Add(Int(d, (int)at + 4 * i));
            }
            names = Follow(d, size, size, Int(d, 48), next, -1); if (names.Length < 128) throw Damaged();
            small = Follow(d, size, size, Int(names, 116), next, -1); byte[] t = Follow(d, size, size, Int(d, 60), next, -1);
            for (int i = 0; i + 4 <= t.Length; i += 4) nextSmall.Add(Int(t, i));
        }

        public static DocumentException Damaged() { return new DocumentException("This file is damaged and cannot be opened."); }

        static int Int(byte[] b, int at) { return BitConverter.ToInt32(b, at); }

        /// <summary>Puts the sectors of a stream together. A length of -1 means up to the end of the chain.</summary>
        static byte[] Follow(byte[] from, int start, int unit, int first, List<int> after, long length)
        {
            var r = new MemoryStream(); int steps = after.Count;
            for (int s = first; s >= 0 && s < after.Count && steps-- > 0 && (length < 0 || r.Length < length); s = after[s])
            {
                long at = (long)s * unit + start; if (at >= from.Length) break;
                r.Write(from, (int)at, (int)Math.Min(unit, from.Length - at));
            }
            if (length >= 0) { if (r.Length < length) throw Damaged(); r.SetLength(length); }
            return r.ToArray();
        }

        /// <summary>The contents of the stream with this name, or null.</summary>
        public byte[] Stream(string name)
        {
            for (int i = 0; i + 128 <= names.Length; i += 128)
            {
                if (names[i + 66] != 2 || BitConverter.ToUInt16(names, i + 64) != name.Length * 2 + 2 || Encoding.Unicode.GetString(names, i, name.Length * 2) != name) continue;
                long length = size == 512 ? (uint)Int(names, i + 120) : BitConverter.ToInt64(names, i + 120); if (length < 0 || length > d.Length) throw Damaged();
                int first = Int(names, i + 116); return length < cutoff ? Follow(small, 0, 64, first, nextSmall, length) : Follow(d, size, size, first, next, length);
            }
            return null;
        }
    }

    /// <summary>
    /// A Word or PowerPoint file that is locked with a password. Office 2007 did this in one way ("standard"), everything
    /// since Office 2010 does it in another ("agile"), where the file says in XML how it was encrypted.
    /// </summary>
    sealed class OfficeLock
    {
        // Parts of the keys for the three things that are encrypted with the password.
        static readonly byte[] ForInput = { 0xFE, 0xA7, 0xD2, 0x76, 0x3B, 0x4B, 0x9E, 0x79 }, ForProof = { 0xD7, 0xAA, 0x0F, 0x6D, 0x30, 0x61, 0x34, 0x4E }, ForKey = { 0x14, 0x6E, 0x0B, 0xE7, 0xAB, 0xAC, 0xD0, 0xD6 };
        const int Segment = 4096, OldRounds = 50000, MostRounds = 10000000;

        readonly byte[] body; readonly Recipe contents, lockedKey;             // since Office 2010
        readonly byte[] salt, input, proof; readonly int bits;                 // Office 2007

        /// <summary>Reads how the file was locked, so that nobody is asked for a password that could not be used.</summary>
        OfficeLock(byte[] info, byte[] body)
        {
            this.body = body; int kind = BitConverter.ToUInt16(info, 2);
            if (kind == 4)
            {
                El root = El.Parse(Part(info, 8, info.Length - 8)), key = null; if (root != null) foreach (El e in root.All("x:encryptedKey")) if (key == null && e.Has("spinCount")) key = e;
                if (key == null || root.K("x:keyData") == null) throw Unknown(); contents = new Recipe(root.K("x:keyData")); lockedKey = new Recipe(key);
            }
            else if (kind == 2)
            {
                if (info.Length < 32) throw CompoundFile.Damaged(); int head = BitConverter.ToInt32(info, 8), cipher = BitConverter.ToInt32(info, 20); long at = 12L + head; bits = BitConverter.ToInt32(info, 28);
                if (head < 32 || at + 72 > info.Length) throw CompoundFile.Damaged(); if (cipher != 0x660E && cipher != 0x660F && cipher != 0x6610 || bits != 128 && bits != 192 && bits != 256) throw Unknown();
                salt = Part(info, (int)at + 4, 16); input = Part(info, (int)at + 20, 16); proof = Part(info, (int)at + 40, 32);
            }
            else throw Unknown();
        }

        /// <summary>Null when the file is not locked, but an old .doc or .ppt.</summary>
        public static OfficeLock Find(byte[] file)
        {
            var c = new CompoundFile(file); byte[] body = c.Stream("EncryptedPackage"); if (body == null) return null;
            byte[] info = c.Stream("EncryptionInfo"); if (info == null) throw new DocumentException("An organization decides who may read this file. Only Office can open it.");
            if (info.Length < 8 || body.Length < 8) throw CompoundFile.Damaged();
            try { return new OfficeLock(info, body); } catch (FormatException) { throw CompoundFile.Damaged(); } catch (System.Xml.XmlException) { throw CompoundFile.Damaged(); }
        }

        static DocumentException Unknown() { return new DocumentException("This file is locked in an unusual way that TriView does not know."); }

        /// <summary>The unlocked file. Raises a <see cref="PasswordException"/> when the password is missing or wrong.</summary>
        public byte[] Open(string password, Func<bool> cancelled)
        {
            if (password == null) throw new PasswordException("This file is protected with a password.");
            byte[] r; try { r = contents != null ? OpenAgile(password, cancelled) : OpenStandard(password, cancelled); } catch (CryptographicException) { throw CompoundFile.Damaged(); }
            if (r == null) throw new PasswordException("That password did not open the file."); return r;
        }

        // ------------------------------------------------------------------ since Office 2010

        /// <summary>One of the two descriptions in the file: how the contents, or how the key to them was encrypted.</summary>
        public sealed class Recipe
        {
            public readonly int Bits, Rounds, InputLength; public readonly string Hash; public readonly byte[] Salt, Input, Proof, Key;

            public Recipe(El e)
            {
                Bits = e.Int("keyBits", 0); Rounds = e.Int("spinCount", 0); InputLength = e.Int("saltSize", 16); Hash = e.A("hashAlgorithm", ""); Salt = Read(e, "saltValue");
                Input = Read(e, "encryptedVerifierHashInput"); Proof = Read(e, "encryptedVerifierHashValue"); Key = Read(e, "encryptedKeyValue"); Hasher(Hash).Dispose();
                if (e.A("cipherAlgorithm") != "AES" || e.A("cipherChaining") != "ChainingModeCBC" || e.Int("blockSize", 0) != 16 || Bits != 128 && Bits != 192 && Bits != 256 || Rounds < 0 || Rounds > MostRounds) throw Unknown();
            }

            static byte[] Read(El e, string name) { return Convert.FromBase64String(e.A(name, "")); }
        }

        byte[] OpenAgile(string password, Func<bool> cancelled)
        {
            byte[] a, b, key; ReadKey(lockedKey, password, cancelled, out a, out b, out key); if (!Right(lockedKey, a, b)) return null;
            key = Part(key, 0, contents.Bits / 8); byte[] r = Result();
            using (HashAlgorithm h = Hasher(contents.Hash)) using (var aes = new AesCryptoServiceProvider { Mode = CipherMode.CBC, Padding = PaddingMode.None })
                for (int i = 0, at = 0; at < r.Length; i++, at += Segment)
                {
                    int n = Math.Min(Segment, body.Length - 8 - at) & ~15; if (n <= 0) break; Check(cancelled);
                    using (ICryptoTransform t = aes.CreateDecryptor(key, Fit(h.ComputeHash(Join(contents.Salt, BitConverter.GetBytes(i))), 16))) { byte[] p = t.TransformFinalBlock(body, 8 + at, n); Buffer.BlockCopy(p, 0, r, at, Math.Min(n, r.Length - at)); }
                }
            return r;
        }

        /// <summary>Decrypts what is locked with the password itself: a random value, the hash of it, and the key to the contents.</summary>
        public static void ReadKey(Recipe how, string password, Func<bool> cancelled, out byte[] input, out byte[] proof, out byte[] key)
        {
            using (HashAlgorithm h = Hasher(how.Hash))
            {
                byte[] x = Stretch(h, how.Salt, password, how.Rounds, cancelled); Func<byte[], byte[], byte[]> open = delegate(byte[] part, byte[] secret) { return Aes(Fit(h.ComputeHash(Join(x, part)), how.Bits / 8), Fit(how.Salt, 16), secret); };
                input = open(ForInput, how.Input); proof = open(ForProof, how.Proof); key = open(ForKey, how.Key);
            }
        }

        /// <summary>Whether the password was the right one: then the hash belongs to the random value.</summary>
        public static bool Right(Recipe how, byte[] input, byte[] proof)
        {
            if (how.InputLength < 1 || how.InputLength > input.Length) throw CompoundFile.Damaged();
            using (HashAlgorithm h = Hasher(how.Hash)) return Same(h.ComputeHash(input, 0, how.InputLength), proof, h.HashSize / 8);
        }

        static HashAlgorithm Hasher(string name)
        {
            switch (name.Replace("-", "").ToUpperInvariant())
            {
                case "SHA1": return new SHA1CryptoServiceProvider(); case "SHA256": return new SHA256CryptoServiceProvider(); case "SHA384": return new SHA384CryptoServiceProvider(); case "SHA512": return new SHA512CryptoServiceProvider();
            }
            throw Unknown();
        }

        // ------------------------------------------------------------------ Office 2007

        byte[] OpenStandard(string password, Func<bool> cancelled)
        {
            byte[] key = StandardKey(password, salt, bits, cancelled); if (!Fits(key, input, proof)) return null;
            byte[] r = Result(), p = Aes(key, null, Part(body, 8, (body.Length - 8) & ~15)); Buffer.BlockCopy(p, 0, r, 0, Math.Min(p.Length, r.Length)); return r;
        }

        public static byte[] StandardKey(string password, byte[] salt, int bits, Func<bool> cancelled)
        {
            using (var h = new SHA1CryptoServiceProvider())
            {
                byte[] x = h.ComputeHash(Join(Stretch(h, salt, password, OldRounds, cancelled), new byte[4])), a = new byte[64], b = new byte[64];
                for (int i = 0; i < 64; i++) { byte v = i < x.Length ? x[i] : (byte)0; a[i] = (byte)(v ^ 0x36); b[i] = (byte)(v ^ 0x5C); }
                return Part(Join(h.ComputeHash(a), h.ComputeHash(b)), 0, bits / 8);
            }
        }

        public static bool Fits(byte[] key, byte[] input, byte[] proof) { using (var h = new SHA1CryptoServiceProvider()) return Same(h.ComputeHash(Aes(key, null, input)), Aes(key, null, proof), 20); }

        // ------------------------------------------------------------------ both

        /// <summary>Hashes the password over and over, so that trying out many passwords takes long.</summary>
        static byte[] Stretch(HashAlgorithm h, byte[] salt, string password, int rounds, Func<bool> cancelled)
        {
            byte[] x = h.ComputeHash(Join(salt, Encoding.Unicode.GetBytes(password))), b = new byte[4 + x.Length];
            for (int i = 0; i < rounds; i++)
            {
                if ((i & 4095) == 0) Check(cancelled); b[0] = (byte)i; b[1] = (byte)(i >> 8); b[2] = (byte)(i >> 16); b[3] = (byte)(i >> 24);
                Buffer.BlockCopy(x, 0, b, 4, x.Length); x = h.ComputeHash(b);
            }
            return x;
        }

        static void Check(Func<bool> cancelled) { if (cancelled != null && cancelled()) throw new OperationCanceledException(); }

        /// <summary>Room for the unlocked file; its length is written before the encrypted bytes.</summary>
        byte[] Result() { long n = BitConverter.ToInt64(body, 0); if (n < 0) throw CompoundFile.Damaged(); return new byte[(int)Math.Min(n, body.Length - 8)]; }

        /// <summary>Decrypts whole blocks, chained when there is a start value and one by one without.</summary>
        static byte[] Aes(byte[] key, byte[] start, byte[] data)
        {
            if (data.Length == 0) return data;
            using (var a = new AesCryptoServiceProvider { Mode = start == null ? CipherMode.ECB : CipherMode.CBC, Padding = PaddingMode.None })
            using (ICryptoTransform t = a.CreateDecryptor(key, start ?? new byte[16])) return t.TransformFinalBlock(data, 0, data.Length);
        }

        static byte[] Part(byte[] b, int from, int n) { var r = new byte[n]; Buffer.BlockCopy(b, from, r, 0, Math.Max(0, Math.Min(n, b.Length - from))); return r; }
        static byte[] Join(byte[] a, byte[] b) { var r = new byte[a.Length + b.Length]; Buffer.BlockCopy(a, 0, r, 0, a.Length); Buffer.BlockCopy(b, 0, r, a.Length, b.Length); return r; }
        static byte[] Fit(byte[] b, int n) { var r = new byte[n]; for (int i = 0; i < n; i++) r[i] = i < b.Length ? b[i] : (byte)0x36; return r; }
        static bool Same(byte[] a, byte[] b, int n) { if (a.Length < n || b.Length < n) return false; for (int i = 0; i < n; i++) if (a[i] != b[i]) return false; return true; }
    }
}
