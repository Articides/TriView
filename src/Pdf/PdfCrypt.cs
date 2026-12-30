using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace TriView.Pdf
{
    /// <summary>Standard security handler, revisions 2 to 6 (RC4, AES-128, AES-256).</summary>
    sealed class PdfCrypt
    {
        enum Method { None, Rc4, Aes128, Aes256 }

        static readonly byte[] Pad =
        {
            0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
            0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A
        };

        readonly byte[] key; readonly Method streams, strings;
        readonly Dictionary<string, Method> filters = new Dictionary<string, Method>();
        readonly bool encryptMetadata;

        public PdfCrypt(PdfDict e, byte[] id, string password)
        {
            string filter = e.Name("Filter");
            if (filter != null && filter != "Standard") throw new DocumentException("This PDF uses a security system (" + filter + ") that TriView does not support.");
            int v = e.Int("V", 0), r = e.Int("R", 2), bits = e.Int("Length", 40);
            if (bits < 40) bits *= 8;
            encryptMetadata = e.Bool("EncryptMetadata", true);
            streams = strings = v >= 5 ? Method.Aes256 : Method.Rc4;
            if (v >= 4)
            {
                PdfDict cf = e.Dict("CF");
                if (cf != null)
                    foreach (string k in cf.Keys)
                    {
                        PdfDict f = cf.Dict(k);
                        string m = f == null ? null : f.Name("CFM");
                        filters[k] = m == "V2" ? Method.Rc4 : m == "AESV2" ? Method.Aes128 : m == "AESV3" ? Method.Aes256 : Method.None;
                    }
                filters["Identity"] = Method.None;
                Method x;
                streams = filters.TryGetValue(e.Name("StmF") ?? "Identity", out x) ? x : Method.None;
                strings = filters.TryGetValue(e.Name("StrF") ?? "Identity", out x) ? x : Method.None;
                if (v == 4) bits = 128;
            }
            if (v == 1) bits = 40;
            byte[] o = Bytes(e, "O"), u = Bytes(e, "U");
            int n = Math.Max(5, Math.Min(16, bits / 8));
            string pw = password ?? "";
            if (r >= 5) key = OpenAes256(e, o, u, Encoding.UTF8.GetBytes(pw), r);
            else
            {
                byte[] raw = Encoding.GetEncoding(1252).GetBytes(pw);
                int p = unchecked((int)(long)e.Num_("P", 0));
                key = TryUser(raw, o, u, p, id, r, n) ?? TryOwner(raw, o, u, p, id, r, n);
            }
            if (key == null) throw new PasswordException(string.IsNullOrEmpty(password) ? "This PDF is protected with a password." : "That password did not open the file.");
        }

        static byte[] Bytes(PdfDict d, string k) { var s = d[k] as PdfString; return s == null ? new byte[0] : s.B; }

        static byte[] Padded(byte[] pw)
        {
            var r = new byte[32];
            int n = Math.Min(32, pw.Length);
            Buffer.BlockCopy(pw, 0, r, 0, n);
            Buffer.BlockCopy(Pad, 0, r, n, 32 - n);
            return r;
        }

        static byte[] Cat(params byte[][] parts)
        {
            int n = 0; foreach (byte[] p in parts) n += p.Length;
            var r = new byte[n]; n = 0;
            foreach (byte[] p in parts) { Buffer.BlockCopy(p, 0, r, n, p.Length); n += p.Length; }
            return r;
        }

        static byte[] Take(byte[] b, int from, int n)
        {
            var r = new byte[n];
            Buffer.BlockCopy(b, from, r, 0, Math.Max(0, Math.Min(n, b.Length - from)));
            return r;
        }

        static bool Same(byte[] a, byte[] b, int n)
        {
            if (a.Length < n || b.Length < n) return false;
            for (int i = 0; i < n; i++) if (a[i] != b[i]) return false;
            return true;
        }

        byte[] TryUser(byte[] pw, byte[] o, byte[] u, int p, byte[] id, int r, int n)
        {
            var pb = new[] { (byte)p, (byte)(p >> 8), (byte)(p >> 16), (byte)(p >> 24) };
            byte[] h = Md5.Hash(Cat(Padded(pw), Take(o, 0, 32), pb, id, r >= 4 && !encryptMetadata ? new byte[] { 255, 255, 255, 255 } : new byte[0]));
            if (r >= 3) for (int i = 0; i < 50; i++) h = Md5.Hash(Take(h, 0, n));
            byte[] k = Take(h, 0, n);
            if (r == 2) return Same(Rc4(k, Pad), u, 32) ? k : null;
            byte[] x = Rc4(k, Md5.Hash(Cat(Pad, id)));
            for (int i = 1; i < 20; i++) x = Rc4(Xor(k, i), x);
            return Same(x, u, 16) ? k : null;
        }

        byte[] TryOwner(byte[] pw, byte[] o, byte[] u, int p, byte[] id, int r, int n)
        {
            byte[] h = Md5.Hash(Padded(pw));
            if (r >= 3) for (int i = 0; i < 50; i++) h = Md5.Hash(Take(h, 0, n));
            byte[] k = Take(h, 0, n), x = Take(o, 0, 32);
            if (r == 2) x = Rc4(k, x);
            else for (int i = 19; i >= 0; i--) x = Rc4(Xor(k, i), x);
            return TryUser(x, o, u, p, id, r, n);
        }

        static byte[] Xor(byte[] k, int v) { var r = new byte[k.Length]; for (int i = 0; i < r.Length; i++) r[i] = (byte)(k[i] ^ v); return r; }

        static byte[] OpenAes256(PdfDict e, byte[] o, byte[] u, byte[] pw, int r)
        {
            if (pw.Length > 127) pw = Take(pw, 0, 127);
            if (o.Length < 48 || u.Length < 48) return null;
            byte[] u48 = Take(u, 0, 48), none = new byte[0];
            byte[] ue = Bytes(e, "UE"), oe = Bytes(e, "OE");
            if (Same(Hash(pw, Take(u, 32, 8), none, r), u, 32)) return Cbc(Hash(pw, Take(u, 40, 8), none, r), new byte[16], Take(ue, 0, 32), false);
            if (Same(Hash(pw, Take(o, 32, 8), u48, r), o, 32)) return Cbc(Hash(pw, Take(o, 40, 8), u48, r), new byte[16], Take(oe, 0, 32), false);
            return null;
        }

        /// <summary>Password hash of revision 5 (plain SHA-256) and revision 6 (algorithm 2.B).</summary>
        static byte[] Hash(byte[] pw, byte[] salt, byte[] extra, int r)
        {
            byte[] k = Sha(256, Cat(pw, salt, extra));
            if (r < 6) return k;
            for (int round = 0; ; round++)
            {
                byte[] one = Cat(pw, k, extra), k1 = new byte[one.Length * 64];
                for (int i = 0; i < 64; i++) Buffer.BlockCopy(one, 0, k1, i * one.Length, one.Length);
                byte[] ee = Cbc(Take(k, 0, 16), Take(k, 16, 16), k1, true);
                int mod = 0;
                for (int i = 0; i < 16; i++) mod += ee[i];
                mod %= 3;
                k = Sha(mod == 0 ? 256 : mod == 1 ? 384 : 512, ee);
                if (round >= 63 && ee[ee.Length - 1] <= round - 31) break;      // round counts from 0 here, from 1 in the standard
            }
            return Take(k, 0, 32);
        }

        static byte[] Sha(int bits, byte[] d)
        {
            using (HashAlgorithm h = bits == 256 ? (HashAlgorithm)new SHA256CryptoServiceProvider() : bits == 384 ? (HashAlgorithm)new SHA384CryptoServiceProvider() : new SHA512CryptoServiceProvider())
                return h.ComputeHash(d);
        }

        static byte[] Cbc(byte[] key, byte[] iv, byte[] data, bool encrypt)
        {
            using (var a = new AesCryptoServiceProvider { Mode = CipherMode.CBC, Padding = PaddingMode.None, KeySize = key.Length * 8 })
            {
                a.Key = key; a.IV = iv;
                using (ICryptoTransform t = encrypt ? a.CreateEncryptor() : a.CreateDecryptor()) return t.TransformFinalBlock(data, 0, data.Length);
            }
        }

        static byte[] Rc4(byte[] key, byte[] d)
        {
            var s = new byte[256];
            for (int i = 0; i < 256; i++) s[i] = (byte)i;
            for (int i = 0, j = 0; i < 256; i++) { j = (j + s[i] + key[i % key.Length]) & 255; byte t = s[i]; s[i] = s[j]; s[j] = t; }
            var o = new byte[d.Length];
            for (int k = 0, i = 0, j = 0; k < d.Length; k++)
            {
                i = (i + 1) & 255; j = (j + s[i]) & 255;
                byte t = s[i]; s[i] = s[j]; s[j] = t;
                o[k] = (byte)(d[k] ^ s[(s[i] + s[j]) & 255]);
            }
            return o;
        }

        public byte[] DecryptString(byte[] d, int num, int gen) { return Decrypt(strings, d, num, gen); }
        public byte[] DecryptStream(byte[] d, int num, int gen) { return Decrypt(streams, d, num, gen); }
        public byte[] DecryptWith(string filter, byte[] d, int num, int gen)
        {
            Method m;
            return Decrypt(filters.TryGetValue(filter, out m) ? m : Method.None, d, num, gen);
        }

        byte[] Decrypt(Method m, byte[] d, int num, int gen)
        {
            if (m == Method.None || d.Length == 0) return d;
            byte[] k = key;
            if (m != Method.Aes256)
            {
                var ext = new[] { (byte)num, (byte)(num >> 8), (byte)(num >> 16), (byte)gen, (byte)(gen >> 8) };
                k = Take(Md5.Hash(m == Method.Aes128 ? Cat(key, ext, new byte[] { 0x73, 0x41, 0x6C, 0x54 }) : Cat(key, ext)), 0, Math.Min(16, key.Length + 5));
            }
            if (m == Method.Rc4) return Rc4(k, d);
            int body = (d.Length - 16) & ~15;
            if (body <= 0) return new byte[0];
            byte[] r = Cbc(k, Take(d, 0, 16), Take(d, 16, body), false);
            int pad = r[r.Length - 1];
            return pad >= 1 && pad <= 16 ? Take(r, 0, r.Length - pad) : r;
        }
    }

    /// <summary>MD5, needed by old PDF encryption and unavailable from Windows when the FIPS policy is on.</summary>
    static class Md5
    {
        static readonly int[] Shift = { 7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21 };
        static readonly uint[] K = MakeK();
        static uint[] MakeK()
        {
            var k = new uint[64];
            for (int i = 0; i < 64; i++) k[i] = (uint)(long)Math.Floor(Math.Abs(Math.Sin(i + 1)) * 4294967296.0);
            return k;
        }

        public static byte[] Hash(byte[] d)
        {
            int n = ((d.Length + 8) / 64 + 1) * 64;
            var m = new byte[n];
            Buffer.BlockCopy(d, 0, m, 0, d.Length);
            m[d.Length] = 0x80;
            ulong bits = (ulong)d.Length * 8;
            for (int i = 0; i < 8; i++) m[n - 8 + i] = (byte)(bits >> (8 * i));
            uint a0 = 0x67452301, b0 = 0xEFCDAB89, c0 = 0x98BADCFE, d0 = 0x10325476;
            var w = new uint[16];
            for (int p = 0; p < n; p += 64)
            {
                for (int i = 0; i < 16; i++) w[i] = (uint)(m[p + i * 4] | (m[p + i * 4 + 1] << 8) | (m[p + i * 4 + 2] << 16) | (m[p + i * 4 + 3] << 24));
                uint a = a0, b = b0, c = c0, e = d0;
                for (int i = 0; i < 64; i++)
                {
                    uint f; int g;
                    if (i < 16) { f = (b & c) | (~b & e); g = i; }
                    else if (i < 32) { f = (e & b) | (~e & c); g = (5 * i + 1) & 15; }
                    else if (i < 48) { f = b ^ c ^ e; g = (3 * i + 5) & 15; }
                    else { f = c ^ (b | ~e); g = (7 * i) & 15; }
                    uint t = a + f + K[i] + w[g];
                    int s = Shift[(i >> 4) * 4 + (i & 3)];
                    a = e; e = c; c = b; b = b + ((t << s) | (t >> (32 - s)));
                }
                a0 += a; b0 += b; c0 += c; d0 += e;
            }
            var r = new byte[16]; int q = 0;
            foreach (uint v in new[] { a0, b0, c0, d0 }) for (int i = 0; i < 4; i++) r[q++] = (byte)(v >> (8 * i));
            return r;
        }
    }
}
