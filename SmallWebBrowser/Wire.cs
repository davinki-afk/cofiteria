using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace SmallWebBrowser
{
    internal sealed class Wire
    {
        internal const int TextLimit = 1024 * 1024;
        internal const int DownloadLimit = 16 * 1024 * 1024;
        private const int SocketTimeout = 15000;
        private readonly Stream stream;
        private readonly CancellationToken cancellation;
        private readonly byte[] buffer = new byte[8192];
        private int available;
        private int position;

        internal Wire(Stream stream, CancellationToken cancellation)
        {
            this.stream = stream;
            this.cancellation = cancellation;
        }

        internal static Socket Connect(string host, int port, CancellationToken cancellation)
        {
            IPAddress ip;
            IPAddress[] addresses;
            if (IPAddress.TryParse(host, out ip))
                addresses = new[] { ip };
            else
            {
                IAsyncResult lookup = Dns.BeginGetHostAddresses(host, null, null);
                Wait(lookup, cancellation, SocketTimeout);
                addresses = Dns.EndGetHostAddresses(lookup);
            }

            Exception lastError = null;
            foreach (IPAddress address in addresses)
            {
                cancellation.ThrowIfCancellationRequested();
                if (address.AddressFamily == AddressFamily.InterNetworkV6 && !Socket.OSSupportsIPv6) continue;
                Socket socket = null;
                try
                {
                    socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                    socket.ReceiveTimeout = SocketTimeout;
                    socket.SendTimeout = SocketTimeout;
                    IAsyncResult connect = socket.BeginConnect(address, port, null, null);
                    // A failed IPv6 route should leave time for the next address.
                    Wait(connect, cancellation, 4500);
                    socket.EndConnect(connect);
                    Socket connected = socket;
                    socket = null;
                    return connected;
                }
                catch (SocketException error) { lastError = error; }
                catch (TimeoutException error) { lastError = error; }
                finally { if (socket != null) socket.Close(); }
            }
            throw new IOException("Could not connect to " + host + ":" + port + ".", lastError);
        }

        private static void Wait(IAsyncResult operation, CancellationToken cancellation, int timeout)
        {
            using (WaitHandle completed = operation.AsyncWaitHandle)
            {
                int result = WaitHandle.WaitAny(new[] { completed, cancellation.WaitHandle }, timeout);
                cancellation.ThrowIfCancellationRequested();
                if (result == WaitHandle.WaitTimeout) throw new TimeoutException("The connection timed out.");
            }
        }

        internal static void Interrupt(Socket socket)
        {
            try { socket.Shutdown(SocketShutdown.Both); }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        private bool Fill()
        {
            cancellation.ThrowIfCancellationRequested();
            if (position < available) return true;
            position = 0;
            available = stream.Read(buffer, 0, buffer.Length);
            return available != 0;
        }

        internal byte[] ReadLine(int maxLength, bool requireCrLf)
        {
            using (var line = new MemoryStream())
            {
                while (Fill())
                {
                    int start = position;
                    int end = Array.IndexOf(buffer, (byte)'\n', position, available - position);
                    position = end < 0 ? available : end + 1;
                    int count = (end < 0 ? available : end) - start;
                    if (line.Length + count > maxLength + 1)
                        throw new IOException("The server sent a line that is too long.");
                    line.Write(buffer, start, count);
                    if (end < 0) continue;

                    byte[] bytes = line.ToArray();
                    bool hasCr = bytes.Length != 0 && bytes[bytes.Length - 1] == '\r';
                    if (requireCrLf && !hasCr) throw new IOException("The response header must end with CRLF.");
                    if (hasCr) Array.Resize(ref bytes, bytes.Length - 1);
                    if (bytes.Length > maxLength) throw new IOException("The server sent a line that is too long.");
                    return bytes;
                }
                if (requireCrLf) throw new EndOfStreamException("The server closed before sending a response header.");
                if (line.Length > maxLength) throw new IOException("The server sent a line that is too long.");
                return line.Length == 0 ? null : line.ToArray();
            }
        }

        internal byte[] ReadBody(int limit)
        {
            using (var body = new MemoryStream())
            {
                while (Fill())
                {
                    int count = available - position;
                    if (body.Length + count > limit)
                        throw new IOException("The response exceeds the browser's size limit.");
                    body.Write(buffer, position, count);
                    position = available;
                }
                return body.ToArray();
            }
        }
    }
}
