using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Cofiteria
{
    internal static class Gopher
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal static Page Fetch(Stream stream, Uri uri, CancellationToken cancellation, bool imagePreview)
        {
            string path = Address.GopherPath(uri);
            char type = path.Length == 0 ? '1' : path[0];
            var page = new Page(uri, uri.Host) { IsImage = PageImage.IsGopherImage(type) };
            if (imagePreview && !page.IsImage) return page;
            byte[] selector = Address.DecodeOctets(path.Length == 0 ? "" : path.Substring(1));
            int tab = Array.IndexOf(selector, (byte)'\t');
            if (Array.IndexOf(selector, (byte)'\r') >= 0 || Array.IndexOf(selector, (byte)'\n') >= 0 ||
                (tab >= 0 && (type != '7' || Array.IndexOf(selector, (byte)'\t', tab + 1) >= 0)))
                throw new FormatException(Localizer.Get("InvalidGopherSelector"));

            if (type == '7' && tab < 0)
                return Page.AskForInput(uri, Localizer.Get("GopherSearch"), Localizer.Get("SearchTerms"), InputKind.Gopher);

            stream.Write(selector, 0, selector.Length);
            stream.Write(new byte[] { 13, 10 }, 0, 2);
            var wire = new Wire(stream, cancellation);
            if (type == '1' || type == '7' || type == '0')
            {
                page.Cacheable = true;
                int length = 0;
                byte[] line;
                var text = new StringBuilder();
                while ((line = wire.ReadLine(65536, false)) != null)
                {
                    if (line.Length == 1 && line[0] == '.') break;
                    length += line.Length + 1;
                    if (length > Wire.TextLimit) throw new IOException(Localizer.Get("GopherTooLarge"));
                    if (type == '0')
                    {
                        int offset = line.Length > 1 && line[0] == '.' && line[1] == '.' ? 1 : 0;
                        if (text.Length != 0 || length > line.Length + 1) text.Append('\n');
                        text.Append(DecodeText(line, offset, line.Length - offset));
                    }
                    else if (line.Length != 0)
                    {
                        if (line[0] == '3') page.Cacheable = false;
                        page.Lines.Add(MenuLine(line));
                    }
                }
                if (type == '0') page.Lines.Add(new Line(text.ToString(), LineStyle.Preformatted));
                return page;
            }

            page.SetDownload(wire.ReadBody(imagePreview ? PageImage.PreviewLimit : Wire.DownloadLimit),
                DownloadFileName.FromGopher(DecodeText(selector, 0, selector.Length), type));
            return page;
        }

        private static Line MenuLine(byte[] line)
        {
            char type = (char)line[0];
            int selectorStart = Array.IndexOf(line, (byte)'\t', 1) + 1;
            string label = DecodeText(line, 1, selectorStart == 0 ? line.Length - 1 : selectorStart - 2);
            if (type == 'i' || type == '3' || selectorStart == 0 || type == '8' || type == 'T' || type == '+')
                return new Line(label);

            int hostStart = Array.IndexOf(line, (byte)'\t', selectorStart) + 1;
            if (hostStart == 0) return new Line(label);
            int portStart = Array.IndexOf(line, (byte)'\t', hostStart) + 1;
            if (portStart == 0) return new Line(label);
            int portEnd = Array.IndexOf(line, (byte)'\t', portStart);
            if (portEnd < 0) portEnd = line.Length;

            var selector = new byte[hostStart - selectorStart - 1];
            Buffer.BlockCopy(line, selectorStart, selector, 0, selector.Length);
            try
            {
                string external = type == 'h' ? Encoding.UTF8.GetString(selector) : "";
                Uri target;
                if (external.StartsWith("URL:", StringComparison.OrdinalIgnoreCase))
                {
                    target = Address.Parse(external.Substring(4));
                }
                else
                {
                    string host = DecodeText(line, hostStart, portStart - hostStart - 1);
                    string rawPort = Encoding.ASCII.GetString(line, portStart, portEnd - portStart);
                    int port;
                    if (!Int32.TryParse(rawPort, NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
                        port < 1 || port > 65535 ||
                        Uri.CheckHostName(host.Trim('[', ']')) == UriHostNameType.Unknown ||
                        !((type >= '0' && type <= '9') || (type >= 'A' && type <= 'Z') || (type >= 'a' && type <= 'z')))
                        return new Line(label);
                    string authority = Address.HostForUri(host.Trim('[', ']')) +
                        (port == 70 ? "" : ":" + port.ToString(CultureInfo.InvariantCulture));
                    target = Address.Parse("gopher://" + authority + "/" + type + Address.EncodeOctets(selector));
                }
                return new Line(label.Length == 0 ? target.OriginalString : label, LineStyle.Text, target);
            }
            catch (FormatException) { return new Line(label); }
            catch (NotSupportedException) { return new Line(label); }
        }

        private static string DecodeText(byte[] bytes, int start, int length)
        {
            try { return Utf8.GetString(bytes, start, length); }
            catch (DecoderFallbackException) { return Encoding.GetEncoding(1252).GetString(bytes, start, length); }
        }
    }
}
