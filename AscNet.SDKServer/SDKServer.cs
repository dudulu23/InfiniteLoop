using AscNet.Logging;

namespace AscNet.SDKServer
{
    public class SDKServer
    {
        public static readonly Logger log = new(typeof(SDKServer), Logging.LogLevel.DEBUG, Logging.LogLevel.DEBUG);

        public static void Main(string[] args)
        {
            log.LogLevelColor[Logging.LogLevel.INFO] = ConsoleColor.Blue;
            var builder = WebApplication.CreateBuilder(args);

            // Disables default logger
            builder.Logging.ClearProviders();

            // The SDK abandons login/auto.lg after about 1.5 s, and a cold process ramps the pool one
            // thread per 500 ms while the first handler blocks on SQLite, so start it wide.
            ThreadPool.GetMinThreads(out int minWorker, out int minIo);
            ThreadPool.SetMinThreads(Math.Max(minWorker, 32), Math.Max(minIo, 32));

            var app = builder.Build();

            foreach (string url in GetUrls(args))
                if (!app.Urls.Contains(url))
                    app.Urls.Add(url);

            if (!app.Urls.Any())
            {
                app.Urls.Add("http://*:80");
                app.Urls.Add("https://*:443");
            }

            IEnumerable<Type> controllers = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(s => s.GetTypes())
                .Where(p => typeof(IRegisterable).IsAssignableFrom(p) && !p.IsInterface)
                .Select(x => x);

            foreach (Type controller in controllers)
            {
                controller.GetMethod(nameof(IRegisterable.Register))!.Invoke(null, new object[] { app });
#if DEBUG
                log.Info($"Registered HTTP controller '{controller.Name}'");
#endif
            }

            app.UseMiddleware<RequestLoggingMiddleware>();

            WarmAccountLookup();

            new Thread(() => app.Run()).Start();
            log.Info($"{nameof(SDKServer)} started in port {string.Join(", ", app.Urls.Select(x => x.Split(':').Last()))}!");

            string[] urls = app.Urls.ToArray();
            new Thread(() => WarmHttpPipeline(urls)) { IsBackground = true }.Start();
        }

        /// <summary>
        /// The first request to a fresh Kestrel process spends about a second in routing, middleware and JSON
        /// setup, which is most of the SDK's ~1.5 s budget for <c>login/auto.lg</c>, so serve <c>/feedback</c>
        /// (a route with no side effects) once the port is up. A raw socket keeps this off Android's HTTP stack,
        /// which refuses cleartext loopback requests.
        /// </summary>
        private static void WarmHttpPipeline(string[] urls)
        {
            string? url = urls.FirstOrDefault(x => x.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
            if (url is null)
                return;

            string authority = url["http://".Length..].TrimEnd('/');
            int colon = authority.LastIndexOf(':');
            string host = colon > 0 ? authority[..colon] : authority;
            string port = colon > 0 ? authority[(colon + 1)..] : "80";

            // Bound wildcard addresses cannot be dialled as-is; the warm-up only needs the local listener.
            if (host is "*" or "+" or "0.0.0.0" or "[::]")
                host = "127.0.0.1";

            if (!int.TryParse(port, out int portNumber))
                return;

            byte[] request = System.Text.Encoding.ASCII.GetBytes(
                $"GET /feedback HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n\r\n");

            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            Exception? lastError = null;
            for (int attempt = 0; attempt < 200; attempt++)
            {
                try
                {
                    using System.Net.Sockets.TcpClient client = new();
                    client.Connect(host, portNumber);
                    using System.Net.Sockets.NetworkStream stream = client.GetStream();
                    stream.Write(request);
                    byte[] buffer = new byte[256];
                    while (stream.Read(buffer) > 0)
                    {
                        // Drain the response so Kestrel finishes the request before the client goes away.
                    }

                    log.Debug($"HTTP pipeline warm-up took {watch.ElapsedMilliseconds} ms");
                    return;
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    Thread.Sleep(100);
                }
            }

            log.Warn($"HTTP pipeline warm-up could not reach {host}:{portNumber}: {lastError?.Message}");
        }

        /// <summary>
        /// The first account lookup of a fresh process costs hundreds of milliseconds to over a second
        /// (driver, JIT and local-store initialisation) and the SDK abandons <c>login/auto.lg</c> instead of
        /// waiting, so pay it here.
        /// </summary>
        private static void WarmAccountLookup()
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            _ = AscNet.Common.Database.Account.FromToken(string.Empty);
            long elapsed = watch.ElapsedMilliseconds;
            if (elapsed > 250)
                log.Info($"Account lookup warm-up took {elapsed} ms");
        }

        private static IEnumerable<string> GetUrls(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--urls" && i + 1 < args.Length)
                    return args[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (args[i].StartsWith("--urls=", StringComparison.Ordinal))
                    return args[i]["--urls=".Length..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }

            return [];
        }

        private class RequestLoggingMiddleware
        {
            private readonly RequestDelegate _next;
            private static readonly PathString[] suppressedRoutes = ["/feedback"];

            public RequestLoggingMiddleware(RequestDelegate next)
            {
                _next = next;
            }

            public async Task Invoke(HttpContext context)
            {
                try
                {
                    await _next(context);
                }
                catch (Exception ex)
                {
                    log.Error($"Request failed: {ex.GetType().Name}");
                    throw;
                }
                finally
                {
                    if (!suppressedRoutes.Any(route => context.Request.Path == route))
                        log.Info($"{context.Response.StatusCode} {context.Request.Method} {context.Request.Path}");
                }
            }
        }
    }

    public interface IRegisterable
    {
        public abstract static void Register(WebApplication app);
    }
}
