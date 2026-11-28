using Microsoft.Data.Sqlite;

namespace AscNet.Common.Storage.Local
{
    /// <summary>
    /// SQLite persistence for the local backend: one table, one row per stored document, BSON payload.
    /// </summary>
    /// <remarks>
    /// Documents are read once per collection by <see cref="LocalCollection{TDocument}"/> and kept in memory;
    /// every write goes straight to this store inside a transaction so a crash cannot leave a half-written document.
    /// Collections are namespaced as <c>database/collection</c>, which is what keeps one file serving the
    /// per-test databases the compatibility harness creates.
    /// </remarks>
    internal sealed class LocalDocumentStore : IDisposable
    {
        private readonly object gate = new();
        private readonly SqliteConnection connection;

        public LocalDocumentStore(string path)
        {
            Path = path;

            string? directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Shared
            }.ToString());

            connection.Open();

            using SqliteCommand command = connection.CreateCommand();
            command.CommandText =
                "PRAGMA journal_mode=WAL;" +
                "CREATE TABLE IF NOT EXISTS documents (" +
                "collection TEXT NOT NULL," +
                "doc_key TEXT NOT NULL," +
                "bson BLOB NOT NULL," +
                "PRIMARY KEY (collection, doc_key)) WITHOUT ROWID;";
            command.ExecuteNonQuery();
        }

        public string Path { get; }

        public List<(string Key, byte[] Bson)> Load(string collection)
        {
            lock (gate)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT doc_key, bson FROM documents WHERE collection = $collection;";
                command.Parameters.AddWithValue("$collection", collection);

                List<(string, byte[])> rows = [];
                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                    rows.Add((reader.GetString(0), (byte[])reader[1]));

                return rows;
            }
        }

        public void Upsert(string collection, string key, byte[] bson)
        {
            lock (gate)
            {
                using SqliteTransaction transaction = connection.BeginTransaction();
                using SqliteCommand command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    "INSERT INTO documents (collection, doc_key, bson) VALUES ($collection, $key, $bson) " +
                    "ON CONFLICT (collection, doc_key) DO UPDATE SET bson = excluded.bson;";
                command.Parameters.AddWithValue("$collection", collection);
                command.Parameters.AddWithValue("$key", key);
                command.Parameters.AddWithValue("$bson", bson);
                command.ExecuteNonQuery();
                transaction.Commit();
            }
        }

        /// <summary>Writes many documents of one collection in a single transaction (used by the MongoDB import).</summary>
        public void UpsertMany(string collection, IReadOnlyList<(string Key, byte[] Bson)> rows)
        {
            if (rows.Count == 0)
                return;

            lock (gate)
            {
                using SqliteTransaction transaction = connection.BeginTransaction();
                using SqliteCommand command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText =
                    "INSERT INTO documents (collection, doc_key, bson) VALUES ($collection, $key, $bson) " +
                    "ON CONFLICT (collection, doc_key) DO UPDATE SET bson = excluded.bson;";

                SqliteParameter collectionParameter = command.Parameters.Add("$collection", SqliteType.Text);
                SqliteParameter keyParameter = command.Parameters.Add("$key", SqliteType.Text);
                SqliteParameter bsonParameter = command.Parameters.Add("$bson", SqliteType.Blob);
                command.Prepare();

                collectionParameter.Value = collection;
                foreach ((string key, byte[] bson) in rows)
                {
                    keyParameter.Value = key;
                    bsonParameter.Value = bson;
                    command.ExecuteNonQuery();
                }

                transaction.Commit();
            }
        }

        public void Delete(string collection, string key)
        {
            lock (gate)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "DELETE FROM documents WHERE collection = $collection AND doc_key = $key;";
                command.Parameters.AddWithValue("$collection", collection);
                command.Parameters.AddWithValue("$key", key);
                command.ExecuteNonQuery();
            }
        }

        /// <summary>Drops every document of one collection (the local equivalent of DropCollection).</summary>
        public void DropCollection(string database, string collection)
        {
            lock (gate)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "DELETE FROM documents WHERE collection = $collection;";
                command.Parameters.AddWithValue("$collection", $"{database}/{collection}");
                command.ExecuteNonQuery();
            }
        }

        /// <summary>Drops every collection of one database (the local equivalent of DropDatabase).</summary>
        public void DropDatabase(string database)
        {
            lock (gate)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "DELETE FROM documents WHERE collection LIKE $prefix;";
                command.Parameters.AddWithValue("$prefix", database + "/%");
                command.ExecuteNonQuery();
            }
        }

        public IReadOnlyList<string> CollectionNames(string database)
        {
            lock (gate)
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "SELECT DISTINCT collection FROM documents WHERE collection LIKE $prefix;";
                command.Parameters.AddWithValue("$prefix", database + "/%");

                List<string> names = [];
                using SqliteDataReader reader = command.ExecuteReader();
                while (reader.Read())
                    names.Add(reader.GetString(0)[(database.Length + 1)..]);

                return names;
            }
        }

        public void Dispose()
        {
            lock (gate)
                connection.Dispose();
        }
    }
}
