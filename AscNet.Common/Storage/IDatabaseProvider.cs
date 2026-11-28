using MongoDB.Driver;

namespace AscNet.Common.Storage
{
    /// <summary>
    /// Creates the document database AscNet's persistence layer runs against.
    /// </summary>
    /// <remarks>
    /// Every persisted model keeps using <see cref="IMongoDatabase"/> and
    /// <c>IMongoCollection&lt;T&gt;</c>, so the provider is the only place a storage backend is selected:
    /// <see cref="AscNet.Common.Common.db"/> is whatever the configured provider returns. Adding a backend
    /// therefore never touches handlers or models. See <c>Configs/config.json</c> <c>Database.Provider</c>.
    /// </remarks>
    public interface IDatabaseProvider
    {
        /// <summary>Name to select this provider with, matched case-insensitively against <c>Database.Provider</c>.</summary>
        string Name { get; }

        /// <summary>Opens the database described by <paramref name="options"/>.</summary>
        IMongoDatabase Open(IConfig.IDatabase options);
    }
}
