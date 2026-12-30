using System;
using System.Collections.Generic;

namespace TriView.Pdf
{
    /// <summary>Image XObject or inline image, decoded to raw samples.</summary>
    sealed class PdfImage
    {
        public int W, H; public bool Stencil; public bool Interpolate, FewColors;
        int bpc, n; ColorSpace cs; double[] decode; byte[] data; int stride;
        int[] colorKey; byte[] jpxAlpha;
        PdfImage mask; bool maskIsSoft; double[] matte;
        /// <summary>Approximate memory held by the decoded samples.</summary>
        public long Bytes { get { return (data == null ? 0 : data.Length) + (mask == null ? 0 : mask.Bytes); } }

        public static PdfImage Load(PdfStream s, PdfDict res) { return Load(s, res, 0); }

        static PdfImage Load(PdfStream s, PdfDict res, int depth)
        {
            PdfDict d = s.Dict;
            var im = new PdfImage();
            im.W = Int(d, "Width", "W", 0); im.H = Int(d, "Height", "H", 0);
            object st = d.Either("ImageMask", "IM");
            im.Stencil = st is bool && (bool)st;
            object ip = d.Either("Interpolate", "I"); im.Interpolate = ip is bool && (bool)ip;
            im.bpc = im.Stencil ? 1 : Int(d, "BitsPerComponent", "BPC", 8);
            object cso = d.Either("ColorSpace", "CS");
            ColorSpace cs = im.Stencil || cso == null ? null : ColorSpace.Load(cso, res);
            var da = d.Either("Decode", "D") as PdfArray;

            string filter; PdfDict parms;
            byte[] raw = s.Decode(out filter, out parms);
            switch (filter)
            {
                case "DCT":
                    {
                        JpegDecoder j = JpegDecoder.Decode(raw, parms == null ? -1 : parms.Int("ColorTransform", -1));
                        im.W = j.Width; im.H = j.Height; im.bpc = 8; im.n = j.Components; raw = j.Data;
                        if (cs == null || cs.N != im.n || cs is PatternCs) cs = im.n == 1 ? ColorSpace.Gray : im.n == 4 ? ColorSpace.Cmyk : ColorSpace.DeviceRgb;
                        break;
                    }
                case "JPX":
                    {
                        JpxDecoder j = JpxDecoder.Decode(raw);
                        im.W = j.Width; im.H = j.Height; im.bpc = 8; im.n = j.Components; raw = j.Data;
                        int colors = j.Alpha >= 0 && im.n > 1 ? im.n - 1 : im.n;
                        if (cs == null || cs is PatternCs || cs.N > im.n) cs = j.ColorSpace == 12 && colors >= 4 ? ColorSpace.Cmyk : colors >= 3 ? ColorSpace.DeviceRgb : ColorSpace.Gray;
                        if (d.Int("SMaskInData", 0) != 0 && j.Alpha >= 0 && im.n > 1)
                        {
                            im.jpxAlpha = new byte[im.W * im.H];
                            for (int i = 0; i < im.jpxAlpha.Length; i++) im.jpxAlpha[i] = raw[i * im.n + j.Alpha];
                        }
                        if (cs.DefaultDecode(8)[1] == 255 && da == null) { }                    // palette index samples are used as they are
                        break;
                    }
                case "CCITT":
                    {
                        PdfDict p = parms ?? new PdfDict(null);
                        int cols = p.Int("Columns", 1728), rows = p.Int("Rows", 0);
                        raw = CcittDecoder.Decode(raw, p.Int("K", 0), cols, rows > 0 ? rows : im.H, p.Bool("EncodedByteAlign", false), p.Bool("BlackIs1", false), p.Bool("EndOfBlock", true));
                        im.bpc = 1; im.n = 1; im.stride = (cols + 7) / 8;
                        break;
                    }
                case "JBIG2":
                    {
                        PdfStream g = parms == null ? null : parms.Stream("JBIG2Globals");
                        raw = Jbig2Decoder.Decode(raw, g == null ? null : g.Decode(), im.W, im.H);
                        for (int i = 0; i < raw.Length; i++) raw[i] = (byte)~raw[i];
                        im.bpc = 1; im.n = 1;
                        break;
                    }
            }
            if (im.W < 1 || im.H < 1 || (long)im.W * im.H > 1500000000L) return null;
            if (im.Stencil) { cs = ColorSpace.Gray; im.n = 1; }
            if (cs == null) cs = ColorSpace.Gray;
            if (im.n == 0) im.n = Math.Max(1, cs.N);
            if (im.bpc != 1 && im.bpc != 2 && im.bpc != 4 && im.bpc != 8 && im.bpc != 16) im.bpc = 8;
            im.cs = cs; im.data = raw;
            if (im.stride == 0) im.stride = (int)(((long)im.W * im.n * im.bpc + 7) / 8);
            im.FewColors = im.bpc < 8 || cs.DefaultDecode(8)[1] == 255;
            double[] def = cs.DefaultDecode(im.bpc);
            im.decode = da != null && da.Count >= 2 * cs.N ? da.Numbers() : def;

            if (im.Stencil || depth > 0) return im;
            object m = d["SMask"], e = d["Mask"];
            if (m is PdfStream)
            {
                im.mask = LoadMask((PdfStream)m, res); im.maskIsSoft = true;
                PdfArray mt = ((PdfStream)m).Dict.Arr("Matte");
                if (mt != null && mt.Count == cs.N && im.mask != null) im.matte = mt.Numbers();
            }
            else if (e is PdfStream) im.mask = LoadMask((PdfStream)e, res);
            else if (e is PdfArray && ((PdfArray)e).Count >= 2 * cs.N)
            {
                var a = (PdfArray)e; im.colorKey = new int[2 * cs.N];
                for (int i = 0; i < im.colorKey.Length; i++) im.colorKey[i] = (int)a.Num(i, 0);
            }
            return im;
        }

