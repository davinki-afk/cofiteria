using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace LegacyTls13
{
    /// <summary>A blocking stream backed by OpenSSL 3.x.</summary>
    public sealed class Tls13Stream : Stream
    {
        private Socket socket;
        private IntPtr ctx;
        private IntPtr ssl;
        private bool disposed;

        public Tls13Stream(string host, int port, string caBundlePath, int timeoutMilliseconds)
            : this(OpenSocket(host, port, caBundlePath, timeoutMilliseconds), host, caBundlePath, null)
        {
        }

        public Tls13Stream(string host, int port, string caBundlePath) : this(host, port, caBundlePath, 15000) { }

        /// <summary>
        /// Takes ownership of a connected socket and negotiates TLS 1.2 or 1.3.
        /// Verifies the certificate's name and dates. The caller must authenticate the
        /// SHA-256 fingerprint (for example, against a persistent pin) and throw on failure.
        /// </summary>
        public static Tls13Stream AuthenticatePeer(Socket connectedSocket, string host, Action<string> verifyFingerprint)
        {
            if (connectedSocket == null) throw new ArgumentNullException("connectedSocket");
            if (verifyFingerprint == null) throw new ArgumentNullException("verifyFingerprint");
            return new Tls13Stream(connectedSocket, host, null, verifyFingerprint);
        }

        private Tls13Stream(Socket connectedSocket, string host, string caBundlePath, Action<string> verifyFingerprint)
        {
            socket = connectedSocket;
            try
            {
                if (String.IsNullOrEmpty(host) || host.IndexOf('\0') >= 0)
                    throw new ArgumentException("Invalid host.", "host");

                Native.ERR_clear_error();
                ctx = Native.SSL_CTX_new(Native.TLS_client_method());
                if (ctx == IntPtr.Zero) throw Native.Error("SSL_CTX_new");
                int minimumVersion = verifyFingerprint == null ? Native.TLS1_3_VERSION : Native.TLS1_2_VERSION;
                if (Native.SSL_CTX_ctrl(ctx, Native.SSL_CTRL_SET_MIN_PROTO_VERSION, minimumVersion, IntPtr.Zero) != 1 ||
                    Native.SSL_CTX_ctrl(ctx, Native.SSL_CTRL_SET_MAX_PROTO_VERSION, Native.TLS1_3_VERSION, IntPtr.Zero) != 1)
                    throw Native.Error("Setting TLS versions");

                if (verifyFingerprint == null)
                {
                    Native.SSL_CTX_set_verify(ctx, Native.SSL_VERIFY_PEER, IntPtr.Zero);
                    if (Native.SSL_CTX_load_verify_locations(ctx, caBundlePath, null) != 1)
                        throw Native.Error("Loading CA bundle");
                }

                ssl = Native.SSL_new(ctx);
                if (ssl == IntPtr.Zero) throw Native.Error("SSL_new");
                IPAddress address;
                bool isIp = IPAddress.TryParse(host, out address);
                if (!isIp)
                {
                    IntPtr name = Marshal.StringToHGlobalAnsi(host);
                    try
                    {
                        if (Native.SSL_ctrl(ssl, Native.SSL_CTRL_SET_TLSEXT_HOSTNAME, Native.TLSEXT_NAMETYPE_host_name, name) != 1)
                            throw Native.Error("Setting SNI");
                    }
                    finally { Marshal.FreeHGlobal(name); }
                }
                if (verifyFingerprint == null)
                {
                    int configured = isIp
                        ? Native.X509_VERIFY_PARAM_set1_ip_asc(Native.SSL_get0_param(ssl), host)
                        : Native.SSL_set1_host(ssl, host);
                    if (configured != 1) throw Native.Error("Setting certificate identity");
                }

                long handle = socket.Handle.ToInt64();
                if (handle < 0 || handle > Int32.MaxValue)
                    throw new NotSupportedException("Socket handle is not representable by SSL_set_fd.");
                if (Native.SSL_set_fd(ssl, (int)handle) != 1) throw Native.Error("SSL_set_fd");
                Native.ERR_clear_error();
                int result = Native.SSL_connect(ssl);
                if (result != 1) throw Native.Error("TLS handshake", Native.SSL_get_error(ssl, result));
                if (verifyFingerprint != null)
                    verifyFingerprint(GetFingerprint(host, isIp));
                else if (Native.SSL_get_verify_result(ssl) != 0)
                    throw new IOException("TLS certificate validation failed.");

                Protocol = Marshal.PtrToStringAnsi(Native.SSL_get_version(ssl));
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string Protocol { get; private set; }

        private string GetFingerprint(string host, bool isIp)
        {
            IntPtr certificate = Native.SSL_get0_peer_certificate(ssl);
            if (certificate == IntPtr.Zero) throw new IOException("The server supplied no TLS certificate.");
            int nameMatch = isIp
                ? Native.X509_check_ip_asc(certificate, host, 0)
                : Native.X509_check_host(certificate, host, UIntPtr.Zero, 4, IntPtr.Zero); // No partial wildcards.
            if (nameMatch != 1) throw new IOException("The TLS certificate does not match " + host + ".");
            if (Native.X509_cmp_current_time(Native.X509_get0_notBefore(certificate)) != -1 ||
                Native.X509_cmp_current_time(Native.X509_get0_notAfter(certificate)) != 1)
                throw new IOException("The server TLS certificate is outside its validity period.");

            var sha256 = new byte[32];
            uint length;
            if (Native.X509_digest(certificate, Native.EVP_sha256(), sha256, out length) != 1 || length != sha256.Length)
                throw Native.Error("Reading the certificate fingerprint");
            return BitConverter.ToString(sha256).Replace("-", "");
        }

        private static Socket OpenSocket(string host, int port, string caBundlePath, int timeoutMilliseconds)
        {
            if (String.IsNullOrEmpty(host) || host.IndexOf('\0') >= 0) throw new ArgumentException("Invalid host.", "host");
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException("port");
            if (String.IsNullOrEmpty(caBundlePath)) throw new ArgumentException("A CA PEM bundle is required.", "caBundlePath");
            if (timeoutMilliseconds <= 0) throw new ArgumentOutOfRangeException("timeoutMilliseconds");

            SocketException lastError = null;
            foreach (IPAddress address in Dns.GetHostAddresses(host))
            {
                if (address.AddressFamily != AddressFamily.InterNetwork) continue;
                var candidate = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    candidate.SendTimeout = timeoutMilliseconds;
                    candidate.ReceiveTimeout = timeoutMilliseconds;
                    candidate.Connect(address, port);
                    return candidate;
                }
                catch (SocketException error)
                {
                    lastError = error;
                    candidate.Close();
                }
                catch
                {
                    candidate.Close();
                    throw;
                }
            }
            throw new IOException("Could not connect to an IPv4 address for " + host + ".", lastError);
        }

        public override bool CanRead { get { return !disposed; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return !disposed; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override void Flush() { EnsureOpen(); }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }

        private void EnsureOpen()
        {
            if (disposed) throw new ObjectDisposedException("Tls13Stream");
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            EnsureOpen();
            Validate(buffer, offset, count);
            if (count == 0) return 0;
            byte[] target = offset == 0 ? buffer : new byte[Math.Min(count, 16384)];
            Native.ERR_clear_error();
            int read = Native.SSL_read(ssl, target, Math.Min(count, target.Length));
            if (read > 0)
            {
                if (offset != 0) Buffer.BlockCopy(target, 0, buffer, offset, read);
                return read;
            }
            int error = Native.SSL_get_error(ssl, read);
            if (error == Native.SSL_ERROR_ZERO_RETURN) return 0;
            throw Native.Error("TLS read", error);
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            EnsureOpen();
            Validate(buffer, offset, count);
            byte[] temp = null;
            while (count > 0)
            {
                int chunk = Math.Min(count, 16384);
                byte[] source = buffer;
                if (offset != 0)
                {
                    if (temp == null) temp = new byte[chunk];
                    Buffer.BlockCopy(buffer, offset, temp, 0, chunk);
                    source = temp;
                }
                Native.ERR_clear_error();
                int written = Native.SSL_write(ssl, source, chunk);
                if (written <= 0) throw Native.Error("TLS write", Native.SSL_get_error(ssl, written));
                offset += written;
                count -= written;
            }
        }

        private static void Validate(byte[] buffer, int offset, int count)
        {
            if (buffer == null) throw new ArgumentNullException("buffer");
            if (offset < 0 || count < 0 || offset > buffer.Length - count) throw new ArgumentOutOfRangeException();
        }

        protected override void Dispose(bool disposing)
        {
            if (!disposed)
            {
                disposed = true;
                if (ssl != IntPtr.Zero) { Native.SSL_free(ssl); ssl = IntPtr.Zero; }
                if (ctx != IntPtr.Zero) { Native.SSL_CTX_free(ctx); ctx = IntPtr.Zero; }
                if (socket != null) { socket.Close(); socket = null; }
            }
            base.Dispose(disposing);
        }
    }
}
