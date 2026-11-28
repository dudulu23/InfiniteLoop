using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Events;
using AscNet.GameServer;
using AscNet.GameServer.Handlers;
using AscNet.GameServer.Commands;
using AscNet.Common.Database;
using AscNet.Logging;

namespace AscNet
{
    internal class Program
    {
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--shutdown-local-mongo")
                return ShutdownLocalMongo(args);

            UseResourceWorkingDirectory();

            // TODO: Add LogLevel parsing from appsettings file
            LoggerFactory.InitializeLogger(new Logger(typeof(Program), LogLevel.DEBUG, LogLevel.DEBUG));
            LoggerFactory.Info("Starting...", memberName: "");

            // A crash inside a background task previously ended the process with exit code 1 and no stack in either log.
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                LoggerFactory.Error($"Unhandled exception: {e.ExceptionObject}", memberName: "");
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                LoggerFactory.Error($"Unobserved task exception: {e.Exception}", memberName: "");
                e.SetObserved();
            };

            // One-shot tool: copy an existing MongoDB save into the SQLite backend and exit.
            // Run it with the MongoDB server up; the target file is written verbatim (see --replace).
            if (args.Length > 1 && args[0] == "--migrate-to-sqlite")
                return MigrateToSqlite(args);

            // One-shot tool: print how much is in the MongoDB save, so a host can warn
            // "the local SQLite file is not that save" before starting on the wrong data.
            if (args.Length > 0 && args[0] == "--mongo-summary")
                return MongoSummary();

            EnsureIndexesReady();
            PacketFactory.LoadPacketHandlers();
            CommandFactory.LoadCommands();
            // Warm the item table used by the first shop purchase; otherwise the first buy pays
            // the lazy table load on top of the transaction.
            _ = AscNet.Common.Util.TableReaderV2.Parse<AscNet.Table.V2.share.item.ItemTable>();

            SDKServer.SDKServer.Main(args);
            new Thread(Server.Instance.Start) { IsBackground = true }.Start();

            AppDomain.CurrentDomain.ProcessExit += new EventHandler(KillProtocol);

            if (Environment.GetEnvironmentVariable("ASCNET_MANAGED_STDIN") == "1")
                new Thread(() =>
                {
                    try
                    {
                        while (true)
                        {
                            string? line;
                            try
                            {
                                line = Console.In.ReadLine();
                            }
                            catch (IOException)
                            {
                                return;
                            }
                            if (line == null)
                                return;
                            if (line.Trim().Equals("shutdown", StringComparison.OrdinalIgnoreCase))
                                Environment.Exit(0);
                        }
                    }
                    catch (IOException)
                    {
                        return;
                    }
                }) { IsBackground = true }.Start();

