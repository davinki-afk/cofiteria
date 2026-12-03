using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;

namespace Cofiteria
{
    internal static class Address
    {
        internal static readonly Uri Home = new Uri("about:smallweb");

        internal static Uri Parse(string text)
        {
            text = text.Trim();
            if (text.Equals(Home.AbsoluteUri, StringComparison.OrdinalIgnoreCase)) return Home;

            string invalidAddress = Localizer.Get("InvalidAddress");
            if (text.IndexOfAny(new[] { '\r', '\n', '\t', '\0', '\\' }) >= 0)
                throw new FormatException(invalidAddress);
            text = EncodeDnsName(text);
            Uri uri;
            if (!Uri.TryCreate(text, UriKind.Absolute, out uri) || String.IsNullOrEmpty(uri.Host) ||
                !text.StartsWith(uri.Scheme + "://", StringComparison.OrdinalIgnoreCase) ||
                uri.HostNameType == UriHostNameType.Basic ||
                (uri.UserInfo.Length != 0 && uri.Scheme != "spartan" && uri.Scheme != "finger"))
                throw new FormatException(invalidAddress);
            if (!IsSmallWeb(uri) && !IsWeb(uri))
                throw new NotSupportedException(Localizer.Get("UnsupportedProtocol"));
            if (uri.Port == 0)
                throw new FormatException(Localizer.Get("InvalidPort"));
            return uri;
        }

        private static string EncodeDnsName(string text)
        {
            int delimiter = text.IndexOf("://", StringComparison.Ordinal);
            if (delimiter < 0) return text;
            int start = delimiter + 3;
            int end = text.IndexOfAny(new[] { '/', '?', '#' }, start);
            if (end < 0) end = text.Length;

            string authority = text.Substring(start, end - start);
            int hostOffset = authority.LastIndexOf('@') + 1;
            string hostAndPort = authority.Substring(hostOffset);
            if (hostAndPort.Length == 0 || hostAndPort[0] == '[') return text;
            int port = hostAndPort.IndexOf(':');
            string host = port < 0 ? hostAndPort : hostAndPort.Substring(0, port);
            foreach (char character in host)
            {
                if (character <= 127) continue;
                string ascii;
                try { ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(host); }
                catch (ArgumentException error) { throw new FormatException(Localizer.Get("InvalidInternationalHost"), error); }
                return text.Substring(0, start + hostOffset) + ascii + text.Substring(start + hostOffset + host.Length);
            }
            return text;
        }

        internal static bool IsSmallWeb(Uri uri)
        {
            return DefaultSmallWebPort(uri.Scheme) != -1;
        }

        internal static bool IsWeb(Uri uri)
        {
            return uri.Scheme == "http" || uri.Scheme == "https";
        }

        internal static Uri Resolve(Uri origin, string target)
        {
            if (target.Length == 0) throw new FormatException(Localizer.Get("EmptyLink"));
            if (target.StartsWith("//", StringComparison.Ordinal))
                return Parse(origin.Scheme + ":" + target);
            int colon = target.IndexOf(':');
            if (colon > 0 && Uri.CheckSchemeName(target.Substring(0, colon)))
                return Parse(target);
            return Parse(new Uri(origin, target).OriginalString);
        }

        internal static string Host(Uri uri)
        {
            string host = uri.DnsSafeHost.TrimEnd('.');
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip)) return ip.ToString();
            return new IdnMapping().GetAscii(host).ToLowerInvariant();
        }

        internal static string HostForUri(string host)
        {
            return host.IndexOf(':') >= 0 ? "[" + host + "]" : host;
        }

        internal static int Port(Uri uri)
        {
            return uri.Port >= 0 ? uri.Port : DefaultSmallWebPort(uri.Scheme);
        }

        internal static int DefaultSmallWebPort(string scheme)
        {
            switch (scheme)
            {
                case "gemini": return 1965;
                case "gopher": return 70;
                case "spartan": return 300;
                case "finger": return 79;
                case "text": return 1961;
                case "nex": return 1900;
                case "scroll": return 5699;
                default: return -1;
            }
        }

        internal static string Path(Uri uri)
        {
            string path = uri.GetComponents(UriComponents.Path | UriComponents.KeepDelimiter, UriFormat.UriEscaped);
            return path.Length == 0 ? "/" : path;
        }

        internal static string GopherPath(Uri uri)
        {
            // Gopher selectors are opaque octets. Keep percent escapes and literal dot segments.
            string raw = uri.OriginalString;
            int authority = raw.IndexOf("://", StringComparison.Ordinal) + 3;
            int path = raw.IndexOfAny(new[] { '/', '#' }, authority);
            if (path < 0 || raw[path] == '#') return "";
            int fragment = raw.IndexOf('#', path);
            return fragment < 0 ? raw.Substring(path + 1) : raw.Substring(path + 1, fragment - path - 1);
        }

        internal static byte[] DecodeOctets(string escaped)
        {
            using (var output = new MemoryStream())
            {
                int start = 0;
                for (int i = 0; i < escaped.Length; i++)
                {
                    if (escaped[i] != '%') continue;
                    byte value;
                    if (i + 2 >= escaped.Length || !Byte.TryParse(escaped.Substring(i + 1, 2),
                        NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value))
                        throw new FormatException(Localizer.Get("InvalidEscape"));
                    byte[] literal = Encoding.UTF8.GetBytes(escaped.Substring(start, i - start));
                    output.Write(literal, 0, literal.Length);
                    output.WriteByte(value);
                    i += 2;
                    start = i + 1;
                }
                byte[] tail = Encoding.UTF8.GetBytes(escaped.Substring(start));
                output.Write(tail, 0, tail.Length);
                return output.ToArray();
            }
        }

        internal static string EncodeOctets(byte[] field)
        {
            var escaped = new StringBuilder(field.Length);
            foreach (byte value in field)
            {
                if ((value >= 'a' && value <= 'z') || (value >= 'A' && value <= 'Z') ||
                    (value >= '0' && value <= '9') || value == '-' || value == '_' || value == '~' || value == '/')
                    escaped.Append((char)value);
                else
                    escaped.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
            }
            return escaped.ToString();
        }
    }
}
