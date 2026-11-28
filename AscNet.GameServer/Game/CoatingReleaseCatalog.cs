using AscNet.Common.Util;
using AscNet.Table.V2.share.fashion;
using AscNet.Table.V2.share.item;
using AscNet.Table.V2.share.robot;
using Newtonsoft.Json.Linq;

namespace AscNet.GameServer.Game;

/// <summary>
/// AscNet policy, not recovered retail behaviour: the purchase coating tab lists only the coatings the current
/// client table revision added, so a table import publishes the new coatings without hand-authored catalog rows.
///
/// The revision boundary lives in <c>Configs/coating_release.json</c> (previous revision's Fashion ids). When the
/// Fashion table changes, the difference is rolled forward into <c>Configs/coating_release_cache.json</c>, so a
/// later revision diffs against its immediate predecessor instead of accumulating every historic coating.
/// No captured traffic or installed-client file is read at runtime.
/// </summary>
internal static class CoatingReleaseCatalog
{
    private const string ReleasePath = "Configs/coating_release.json";
    private const string CacheName = "coating_release_cache.json";
    private const int SellableQuality = 6;
    private const int WeaponCoatingItemType = 32;

    internal static List<JObject> Build()
    {
        string releasePath = JsonSnapshot.ResolvePath(ReleasePath);
        JObject release = JObject.Parse(File.ReadAllText(releasePath));
        string cachePath = Path.Combine(Path.GetDirectoryName(releasePath) ?? "Resources/Configs", CacheName);

        int currency = release.Value<int?>("CurrencyId") ?? 5;
        int tag = release.Value<int?>("Tag") ?? 15;
        int characterPrice = release.Value<int?>("CharacterCoatingPrice") ?? 240;
        int weaponPrice = release.Value<int?>("WeaponCoatingPrice") ?? 40;
        int priorityBase = release.Value<int?>("PriorityBase") ?? 3200;
        int priorityStep = release.Value<int?>("PriorityStep") ?? 100;

        List<FashionTable> fashions = TableReaderV2.Parse<FashionTable>();
        List<int> currentIds = fashions.Select(fashion => fashion.Id).Distinct().OrderBy(id => id).ToList();
        string fingerprint = Fingerprint(currentIds);

        JObject? cache = ReadCache(cachePath);
        List<int> addedIds;
        if (cache?.Value<string>("FashionFingerprint") == fingerprint && cache["NewFashionIds"] is JArray cached)
            addedIds = cached.Values<int>().ToList();
        else
        {
            // The cache's full id list is the previous revision we published from; the shipped file seeds it once.
            IEnumerable<int> previous = cache?["FashionIds"] is JArray seen
                ? seen.Values<int>()
                : release["FashionIds"]?.Values<int>() ?? Enumerable.Empty<int>();
            HashSet<int> known = previous.ToHashSet();
            addedIds = currentIds.Where(id => !known.Contains(id)).ToList();
            WriteCache(cachePath, fingerprint, currentIds, addedIds);
        }

        if (addedIds.Count == 0)
            return [];

        Dictionary<int, FashionTable> byId = fashions.GroupBy(fashion => fashion.Id)
            .ToDictionary(group => group.Key, group => group.First());
        Dictionary<int, int> characterByWeapon = TableReaderV2.Parse<RobotTable>()
            .Where(robot => robot.WeaponFashion is > 0)
            .GroupBy(robot => robot.WeaponFashion!.Value)
            .ToDictionary(group => group.Key, group => group.First().CharacterId);
        Dictionary<int, ItemTable> newestWeaponByCharacter = TableReaderV2.Parse<ItemTable>()
            .Where(item => item.ItemType == WeaponCoatingItemType
                && item.SubTypeParams.Count > 0
                && characterByWeapon.ContainsKey(item.SubTypeParams[0]))
            .GroupBy(item => characterByWeapon[item.SubTypeParams[0]])
            .ToDictionary(group => group.Key, group => group.OrderByDescending(item => item.Id).First());

        List<JObject> packages = [];
        foreach ((int addedId, int index) in addedIds.OrderBy(id => id).Select((id, i) => (id, i)))
        {
            if (!byId.TryGetValue(addedId, out FashionTable? fashion)
                || fashion.Quality < SellableQuality || fashion.GiftId == 0)
                continue;
            int priority = priorityBase + index * priorityStep * 2;
            packages.Add(Package((uint)fashion.Id, fashion.Name, characterPrice, priority, 4, fashion.Id, currency, tag));
            if (newestWeaponByCharacter.TryGetValue(fashion.CharacterId, out ItemTable? weapon))
                packages.Add(Package((uint)weapon.Id, weapon.Name, weaponPrice, priority + priorityStep, 1, weapon.Id, currency, tag));
        }

        return packages;
    }

