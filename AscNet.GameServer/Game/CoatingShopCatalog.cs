using AscNet.Common.Database;
using AscNet.Common.MsgPack;
using AscNet.Common.Util;
using AscNet.Table.V2.share.fashion;
using AscNet.Table.V2.share.item;
using Newtonsoft.Json.Linq;
using ClientShopGoods = AscNet.Common.MsgPack.GetShopInfoResponse.GetShopInfoResponseClientShop.GetShopInfoResponseClientShopGoods;
using ClientShopConsume = AscNet.Common.MsgPack.GetShopInfoResponse.GetShopInfoResponseClientShop.GetShopInfoResponseClientShopGoods.GetShopInfoResponseClientShopGoodsConsume;

namespace AscNet.GameServer.Game;

/// <summary>
/// AscNet policy, not recovered retail behaviour: the coating shops are rolling racks of the newest coatings.
///
/// Three shops replace the hand-authored extended catalogs: 5-star (<see cref="FiveStarShopId"/>),
/// 6-star (<see cref="SixStarShopId"/>) and weapon (<see cref="WeaponShopId"/>, item type 32, always 5 quality in
/// the table). Each rack shows <see cref="RackSize"/> coatings the player does not own yet, newest first, so buying
/// one refills the rack from the queue. The queue lives in <c>Configs/coating_shop_order.json</c>: coatings already
/// known keep their position and ids the table added since the last start are appended, so a table import publishes
/// them at the front without editing any list. No captured traffic or installed-client file is read at runtime.
/// </summary>
internal static class CoatingShopCatalog
{
    internal const uint FiveStarShopId = 507;
    internal const uint SixStarShopId = 508;
    internal const uint WeaponShopId = 509;

    private const string OrderName = "coating_shop_order.json";
    private const int RackSize = 8;
    private const int Currency = 5;
    private const int FiveStarPrice = 180;
    private const int SixStarPrice = 240;
    private const int WeaponPrice = 40;
    private const int WeaponCoatingItemType = 32;

    internal static bool IsCoatingShop(uint shopId) =>
        shopId is FiveStarShopId or SixStarShopId or WeaponShopId;

    internal static int BasePrice(uint shopId) => shopId switch
    {
        FiveStarShopId => FiveStarPrice,
        SixStarShopId => SixStarPrice,
        WeaponShopId => WeaponPrice,
        _ => 0
    };

    /// <summary>Rack of not-yet-owned coatings, newest first.</summary>
    internal static List<ClientShopGoods> BuildRack(uint shopId, Character character) => shopId switch
    {
        FiveStarShopId or SixStarShopId => BuildFashionRack(shopId, character),
        WeaponShopId => BuildWeaponRack(character),
        _ => []
    };

    private static List<ClientShopGoods> BuildFashionRack(uint shopId, Character character)
    {
        int quality = shopId == FiveStarShopId ? 5 : 6;
        int price = BasePrice(shopId);
        Dictionary<int, FashionTable> fashions = TableReaderV2.Parse<FashionTable>()
            .Where(fashion => fashion.Quality == quality && fashion.Series != 9000)
            .GroupBy(fashion => fashion.Id)
            .ToDictionary(group => group.Key, group => group.First());
        HashSet<int> owned = character.Fashions
            .Where(fashion => !fashion.IsLock)
            .Select(fashion => (int)fashion.Id)
            .ToHashSet();
        List<int> order = ReadOrder(shopId == FiveStarShopId ? "FiveStarOrder" : "SixStarOrder",
            fashions.Values.OrderBy(fashion => fashion.Priority).ThenBy(fashion => fashion.Id)
                .Select(fashion => fashion.Id).ToList());

        List<ClientShopGoods> rack = [];
        for (int index = order.Count - 1; index >= 0 && rack.Count < RackSize; index--)
        {
            int fashionId = order[index];
            if (owned.Contains(fashionId) || !fashions.TryGetValue(fashionId, out FashionTable? fashion)
                || fashion.Quality != quality)
                continue;
            rack.Add(Goods((uint)fashionId, rack.Count, 4, fashionId, price));
        }

        return rack;
    }

    private static List<ClientShopGoods> BuildWeaponRack(Character character)
    {
        Dictionary<int, ItemTable> items = TableReaderV2.Parse<ItemTable>()
            .Where(item => item.ItemType == WeaponCoatingItemType
                && item.SubTypeParams.Count > 0 && item.SubTypeParams[0] > 0)
            .GroupBy(item => item.Id)
            .ToDictionary(group => group.Key, group => group.First());
        HashSet<int> owned = character.WeaponFashions.Select(fashion => (int)fashion.Id).ToHashSet();
        List<int> order = ReadOrder("WeaponOrder",
            items.Values.OrderBy(item => item.Id).Select(item => item.Id).ToList());

        List<ClientShopGoods> rack = [];
        for (int index = order.Count - 1; index >= 0 && rack.Count < RackSize; index--)
        {
            int itemId = order[index];
            if (!items.TryGetValue(itemId, out ItemTable? item) || owned.Contains(item.SubTypeParams[0]))
                continue;
            rack.Add(Goods(checked((uint)itemId), rack.Count, 1, itemId, WeaponPrice));
        }

        return rack;
    }

    private static ClientShopGoods Goods(uint id, int slot, int rewardType, int templateId, int price) => new()
    {
        Id = id,
        Priority = checked((uint)(slot + 1)),
        BuyTimesLimit = 1,
        RewardGoods = new() { TemplateId = checked((uint)templateId), Count = 1, RewardType = rewardType },
        ConsumeList = [new() { Id = Currency, Count = checked((uint)price) }]
    };

    /// <summary>Publish queue for one shop, oldest first; table rows seen for the first time are appended.</summary>
    private static List<int> ReadOrder(string key, List<int> candidatesOldestFirst)
    {
        string path = OrderPath();
        JObject? state = ReadState(path);
        HashSet<int> current = candidatesOldestFirst.ToHashSet();
        List<int> order = state?[key] is JArray stored
            ? stored.Values<int>().Distinct().Where(current.Contains).ToList()
            : [];

        HashSet<int> seen = order.ToHashSet();
        foreach (int id in candidatesOldestFirst.Where(id => !seen.Contains(id)))
            order.Add(id);

        if (state?[key] is not JArray existing || existing.Count != order.Count)
            WriteOrder(path, state, key, order);
        return order;
    }

    private static string OrderPath()
    {
        string releasePath = JsonSnapshot.ResolvePath("Configs/coating_release.json");
        return Path.Combine(Path.GetDirectoryName(releasePath) ?? "Resources/Configs", OrderName);
    }

    private static JObject? ReadState(string path)
    {
        try
        {
            return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void WriteOrder(string path, JObject? state, string key, List<int> order)
    {
        try
        {
            JObject target = state ?? new JObject
            {
                ["SchemaVersion"] = 1,
                ["Note"] = "Generated by AscNet: coating shop publishing order, oldest first. Not a retail catalog."
            };
            target[key] = new JArray(order);
            File.WriteAllText(path, target.ToString());
        }
        catch (Exception)
        {
            // Read-only deployments keep the in-memory order derived from the table.
        }
    }
}
