using AscNet.Common.Util;
using AscNet.GameServer.Handlers;
using AscNet.Table.V2.client.draw;
using AscNet.Table.V2.share.draw;

namespace AscNet.GameServer.Game;

/// <summary>
/// AscNet policy (not recovered retail behaviour): the draw catalog is derived from the installed
/// draw tables instead of a hand-written list. The core keeps the upstream hand-written catalog and
/// only switches to this file when a ServerMods mod enables the <c>draw.dynamic-catalog</c> feature,
/// so removing the mod restores the upstream catalog without editing DrawManager.cs again.
/// </summary>
internal static partial class DrawManager
{
    // Inputs this file needs that the upstream catalog construction does not keep around.
    // Lazily built because field-initializer order across partial declaration files is unspecified.
    private const int WeaponDrawGroupId = 4;
    private const int CubDrawGroupId = 22;
    private const int WeaponDrawSceneType = 2;
    private const int CubDrawSceneType = 3;
    private const string WeaponDrawBanner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Weapon.prefab";
    private const string CubDrawBanner = "Assets/Product/Ui/ComponentPrefab/DrawCollaboration/DrawCollaborationV1Cub.prefab";

    private static Dictionary<int, DrawPreviewTable>? drawPreviewsById;
    private static Dictionary<int, DrawPreviewTable> DrawPreviewsById => drawPreviewsById ??= DrawPreviews.ToDictionary(row => row.Id);

