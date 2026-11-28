using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AscNet.Logging;

namespace AscNet.LocalServer
{
    /// <summary>
    /// Forward proxy for the game client, playing the role <c>proxy.py</c> plays on the PC.
    /// </summary>
    /// <remarks>
    /// The client talks to this listener with proxy semantics (<c>CONNECT host:443</c> plus absolute-URI
    /// <c>GET http://host/path</c>), which a Kestrel pipeline cannot serve — Kestrel has no CONNECT support and
    /// would answer 405. So this is a raw TCP listener: CONNECT becomes a plain tunnel (HTTPS stays end-to-end,
    /// exactly like the PC setup avoids touching pinned hosts), HTTP is routed by URL, and only
    /// <c>config.tab</c> is actually rewritten.
    /// </remarks>
    public static class ClientBridge
    {
        public const int Port = 8081;

        private const int MaxHeaderBytes = 32 * 1024;

        private static readonly Logger log = new(typeof(ClientBridge), nameof(ClientBridge),
            AscNet.Logging.LogLevel.INFO, AscNet.Logging.LogLevel.DEBUG);

        private static readonly HttpClient http = new(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(8)
        })
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        private static string AscNetOrigin => $"http://127.0.0.1:{ServerHost.HttpPort}";

        private static X509Certificate2? serverCertificate;

        /// <summary>
        /// Hosts whose TLS we terminate. Kept to the config CDN only: every other host (sdkapi, the log
        /// endpoint, KRSDK) must keep its own end-to-end connection, because terminating them means relaying
        /// their request bodies, and an imperfect relay breaks the official calls the client still needs.
        /// </summary>
        private static readonly string[] MitmHosts =
        [
            "prod-zspns-txcdn.kurogame.com",
            "prod-zspnsalicdn.kurogame.com",
            // The gate: intercepted so the gate answer comes from our server even if the client never adopts
            // the rewritten server list.
            "haru-gf-login.kurogame.com",
            // The CN SDK: /sdkcom/** is answered by our own server (local policy accepts any password), which is
            // what proxy.py does on the PC. Without this the account login is validated by the retail backend.
            "sdkapi.kurogame.com"
        ];

        public static void Start(string contentRoot)
        {
            serverCertificate = LoadServerCertificate(contentRoot);

            TcpListener listener = new(IPAddress.Loopback, Port);
            listener.Start();

            new Thread(() =>
            {
                while (true)
                {
                    TcpClient client;
                    try
                    {
                        client = listener.AcceptTcpClient();
                    }
                    catch (Exception ex)
                    {
                        log.Error($"Bridge accept failed: {ex.Message}");
                        continue;
                    }

                    _ = Task.Run(() => HandleAsync(client));
                }
            })
            { IsBackground = true }.Start();

            log.Info($"Client bridge (forward proxy) listening on 127.0.0.1:{Port}");
        }

