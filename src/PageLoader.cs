using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using LegacyTls13;

namespace Cofiteria
{
    internal sealed class PageLoader
    {
        private const int ImageRequestLimit = 8;
        private static readonly Encoding Utf8Header = new UTF8Encoding(false, true);
        private readonly CertificatePins pins = new CertificatePins();

        internal Page Fetch(Uri location, bool privateInput, ResponseCache imageCache, CancellationToken cancellation)
        {
            return Fetch(location, privateInput, imageCache, cancellation, null);
        }

        private Page Fetch(Uri location, bool privateInput, ResponseCache imageCache, CancellationToken cancellation,
            Uri imageOrigin)
        {
            if (location == Address.Home) return Page.Home();
            cancellation.ThrowIfCancellationRequested();
            bool cacheableImage = imageCache != null && !privateInput && CanRequestImage(location, location);
            if (cacheableImage)
            {
                Page cached = imageCache.Find(location, preferRequestedAddress: true);
                if (cached != null && (imageOrigin == null || cached.Download.Length > PageImage.PreviewLimit ||
                    cached.ImagePreview.Value != null))
                    return cached;
            }

            Uri current = location;
            bool cacheableRequest = !privateInput;
            for (int redirects = 0; redirects <= 5; redirects++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (current.Scheme == "spartan" && current.Query.Length > 1)
                    cacheableRequest = false;
                Page page = FetchOne(current, privateInput, cancellation, imageOrigin != null);
                if (page.Redirect == null)
                {
                    page.Cacheable &= cacheableRequest;
                    if (cacheableImage && page.ImagePreview != null &&
                        (imageOrigin == null || page.ImagePreview.Value != null))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        imageCache.Store(location, page);
                    }
                    return page;
                }
                if (imageOrigin != null && !CanRequestImage(imageOrigin, page.Redirect)) return page;
                cacheableImage &= CanRequestImage(location, page.Redirect);
                if (page.Redirect.Scheme != current.Scheme ||
                    (UsesTls(current) && !UsesTls(page.Redirect)) ||
                    (privateInput && (Address.Host(page.Redirect) != Address.Host(current) ||
                                      Address.Port(page.Redirect) != Address.Port(current))))
                {
                    var moved = Page.Message(current, Localizer.Get("Redirect"), Localizer.Get("RedirectTarget"));
                    moved.Lines.Add(new Line(page.Redirect.OriginalString, LineStyle.Text, page.Redirect));
                    return moved;
                }
                current = page.Redirect;
            }
            throw new IOException(Localizer.Get("TooManyRedirects"));
        }

        internal static bool IsInlineImageLink(Uri origin, Line line)
        {
            return line.Link != null && !line.InputLink && PageImage.IsImageLink(line.Link) &&
                CanRequestImage(origin, line.Link);
        }

        private static bool CanRequestImage(Uri origin, Uri destination)
        {
            return origin.Scheme == destination.Scheme && destination.UserInfo.Length == 0 &&
                destination.Query.Length == 0 && Address.Port(origin) == Address.Port(destination) &&
                String.Equals(origin.DnsSafeHost.TrimEnd('.'), destination.DnsSafeHost.TrimEnd('.'),
                    StringComparison.OrdinalIgnoreCase);
        }

        internal Dictionary<string, PageImage> FetchImages(Page page, ResponseCache imageCache, CancellationToken cancellation)
        {
            var images = new Dictionary<string, PageImage>();
            if (page.ImagePreview != null)
            {
                PageImage image = page.ImagePreview.Value;
                if (image != null) images.Add(page.Location.OriginalString, image);
                return images;
            }

            if (!page.Cacheable) imageCache = null;
            var attempted = new HashSet<string>();
            foreach (Line line in page.Lines)
            {
                if (cancellation.IsCancellationRequested || attempted.Count == ImageRequestLimit) break;
                if (!IsInlineImageLink(page.Location, line) || !attempted.Add(line.Link.OriginalString)) continue;
                try
                {
                    Page response = Fetch(line.Link, false, imageCache, cancellation, page.Location);
                    if (response.ImagePreview == null || response.Download.Length > PageImage.PreviewLimit) continue;
                    PageImage image = response.ImagePreview.Value;
                    if (image != null) images.Add(line.Link.OriginalString, image);
                }
                // A failed preview leaves its original link usable.
                catch (OperationCanceledException) { break; }
                catch (IOException) { }
                catch (SocketException) { }
                catch (TimeoutException) { }
                catch (FormatException) { }
                catch (NotSupportedException) { }
                catch (ArgumentException) { }
                catch (UnauthorizedAccessException) { }
            }
            return images;
        }

