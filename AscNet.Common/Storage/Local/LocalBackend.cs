using AscNet.Logging;
using Microsoft.Data.Sqlite;
using MongoDB.Bson;
using MongoDB.Driver;
using MongoDB.Driver.Core.Clusters;

namespace AscNet.Common.Storage.Local
{
    /// <summary>
    /// The storage backend: a single SQLite file instead of a database server.
    /// </summary>
    /// <remarks>
    /// It implements the driver's own <see cref="IMongoClient"/>/<see cref="IMongoDatabase"/>/
    /// <see cref="IMongoCollection{TDocument}"/> surface, so neither the persisted models nor the compatibility
    /// harness needed a change: only the backend behind <see cref="AscNet.Common.Common.db"/> differs.
    /// Documents are held in memory per collection and every write is persisted to SQLite.
    /// </remarks>
    public sealed class SqliteDatabaseProvider
    {
        public IMongoDatabase Open(IConfig.IDatabase options)
        {
            string path = string.IsNullOrWhiteSpace(options.Path) ? "../save/asc_net.db" : options.Path;
            LocalClient client = new(path);
            return client.GetDatabase(options.Name);
        }
    }

    /// <summary>Client over a single SQLite file; a database name is a namespace inside that file.</summary>
    internal sealed class LocalClient : MongoClientBase
    {
        private readonly LocalDocumentStore store;

        // Databases are handed out as one instance per name so their collections (and the documents those cache) stay
        // shared: dropping a database then has to forget the instance, or the next caller would read the stale copy.
        private readonly Dictionary<string, LocalDatabase> databases = new();

        public LocalClient(string path) => store = new LocalDocumentStore(path);

        public override ICluster Cluster => null!;

        public override MongoClientSettings Settings => new();

        public override IMongoDatabase GetDatabase(string name, MongoDatabaseSettings? settings = null)
        {
            lock (databases)
            {
                if (!databases.TryGetValue(name, out LocalDatabase? database))
                {
                    database = new LocalDatabase(name, this, store);
                    databases.Add(name, database);
                }

                return database;
            }
        }

        public override Task DropDatabaseAsync(string name, CancellationToken cancellationToken = default)
        {
            DropDatabase(name, cancellationToken);
            return Task.CompletedTask;
        }

        // The base class only throws NotImplementedException for the synchronous member; harness setup uses it.
        public override void DropDatabase(string name, CancellationToken cancellationToken = default)
        {
            store.DropDatabase(name);
            lock (databases)
            {
                if (databases.Remove(name, out LocalDatabase? dropped))
                    dropped.ForgetCollections();
            }
        }

        public override Task<IAsyncCursor<BsonDocument>> ListDatabasesAsync(CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Local store keeps a single database file; ListDatabases is not available.");
    }

    /// <summary>A database namespace over the shared local store.</summary>
    internal sealed class LocalDatabase : MongoDatabaseBase
    {
        private static readonly Logger log = new(typeof(LocalDatabase), nameof(LocalDatabase), LogLevel.WARN, LogLevel.WARN);

        private readonly LocalDocumentStore store;

        // One instance per (collection name, document type): a collection keeps the documents it loaded in memory, so
        // a second instance over the same store would answer from its own stale copy after another instance wrote.
        private readonly Dictionary<(string Name, Type Document), object> collections = new();

        public LocalDatabase(string name, IMongoClient client, LocalDocumentStore store)
        {
            DatabaseNamespace = new DatabaseNamespace(name);
            Client = client;
            this.store = store;
            log.Info($"Local store opened: {store.Path} (database '{name}')");
        }

        public override IMongoClient Client { get; }

        public override DatabaseNamespace DatabaseNamespace { get; }

        public override MongoDatabaseSettings Settings => new();

        public override IMongoCollection<TDocument> GetCollection<TDocument>(string name, MongoCollectionSettings? settings = null)
        {
            lock (collections)
            {
                (string Name, Type Document) key = (name, typeof(TDocument));
                if (!collections.TryGetValue(key, out object? collection))
                {
                    collection = new LocalCollection<TDocument>(this, name, store);
                    collections.Add(key, collection);
                }

                return (IMongoCollection<TDocument>)collection;
            }
        }

        public override Task CreateCollectionAsync(string name, CreateCollectionOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        /// <summary>Drops the cached collection instances so a later <see cref="GetCollection{TDocument}"/> reloads from the store.</summary>
        internal void ForgetCollections()
        {
            lock (collections)
                collections.Clear();
        }

        public override Task DropCollectionAsync(string name, CancellationToken cancellationToken = default)
        {
            store.DropCollection(DatabaseNamespace.DatabaseName, name);
            lock (collections)
            {
                foreach ((string Name, Type Document) key in collections.Keys.Where(key => key.Name == name).ToList())
                    collections.Remove(key);
            }

            return Task.CompletedTask;
        }

        public override Task<IAsyncCursor<string>> ListCollectionNamesAsync(ListCollectionNamesOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IAsyncCursor<string>>(new LocalCursor<string>(store.CollectionNames(DatabaseNamespace.DatabaseName)));

        public override Task<IAsyncCursor<BsonDocument>> ListCollectionsAsync(ListCollectionsOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IAsyncCursor<BsonDocument>>(new LocalCursor<BsonDocument>(
                store.CollectionNames(DatabaseNamespace.DatabaseName).Select(name => new BsonDocument("name", name)).ToList()));

        public override Task RenameCollectionAsync(string oldName, string newName, RenameCollectionOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Local store does not implement collection rename.");

        public override Task<TResult> RunCommandAsync<TResult>(Command<TResult> command, ReadPreference? readPreference = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Local store does not implement RunCommand.");
    }

    /// <summary>An in-memory cursor over a materialized result set.</summary>
    internal sealed class LocalCursor<TDocument> : IAsyncCursor<TDocument>
    {
        private readonly IReadOnlyList<TDocument> documents;
        private bool moved;

        public LocalCursor(IReadOnlyList<TDocument> documents) => this.documents = documents;

        public IEnumerable<TDocument> Current => moved ? documents : [];

        public bool MoveNext(CancellationToken cancellationToken = default)
        {
            if (moved)
                return false;

            moved = true;
            return documents.Count > 0;
        }

        public Task<bool> MoveNextAsync(CancellationToken cancellationToken = default) => Task.FromResult(MoveNext(cancellationToken));

        public void Dispose()
        {
        }
    }
}
