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