        private static async Task HandleAsync(TcpClient client)
        {
            using (client)
            {
                client.NoDelay = true;
                NetworkStream stream = client.GetStream();

                byte[]? header = await ReadHeaderAsync(stream);
                if (header is null)
                    return;

                string text = Encoding.Latin1.GetString(header);
                string[] lines = text.Split("\r\n", StringSplitOptions.None);
                string[] requestLine = lines[0].Split(' ');

                if (requestLine.Length < 2)
                    return;

                string method = requestLine[0];
                string target = requestLine[1];
                List<(string Name, string Value)> headers = ParseHeaders(lines);
                string hostHeader = headers.FirstOrDefault(h => h.Name.Equals("Host", StringComparison.OrdinalIgnoreCase)).Value ?? string.Empty;

                // Every proxied request is logged: without this it is impossible to tell whether the client asks
                // for config.tab at all, or which channel (CONNECT tunnel / absolute URI) it uses.
                log.Info($"req {method} {target} host={hostHeader}");

                try
                {
                    if (method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
                    {
                        await TunnelAsync(stream, target);
                        return;
                    }

                    if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                        Uri.TryCreate(target, UriKind.Absolute, out Uri? absolute))
                    {
                        string path = absolute.PathAndQuery;

                        if (path.StartsWith("/_bridge/", StringComparison.Ordinal))
                        {
                            await WriteTextAsync(stream, 200, "OK", DescribeBridge(path, absolute));
                            return;
                        }

                        if (IsConfigTab(path))
                        {
                            string body = await FetchConfigTabAsync(absolute);
                            await WriteTextAsync(stream, 200, "OK", body);
                            log.Info($"config.tab rewritten for {absolute.Host} ({ApplicationVersionOf(path) ?? "unknown"})");
                            return;
                        }

                        if (IsAscNetPath(path))
                        {
                            await ForwardAsync(stream, method, new Uri(AscNetOrigin), path, headers);
                            return;
                        }

                        await ForwardAsync(stream, method, new Uri($"{absolute.Scheme}://{absolute.Authority}"), path, headers);
                        return;
                    }

                    // Origin-form: a routing layer (tun/iptables) pointed the connection here.
                    if (target.StartsWith("/_bridge/", StringComparison.Ordinal))
                    {
                        await WriteTextAsync(stream, 200, "OK", DescribeBridge(target, null));
                        return;
                    }

                    if (IsConfigTab(target))
                    {
                        Uri upstream = new($"http://{hostHeader}{target}");
                        string body = await FetchConfigTabAsync(upstream);
                        await WriteTextAsync(stream, 200, "OK", body);
                        log.Info($"config.tab rewritten for {upstream.Host} ({ApplicationVersionOf(target) ?? "unknown"})");
                        return;
                    }

                    if (IsAscNetPath(target))
                    {
                        await ForwardAsync(stream, method, new Uri(AscNetOrigin), target, headers);
                        return;
                    }

                    await ForwardAsync(stream, method, new Uri($"http://{hostHeader}"), target, headers);
                }
                catch (Exception ex)
                {
                    log.Error($"Bridge {method} {target} failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// CONNECT: a plain tunnel for TLS, but port 80 is inspected once — the client tunnels <c>config.tab</c>
        /// through CONNECT as well, and a blind tunnel would hand it the retail server list.
        /// </summary>
        private static async Task TunnelAsync(NetworkStream client, string target)
        {
            int colon = target.LastIndexOf(':');
            if (colon <= 0 || !int.TryParse(target[(colon + 1)..], out int port))
                port = 443;

            string host = target[..colon];

            byte[] established = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");

            if (port == 80)
            {
                // The proxy handshake must complete first: a client waits for "200 Connection Established"
                // before it sends the tunnelled request, so reading first deadlocks the tunnel.
                await client.WriteAsync(established);
                await client.FlushAsync();

                byte[]? inner = await ReadHeaderAsync(client);
                if (inner is null)
                    return;

                string innerText = Encoding.Latin1.GetString(inner);
                string[] innerLines = innerText.Split("\r\n", StringSplitOptions.None);
                string[] innerLine = innerLines[0].Split(' ');
                string innerMethod = innerLine.Length > 0 ? innerLine[0] : "GET";
                List<(string Name, string Value)> innerHeaders = ParseHeaders(innerLines);

                string innerTarget = innerLine.Length > 1 ? innerLine[1] : "/";
                string innerHost = innerHeaders
                    .FirstOrDefault(h => h.Name.Equals("Host", StringComparison.OrdinalIgnoreCase)).Value ?? host;

                string innerPath = innerTarget.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                                   Uri.TryCreate(innerTarget, UriKind.Absolute, out Uri? absolute)
                    ? absolute.PathAndQuery
                    : innerTarget;

                // What actually travels inside the tunnelled port-80 connection (the only place config.tab can
                // be rewritten without touching TLS).
                log.Info($"inner {innerLine[0]} {innerPath} host={innerHost}");

                if (IsConfigTab(innerPath))
                {
                    string body = await FetchConfigTabAsync(new Uri($"http://{innerHost}{innerPath}"));
                    await WriteTextAsync(client, 200, "OK", body);
                    log.Info($"config.tab rewritten through CONNECT for {innerHost} " +
                             $"({ApplicationVersionOf(innerPath) ?? "unknown"})");
                    return;
                }

                if (IsGatePath(innerPath))
                {
                    await ServeGateAsync(client, innerPath);
                    log.Info($"gate served locally (CONNECT:80) {innerPath} host={innerHost}");
                    return;
                }

                // The CN SDK also has plain-HTTP calls: without this they were tunnelled to the retail backend and
                // the account login came back as "wrong password" even though the local server accepts anything.
                if (IsAscNetPath(innerPath))
                {
                    await RelayLocalAsync(client, innerMethod, innerPath, innerHeaders);
                    log.Info($"sdk served locally (CONNECT:80) {innerMethod} {innerPath} host={innerHost}");
                    return;
                }

                using TcpClient upstream = new();
                await upstream.ConnectAsync(host, port);
                upstream.NoDelay = true;

                log.Info($"tunnel up: {target}");

                NetworkStream server = upstream.GetStream();
                // Forward the request we already consumed verbatim, then relay both directions.
                await server.WriteAsync(inner);
                await server.FlushAsync();
                await Task.WhenAny(client.CopyToAsync(server), server.CopyToAsync(client));
                return;
            }

            // The proxy handshake must complete first: the client waits for "200 Connection Established" and
            // only then sends the TLS ClientHello, so peeking before responding deadlocks the connection.
            // The game gate is a raw TCP port: send it to the local server, so the client lands on our game
            // server no matter which address its (possibly unmodified) server list names.
            if (port == ServerHost.GamePort)
            {
                await client.WriteAsync(established);
                await client.FlushAsync();

                using TcpClient gate = new();
                await gate.ConnectAsync(IPAddress.Loopback, ServerHost.GamePort);
                gate.NoDelay = true;
                log.Info($"gate {host}:{port} -> 127.0.0.1:{ServerHost.GamePort}");

                NetworkStream gateStream = gate.GetStream();
                await Task.WhenAny(client.CopyToAsync(gateStream), gateStream.CopyToAsync(client));
                return;
            }

            await client.WriteAsync(established);
            await client.FlushAsync();

            // The client dials by IP, so the hostname only exists in the ClientHello: inspect its SNI and decide
            // per-host whether to terminate (kuro CDNs) or pass through untouched (everything else).
            byte[]? hello = await ReadClientHelloAsync(client);
            string? sni = hello is null ? null : ParseSni(hello);

            if (serverCertificate is not null && sni is not null && IsMitmHost(sni))
            {
                log.Info($"mitm {sni} (via {target})");
                await MitmAsync(client, hello!, sni);
                return;
            }

            using TcpClient tlsUpstream = new();
            await tlsUpstream.ConnectAsync(host, port);
            tlsUpstream.NoDelay = true;

            log.Info($"tunnel up: {target} (sni={sni ?? "none"})");

            NetworkStream tlsServer = tlsUpstream.GetStream();
            if (hello is { Length: > 0 })
            {
                await tlsServer.WriteAsync(hello);
                await tlsServer.FlushAsync();
            }

            await Task.WhenAny(client.CopyToAsync(tlsServer), tlsServer.CopyToAsync(client));
        }

        private static X509Certificate2? LoadServerCertificate(string contentRoot)
        {
            string path = Path.Combine(contentRoot, "certs", "ascnet-cdn.pfx");
            if (!File.Exists(path))
            {
                log.Warn($"no MITM certificate at {path}; kuro HTTPS stays untouched");
                return null;
            }

            try
            {
                string passwordFile = Path.Combine(contentRoot, "certs", "ascnet-cdn.password.txt");
                string password = File.Exists(passwordFile) ? File.ReadAllText(passwordFile).Trim() : "ascnet-mitm";
                X509Certificate2 certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password);
                log.Info($"MITM certificate loaded: {certificate.Subject} (until {certificate.NotAfter:yyyy-MM-dd})");
                return certificate;
            }
            catch (Exception ex)
            {
                log.Error($"MITM certificate failed to load: {ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        private static bool IsMitmHost(string host) =>
            MitmHosts.Any(suffix => host.Equals(suffix, StringComparison.OrdinalIgnoreCase) ||
                                    host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase));

        /// <summary>Reads the first TLS record (ClientHello) so the SNI can be inspected before choosing a path.</summary>
        private static async Task<byte[]?> ReadClientHelloAsync(NetworkStream stream)
        {
            byte[] header = new byte[5];
            try
            {
                if (!await ReadExactAsync(stream, header))
                    return null;
            }
            catch (IOException)
            {
                return null;
            }

            if (header[0] != 0x16)
                return header;      // not a handshake: let the blind tunnel deal with it

            int length = (header[3] << 8) | header[4];
            if (length <= 0 || length > 64 * 1024)
                return header;

            byte[] payload = new byte[length];
            if (!await ReadExactAsync(stream, payload))
                return null;

            byte[] record = new byte[5 + length];
            Buffer.BlockCopy(header, 0, record, 0, 5);
            Buffer.BlockCopy(payload, 0, record, 5, length);
            return record;
        }

        private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer)
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(offset));
                if (read == 0)
                    return false;
                offset += read;
            }

            return true;
        }

        /// <summary>Extracts the SNI host name from a TLS ClientHello record.</summary>
        internal static string? ParseSni(byte[] record)
        {
            try
            {
                if (record.Length < 6 || record[0] != 0x16 || record[5] != 0x01)
                    return null;

                int pos = 5 + 4;            // record header + handshake header
                pos += 2 + 32;              // client version + random

                int sessionIdLength = record[pos];
                pos += 1 + sessionIdLength;

                int cipherSuitesLength = (record[pos] << 8) | record[pos + 1];
                pos += 2 + cipherSuitesLength;

                int compressionLength = record[pos];
                pos += 1 + compressionLength;

                if (pos + 2 > record.Length)
                    return null;

                int extensionsLength = (record[pos] << 8) | record[pos + 1];
                pos += 2;

                int end = Math.Min(record.Length, pos + extensionsLength);
                while (pos + 4 <= end)
                {
                    int type = (record[pos] << 8) | record[pos + 1];
                    int length = (record[pos + 2] << 8) | record[pos + 3];
                    pos += 4;

                    if (type == 0x0000 && pos + length <= end)
                    {
                        int listLength = (record[pos] << 8) | record[pos + 1];
                        int cursor = pos + 2;
                        int listEnd = Math.Min(end, cursor + listLength);

                        while (cursor + 3 <= listEnd)
                        {
                            int nameType = record[cursor];
                            int nameLength = (record[cursor + 1] << 8) | record[cursor + 2];
                            cursor += 3;

                            if (nameType == 0 && cursor + nameLength <= listEnd)
                                return Encoding.ASCII.GetString(record, cursor, nameLength);

                            cursor += nameLength;
                        }
                    }

                    pos += length;
                }
            }
            catch (IndexOutOfRangeException)
            {
                return null;
            }

            return null;
        }

        /// <summary>Terminates TLS for a kuro host and rewrites config.tab on the plaintext side.</summary>
        private static async Task MitmAsync(NetworkStream client, byte[] hello, string sni)
        {
            using PrefixStream prefix = new(hello, client);
            using SslStream ssl = new(prefix, leaveInnerStreamOpen: false);

            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = serverCertificate,
                ApplicationProtocols = [SslApplicationProtocol.Http11],
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            });

