using System.Globalization;
using AscNet.Common.Database;
using AscNet.Common.MsgPack;
using AscNet.Common.Util;
using AscNet.GameServer.Handlers;
using AscNet.Logging;
using AscNet.Table.V2.client.draw;
using AscNet.Table.V2.share.character;
using AscNet.Table.V2.share.character.quality;
using AscNet.Table.V2.share.draw;
using AscNet.Table.V2.share.equip;
using AscNet.Table.V2.share.item;
using AscNet.Table.V2.share.partner;

namespace AscNet.GameServer.Game;

internal static partial class DrawManager
{
    internal const int CatalogUnavailableCode = 1;
    private const int MinDrawItemShowQuality = 3;
    // Standard weapon and CUB target pools are client-table families, not a server catalog: the
    // protocol fixes the tab the client renders them under, and DrawScene's type column tags the
    // family (2 = weapon, 3 = CUB).
    private const int WeaponDrawGroupId = 4;
    private const int CubDrawGroupId = 22;
    private const int WeaponDrawSceneType = 2;
    private const int CubDrawSceneType = 3;
    private const string WeaponDrawBanner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Weapon.prefab";
    private const string CubDrawBanner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Cub.prefab";
    private static readonly List<DrawSceneTable> DrawScenes = TableReaderV2.Parse<DrawSceneTable>();
    private static readonly List<DrawPreviewTable> DrawPreviews = TableReaderV2.Parse<DrawPreviewTable>();
    private static readonly List<DrawPredictTable> DrawPredictions = TableReaderV2.Parse<DrawPredictTable>();
    private static readonly Dictionary<int, DrawSceneTable> DrawScenesById = DrawScenes.ToDictionary(x => x.Id);
    private static readonly Dictionary<int, DrawPreviewTable> DrawPreviewsById = DrawPreviews.ToDictionary(x => x.Id);
    private static readonly Dictionary<int, DrawProbShowTable> DrawProbShowsById = TableReaderV2.Parse<DrawProbShowTable>().ToDictionary(x => x.DrawId);
    // Declared here (not in the rules partial) because BuildDrawTemplates runs from the field
    // initializer below, before the rules file's fields exist.
    private static readonly Dictionary<int, double> TargetProbabilityById =
        TableReaderV2.Parse<DrawAimProbabilityTable>()
            .Where(row => !string.IsNullOrWhiteSpace(row.UpProbabilityPercent))
            .ToDictionary(row => row.Id, row => Probability(row.UpProbabilityPercent!));
    private static readonly List<CharacterTable> Characters = TableReaderV2.Parse<CharacterTable>();
    private static readonly List<CharacterQualityTable> CharacterQualities = TableReaderV2.Parse<CharacterQualityTable>();
    private static readonly List<EquipTable> Equips = TableReaderV2.Parse<EquipTable>();
    private static readonly List<ItemTable> Items = TableReaderV2.Parse<ItemTable>();
    private static readonly HashSet<int> DrawWaferShowIds = TableReaderV2.Parse<DrawWaferShowTable>().Select(x => x.Id).ToHashSet();
    private static readonly List<PartnerTable> Partners = TableReaderV2.Parse<PartnerTable>();
    // Explicit non-retail local policy: missing server drop/guarantee configuration.
    private static readonly int MemberTargetAGuarantee = GetMemberTargetGuarantee("Guaranteed A-Rank");
    private static readonly int MemberTargetSGuarantee = GetMemberTargetGuarantee("Guaranteed S-Rank");
    private static readonly Dictionary<int, int> CharacterMinQualityById = CharacterQualities
        .GroupBy(x => x.CharacterId).ToDictionary(x => x.Key, x => x.Min(row => row.Quality));
    private sealed record MemberTargetPool(double[] Weights, int[][] Goods, int[] A, int[] B, int[] OtherA, int Target, double TargetChance);
    private static readonly Lazy<Dictionary<int, MemberTargetPool>> MemberTargetPools = new(BuildMemberTargetPools);

    // Server-owned 4.7 draw catalog derived from the current client draw tables and the official
    // Kuro article 5308 event periods (see Scripts/sync_tables_4_7.py). Identity, target, official
    // window, and guarantee bound are authoritative; currency/cost/banner/tag/type/priority/order
    // are inherited from DrawManager's generic category templates below.
    private static readonly List<DrawServerCatalogTable> DrawServerCatalog = TableReaderV2.Parse<DrawServerCatalogTable>();

    // 4.6 retail 0801 catalog. Presentation and scheduling are server-pushed fields;
    // reward pools remain derived from the installed client tables below.
    private static readonly DrawGroupInfo[] GroupTemplates = BuildGroupTemplates(
    [
        new DrawGroupInfo
        {
            BannerBeginTime = 1632470400,
            BannerEndTime = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            UseItemId = 50000,
            SwitchDrawIdCount = 14,
            UseTenDrawOnSaleTimes = 0,
            UseDrawIdDict = new() { [0] = 101 },
            Id = 1,
            Priority = 9000,
            ResetTime = 0.0,
            StartTime = 0,
            EndTime = 0,
            Order = 1,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 4,
            OptionalDrawIdList = [101, 3000, 3001, 3002, 3003, 3004, 3005, 3006, 3007, 3008, 3010, 3012, 3014, 3016, 3018, 3020, 3022, 3024, 3026, 3028, 3030, 3032, 3034, 3036],
            TransformSuitList = [],
            Type = 1,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 0,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 0,
        },
        new DrawGroupInfo
        {
            BannerBeginTime = 0,
            BannerEndTime = 0,
            BottomTimes = 17,
            MaxBottomTimes = 30,
            UseItemId = 50001,
            SwitchDrawIdCount = 0,
            UseTenDrawOnSaleTimes = 0,
            UseDrawIdDict = new() { [0] = 201 },
            Id = 2,
            Priority = 1000,
            ResetTime = 0.0,
            StartTime = 0,
            EndTime = 0,
            Order = 1,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaboration07.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 4,
            OptionalDrawIdList = [201],
            TransformSuitList = [],
            Type = 0,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 0,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 0,
        },
        new DrawGroupInfo
        {
            BannerBeginTime = 1784246400,
            BannerEndTime = 0,
            BottomTimes = 26,
            MaxBottomTimes = 30,
            UseItemId = 50003,
            SwitchDrawIdCount = 32,
            UseTenDrawOnSaleTimes = 0,
            // Default selection is filled in once the derived weapon draws exist (see the
            // static constructor): the newest active target pool wins, and a catalog-pinned
            // banner keeps its slot.
            UseDrawIdDict = new() { },
            Id = 4,
            Priority = 500,
            ResetTime = 0.0,
            StartTime = 0,
            EndTime = 0,
            Order = 1,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Weapon.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 1,
            // Weapon target pools are derived from DrawScene/DrawPreview; the static
            // constructor replaces this with the draws resolved for the group.
            OptionalDrawIdList = [],
            TransformSuitList = [],
            Type = 0,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 0,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 0,
        },
        new DrawGroupInfo
        {
            BannerBeginTime = 1783580400,
            BannerEndTime = 1784789940,
            BottomTimes = 47,
            MaxBottomTimes = 60,
            UseItemId = 50005,
            SwitchDrawIdCount = 36,
            UseTenDrawOnSaleTimes = 0,
            UseDrawIdDict = new() { [0] = 1496 },
            Id = 12,
            Priority = 14000,
            ResetTime = 0.0,
            Order = 1002,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterNormalV4P5.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 3,
            OptionalDrawIdList = [1495, 1496, 1497],
            TransformSuitList = [],
            Type = 8,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 1,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 0,
        },
        new DrawGroupInfo
        {
            BannerBeginTime = 1783580400,
            BannerEndTime = 1784789940,
            BottomTimes = 100,
            MaxBottomTimes = 100,
            UseItemId = 50005,
            SwitchDrawIdCount = 10,
            UseTenDrawOnSaleTimes = 0,
            UseDrawIdDict = new() { [0] = 0 },
            Id = 13,
            Priority = 13000,
            ResetTime = 0.0,
            Order = 1001,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterFateV4P5.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 3,
            OptionalDrawIdList = [2489, 2490, 2491],
            TransformSuitList = [],
            Type = 8,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 1,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 0,
        },
        new DrawGroupInfo
        {
            BannerBeginTime = 1649923200,
            BannerEndTime = 0,
            BottomTimes = 10,
            MaxBottomTimes = 10,
            UseItemId = 50005,
            SwitchDrawIdCount = 4,
            UseTenDrawOnSaleTimes = 0,
            UseDrawIdDict = new() { [0] = 4003 },
            Id = 16,
            Priority = 100,
            ResetTime = 0.0,
            StartTime = 0,
            EndTime = 0,
            Order = 1,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Frame.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 4,
            OptionalDrawIdList = [4001, 4003, 4005, 4007, 4009, 4011, 4013],
            TransformSuitList = [],
            Type = 2,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 0,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 8005,
        },
        new DrawGroupInfo
        {
            BannerBeginTime = 1784246400,
            BannerEndTime = 1787094000,
            BottomTimes = 20,
            MaxBottomTimes = 20,
            UseItemId = 50009,
            SwitchDrawIdCount = 31,
            UseTenDrawOnSaleTimes = 0,
            // Default selection is filled in once the derived CUB draws exist (see the
            // static constructor).
            UseDrawIdDict = new() { },
            Id = 22,
            Priority = 8000,
            ResetTime = 0.0,
            StartTime = 0,
            EndTime = 0,
            Order = 1,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Cub.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 7,
            // CUB target pools are derived from DrawScene/DrawPreview; the static constructor
            // replaces this with the draws resolved for the group.
            OptionalDrawIdList = [],
            TransformSuitList = [],
            Type = 8,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 0,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 8006,
        },
        new DrawGroupInfo
        {
            BannerBeginTime = 1784246400,
            BannerEndTime = 1787094000,
            BottomTimes = 59,
            MaxBottomTimes = 60,
            UseItemId = 50005,
            SwitchDrawIdCount = 0,
            UseTenDrawOnSaleTimes = 0,
            UseDrawIdDict = new() { [0] = 1499 },
            Id = 35,
            Priority = 19000,
            ResetTime = 0.0,
            StartTime = 0,
            EndTime = 0,
            Order = 5004,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterNormalV4P5.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 9,
            OptionalDrawIdList = [1499],
            TransformSuitList = [],
            Type = 2,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 0,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 0,
        },
        new DrawGroupInfo
        {
            BannerBeginTime = 1784246400,
            BannerEndTime = 1787094000,
            BottomTimes = 100,
            MaxBottomTimes = 100,
            UseItemId = 50005,
            SwitchDrawIdCount = 0,
            UseTenDrawOnSaleTimes = 0,
            UseDrawIdDict = new() {  },
            Id = 36,
            Priority = 18000,
            ResetTime = 0.0,
            StartTime = 0,
            EndTime = 0,
            Order = 5003,
            SwitchDrawIdActivityId = 0,
            MaxSwitchDrawIdCount = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterFateV4P5.prefab",
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab",
            Tag = 9,
            OptionalDrawIdList = [2493],
            TransformSuitList = [],
            Type = 2,
            ExtraRewardId = 0,
            ExtraRewardCycleTimes = 0,
            ShowPredictType = 0,
            TenDrawOnSales = new() {  },
            TagBlackListDrawIds = [],
            ConditionId = 0,
        }
    ]);

