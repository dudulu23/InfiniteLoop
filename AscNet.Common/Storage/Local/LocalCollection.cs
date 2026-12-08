using AscNet.Logging;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using MongoDB.Driver.Linq;
using MongoDB.Driver.Search;

namespace AscNet.Common.Storage.Local
{
    /// <summary>
    /// One collection of the local backend: documents are kept in memory and every write is persisted to SQLite.
    /// </summary>
    /// <remarks>
    /// Filters, updates and sorts arrive as the driver's own <see cref="FilterDefinition{TDocument}"/> /
    /// <see cref="UpdateDefinition{TDocument}"/> / <see cref="SortDefinition{TDocument}"/>, which are rendered to
    /// BSON and interpreted here (<see cref="BsonQuery"/>, <see cref="BsonUpdate"/>). That keeps expression-to-element
    /// name translation in the driver, so the local backend stores exactly the same element names as MongoDB would.
    /// </remarks>
    internal sealed class LocalCollection<TDocument> : MongoCollectionBase<TDocument>
    {
        private static readonly Logger log = new(typeof(LocalCollection<TDocument>), nameof(LocalCollection<TDocument>), LogLevel.WARN, LogLevel.WARN);

        private readonly object gate = new();
        private readonly LocalDocumentStore store;
        private readonly LocalIndexManager<TDocument> indexes;
        private List<BsonDocument>? documents;

        public LocalCollection(IMongoDatabase database, string name, LocalDocumentStore store)
        {
            CollectionNamespace = new CollectionNamespace(database.DatabaseNamespace, name);
            Database = database;
            Settings = new MongoCollectionSettings();
            this.store = store;
            indexes = new LocalIndexManager<TDocument>(CollectionNamespace, () => documents?.Count ?? Load().Count);
        }

        public override CollectionNamespace CollectionNamespace { get; }

        public override IMongoDatabase Database { get; }

        public override IBsonSerializer<TDocument> DocumentSerializer => BsonSerializer.LookupSerializer<TDocument>();

        public override MongoCollectionSettings Settings { get; }

        public override IMongoIndexManager<TDocument> Indexes => indexes;

        private string StoreKey => $"{CollectionNamespace.DatabaseNamespace.DatabaseName}/{CollectionNamespace.CollectionName}";

        private static BsonDocument Render(FilterDefinition<TDocument> filter) =>
            filter.Render(BsonSerializer.LookupSerializer<TDocument>(), BsonSerializer.SerializerRegistry);

        private static BsonValue Render(UpdateDefinition<TDocument> update) =>
            update.Render(BsonSerializer.LookupSerializer<TDocument>(), BsonSerializer.SerializerRegistry);

        private static TDocument Materialize(BsonDocument document) => BsonSerializer.Deserialize<TDocument>(document);

        private List<BsonDocument> Load()
        {
            if (documents is not null)
                return documents;

            documents = [];
            foreach ((string _, byte[] bson) in store.Load(StoreKey))
                documents.Add(BsonSerializer.Deserialize<BsonDocument>(bson));

            return documents;
        }

        public override Task<IAsyncCursor<TProjection>> FindAsync<TProjection>(
            FilterDefinition<TDocument> filter,
            FindOptions<TDocument, TProjection>? options = null,
            CancellationToken cancellationToken = default)
        {
            BsonDocument rendered = Render(filter);
            List<TProjection> results;

            lock (gate)
            {
                IEnumerable<BsonDocument> matched = Load().Where(document => BsonQuery.Matches(document, rendered));

                if (options?.Sort is not null)
                {
                    BsonDocument sort = options.Sort.Render(
                        BsonSerializer.LookupSerializer<TDocument>(), BsonSerializer.SerializerRegistry);
                    matched = matched.OrderBy(document => document, new LocalSortComparer(sort));
                }

                if (options?.Skip is int skip)
                    matched = matched.Skip(skip);

                if (options?.Limit is int limit)
                    matched = matched.Take(limit);

                List<BsonDocument> rows = matched.ToList();

                if (options?.Projection is not null)
                {
                    BsonDocument specification = options.Projection.Render(
                        BsonSerializer.LookupSerializer<TDocument>(), BsonSerializer.SerializerRegistry).Document;
                    rows = rows.Select(document => Project(document, specification)).ToList();
                }

                results = rows.Select(document => typeof(TProjection) == typeof(TDocument)
                    ? (TProjection)(object)Materialize(document)!
                    : DeserializeProjection<TProjection>(document)).ToList();
            }

            return Task.FromResult<IAsyncCursor<TProjection>>(new LocalCursor<TProjection>(results));
        }