            log.Info($"mitm: TLS established for {sni}");

            byte[]? header = await ReadHeaderAsync(ssl);
            if (header is null)
                return;

            string[] lines = Encoding.Latin1.GetString(header).Split("\r\n", StringSplitOptions.None);
            string[] requestLine = lines[0].Split(' ');
            List<(string Name, string Value)> headers = ParseHeaders(lines);

            string method = requestLine[0];
            string target = requestLine.Length > 1 ? requestLine[1] : "/";
            string host = headers.FirstOrDefault(h => h.Name.Equals("Host", StringComparison.OrdinalIgnoreCase)).Value ?? sni;

            log.Info($"mitm inner {method} {target} host={host} " +
                     $"[{string.Join(", ", headers.Select(h => h.Name).Take(8))}]");

            if (IsConfigTab(target))
            {
                string body = await FetchConfigTabAsync(new Uri($"https://{host}{target}"));
                await WriteTextAsync(ssl, 200, "OK", body);
                log.Info($"config.tab rewritten (TLS) for {host} ({ApplicationVersionOf(target) ?? "unknown"})");
                foreach (string row in body.Split('\n'))
                {
                    if (row.StartsWith("ServerListStr", StringComparison.Ordinal) ||
                        row.StartsWith("ChannelServerListStr", StringComparison.Ordinal))
                        log.Info("rewritten row: " + (row.Length > 180 ? row[..180] + "…" : row));
                }

                return;
            }

