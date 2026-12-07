using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Android.Content;
using Android.Content.PM;
using AscNet.Common.Database;
using AscNet.GameServer;
using AscNet.GameServer.Commands;
using AscNet.GameServer.Handlers;
using AscNet.Logging;
using Microsoft.Data.Sqlite;

namespace AscNet.LocalServer
{
    /// <summary>
    /// Runs the AscNet server inside the app process: unpack the packaged resources, point the server at the
    /// local SQLite backend, then start Kestrel (SDK/HTTP on 8080) and the TCP game listener on 2335.
    /// </summary>
    /// <remarks>
    /// The server itself is the desktop build's code; only the host differs. Data lives under
    /// <c>files/server/Resources</c> (so a later update can replace files without repacking the APK) and the save
    /// is <c>files/server/asc_net.db</c>; the config is generated at <c>files/server/ascnet-config.json</c> and
    /// handed to the server through <c>ASCNET_CONFIG</c>.
    /// <para>
    /// <see cref="Status"/> is polled by the UI so a slow first start (resource unpack) shows real progress
    /// instead of a frozen button.
    /// </para>
    /// </remarks>
    public static class ServerHost
    {
        public const int GamePort = 2335;
        public const int HttpPort = 8080;

        private const string ResourceBundleAsset = "ascnet-resources.zip";

        private static readonly object Gate = new();
        private static readonly Logger log = new(typeof(ServerHost), nameof(ServerHost), LogLevel.INFO, LogLevel.DEBUG);

        private static bool started;

        // One-time components: Kestrel and the bridge have no stop handle, so a restart must not bind them again.
        private static bool dataLoaded;
        private static bool httpStarted;
        private static bool bridgeStarted;
        private static bool gameStarted;

        public static string Status { get; private set; } = "未启动";

        public static bool Starting { get; private set; }

        public static bool Ready { get; private set; }

        public static string Root(Context context) => Path.Combine(context.FilesDir!.AbsolutePath, "server");

        /// <summary>
        /// Live port probe. The UI shows this instead of trusting <see cref="Status"/>: after a process restart the
        /// static string can say "未启动" while the ports are up (or the reverse), which looked like a missing
        /// status readout.
        /// </summary>
        public static (bool Tcp, bool Http, bool Bridge) Probe(int timeoutMs = 250) =>
            (ProbePort(GamePort, timeoutMs), ProbePort(HttpPort, timeoutMs), ProbePort(ClientBridge.Port, timeoutMs));