        private Page FetchOne(Uri uri, bool privateInput, CancellationToken cancellation, bool imagePreview)
        {
            string host = Address.Host(uri);
            int port = Address.Port(uri);
            using (Socket socket = Wire.Connect(host, port, cancellation))
            using (cancellation.Register(() => Wire.Interrupt(socket)))
            {
                cancellation.ThrowIfCancellationRequested();
                if (UsesTls(uri))
                {
                    try
                    {
                        using (Tls13Stream tls = Tls13Stream.AuthenticatePeer(socket, host,
                            fingerprint =>
                            {
                                cancellation.ThrowIfCancellationRequested();
                                pins.Verify(host, port, fingerprint);
                            }))
                        {
                            Page page = uri.Scheme == "text"
                                ? FetchText(tls, uri, host, cancellation, imagePreview)
                                : FetchGeminiOrScroll(tls, uri, host, privateInput, cancellation, imagePreview);
                            page.Status = tls.Protocol + (page.Status.Length == 0 ? "" : " · " + page.Status);
                            return page;
                        }
                    }
                    catch (DllNotFoundException error)
                    {
                        throw new IOException(Localizer.Get("MissingOpenSsl"), error);
                    }
                    catch (BadImageFormatException error)
                    {
                        throw new IOException(Localizer.Get("WrongOpenSslArchitecture"), error);
                    }
                    catch (EntryPointNotFoundException error)
                    {
                        throw new IOException(Localizer.Get("WrongOpenSslVersion"), error);
                    }
                }

                using (var stream = new NetworkStream(socket, false))
                {
                    switch (uri.Scheme)
                    {
                        case "gopher": return Gopher.Fetch(stream, uri, cancellation, imagePreview);
                        case "spartan": return FetchSpartan(stream, uri, host, cancellation, imagePreview);
                        case "finger": return FetchFinger(stream, uri, cancellation);
                        case "nex": return FetchNex(stream, uri, cancellation, imagePreview);
                        case "text": return FetchText(stream, uri, host, cancellation, imagePreview);
                        default: throw new NotSupportedException(Localizer.Get("UnsupportedProtocol"));
                    }
                }
            }
        }

        private static bool UsesTls(Uri uri)
        {
            return uri.Scheme == "gemini" || uri.Scheme == "scroll" || (uri.Scheme == "text" && Address.Port(uri) == 1965);
        }

        private static string RequestUrl(Uri uri, string host)
        {
            int port = Address.Port(uri);
            string authority = Address.HostForUri(host) + (port == Address.DefaultSmallWebPort(uri.Scheme)
                ? "" : ":" + port.ToString(CultureInfo.InvariantCulture));
            return uri.Scheme + "://" + authority + Address.Path(uri) +
                uri.GetComponents(UriComponents.Query | UriComponents.KeepDelimiter, UriFormat.UriEscaped);
        }

