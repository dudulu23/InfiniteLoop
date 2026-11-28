using AscNet.Common.Database;
using AscNet.Common.MsgPack;

namespace AscNet.Test;

internal static partial class Program
{
    /// <summary>
    /// AscNet policy: the coating tab is derived from the current client table revision. 4.9.1 added
    /// Fashion 6004607 (1321003) and 6006604 (1431003), whose weapon coatings are Item 80147 / 80148.
    /// </summary>
    private static void ValidateCoatingReleaseCatalog()
    {
        using MongoCollectionOverride noOpStages = MongoCollectionOverride.InstallNoOpStageCollection();
        using MongoCollectionOverride storage = MongoCollectionOverride.InstallForDailySignInCompatibility(
            out _, out _, out _);
        const long uid = 468_900;
        Player player = CreateDrawCompatibilityPlayer(uid);
        player.PlayerData.Level = 80;
        Inventory inventory = CreateDrawCompatibilityInventory(uid,
            [new Item { Id = Inventory.HongKa, Count = 1000 }]);
        using LoopbackSessionHarness harness = new(CreateDrawCompatibilityCharacter(uid), player, inventory, "coating-release");
        harness.Session.stage = CreateLoginAccountCompatibilityStage(uid);

        int packetId = 468_900;
        InvokeRegisteredRequestHandler(nameof(GetPurchaseListRequest), harness.Session, packetId,
            new GetPurchaseListRequest { UiTypeList = [8] });
        GetPurchaseListResponse list = ReadResponsePayload<GetPurchaseListResponse>(harness, packetId,
            nameof(GetPurchaseListResponse), "coating release list", maxPacketsToRead: 32);
        AssertEqual(0, list.Code, "coating release list code");

        List<System.Collections.IDictionary> coating = list.PurchaseInfoList
            .Select(value => RequiredDynamicMap((object)value, "coating package"))
            .Where(map => RequiredDynamicInteger(map, "UiType", "coating package") == 8)
            .ToList();

        AssertIntegerList(
            [6004607L, 80147L, 6006604L, 80148L],
            coating.Select(map => (long)RequiredDynamicInteger(map, "Id", "coating package")).ToArray(),
            "coating release package ids");
        AssertIntegerList([240L, 40L, 240L, 40L],
            coating.Select(map => (long)RequiredDynamicInteger(map, "ConsumeCount", "coating package")).ToArray(),
            "coating release prices");
        AssertIntegerList([5L, 5L, 5L, 5L],
            coating.Select(map => (long)RequiredDynamicInteger(map, "ConsumeId", "coating package")).ToArray(),
            "coating release currency");
        AssertEqual(true,
            coating.Select(map => RequiredDynamicInteger(map, "Priority", "coating package")).SequenceEqual(
                coating.Select(map => RequiredDynamicInteger(map, "Priority", "coating package")).OrderBy(priority => priority)),
            "coating release priorities ascend in listing order");

        foreach (System.Collections.IDictionary map in coating)
        {
            string name = Convert.ToString(RequiredDynamicValue(map, "Name", "coating package")) ?? string.Empty;
            AssertEqual(true, name.Length > 0, $"{RequiredDynamicInteger(map, "Id", "coating package")} has a name");
        }

        // The character coating pays the outfit (RewardType 4), its weapon pair pays the item (RewardType 1).
        AssertEqual(4, RewardType(coating[0]), "character coating reward type");
        AssertEqual(6004607, RewardType(coating[0]) == 4 ? TemplateId(coating[0]) : 0, "character coating reward id");
        AssertEqual(1, RewardType(coating[1]), "weapon coating reward type");
        AssertEqual(80147, RewardType(coating[1]) == 1 ? TemplateId(coating[1]) : 0, "weapon coating reward id");

        int RewardType(System.Collections.IDictionary map) => RequiredDynamicInteger(
            FirstReward(map), "RewardType", "coating reward");
        int TemplateId(System.Collections.IDictionary map) => RequiredDynamicInteger(
            FirstReward(map), "TemplateId", "coating reward");
        System.Collections.IDictionary FirstReward(System.Collections.IDictionary map)
        {
            System.Collections.IEnumerable rewards = (System.Collections.IEnumerable)
                RequiredDynamicValue(map, "RewardGoodsList", "coating package");
            return RequiredDynamicMap(rewards.Cast<object>().First(), "coating reward");
        }

        // Historical coatings stay out of the tab: the list must not leak the 4.5 packages.
        foreach (int legacy in new[] { 2073, 2074, 2075, 2076, 2077, 2078, 2079, 2080, 10 })
            AssertEqual(false,
                coating.Any(map => RequiredDynamicInteger(map, "Id", "coating package") == legacy),
                $"legacy coating package {legacy} is not listed");
    }
}