        /// <summary>
        /// A single-field projection (<c>.Project(x => x.Uid)</c>) renders <c>{ uid: 1 }</c>, so the store hands back
        /// <c>{ uid: 5 }</c>; the driver surfaces the projected value itself, so feed that value to the projection type
        /// instead of deserializing the whole document (Int64Serializer then rejects a document).
        /// </summary>
        private static TProjection DeserializeProjection<TProjection>(BsonDocument document)
        {
            List<BsonElement> projected = document.Elements.Where(element => element.Name != "_id").ToList();
            if (projected.Count == 1 && BsonTypeMapper.MapToDotNetValue(projected[0].Value) is TProjection value)
                return value;

            return BsonSerializer.Deserialize<TProjection>(document);
        }

        public override Task<long> CountDocumentsAsync(
            FilterDefinition<TDocument> filter,
            CountOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            BsonDocument rendered = Render(filter);

            lock (gate)
            {
                long count = Load().LongCount(document => BsonQuery.Matches(document, rendered));

                if (options?.Skip is long skip)
                    count = Math.Max(0, count - (int)skip);

                if (options?.Limit is long limit)
                    count = Math.Min(count, (int)limit);

                return Task.FromResult(count);
            }
        }

        public override Task InsertOneAsync(
            TDocument document,
            InsertOneOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            BsonDocument stored = ToStoredDocument(document);
            EnsureId(stored, document);

            lock (gate)
            {
                List<BsonDocument> loaded = Load();
                string key = KeyOf(stored);
                if (loaded.Any(existing => KeyOf(existing) == key))
                    throw new InvalidOperationException($"Duplicate _id '{key}' in '{CollectionNamespace}'.");

                loaded.Add(stored);
                store.Upsert(StoreKey, key, stored.ToBson());
            }

            return Task.CompletedTask;
        }

        public override Task InsertManyAsync(
            IEnumerable<TDocument> documents,
            InsertManyOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            foreach (TDocument document in documents)
                InsertOneAsync(document, null, cancellationToken).GetAwaiter().GetResult();

            return Task.CompletedTask;
        }

        public override Task<ReplaceOneResult> ReplaceOneAsync(
            FilterDefinition<TDocument> filter,
            TDocument replacement,
            ReplaceOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            BsonDocument rendered = Render(filter);
            BsonDocument stored = ToStoredDocument(replacement);

            lock (gate)
            {
                List<BsonDocument> loaded = Load();
                int index = loaded.FindIndex(candidate => BsonQuery.Matches(candidate, rendered));

                if (index < 0)
                {
                    if (options?.IsUpsert != true)
                        return Task.FromResult<ReplaceOneResult>(new ReplaceOneResult.Acknowledged(0, 0, null));

                    EnsureId(stored, replacement);
                    loaded.Add(stored);
                    store.Upsert(StoreKey, KeyOf(stored), stored.ToBson());
                    return Task.FromResult<ReplaceOneResult>(new ReplaceOneResult.Acknowledged(0, 0, stored["_id"]));
                }

                // Mongo keeps the stored _id when a document is replaced.
                stored["_id"] = loaded[index]["_id"];
                string key = KeyOf(loaded[index]);
                loaded[index] = stored;
                store.Upsert(StoreKey, key, stored.ToBson());
                return Task.FromResult<ReplaceOneResult>(new ReplaceOneResult.Acknowledged(1, 1, null));
            }
        }

