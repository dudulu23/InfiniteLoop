using System.Collections;
using System.Reflection;
using AscNet.Common.Util;
using AscNet.Logging;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AscNet.Common.Mods;

/// <summary>
/// One server-side mod directory under <c>ServerMods/</c>. A mod only carries data: table-row overrides
/// (<c>tables.json</c>) and configuration overrides (<c>configs.json</c>). The algorithms stay in the server,
/// so a mod can be copied, switched off, and diffed without touching code and without a rebuild.
/// </summary>
public sealed class ServerMod
{
    public required string Id { get; init; }
    public required string Directory { get; init; }
    public string Name { get; internal set; } = string.Empty;
    public string? Description { get; internal set; }
    public bool Enabled { get; internal set; }
    internal JObject Tables { get; set; } = new();
    internal JObject Configs { get; set; } = new();
    /// <summary>Server code paths this mod switches on (for example <c>draw.dynamic-catalog</c>).</summary>
    internal List<string> Features { get; } = new();
    /// <summary>False when a manifest or data file failed validation; the mod is then ignored.</summary>
    public bool Loaded { get; internal set; }
    internal int UpdatedRows { get; set; }
    internal int AppendedRows { get; set; }
    internal int ConfigPatches { get; set; }
    public List<string> Errors { get; } = new();

    public string Summary()
    {
        if (!Loaded)
            return Errors.Count == 0 ? "invalid" : string.Join("; ", Errors);
        List<string> parts = new();
        if (Features.Count > 0) parts.Add($"{Features.Count} feature(s)");
        if (UpdatedRows > 0) parts.Add($"{UpdatedRows} row(s) updated");
        if (AppendedRows > 0) parts.Add($"{AppendedRows} row(s) appended");
        if (ConfigPatches > 0) parts.Add($"{ConfigPatches} config patch(es)");
        return parts.Count == 0 ? "no data" : string.Join(", ", parts);
    }
}

/// <summary>
/// Loads and applies <c>ServerMods/&lt;id&gt;/</c> mods. Server mods are kept apart from the client Lua mods in
/// the repository's <c>Mods/</c> folder, which the launcher installs into the game client.
///
/// A mod is data only:
/// <code>
/// ServerMods/draw-pity/
///   mod.json      {"name": "...", "description": "...", "enabled": true}
///   tables.json   {"update": {"DrawServerRule": {"1": {"PityMin": 30}}},
///                  "append": {"DrawServerCatalog": [{...}]}}
///   configs.json  {"Configs/client_shops.json": {"507": {...}}}
/// </code>
/// Table keys are the TSV file names without extension and rows are addressed by their <c>Id</c>.
/// Config keys are the path passed to <see cref="JsonSnapshot"/>; objects merge, everything else replaces.
/// </summary>
public static class ServerMods
{
    private static readonly Logger log = new(typeof(ServerMods), nameof(ServerMods), LogLevel.DEBUG, LogLevel.DEBUG);
    private static readonly object gate = new();
    private static ServerMod[] mods = [];
    private static int epoch;
    private static bool loaded;
    private static Dictionary<string, Type>? tableTypes;

    /// <summary>Increments whenever mod data changes, so modules holding derived caches can rebuild.</summary>
    public static int Epoch => Volatile.Read(ref epoch);

    /// <summary>Every mod found on disk, including disabled and invalid ones, ordered by id.</summary>
    public static IReadOnlyList<ServerMod> All
    {
        get
        {
            EnsureLoaded();
            return Volatile.Read(ref mods);
        }
    }

    public static string RootDirectory
    {
        get
        {
            string? configured = Environment.GetEnvironmentVariable("ASCNET_SERVER_MODS");
            return string.IsNullOrWhiteSpace(configured)
                ? JsonSnapshot.ResolveDirectoryPath("ServerMods")
                : configured;
        }
    }

    public static void EnsureLoaded()
    {
        if (Volatile.Read(ref loaded))
            return;
        lock (gate)
        {
            if (loaded)
                return;
            LoadFromDisk();
            Volatile.Write(ref loaded, true);
        }
    }

    /// <summary>True when an enabled, valid mod switches on the named server code path.</summary>
    public static bool IsFeatureEnabled(string feature)
    {
        EnsureLoaded();
        return Volatile.Read(ref mods).Any(mod => mod.Enabled && mod.Loaded && mod.Features.Contains(feature, StringComparer.Ordinal));
    }

