using AscNet.Common.Database;
using MongoDB.Driver;

namespace AscNet.Common.Storage
{
    /// <summary>
    /// Default backend: a MongoDB server on <c>Database.Host:Database.Port</c>.
    /// Used by the desktop host and by the compatibility harness.
    /// </summary>
    public sealed class MongoDatabaseProvider : IDatabaseProvider
    {
        private MongoClient? client;

        public string Name => "Mongo";

        public IMongoDatabase Open(IConfig.IDatabase options)
        {
            // The client owns the cluster connection pool, so the provider instance (held by Common for the
            // process lifetime) keeps it alive; letting it be collected would abort in-flight operations.
            client = new MongoClient(new MongoClientSettings
            {
                Server = new MongoServerAddress(options.Host, options.Port),
                ServerSelectionTimeout = TimeSpan.FromSeconds(2),
                ClusterConfigurator = MongoCommandMetrics.Configure
                //    Credential = MongoCredential.CreateCredential("admin", config.Database.Username, config.Database.Password)
            });

            return client.GetDatabase(options.Name);
        }
    }
}
