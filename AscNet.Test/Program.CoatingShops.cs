using AscNet.Common.Database;
using AscNet.Common.MsgPack;
using AscNet.Common.Util;
using AscNet.GameServer.Handlers;
using AscNet.Table.V2.share.fashion;
using AscNet.Table.V2.share.item;

namespace AscNet.Test;

internal static partial class Program
{
    /// <summary>
    /// AscNet policy: the coating shops (507 = 5-star, 508 = 6-star, 509 = weapon) are rolling racks of eight
    /// not-yet-owned coatings, newest first. Buying one removes it and refills the rack from the queue.
    /// </summary>
    private static void ValidateCoatingShops()
    {
        using MongoCollectionOverride noOpStages = MongoCollectionOverride.InstallNoOpStageCollection();
        using MongoCollectionOverride storage = MongoCollectionOverride.InstallForDailySignInCompatibility(
            out _, out _, out _);
        const long uid = 468_950;
        Player player = CreateDrawCompatibilityPlayer(uid);
        player.PlayerData.Level = 80;
        Inventory inventory = CreateDrawCompatibilityInventory(uid,
            [new Item { Id = Inventory.HongKa, Count = 5000 }]);
        Character character = CreateDrawCompatibilityCharacter(uid);
        character.Fashions = [];
        character.WeaponFashions = [];
        using LoopbackSessionHarness harness = new(character, player, inventory, "coating-shops");
        harness.Session.stage = CreateLoginAccountCompatibilityStage(uid);

        Dictionary<int, FashionTable> fashions = TableReaderV2.Parse<FashionTable>()
            .GroupBy(fashion => fashion.Id)
            .ToDictionary(group => group.Key, group => group.First());
        Dictionary<int, ItemTable> items = TableReaderV2.Parse<ItemTable>()
            .GroupBy(item => item.Id)
            .ToDictionary(group => group.Key, group => group.First());
        int packetId = 468_950;
        GetShopInfoResponse Shop(uint shopId)
        {
            int sequence = packetId++;
            InvokeRegisteredRequestHandler(nameof(GetShopInfoRequest), harness.Session, sequence,
                new GetShopInfoRequest { Id = shopId });
            GetShopInfoResponse response = ReadResponsePayload<GetShopInfoResponse>(harness, sequence,
                nameof(GetShopInfoResponse), $"coating shop {shopId}", maxPacketsToRead: 32);
            AssertEqual(0, response.Code, $"coating shop {shopId} opens");
            return response;
        }

        BuyResponse Buy(uint shopId, uint goodsId)
        {
            int sequence = packetId++;
            InvokeRegisteredRequestHandler(nameof(BuyRequest), harness.Session, sequence,
                new BuyRequest { ShopId = shopId, GoodsId = goodsId, Count = 1 });
            return ReadResponsePayload<BuyResponse>(harness, sequence, nameof(BuyResponse),
                $"coating shop {shopId} purchase", maxPacketsToRead: 64);
        }

        foreach ((uint shopId, int rewardType, int price) in new[]
                 {
                     (507u, 4, 180), (508u, 4, 240), (509u, 1, 40)
                 })
        {
            GetShopInfoResponse shop = Shop(shopId);
            AssertEqual(8, shop.ClientShop.GoodsList.Count, $"coating shop {shopId} rack size");
            AssertEqual(8, shop.ClientShop.GoodsList.Select(goods => goods.Id).Distinct().Count(),
                $"coating shop {shopId} rack ids are unique");
            foreach (var goods in shop.ClientShop.GoodsList)
            {
                AssertEqual(rewardType, goods.RewardGoods.RewardType, $"coating shop {shopId} reward type");
                AssertEqual(goods.Id, goods.RewardGoods.TemplateId, $"coating shop {shopId} goods id is the reward id");
                AssertEqual(1, goods.ConsumeList.Count, $"coating shop {shopId} single currency");
                AssertEqual(5, goods.ConsumeList[0].Id, $"coating shop {shopId} currency");
                AssertEqual((uint)price, goods.ConsumeList[0].Count, $"coating shop {shopId} price");
                if (shopId == 509u)
                    AssertEqual(32, items[(int)goods.RewardGoods.TemplateId].ItemType,
                        "weapon rack holds item type 32");
                else
                    AssertEqual(shopId == 507u ? 5 : 6, fashions[(int)goods.RewardGoods.TemplateId].Quality,
                        $"coating shop {shopId} rack quality");
            }
        }

        // Buying the front fashion coating replaces it with a different coating.
        List<uint> fashionBefore = Shop(508).ClientShop.GoodsList.Select(goods => goods.Id).ToList();
        uint purchasedFashion = fashionBefore[0];
        AssertEqual(0, Buy(508, purchasedFashion).Code, "6-star purchase succeeds");
        AssertEqual(true, character.Fashions.Any(fashion => !fashion.IsLock && fashion.Id == purchasedFashion),
            "purchased coating is owned");
        List<uint> fashionAfter = Shop(508).ClientShop.GoodsList.Select(goods => goods.Id).ToList();
        AssertEqual(8, fashionAfter.Count, "fashion rack refills after a purchase");
        AssertEqual(false, fashionAfter.Contains(purchasedFashion), "purchased coating leaves the rack");

        // The weapon rack tracks WeaponFashions by the item's SubTypeParams[0], not the item id.
        List<uint> weaponBefore = Shop(509).ClientShop.GoodsList.Select(goods => goods.Id).ToList();
        uint purchasedWeapon = weaponBefore[0];
        int weaponFashionId = items[(int)purchasedWeapon].SubTypeParams[0];
        AssertEqual(0, Buy(509, purchasedWeapon).Code, "weapon purchase succeeds");
        AssertEqual(true, character.WeaponFashions.Any(fashion => fashion.Id == weaponFashionId),
            "purchased weapon coating is owned");
        List<uint> weaponAfter = Shop(509).ClientShop.GoodsList.Select(goods => goods.Id).ToList();
        AssertEqual(8, weaponAfter.Count, "weapon rack refills after a purchase");
        AssertEqual(false, weaponAfter.Contains(purchasedWeapon), "purchased weapon coating leaves the rack");
    }
}
