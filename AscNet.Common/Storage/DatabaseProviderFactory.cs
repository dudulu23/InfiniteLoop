using MongoDB.Driver;

namespace AscNet.Common.Storage
{
    /// <summary>
    /// Selects the storage backend named by <c>Configs/config.json</c> <c>Database.Provider</c>.
    /// </summary>
    /// <remarks>
    /// An unknown provider name is an error, not a fallback: silently running against a different backend
    /// than the one configured would look like data loss to the player.
    /// </remarks>
    public static class DatabaseProviderFactory
    {
        private static readonly IDatabaseProvider[] providers =
        [
            new MongoDatabaseProvider(),
            new Local.SqliteDatabaseProvider()
        ];

        public static IReadOnlyList<IDatabaseProvider> Providers => providers;

        /// <summary>
        /// Returns the provider registered under <paramref name="name"/>, or the default <c>Mongo</c> when the
        /// setting is absent (which is what a configuration written before the setting existed contains).
        /// </summary>
        public static IDatabaseProvider Resolve(string? name)
        {
            string requested = string.IsNullOrWhiteSpace(name) ? "Mongo" : name.Trim();

            foreach (IDatabaseProvider provider in providers)
            {
                if (string.Equals(provider.Name, requested, StringComparison.OrdinalIgnoreCase))
                    return provider;
            }

            throw new InvalidOperationException(
                $"Unknown Database.Provider '{requested}' in Configs/config.json. Supported: " +
                string.Join(", ", System.Linq.Enumerable.Select(providers, provider => provider.Name)) + ".");
        }
    }
}