        public override Task<UpdateResult> UpdateOneAsync(
            FilterDefinition<TDocument> filter,
            UpdateDefinition<TDocument> update,
            UpdateOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            BsonDocument renderedFilter = Render(filter);
            BsonValue renderedUpdate = Render(update);

            lock (gate)
            {
                List<BsonDocument> loaded = Load();
                int index = loaded.FindIndex(candidate => BsonQuery.Matches(candidate, renderedFilter));

                if (index < 0)
                {
                    if (options?.IsUpsert != true)
                        return Task.FromResult<UpdateResult>(new UpdateResult.Acknowledged(0, 0, null));

                    BsonDocument created = BsonUpdate.Apply(NewDocumentFromFilter(renderedFilter), renderedUpdate, isInsert: true);
                    EnsureId(created, default);
                    loaded.Add(created);
                    store.Upsert(StoreKey, KeyOf(created), created.ToBson());
                    return Task.FromResult<UpdateResult>(new UpdateResult.Acknowledged(0, 0, created["_id"]));
                }

                BsonDocument updated = BsonUpdate.Apply(loaded[index], renderedUpdate, isInsert: false);
                updated["_id"] = loaded[index]["_id"];
                loaded[index] = updated;
                store.Upsert(StoreKey, KeyOf(updated), updated.ToBson());
                return Task.FromResult<UpdateResult>(new UpdateResult.Acknowledged(1, 1, null));
            }
        }

        public override Task<UpdateResult> UpdateManyAsync(
            FilterDefinition<TDocument> filter,
            UpdateDefinition<TDocument> update,
            UpdateOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            BsonDocument renderedFilter = Render(filter);
            BsonValue renderedUpdate = Render(update);

            lock (gate)
            {
                List<BsonDocument> loaded = Load();
                long matched = 0;

                for (int index = 0; index < loaded.Count; index++)
                {
                    if (!BsonQuery.Matches(loaded[index], renderedFilter))
                        continue;

                    BsonDocument updated = BsonUpdate.Apply(loaded[index], renderedUpdate, isInsert: false);
                    updated["_id"] = loaded[index]["_id"];
                    loaded[index] = updated;
                    store.Upsert(StoreKey, KeyOf(updated), updated.ToBson());
                    matched++;
                }

                return Task.FromResult<UpdateResult>(new UpdateResult.Acknowledged(matched, matched, null));
            }
        }

        public override Task<TProjection> FindOneAndUpdateAsync<TProjection>(
            FilterDefinition<TDocument> filter,
            UpdateDefinition<TDocument> update,
            FindOneAndUpdateOptions<TDocument, TProjection>? options = null,
            CancellationToken cancellationToken = default)
        {
            BsonDocument renderedFilter = Render(filter);
            BsonValue renderedUpdate = Render(update);
            bool after = options?.ReturnDocument == ReturnDocument.After;

            lock (gate)
            {
                List<BsonDocument> loaded = Load();
                int index = loaded.FindIndex(candidate => BsonQuery.Matches(candidate, renderedFilter));

                if (index < 0)
                {
                    if (options?.IsUpsert != true)
                        return Task.FromResult<TProjection>(default!);

                    BsonDocument created = BsonUpdate.Apply(NewDocumentFromFilter(renderedFilter), renderedUpdate, isInsert: true);
                    EnsureId(created, default);
                    loaded.Add(created);
                    store.Upsert(StoreKey, KeyOf(created), created.ToBson());
                    return Task.FromResult((TProjection)(object)Materialize(created)!);
                }

                BsonDocument before = loaded[index];
                BsonDocument updated = BsonUpdate.Apply(before, renderedUpdate, isInsert: false);
                updated["_id"] = before["_id"];
                loaded[index] = updated;
                store.Upsert(StoreKey, KeyOf(updated), updated.ToBson());

                return Task.FromResult((TProjection)(object)Materialize(after ? updated : before)!);
            }
        }

        public override Task<DeleteResult> DeleteOneAsync(
            FilterDefinition<TDocument> filter,
            DeleteOptions? options = null,
            CancellationToken cancellationToken = default) =>
            DeleteAsync(filter, many: false);

        public override Task<DeleteResult> DeleteManyAsync(
            FilterDefinition<TDocument> filter,
            DeleteOptions? options = null,
            CancellationToken cancellationToken = default) =>
            DeleteAsync(filter, many: true);

        private Task<DeleteResult> DeleteAsync(FilterDefinition<TDocument> filter, bool many)
        {
            BsonDocument rendered = Render(filter);

            lock (gate)
            {
                List<BsonDocument> loaded = Load();
                int removed = 0;

                for (int index = loaded.Count - 1; index >= 0; index--)
                {
                    if (!BsonQuery.Matches(loaded[index], rendered))
                        continue;

                    store.Delete(StoreKey, KeyOf(loaded[index]));
                    loaded.RemoveAt(index);
                    removed++;

                    if (!many)
                        break;
                }

                return Task.FromResult<DeleteResult>(new DeleteResult.Acknowledged(removed));
            }
        }