        private static bool ProbePort(int port, int timeoutMs)
        {
            try
            {
                using TcpClient client = new();
                return client.ConnectAsync(IPAddress.Loopback, port).Wait(timeoutMs) && client.Connected;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Public save folder: <c>/sdcard/Download/acsNet存档</c>.</summary>
        public const string SaveFolderName = "acsNet存档";

        private static string? databasePath;

        /// <summary>
        /// Where the save lives: the public Downloads folder, so a file manager or <c>adb pull</c> can take it
        /// without root. Writing there needs "all files access" (MANAGE_EXTERNAL_STORAGE) on Android 11+.
        /// </summary>
        public static string SaveDirectory(Context context)
        {
#pragma warning disable CA1422 // ExternalStorageDirectory is obsolete, but still the only public-path source
            string? external = Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath;
#pragma warning restore CA1422
            return string.IsNullOrEmpty(external)
                ? Path.Combine(context.FilesDir!.AbsolutePath, "server")
                : Path.Combine(external, "Download", SaveFolderName);
        }

        /// <summary>True when the public save folder is writable right now (i.e. the save really sits in 下载).</summary>
        public static bool HasSaveAccess(Context context) => EnsureWritable(SaveDirectory(context));

        public static string DatabasePath(Context context) =>
            databasePath ?? Path.Combine(SaveDirectory(context), "asc_net.db");

        /// <summary>
        /// Picks the save location for this start: the public folder when writable, otherwise the old private one,
        /// and moves an existing private save over so an update never looks like a lost account list.
        /// </summary>
        private static void ResolveDatabasePath(Context context)
        {
            string legacy = Path.Combine(Root(context), "asc_net.db");
            string preferred = Path.Combine(SaveDirectory(context), "asc_net.db");

            if (!EnsureWritable(Path.GetDirectoryName(preferred)!))
            {
                databasePath = legacy;
                log.Info("Public save folder is not writable; the save stays in the app directory. " +
                         $"Grant \"all files access\" to keep it in Download/{SaveFolderName}");
                return;
            }

            databasePath = preferred;
            log.Info("Save location: " + preferred);
            MigrateSave(legacy, preferred);
        }

        /// <summary>Copies the private save (WAL merged) into the public folder once; the old files stay as a backup.</summary>
        private static void MigrateSave(string legacy, string preferred)
        {
            if (File.Exists(preferred) || !File.Exists(legacy))
                return;

            try
            {
                // The old save may still have data in its WAL; checkpoint first or the copy is silently stale.
                using (SqliteConnection connection = new($"Data Source={legacy}"))
                {
                    connection.Open();
                    using SqliteCommand command = connection.CreateCommand();
                    command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                    command.ExecuteNonQuery();
                }

                File.Copy(legacy, preferred, overwrite: false);
                log.Info($"Existing save migrated from {legacy} to {preferred}");
            }
            catch (Exception ex)
            {
                log.Error($"Save migration failed; the app starts empty at {preferred}", ex);
            }
        }

        /// <summary>Creates the directory and proves it is writable; a FUSE/permission failure returns false.</summary>
        private static bool EnsureWritable(string directory)
        {
            try
            {
                Directory.CreateDirectory(directory);
                string probe = Path.Combine(directory, ".ascnet-write-probe");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Save staged by the UI, applied on the next start (the running server keeps state in memory).</summary>
        private const string PendingImportName = "pending-import.db";

        /// <summary>
        /// Copies the current save next to it (下载/acsNet存档), after merging the WAL so the single file is complete.
        /// Falls back to the app's own external dir when the public folder is not writable.
        /// </summary>
        public static string ExportSave(Context context)
        {
            string database = DatabasePath(context);
            if (!File.Exists(database))
                throw new FileNotFoundException("还没有存档文件", database);

            using (SqliteConnection connection = new($"Data Source={database}"))
            {
                connection.Open();
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                command.ExecuteNonQuery();
            }

            string publicDirectory = SaveDirectory(context);
            string directory = EnsureWritable(publicDirectory)
                ? publicDirectory
                : context.GetExternalFilesDir("saves")?.AbsolutePath
                  ?? Path.Combine(context.FilesDir!.AbsolutePath, "saves");
            Directory.CreateDirectory(directory);

            string target = Path.Combine(directory, $"asc_net-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            File.Copy(database, target, overwrite: true);
            log.Info($"Save exported to {target}");
            return target;
        }

        /// <summary>Stages a picked save file; <see cref="Prepare"/> swaps it in on the next start.</summary>
        public static void StageSaveImport(Context context, Stream source)
        {
            string root = Root(context);
            Directory.CreateDirectory(root);

            string pending = Path.Combine(root, PendingImportName);
            using (FileStream output = File.Create(pending))
                source.CopyTo(output);

            log.Info($"Save import staged at {pending}");
        }

        /// <summary>
        /// Replaces the live save with a staged one. Runs before anything opens the database, because the SQLite
        /// backend caches documents in memory and swapping the file underneath it would mix two saves.
        /// </summary>
        private static void ApplyPendingImport(Context context)
        {
            string pending = Path.Combine(Root(context), PendingImportName);
            if (!File.Exists(pending))
                return;

            string database = DatabasePath(context);

            // Copy (not move) into the save folder first: the staged file is in /data and the save may be on
            // /sdcard, where a cross-device rename fails. Landing on a sibling temp file means a failed copy
            // leaves the current save untouched instead of deleting it first.
            string incoming = database + ".importing";
            File.Copy(pending, incoming, overwrite: true);

            foreach (string suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                string path = database + suffix;
                if (File.Exists(path))
                    File.Delete(path);
            }

            File.Move(incoming, database);
            File.Delete(pending);
            log.Info($"Imported save from {pending} into {database}");
        }

        public static void Start(Context context)
        {
            lock (Gate)
            {
                if (started)
                {
                    Status = Ready ? $"运行中：TCP {GamePort} / HTTP {HttpPort}" : "启动中…";
                    return;
                }

                Starting = true;
                started = true;

                try
                {
                    Status = "检查资源…";
                    Prepare(context);

                    LoggerFactory.InitializeLogger(new Logger(typeof(ServerHost), LogLevel.INFO, LogLevel.DEBUG));
                    LoggerFactory.Info("AscNet Android host starting...", memberName: "");

                    Status = "准备数据与请求处理器…";
                    if (!dataLoaded)
                    {
                        Player.EnsureIndexes();
                        PacketFactory.LoadPacketHandlers();
                        CommandFactory.LoadCommands();
                        dataLoaded = true;
                    }

                    Status = "启动 HTTP 服务 (8080)…";
                    string root = Root(context);
                    if (!httpStarted)
                    {
                        SDKServer.SDKServer.Main(["--urls", $"http://0.0.0.0:{HttpPort}"]);
                        httpStarted = true;
                    }

                    Status = "启动游戏端口 (2335)…";
                    if (!gameStarted)
                    {
                        new Thread(Server.Instance.Start) { IsBackground = true }.Start();
                        gameStarted = true;
                    }

                    Status = $"启动客户端桥 ({ClientBridge.Port})…";
                    if (!bridgeStarted)
                    {
                        ClientBridge.Start(root);
                        bridgeStarted = true;
                    }

                    Status = "等待端口就绪…";
                    bool tcp = WaitForPort(GamePort, 15);
                    bool http = WaitForPort(HttpPort, 5);

                    Ready = tcp && http;
                    Status = Ready
                        ? $"运行中：TCP {GamePort} / HTTP {HttpPort}"
                        : $"部分端口未就绪（TCP {GamePort} {tcp} / HTTP {HttpPort} {http}），详见日志";

                    log.Info(Status);
                }
                catch (Exception ex)
                {
                    started = false;
                    Status = "启动失败：" + ex.Message;
                    throw;
                }
                finally
                {
                    Starting = false;
                }
            }
        }

        /// <summary>
        /// Stops the game TCP listener and resets the state so the next <see cref="Start"/> binds it again.
        /// Kestrel and the client bridge stay up: they hold no per-session state and port 8080 cannot be rebound
        /// once Kestrel has run, so only the listener the client connects to is taken down.
        /// </summary>
        public static void Stop()
        {
            lock (Gate)
            {
                started = false;
                Starting = false;
                Ready = false;
                Status = "已停止";

                if (!gameStarted)
                    return;

                gameStarted = false;
            }

            try
            {
                Server.Instance.Stop();
            }
            catch (Exception ex)
            {
                log.Warn("Server stop failed: " + ex.Message);
            }
        }

        /// <summary>Unpacks the packaged resources when the APK changed, then writes the server config.</summary>
        public static void Prepare(Context context)
        {
            string root = Root(context);
            Directory.CreateDirectory(root);

            // Decide where the save lives (下载/acsNet存档) before anything opens or imports a database.
            ResolveDatabasePath(context);

            // Point the server at our config and working directory BEFORE any server type is touched: Common reads
            // ASCNET_CONFIG from its static constructor and caches the backend for the process lifetime, so anything
            // that reaches a server type first (Server's constructor reads Common.config.GameServer.Port) would pin
            // it to the default Configs/config.json save and fail to start.
            Directory.SetCurrentDirectory(root);
            Environment.SetEnvironmentVariable("ASCNET_CONFIG", WriteConfig(context));

            // A save picked in the UI replaces the current one before anything opens the database.
            ApplyPendingImport(context);

            string marker = Path.Combine(root, "resources.version");
            // The install itself identifies the bundle: VersionName is fixed across repacks, so a same-version
            // reinstall would keep the previous Resources on disk, while LastUpdateTime changes on every install.
            PackageInfo package = context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!;
            string expected = $"{package.VersionName ?? "0"}|{package.LastUpdateTime}";
            bool needsCopy = !File.Exists(marker) || File.ReadAllText(marker).Trim() != expected;

            if (needsCopy)
            {
                Status = "解包资源…";
                log.Info("Unpacking packaged resources into " + root);
                UnpackResources(context, Path.Combine(root, "Resources"));
                File.WriteAllText(marker, expected);
            }

            // The server reads its catalogues as ./Configs/... (on desktop that folder sits next to the exe).
            // Mirroring Resources/Configs next to the data root is what makes those relative reads resolve here;
            // without it the first LoginRequest dies with DirectoryNotFoundException on default_items.json.
            string bundledConfigs = Path.Combine(root, "Resources", "Configs");
            if (Directory.Exists(bundledConfigs))
                MirrorDirectory(bundledConfigs, Path.Combine(root, "Configs"), overwrite: needsCopy);

            CopyCertificates(context, Path.Combine(root, "certs"));
        }

        private static void UnpackResources(Context context, string target)
        {
            // One bundle (a single asset stream) instead of 1400+ per-file JNI calls; measured roughly 3x faster.
            string? bundle = context.Assets!.List(string.Empty)?.FirstOrDefault(name => name == ResourceBundleAsset);

            if (bundle is null)
            {
                CopyAssets(context, "Resources", target);
                return;
            }

            string cached = Path.Combine(context.CacheDir!.AbsolutePath, ResourceBundleAsset);
            Status = "读取资源包…";
            using (Stream? input = context.Assets.Open(ResourceBundleAsset))
            using (FileStream output = File.Create(cached))
            {
                input!.CopyTo(output);
            }

            using (ZipArchive archive = ZipFile.OpenRead(cached))
            {
                int total = archive.Entries.Count;
                int done = 0;

                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                        continue;   // directory entry

                    string destination = Path.Combine(target, entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    entry.ExtractToFile(destination, overwrite: true);

                    if (++done % 100 == 0)
                        Status = $"解包资源 {done}/{total}";
                }

                Status = $"解包完成（{total} 个文件）";
            }

            try
            {
                File.Delete(cached);
            }
            catch (IOException)
            {
                // Cache copy is cleaned by the system later; not worth failing startup.
            }
        }

        /// <summary>Copies a directory tree, skipping existing files unless <paramref name="overwrite"/> is set.</summary>
        private static void MirrorDirectory(string source, string target, bool overwrite)
        {
            Directory.CreateDirectory(target);

            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

                if (!overwrite && File.Exists(destination))
                    continue;

                File.Copy(file, destination, overwrite: true);
            }
        }

        /// <summary>Copies the bundled MITM CA/leaf next to the server data so the bridge can load them.</summary>
        private static void CopyCertificates(Context context, string target)
        {
            string[] entries = context.Assets!.List("certs") ?? [];
            if (entries.Length == 0)
                return;

            Directory.CreateDirectory(target);

            foreach (string entry in entries)
            {
                string source = "certs/" + entry;
                if (context.Assets.List(source) is { Length: > 0 })
                    continue;      // certificates are a flat directory

                using Stream? input = context.Assets.Open(source);
                if (input is null)
                    continue;

                using FileStream output = File.Create(Path.Combine(target, entry));
                input.CopyTo(output);
            }

            log.Info($"MITM certificates copied to {target}");
        }

        private static bool WaitForPort(int port, int seconds)
        {
            DateTime deadline = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    using TcpClient client = new();
                    client.Connect("127.0.0.1", port);
                    return true;
                }
                catch (SocketException)
                {
                    Thread.Sleep(200);
                }
            }

            return false;
        }

        private static string WriteConfig(Context context)
        {
            string root = Root(context);
            string path = Path.Combine(root, "ascnet-config.json");

            var config = new
            {
                SkipCommonGuides = false,
                // Info keeps logcat quiet enough that startup is not dominated by console I/O.
                VerboseLevel = "Normal",
                // 127.0.0.1 keeps the whole loop on this device; a LAN client would need this machine's address.
                GameServer = new { Host = "127.0.0.1", Port = GamePort },
                Database = new
                {
                    Name = "asc_net",
                    Path = DatabasePath(context)
                }
            };

            File.WriteAllText(path, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
            return path;
        }

        /// <summary>Recursively copies an APK asset directory to disk (fallback when no bundle is packaged).</summary>
        private static void CopyAssets(Context context, string assetPath, string targetPath)
        {
            string[] entries = context.Assets!.List(assetPath) ?? [];
            Directory.CreateDirectory(targetPath);

            foreach (string entry in entries)
            {
                string source = assetPath + "/" + entry;
                string target = Path.Combine(targetPath, entry);

                if (context.Assets.List(source) is { Length: > 0 })
                {
                    CopyAssets(context, source, target);
                    continue;
                }

                using Stream? input = context.Assets.Open(source);
                if (input is null)
                    continue;

                using FileStream output = File.Create(target);
                input.CopyTo(output);
            }
        }
    }
}