        private static Page FetchGeminiOrScroll(Stream stream, Uri uri, string host, bool privateInput,
            CancellationToken cancellation, bool imagePreview)
        {
            bool scroll = uri.Scheme == "scroll";
            string protocol = scroll ? "Scroll" : "Gemini";
            string request = RequestUrl(uri, host);
            if (scroll)
            {
                string language = Localizer.Current.Code;
                request += " " + (language == "en" ? "en" : language + ",en");
            }
            else if (Encoding.UTF8.GetByteCount(request) > 1024)
                throw new IOException(Localizer.Get("GeminiAddressTooLong"));
            SendText(stream, request + "\r\n", Encoding.UTF8);

            var wire = new Wire(stream, cancellation);
            string header = ReadHeader(wire, 1027);
            if (header.Length < 2 || header[0] < '1' || header[0] > '6' ||
                header[1] < '0' || header[1] > '9' || (header.Length > 2 && header[2] != ' ') ||
                (scroll && header.Length < 3))
                throw new IOException(scroll ? Localizer.Format("InvalidProtocolHeader", protocol) :
                    Localizer.Get("InvalidGeminiHeader"));
            string meta = header.Length > 2 ? header.Substring(3) : "";
            if (header[0] <= '3' && meta.Length == 0 && !(scroll && header[0] == '1'))
                throw new IOException(scroll ? Localizer.Format("InvalidProtocolHeader", protocol) :
                    Localizer.Get("MissingGeminiMetadata"));

            switch (header[0])
            {
                case '1':
                    return Page.AskForInput(uri, Localizer.Get("InputRequested"), meta,
                        header[1] == '1' ? InputKind.SecretQuery : InputKind.Query);
                case '2':
                    if (!scroll) return Page.Read(uri, meta, wire, privateInput, imagePreview);
                    string author = ReadHeader(wire, 4096);
                    string published = ReadHeader(wire, 4096);
                    string modified = ReadHeader(wire, 4096);
                    Page page = Page.Read(uri, meta, wire, privateInput, imagePreview);
                    foreach (string field in new[] { author, published, modified })
                        if (field.Length > 0) page.Status += " · " + field;
                    return page;
                case '3':
                    return new Page(uri, Localizer.Get("Redirect")) { Redirect = Address.Resolve(uri, meta) };
                case '6':
                    return Page.Message(uri, protocol + " " + header.Substring(0, 2),
                        Localizer.Get("ClientCertificateRequired") + (meta.Length > 0 ? "\n" + meta : ""));
                default:
                    return Page.Message(uri, protocol + " " + header.Substring(0, 2), meta);
            }
        }

        private static Page FetchFinger(Stream stream, Uri uri, CancellationToken cancellation)
        {
            string path = Address.Path(uri).Substring(1);
            string selector = uri.UserInfo.Length == 0 ? path : uri.UserInfo;
            if (uri.UserInfo.Length != 0 && (path.Length != 0 || uri.UserInfo.IndexOf(':') >= 0))
                throw new FormatException(Localizer.Get("InvalidAddress"));
            SendSelector(stream, selector);
            return Page.Read(uri, "text/plain", new Wire(stream, cancellation), false, false);
        }

        private static Page FetchNex(Stream stream, Uri uri, CancellationToken cancellation, bool imagePreview)
        {
            // Uri adds a slash to addresses with an empty path, which Nex can send as an empty selector.
            string original = uri.OriginalString;
            int authority = original.IndexOf("://", StringComparison.Ordinal) + 3;
            int delimiter = original.IndexOfAny(new[] { '/', '?', '#' }, authority);
            string path = delimiter >= 0 && original[delimiter] == '/' ? Address.Path(uri) : "";
            SendSelector(stream, path);
            string type = path.Length == 0 || path.EndsWith("/", StringComparison.Ordinal)
                ? "application/nex" : NexMediaType(Uri.UnescapeDataString(path.Substring(path.LastIndexOf('/') + 1)));
            return Page.Read(uri, type, new Wire(stream, cancellation), false, imagePreview);
        }

        private static string NexMediaType(string name)
        {
            int dot = name.LastIndexOf('.');
            switch (dot < 0 ? "" : name.Substring(dot).ToLowerInvariant())
            {
                case ".gmi":
                case ".gemini": return "text/gemini";
                case ".scroll": return "text/scroll";
                case ".png": return "image/png";
                case ".jpg":
                case ".jpeg": return "image/jpeg";
                case ".gif": return "image/gif";
                case ".bmp": return "image/bmp";
                case ".svg": return "image/svg+xml";
                case ".webp": return "image/webp";
                case ".pdf": return "application/pdf";
                case ".zip": return "application/zip";
                case ".mp3": return "audio/mpeg";
                case ".mp4": return "video/mp4";
                case ".7z":
                case ".bin":
                case ".exe":
                case ".gz":
                case ".rar":
                case ".tar":
                case ".xz": return "application/octet-stream";
                default: return "text/plain";
            }
        }