        /// <summary>
        /// Executes the aggregation stages a LINQ query over the collection compiles to (<c>$match</c>, <c>$sort</c>,
        /// <c>$skip</c>, <c>$limit</c>, simple <c>$project</c>). Everything else is reported rather than guessed.
        /// </summary>
        public override Task<IAsyncCursor<TResult>> AggregateAsync<TResult>(
            PipelineDefinition<TDocument, TResult> pipeline,
            AggregateOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            RenderedPipelineDefinition<TResult> rendered = pipeline.Render(
                BsonSerializer.LookupSerializer<TDocument>(),
                BsonSerializer.SerializerRegistry,
                LinqProvider.V3);

            lock (gate)
            {
                List<BsonDocument> rows = Load().ToList();

                foreach (BsonDocument stage in rendered.Documents)
                    rows = ApplyStage(rows, stage);

                List<TResult> results = rows
                    .Select(document => typeof(TResult) == typeof(TDocument)
                        ? (TResult)(object)BsonSerializer.Deserialize<TDocument>(document)!
                        : DeserializeProjection<TResult>(document))
                    .ToList();

                return Task.FromResult<IAsyncCursor<TResult>>(new LocalCursor<TResult>(results));
            }
        }

        public override IAsyncCursor<TResult> Aggregate<TResult>(
            PipelineDefinition<TDocument, TResult> pipeline,
            AggregateOptions? options = null,
            CancellationToken cancellationToken = default) =>
            AggregateAsync(pipeline, options, cancellationToken).GetAwaiter().GetResult();

        private static List<BsonDocument> ApplyStage(List<BsonDocument> rows, BsonDocument stage)
        {
            if (stage.ElementCount != 1)
                throw new NotSupportedException("Local store only implements single-operator aggregation stages.");

            BsonElement element = stage.GetElement(0);

            switch (element.Name)
            {
                case "$match":
                {
                    BsonDocument filter = element.Value.AsBsonDocument;
                    return rows.Where(document => BsonQuery.Matches(document, filter)).ToList();
                }

                case "$sort":
                    return [.. rows.OrderBy(document => document, new LocalSortComparer(element.Value.AsBsonDocument))];

                case "$skip":
                    return [.. rows.Skip(element.Value.ToInt32())];

                case "$limit":
                    return [.. rows.Take(element.Value.ToInt32())];

                case "$project":
                    return rows.Select(document => Project(document, element.Value.AsBsonDocument)).ToList();

                default:
                    throw new NotSupportedException($"Local store does not implement aggregation stage '{element.Name}'.");
            }
        }

        /// <summary>
        /// Field inclusion/exclusion plus field references (<c>"$name"</c>, <c>"$a.b"</c>); the LINQ provider renders a
        /// scalar projection that way (<c>{ _v: "$username" }</c>). Other computed forms stay unsupported.
        /// </summary>
        private static BsonDocument Project(BsonDocument document, BsonDocument specification)
        {
            // A lone truthy _id is an inclusion projection in Mongo (that is what cursor Any() asks for).
            bool inclusion = specification.Any(field =>
                IsFieldReference(field.Value)
                || (field.Value.IsNumeric && field.Value.ToDouble() != 0)
                || (field.Value.IsBoolean && field.Value.AsBoolean));

            foreach (BsonElement field in specification)
            {
                if (!field.Value.IsNumeric && !field.Value.IsBoolean && !IsFieldReference(field.Value))
                    throw new NotSupportedException($"Local store does not implement computed projection '{field.Name}'.");
            }

            if (!inclusion)
            {
                BsonDocument excluded = document.DeepClone().AsBsonDocument;
                foreach (BsonElement field in specification.Where(field => field.Value.ToBoolean() == false || (field.Value.IsNumeric && field.Value.ToDouble() == 0)))
                    BsonUpdate.UnsetValue(excluded, field.Name);

                return excluded;
            }

            BsonDocument projected = [];

            foreach (BsonElement field in specification)
            {
                if (IsFieldReference(field.Value))
                {
                    // "$a.b" resolves the document's own field; a missing path projects nothing, like Mongo null-omission.
                    if (BsonUpdate.TryGetValue(document, field.Value.AsString[1..], out BsonValue referenced))
                        BsonUpdate.SetValue(projected, field.Name, referenced);
                    continue;
                }

                if (!(field.Value.ToBoolean() || (field.Value.IsNumeric && field.Value.ToDouble() != 0)))
                    continue;

                if (BsonUpdate.TryGetValue(document, field.Name, out BsonValue value))
                    BsonUpdate.SetValue(projected, field.Name, value);
            }

            if (specification.TryGetValue("_id", out BsonValue idFlag) && idFlag.ToBoolean() && document.TryGetValue("_id", out BsonValue id))
                projected["_id"] = id;

            return projected;
        }

