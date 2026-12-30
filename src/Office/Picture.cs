using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gdi = System.Drawing;

namespace TriView
{
    /// <summary>A picture stored in an Office file. It is decoded when it is drawn and may be forgotten again afterwards.</summary>
    sealed class Picture
    {
        readonly byte[] raw; readonly object gate = new object(); WeakReference image; bool known, bad;
        double width, height; bool meta;

        public Picture(byte[] bytes) { raw = Unpack(bytes); meta = IsMetafile(raw); }

        /// <summary>Compressed metafiles are plain gzip files.</summary>
        static byte[] Unpack(byte[] b)
        {
            if (b == null || b.Length < 18 || b[0] != 0x1F || b[1] != 0x8B || b[2] != 8) return b ?? new byte[0];
            int p = 10, f = b[3];
            if ((f & 4) != 0) p += 2 + b[p] + 256 * b[p + 1];
            if ((f & 8) != 0) { while (p < b.Length && b[p] != 0) p++; p++; }
            if ((f & 16) != 0) { while (p < b.Length && b[p] != 0) p++; p++; }
            if ((f & 2) != 0) p += 2;
            if (p >= b.Length) return b;
            bool ok; return Inflate.Raw(b, p, b.Length - p, 0, out ok);
        }

        static bool IsMetafile(byte[] b)
        {
            if (b.Length < 44) return false;
            if (b[0] == 1 && b[1] == 0 && b[2] == 0 && b[3] == 0 && b[40] == ' ' && b[41] == 'E' && b[42] == 'M' && b[43] == 'F') return true;
            return b[0] == 0xD7 && b[1] == 0xCD && b[2] == 0xC6 && b[3] == 0x9A || (b[0] == 1 || b[0] == 2) && b[1] == 0 && b[2] == 9 && b[3] == 0 && b[4] == 0 && (b[5] == 1 || b[5] == 3);
        }

        public bool Bad { get { Know(); return bad; } }
        /// <summary>Natural size in DIP.</summary>
        public double Width { get { Know(); return width; } }
        public double Height { get { Know(); return height; } }

        void Know()
        {
            lock (gate)
            {
                if (known) return;
                known = true;
                try
                {
                    if (meta) { MetaSize(); return; }
                    BitmapSource b = Decode(raw);
                    double dx = b.DpiX, dy = b.DpiY; if (!(dx > 10 && dx < 5000)) dx = 96; if (!(dy > 10 && dy < 5000)) dy = 96;
                    width = b.PixelWidth * 96 / dx; height = b.PixelHeight * 96 / dy; image = new WeakReference(b);
                }
                catch (Exception e) { if (e is OutOfMemoryException && raw.Length > 100000000) throw; Fault.Note(e); bad = true; width = height = 96; }
            }
        }

        public ImageSource Get()
        {
            Know(); if (bad) return null;
            lock (gate)
            {
                var b = image == null ? null : image.Target as BitmapSource;
                if (b == null)
                {
                    try { b = meta ? DrawMeta() : Decode(raw); } catch (Exception x) { Fault.Note(x); bad = true; return null; }
                    image = new WeakReference(b);
                }
                return b;
            }
        }