    private static readonly DrawInfo[] DrawTemplates = BuildDrawTemplates(
    [
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 71,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 101,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() {  },
            ResourceIds = new() {  },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 13,
            BottomTimes = 17,
            MaxBottomTimes = 30,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 201,
            GroupId = 2,
            DrawType = 1,
            UseItemId = 50001,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaboration07.prefab",
            Resources = new() {  },
            ResourceIds = new() {  },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 47,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 1495,
            GroupId = 12,
            DrawType = 3,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1783580400,
            EndTime = 1784789940,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterNormalV4P5.prefab",
            Resources = new() {  },
            ResourceIds = new() { [1] = 1141004 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [5, 6, 2],
            PurchaseId = [1969, 2063, 2064, 2059, 2060, 2061, 2062, 2065, 2066, 2067, 2068, 2069, 2070, 2072],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 47,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 1496,
            GroupId = 12,
            DrawType = 3,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1783580400,
            EndTime = 1784789940,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterNormalV4P5.prefab",
            Resources = new() {  },
            ResourceIds = new() { [1] = 1021006 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [5, 6, 2],
            PurchaseId = [1969, 2063, 2064, 2059, 2060, 2061, 2062, 2065, 2066, 2067, 2068, 2069, 2070, 2072],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 47,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 1497,
            GroupId = 12,
            DrawType = 3,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1783580400,
            EndTime = 1784789940,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterNormalV4P5.prefab",
            Resources = new() {  },
            ResourceIds = new() { [1] = 1241003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [5, 6, 2],
            PurchaseId = [1969, 2063, 2064, 2059, 2060, 2061, 2062, 2065, 2066, 2067, 2068, 2069, 2070, 2072],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = true,
            IsShowBubble = true,
            UseTenDrawOnSaleTimes = 0,
            Id = 1499,
            GroupId = 35,
            DrawType = 3,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1784246400,
            EndTime = 1787094000,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterNormalV4P5.prefab",
            Resources = new() {  },
            ResourceIds = new() { [1] = 1401003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [5, 6, 2],
            PurchaseId = [1969, 2085, 2086, 2081, 2087, 2090, 2084, 2091, 2082, 2088, 2092, 2083, 2089, 2094],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 100,
            MaxBottomTimes = 100,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 2489,
            GroupId = 13,
            DrawType = 3,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1783580400,
            EndTime = 1784789940,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterFateV4P5.prefab",
            Resources = new() {  },
            ResourceIds = new() { [1] = 1141004 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [5, 6, 2],
            PurchaseId = [1969, 2063, 2064, 2059, 2060, 2061, 2062, 2065, 2066, 2067, 2068, 2069, 2070, 2072],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 100,
            MaxBottomTimes = 100,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 2490,
            GroupId = 13,
            DrawType = 3,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1783580400,
            EndTime = 1784789940,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterFateV4P5.prefab",
            Resources = new() {  },
            ResourceIds = new() { [1] = 1021006 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [5, 6, 2],
            PurchaseId = [1969, 2063, 2064, 2059, 2060, 2061, 2062, 2065, 2066, 2067, 2068, 2069, 2070, 2072],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 100,
            MaxBottomTimes = 100,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 2491,
            GroupId = 13,
            DrawType = 3,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1783580400,
            EndTime = 1784789940,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterFateV4P5.prefab",
            Resources = new() {  },
            ResourceIds = new() { [1] = 1241003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [5, 6, 2],
            PurchaseId = [1969, 2063, 2064, 2059, 2060, 2061, 2062, 2065, 2066, 2067, 2068, 2069, 2070, 2072],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 100,
            MaxBottomTimes = 100,
            IsTriggerSpecified = false,
            IsShowShop = true,
            IsShowBubble = true,
            UseTenDrawOnSaleTimes = 0,
            Id = 2493,
            GroupId = 36,
            DrawType = 3,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1784246400,
            EndTime = 1787094000,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterFateV4P5.prefab",
            Resources = new() {  },
            ResourceIds = new() { [1] = 1401003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [5, 6, 2],
            PurchaseId = [1969, 2085, 2086, 2081, 2087, 2090, 2084, 2091, 2082, 2088, 2092, 2083, 2089, 2094],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3000,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterLee.png" },
            ResourceIds = new() { [1] = 1011002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 15,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3001,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterLucia.png" },
            ResourceIds = new() { [1] = 1021002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 20,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3002,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterLiv.png" },
            ResourceIds = new() { [1] = 1031002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3003,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterBianca.png" },
            ResourceIds = new() { [1] = 1041002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3004,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterKamui.png" },
            ResourceIds = new() { [1] = 1061002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3005,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterKarenina.png" },
            ResourceIds = new() { [1] = 1071002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3006,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 0,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterWatanabe.png" },
            ResourceIds = new() { [1] = 1081002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3007,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1632470400,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterWatanabe2.png" },
            ResourceIds = new() { [1] = 1081003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3008,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1633680000,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterAyla.png" },
            ResourceIds = new() { [1] = 1091002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3010,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1637049600,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterSophia.png" },
            ResourceIds = new() { [1] = 1111002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3012,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1639641600,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterChrome.png" },
            ResourceIds = new() { [1] = 1121002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 38,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3014,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1646035200,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterVera.png" },
            ResourceIds = new() { [1] = 1131002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3016,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1652688000,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterChangyu.png" },
            ResourceIds = new() { [1] = 1161002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3018,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1663142400,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterWanshi.png" },
            ResourceIds = new() { [1] = 1211002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3020,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1668585600,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterNo21.png" },
            ResourceIds = new() { [1] = 1221002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3022,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1702022400,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterBangbinata.png" },
            ResourceIds = new() { [1] = 1231002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3024,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1714982400,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterHanying.png" },
            ResourceIds = new() { [1] = 1241002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3026,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1720857600,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/UiDrawCollaborationNameNoctis.png" },
            ResourceIds = new() { [1] = 1251002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 12,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3028,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1739952000,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterDollbear.png" },
            ResourceIds = new() { [1] = 1291002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3030,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1739952000,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterBridget.png" },
            ResourceIds = new() { [1] = 1301002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3032,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1747188000,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterBaZhi.png" },
            ResourceIds = new() { [1] = 1311002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3034,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1754445600,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterJietawei.png" },
            ResourceIds = new() { [1] = 1341002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 60,
            MaxBottomTimes = 60,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 3036,
            GroupId = 1,
            DrawType = 1,
            UseItemId = 50000,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1762981200,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationBenchmarkRole.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/DrawCharacterJietawei.png" },
            ResourceIds = new() { [1] = 1371002 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [],
            PurchaseId = [],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 10,
            MaxBottomTimes = 10,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 4001,
            GroupId = 16,
            DrawType = 1,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1649923200,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Frame.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/UiDrawCollaborationNameKamu1.png" },
            ResourceIds = new() { [1] = 1511003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [6],
            PurchaseId = [90289, 90291],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 10,
            MaxBottomTimes = 10,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 4003,
            GroupId = 16,
            DrawType = 1,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1652688000,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Frame.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/UiDrawCollaborationNameQu1.png" },
            ResourceIds = new() { [1] = 1521003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [6],
            PurchaseId = [90289, 90291],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 10,
            MaxBottomTimes = 10,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 4005,
            GroupId = 16,
            DrawType = 1,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1663142400,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Frame.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/UiDrawCollaborationNameSailinna1.png" },
            ResourceIds = new() { [1] = 1531003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [6],
            PurchaseId = [90289, 90291],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 10,
            MaxBottomTimes = 10,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 4007,
            GroupId = 16,
            DrawType = 1,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1674086400,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Frame.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/UiDrawCollaborationNameLuolan1.png" },
            ResourceIds = new() { [1] = 1541003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [6],
            PurchaseId = [90289, 90291],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 10,
            MaxBottomTimes = 10,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 4009,
            GroupId = 16,
            DrawType = 1,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1683360000,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Frame.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/UiDrawCollaborationNamePulao1.png" },
            ResourceIds = new() { [1] = 1551003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [6],
            PurchaseId = [90289, 90291],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 10,
            MaxBottomTimes = 10,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 4011,
            GroupId = 16,
            DrawType = 1,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1689148800,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Frame.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/UiDrawCollaborationNameHakama1.png" },
            ResourceIds = new() { [1] = 1561003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [6],
            PurchaseId = [90289, 90291],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
        new DrawInfo
        {
            TodayCount = 0,
            TotalCount = 0,
            BottomTimes = 10,
            MaxBottomTimes = 10,
            IsTriggerSpecified = false,
            IsShowShop = false,
            IsShowBubble = false,
            UseTenDrawOnSaleTimes = 0,
            Id = 4013,
            GroupId = 16,
            DrawType = 1,
            UseItemId = 50005,
            UseItemCount = 250,
            DailyLimitTimes = 0,
            ActivityLimitTimes = 0,
            StartTime = 1695196800,
            EndTime = 0,
            Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Frame.prefab",
            Resources = new() { [3] = "Assets/Product/Texture/Image/DrawCollaborationName/UiDrawCollaborationNameNuoan1.png" },
            ResourceIds = new() { [1] = 1571003 },
            BtnDrawCount = [1, 10],
            ShowPriority = 0,
            PurchaseUiType = [6],
            PurchaseId = [90289, 90291],
            ExPurchaseIds = [],
            CapacityCheckType = 0,
            UpGoodsId = 0,
            GroupSubType = 0,
        },
    ]);
    
    private readonly record struct DrawRotationWindow(int TimeId, long StartTime, long EndTime, int[] CharacterIds);

    /// <summary>Derive scheduled banner identity from the client preview and the
    /// official event window; category-specific cost and presentation follow the
    /// corresponding existing draw conventions.</summary>
    private static DrawInfo BuildServerCatalogDraw(DrawServerCatalogTable row)
    {
        DrawInfo draw = row.Category switch
        {
            "Themed" or "Collab" => new DrawInfo
            {
                DrawType = 3,
                UseItemId = 50005,
                UseItemCount = 250,
                Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterNormalV4P5.prefab",
                IsShowShop = false,
                IsShowBubble = false,
                BtnDrawCount = [1, 10],
            },
            "Fate" or "CollabFate" => new DrawInfo
            {
                DrawType = 3,
                UseItemId = 50005,
                UseItemCount = 250,
                Banner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/UiDrawCollaborationCharacterFateV4P5.prefab",
                IsShowShop = false,
                IsShowBubble = false,
                BtnDrawCount = [1, 10],
            },
            "Weapon" or "CollabWeapon" => CreateWeaponDrawTemplate(),
            "Cub" => CreateCubDrawTemplate(),
            "Otherworld" => CreateCubDrawTemplate(0),
            _ => throw new InvalidOperationException($"DrawServerCatalog has unknown category {row.Category}")
        };
        // AscNet local policy (not recovered retail binding): collab banners display the paid
        // ItemCombine primary; earned 50021-50023 fund it through Inventory.PlanCombinedCost.
        if (row.Category is "Collab" or "CollabFate")
            draw.UseItemCount = 175; // Official Kurumi ticket cost.
        draw.UseItemId = row.Category switch
        {
            "Collab" or "CollabFate" => 50017,
            "CollabWeapon" => 50018,
            "Otherworld" => 50019,
            _ => draw.UseItemId,
        };
        draw.Id = row.Id;
        draw.GroupId = row.GroupId;
        draw.ResourceIds = new() { [1] = row.TargetId };
        draw.StartTime = row.StartTime;
        draw.EndTime = row.EndTime;
        draw.MaxBottomTimes = row.MaxBottomTimes;
        draw.BottomTimes = row.MaxBottomTimes;
        return draw;
    }

    private static DrawGroupInfo BuildServerCatalogGroup(DrawServerCatalogTable row)
    {
        DrawInfo draw = BuildServerCatalogDraw(row);
        DrawGroupInfo group = new()
        {
            UseItemId = draw.UseItemId,
            Banner = draw.Banner,
            UiPrefab = "UiDraw",
            UiBackGround = "Assets/Product/Ui/ComponentPrefab/DrawBackGround/DrawBackGround01.prefab"
        };
        group.Id = row.GroupId;
        group.Tag = row.Tag;
        group.Type = row.Type;
        group.Priority = row.Priority;
        // Client tabs sort banners by Order descending (XDrawTabBtnEntity:InsertDrawGroupList).
        // Priority only orders the list before that per-tab sort.
        group.Order = row.Order;
        group.StartTime = row.StartTime;
        group.EndTime = row.EndTime;
        group.MaxBottomTimes = row.MaxBottomTimes;
        group.BottomTimes = row.MaxBottomTimes;
        group.OptionalDrawIdList = [row.Id];
        group.UseDrawIdDict = new() { [0] = row.Id };
        return group;
    }

    private static DrawGroupInfo[] BuildGroupTemplates(DrawGroupInfo[] baseGroups)
    {
        List<DrawGroupInfo> groups = [.. baseGroups];
        foreach (DrawServerCatalogTable row in DrawServerCatalog)
        {
            DrawGroupInfo? existing = groups.FirstOrDefault(group => group.Id == row.GroupId);
            if (existing is null)
            {
                groups.Add(BuildServerCatalogGroup(row));
            }
            else
            {
                // A new season may share a group with an expired banner; retain
                // historical draws but present the current season's tab/window.
                if (!existing.OptionalDrawIdList.Contains(row.Id))
                    existing.OptionalDrawIdList.Add(row.Id);
                existing.UseDrawIdDict.TryAdd(0, row.Id);
                // EndTime 0 is an unbounded (missing-calendar) season and outlasts any dated one.
                if (existing.EndTime != 0 && (row.EndTime == 0 || row.EndTime > existing.EndTime))
                {
                    existing.EndTime = row.EndTime;
                    existing.Tag = row.Tag;
                    existing.Type = row.Type;
                    existing.Priority = row.Priority;
                    existing.Order = row.Order;
                }
            }
        }
        return groups.ToArray();
    }

    private static DrawInfo[] BuildDrawTemplates(DrawInfo[] templates)
    {
        List<DrawInfo> result = [.. templates];
        DrawInfo normalTemplate = result.Single(x => x.GroupId == 35);
        DrawInfo fateTemplate = result.Single(x => x.GroupId == 36);

        foreach (DrawRotationWindow window in ResolveRotationWindows())
        {
            if (!DrawProbShowsById.TryGetValue(normalTemplate.Id, out DrawProbShowTable? normalProfile)
                || !DrawProbShowsById.TryGetValue(fateTemplate.Id, out DrawProbShowTable? fateProfile)
                || !TryResolveRotationDraws(window, normalProfile, fateProfile, out DrawPreviewTable[] normal, out DrawPreviewTable[] fate))
                continue;

            foreach (DrawPreviewTable preview in normal)
                AddRotationDraw(result, normalTemplate, preview, 12, window);
            foreach (DrawPreviewTable preview in fate)
                AddRotationDraw(result, fateTemplate, preview, 13, window);
        }

        foreach (DrawServerCatalogTable row in DrawServerCatalog)
        {
            if (result.All(draw => draw.Id != row.Id))
                result.Add(BuildServerCatalogDraw(row));
        }

        AddDerivedTargetDraws(result, WeaponDrawSceneType, WeaponDrawGroupId, CreateWeaponDrawTemplate);
        AddDerivedTargetDraws(result, CubDrawSceneType, CubDrawGroupId, () => CreateCubDrawTemplate());
        RemoveDuplicateTargetDraws(result, WeaponDrawGroupId);
        RemoveDuplicateTargetDraws(result, CubDrawGroupId);

        return result.ToArray();
    }

    // AscNet policy (missing retail calendar), not recovered retail behavior: the client tables
    // hold several target banners that share one target and differ only in their companion pool
    // and aim profile — 373/379 both target 2606001, and most CUB families ship a 100% directed
    // pool next to an 80% selectable one. Retail separated those by date, but no server calendar
    // exists, so both stay active and the client's target picker lists the same target twice.
    // Keep one banner per target: a catalog-scheduled banner wins (it is the one retail dated),
    // then the selectable (below 100%) pool, then the newest window, then the higher draw id.
    private static void RemoveDuplicateTargetDraws(List<DrawInfo> draws, int groupId)
    {
        HashSet<int> targets = [];
        foreach (DrawInfo draw in draws
            .Where(draw => draw.GroupId == groupId)
            .OrderByDescending(IsCatalogScheduled)
            .ThenByDescending(IsSelectableTarget)
            .ThenByDescending(draw => draw.StartTime)
            .ThenByDescending(draw => draw.Id)
            .ToList())
        {
            if (!targets.Add(draw.ResourceIds.GetValueOrDefault(1)))
                draws.Remove(draw);
        }
    }

    private static bool IsCatalogScheduled(DrawInfo draw) =>
        DrawServerCatalog.Any(row => row.Id == draw.Id && row.GroupId == draw.GroupId);

    // A 100% rate means the banner only ever yields its target, so it is the directed variant of
    // the same family; the below-100% banner is the one the player picks from.
    private static bool IsSelectableTarget(DrawInfo draw) =>
        TargetProbabilityById.GetValueOrDefault(draw.Id) < 1.0;

    // Standard target pools are client-table data: every DrawScene row of the family is one
    // banner whose ModelId is the target, and DrawPreview/DrawProbShow carry that banner's pool
    // and quality profile. Deriving them keeps the switchable list in step with the installed
    // tables. DrawServerCatalog rows are added first because a catalog row owns both the group (a
    // collab weapon or Otherworld CUB pool sits in its own group) and the official window, so an
    // id it claims is skipped here.
    private static void AddDerivedTargetDraws(List<DrawInfo> draws, int sceneType, int groupId, Func<DrawInfo> template)
    {
        foreach (DrawSceneTable scene in DrawScenes)
        {
            if (scene.Type != sceneType || draws.Any(draw => draw.Id == scene.Id)) continue;
            if (!DrawPreviewsById.TryGetValue(scene.Id, out DrawPreviewTable? preview)
                || preview.UpGoodsId.Count == 0
                || preview.UpGoodsId[0] != scene.ModelId
                || !DrawProbShowsById.ContainsKey(scene.Id))
            {
                continue;
            }

            DrawInfo draw = template();
            draw.Id = scene.Id;
            draw.GroupId = groupId;
            draw.ResourceIds = new() { [1] = scene.ModelId };
            draws.Add(draw);
        }
    }

    private static DrawInfo CreateWeaponDrawTemplate() => new()
    {
        DrawType = 2,
        UseItemId = 50003,
        UseItemCount = 250,
        Banner = WeaponDrawBanner,
        IsShowShop = false,
        IsShowBubble = false,
        BtnDrawCount = [1, 10],
        PurchaseUiType = [5, 6, 2],
    };

    // CUB pools keep the client's capacity pre-check (every 4.6-4.9 CUB banner carries it);
    // the Otherworld pool is the one catalog entry that did not.
    private static DrawInfo CreateCubDrawTemplate(int capacityCheckType = 1) => new()
    {
        DrawType = 3,
        UseItemId = 50009,
        UseItemCount = 250,
        Banner = CubDrawBanner,
        IsShowShop = false,
        IsShowBubble = false,
        BtnDrawCount = [1, 10],
        CapacityCheckType = capacityCheckType,
    };

    private static void AddRotationDraw(
        List<DrawInfo> draws,
        DrawInfo source,
        DrawPreviewTable preview,
        int groupId,
        DrawRotationWindow window)
    {
        DrawInfo? draw = draws.SingleOrDefault(x => x.Id == preview.Id);
        if (draw is null)
        {
            draw = Clone(source);
            draw.Id = preview.Id;
            draw.GroupId = groupId;
            draw.IsShowShop = false;
            draw.IsShowBubble = false;
            draw.ResourceIds = new() { [1] = preview.UpGoodsId.Single() };
            draws.Add(draw);
        }

        draw.StartTime = window.StartTime;
        draw.EndTime = window.EndTime;
    }

    private static List<DrawRotationWindow> ResolveRotationWindows()
    {
        List<DrawRotationWindow> result = [];
        foreach (DrawPredictTable prediction in DrawPredictions)
        {
            if (prediction.TimeId <= 0
                || prediction.StartTime <= 0
                || prediction.EndTime <= prediction.StartTime
                || prediction.CharacterId.Count == 0
                || prediction.CharacterId.Distinct().Count() != prediction.CharacterId.Count)
            {
                continue;
            }

            result.Add(new(
                prediction.TimeId,
                prediction.StartTime,
                prediction.EndTime,
                prediction.CharacterId.ToArray()));
        }

        return result;
    }


    private static bool TryResolveRotationDraws(
        DrawRotationWindow window,
        DrawProbShowTable normalProfile,
        DrawProbShowTable fateProfile,
        out DrawPreviewTable[] normal,
        out DrawPreviewTable[] fate)
    {
        if (normalProfile.Name.SequenceEqual(fateProfile.Name)
            && normalProfile.ProbShow.SequenceEqual(fateProfile.ProbShow))
        {
            normal = fate = [];
            return false;
        }

        HashSet<int> targets = window.CharacterIds.ToHashSet();
        var candidates = DrawPreviews
            .Where(preview => preview.UpGoodsId.Count == 1
                && preview.GoodsId.Count >= targets.Count - 1
                && targets.SetEquals(preview.UpGoodsId.Concat(preview.GoodsId.Take(targets.Count - 1)))
                && DrawScenesById.TryGetValue(preview.Id, out DrawSceneTable? scene)
                && scene.ModelId == preview.UpGoodsId[0])
            .ToArray();

        // DrawProbShow defines the banner's probability profile; scene prefabs may be shared by both variants.
        normal = candidates
            .Where(preview => DrawProbShowsById.TryGetValue(preview.Id, out DrawProbShowTable? profile)
                && profile.Name.SequenceEqual(normalProfile.Name)
                && profile.ProbShow.SequenceEqual(normalProfile.ProbShow))
            .OrderBy(preview => Array.IndexOf(window.CharacterIds, preview.UpGoodsId[0]))
            .ToArray();
        fate = candidates
            .Where(preview => DrawProbShowsById.TryGetValue(preview.Id, out DrawProbShowTable? profile)
                && profile.Name.SequenceEqual(fateProfile.Name)
                && profile.ProbShow.SequenceEqual(fateProfile.ProbShow))
            .OrderBy(preview => Array.IndexOf(window.CharacterIds, preview.UpGoodsId[0]))
            .ToArray();

        return normal.Length == targets.Count
            && fate.Length == targets.Count
            && normal.Select(x => x.UpGoodsId[0]).ToHashSet().SetEquals(targets)
            && fate.Select(x => x.UpGoodsId[0]).ToHashSet().SetEquals(targets);
    }


    private static readonly Dictionary<int, DrawGroupInfo> GroupsById = GroupTemplates.ToDictionary(x => x.Id);
    private static readonly Dictionary<int, DrawInfo> DrawsById = DrawTemplates.ToDictionary(x => x.Id);
    private static readonly Dictionary<int, List<DrawInfo>> DrawsByGroup = DrawTemplates.GroupBy(x => x.GroupId).ToDictionary(x => x.Key, x => x.OrderBy(y => y.Id).ToList());

    static DrawManager()
    {
        // AscNet automation: a group's selectable list is exactly the draws the templates resolve for that
        // group — the remaining hand-written rows, the DrawPredict rotation windows, the DrawServerCatalog
        // rows, and the weapon/CUB target pools derived from DrawScene/DrawPreview. Retail froze the same
        // ids in the client's DrawTabs; deriving them here means a new catalog row, rotation window, or
        // client banner shows up without editing this file. Send-time filtering still drops draws whose
        // window, pity law, or reward pool is unavailable.
        foreach (DrawGroupInfo group in GroupTemplates)
        {
            if (DrawsByGroup.TryGetValue(group.Id, out List<DrawInfo>? groupDraws) && groupDraws.Count > 0)
                group.OptionalDrawIdList = [.. groupDraws.Select(draw => draw.Id)];
            group.TagBlackListDrawIds.Clear();
            // A derived target group has no hand-written default: it starts on the newest active
            // pool (latest scheduled window, then highest id).
            if (group.Id is WeaponDrawGroupId or CubDrawGroupId)
            {
                DrawInfo? newest = DrawsByGroup[group.Id].Where(IsActive)
                    .OrderByDescending(draw => draw.StartTime).ThenByDescending(draw => draw.Id).FirstOrDefault();
                if (newest is not null) group.UseDrawIdDict[0] = newest.Id;
            }
        }

        foreach (DrawGroupInfo group in GroupTemplates)
        {
            group.BottomTimes = 0;
            group.SwitchDrawIdCount = 0;
            if (group.Id is 12 or 13)
            {
                List<DrawInfo> draws = DrawsByGroup[group.Id];
                group.StartTime = draws.Min(draw => draw.StartTime);
                group.EndTime = draws.Max(draw => draw.EndTime);
            }
        }

        foreach (DrawInfo draw in DrawTemplates)
        {
            draw.TodayCount = 0;
            draw.TotalCount = 0;
            draw.BottomTimes = 0;
        }
    }

    internal static Func<DateTimeOffset> UtcNow = () => DateTimeOffset.UtcNow;
    private static long Now() => UtcNow().ToUnixTimeSeconds();
    private static bool IsActive(DrawGroupInfo group) => (group.StartTime == 0 || group.StartTime <= Now()) && (group.EndTime == 0 || Now() < group.EndTime);
    private static bool IsActive(DrawInfo draw) => GroupsById.TryGetValue(draw.GroupId, out DrawGroupInfo? group) && IsActive(group) && HasAvailablePityLaw(draw) && (draw.StartTime == 0 || draw.StartTime <= Now()) && (draw.EndTime == 0 || Now() < draw.EndTime);
    private static bool HasActiveDraws(DrawGroupInfo group) =>
        DrawsByGroup.TryGetValue(group.Id, out List<DrawInfo>? draws) && draws.Any(IsActive);

    public static List<DrawGroupInfo> GetDrawGroupInfos(Player player)
    {
        EnsureState(player);
        return GroupTemplates.Where(IsActive).Where(HasActiveDraws).Select(group =>
        {
            DrawGroupInfo value = Clone(group);
            List<DrawInfo> activeDraws = DrawsByGroup[group.Id].Where(IsActive).ToList();
            if (group.Id is 12 or 13)
            {
                value.BannerBeginTime = activeDraws.Min(x => x.StartTime);
                value.BannerEndTime = activeDraws.Max(x => x.EndTime);
                value.StartTime = value.BannerBeginTime;
                value.EndTime = value.BannerEndTime;
                value.OptionalDrawIdList = activeDraws.Select(x => x.Id).ToList();
            }
            else if (DrawServerCatalog.Any(row => row.GroupId == group.Id && row.GroupId is not (4 or 22)))
            {
                value.BannerBeginTime = activeDraws.Min(x => x.StartTime);
                value.BannerEndTime = activeDraws.Any(x => x.EndTime == 0) ? 0 : activeDraws.Max(x => x.EndTime);
                value.StartTime = value.BannerBeginTime;
                value.EndTime = value.BannerEndTime;
                value.OptionalDrawIdList = activeDraws.Select(x => x.Id).ToList();
            }
            else
                value.OptionalDrawIdList = value.OptionalDrawIdList.Where(id =>
                    DrawsById.TryGetValue(id, out DrawInfo? draw) && IsActive(draw)).ToList();
            value.UseDrawIdDict = GetSelections(player, group);
            value.SwitchDrawIdCount = player.DrawState.SwitchCountByGroup.GetValueOrDefault(group.Id);
            DrawInfo selected = GetSelected(player, group);
            DrawInfo status = BuildDrawInfo(selected, player);
            value.BottomTimes = status.BottomTimes;
            value.MaxBottomTimes = status.MaxBottomTimes;
            return value;
        }).ToList();
    }

    public static List<(int DrawGroupId, int Priority)> GetDrawHistoryGroups() => GroupTemplates.Where(IsActive).Where(HasActiveDraws).Select(x => (x.Id, x.Priority)).ToList();

    public static (int BottomTimes, int MaxBottomTimes) GetDrawHistoryStatus(Player player, int groupId, int groupSubType)
    {
        if (!GroupsById.TryGetValue(groupId, out DrawGroupInfo? group) || !IsActive(group) || !HasActiveDraws(group)) return (0, 0);
        DrawInfo draw = DrawsByGroup[groupId].FirstOrDefault(x => x.GroupSubType == groupSubType) ?? GetSelected(player, group);
        DrawInfo status = BuildDrawInfo(draw, player);
        return (status.BottomTimes, status.MaxBottomTimes);
    }

    public static List<(RewardGoods RewardGoods, long DrawTime)> GetDrawHistory(Player player, int groupId, int groupSubType)
    {
        EnsureState(player);
        return player.DrawState.HistoryByGroup.TryGetValue(groupId, out PlayerDrawHistoryGroupState? history)
            && history.HistoryBySubType.TryGetValue(groupSubType, out List<PlayerDrawHistoryRecord>? entries)
            ? entries.Select(x => (Clone(x.RewardGoods), x.DrawTime)).ToList() : [];
    }

    public static void RecordDrawHistory(Player player, int drawId, IEnumerable<RewardGoods> rewards)
    {
        if (!DrawsById.TryGetValue(drawId, out DrawInfo? draw) || !IsActive(draw)) return;
        EnsureState(player);
        PlayerDrawHistoryGroupState group = player.DrawState.HistoryByGroup.GetValueOrDefault(draw.GroupId) ?? new();
        player.DrawState.HistoryByGroup[draw.GroupId] = group;
        List<PlayerDrawHistoryRecord> entries = group.HistoryBySubType.GetValueOrDefault(draw.GroupSubType) ?? [];
        group.HistoryBySubType[draw.GroupSubType] = entries;
        long now = Now();
        entries.AddRange(rewards.Select(x => new PlayerDrawHistoryRecord { RewardGoods = Clone(x), DrawTime = now }));
        if (entries.Count > 100) entries.RemoveRange(0, entries.Count - 100);
    }

    private static readonly Lazy<int> MemberTargetCalibrationActivityId = new(() =>
        TableReaderV2.Parse<DrawActivityTargetShowTable>()
            .Where(row => row.Id > 0 && !string.IsNullOrWhiteSpace(row.BannerPrefab))
            .Select(row => row.Id).DefaultIfEmpty().Max());
    // Upstream derivation: the S constructs featured by the group-1 banners. The 4.9 client renders the
    // picker from this set; deriving it from the whole character table made the panel list nothing.
    private static readonly Lazy<int[]> MemberTargetCalibrationTargets = new(() =>
        MemberTargetPools.Value.Values.SelectMany(pool => pool.Goods[0]).Distinct().Order().ToArray());
    // Extracted from installed GuideData's UiNewDrawMain PanelBanner/<group>/PanelSwitchS targets.
    private static readonly Lazy<int> MemberTargetCalibrationGuideId = new(() =>
        TableReaderV2.Parse<DrawCalibrationGuideTable>().Single(row => row.DrawGroupId == 1).GuideGroupId);
    // AscNet policy toggle: the retail entitlement is a single use. Set ASCNET_UNLIMITED_CALIBRATION=1 to
    // keep the entry enabled and re-arm it on every re-selection instead.
    private static readonly bool UnlimitedCalibration =
        Environment.GetEnvironmentVariable("ASCNET_UNLIMITED_CALIBRATION") == "1";

    private static readonly Logger log = new(typeof(DrawManager), LogLevel.DEBUG, LogLevel.DEBUG);

    public static List<DrawAdjustActivityInfo> GetDrawAdjustActivityInfos(Player player)
    {
        if (MemberTargetCalibrationActivityId.Value == 0 || MemberTargetCalibrationTargets.Value.Length == 0
            || !GroupsById.TryGetValue(1, out var group) || !IsActive(group) || !HasActiveDraws(group))
        {
            log.Debug($"MemberTargetCalibration hidden: activityId={MemberTargetCalibrationActivityId.Value} " +
                $"roster={MemberTargetCalibrationTargets.Value.Length} " +
                $"groupActive={GroupsById.TryGetValue(1, out DrawGroupInfo? probe) && IsActive(probe)} " +
                $"hasActiveDraws={HasActiveDraws(probe ?? new DrawGroupInfo())}");
            return [];
        }
        int targetId = player.DrawState?.MemberTargetCalibrationTargetId ?? 0;
        DrawAdjustActivityInfo info = new()
        {
            ActivityId = MemberTargetCalibrationActivityId.Value,
            DrawGroupId = 1,
            ActivityStatus = 1,
            // Retail semantics by default: one lifetime use, reported as remaining = AdjustTimes - TargetTimes.
            // ASCNET_UNLIMITED_CALIBRATION=1 switches to the AscNet policy of unlimited re-selection, which
            // reports zero consumed uses so the client keeps the entry enabled.
            AdjustTimes = UnlimitedCalibration ? 999 : 1,
            TargetTimes = UnlimitedCalibration
                ? 0
                : (player.DrawState?.MemberTargetCalibrationConsumed == true ? 1 : 0),
            TargetId = MemberTargetCalibrationTargets.Value.Contains(targetId) ? targetId : 0,
            // XDrawActivityTargetInfo:UpdateData assigns both counts unconditionally, so they must always be
            // present: a missing key left the client's switch limit nil and GetSwitchTargetCount threw,
            // aborting the picker before it built any grid. 0 means unlimited switching to the client.
            MaxSwitchDrawIdCount = group.MaxSwitchDrawIdCount,
            SwitchDrawIdCount = player.DrawState?.SwitchCountByGroup.GetValueOrDefault(1) ?? 0,
            EffectTargetTemplateIds = [.. MemberTargetCalibrationTargets.Value]
        };
        log.Debug($"MemberTargetCalibration served: activity={info.ActivityId} adjust={info.AdjustTimes} " +
            $"target={info.TargetTimes} targetId={info.TargetId} roster={info.EffectTargetTemplateIds.Count} " +
            $"switch={info.SwitchDrawIdCount}/{info.MaxSwitchDrawIdCount}");
        return [info];
    }

    public static int SetMemberTargetCalibration(Player player, int activityId, int targetId)
    {
        if (activityId != MemberTargetCalibrationActivityId.Value || activityId == 0) return 20018027;
        DrawAdjustActivityInfo? activity = GetDrawAdjustActivityInfos(player).FirstOrDefault();
        if (activity is null) return 20018026;
        if (targetId != 0 && !MemberTargetCalibrationTargets.Value.Contains(targetId)) return 20018024;
        if (activity.TargetId == targetId) return 0;
        if (activity.TargetTimes >= activity.AdjustTimes) return 20018025;
        // Local tutorial-before-use policy keeps the one-shot banner available for its introduction.
        if (targetId != 0 && player.PlayerData.GuideData?.Contains(MemberTargetCalibrationGuideId.Value) != true)
            return 20019007;
        EnsureState(player);
        int previous = player.DrawState.MemberTargetCalibrationTargetId;
        bool previousConsumed = player.DrawState.MemberTargetCalibrationConsumed;
        player.DrawState.MemberTargetCalibrationTargetId = targetId;
        // AscNet policy: re-arm the calibration so the next character pull is forced to the newly selected
        // target. Retail keeps the single-use entitlement, so only the unlimited policy clears the mark.
        if (UnlimitedCalibration)
            player.DrawState.MemberTargetCalibrationConsumed = false;
        try { player.SaveChecked(); }
        catch
        {
            player.DrawState.MemberTargetCalibrationTargetId = previous;
            player.DrawState.MemberTargetCalibrationConsumed = previousConsumed;
            throw;
        }
        return 0;
    }
    public static List<DrawInfo> GetDrawInfosByGroup(int groupId, Player player) => DrawsByGroup.TryGetValue(groupId, out List<DrawInfo>? draws) && GroupsById.TryGetValue(groupId, out DrawGroupInfo? group) && IsActive(group) ? draws.Where(IsActive).Select(x => BuildDrawInfo(x, player)).ToList() : [];
    public static DrawInfo? GetDrawInfoById(int drawId, Player player) => DrawsById.TryGetValue(drawId, out DrawInfo? draw) && IsActive(draw) ? BuildDrawInfo(draw, player) : null;
    public static int GetProgressForDrawIds(Player player, IEnumerable<int> drawIds)
    {
        if (player.DrawState is null)
            return 0;

        return drawIds
            .Select(drawId => DrawsById.GetValueOrDefault(drawId)?.GroupId)
            .Where(groupId => groupId.HasValue)
            .Select(groupId => groupId!.Value)
            .Distinct()
            .Sum(groupId => GetPersistedGroupProgress(player.DrawState, groupId));
    }


    public static int SetUseDrawId(Player player, int drawId)
    {
        if (!DrawsById.TryGetValue(drawId, out DrawInfo? draw) || !IsActive(draw)) return 0;
        EnsureState(player);
        PlayerDrawSelectionState selections = player.DrawState.SelectedDrawByGroup.GetValueOrDefault(draw.GroupId) ?? new();
        player.DrawState.SelectedDrawByGroup[draw.GroupId] = selections;
        selections.Slots[GetSelectionSlot(draw)] = drawId;
        return player.DrawState.SwitchCountByGroup[draw.GroupId] = player.DrawState.SwitchCountByGroup.GetValueOrDefault(draw.GroupId) + 1;
    }

    public static DrawInfo? ApplyDrawProgress(Player player, int drawId, int count)
    {
        if (count <= 0 || !DrawsById.TryGetValue(drawId, out DrawInfo? draw) || !IsActive(draw)) return null;
        EnsureState(player);
        int pityCount = GetPityCount(player, draw.GroupId);
        PlayerDrawProgress progress = GetProgress(player, drawId);
        progress.TodayCount += count;
        progress.TotalCount += count;
        player.DrawState.PityCountByGroup[draw.GroupId] = pityCount + count;
        return BuildDrawInfo(draw, player);
    }

    public static int GetGroupByDrawId(int drawId) => DrawsById.TryGetValue(drawId, out DrawInfo? draw) && IsActive(draw) ? draw.GroupId : 0;

    public static List<RewardGoods> DrawDraw(Player player, int drawId, int pullOffset = 0)
    {
        if (!DrawsById.TryGetValue(drawId, out DrawInfo? draw) || !IsActive(draw)) return [];
        // Member draws run the shared pity engine; their per-banner reward
        // composition stays inside the member branch of RollDraw.
        if (draw.GroupId == 1 && !MemberTargetPools.Value.ContainsKey(drawId)) return [];
        // Each result advances its own pity round, including within a ten-pull.
        return [RollDraw(player, draw, Random.Shared)];
    }

    private static void EnsureState(Player player) => player.DrawState ??= new();
    private static PlayerDrawProgress GetProgress(Player player, int drawId)
    {
        EnsureState(player);
        PlayerDrawProgress value = player.DrawState.ProgressByDrawId.GetValueOrDefault(drawId) ?? new();
        player.DrawState.ProgressByDrawId[drawId] = value;
        return value;
    }

    private static int GetPityCount(Player player, int groupId)
    {
        EnsureState(player);
        if (player.DrawState.PityCountByGroup.TryGetValue(groupId, out int count))
            return count;

        count = DrawsByGroup.TryGetValue(groupId, out List<DrawInfo>? draws)
            ? draws.Sum(draw => GetProgress(player, draw.Id).TotalCount)
            : 0;
        player.DrawState.PityCountByGroup[groupId] = count;

        return count;
    }
    private static int GetPersistedGroupProgress(PlayerDrawState state, int groupId)
    {
        if (state.PityCountByGroup.TryGetValue(groupId, out int progress))
            return progress;

        return DrawsByGroup.TryGetValue(groupId, out List<DrawInfo>? draws)
            ? draws.Sum(draw => state.ProgressByDrawId.GetValueOrDefault(draw.Id)?.TotalCount ?? 0)
            : 0;
    }


    private static Dictionary<int, int> GetSelections(Player player, DrawGroupInfo group)
    {
        EnsureState(player);
        Dictionary<int, int> defaults = group.UseDrawIdDict
            .Where(x => DrawsById.TryGetValue(x.Value, out DrawInfo? draw) && IsActive(draw))
            .ToDictionary();
        if (player.DrawState.SelectedDrawByGroup.TryGetValue(group.Id, out PlayerDrawSelectionState? selections))
        {
            foreach ((int slot, int drawId) in selections.Slots)
                if (DrawsById.TryGetValue(drawId, out DrawInfo? draw) && IsActive(draw))
                    defaults[slot] = drawId;
        }
        if (defaults.Count == 0)
            defaults[0] = DrawsByGroup[group.Id].First(IsActive).Id;
        return defaults;
    }

    private static DrawInfo GetSelected(Player player, DrawGroupInfo group)
    {
        foreach (int id in GetSelections(player, group).OrderByDescending(x => x.Key).Select(x => x.Value))
            if (DrawsById.TryGetValue(id, out DrawInfo? draw) && draw.GroupId == group.Id && IsActive(draw)) return draw;
        return DrawsByGroup[group.Id].First(IsActive);
    }

    private static int GetSelectionSlot(DrawInfo draw)
    {
        DrawGroupInfo group = GroupsById[draw.GroupId];
        foreach ((int slot, int id) in group.UseDrawIdDict) if (id == draw.Id) return slot;
        if (group.TagBlackListDrawIds.Contains(draw.Id)) return draw.GroupId switch { 4 => 3, 22 => 4, _ => 0 };
        return 0;
    }

    private static DrawInfo BuildDrawInfo(DrawInfo template, Player player)
    {
        DrawInfo value = Clone(template);
        PlayerDrawProgress progress = GetProgress(player, template.Id);
        value.TodayCount = progress.TodayCount;
        value.TotalCount = progress.TotalCount;
        PlayerDrawPityRound round = GetPityRound(player, template, Random.Shared);
        value.MaxBottomTimes = round.Limit;
        value.BottomTimes = Math.Max(1, round.Limit - round.Misses);
        value.IsTriggerSpecified = round.GuaranteedTarget;
        return value;
    }

    private static PlayerMemberTargetPity GetMemberTargetPity(Player player)
    {
        EnsureState(player);
        if (player.DrawState.MemberTargetPity is not null) return player.DrawState.MemberTargetPity;
        int oldProgress = GetPityCount(player, 1);
        PlayerMemberTargetPity pity = new() { SinceS = Math.Max(0, oldProgress % MemberTargetSGuarantee) };
        List<PlayerDrawHistoryRecord> history = player.DrawState.HistoryByGroup.TryGetValue(1, out var group)
            ? group.HistoryBySubType.Values.SelectMany(x => x).OrderBy(x => x.DrawTime).ToList() : [];
        // Replay only when complete, or when a known S anchors both since-hit counters.
        int lastS = history.FindLastIndex(x => GetDrawCharacterQuality(x.RewardGoods) == 3);
        if (history.Count == oldProgress || lastS >= 0)
        {
            pity.SinceS = 0;
            foreach (PlayerDrawHistoryRecord entry in history.Skip(lastS >= 0 ? lastS : 0))
                AdvanceMemberTargetPity(pity, GetDrawCharacterQuality(entry.RewardGoods));
        }
        // An old history can violate the new guarantee; make the next pull due, not negative.
        pity.SinceS = Math.Min(pity.SinceS, MemberTargetSGuarantee - 1);
        pity.SinceAOrS = Math.Min(pity.SinceAOrS, MemberTargetAGuarantee - 1);
        return player.DrawState.MemberTargetPity = pity;
    }

    private static bool MemberHistoryHasRare(Player player) =>
        player.DrawState.HistoryByGroup.TryGetValue(1, out var group)
        && group.HistoryBySubType.Values.SelectMany(x => x).Any(x => GetDrawCharacterQuality(x.RewardGoods) == 3);

    private static int GetDrawCharacterQuality(RewardGoods reward) => CharacterMinQualityById.GetValueOrDefault(
        reward.ConvertFrom > 0 ? reward.ConvertFrom : reward.RewardType == (int)RewardType.Character ? reward.TemplateId : 0);

    private static void AdvanceMemberTargetPity(PlayerMemberTargetPity pity, int quality)
    {
        pity.SinceAOrS = quality >= 2 ? 0 : pity.SinceAOrS + 1;
        pity.SinceS = quality == 3 ? 0 : pity.SinceS + 1;
    }

    private static int GetMemberTargetGuarantee(string rank)
    {
        string rule = TableReaderV2.Parse<DrawGroupRuleTable>().Single(x => x.Id == 1).MainRules.Single(x => x.StartsWith(rank, StringComparison.Ordinal));
        return int.Parse(System.Text.RegularExpressions.Regex.Match(rule, @"\bevery (\d+) attempts\b").Groups[1].Value, CultureInfo.InvariantCulture);
    }

    private static bool TryParseDrawPercent(string? value, out double percent)
    {
        percent = 0;
        return value is not null && value.EndsWith('%')
            && double.TryParse(value.AsSpan(0, value.Length - 1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out percent)
            && double.IsFinite(percent) && percent >= 0 && percent <= 100;
    }

    private static Dictionary<int, MemberTargetPool> BuildMemberTargetPools()
    {
        var aim = TableReaderV2.Parse<DrawAimProbabilityTable>().ToDictionary(x => x.Id);
        var previewGoods = TableReaderV2.Parse<DrawPreviewGoodsTable>().ToDictionary(x => x.Id);
        Dictionary<int, MemberTargetPool> result = new();
        string[] categories = ["S-Rank Omniframe (Base Drop)", "A, B-Rank Omniframe", "Construct Shard", "4★ Equipment", "Overclock Material", "EXP Material", "Cog Box"];
        foreach (DrawInfo draw in DrawsByGroup[1])
        {
            DrawPreviewTable? preview = DrawPreviews.FirstOrDefault(x => x.Id == draw.Id);
            if (preview is null || !DrawProbShowsById.TryGetValue(draw.Id, out var probabilities)) continue;
            double[] weights = new double[categories.Length];
            bool valid = true;
            for (int i = 0; i < categories.Length; i++)
            {
                int index = probabilities.Name.IndexOf(categories[i]);
                if (index < 0 || index >= probabilities.ProbShow.Count || !TryParseDrawPercent(probabilities.ProbShow[index], out weights[i]) || weights[i] <= 0)
                    valid = false;
            }
            if (!valid) continue;
            int[] characters = preview.GoodsId.Concat(preview.UpGoodsId)
                .Select(id => previewGoods.GetValueOrDefault(id)?.TemplateId ?? 0)
                .Where(id => id > 0 && Character.IsOwnableCharacter((uint)id)).Distinct().ToArray();
            int[] a = characters.Where(id => CharacterMinQualityById.GetValueOrDefault(id) == 2).ToArray();
            int[] b = characters.Where(id => CharacterMinQualityById.GetValueOrDefault(id) == 1).ToArray();
            int target = preview.UpGoodsId.Select(id => previewGoods.GetValueOrDefault(id)?.TemplateId ?? 0).FirstOrDefault();
            double targetChance = 0;
            if (target != 0 && (!a.Contains(target) || !aim.TryGetValue(draw.Id, out var targetRow)
                || !TryParseDrawPercent(targetRow.UpProbabilityPercent, out targetChance))) continue;
            int[] otherA = a.Where(id => id != target).ToArray();
            int[][] goods =
            [
                characters.Where(id => CharacterMinQualityById.GetValueOrDefault(id) == 3).ToArray(),
                a.Concat(b).ToArray(),
                characters.Select(id => Characters.First(x => x.Id == id).ItemId).Where(Inventory.IsValidClientItemId).Distinct().ToArray(),
                Equips.Where(x => x.Type == 0 && x.Quality == 4 && Character.IsOwnableEquipTemplate(x) && DrawWaferShowIds.Contains(x.Id)).Select(x => x.Id).ToArray(),
                Items.Where(x => x.Id is 40110 or 40111 or 40112 or 40113 or 40114 && x.Quality >= MinDrawItemShowQuality).Select(x => x.Id).ToArray(),
                Items.Where(x => x.Id is 30011 or 30012 or 30013 or 30014 or 31101 or 31102 or 31103 or 31104 or 31201 or 31202 or 31203 or 31204 && x.Quality >= MinDrawItemShowQuality).Select(x => x.Id).ToArray(),
                Items.Where(x => x.Name.StartsWith("Cog Pack") && x.Quality >= MinDrawItemShowQuality).Select(x => x.Id).ToArray()
            ];
            if (goods.Any(x => x.Length == 0) || a.Length == 0 || b.Length == 0 || (targetChance < 100 && otherA.Length == 0)) continue;
            // The published profile mixes base S and guarantee-inclusive totals.
            // Local policy preserves base S exactly, then treats non-S figures as relative weights.
            double nonSTotal = weights.Skip(1).Sum();
            weights[0] /= 100;
            for (int i = 1; i < weights.Length; i++) weights[i] = (1 - weights[0]) * weights[i] / nonSTotal;
            result.Add(draw.Id, new(weights, goods, a, b, otherA, target, targetChance / 100));
        }
        return result;
    }

    public static bool HasRewardConfiguration(int drawId) => DrawsById.TryGetValue(drawId, out var draw)
        && HasAvailablePityLaw(draw) && (draw.GroupId != 1 || MemberTargetPools.Value.ContainsKey(drawId));

    // The shared pity engine (PityRounds[1]) decides rare/lower-rarity pulls and
    // owns the counters; this method only resolves the member reward composition.
    private static RewardGoods? DrawMemberReward(Player player, DrawInfo draw, bool rare, bool forceLower, double categoryRoll, double rankRoll, double targetRoll, double itemRoll)
    {
        if (!MemberTargetPools.Value.TryGetValue(draw.Id, out var pool)) return null;
        EnsureState(player);
        int category;
        if (rare)
        {
            category = 0;
        }
        else if (forceLower)
        {
            category = 1;
        }
        else
        {
            // Non-S categories roll on their conditional (non-S) share.
            double scaled = categoryRoll * (1 - pool.Weights[0]);
            category = 1;
            double cumulative = pool.Weights[1];
            while (category < pool.Weights.Length - 1 && scaled >= cumulative) cumulative += pool.Weights[++category];
        }
        int[] ids = pool.Goods[category];
        if (category == 1)
        {
            // Local policy: rank odds follow the visible full-character A/B pool counts.
            bool isA = forceLower || rankRoll < (double)pool.A.Length / (pool.A.Length + pool.B.Length);
            ids = isA ? pool.A : pool.B;
            if (isA && pool.Target != 0)
            {
                if (targetRoll < pool.TargetChance)
                    return Create(RewardType.Character, pool.Target, 1, 1);
                ids = pool.OtherA;
            }
        }
        RewardType type = category <= 1 ? RewardType.Character : category == 3 ? RewardType.Equip : RewardType.Item;
        int count = category == 2 ? rankRoll switch { < .10 => 18, < .35 => 6, _ => 2 } : category == 5 ? 3 : 1;
        int selectedS = player.DrawState.MemberTargetCalibrationTargetId;
        if (category == 0 && !player.DrawState.MemberTargetCalibrationConsumed
            && MemberTargetCalibrationActivityId.Value != 0
            && selectedS != 0 && MemberTargetCalibrationTargets.Value.Contains(selectedS))
        {
            player.DrawState.MemberTargetCalibrationConsumed = true;
            return Create(RewardType.Character, selectedS, 1, 1);
        }
        return Create(type, ids[(int)(itemRoll * ids.Length)], count, type is RewardType.Character or RewardType.Equip ? 1 : 0);
    }

    private static RewardGoods? DrawCharacterReward(DrawInfo draw, bool forceRare)
    {
        if ((forceRare || Random.Shared.Next(9860) < 50) && TryTargetCharacter(draw, out RewardGoods? target)) return target;
        int roll = Random.Shared.Next(9860);
        if (roll < 3656) return DrawCharacterShardReward(draw);
        if (roll < 6495) return DrawMemoryReward();
        if (roll < 7937) return DrawOverclockMaterialReward();
        if (roll < 8418) return DrawExpMaterialReward();
        return DrawCogBoxReward();
    }

    private static RewardGoods? DrawLegacyCharacterReward(DrawInfo draw, bool forceRare)
    {
        if ((forceRare || Random.Shared.NextDouble() < .015) && TryTargetCharacter(draw, out RewardGoods? target)) return target;
        double roll = Random.Shared.NextDouble();
        if (roll < .25) return DrawCharacterShardReward(draw);
        return roll < .58 ? DrawMemoryReward() : DrawFallbackItemReward();
    }

    private static RewardGoods? DrawEquipReward(DrawInfo draw, bool forceRare)
    {
        if ((forceRare || Random.Shared.Next(10000) < 400) && TryTargetEquip(draw, out RewardGoods? target)) return target;
        int roll = Random.Shared.Next(10000);
        if (roll < 450) return DrawRandomWeaponReward(6, draw.ResourceIds.GetValueOrDefault(1));
        if (roll < 600) return DrawPreviewEquipReward(draw) ?? DrawRandomWeaponReward(5);
        if (roll < 750) return DrawRandomWeaponReward(5, draw.ResourceIds.GetValueOrDefault(1));
        if (roll < 4090) return DrawRandomWeaponReward(4);
        if (roll < 6880) return DrawRandomWeaponReward(3);
        if (roll < 7815) return DrawCogBoxReward();
        return roll < 8750 ? DrawOverclockMaterialReward() : DrawExpMaterialReward();
    }

    private static bool TryTargetCharacter(DrawInfo draw, out RewardGoods? reward) { int id = draw.ResourceIds.GetValueOrDefault(1); reward = Characters.Any(x => x.Id == id) ? Create(RewardType.Character, id, 1, 1) : null; return reward is not null; }
    private static bool TryTargetEquip(DrawInfo draw, out RewardGoods? reward) { int id = draw.ResourceIds.GetValueOrDefault(1); reward = Equips.Any(x => x.Id == id && Character.IsOwnableEquipTemplate(x)) ? Create(RewardType.Equip, id, 1, 1) : null; return reward is not null; }
    private static RewardGoods? DrawPartnerReward(DrawInfo draw)
    {
        int id = draw.ResourceIds.GetValueOrDefault(1);
        return Partners.Any(x => x.Id == id) ? Create(RewardType.Partner, id, 1) : DrawFallbackItemReward();
    }
    private static RewardGoods? DrawCharacterShardReward(DrawInfo draw)
    {
        List<int> ids = DrawPreviews.FirstOrDefault(x => x.Id == draw.Id)?.GoodsId.Select(id => Characters.FirstOrDefault(x => x.Id == id)?.ItemId ?? 0).Where(Inventory.IsValidClientItemId).Distinct().ToList() ?? [];
        if (ids.Count == 0 && Characters.FirstOrDefault(x => x.Id == draw.ResourceIds.GetValueOrDefault(1)) is CharacterTable character && Inventory.IsValidClientItemId(character.ItemId)) ids.Add(character.ItemId);
        return ids.Count == 0 ? DrawFallbackItemReward() : Create(RewardType.Item, ids[Random.Shared.Next(ids.Count)], Random.Shared.Next(100) switch { < 10 => 18, < 35 => 6, _ => 2 });
    }
    private static RewardGoods? DrawMemoryReward() { List<EquipTable> pool = Equips.Where(x => x.Type == 0 && x.Quality == 4 && Character.IsOwnableEquipTemplate(x) && DrawWaferShowIds.Contains(x.Id)).ToList(); return pool.Count == 0 ? DrawFallbackItemReward() : Create(RewardType.Equip, pool[Random.Shared.Next(pool.Count)].Id, 1, 1); }
    private static RewardGoods? DrawPreviewEquipReward(DrawInfo draw) { List<int> ids = DrawPreviews.FirstOrDefault(x => x.Id == draw.Id)?.GoodsId.Where(id => Equips.Any(x => x.Id == id && Character.IsOwnableEquipTemplate(x))).ToList() ?? []; return ids.Count == 0 ? null : Create(RewardType.Equip, ids[Random.Shared.Next(ids.Count)], 1, 1); }
    private static RewardGoods? DrawRandomWeaponReward(int quality, int exclude = 0) { List<EquipTable> pool = Equips.Where(x => x.Type > 0 && x.Quality == quality && x.Id != exclude && Character.IsOwnableEquipTemplate(x)).ToList(); return pool.Count == 0 ? DrawFallbackItemReward() : Create(RewardType.Equip, pool[Random.Shared.Next(pool.Count)].Id, 1, 1); }
    private static RewardGoods? DrawOverclockMaterialReward() => DrawItemReward(x => x.Id is 40110 or 40111 or 40112 or 40113 or 40114 && x.Quality >= MinDrawItemShowQuality, 1);
    private static RewardGoods? DrawExpMaterialReward() => DrawItemReward(x => x.Id is 30011 or 30012 or 30013 or 30014 or 31101 or 31102 or 31103 or 31104 or 31201 or 31202 or 31203 or 31204 && x.Quality >= MinDrawItemShowQuality, 3);
    private static RewardGoods? DrawCogBoxReward() => DrawItemReward(x => x.Name.StartsWith("Cog Pack") && x.Quality >= MinDrawItemShowQuality, 1);
    private static RewardGoods? DrawFallbackItemReward() => DrawOverclockMaterialReward() ?? DrawCogBoxReward();
    private static RewardGoods? DrawItemReward(Func<ItemTable, bool> test, int count) { List<ItemTable> pool = Items.Where(test).ToList(); return pool.Count == 0 ? null : Create(RewardType.Item, pool[Random.Shared.Next(pool.Count)].Id, count); }
    private static RewardGoods Create(RewardType type, int id, int count, int level = 0) => new() { RewardType = (int)type, TemplateId = id, Count = count, Level = level, IsGift = false, RewardMulti = 0 };
    private static RewardGoods Clone(RewardGoods x) => new() { RewardType = x.RewardType, TemplateId = x.TemplateId, Count = x.Count, Level = x.Level, Quality = x.Quality, Grade = x.Grade, Breakthrough = x.Breakthrough, ConvertFrom = x.ConvertFrom, ShowQuality = x.ShowQuality, Id = x.Id, IsGift = x.IsGift, RewardMulti = x.RewardMulti };
    private static DrawGroupInfo Clone(DrawGroupInfo x) => new() { BannerBeginTime=x.BannerBeginTime, BannerEndTime=x.BannerEndTime, BottomTimes=x.BottomTimes, MaxBottomTimes=x.MaxBottomTimes, UseItemId=x.UseItemId, UseTenDrawOnSaleTimes=x.UseTenDrawOnSaleTimes, Id=x.Id, Priority=x.Priority, ResetTime=x.ResetTime, StartTime=x.StartTime, EndTime=x.EndTime, Order=x.Order, SwitchDrawIdActivityId=x.SwitchDrawIdActivityId, MaxSwitchDrawIdCount=x.MaxSwitchDrawIdCount, Banner=x.Banner, UiPrefab=x.UiPrefab, UiBackGround=x.UiBackGround, Tag=x.Tag, OptionalDrawIdList=[..x.OptionalDrawIdList], TagBlackListDrawIds=[..x.TagBlackListDrawIds], TenDrawOnSales=new(x.TenDrawOnSales), TransformSuitList=[..x.TransformSuitList], ConditionId=x.ConditionId, Type=x.Type, ExtraRewardId=x.ExtraRewardId, ExtraRewardCycleTimes=x.ExtraRewardCycleTimes, ShowPredictType=x.ShowPredictType };
    private static DrawInfo Clone(DrawInfo x) => new() { TodayCount=x.TodayCount, TotalCount=x.TotalCount, BottomTimes=x.BottomTimes, MaxBottomTimes=x.MaxBottomTimes, IsTriggerSpecified=x.IsTriggerSpecified, IsShowShop=x.IsShowShop, IsShowBubble=x.IsShowBubble, UseTenDrawOnSaleTimes=x.UseTenDrawOnSaleTimes, Id=x.Id, GroupId=x.GroupId, DrawType=x.DrawType, UseItemId=x.UseItemId, UseItemCount=x.UseItemCount, DailyLimitTimes=x.DailyLimitTimes, ActivityLimitTimes=x.ActivityLimitTimes, StartTime=x.StartTime, EndTime=x.EndTime, Banner=x.Banner, Resources=new(x.Resources), ResourceIds=new(x.ResourceIds), BtnDrawCount=[..x.BtnDrawCount], ShowPriority=x.ShowPriority, PurchaseUiType=[..x.PurchaseUiType], PurchaseId=[..x.PurchaseId], ExPurchaseIds=[..x.ExPurchaseIds], CapacityCheckType=x.CapacityCheckType, UpGoodsId=x.UpGoodsId, GroupSubType=x.GroupSubType };
}
