using AscNet.Logging;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;

namespace AscNet.Common.Storage.Local
{
    /// <summary>
    /// Index declarations for the local backend. Documents live in memory, so an index is documentation plus a
    /// duplicate-detection note: a unique constraint is reported once instead of being silently dropped.
    /// </summary>
    internal sealed class LocalIndexManager<TDocument> : MongoIndexManagerBase<TDocument>
    {
        private static readonly Logger log = new(typeof(LocalIndexManager<TDocument>), nameof(LocalIndexManager<TDocument>), LogLevel.WARN, LogLevel.WARN);

        private readonly List<BsonDocument> declared = [];
        private readonly Func<int> documentCount;
        private bool uniqueWarningLogged;

        public LocalIndexManager(CollectionNamespace collectionNamespace, Func<int> documentCount)
        {
            CollectionNamespace = collectionNamespace;
            this.documentCount = documentCount;
        }

        public override CollectionNamespace CollectionNamespace { get; }

        public override IBsonSerializer<TDocument> DocumentSerializer => BsonSerializer.LookupSerializer<TDocument>();

        public override MongoCollectionSettings Settings => new();

        public override Task<string> CreateOneAsync(
            CreateIndexModel<TDocument> model,
            CreateOneIndexOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CreateManyAsync([model], null, cancellationToken).GetAwaiter().GetResult();
            return Task.FromResult(model.Options?.Name ?? "<unnamed>");
        }

        public override Task<IEnumerable<string>> CreateManyAsync(
            IEnumerable<CreateIndexModel<TDocument>> models,
            CreateManyIndexesOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            List<string> names = [];

            foreach (CreateIndexModel<TDocument> model in models)
            {
                string name = model.Options?.Name ?? $"index_{declared.Count}";
                BsonDocument keys = model.Keys.Render(
                    BsonSerializer.LookupSerializer<TDocument>(), BsonSerializer.SerializerRegistry);

                declared.Add(new BsonDocument { { "name", name }, { "key", keys } });
                names.Add(name);

                if (model.Options?.Unique == true && !uniqueWarningLogged)
                {
                    uniqueWarningLogged = true;
                    log.Warn($"Unique index '{name}' on '{CollectionNamespace}' is not enforced by the local store; duplicates are allowed.");
                }
            }

            return Task.FromResult<IEnumerable<string>>(names);
        }

        // The driver's base class leaves the synchronous entry points unimplemented, so they are forwarded here.
        public override IEnumerable<string> CreateMany(IEnumerable<CreateIndexModel<TDocument>> models, CreateManyIndexesOptions? options = null, CancellationToken cancellationToken = default) =>
            CreateManyAsync(models, options, cancellationToken).GetAwaiter().GetResult();

        public override IEnumerable<string> CreateMany(IEnumerable<CreateIndexModel<TDocument>> models, CancellationToken cancellationToken = default) =>
            CreateMany(models, null, cancellationToken);

        public override string CreateOne(CreateIndexModel<TDocument> model, CreateOneIndexOptions? options = null, CancellationToken cancellationToken = default) =>
            CreateOneAsync(model, options, cancellationToken).GetAwaiter().GetResult();

        [Obsolete("MongoDB legacy overload; use CreateOne(CreateIndexModel).")]
        public override string CreateOne(IndexKeysDefinition<TDocument> keys, CreateIndexOptions? options = null, CancellationToken cancellationToken = default) =>
            CreateOne(new CreateIndexModel<TDocument>(keys, options), null, cancellationToken);

        public override void DropOne(string name, CancellationToken cancellationToken = default) =>
            DropOneAsync(name, cancellationToken).GetAwaiter().GetResult();

        public override void DropOne(string name, DropIndexOptions? options = null, CancellationToken cancellationToken = default) =>
            DropOne(name, cancellationToken);

        public override void DropAll(CancellationToken cancellationToken = default) =>
            DropAllAsync(cancellationToken).GetAwaiter().GetResult();

        public override void DropAll(DropIndexOptions? options, CancellationToken cancellationToken = default) =>
            DropAll(cancellationToken);

        public override IAsyncCursor<BsonDocument> List(ListIndexesOptions? options = null, CancellationToken cancellationToken = default) =>
            ListAsync(cancellationToken).GetAwaiter().GetResult();

        public override IAsyncCursor<BsonDocument> List(CancellationToken cancellationToken = default) =>
            List((ListIndexesOptions?)null, cancellationToken);

        public override Task DropOneAsync(string name, CancellationToken cancellationToken = default)
        {
            declared.RemoveAll(document => document.TryGetValue("name", out BsonValue value) && value.IsString && value.AsString == name);
            return Task.CompletedTask;
        }

        public override Task DropAllAsync(CancellationToken cancellationToken = default)
        {
            declared.Clear();
            return Task.CompletedTask;
        }

        public override Task<IAsyncCursor<BsonDocument>> ListAsync(CancellationToken cancellationToken = default)
        {
            // Mongo always reports the _id index; Guild's cleanup pass looks names up and finds neither legacy index.
            List<BsonDocument> indexes =
            [
                new BsonDocument { { "name", "_id_" }, { "key", new BsonDocument("_id", 1) } },
                .. declared
            ];

            _ = documentCount;
            return Task.FromResult<IAsyncCursor<BsonDocument>>(new LocalCursor<BsonDocument>(indexes));
        }
    }

    /// <summary>Orders documents by the rendered sort document (dotted paths, multikey aware).</summary>
    internal sealed class LocalSortComparer : IComparer<BsonDocument>
    {
        private readonly List<(string Path, bool Descending)> keys = [];

        public LocalSortComparer(BsonDocument sort)
        {
            foreach (BsonElement element in sort)
                keys.Add((element.Name, element.Value.IsNumeric && element.Value.ToDouble() < 0));
        }

        public int Compare(BsonDocument? left, BsonDocument? right)
        {
            if (left is null || right is null)
                return (left is null ? 1 : 0) - (right is null ? 1 : 0);

            foreach ((string path, bool descending) in keys)
            {
                int result = CompareValues(FirstValue(left, path), FirstValue(right, path));
                if (result != 0)
                    return descending ? -result : result;
            }

            return 0;
        }

        private static BsonValue FirstValue(BsonDocument document, string path)
        {
            List<BsonValue> values = BsonQuery.Resolve(document, path);
            return values.Count > 0 ? values[0] : BsonNull.Value;
        }

        private static int CompareValues(BsonValue left, BsonValue right)
        {
            // Mongo orders missing/null before real values.
            if (left.IsBsonNull || right.IsBsonNull)
                return (left.IsBsonNull ? 0 : 1) - (right.IsBsonNull ? 0 : 1);

            return BsonQuery.CompareValues(left, right);
        }
    }
}