        static BitmapSource Decode(byte[] raw)
        {
            BitmapSource b = null;
            foreach (BitmapCreateOptions o in new[] { BitmapCreateOptions.PreservePixelFormat, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile })
            {
                try { b = BitmapDecoder.Create(new MemoryStream(raw, false), o, BitmapCacheOption.OnLoad).Frames[0]; var probe = new byte[b.Format.BitsPerPixel / 8 * 4 + 16]; b.CopyPixels(new Int32Rect(0, 0, 1, 1), probe, probe.Length, 0); break; }
                catch (NotSupportedException) { b = null; }
                catch (FileFormatException) { b = null; }
                catch (ArgumentException) { b = null; }
                catch (OverflowException) { b = null; }
                catch (COMException) { b = null; }
                catch (IOException) { b = null; }
            }
            if (b == null)
            {
                // Windows refuses some damaged or unusual JPEG files that can still be read.
                if (raw.Length > 3 && raw[0] == 0xFF && raw[1] == 0xD8)
                {
                    JpegDecoder j = JpegDecoder.Decode(raw, -1);
                    int n = j.Width * j.Height, comps = j.Components; var px = new byte[n * 4]; byte[] s = j.Data;
                    for (int i = 0; i < n; i++)
                    {
                        if (comps == 1) px[4 * i] = px[4 * i + 1] = px[4 * i + 2] = s[i];
                        else if (comps == 3) { px[4 * i] = s[3 * i + 2]; px[4 * i + 1] = s[3 * i + 1]; px[4 * i + 2] = s[3 * i]; }
                        else { int k = s[4 * i + 3]; px[4 * i] = (byte)(s[4 * i + 2] * k / 255); px[4 * i + 1] = (byte)(s[4 * i + 1] * k / 255); px[4 * i + 2] = (byte)(s[4 * i] * k / 255); }
                        px[4 * i + 3] = 255;
                    }
                    b = BitmapSource.Create(j.Width, j.Height, 96, 96, PixelFormats.Bgr32, null, px, j.Width * 4);
                }
                else throw new NotSupportedException();
            }
            // A frame stays tied to its decoder and so to this thread; a plain copy of the pixels can go anywhere, for example to the printer.
            if (b is BitmapFrame) b = new CachedBitmap(b, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (b.CanFreeze) b.Freeze();
            // Very large photos are reduced: nobody can see more than that, but it would take a lot of memory.
            const int limit = 5000; int big = Math.Max(b.PixelWidth, b.PixelHeight);
            if (big > limit) { double k = limit / (double)big; var t = new TransformedBitmap(b, new ScaleTransform(k, k)); var c = new CachedBitmap(t, BitmapCreateOptions.None, BitmapCacheOption.OnLoad); c.Freeze(); b = WithDpi(c, b.DpiX * k, b.DpiY * k); }
            return b;
        }

        static BitmapSource WithDpi(BitmapSource b, double dx, double dy)
        {
            var f = b.Format == PixelFormats.Bgra32 || b.Format == PixelFormats.Pbgra32 || b.Format == PixelFormats.Bgr32 ? b : new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            int stride = f.PixelWidth * 4; var px = new byte[stride * f.PixelHeight]; f.CopyPixels(px, stride, 0);
            BitmapSource r = BitmapSource.Create(f.PixelWidth, f.PixelHeight, dx, dy, f.Format, null, px, stride); r.Freeze(); return r;
        }

        // ------------------------------------------------------------------ Windows metafiles

        Gdi.Imaging.Metafile OpenMeta() { return new Gdi.Imaging.Metafile(new MemoryStream(raw, false)); }

        void MetaSize()
        {
            if (raw[0] == 0xD7)
            {
                int l = BitConverter.ToInt16(raw, 6), t = BitConverter.ToInt16(raw, 8), r = BitConverter.ToInt16(raw, 10), b = BitConverter.ToInt16(raw, 12), inch = BitConverter.ToUInt16(raw, 14); if (inch == 0) inch = 1440;
                width = Math.Abs(r - l) * 96.0 / inch; height = Math.Abs(b - t) * 96.0 / inch;
            }
            else if (raw[40] == ' ')
            {
                // The frame of an enhanced metafile is given in hundredths of a millimetre.
                int l = BitConverter.ToInt32(raw, 24), t = BitConverter.ToInt32(raw, 28), r = BitConverter.ToInt32(raw, 32), b = BitConverter.ToInt32(raw, 36); width = Math.Abs(r - l) / 2540.0 * 96; height = Math.Abs(b - t) / 2540.0 * 96;
            }
            else using (var m = OpenMeta()) { width = m.Width * 96.0 / m.HorizontalResolution; height = m.Height * 96.0 / m.VerticalResolution; }
            if (!(width > 0.5 && width < 1e5)) width = 96; if (!(height > 0.5 && height < 1e5)) height = 96;
        }

        BitmapSource DrawMeta()
        {
            double big = Math.Max(width, height), k = Math.Max(1, Math.Min(4, 1600 / big)); if (big * k > 4000) k = 4000 / big;
            int w = Math.Max(1, (int)Math.Ceiling(width * k)), h = Math.Max(1, (int)Math.Ceiling(height * k));
            using (Gdi.Imaging.Metafile m = OpenMeta())
            using (var bmp = new Gdi.Bitmap(w, h, Gdi.Imaging.PixelFormat.Format32bppPArgb))
            {
                using (Gdi.Graphics g = Gdi.Graphics.FromImage(bmp))
                {
                    g.Clear(Gdi.Color.Transparent); g.SmoothingMode = Gdi.Drawing2D.SmoothingMode.AntiAlias; g.InterpolationMode = Gdi.Drawing2D.InterpolationMode.HighQualityBicubic; g.TextRenderingHint = Gdi.Text.TextRenderingHint.AntiAlias; g.PixelOffsetMode = Gdi.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(m, new Gdi.Rectangle(0, 0, w, h));
                }
                return Convert(bmp, 96 * w / width, 96 * h / height);
            }
        }

        public static BitmapSource Convert(Gdi.Bitmap bmp, double dx, double dy)
        {
            Gdi.Imaging.BitmapData d = bmp.LockBits(new Gdi.Rectangle(0, 0, bmp.Width, bmp.Height), Gdi.Imaging.ImageLockMode.ReadOnly, Gdi.Imaging.PixelFormat.Format32bppPArgb);
            try { BitmapSource b = BitmapSource.Create(bmp.Width, bmp.Height, dx, dy, PixelFormats.Pbgra32, null, d.Scan0, d.Stride * bmp.Height, d.Stride); b.Freeze(); return b; }
            finally { bmp.UnlockBits(d); }
        }

        // ------------------------------------------------------------------ colour changes

        /// <summary>The picture with the colour changes named in an a:blip element.</summary>
        public ImageSource Get(El blip, ColorContext ctx)
        {
            ImageSource s = Get(); var b = s as BitmapSource; if (blip == null || b == null) return s;
            bool any = false; foreach (El e in blip.Kids) switch (e.Name) { case "a:biLevel": case "a:grayscl": case "a:lum": case "a:duotone": case "a:clrChange": case "a:clrRepl": any = true; break; }
            if (!any) return s;
            BitmapSource f = b.Format == PixelFormats.Bgra32 ? b : new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0); int w = f.PixelWidth, h = f.PixelHeight; var px = new byte[w * h * 4]; f.CopyPixels(px, w * 4, 0);
            foreach (El e in blip.Kids)
                switch (e.Name)
                {
                    case "a:grayscl": for (int i = 0; i < px.Length; i += 4) px[i] = px[i + 1] = px[i + 2] = (byte)((px[i] * 29 + px[i + 1] * 150 + px[i + 2] * 77) >> 8); break;
                    case "a:biLevel": { int t = (int)(Fraction(e.A("thresh"), 0.5) * 255); for (int i = 0; i < px.Length; i += 4) px[i] = px[i + 1] = px[i + 2] = (byte)(((px[i] * 29 + px[i + 1] * 150 + px[i + 2] * 77) >> 8) >= t ? 255 : 0); break; }
                    case "a:lum": { byte[] map = Levels(Fraction(e.A("bright"), 0), Fraction(e.A("contrast"), 0)); for (int i = 0; i < px.Length; i += 4) { px[i] = map[px[i]]; px[i + 1] = map[px[i + 1]]; px[i + 2] = map[px[i + 2]]; } break; }
                    case "a:clrRepl": { El c = OfficeColor.Child(e); if (c == null) break; Color q = OfficeColor.Resolve(c, ctx); for (int i = 0; i < px.Length; i += 4) { px[i] = q.B; px[i + 1] = q.G; px[i + 2] = q.R; } break; }
                    case "a:duotone":
                        {
                            var cs = new List<Color>(); foreach (El k in e.Kids) if (OfficeColor.IsColor(k)) cs.Add(OfficeColor.Resolve(k, ctx)); if (cs.Count < 2) break; var map = new byte[768];
                            for (int i = 0; i < 256; i++) { double t = OfficeColor.ToLinear(i / 255.0); map[3 * i] = Mix(cs[0].B, cs[1].B, t); map[3 * i + 1] = Mix(cs[0].G, cs[1].G, t); map[3 * i + 2] = Mix(cs[0].R, cs[1].R, t); }
                            for (int i = 0; i < px.Length; i += 4) { int l = 3 * ((px[i] * 29 + px[i + 1] * 150 + px[i + 2] * 77) >> 8); px[i] = map[l]; px[i + 1] = map[l + 1]; px[i + 2] = map[l + 2]; }
                            break;
                        }
                    case "a:clrChange":
                        {
                            Color from = OfficeColor.Of(e.K("a:clrFrom"), ctx, Colors.White), to = OfficeColor.Of(e.K("a:clrTo"), ctx, Color.FromArgb(0, 255, 255, 255));
                            for (int i = 0; i < px.Length; i += 4) if (Math.Abs(px[i] - from.B) < 2 && Math.Abs(px[i + 1] - from.G) < 2 && Math.Abs(px[i + 2] - from.R) < 2) { px[i] = to.B; px[i + 1] = to.G; px[i + 2] = to.R; px[i + 3] = (byte)(px[i + 3] * to.A / 255); }
                            break;
                        }
                }
            BitmapSource r = BitmapSource.Create(w, h, b.DpiX, b.DpiY, PixelFormats.Bgra32, null, px, w * 4); r.Freeze(); return r;
        }

