using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Cofiteria
{
    internal sealed class PageImage
    {
        internal const int PreviewLimit = 4 * 1024 * 1024;
        private readonly int width;
        private readonly int height;
        private readonly string bitmapHex;

        private PageImage(int width, int height, string bitmapHex)
        {
            this.width = width;
            this.height = height;
            this.bitmapHex = bitmapHex;
        }

        internal static bool IsGopherImage(char type)
        {
            return type == 'g' || type == 'I';
        }

        internal static bool IsImageLink(Uri link)
        {
            if (link.Scheme == "gopher")
            {
                string selector = Address.GopherPath(link);
                return selector.Length > 0 && IsGopherImage(selector[0]);
            }
            if (link.Scheme != "gemini" && link.Scheme != "spartan") return false;
            string path = Uri.UnescapeDataString(link.AbsolutePath);
            return path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase);
        }

        internal static PageImage Decode(byte[] data)
        {
            try
            {
                using (var stream = new MemoryStream(data, false))
                using (Image source = Image.FromStream(stream))
                {
                    if ((long)source.Width * source.Height > 16000000) return null;
                    double scale = Math.Min(1, Math.Min(480.0 / source.Width, 360.0 / source.Height));
                    int width = Math.Max(1, (int)Math.Round(source.Width * scale));
                    int height = Math.Max(1, (int)Math.Round(source.Height * scale));
                    using (var preview = new Bitmap(width, height, PixelFormat.Format32bppRgb))
                    using (var output = new MemoryStream())
                    {
                        using (Graphics graphics = Graphics.FromImage(preview))
                        {
                            graphics.Clear(Color.White);
                            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            graphics.DrawImage(source, new Rectangle(0, 0, width, height));
                        }
                        preview.Save(output, ImageFormat.Bmp);
                        byte[] bitmap = output.ToArray();
                        // Rich Edit expects a DIB without the BMP file header.
                        // Leave one padding pixel for Wine Rich Edit's 4-byte offset.
                        return new PageImage(width, height,
                            BitConverter.ToString(bitmap, 14).Replace("-", "") + "00000000");
                    }
                }
            }
            catch (ArgumentException) { return null; }
            catch (ExternalException) { return null; }
            // GDI+ can report an invalid image as an out-of-memory error.
            catch (OutOfMemoryException) { return null; }
        }

        internal void AppendRtf(StringBuilder rtf, int availableWidth)
        {
            double scale = Math.Min(1, availableWidth / (double)width);
            rtf.Append(@"{\pict\dibitmap0\wbmbitspixel32\wbmplanes1\wbmwidthbytes")
                .Append((width * 4).ToString(CultureInfo.InvariantCulture))
                .Append(@"\picw").Append(width.ToString(CultureInfo.InvariantCulture))
                .Append(@"\pich").Append(height.ToString(CultureInfo.InvariantCulture))
                .Append(@"\picwgoal").Append(Math.Max(1, (int)(width * scale * 15)).ToString(CultureInfo.InvariantCulture))
                .Append(@"\pichgoal").Append(Math.Max(1, (int)(height * scale * 15)).ToString(CultureInfo.InvariantCulture))
                .Append(' ').Append(bitmapHex).Append('}');
        }
    }
}
