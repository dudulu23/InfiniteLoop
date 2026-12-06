using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using MongoDB.Driver;
using AscNet.GameServer;
using AscNet.GameServer.Handlers;
using AscNet.GameServer.Commands;
using AscNet.Common.Database;
using AscNet.Logging;

namespace AscNet
{
    internal class Program
    {
        private static int shutdownStarted;
        private static PosixSignalRegistration? sigTermRegistration;
        private static TcpListener? accountMaintenanceGuard;

        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--android-check-account-deletions")
                return CheckAndroidAccountDeletions();
            if (args.Length > 0 && args[0] == "--android-create-account")
                return CreateAndroidAccount(args);

            if (Environment.GetEnvironmentVariable("ASCNET_ANDROID_LOCAL_MODE") == "1")
            {
                accountMaintenanceGuard = new TcpListener(IPAddress.Loopback, 18085);
                try
                {
                    accountMaintenanceGuard.ExclusiveAddressUse = true;
                    accountMaintenanceGuard.Start();
                }
                catch (SocketException ex)
                {
                    Console.Error.WriteLine($"Cannot reserve Android account maintenance port: {ex.Message}");
                    return 1;
                }
            }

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

            Player.EnsureIndexes();
            PacketFactory.LoadPacketHandlers();
            CommandFactory.LoadCommands();
            // Warm the item table used by the first shop purchase; otherwise the first buy pays
            // the lazy table load on top of the transaction.
            _ = AscNet.Common.Util.TableReaderV2.Parse<AscNet.Table.V2.share.item.ItemTable>();

            SDKServer.SDKServer.Main(args);
            new Thread(Server.Instance.Start) { IsBackground = true }.Start();

            RegisterShutdownHandlers();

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
                                InitiateShutdown(exitProcess: true);
                        }
                    }
                    catch (IOException)
                    {
                        return;
                    }
                }) { IsBackground = true }.Start();

            return 0;
        }

        private static int CheckAndroidAccountDeletions()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASCNET_ANDROID_MONGO_PASSWORD_FILE")))
                return 2;
            try
            {
                UseResourceWorkingDirectory();
                return Account.collection.Find(account => account.DeletionPending).Limit(1).Any() ? 10 : 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Pending account deletion lookup failed ({error.GetType().Name}).");
                return 1;
            }
        }

        private static int CreateAndroidAccount(string[] args)
        {
            if (args.Length != 2 || string.IsNullOrWhiteSpace(args[1]) || args[1].Any(char.IsControl)
                || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASCNET_ANDROID_MONGO_PASSWORD_FILE")))
                return 2;
            try
            {
                UseResourceWorkingDirectory();
                string random = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
                Account.Create(args[1].Trim(), random);
                return 0;
            }
            catch (ArgumentException)
            {
                return 3;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Android account creation failed ({error.GetType().Name}).");
                return 1;
            }
        }

        private static void RegisterShutdownHandlers()
        {
            AppDomain.CurrentDomain.ProcessExit += (_, _) => InitiateShutdown(exitProcess: false);
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                InitiateShutdown(exitProcess: true);
            };
            try
            {
                sigTermRegistration = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
                {
                    context.Cancel = true;
                    InitiateShutdown(exitProcess: true);
                });
            }
            catch (PlatformNotSupportedException)
            {
            }
        }

        private static void InitiateShutdown(bool exitProcess)
        {
            if (Interlocked.Exchange(ref shutdownStarted, 1) == 0)
            {
                LoggerFactory.Info("Shutting down...", memberName: "");
                NotifySessionsOfShutdown();
                Server.Instance.Stop();
            }

            if (exitProcess)
                Environment.Exit(0);
        }

        // Local behaviour: tell connected clients the server is going away before the sockets are closed,
        // so the client shows the maintenance notice instead of a dropped connection.
        private static void NotifySessionsOfShutdown()
        {
            foreach (var session in Server.Instance.Sessions)
            {
                session.Value.SendPush(new ShutdownNotify());
                session.Value.DisconnectProtocol();
            }
        }

        static void UseResourceWorkingDirectory()
        {
            if (!File.Exists("Configs/version_config.json") && Directory.Exists("Resources/Configs"))
                Directory.SetCurrentDirectory("Resources");
        }
    }
}
