using MongoDB.Bson;
using MongoDB.Driver;

namespace AscNet.Common.Storage.Local
{
    /// <summary>
    /// Copies an existing MongoDB save into the local SQLite store, so a player can switch the server to
    /// <c>Database.Provider = "Sqlite"</c> without losing accounts, players or progress.
    /// </summary>
    /// <remarks>
    /// The source is read as raw BSON and written verbatim, so the SQLite copy is byte-for-byte the same document
    /// the Mongo backend served; the keys use the same <c>_id</c> encoding as <see cref="LocalCollection{TDocument}"/>.
    /// This is a one-shot command-line utility: the running server never calls it.
    /// </remarks>
    public static class MongoToSqliteMigration
    {
        public sealed record CollectionResult(string Collection, int Imported, int Skipped);

        /// <summary>
        /// Copies every collection of <paramref name="source"/> (the MongoDB database described by the server
        /// config) into <paramref name="sqlitePath"/>.
        /// </summary>
        /// <param name="replace">When true the target collections are emptied first, so the copy is exact.</param>
        public static IReadOnlyList<CollectionResult> Run(
            IConfig.IDatabase source,
            string sqlitePath,
            bool replace,
            Action<string>? log = null)
        {
            MongoClient client = new(new MongoClientSettings
            {
                Server = new MongoServerAddress(source.Host, source.Port),
                ServerSelectionTimeout = TimeSpan.FromSeconds(5),
                ConnectTimeout = TimeSpan.FromSeconds(5)
            });
            IMongoDatabase database = client.GetDatabase(source.Name);

            // Fail with a clear message when MongoDB is not reachable, instead of an empty "0 collections" copy.
            database.RunCommand<BsonDocument>(new BsonDocument("ping", 1));

            using LocalDocumentStore store = new(sqlitePath);
            if (replace)
            {
                store.DropDatabase(source.Name);
                log?.Invoke($"已清空目标库里 '{source.Name}' 的旧数据");
            }

            List<CollectionResult> results = [];
            List<string> collections = [.. database.ListCollectionNames().ToList().OrderBy(name => name, StringComparer.Ordinal)];

            foreach (string collection in collections)
            {
                int imported = 0;
                int skipped = 0;
                List<(string Key, byte[] Bson)> rows = [];

                using (IAsyncCursor<BsonDocument> cursor = database
                    .GetCollection<BsonDocument>(collection)
                    .FindSync(FilterDefinition<BsonDocument>.Empty))
                {
                    while (cursor.MoveNext())
                    {
                        foreach (BsonDocument document in cursor.Current)
                        {
                            if (!document.TryGetValue("_id", out BsonValue id))
                            {
                                skipped++;
                                continue;
                            }

                            rows.Add((KeyOf(id), document.ToBson()));
                            imported++;
                        }
                    }
                }

                store.UpsertMany($"{source.Name}/{collection}", rows);
                log?.Invoke($"{collection}: {imported} 个文档");
                results.Add(new CollectionResult(collection, imported, skipped));
            }

            return results;
        }

        /// <summary>Same encoding as the local collection uses, so `_id` values stay addressable.</summary>
        private static string KeyOf(BsonValue id) => $"{(int)id.BsonType}:{id}";
    }
}
