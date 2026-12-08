using AscNet.Common.Mods;
using AscNet.Common.Util;
using AscNet.Table.V2.share.draw;

namespace AscNet.Test;

internal partial class Program
{
    // Server mods are a data layer: row overrides for TSV tables and deep merges for Configs/*.json.
    // The test drives a throwaway ServerMods root so the repository's own mods cannot affect it.
    private static void ValidateServerMods()
    {
        string root = Path.Combine(Path.GetTempPath(), "ascnet-server-mods-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string? previousRoot = Environment.GetEnvironmentVariable("ASCNET_SERVER_MODS");
        Environment.SetEnvironmentVariable("ASCNET_SERVER_MODS", root);
        try
        {
            int originalFirstPity = TableReaderV2.Parse<DrawServerRuleTable>().Single(row => row.GroupId == 1).FirstPity;
            int otherGroupFirstPity = TableReaderV2.Parse<DrawServerRuleTable>().Single(row => row.GroupId == 2).FirstPity;
            int originalCatalogCount = TableReaderV2.Parse<DrawServerCatalogTable>().Count;

            WriteMod(root, "pity", """
                {"name": "Pity fixture", "enabled": true}
                """, tables: "{\"update\": {\"DrawServerRule\": {\"1\": {\"FirstPity\": " + (originalFirstPity + 1) + "}}}}");
            WriteMod(root, "catalog", """
                {"name": "Catalog fixture", "enabled": true}
                """, tables: """
                {"append": {"DrawServerCatalog": [
                  {"Id": 999001, "GroupId": 4, "Category": "Weapon", "TargetId": 2396001, "StartTime": 0,
                   "EndTime": 0, "MaxBottomTimes": 30, "Tag": 1, "Type": 0, "Priority": 500, "Order": 1, "Source": ""}
                ]}}
                """);
            WriteMod(root, "shops", """
                {"name": "Shop fixture", "enabled": true}
                """, configs: """
                {"Configs/client_shops.json": {"9101": {
                  "Id": 9101, "Name": "Fixture Shop", "RefreshTime": 0, "ClosedTime": 0,
                  "ManualRefreshTimes": 0, "ManualResetTimesLimit": 0, "RefreshCostId": 0, "RefreshCostCount": 0,
                  "TotalBuyTimes": 0, "BuyTimesLimit": 0, "ShowIds": [], "GoodsList": [],
                  "ScreenGroupList": [], "ConditionIds": [], "RefreshTips": null}}}
                """);
            ServerMods.Reload();

            AssertEqual(3, ServerMods.All.Count, "every fixture mod is listed");
            AssertEqual(true, ServerMods.All.All(mod => mod.Loaded), "valid mods load");
            AssertEqual(originalFirstPity + 1,
                TableReaderV2.Parse<DrawServerRuleTable>().Single(row => row.GroupId == 1).FirstPity,
                "table update override replaces the addressed row field");
            AssertEqual(otherGroupFirstPity,
                TableReaderV2.Parse<DrawServerRuleTable>().Single(row => row.GroupId == 2).FirstPity,
                "table update override leaves other rows alone");

            List<DrawServerCatalogTable> catalog = TableReaderV2.Parse<DrawServerCatalogTable>();
            AssertEqual(originalCatalogCount + 1, catalog.Count, "table append override adds one row");
            AssertEqual(2396001, catalog.Single(row => row.Id == 999001).TargetId, "appended row keeps its fields");

            AssertEqual("Fixture Shop",
                JsonSnapshot.LoadObject("Configs/client_shops.json")["9101"]?.Value<string>("Name") ?? string.Empty,
                "config override adds the shop");
            AssertEqual(true,
                JsonSnapshot.LoadObject("Configs/client_shops.json").Count > 200,
                "config override keeps the catalog's own entries");

            // A disabled mod contributes nothing and the table falls back to its file value.
            ServerMod? pity = ServerMods.SetEnabled("pity", false);
            AssertEqual(false, pity?.Enabled ?? true, "switching a mod off rewrites mod.json");
            AssertEqual(originalFirstPity,
                TableReaderV2.Parse<DrawServerRuleTable>().Single(row => row.GroupId == 1).FirstPity,
                "disabled mod leaves the table at its file value");

            // An invalid mod is reported and ignored without taking the server down.
            WriteMod(root, "broken", """
                {"name": "Broken fixture", "enabled": true}
                """, tables: """
                {"update": {"NoSuchTable": {"1": {"FirstPity": 5}}}}
                """);
            ServerMods.Reload();
            ServerMod broken = ServerMods.All.Single(mod => mod.Id == "broken");
            AssertEqual(false, broken.Loaded, "a mod addressing an unknown table is rejected");
            AssertEqual(true, broken.Errors.Count > 0, "the rejection gives a reason");
            AssertEqual(originalCatalogCount + 1, TableReaderV2.Parse<DrawServerCatalogTable>().Count,
                "a rejected mod does not disturb the mods that loaded");
            Console.WriteLine($"server mods: {ServerMods.All.Count} listed, {ServerMods.All.Count(mod => mod.Loaded)} valid");
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASCNET_SERVER_MODS", previousRoot);
            ServerMods.Reload();
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static void WriteMod(string root, string id, string manifest, string? tables = null, string? configs = null)
    {
        string directory = Path.Combine(root, id);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "mod.json"), manifest);
        if (tables is not null)
            File.WriteAllText(Path.Combine(directory, "tables.json"), tables);
        if (configs is not null)
            File.WriteAllText(Path.Combine(directory, "configs.json"), configs);
    }
}
