# LegacyTls13 (prototype)

TLS 1.3-only synchronous client stream for **.NET Framework 4.0**, backed by **OpenSSL 3.x** through P/Invoke.

SmallWeb Browser uses the same stream through `Tls13Stream.AuthenticatePeer`. That entry point takes ownership of an already connected socket and negotiates TLS 1.2 or 1.3. It checks the peer certificate's name and dates, then calls the supplied SHA-256 fingerprint validator before returning the stream. The caller must authenticate the fingerprint and throw on failure. The browser checks a persistent pin for each host and port.

## Build

Open `LegacyTls13/LegacyTls13.csproj` in Visual Studio with .NET Framework 4.0 targeting pack installed, then build. Add a reference to the resulting `LegacyTls13.dll` in your application. `Example/Program.cs` is a sample consumer.

## Runtime prerequisites

- OpenSSL 3.x runtime libraries `libssl-3.dll` and `libcrypto-3.dll` (Windows) must be available to the process; OpenSSL's own runtime/provider dependencies must also be available. Names and dependencies differ between distributions. Use trustworthy, supported builds and matching process architecture.
- Provide a trusted, current PEM CA bundle as an absolute path. This implementation **does not use the Windows certificate store**. Do not disable certificate checks.
- Windows socket handle must fit a signed 32-bit integer due to `SSL_set_fd`'s native interface; otherwise the client rejects it. This is a prototype portability constraint.
- IPv4 only; synchronous blocking sockets. DNS and connection establishment are not bounded by the socket read/write timeout.

## Usage

```csharp
var client = new LegacyTls13.Tls13Client(@"C:\certs\ca-bundle.pem");
string html = client.Get("https://example.com/");
using (var tls = client.Connect("example.com", 443))
{
    // tls is a System.IO.Stream; send your own HTTP/1.1 bytes if desired.
}
```

## Security and limitations

**Prototype; not production audited or runtime tested.** Certificate-chain verification and DNS hostname verification are required; TLS protocol is constrained to TLS 1.3. It does not automatically upgrade `HttpWebRequest`, `SslStream` or `ServicePointManager`.

`Tls13Client.Get/Post` is deliberately minimal: HTTP/1.1 only, returns UTF-8 decoded response body; does not expose status code/headers, follow redirects, process content encodings, support proxies, handle interim 1xx responses, or enforce a maximum response size. Do not use with untrusted large responses. For production use, implement bounded parsing, status/header handling, cancellation, connection timeouts, socket I/O retry semantics, and integration tests.

The OpenSSL API is not thread-safe for concurrent use of a single `SSL*` connection. Do not use the same `Tls13Stream` from multiple threads at once. `Dispose` frees the OpenSSL objects and closes the socket; it does not send TLS `close_notify` because blocking shutdown may hang.

The sample currently uses ASCII encoding for SNI and does not normalize Unicode domain names to IDNA; supply an ASCII DNS hostname. IPv6 is not implemented. Socket exceptions and TLS errors should be handled by the caller.