        private static void SendSelector(Stream stream, string selector)
        {
            byte[] bytes = Address.DecodeOctets(selector);
            foreach (byte value in bytes)
                if (value < 32 || value == 127) throw new FormatException(Localizer.Get("InvalidAddress"));
            stream.Write(bytes, 0, bytes.Length);
            SendText(stream, "\r\n", Encoding.ASCII);
        }

        private static Page FetchText(Stream stream, Uri uri, string host, CancellationToken cancellation, bool imagePreview)
        {
            SendText(stream, RequestUrl(uri, host) + "\r\n", Encoding.UTF8);
            var wire = new Wire(stream, cancellation);
            string header = ReadHeader(wire, 4096, false);
            if (header.Length < 3 || header[2] != ' ')
                throw new IOException(Localizer.Format("InvalidProtocolHeader", "Text"));
            string meta = header.Substring(3);
            switch (header.Substring(0, 2))
            {
                case "20": return Page.Read(uri, meta.TrimEnd(' ', ';'), wire, false, imagePreview);
                case "30": return new Page(uri, Localizer.Get("Redirect")) { Redirect = Address.Resolve(uri, meta) };
                case "40": return Page.Message(uri, "Text 40", meta);
                default: throw new IOException(Localizer.Format("InvalidProtocolHeader", "Text"));
            }
        }

        private static Page FetchSpartan(Stream stream, Uri uri, string host, CancellationToken cancellation, bool imagePreview)
        {
            string query = uri.GetComponents(UriComponents.Query, UriFormat.UriEscaped);
            byte[] data = Address.DecodeOctets(query);
            SendText(stream, Address.HostForUri(host) + " " + Address.Path(uri) + " " +
                data.Length.ToString(CultureInfo.InvariantCulture) + "\r\n", Encoding.ASCII);
            if (data.Length > 0) stream.Write(data, 0, data.Length);

            var wire = new Wire(stream, cancellation);
            string header = ReadHeader(wire, 4096);
            if (!IsAscii(header)) throw new IOException(Localizer.Get("SpartanHeaderAscii"));
            if (header.Length < 2 || header[1] != ' ')
                throw new IOException(Localizer.Get("InvalidSpartanHeader"));
            string meta = header.Substring(2);
            switch (header[0])
            {
                case '2':
                    return Page.Read(uri, meta, wire, false, imagePreview);
                case '3':
                    if (!meta.StartsWith("/", StringComparison.Ordinal) || meta.StartsWith("//", StringComparison.Ordinal))
                        throw new IOException(Localizer.Get("SpartanRedirectPath"));
                    Uri target = Address.Resolve(uri, meta);
                    if (target.Scheme != "spartan" || Address.Host(target) != host ||
                        Address.Port(target) != Address.Port(uri))
                        throw new IOException(Localizer.Get("SpartanRedirectServer"));
                    return new Page(uri, Localizer.Get("Redirect")) { Redirect = target };
                case '4':
                case '5':
                    return Page.Message(uri, "Spartan " + header[0], meta);
                default:
                    throw new IOException(Localizer.Get("InvalidSpartanStatus"));
            }
        }

        private static bool IsAscii(string text)
        {
            foreach (char character in text)
                if (character > 127) return false;
            return true;
        }

        private static string ReadHeader(Wire wire, int limit, bool requireCrLf = true)
        {
            byte[] bytes = wire.ReadLine(limit, requireCrLf);
            if (bytes == null) throw new EndOfStreamException(Localizer.Get("MissingResponseHeader"));
            string header = Utf8Header.GetString(bytes);
            foreach (char character in header)
            {
                if (Char.IsControl(character))
                    throw new IOException(Localizer.Get("HeaderControlCharacter"));
            }
            return header;
        }

        private static void SendText(Stream stream, string text, Encoding encoding)
        {
            byte[] bytes = encoding.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