        static PdfImage LoadMask(PdfStream s, PdfDict res)
        {
            try { return Load(s, res, 1); }
            catch (FormatException) { return null; }
            catch (IndexOutOfRangeException) { return null; }
        }

        static int Int(PdfDict d, string a, string b, int def) { return d.Has(a) ? d.Int(a, def) : d.Int(b, def); }

        // ------------------------------------------------------------------ rows

        int Sample(int y, int i)
        {
            long bit = (long)i * bpc; int p = y * stride + (int)(bit >> 3);
            if (p >= data.Length) return 0;
            if (bpc == 8) return data[p];
            if (bpc == 16) return (data[p] << 8) | (p + 1 < data.Length ? data[p + 1] : 0);
            return (data[p] >> (8 - bpc - (int)(bit & 7))) & ((1 << bpc) - 1);
        }

        uint[] lut; int mode;                  // 1 lookup table, 2 plain RGB, 3 plain CMYK, 4 anything else

        void Prepare()
        {
            if (mode != 0) return;
            bool plain = true; double[] def = cs.DefaultDecode(bpc);
            for (int i = 0; i < def.Length; i++) if (Math.Abs(def[i] - decode[i]) > 1e-6) plain = false;
            if (n == 1 && cs.N == 1 && bpc <= 8)
            {
                int k = 1 << bpc; lut = new uint[k]; var c = new double[1];
                for (int i = 0; i < k; i++) { c[0] = decode[0] + i * (decode[1] - decode[0]) / (k - 1); lut[i] = 0xFF000000 | cs.Rgb(c); }
                mode = 1;
            }
            else if (bpc == 8 && cs == ColorSpace.DeviceRgb && plain) mode = 2;
            else if (bpc == 8 && cs == ColorSpace.Cmyk) { bool inv = decode[0] == 1 && decode[1] == 0; invert = inv; mode = plain || inv ? 3 : 4; }
            else mode = 4;
        }

        bool invert;

        void ReadColors(int y, uint[] dst)
        {
            Prepare();
            int p = y * stride;
            if (mode == 1)
            {
                if (bpc == 8) { for (int x = 0; x < W; x++, p++) dst[x] = p < data.Length ? lut[data[p]] : 0xFFFFFFFF; }
                else if (bpc == 1)
                {
                    uint a = lut[0], b = lut[1];
                    for (int x = 0; x < W; x += 8, p++)
                    {
                        int v = p < data.Length ? data[p] : 0;
                        for (int k = 0; k < 8 && x + k < W; k++) dst[x + k] = (v & (0x80 >> k)) != 0 ? b : a;
                    }
                }
                else for (int x = 0; x < W; x++) dst[x] = lut[Sample(y, x)];
            }
            else if (mode == 2)
            {
                for (int x = 0; x < W; x++, p += n) dst[x] = p + 2 < data.Length ? 0xFF000000 | ((uint)data[p] << 16) | ((uint)data[p + 1] << 8) | data[p + 2] : 0xFFFFFFFF;
            }
            else if (mode == 3)
            {
                uint last = 0, rgb = 0; bool have = false; int x255 = invert ? 255 : 0;
                for (int x = 0; x < W; x++, p += n)
                {
                    if (p + 3 >= data.Length) { dst[x] = 0xFFFFFFFF; continue; }
                    uint key = ((uint)data[p] << 24) | ((uint)data[p + 1] << 16) | ((uint)data[p + 2] << 8) | data[p + 3];
                    if (!have || key != last) { rgb = 0xFF000000 | ColorSpace.ToRgb(data[p] ^ x255, data[p + 1] ^ x255, data[p + 2] ^ x255, data[p + 3] ^ x255); last = key; have = true; }
                    dst[x] = rgb;
                }
            }
            else
            {
                int k = cs.N; double max = (1 << bpc) - 1; var c = new double[k]; var raw = new int[k];
                var cacheKey = new ulong[1024]; var cacheVal = new uint[1024];
                for (int i = 0; i < cacheKey.Length; i++) cacheKey[i] = ulong.MaxValue;
                for (int x = 0; x < W; x++)
                {
                    ulong key = 0;
                    for (int j = 0; j < k; j++) { raw[j] = Sample(y, x * n + j); key = key * 65599 + (ulong)raw[j]; }
                    bool exact = k * bpc <= 32;
                    if (exact) { key = 0; for (int j = 0; j < k; j++) key = (key << bpc) | (uint)raw[j]; }
                    int h = (int)((key * 0x9E3779B97F4A7C15UL) >> 54);
                    if (exact && cacheKey[h] == key) { dst[x] = cacheVal[h]; continue; }
                    for (int j = 0; j < k; j++) c[j] = decode[2 * j] + raw[j] * (decode[2 * j + 1] - decode[2 * j]) / max;
                    uint v = 0xFF000000 | cs.Rgb(c);
                    dst[x] = v;
                    if (exact) { cacheKey[h] = key; cacheVal[h] = v; }
                }
            }
            if (colorKey != null)
                for (int x = 0; x < W; x++)
                {
                    bool hit = true;
                    for (int j = 0; j < cs.N && hit; j++) { int v = Sample(y, x * n + j); hit = v >= colorKey[2 * j] && v <= colorKey[2 * j + 1]; }
                    if (hit) dst[x] = 0;
                }
            if (jpxAlpha != null)
                for (int x = 0; x < W; x++) dst[x] = Premultiply(dst[x], jpxAlpha[y * W + x]);
        }