    /// <summary>Re-reads every mod file and drops the table cache so later reads see the new data.</summary>
    public static void Reload()
    {
        lock (gate)
        {
            LoadFromDisk();
            Volatile.Write(ref loaded, true);
            Interlocked.Increment(ref epoch);
        }
        TableReaderV2.ClearCache();
        log.Info($"Server mods: {Volatile.Read(ref mods).Count(entry => entry.Enabled && entry.Loaded)} enabled, epoch {Epoch}");
    }

    /// <summary>Writes <c>enabled</c> into the mod's own <c>mod.json</c> and reloads every mod.</summary>
    public static ServerMod? SetEnabled(string id, bool enabled)
    {
        EnsureLoaded();
        ServerMod? mod = Volatile.Read(ref mods).FirstOrDefault(entry => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
        if (mod is null)
            return null;

        string path = Path.Combine(mod.Directory, "mod.json");
        JObject manifest = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : new JObject();
        manifest["name"] = mod.Name;
        manifest["enabled"] = enabled;
        File.WriteAllText(path, manifest.ToString(Formatting.Indented) + Environment.NewLine);
        Reload();
        return Volatile.Read(ref mods).FirstOrDefault(entry => string.Equals(entry.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Applies every enabled mod's row overrides for one table, in id order.</summary>
    internal static void ApplyTableOverrides<T>(List<T> rows, string tableFile) where T : ITable
    {
        EnsureLoaded();
        ServerMod[] snapshot = Volatile.Read(ref mods);
        if (snapshot.Length == 0)
            return;

        string tableName = Path.GetFileNameWithoutExtension(tableFile);
        foreach (ServerMod mod in snapshot)
        {
            if (!mod.Enabled || !mod.Loaded)
                continue;
            ApplyTable(mod, tableName, rows, typeof(T), append: false);
            ApplyTable(mod, tableName, rows, typeof(T), append: true);
        }
    }

    /// <summary>Deep-merges every enabled mod's overrides for one configuration file.</summary>
    internal static JObject ApplyConfigOverrides(string relativePath, JObject document)
    {
        EnsureLoaded();
        ServerMod[] snapshot = Volatile.Read(ref mods);
        JObject result = document;
        foreach (ServerMod mod in snapshot)
        {
            if (!mod.Enabled || !mod.Loaded)
                continue;
            JToken? patch = mod.Configs[relativePath];
            if (patch is null)
                continue;
            if (patch is not JObject patchObject)
            {
                log.Error($"Server mod '{mod.Id}': config override for {relativePath} must be an object.");
                continue;
            }
            try
            {
                result = (JObject)Merge(result, patchObject);
            }
            catch (Exception ex)
            {
                log.Error($"Server mod '{mod.Id}': config override for {relativePath} failed: {ex.Message}");
            }
        }
        return result;
    }

    private static JToken Merge(JToken target, JToken patch)
    {
        if (target is JObject targetObject && patch is JObject patchObject)
        {
            foreach (JProperty property in patchObject.Properties())
            {
                JToken? existing = targetObject[property.Name];
                targetObject[property.Name] = existing is null
                    ? property.Value.DeepClone()
                    : Merge(existing, property.Value);
            }
            return targetObject;
        }
        return patch.DeepClone();
    }

    private static void ApplyTable(ServerMod mod, string tableName, IList rows, Type rowType, bool append)
    {
        if (mod.Tables[append ? "append" : "update"] is not JObject section || section[tableName] is not JToken table)
            return;

        try
        {
            if (append)
            {
                if (table is not JArray additions)
                    throw new InvalidDataException($"{tableName} append must be an array");
                foreach (JToken token in additions)
                {
                    if (token is not JObject spec)
                        throw new InvalidDataException($"{tableName} append entries must be objects");
                    object row = Activator.CreateInstance(rowType)
                        ?? throw new InvalidDataException($"{tableName} cannot be instantiated");
                    InitRowDefaults(row, rowType);
                    ApplyFields(mod, row, spec, rowType);
                    rows.Add(row);
                }
                return;
            }

            if (table is not JObject keyed)
                throw new InvalidDataException($"{tableName} update must be an object keyed by row id");
            PropertyInfo key = ResolveKey(rows, rowType, keyed.Properties().Select(entry => entry.Name).ToList())
                ?? throw new InvalidDataException($"{tableName} has no column that identifies rows (add an Id column or use append)");
            foreach (JProperty entry in keyed.Properties())
            {
                object? row = FindRow(rows, key, entry.Name)
                    ?? throw new InvalidDataException($"{tableName} row {entry.Name} does not exist");
                if (entry.Value is not JObject fields)
                    throw new InvalidDataException($"{tableName} row {entry.Name} must be an object");
                ApplyFields(mod, row, fields, rowType);
            }
        }
        catch (Exception ex)
        {
            string message = $"{tableName}: {ex.Message}";
            mod.Errors.Add(message);
            mod.Loaded = false;
            log.Error($"Server mod '{mod.Id}' disabled: {message}");
        }
    }

    /// <summary>
    /// Row keys are the <c>Id</c> column when the table has one; otherwise the first column whose values
    /// identify exactly the addressed rows (for example <c>DrawServerRule.GroupId</c>).
    /// </summary>
    private static PropertyInfo? ResolveKey(IList rows, Type rowType, List<string> keys)
    {
        if (keys.Count == 0)
            return null;
        PropertyInfo? id = rowType.GetProperty("Id");
        if (id is not null)
            return id;

        foreach (PropertyInfo property in rowType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (!property.CanRead || type != typeof(int) && type != typeof(long) && type != typeof(double) && type != typeof(string))
                continue;
            try
            {
                List<object?> values = keys
                    .Select(key => ConvertValue(new JValue(key), property.PropertyType, $"{rowType.Name}.{property.Name}"))
                    .ToList();
                if (values.All(value => rows.Cast<object?>().Count(row => Equals(property.GetValue(row), value)) == 1))
                    return property;
            }
            catch (InvalidDataException)
            {
                // Not a value this column can hold; try the next one.
            }
        }
        return null;
    }

    private static object? FindRow(IList rows, PropertyInfo key, string value)
    {
        object? expected = ConvertValue(new JValue(value), key.PropertyType, key.Name);
        foreach (object? row in rows)
        {
            if (row is not null && Equals(key.GetValue(row), expected))
                return row;
        }
        return null;
    }

    private static void ApplyFields(ServerMod mod, object row, JObject fields, Type rowType)
    {
        foreach (JProperty field in fields.Properties())
        {
            PropertyInfo property = rowType.GetProperty(field.Name, BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidDataException($"{rowType.Name} has no column {field.Name}");
            property.SetValue(row, ConvertValue(field.Value, property.PropertyType, $"{rowType.Name}.{field.Name}"));
        }
    }

    private static void InitRowDefaults(object row, Type rowType)
    {
        foreach (PropertyInfo property in rowType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanWrite || property.GetValue(row) is not null)
                continue;
            Type type = property.PropertyType;
            if (type == typeof(string))
                property.SetValue(row, string.Empty);
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
                property.SetValue(row, Activator.CreateInstance(type));
        }
    }

    private static object? ConvertValue(JToken token, Type type, string context)
    {
        Type? underlying = Nullable.GetUnderlyingType(type);
        if (underlying is not null)
        {
            if (token.Type is JTokenType.Null or JTokenType.None)
                return null;
            type = underlying;
        }

        if (type == typeof(string))
        {
            if (token.Type != JTokenType.String)
                throw new InvalidDataException($"{context} must be a string");
            return token.Value<string>()!;
        }
        if (type == typeof(int))
            return token.Value<int>();
        if (type == typeof(long))
            return token.Value<long>();
        if (type == typeof(double))
            return token.Value<double>();
        if (type == typeof(bool))
            return token.Value<bool>();
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            if (token is not JArray array)
                throw new InvalidDataException($"{context} must be an array");
            Type element = type.GetGenericArguments()[0];
            IList list = (IList)Activator.CreateInstance(type)!;
            foreach (JToken item in array)
                list.Add(ConvertValue(item, element, context));
            return list;
        }

        throw new InvalidDataException($"{context} has unsupported type {type.Name}");
    }

    private static void LoadFromDisk()
    {
        string root = RootDirectory;
        List<ServerMod> result = new();
        if (Directory.Exists(root))
        {
            foreach (string directory in Directory.GetDirectories(root).Order(StringComparer.Ordinal))
            {
                string id = Path.GetFileName(directory);
                if (id.StartsWith('_'))
                    continue;
                ServerMod mod = new() { Id = id, Directory = directory };
                try
                {
                    ReadMod(mod);
                }
                catch (Exception ex)
                {
                    mod.Loaded = false;
                    mod.Errors.Add(ex.Message);
                }
                result.Add(mod);
            }
        }

        Volatile.Write(ref mods, [.. result]);
        if (result.Count > 0)
            log.Info($"Server mods: {result.Count} found under {root}");
    }

    private static void ReadMod(ServerMod mod)
    {
        string manifestPath = Path.Combine(mod.Directory, "mod.json");
        if (!File.Exists(manifestPath))
            throw new InvalidDataException("mod.json is missing");

        JObject manifest = JObject.Parse(File.ReadAllText(manifestPath));
        mod.Name = manifest.Value<string>("name") ?? mod.Id;
        mod.Description = manifest.Value<string>("description");
        mod.Enabled = manifest.Value<bool?>("enabled") ?? true;

        JObject tables = ReadPart(mod, "tables.json");
        JObject configs = ReadPart(mod, "configs.json");
        if (manifest["features"] is JArray features)
        {
            foreach (JToken feature in features)
            {
                string? value = feature.Value<string>();
                if (!string.IsNullOrWhiteSpace(value))
                    mod.Features.Add(value);
            }
        }
        mod.Loaded = true;
        ValidateTables(mod, tables, append: false);
        ValidateTables(mod, tables, append: true);
        mod.ConfigPatches = configs.Properties().Count();
        mod.Tables = tables;
        mod.Configs = configs;
    }

    private static JObject ReadPart(ServerMod mod, string name)
    {
        string path = Path.Combine(mod.Directory, name);
        return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : new JObject();
    }

    private static void ValidateTables(ServerMod mod, JObject tables, bool append)
    {
        if (tables[append ? "append" : "update"] is not JObject section)
            return;
        foreach (JProperty table in section.Properties())
        {
            if (!TableTypes.TryGetValue(table.Name, out Type? rowType))
            {
                Reject(mod, $"{table.Name}: no such table");
                continue;
            }

            try
            {
                if (append)
                {
                    if (table.Value is not JArray rows)
                        throw new InvalidDataException($"{table.Name} append must be an array");
                    foreach (JToken row in rows)
                    {
                        if (row is not JObject fields)
                            throw new InvalidDataException($"{table.Name} append entries must be objects");
                        ValidateFields(rowType, fields);
                    }
                    mod.AppendedRows += rows.Count;
                    continue;
                }

                if (table.Value is not JObject keyed)
                    throw new InvalidDataException($"{table.Name} update must be an object keyed by row id");
                PropertyInfo? identifier = rowType.GetProperty("Id");
                foreach (JProperty entry in keyed.Properties())
                {
                    if (identifier is not null)
                        ConvertValue(new JValue(entry.Name), identifier.PropertyType, $"{table.Name}.Id");
                    if (entry.Value is not JObject fields)
                        throw new InvalidDataException($"{table.Name} row {entry.Name} must be an object");
                    ValidateFields(rowType, fields);
                }
                mod.UpdatedRows += keyed.Properties().Count();
            }
            catch (Exception ex)
            {
                Reject(mod, $"{table.Name}: {ex.Message}");
            }
        }
    }

    private static void ValidateFields(Type rowType, JObject fields)
    {
        foreach (JProperty field in fields.Properties())
        {
            PropertyInfo property = rowType.GetProperty(field.Name, BindingFlags.Public | BindingFlags.Instance)
                ?? throw new InvalidDataException($"{rowType.Name} has no column {field.Name}");
            ConvertValue(field.Value, property.PropertyType, $"{rowType.Name}.{field.Name}");
        }
    }

    private static void Reject(ServerMod mod, string message)
    {
        mod.Loaded = false;
        mod.Errors.Add(message);
        log.Error($"Server mod '{mod.Id}' disabled: {message}");
    }

    private static Dictionary<string, Type> TableTypes => tableTypes ??= BuildTableTypes();

    private static Dictionary<string, Type> BuildTableTypes()
    {
        Dictionary<string, Type> map = new(StringComparer.OrdinalIgnoreCase);
        foreach (Type type in typeof(ServerMods).Assembly.GetTypes())
        {
            if (type.IsAbstract || !typeof(ITable).IsAssignableFrom(type))
                continue;
            string? file = type.GetProperty("File", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as string;
            if (!string.IsNullOrEmpty(file))
                map[Path.GetFileNameWithoutExtension(file)] = type;
        }
        return map;
    }
}