    private static JObject Package(uint id, string name, int price, int priority, int rewardType, int templateId,
        int currency, int tag) => new()
    {
        ["Enabled"] = true,
        ["Id"] = id,
        ["TimeToInvalid"] = 0,
        ["TimeToShelve"] = 0,
        ["TimeToUnShelve"] = 0,
        ["BuyLimitTimes"] = 1,
        ["ConsumeId"] = currency,
        ["ConsumeCount"] = price,
        ["RewardGoodsList"] = new JArray(new JObject
        {
            ["RewardType"] = rewardType,
            ["TemplateId"] = templateId,
            ["Count"] = 1,
            ["Level"] = 0,
            ["Quality"] = 0,
            ["Grade"] = 0,
            ["Breakthrough"] = 0,
            ["ConvertFrom"] = 0,
            ["IsGift"] = false,
            ["RewardMulti"] = 0,
            ["Id"] = 0
        }),
        ["DailyRewardGoodsList"] = JValue.CreateNull(),
        ["FirstRewardGoods"] = JValue.CreateNull(),
        ["ExtraRewardGoods"] = JValue.CreateNull(),
        ["Name"] = name,
        ["Desc"] = name,
        ["Icon"] = string.Empty,
        ["UiType"] = 8,
        ["SignInId"] = 0,
        ["Tag"] = tag,
        ["Priority"] = priority,
        ["ClientResetInfo"] = JValue.CreateNull(),
        ["IsUseMail"] = false,
        ["NormalDiscounts"] = JValue.CreateNull(),
        ["DiscountShowStr"] = JValue.CreateNull(),
        ["MutexPurchaseIds"] = JValue.CreateNull(),
        ["CanMultiply"] = false,
        ["FashionLabel"] = JValue.CreateNull(),
        ["SkipId"] = 0,
        ["Conditions"] = JValue.CreateNull(),
        ["PrePurchaseId"] = 0,
        ["PurchaseSignInInfo"] = JValue.CreateNull(),
        ["SelectDataForClient"] = JValue.CreateNull(),
        ["CompanyPackage"] = 0,
        ["CompanyPackageCount"] = 0,
        ["DailyRewardSupplementGetConsumeItemId"] = 0,
        ["TargetMonthlyCard"] = 0,
        ["MonthlyCardAddDailyCount"] = 0
    };

    private static string Fingerprint(IEnumerable<int> ids) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(string.Join(',', ids))));

    private static JObject? ReadCache(string path)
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

    private static void WriteCache(string path, string fingerprint, List<int> ids, List<int> addedIds)
    {
        try
        {
            JObject cache = new()
            {
                ["SchemaVersion"] = 1,
                ["Note"] = "Generated by AscNet: previous table revision + the coatings published for the current one.",
                ["FashionFingerprint"] = fingerprint,
                ["FashionIds"] = new JArray(ids),
                ["NewFashionIds"] = new JArray(addedIds)
            };
            File.WriteAllText(path, cache.ToString());
        }
        catch (Exception)
        {
            // A read-only deployment falls back to diffing the shipped baseline on every start.
        }
    }
}