        static uint Premultiply(uint c, int a)
        {
            if (a == 255) return c;
            return ((uint)Surface.Mul((int)(c >> 24), a) << 24) | ((uint)Surface.Mul((int)(c >> 16) & 255, a) << 16) | ((uint)Surface.Mul((int)(c >> 8) & 255, a) << 8) | (uint)Surface.Mul((int)c & 255, a);
        }

        sealed class Rows : IRowSource
        {
            readonly PdfImage im; readonly uint stencil; readonly bool isStencil;
            public Rows(PdfImage i) { im = i; }
            public Rows(PdfImage i, uint color) { im = i; stencil = color | 0xFF000000; isStencil = true; }
            public int Width { get { return im.W; } }
            public int Height { get { return im.H; } }
            public void ReadRow(int y, uint[] dst)
            {
                if (!isStencil) { im.ReadColors(y, dst); return; }
                // Sample value 0 marks the page unless Decode is [1 0].
                bool one = im.decode[0] > im.decode[1]; int p = y * im.stride;
                for (int x = 0; x < im.W; x += 8, p++)
                {
                    int v = p < im.data.Length ? im.data[p] : one ? 0 : 255;
                    if (!one) v = ~v;
                    for (int k = 0; k < 8 && x + k < im.W; k++) dst[x + k] = (v & (0x80 >> k)) != 0 ? stencil : 0;
                }
            }
        }

        // ------------------------------------------------------------------ output

        /// <summary>The image as premultiplied ARGB, shrunk to roughly the size it has on screen.</summary>
        /// <param name="tw">Width on screen in pixels.</param>
        /// <param name="stencilColor">Colour for image masks.</param>
        public Bitmap32 ToBitmap(int tw, int th, uint stencilColor)
        {
            if (Stencil) return Bitmap32.Reduce(new Rows(this, stencilColor), tw, th);
            Bitmap32 b = Bitmap32.Reduce(new Rows(this), tw, th);
            if (mask == null) return b;
            Bitmap32 m = mask.Stencil ? Bitmap32.Reduce(new Rows(mask, 0xFFFFFF), tw, th) : Bitmap32.Reduce(new Rows(mask), tw, th);
            int w = Math.Max(b.W, m.W), h = Math.Max(b.H, m.H);
            if (b.W != w || b.H != h) b = Enlarge(b, w, h, !FewColors);
            if (m.W != w || m.H != h) m = Enlarge(m, w, h, maskIsSoft);
            uint mr = 0, mg = 0, mb = 0;
            if (matte != null) { uint c = cs.Rgb(matte); mr = (c >> 16) & 255; mg = (c >> 8) & 255; mb = c & 255; }
            var o = b.P;
            for (int i = 0; i < o.Length; i++)
            {
                // An explicit mask paints where its sample is 0, which Rows already turned into full opacity.
                uint mp = m.P[i]; int a = (int)(mask.Stencil ? mp >> 24 : mp & 255);
                uint c = o[i];
                if (a == 255) continue;
                if (a == 0) { o[i] = 0; continue; }
                if (matte != null)
                    c = 0xFF000000 | (Unmatte((c >> 16) & 255, mr, a) << 16) | (Unmatte((c >> 8) & 255, mg, a) << 8) | Unmatte(c & 255, mb, a);
                o[i] = Premultiply(c, a);
            }
            return b;
        }

        static uint Unmatte(uint c, uint m, int a)
        {
            int v = (int)m + ((int)c - (int)m) * 255 / a;
            return v < 0 ? 0u : v > 255 ? 255u : (uint)v;
        }

        static Bitmap32 Enlarge(Bitmap32 s, int w, int h, bool smooth)
        {
            var r = new Bitmap32(w, h); var row = new uint[w];
            var p = new BitmapPaint(s, Mat.Scale((double)w / s.W, (double)h / s.H), smooth);
            for (int y = 0; y < h; y++) { p.Row(y, 0, w, row); Array.Copy(row, 0, r.P, y * w, w); }
            return r;
        }
    }
}
