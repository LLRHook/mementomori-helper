using MementoMori.Api.Autopilot;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Equipment;
using MementoMori.Ortega.Share.Data.ApiInterface.TradeShop;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Enums;
using MessagePack;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(128, 0, true, true)]
    [InlineData(0, 1, true, true)]
    [InlineData(0, 0, true, false)]
    [InlineData(128, 0, false, false)]
    [InlineData(128, 0, true, false, 2_094_999)]
    [InlineData(128, 0, true, true, 2_095_000)]
    [InlineData(256, 0, true, false, 3_000_000, true, true)]
    [InlineData(128, 0, true, false, 3_000_000, false)]
    [InlineData(128, 0, true, false, 3_000_000, true, false, true)]
    [InlineData(1408, 0, true, true, 20_000_000, true, false, false, 11)]
    public async Task Rune_UpgradesWeakestWithTheClassStatUsingTicketsOrOwnedStock(int tickets, int stock, bool safeCost,
        bool upgrade, long gold = 3_000_000, bool inDeck = true, bool sameLevel = false, bool debitDiamonds = false, int gearCount = 1)
    {
        Masters.CharacterTable.Load(MessagePackSerializer.ConvertFromJson("""[{"Id":1,"JobFlags":2}]"""));
        Masters.EquipmentTable.Load(MessagePackSerializer.ConvertFromJson("""[{"Id":10,"SlotType":1,"PerformancePoint":100}]"""));
        Masters.SphereTable.Load(MessagePackSerializer.ConvertFromJson("""
            [
             {"Id":16,"CategoryId":2,"IsAttackType":true,"Lv":1,"BaseParameterChangeInfo":{"BaseParameterType":2,"Value":60}},
             {"Id":22,"CategoryId":2,"IsAttackType":true,"Lv":7,"BaseParameterChangeInfo":{"BaseParameterType":2,"Value":2070}},
             {"Id":47,"CategoryId":4,"IsAttackType":true,"Lv":2},
             {"Id":67,"CategoryId":5,"IsAttackType":true,"Lv":7}
            ]
            """));
        Masters.TradeShopTabTable.Load(MessagePackSerializer.ConvertFromJson("""
            [{"Id":9,"TradeShopType":4,"ConsumeItemInfos":[{"ItemType":13,"ItemId":4},{"ItemType":3,"ItemId":1}]}]
            """));
        Masters.TradeShopSphereTable.Load(MessagePackSerializer.ConvertFromJson(safeCost ? """
            [{"Id":7,"SphereLevel":7,"ConsumeItem1":{"ItemType":13,"ItemId":4,"ItemCount":128},
                "ConsumeItem2":{"ItemType":3,"ItemId":1,"ItemCount":1095000}}]
            """ : """
            [{"Id":7,"SphereLevel":7,"ConsumeItem1":{"ItemType":13,"ItemId":4,"ItemCount":128},
                "ConsumeItem2":{"ItemType":2,"ItemId":1,"ItemCount":1}}]
            """));

        var gear = Enumerable.Range(0, gearCount).Select(i => new UserEquipmentDtoInfo
        {
            CharacterGuid = $"team-{i / 3}", Guid = $"weapon-{i}", EquipmentId = 10, SphereUnlockedCount = 3,
            SphereId1 = 47, SphereId2 = sameLevel ? 22 : 16, SphereId3 = 67
        }).ToList();
        var gearByGuid = gear.ToDictionary(e => e.Guid);
        var members = gear.Select(e => e.CharacterGuid).Distinct().ToArray();
        var boughtCount = 0;
        var socketed = new HashSet<string>();
        var calls = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            calls.Add(path);
            switch (path)
            {
                case "/tradeShop/getList":
                    return Reply(new GetListResponse {TradeShopTabInfoList = [new() {TradeShopTabId = 9}]});
                case "/tradeShop/buyItem":
                    var buy = MessagePackSerializer.Deserialize<BuyItemRequest>(body);
                    Assert.Equal(9, buy.TradeShopTabId);
                    Assert.Equal(22, buy.TradeShopSphereId);
                    Assert.Equal(1, buy.TradeSphereCount);
                    Assert.Null(buy.TradeShopItemInfos);
                    boughtCount++;
                    return Reply(new BuyItemResponse {UserSyncData = new()
                    {
                        UserItemDtoInfo =
                        [
                            new() {ItemType = ItemType.ExchangePlaceItem, ItemId = 4, ItemCount = tickets - boughtCount * 128},
                            new() {ItemType = ItemType.Sphere, ItemId = 22, ItemCount = 1},
                            new() {ItemType = ItemType.Gold, ItemId = 1, ItemCount = gold - boughtCount * 1_095_000},
                            new() {ItemType = ItemType.CurrencyFree, ItemId = 1, ItemCount = debitDiamonds ? 99 : 100}
                        ]
                    }});
                case "/equipment/changeSphere":
                    var change = Assert.Single(MessagePackSerializer.Deserialize<ChangeSphereRequest>(body).SphereChangeInfos);
                    Assert.True(socketed.Add(change.EquipmentGuid));
                    Assert.Equal((47L, 22L, 67L, 0L), (change.SphereId1, change.SphereId2, change.SphereId3, change.SphereId4));
                    return Reply(new ChangeSphereResponse {UserSyncData = new()
                    {
                        UserEquipmentDtoInfos = [new UserEquipmentDtoInfo(gearByGuid[change.EquipmentGuid]) {SphereId2 = 22}],
                        UserItemDtoInfo = [new() {ItemType = ItemType.Sphere, ItemId = 22, ItemCount = 0}]
                    }});
                default:
                    throw new InvalidOperationException(path);
            }
        });
        network.UserSyncData.UserItemEditorMergeUserSyncData(new UserSyncData
        {
            UserCharacterDtoInfos = members.Select(guid => new UserCharacterDtoInfo {Guid = guid, CharacterId = 1}).ToList(),
            UserDeckDtoInfos = inDeck
                ? [new() {DeckUseContentType = DeckUseContentType.Boss, UserCharacterGuid1 = members[0],
                    UserCharacterGuid2 = members.ElementAtOrDefault(1), UserCharacterGuid3 = members.ElementAtOrDefault(2),
                    UserCharacterGuid4 = members.ElementAtOrDefault(3)}] : [],
            UserEquipmentDtoInfos = gear,
            UserItemDtoInfo =
            [
                new() {ItemType = ItemType.ExchangePlaceItem, ItemId = 4, ItemCount = tickets},
                new() {ItemType = ItemType.Gold, ItemId = 1, ItemCount = gold},
                new() {ItemType = ItemType.CurrencyFree, ItemId = 1, ItemCount = 100},
                new() {ItemType = ItemType.Sphere, ItemId = 22, ItemCount = stock}
            ]
        });
        using var db = MemoryDb();
        var jobLog = new RecordingJobLog();
        using var services = LogServices(jobLog);
        var log = JobLog(services);
        var handler = new AutoSphereHandler(new GrowthTracker(db, log), log);

        var context = Context(network);
        await handler.ExecuteAsync(context);
        if (!debitDiamonds && gearCount == 1) await handler.ExecuteAsync(context);

        string[] expected = upgrade
            ? tickets > 0 ? ["/tradeShop/getList", "/tradeShop/buyItem", "/equipment/changeSphere"] : ["/equipment/changeSphere"]
            : [];
        if (debitDiamonds) expected = ["/tradeShop/getList", "/tradeShop/buyItem"];
        if (gearCount > 10) expected = ["/tradeShop/getList", .. Enumerable.Range(0, 10).SelectMany(_ =>
            new[] {"/tradeShop/buyItem", "/equipment/changeSphere"})];
        Assert.True(expected.SequenceEqual(calls), $"Calls: {string.Join(", ", calls)}. Log: {string.Join(" | ", jobLog.Entries)}");
        Assert.Equal(upgrade ? Math.Min(gearCount, 10) : 0, socketed.Count);
    }
}