        private static bool IsFieldReference(BsonValue value) =>
            value.IsString && value.AsString.Length > 1 && value.AsString[0] == '$';

        [Obsolete("MongoDB legacy overload; the Local store serves the same data through CountDocumentsAsync.")]
        public override Task<long> CountAsync(
            FilterDefinition<TDocument> filter,
            CountOptions? options = null,
            CancellationToken cancellationToken = default) =>
            CountDocumentsAsync(filter, options is null ? null : new CountOptions { Limit = options.Limit, Skip = options.Skip }, cancellationToken);

        public override Task<BulkWriteResult<TDocument>> BulkWriteAsync(
            IEnumerable<WriteModel<TDocument>> requests,
            BulkWriteOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Local store does not implement bulk writes.");

        public override Task<TProjection> FindOneAndDeleteAsync<TProjection>(
            FilterDefinition<TDocument> filter,
            FindOneAndDeleteOptions<TDocument, TProjection>? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Local store does not implement FindOneAndDelete.");

        public override Task<TProjection> FindOneAndReplaceAsync<TProjection>(
            FilterDefinition<TDocument> filter,
            TDocument replacement,
            FindOneAndReplaceOptions<TDocument, TProjection>? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Local store does not implement FindOneAndReplace.");

#pragma warning disable CS0618 // MapReduceOptions is obsolete but is part of the MongoDB surface being implemented.
        [Obsolete("Use Aggregation pipeline instead.")]
        public override Task<IAsyncCursor<TResult>> MapReduceAsync<TResult>(
            BsonJavaScript map,
            BsonJavaScript reduce,
            MapReduceOptions<TDocument, TResult>? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Local store does not implement map/reduce.");
#pragma warning restore CS0618

        public override IFilteredMongoCollection<TDerivedDocument> OfType<TDerivedDocument>() =>
            throw new NotSupportedException("Local store does not implement OfType.");

        public override IMongoSearchIndexManager SearchIndexes =>
            throw new NotSupportedException("Local store does not implement Atlas search indexes.");

        public override IMongoCollection<TDocument> WithReadPreference(ReadPreference readPreference) => this;

        public override IMongoCollection<TDocument> WithWriteConcern(WriteConcern writeConcern) => this;

        public override Task<IAsyncCursor<TField>> DistinctAsync<TField>(
            FieldDefinition<TDocument, TField> field,
            FilterDefinition<TDocument> filter,
            DistinctOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("Local store does not implement Distinct.");

        // The driver's base class leaves the synchronous entry points unimplemented, so they are forwarded here.
        // (The fluent `Find(...)` itself is an extension method that wraps FindAsync/FindSync.)
        public override IAsyncCursor<TProjection> FindSync<TProjection>(
            FilterDefinition<TDocument> filter,
            FindOptions<TDocument, TProjection>? options = null,
            CancellationToken cancellationToken = default) =>
            FindAsync(filter, options, cancellationToken).GetAwaiter().GetResult();

        public override long CountDocuments(
            FilterDefinition<TDocument> filter,
            CountOptions? options = null,
            CancellationToken cancellationToken = default) =>
            CountDocumentsAsync(filter, options, cancellationToken).GetAwaiter().GetResult();

        public override void InsertOne(
            TDocument document,
            InsertOneOptions? options = null,
            CancellationToken cancellationToken = default) =>
            InsertOneAsync(document, options, cancellationToken).GetAwaiter().GetResult();

        public override void InsertMany(
            IEnumerable<TDocument> documents,
            InsertManyOptions? options = null,
            CancellationToken cancellationToken = default) =>
            InsertManyAsync(documents, options, cancellationToken).GetAwaiter().GetResult();

        public override ReplaceOneResult ReplaceOne(
            FilterDefinition<TDocument> filter,
            TDocument replacement,
            ReplaceOptions? options = null,
            CancellationToken cancellationToken = default) =>
            ReplaceOneAsync(filter, replacement, options, cancellationToken).GetAwaiter().GetResult();

        [Obsolete("MongoDB legacy overload; use the ReplaceOptions overload.")]
        public override ReplaceOneResult ReplaceOne(
            FilterDefinition<TDocument> filter,
            TDocument replacement,
            UpdateOptions? options,
            CancellationToken cancellationToken = default) =>
            ReplaceOne(filter, replacement, options is null ? null : new ReplaceOptions { IsUpsert = options.IsUpsert }, cancellationToken);

        public override UpdateResult UpdateOne(
            FilterDefinition<TDocument> filter,
            UpdateDefinition<TDocument> update,
            UpdateOptions? options = null,
            CancellationToken cancellationToken = default) =>
            UpdateOneAsync(filter, update, options, cancellationToken).GetAwaiter().GetResult();

        public override UpdateResult UpdateMany(
            FilterDefinition<TDocument> filter,
            UpdateDefinition<TDocument> update,
            UpdateOptions? options = null,
            CancellationToken cancellationToken = default) =>
            UpdateManyAsync(filter, update, options, cancellationToken).GetAwaiter().GetResult();

        public override TProjection FindOneAndUpdate<TProjection>(
            FilterDefinition<TDocument> filter,
            UpdateDefinition<TDocument> update,
            FindOneAndUpdateOptions<TDocument, TProjection>? options = null,
            CancellationToken cancellationToken = default) =>
            FindOneAndUpdateAsync(filter, update, options, cancellationToken).GetAwaiter().GetResult();

        public override DeleteResult DeleteOne(
            FilterDefinition<TDocument> filter,
            DeleteOptions? options = null,
            CancellationToken cancellationToken = default) =>
            DeleteOneAsync(filter, options, cancellationToken).GetAwaiter().GetResult();

        public override DeleteResult DeleteMany(
            FilterDefinition<TDocument> filter,
            DeleteOptions? options = null,
            CancellationToken cancellationToken = default) =>
            DeleteManyAsync(filter, options, cancellationToken).GetAwaiter().GetResult();

        private static BsonDocument ToStoredDocument(TDocument document) =>
            document is BsonDocument raw ? raw.DeepClone().AsBsonDocument : document.ToBsonDocument();

        /// <summary>Mongo assigns an ObjectId when the model's id is missing or still empty; mirror that.</summary>
        private static void EnsureId(BsonDocument stored, TDocument? document)
        {
            if (stored.TryGetValue("_id", out BsonValue id) && !(id.IsObjectId && id.AsObjectId == ObjectId.Empty))
                return;

            ObjectId generated = ObjectId.GenerateNewId();
            stored["_id"] = generated;

            if (document is null || document is BsonDocument)
                return;

            BsonMemberMap? memberMap = BsonClassMap.LookupClassMap(typeof(TDocument)).IdMemberMap;
            if (memberMap?.Setter is not null && memberMap.MemberType == typeof(ObjectId))
                memberMap.Setter(document, generated);
        }

        private static string KeyOf(BsonDocument document)
        {
            if (!document.TryGetValue("_id", out BsonValue id))
                throw new InvalidOperationException("Stored document has no _id.");

            return $"{(int)id.BsonType}:{id}";
        }

        /// <summary>Upsert base document: the filter's equality terms, which is what Mongo copies into a new document.</summary>
        private static BsonDocument NewDocumentFromFilter(BsonDocument filter)
        {
            BsonDocument created = [];

            foreach (BsonElement element in filter)
            {
                if (element.Name.StartsWith('$') || (element.Value.IsBsonDocument && element.Value.AsBsonDocument.ElementCount > 0 &&
                    element.Value.AsBsonDocument.GetElement(0).Name.StartsWith('$')))
                    continue;

                BsonUpdate.SetValue(created, element.Name, element.Value);
            }

            return created;
        }
    }
}
