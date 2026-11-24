using System;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using LegacyTls13;

namespace SmallWebBrowser
{
    internal sealed class PageLoader
    {
        private static readonly Encoding Utf8Header = new UTF8Encoding(false, true);
        private readonly CertificatePins pins = new CertificatePins();

        internal Page Fetch(Uri location, bool privateInput, CancellationToken cancellation)
        {
            if (location == Address.Home) return Page.Home();
            Uri current = location;
            bool cacheableRequest = !privateInput;
            for (int redirects = 0; redirects <= 5; redirects++)
            {
                cancellation.ThrowIfCancellationRequested();
                if (current.Scheme == "spartan" && current.Query.Length > 1)
                    cacheableRequest = false;
                Page page = FetchOne(current, privateInput, cancellation);
                if (page.Redirect == null)
                {
                    page.Cacheable &= cacheableRequest;
                    return page;
                }
                if (page.Redirect.Scheme != current.Scheme ||
                    (privateInput && (Address.Host(page.Redirect) != Address.Host(current) ||
                                      Address.Port(page.Redirect) != Address.Port(current))))
                {
                    var moved = Page.Message(current, "Redirect", "The server redirected to:");
                    moved.Lines.Add(new Line(page.Redirect.OriginalString, LineStyle.Text, page.Redirect));
                    return moved;
                }
                current = page.Redirect;
            }
            throw new IOException("The server sent too many redirects.");
        }

        private Page FetchOne(Uri uri, bool privateInput, CancellationToken cancellation)
        {
            string host = Address.Host(uri);
            int port = Address.Port(uri);
            using (Socket socket = Wire.Connect(host, port, cancellation))
            using (cancellation.Register(() => Wire.Interrupt(socket)))
            {
                cancellation.ThrowIfCancellationRequested();
                if (uri.Scheme == "gemini")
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
                            Page page = FetchGemini(tls, uri, host, privateInput, cancellation);
                            page.Status = tls.Protocol + (page.Status.Length == 0 ? "" : " · " + page.Status);
                            return page;
                        }
                    }
                    catch (DllNotFoundException error)
                    {
                        throw new IOException("Gemini requires the x86 libssl-3.dll and libcrypto-3.dll next to SmallWebBrowser.exe.", error);
                    }
                    catch (BadImageFormatException error)
                    {
                        throw new IOException("The installed OpenSSL DLLs must be built for x86.", error);
                    }
                    catch (EntryPointNotFoundException error)
                    {
                        throw new IOException("The installed DLLs do not provide the required OpenSSL 3.x APIs.", error);
                    }
                }

                using (var stream = new NetworkStream(socket, false))
                {
                    return uri.Scheme == "gopher"
                        ? Gopher.Fetch(stream, uri, cancellation)
                        : FetchSpartan(stream, uri, host, cancellation);
                }
            }
        }

        private static Page FetchGemini(Stream stream, Uri uri, string host, bool privateInput,
            CancellationToken cancellation)
        {
            int port = Address.Port(uri);
            string authority = Address.HostForUri(host) + (port == 1965 ? "" : ":" + port.ToString(CultureInfo.InvariantCulture));
            string request = "gemini://" + authority + Address.Path(uri) +
                uri.GetComponents(UriComponents.Query | UriComponents.KeepDelimiter, UriFormat.UriEscaped);
            if (Encoding.UTF8.GetByteCount(request) > 1024)
                throw new IOException("A Gemini address may contain at most 1024 bytes.");
            SendText(stream, request + "\r\n", Encoding.UTF8);

            var wire = new Wire(stream, cancellation);
            string header = ReadHeader(wire, 1027);
            if (header.Length < 2 || header[0] < '1' || header[0] > '6' ||
                header[1] < '0' || header[1] > '9' || (header.Length > 2 && header[2] != ' '))
                throw new IOException("Invalid Gemini response header.");
            string meta = header.Length > 2 ? header.Substring(3) : "";
            if (header[0] <= '3' && meta.Length == 0)
                throw new IOException("The Gemini response is missing its metadata.");

            switch (header[0])
            {
                case '1':
                    return Page.AskForInput(uri, "Input requested", meta,
                        header[1] == '1' ? InputKind.GeminiSecret : InputKind.Gemini);
                case '2':
                    return Page.Read(uri, meta, wire, privateInput);
                case '3':
                    return new Page(uri, "Redirect") { Redirect = Address.Resolve(uri, meta) };
                case '6':
                    return Page.Message(uri, "Gemini " + header.Substring(0, 2),
                        "This capsule requires a client certificate." + (meta.Length > 0 ? "\n" + meta : ""));
                default:
                    return Page.Message(uri, "Gemini " + header.Substring(0, 2), meta);
            }
        }

        private static Page FetchSpartan(Stream stream, Uri uri, string host, CancellationToken cancellation)
        {
            string query = uri.GetComponents(UriComponents.Query, UriFormat.UriEscaped);
            byte[] data = Address.DecodeOctets(query);
            SendText(stream, Address.HostForUri(host) + " " + Address.Path(uri) + " " +
                data.Length.ToString(CultureInfo.InvariantCulture) + "\r\n", Encoding.ASCII);
            if (data.Length > 0) stream.Write(data, 0, data.Length);

            var wire = new Wire(stream, cancellation);
            string header = ReadHeader(wire, 4096);
            if (!IsAscii(header)) throw new IOException("The Spartan response header must be ASCII.");
            if (header.Length < 2 || header[1] != ' ')
                throw new IOException("Invalid Spartan response header.");
            string meta = header.Substring(2);
            switch (header[0])
            {
                case '2':
                    return Page.Read(uri, meta, wire, false);
                case '3':
                    if (!meta.StartsWith("/", StringComparison.Ordinal) || meta.StartsWith("//", StringComparison.Ordinal))
                        throw new IOException("A Spartan redirect must be an absolute path.");
                    Uri target = Address.Resolve(uri, meta);
                    if (target.Scheme != "spartan" || Address.Host(target) != host ||
                        Address.Port(target) != Address.Port(uri))
                        throw new IOException("A Spartan redirect must stay on the same server.");
                    return new Page(uri, "Redirect") { Redirect = target };
                case '4':
                case '5':
                    return Page.Message(uri, "Spartan " + header[0], meta);
                default:
                    throw new IOException("Invalid Spartan status code.");
            }
        }

        private static bool IsAscii(string text)
        {
            foreach (char character in text)
                if (character > 127) return false;
            return true;
        }

        private static string ReadHeader(Wire wire, int limit)
        {
            string header = Utf8Header.GetString(wire.ReadLine(limit, true));
            foreach (char character in header)
            {
                if (Char.IsControl(character))
                    throw new IOException("The server sent a control character in its header.");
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
