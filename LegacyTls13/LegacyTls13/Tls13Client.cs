using System;
using System.IO;
using System.Text;

namespace LegacyTls13
{
    public sealed class Tls13Client
    {
        public string CaBundlePath { get; private set; }
        public int TimeoutMilliseconds { get; set; }
        public Tls13Client(string caBundlePath)
        {
            if (String.IsNullOrEmpty(caBundlePath)) throw new ArgumentException("CA bundle path required", "caBundlePath");
            CaBundlePath = caBundlePath;
            TimeoutMilliseconds = 15000;
        }
        public Tls13Stream Connect(string hostname, int port)
        {
            return new Tls13Stream(hostname, port, CaBundlePath, TimeoutMilliseconds);
        }
        // Minimal HTTP/1.1 implementation: supports Content-Length, chunked, and EOF bodies.
        // No redirects, proxies, compression, cookies, or HTTP/2.
        public string Get(string url) { return Request("GET", url, null, null); }
        public string Post(string url, string body, string contentType)
        {
            return Request("POST", url, body ?? "", contentType ?? "text/plain; charset=utf-8");
        }
        private string Request(string method, string url, string body, string contentType)
        {
            Uri uri = new Uri(url, UriKind.Absolute);
            if (uri.Scheme != Uri.UriSchemeHttps || !String.IsNullOrEmpty(uri.UserInfo)) throw new ArgumentException("HTTPS URL required");
            string host = uri.DnsSafeHost;
            if (host.IndexOf(':') >= 0) throw new NotSupportedException("IPv6 is not supported in this sample.");
            string target = uri.PathAndQuery;
            if (String.IsNullOrEmpty(target)) target = "/";
            byte[] payload = body == null ? new byte[0] : Encoding.UTF8.GetBytes(body);
            using (Tls13Stream stream = Connect(host, uri.Port))
            {
                var request = new StringBuilder();
                request.Append(method).Append(' ').Append(target).Append(" HTTP/1.1\r\nHost: ").Append(host);
                if (!uri.IsDefaultPort) request.Append(':').Append(uri.Port);
                request.Append("\r\nConnection: close\r\nAccept-Encoding: identity\r\nUser-Agent: LegacyTls13/1.0\r\n");
                if (body != null) request.Append("Content-Type: ").Append(contentType).Append("\r\nContent-Length: ").Append(payload.Length).Append("\r\n");
                request.Append("\r\n");
                byte[] header = Encoding.ASCII.GetBytes(request.ToString());
                stream.Write(header, 0, header.Length);
                if (payload.Length != 0) stream.Write(payload, 0, payload.Length);
                string status = ReadLine(stream);
                if (!status.StartsWith("HTTP/1.")) throw new IOException("Invalid HTTP response: " + status);
                long length = -1;
                bool chunked = false;
                string line;
                while ((line = ReadLine(stream)).Length != 0)
                {
                    int colon = line.IndexOf(':');
                    if (colon < 1) throw new IOException("Malformed HTTP header");
                    string key = line.Substring(0, colon).Trim();
                    string value = line.Substring(colon + 1).Trim();
                    if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) length = Int64.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
                    if (key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) && value.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0) chunked = true;
                }
                using (var output = new MemoryStream())
                {
                    if (chunked)
                    {
                        while (true)
                        {
                            string sizeLine = ReadLine(stream);
                            int semicolon = sizeLine.IndexOf(';');
                            if (semicolon >= 0) sizeLine = sizeLine.Substring(0, semicolon);
                            long size = Int64.Parse(sizeLine.Trim(), System.Globalization.NumberStyles.HexNumber);
                            if (size < 0) throw new IOException("Invalid chunk size");
                            if (size == 0) { while (ReadLine(stream).Length != 0) { } break; }
                            CopyExactly(stream, output, size);
                            if (ReadLine(stream).Length != 0) throw new IOException("Invalid chunk terminator");
                        }
                    }
                    else if (length >= 0) CopyExactly(stream, output, length);
                    else
                    {
                        byte[] buffer = new byte[8192]; int n;
                        while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) output.Write(buffer, 0, n);
                    }
                    // Returns body only; caller must handle status/encoding in production.
                    return Encoding.UTF8.GetString(output.ToArray());
                }
            }
        }
        private static void CopyExactly(Stream input, Stream output, long bytes)
        {
            byte[] buffer = new byte[8192];
            while (bytes > 0)
            {
                int n = input.Read(buffer, 0, (int)Math.Min(buffer.Length, bytes));
                if (n == 0) throw new EndOfStreamException("Truncated HTTP response");
                output.Write(buffer, 0, n); bytes -= n;
            }
        }
        private static string ReadLine(Stream stream)
        {
            var buffer = new MemoryStream();
            while (true)
            {
                int value = stream.ReadByte();
                if (value < 0) throw new EndOfStreamException("Truncated HTTP headers");
                if (value == 10) break;
                if (buffer.Length >= 16384) throw new IOException("HTTP header line too long");
                buffer.WriteByte((byte)value);
            }
            byte[] bytes = buffer.ToArray();
            int count = bytes.Length;
            if (count > 0 && bytes[count - 1] == 13) count--;
            return Encoding.ASCII.GetString(bytes, 0, count);
        }
    }
}
