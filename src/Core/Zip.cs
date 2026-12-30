using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TriView
{
    /// <summary>Raised for problems the user should be told about in plain words.</summary>
    class DocumentException : Exception
    {
        public DocumentException(string message) : base(message) { }
        public DocumentException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>The document needs a password that was not supplied or was wrong.</summary>
    sealed class PasswordException : DocumentException
    {
        public PasswordException(string message) : base(message) { }
    }

    /// <summary>Read-only ZIP archive reader (stored and deflated entries, ZIP64 sizes, damaged directories).</summary>
    sealed class ZipFile
    {
        sealed class Entry
        {
            public int Method;
            public long CompSize, Size, LocalOffset;
            public bool Encrypted;
        }

        readonly byte[] data;
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public ZipFile(byte[] bytes)
        {
            data = bytes;
            if (!ReadCentralDirectory()) ScanLocalHeaders();
            if (entries.Count == 0) throw new DocumentException("This file is not a valid Office document (no ZIP contents were found).");
        }

        public IEnumerable<string> Names { get { return entries.Keys; } }
        public bool Has(string name) { return entries.ContainsKey(Normalize(name)); }

        /// <summary>One spelling for every name: some programs write "my%20picture.png" where others write "my picture.png".</summary>
        static string Normalize(string name)
        {
            name = name.Replace('\\', '/'); if (name.IndexOf('%') >= 0) name = Uri.UnescapeDataString(name);
            while (name.StartsWith("/")) name = name.Substring(1);
            return name;
        }

        int U16(long p) { return data[p] | (data[p + 1] << 8); }
        uint U32(long p) { return (uint)(data[p] | (data[p + 1] << 8) | (data[p + 2] << 16) | (data[p + 3] << 24)); }
        long I64(long p) { return (long)(U32(p) | ((ulong)U32(p + 4) << 32)); }

        bool ReadCentralDirectory()
        {
            long eocd = -1;
            long min = Math.Max(0, data.LongLength - 65557 - 22);
            for (long i = data.LongLength - 22; i >= min; i--)
                if (data[i] == 0x50 && data[i + 1] == 0x4B && data[i + 2] == 5 && data[i + 3] == 6) { eocd = i; break; }
            if (eocd < 0) return false;
            long count = U16(eocd + 10), size = U32(eocd + 12), offset = U32(eocd + 16);
            if (offset == 0xFFFFFFFF || count == 0xFFFF || size == 0xFFFFFFFF)
            {
                long loc = eocd - 20;
                if (loc >= 0 && U32(loc) == 0x07064B50)
                {
                    long e64 = I64(loc + 8);
                    if (e64 >= 0 && e64 + 56 <= data.LongLength && U32(e64) == 0x06064B50)
                    {
                        count = I64(e64 + 32); size = I64(e64 + 40); offset = I64(e64 + 48);
                    }
                }
            }
            // Data in front of the archive shifts every stored offset by the same amount.
            long shift = 0;
            if (offset < 0 || offset + 4 > data.LongLength || U32(offset) != 0x02014B50)
            {
                long guess = eocd - size;
                if (guess < 0 || guess + 4 > data.LongLength || U32(guess) != 0x02014B50) return count == 0;
                shift = guess - offset;
                offset = guess;
            }
            long p = offset;
            for (long i = 0; i < count; i++)
            {
                if (p + 46 > data.LongLength || U32(p) != 0x02014B50) break;
                int flags = U16(p + 8);
                var e = new Entry { Method = U16(p + 10), CompSize = U32(p + 20), Size = U32(p + 24), LocalOffset = U32(p + 42), Encrypted = (flags & 1) != 0 };
                int nl = U16(p + 28), xl = U16(p + 30), cl = U16(p + 32);
                if (p + 46 + nl + xl > data.LongLength) break;
                string name = DecodeName(p + 46, nl, (flags & 0x800) != 0);
                long x = p + 46 + nl, xe = x + xl;
                while (x + 4 <= xe)
                {
                    int id = U16(x), sz = U16(x + 2); long q = x + 4;
                    if (id == 1)
                    {
                        if (e.Size == 0xFFFFFFFF && q + 8 <= xe) { e.Size = I64(q); q += 8; }
                        if (e.CompSize == 0xFFFFFFFF && q + 8 <= xe) { e.CompSize = I64(q); q += 8; }
                        if (e.LocalOffset == 0xFFFFFFFF && q + 8 <= xe) { e.LocalOffset = I64(q); }
                    }
                    x += 4 + sz;
                }
                e.LocalOffset += shift;
                if (!name.EndsWith("/")) entries[Normalize(name)] = e;
                p += 46 + nl + xl + cl;
            }
            return entries.Count > 0;
        }

        string DecodeName(long p, int n, bool utf8)
        {
            var enc = utf8 ? Encoding.UTF8 : Encoding.GetEncoding(437);
            for (int i = 0; !utf8 && i < n; i++) if (data[p + i] >= 0x80) { enc = Encoding.UTF8; break; }
            return enc.GetString(data, (int)p, n);
        }

        void ScanLocalHeaders()
        {
            long p = 0;
            while (p + 30 <= data.LongLength)
            {
                if (data[p] != 0x50 || data[p + 1] != 0x4B || data[p + 2] != 3 || data[p + 3] != 4) { p++; continue; }
                int flags = U16(p + 6), nl = U16(p + 26), xl = U16(p + 28);
                if (p + 30 + nl + xl > data.LongLength) break;
                var e = new Entry { Method = U16(p + 8), CompSize = U32(p + 18), Size = U32(p + 22), LocalOffset = p, Encrypted = (flags & 1) != 0 };
                string name = DecodeName(p + 30, nl, (flags & 0x800) != 0);
                long start = p + 30 + nl + xl;
                if ((flags & 8) != 0 || e.CompSize == 0 || e.CompSize == 0xFFFFFFFF)
                {
                    long q = start;
                    while (q + 4 <= data.LongLength && !(data[q] == 0x50 && data[q + 1] == 0x4B && ((data[q + 2] == 3 && data[q + 3] == 4) || (data[q + 2] == 1 && data[q + 3] == 2) || (data[q + 2] == 7 && data[q + 3] == 8)))) q++;
                    if (q + 4 > data.LongLength) q = data.LongLength;
                    e.CompSize = q - start; e.Size = 0;
                }
                if (!name.EndsWith("/")) entries[Normalize(name)] = e;
                p = start + Math.Max(0, e.CompSize);
            }
        }

        /// <summary>Returns the decompressed bytes of an entry, or null when it does not exist.</summary>
        public byte[] Read(string name)
        {
            Entry e;
            if (!entries.TryGetValue(Normalize(name), out e)) return null;
            if (e.Encrypted) throw new DocumentException("This document is protected with a password inside its ZIP container, which TriView cannot open.");
            long p = e.LocalOffset;
            if (p < 0 || p + 30 > data.LongLength || U32(p) != 0x04034B50) return null;
            long start = p + 30 + U16(p + 26) + U16(p + 28);
            long avail = Math.Min(e.CompSize, data.LongLength - start);
            if (avail <= 0) return new byte[0];
            if (e.Method == 0)
            {
                var r = new byte[avail];
                Buffer.BlockCopy(data, (int)start, r, 0, (int)avail);
                return r;
            }
            if (e.Method == 8)
            {
                bool ok;
                int hint = e.Size > 0 && e.Size < (1 << 28) ? (int)e.Size : 0;
                return Inflate.Raw(data, (int)start, (int)avail, hint, out ok);
            }
            throw new DocumentException("This document uses a ZIP compression method (" + e.Method + ") that TriView does not support.");
        }
    }
}