            if (IsGatePath(target))
            {
                await ServeGateAsync(ssl, target);
                log.Info($"gate served locally (TLS) {target} host={host}");
                return;
            }

            if (IsAscNetPath(target))
            {
                await RelayLocalAsync(ssl, method, target, headers);
                log.Info($"sdk served locally (TLS) {method} {target}");
                return;
            }

            await RelayRawTlsAsync(ssl, host, header);
        }

        /// <summary>
        /// Faithful passthrough for everything we do not rewrite (patch manifests, notices, downloads): the request
        /// bytes already read are replayed to the real host over TLS and both directions are then piped verbatim.
        /// Rebuilding the request through HttpClient would drop conditional/range/chunked semantics — that is what
        /// left the client's own update flow stuck on the retail CDN.
        /// </summary>
        private static async Task RelayRawTlsAsync(Stream client, string host, byte[] requestHeader)
        {
            using TcpClient upstream = new();
            await upstream.ConnectAsync(host, 443);
            upstream.NoDelay = true;

            using SslStream tls = new(upstream.GetStream(), leaveInnerStreamOpen: false);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                ApplicationProtocols = [SslApplicationProtocol.Http11],
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13
            });

            await tls.WriteAsync(requestHeader);
            await tls.FlushAsync();

            await Task.WhenAny(client.CopyToAsync(tls), tls.CopyToAsync(client));
        }

        /// <summary>Forwards an SDK request (including its body) to the local AscNet server over plain HTTP.</summary>
        private static async Task RelayLocalAsync(Stream stream, string method, string target,
            List<(string Name, string Value)> headers)
        {
            byte[] body = [];
            string? contentLength = headers
                .FirstOrDefault(h => h.Name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)).Value;

            if (int.TryParse(contentLength, out int length) && length > 0)
            {
                body = new byte[length];
                if (!await ReadExactAsync(stream, body))
                    return;
            }

            using HttpRequestMessage request = new(new HttpMethod(method), AscNetOrigin + target);

            if (body.Length > 0 || contentLength is not null)
                request.Content = new ByteArrayContent(body);

            string? contentType = headers
                .FirstOrDefault(h => h.Name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase)).Value;

            if (contentType is not null && request.Content is not null)
                request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);

            using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            byte[] payload = await response.Content.ReadAsByteArrayAsync();

            StringBuilder head = new();
            head.Append("HTTP/1.1 ").Append((int)response.StatusCode).Append(' ')
                .Append(response.ReasonPhrase).Append("\r\n");

            if (response.Content.Headers.ContentType is { } responseType)
                head.Append("Content-Type: ").Append(responseType).Append("\r\n");

            head.Append("Content-Length: ").Append(payload.Length).Append("\r\n");
            head.Append("Connection: close\r\n\r\n");

            await stream.WriteAsync(Encoding.Latin1.GetBytes(head.ToString()));
            await stream.WriteAsync(payload);
            await stream.FlushAsync();
        }

        /// <summary>Replays bytes already consumed while peeking at the ClientHello, then reads from the socket.</summary>
        private sealed class PrefixStream(byte[] prefix, Stream inner) : Stream
        {
            private int position;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override int Read(byte[] buffer, int offset, int count)
            {
                if (position < prefix.Length)
                {
                    int available = Math.Min(count, prefix.Length - position);
                    Buffer.BlockCopy(prefix, position, buffer, offset, available);
                    position += available;
                    return available;
                }

                return inner.Read(buffer, offset, count);
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                if (position < prefix.Length)
                {
                    int available = Math.Min(count, prefix.Length - position);
                    Buffer.BlockCopy(prefix, position, buffer, offset, available);
                    position += available;
                    return Task.FromResult(available);
                }

                return inner.ReadAsync(buffer, offset, count, cancellationToken);
            }

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (position < prefix.Length)
                {
                    int available = Math.Min(buffer.Length, prefix.Length - position);
                    prefix.AsMemory(position, available).CopyTo(buffer);
                    position += available;
                    return ValueTask.FromResult(available);
                }

                return inner.ReadAsync(buffer, cancellationToken);
            }

            public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
                inner.WriteAsync(buffer, offset, count, cancellationToken);

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
                inner.WriteAsync(buffer, cancellationToken);

            public override void Flush() => inner.Flush();
            public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
        }

        /// <summary>Rewrites the request line to origin-form and pipes the rest untouched (streams bodies).</summary>
        private static async Task ForwardAsync(NetworkStream client, string method, Uri origin, string path,
            List<(string Name, string Value)> headers)
        {
            using TcpClient upstream = new();
            await upstream.ConnectAsync(origin.Host, origin.Port == -1 ? 80 : origin.Port);
            upstream.NoDelay = true;

            NetworkStream server = upstream.GetStream();

            StringBuilder request = new();
            request.Append(method).Append(' ').Append(path).Append(" HTTP/1.1\r\n");
            foreach ((string name, string value) in headers)
                request.Append(name).Append(": ").Append(value).Append("\r\n");
            request.Append("\r\n");

            await server.WriteAsync(Encoding.Latin1.GetBytes(request.ToString()));
            await server.FlushAsync();

            await Task.WhenAny(client.CopyToAsync(server), server.CopyToAsync(client));
        }

        private static async Task<string> FetchConfigTabAsync(Uri upstream)
        {
            using HttpResponseMessage response = await http.GetAsync(upstream, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            string body = await response.Content.ReadAsStringAsync();
            return RewriteConfigBody(body, upstream.PathAndQuery, AscNetOrigin);
        }

        private static async Task WriteTextAsync(Stream stream, int status, string reason, string body)
        {
            byte[] payload = Encoding.UTF8.GetBytes(body);
            string head =
                $"HTTP/1.1 {status} {reason}\r\n" +
                "Content-Type: text/plain; charset=utf-8\r\n" +
                $"Content-Length: {payload.Length}\r\n" +
                "Connection: close\r\n\r\n";

            await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
            await stream.WriteAsync(payload);
            await stream.FlushAsync();
        }

        private static async Task<byte[]?> ReadHeaderAsync(Stream stream)
        {
            List<byte> buffer = [];
            byte[] one = new byte[1];

            while (buffer.Count < MaxHeaderBytes)
            {
                int read = await stream.ReadAsync(one);
                if (read == 0)
                    return buffer.Count == 0 ? null : buffer.ToArray();

                buffer.Add(one[0]);

                int count = buffer.Count;
                if (count >= 4 &&
                    buffer[count - 4] == (byte)'\r' && buffer[count - 3] == (byte)'\n' &&
                    buffer[count - 2] == (byte)'\r' && buffer[count - 1] == (byte)'\n')
                    return buffer.ToArray();
            }

            return buffer.ToArray();
        }

        private static List<(string Name, string Value)> ParseHeaders(string[] lines)
        {
            List<(string, string)> headers = [];

            for (int i = 1; i < lines.Length; i++)
            {
                if (lines[i].Length == 0)
                    break;

                int colon = lines[i].IndexOf(':');
                if (colon <= 0)
                    continue;

                headers.Add((lines[i][..colon].Trim(), lines[i][(colon + 1)..].Trim()));
            }

            return headers;
        }

        private static string DescribeBridge(string path, Uri? host)
        {
            if (path.StartsWith("/_bridge/ping", StringComparison.Ordinal))
                return "ok";

            return RewriteConfigBody(SampleConfig, "/client/config/x/y/4.9.1/android/config.tab", AscNetOrigin);
        }

        internal static bool IsConfigTab(string path) =>
            path.EndsWith("/config.tab", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Gate calls (<c>/api/Login/Login</c>, <c>/api/Login/Login-cn</c>) are answered by our own server, so the
        /// client lands on the local gate whether or not it adopted the rewritten server list.
        /// </summary>
        internal static bool IsGatePath(string path) =>
            path.StartsWith("/api/Login/Login", StringComparison.OrdinalIgnoreCase);

        private static async Task ServeGateAsync(Stream stream, string target)
        {
            string query = target.Contains('?') ? target[target.IndexOf('?')..] : string.Empty;

            using HttpResponseMessage response = await http.GetAsync($"{AscNetOrigin}{GatePath}{query}");
            byte[] payload = await response.Content.ReadAsByteArrayAsync();

            StringBuilder head = new();
            head.Append("HTTP/1.1 ").Append((int)response.StatusCode).Append(" OK\r\n");
            head.Append("Content-Type: ")
                .Append(response.Content.Headers.ContentType?.ToString() ?? "application/json")
                .Append("\r\n");
            head.Append("Content-Length: ").Append(payload.Length).Append("\r\n");
            head.Append("Connection: close\r\n\r\n");

            await stream.WriteAsync(Encoding.Latin1.GetBytes(head.ToString()));
            await stream.WriteAsync(payload);
            await stream.FlushAsync();
        }

        /// <summary>Paths the AscNet SDK/HTTP server implements; everything else goes to the real host.</summary>
        internal static bool IsAscNetPath(string path) =>
            path.StartsWith("/sdkcom/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/pro/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/gm/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/matrix/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/launch/", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/feedback", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Rewrites <c>ServerListStr*</c> / <c>ChannelServerListStr*</c> rows to this device and pins
        /// <c>ApplicationVersion*</c> to the build the client asked for. Mirrors <c>proxy.py</c>.
        /// </summary>
        internal static string RewriteConfigBody(string body, string path, string targetOrigin)
        {
            string? applicationVersion = ApplicationVersionOf(path);
            List<string> lines = [];
            string? serverListValue = null;
            bool hasChannelList = false;

            foreach (string line in body.Replace("\r\n", "\n").Split('\n'))
            {
                string[] columns = line.Split('\t');
                if (columns.Length < 3)
                {
                    lines.Add(line);
                    continue;
                }

                string key = columns[0];
                string ending = columns[2].EndsWith('\r') ? "\r" : string.Empty;

                if (key.StartsWith("ChannelServerListStr", StringComparison.Ordinal))
                    hasChannelList = true;

                if (key.StartsWith("ServerListStr", StringComparison.Ordinal) ||
                    key.StartsWith("ChannelServerListStr", StringComparison.Ordinal))
                {
                    string rewritten = RewriteLoginUrl(columns[2].TrimEnd('\r'), targetOrigin);
                    columns[2] = rewritten + ending;

                    if (key.StartsWith("ServerListStr", StringComparison.Ordinal))
                        serverListValue = rewritten;
                }
                else if (key.StartsWith("ApplicationVersion", StringComparison.Ordinal) && applicationVersion is not null)
                {
                    columns[2] = applicationVersion + ending;
                }

                lines.Add(string.Join('\t', columns));
            }

            // The Android CN build looks the channel list up as well; the retail file only carries
            // ServerListStr, so mirror it (proxy.py has the same effect through the PC client's rows).
            if (!hasChannelList && serverListValue is not null && lines.Count > 0 && !lines[^1].EndsWith('\n'))
            {
                if (lines[^1].Length > 0)
                    lines.Add($"ChannelServerListStr\tstring\t{serverListValue}");
            }

            return string.Join('\n', lines);
        }

        /// <summary>
        /// Entries are <c>|</c>-separated <c>label#url</c> / <c>default#label#url</c> lists whose URLs may be
        /// <c>;</c>-separated: labels and metadata stay, every URL origin becomes the local server.
        /// </summary>
        /// <summary>CN gates live on the isolated <c>Login-cn</c> route, exactly as proxy.py pins it.</summary>
        internal const string GatePath = "/api/Login/Login-cn";

        internal static string RewriteLoginUrl(string value, string targetOrigin)
        {
            List<string> entries = [];

            foreach (string entry in value.Split('|'))
            {
                int split = entry.LastIndexOf('#');
                if (split < 0)
                {
                    entries.Add(entry);
                    continue;
                }

                string head = entry[..split];
                List<string> urls = [];

                foreach (string url in entry[(split + 1)..].Split(';'))
                {
                    if (Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed) && parsed.Host.Length > 0)
                        urls.Add(targetOrigin + GatePath);
                    else
                        urls.Add(url);
                }

                entries.Add(head + "#" + string.Join(';', urls));
            }

            return string.Join('|', entries);
        }

        /// <summary>Version segment of <c>/prod/client/config/&lt;cdnKey&gt;/&lt;package&gt;/&lt;version&gt;/android/config.tab</c>.</summary>
        internal static string? ApplicationVersionOf(string path)
        {
            string[] segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < segments.Length - 1; i++)
            {
                if (segments[i] == "config" && i + 3 < segments.Length)
                {
                    string candidate = segments[i + 3];
                    if (candidate.Count(c => c == '.') >= 1 && candidate.All(c => char.IsDigit(c) || c == '.'))
                        return candidate;
                }
            }

            return null;
        }

        private const string SampleConfig =
            "Key\tType\tValue\tComment\r\n" +
            "ServerListStr_4.9.1\tString\t星火服#http://prod-cdn.example.com/api/Login/Login-cn|渠道#https://other.example.com/login|third\t\n" +
            "ChannelServerListStr_4.9.1\tString\tdefault#星火服#http://prod-cdn.example.com/api/Login/Login-cn;https://b.example.com/x?y=1\t\n" +
            "ApplicationVersion_18_4.9.1\tString\t4.9.9\t\n" +
            "Unrelated\tString\tkeep-me\t\n";
    }
}