        static byte Mix(byte a, byte b, double t) { return (byte)Math.Round(255 * OfficeColor.FromLinear(OfficeColor.ToLinear(a / 255.0) * (1 - t) + OfficeColor.ToLinear(b / 255.0) * t)); }

        /// <summary>Brightness and contrast from -1 to 1.</summary>
        public static byte[] Levels(double bright, double contrast)
        {
            var map = new byte[256]; double k = contrast >= 0 ? (contrast >= 0.999 ? 128 : 1 / (1 - contrast)) : 1 + contrast;
            for (int i = 0; i < 256; i++) { double v = (i / 255.0 - 0.5) * k + 0.5 + bright; map[i] = (byte)Math.Round(255 * Math.Max(0, Math.Min(1, v))); }
            return map;
        }

        public static double Fraction(string s, double fallback)
        {
            if (s == null) return fallback;
            return s.EndsWith("%", StringComparison.Ordinal) ? Num.Parse(s.TrimEnd('%'), fallback * 100) / 100 : Num.Parse(s, fallback * 100000) / 100000;
        }
    }

    /// <summary>A picture that is loaded only while its page is drawn.</summary>
    sealed class PictureNode : Node
    {
        readonly Picture p; readonly El blip; readonly ColorContext ctx; readonly Rect full;
        /// <param name="full">Where the whole, uncropped picture goes.</param>
        public PictureNode(Picture p, El blip, ColorContext ctx, Rect full) { this.p = p; this.blip = blip; this.ctx = ctx; this.full = full; }
        public override void Draw(DrawingContext dc)
        {
            ImageSource s = p.Get(blip, ctx); if (s != null) dc.DrawImage(s, full); else Missing.Paint(dc, full);
        }
    }

    /// <summary>Stands for something that cannot be shown.</summary>
    static class Missing
    {
        public static void Paint(DrawingContext dc, Rect r)
        {
            if (r.Width < 4 || r.Height < 4) return;
            Brush b = Paints.Solid(Color.FromRgb(170, 170, 170)); Pen p = Paints.Line(b, 1);
            dc.DrawRectangle(Paints.Solid(Color.FromArgb(40, 128, 128, 128)), p, new Rect(r.X + 0.5, r.Y + 0.5, r.Width - 1, r.Height - 1));
            dc.DrawLine(p, r.TopLeft, r.BottomRight); dc.DrawLine(p, r.TopRight, r.BottomLeft);
        }
    }
}
