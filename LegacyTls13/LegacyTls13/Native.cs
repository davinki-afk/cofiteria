using System;
using System.Runtime.InteropServices;

namespace LegacyTls13
{
    internal static class Native
    {
        internal const int SSL_VERIFY_PEER = 1;
        internal const int SSL_CTRL_SET_TLSEXT_HOSTNAME = 55;
        internal const int TLSEXT_NAMETYPE_host_name = 0;
        internal const int SSL_CTRL_SET_MIN_PROTO_VERSION = 123;
        internal const int SSL_CTRL_SET_MAX_PROTO_VERSION = 124;
        internal const int TLS1_3_VERSION = 0x0304;
        internal const int TLS1_2_VERSION = 0x0303;
        internal const int SSL_ERROR_WANT_READ = 2;
        internal const int SSL_ERROR_WANT_WRITE = 3;
        internal const int SSL_ERROR_ZERO_RETURN = 6;
        internal const int SSL_ERROR_SYSCALL = 5;
        internal const int SSL_ERROR_SSL = 1;

        // Native OpenSSL 3.x libraries. The process architecture must match.
        private const string Ssl = "libssl-3";
        private const string Crypto = "libcrypto-3";
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr TLS_client_method();
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr SSL_CTX_new(IntPtr method);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern void SSL_CTX_free(IntPtr ctx);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern void SSL_CTX_set_verify(IntPtr ctx, int mode, IntPtr callback);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)] internal static extern int SSL_CTX_load_verify_locations(IntPtr ctx, string caFile, string caPath);
        // The C long used by OpenSSL is 32 bits on Windows.
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_CTX_ctrl(IntPtr ctx, int cmd, int larg, IntPtr parg);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr SSL_new(IntPtr ctx);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern void SSL_free(IntPtr ssl);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_set_fd(IntPtr ssl, int fd);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_ctrl(IntPtr ssl, int cmd, int larg, IntPtr parg);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)] internal static extern int SSL_set1_host(IntPtr ssl, string hostname);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_connect(IntPtr ssl);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_get_error(IntPtr ssl, int ret);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_get_verify_result(IntPtr ssl);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr SSL_get0_param(IntPtr ssl);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr SSL_get0_peer_certificate(IntPtr ssl);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr SSL_get_version(IntPtr ssl);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_read(IntPtr ssl, [Out] byte[] buffer, int count);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_write(IntPtr ssl, byte[] buffer, int count);
        [DllImport(Ssl, CallingConvention = CallingConvention.Cdecl)] internal static extern int SSL_shutdown(IntPtr ssl);
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl)] internal static extern void ERR_clear_error();
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl)] internal static extern uint ERR_get_error();
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl)] internal static extern void ERR_error_string_n(uint error, System.Text.StringBuilder buffer, UIntPtr len);
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr EVP_sha256();
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl)] internal static extern int X509_digest(IntPtr certificate, IntPtr digest, [Out] byte[] buffer, out uint length);
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr X509_get0_notBefore(IntPtr certificate);
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl)] internal static extern IntPtr X509_get0_notAfter(IntPtr certificate);
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl)] internal static extern int X509_cmp_current_time(IntPtr date);
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern int X509_check_host(IntPtr certificate, string host, UIntPtr length, uint flags, IntPtr peerName);
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern int X509_check_ip_asc(IntPtr certificate, string address, uint flags);
        [DllImport(Crypto, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern int X509_VERIFY_PARAM_set1_ip_asc(IntPtr parameters, string address);

        internal static Exception Error(string operation, int code = 0)
        {
            uint error = ERR_get_error();
            var message = new System.Text.StringBuilder(256);
            if (error != 0) ERR_error_string_n(error, message, (UIntPtr)256);
            return new System.IO.IOException(operation + " failed" + (code == 0 ? "" : " (SSL error " + code + ")") +
                (error == 0 ? "." : ": " + message));
        }
    }
}