    private static Dictionary<int, double>? targetProbabilityById;
    private static Dictionary<int, double> TargetProbabilityById => targetProbabilityById ??=
        TableReaderV2.Parse<DrawAimProbabilityTable>()
            .Where(row => !string.IsNullOrWhiteSpace(row.UpProbabilityPercent))
            .ToDictionary(row => row.Id, row => Probability(row.UpProbabilityPercent!));
    private static DrawInfo[] BuildDynamicSeeds() => DynamicBuildDrawTemplates(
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

    /// <summary>Derive scheduled banner identity from the client preview and the
    /// official event window; category-specific cost and presentation follow the
    /// corresponding existing draw conventions.</summary>
    private static DrawInfo DynamicBuildServerCatalogDraw(DrawServerCatalogTable row)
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

    private static DrawGroupInfo DynamicBuildServerCatalogGroup(DrawServerCatalogTable row)
    {
        DrawInfo draw = DynamicBuildServerCatalogDraw(row);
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

    private static DrawGroupInfo[] DynamicBuildGroupTemplates(DrawGroupInfo[] baseGroups)
    {
        List<DrawGroupInfo> groups = [.. baseGroups];
        foreach (DrawServerCatalogTable row in DrawServerCatalog)
        {
            DrawGroupInfo? existing = groups.FirstOrDefault(group => group.Id == row.GroupId);
            if (existing is null)
            {
                groups.Add(DynamicBuildServerCatalogGroup(row));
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


    private static DrawInfo[] DynamicBuildDrawTemplates(DrawInfo[] templates)
    {
        List<DrawInfo> result = [.. templates];
        DrawInfo normalTemplate = result.Single(x => x.GroupId == 35);
        DrawInfo fateTemplate = result.Single(x => x.GroupId == 36);

        foreach (DrawRotationWindow window in ResolveRotationWindows())
        {
            if (!DrawProbShowsById.TryGetValue(normalTemplate.Id, out DrawProbShowTable? normalProfile)
                || !DrawProbShowsById.TryGetValue(fateTemplate.Id, out DrawProbShowTable? fateProfile)
                || !DynamicTryResolveRotationDraws(window, normalProfile, fateProfile, out DrawPreviewTable[] normal, out DrawPreviewTable[] fate))
                continue;

            foreach (DrawPreviewTable preview in normal)
                AddRotationDraw(result, normalTemplate, preview, 12, window);
            foreach (DrawPreviewTable preview in fate)
                AddRotationDraw(result, fateTemplate, preview, 13, window);
        }

        foreach (DrawServerCatalogTable row in DrawServerCatalog)
        {
            if (result.All(draw => draw.Id != row.Id))
                result.Add(DynamicBuildServerCatalogDraw(row));
        }

        DynamicAddDerivedTargetDraws(result, WeaponDrawSceneType, WeaponDrawGroupId, CreateWeaponDrawTemplate);
        DynamicAddDerivedTargetDraws(result, CubDrawSceneType, CubDrawGroupId, () => CreateCubDrawTemplate());
        DynamicRemoveDuplicateTargetDraws(result, WeaponDrawGroupId);
        DynamicRemoveDuplicateTargetDraws(result, CubDrawGroupId);

        return result.ToArray();
    }

    // AscNet policy (missing retail calendar), not recovered retail behavior: the client tables
    // hold several target banners that share one target and differ only in their companion pool
    // and aim profile — 373/379 both target 2606001, and most CUB families ship a 100% directed
    // pool next to an 80% selectable one. Retail separated those by date, but no server calendar
    // exists, so both stay active and the client's target picker lists the same target twice.
    // Keep one banner per target: a catalog-scheduled banner wins (it is the one retail dated),
    // then the selectable (below 100%) pool, then the newest window, then the higher draw id.
    private static void DynamicRemoveDuplicateTargetDraws(List<DrawInfo> draws, int groupId)
    {
        HashSet<int> targets = [];
        foreach (DrawInfo draw in draws
            .Where(draw => draw.GroupId == groupId)
            .OrderByDescending(DynamicIsCatalogScheduled)
            .ThenByDescending(DynamicIsSelectableTarget)
            .ThenByDescending(draw => draw.StartTime)
            .ThenByDescending(draw => draw.Id)
            .ToList())
        {
            if (!targets.Add(draw.ResourceIds.GetValueOrDefault(1)))
                draws.Remove(draw);
        }
    }

    private static bool DynamicIsCatalogScheduled(DrawInfo draw) =>
        DrawServerCatalog.Any(row => row.Id == draw.Id && row.GroupId == draw.GroupId);

    // A 100% rate means the banner only ever yields its target, so it is the directed variant of
    // the same family; the below-100% banner is the one the player picks from.
    private static bool DynamicIsSelectableTarget(DrawInfo draw) =>
        TargetProbabilityById.GetValueOrDefault(draw.Id) < 1.0;

    // Standard target pools are client-table data: every DrawScene row of the family is one
    // banner whose ModelId is the target, and DrawPreview/DrawProbShow carry that banner's pool
    // and quality profile. Deriving them keeps the switchable list in step with the installed
    // tables. DrawServerCatalog rows are added first because a catalog row owns both the group (a
    // collab weapon or Otherworld CUB pool sits in its own group) and the official window, so an
    // id it claims is skipped here.
    private static void DynamicAddDerivedTargetDraws(List<DrawInfo> draws, int sceneType, int groupId, Func<DrawInfo> template)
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

    private static bool DynamicTryResolveRotationDraws(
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


    /// <summary>
    /// Replaces the hand-written catalog with the table-derived one. Called from the static
    /// constructor when the feature is enabled, before any request can observe the catalog.
    /// </summary>
    internal static void ApplyDynamicCatalog()
    {
        DrawGroupInfo[] groups = DynamicBuildGroupTemplates(GroupTemplates);
        DrawInfo[] draws = BuildDynamicSeeds();
        GroupTemplates = groups;
        DrawTemplates = draws;
        GroupsById = groups.ToDictionary(group => group.Id);
        DrawsById = draws.ToDictionary(draw => draw.Id);
        DrawsByGroup = draws.GroupBy(draw => draw.GroupId)
            .ToDictionary(group => group.Key, group => group.OrderBy(draw => draw.Id).ToList());

        // A group's selectable list is exactly the draws that resolve for it, so a new catalog row,
        // rotation window, or client banner shows up without editing this file. Send-time filtering
        // still drops draws whose window, pity law, or reward pool is unavailable.
        foreach (DrawGroupInfo group in GroupTemplates)
        {
            if (DrawsByGroup.TryGetValue(group.Id, out List<DrawInfo>? groupDraws) && groupDraws.Count > 0)
                group.OptionalDrawIdList = [.. groupDraws.Select(draw => draw.Id)];
            group.TagBlackListDrawIds.Clear();
            if (group.Id is WeaponDrawGroupId or CubDrawGroupId)
            {
                DrawInfo? newest = DrawsByGroup[group.Id].Where(IsActive)
                    .OrderByDescending(draw => draw.StartTime).ThenByDescending(draw => draw.Id).FirstOrDefault();
                if (newest is not null) group.UseDrawIdDict[0] = newest.Id;
            }
        }
    }
}