            return 0;
        }

        /// <summary>
        /// <c>AscNet --migrate-to-sqlite &lt;file.db&gt; [--replace]</c>: copies the MongoDB database described by
        /// <c>Configs/config.json</c> into the given SQLite file, then exits without starting any server.
        /// </summary>
        static int MigrateToSqlite(string[] args)
        {
            string target = args[1];
            bool replace = args.Contains("--replace", StringComparer.OrdinalIgnoreCase);
            AscNet.Common.IConfig.IDatabase source = AscNet.Common.Common.config.Database;

            try
            {
                LoggerFactory.Info(
                    $"Migrating MongoDB '{source.Name}' ({source.Host}:{source.Port}) into {target}…", memberName: "");

                IReadOnlyList<AscNet.Common.Storage.Local.MongoToSqliteMigration.CollectionResult> results =
                    AscNet.Common.Storage.Local.MongoToSqliteMigration.Run(
                        source, target, replace,
                        line => LoggerFactory.Info("  " + line, memberName: ""));

                int documents = results.Sum(result => result.Imported);
                LoggerFactory.Info(
                    $"Migration complete: {results.Count} collections, {documents} documents.", memberName: "");
                Console.WriteLine($"OK {results.Count} collections {documents} documents -> {Path.GetFullPath(target)}");
                return 0;
            }
            catch (Exception ex)
            {
                LoggerFactory.Error($"Migration failed: {ex}", memberName: "");
                Console.Error.WriteLine($"FAILED {ex.GetType().Name}: {ex.Message}");
                return 1;
            }
        }

        /// <summary>
        /// <c>AscNet --mongo-summary</c>: one line on stdout, e.g. <c>accounts=6 players=2</c>, then exit.
        /// </summary>
        static int MongoSummary()
        {
            AscNet.Common.IConfig.IDatabase source = AscNet.Common.Common.config.Database;

            try
            {
                MongoDB.Driver.MongoClient client = new(new MongoDB.Driver.MongoClientSettings
                {
                    Server = new MongoDB.Driver.MongoServerAddress(source.Host, source.Port),
                    ServerSelectionTimeout = TimeSpan.FromSeconds(4),
                    ConnectTimeout = TimeSpan.FromSeconds(4)
                });
                MongoDB.Driver.IMongoDatabase database = client.GetDatabase(source.Name);
                database.RunCommand<BsonDocument>(new BsonDocument("ping", 1));

                long accounts = database.GetCollection<BsonDocument>("accounts").CountDocuments(FilterDefinition<BsonDocument>.Empty);
                long players = database.GetCollection<BsonDocument>("players").CountDocuments(FilterDefinition<BsonDocument>.Empty);

                Console.WriteLine($"accounts={accounts} players={players}");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"FAILED {ex.GetType().Name}: {ex.Message}");
                return 1;
            }
        }

        static void EnsureIndexesReady()
        {
            const int attempts = 5;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Player.EnsureIndexes();
                    return;
                }
                catch (Exception ex) when (attempt < attempts && IsTransientMongo(ex))
                {
                    LoggerFactory.Warn($"MongoDB is not ready for index setup (attempt {attempt} of {attempts}): {ex.Message}");
                    Thread.Sleep(TimeSpan.FromMilliseconds(400 * attempt));
                }
            }
        }

        static bool IsTransientMongo(Exception ex)
        {
            for (Exception? current = ex; current != null; current = current.InnerException)
                if (current is MongoConnectionException or TimeoutException or IOException or System.Net.Sockets.SocketException)
                    return true;
            return false;
        }

        static int ShutdownLocalMongo(string[] args)
        {
            if (args.Length != 2 ||
                args[1].Length == 0 ||
                args[1].Any(c => c < '0' || c > '9') ||
                !int.TryParse(args[1], out int port) ||
                port is < 1 or > 65535)
            {
                Console.Error.WriteLine("Usage: AscNet --shutdown-local-mongo <port (1-65535)>");
                return 2;
            }
            bool shutdownSent = false;

            try
            {
                var timeout = TimeSpan.FromSeconds(2);
                var client = new MongoClient(new MongoClientSettings
                {
                    Server = new MongoServerAddress("127.0.0.1", port),
                    DirectConnection = true,
                    ConnectTimeout = timeout,
                    ServerSelectionTimeout = timeout,
                    SocketTimeout = timeout,
                    ClusterConfigurator = cb => cb.Subscribe<CommandStartedEvent>(
                        e => shutdownSent |= e.CommandName == "shutdown"),
                });
                client.GetDatabase("admin").RunCommand<BsonDocument>(
                    new BsonDocument("shutdown", 1));
                return 0;
            }
            catch (MongoConnectionException) when (shutdownSent)
            {
                // mongod normally closes the connection before replying to shutdown.
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Failed to shut down local MongoDB: {ex.Message}");
                return 1;
            }
        }

        static void UseResourceWorkingDirectory()
        {
            if (!File.Exists("Configs/version_config.json") && Directory.Exists("Resources/Configs"))
                Directory.SetCurrentDirectory("Resources");
        }

        static void KillProtocol(object? sender, EventArgs e)
        {
            LoggerFactory.Info("Shutting down...", memberName: "");

            foreach (var session in Server.Instance.Sessions)
            {
                session.Value.SendPush(new ShutdownNotify());
                session.Value.DisconnectProtocol();
            }
        }
    }
}
