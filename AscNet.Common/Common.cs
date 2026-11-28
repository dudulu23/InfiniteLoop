using Config.Net;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver;
using AscNet.Common.Database;
using AscNet.Common.Storage;

namespace AscNet.Common
{
    public static class Common
    {
        public static readonly IConfig config;

        /// <summary>
        /// The backend selected by <c>Database.Provider</c>. Held for the process lifetime because the Mongo
        /// provider owns its client (letting it be collected would abort in-flight operations).
        /// </summary>
        public static readonly IDatabaseProvider databaseProvider;

        public static readonly IMongoDatabase db;

        static Common()
        {
            // Hosts that keep their data outside the server directory (the SQLite test panel, the Android app)
            // point ASCNET_CONFIG at their own file instead of editing Configs/config.json.
            string configPath = Environment.GetEnvironmentVariable("ASCNET_CONFIG") is { Length: > 0 } custom
                ? custom
                : "Configs/config.json";
            config = new ConfigurationBuilder<IConfig>().UseJsonFile(configPath).Build();

            // One rule for every persisted AscNet class (Player, MissionProgressState, Character, ...): a renamed/removed field in an old save
            // must not fail deserialization. Registered before any class map is built (first Common.db use).
            ConventionRegistry.Register("AscNetIgnoreExtraElements",
                new ConventionPack { new IgnoreExtraElementsConvention(true) },
                type => type.Namespace?.StartsWith("AscNet", StringComparison.Ordinal) == true);

            // Every persisted model still speaks IMongoDatabase/IMongoCollection<T>; only the backend behind them
            // changes, so a new provider never touches handlers or models.
            databaseProvider = DatabaseProviderFactory.Resolve(config.Database.Provider);
            db = databaseProvider.Open(config.Database);
        }

        /*
        public static void DumpTables()
        {
            IEnumerable<Type> tableTypes = Assembly.GetAssembly(typeof(Table.V2.client.activity.ActivityGroupTable))!.GetTypes().Where(t => typeof(ITable).IsAssignableFrom(t));
            string baseSavePath = "/PGR_Data/";

            Console.WriteLine($"Found {tableTypes.Count()} types!");
            foreach (Type type in tableTypes)
            {
                try
                {
                    object? values = typeof(TableReaderV2).GetMethod("Parse")?.MakeGenericMethod(type).Invoke(null, null);
                    if (values is not null)
                    {
                        // this will create the folder on ur drive root sorry
                        string savePath = baseSavePath + string.Join("/", type.FullName!.Split(".").Skip(3));
                        if (!Directory.Exists(Path.GetDirectoryName(savePath)))
                            Directory.CreateDirectory(Path.GetDirectoryName(savePath)!);
                        File.WriteAllText(new string(savePath.Take(savePath.Length - 5).ToArray()) + ".json", JsonConvert.SerializeObject(values, Formatting.Indented));
                        Console.WriteLine(type.FullName);
                    }

                }
                catch (Exception ex)
                {
                    Console.WriteLine($"{type.FullName} failed!, {ex.Message}");
                }
            }
        }
        */
    }

    public class ServerCodeException : Exception
    {
        public int Code { get; set; }

        public ServerCodeException(string message, int code)
            : base(message)
        {
            Code = code;
        }
    }
}
