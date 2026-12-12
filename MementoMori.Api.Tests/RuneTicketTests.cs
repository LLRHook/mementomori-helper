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
    public async Task Rune_UpgradesWeakestWithTheClassStatUsingTicketsOrOwnedStock(int tickets, int stock, bool safeCost, bool upgrade)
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

        var gear = new UserEquipmentDtoInfo
        {
            CharacterGuid = "team", Guid = "weapon", EquipmentId = 10, SphereUnlockedCount = 3,
            SphereId1 = 47, SphereId2 = 16, SphereId3 = 67
        };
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
                    return Reply(new BuyItemResponse {UserSyncData = new()
                    {
                        UserItemDtoInfo =
                        [
                            new() {ItemType = ItemType.ExchangePlaceItem, ItemId = 4, ItemCount = 0},
                            new() {ItemType = ItemType.Sphere, ItemId = 22, ItemCount = 1}
                        ]
                    }});
                case "/equipment/changeSphere":
                    var change = Assert.Single(MessagePackSerializer.Deserialize<ChangeSphereRequest>(body).SphereChangeInfos);
                    Assert.Equal(("weapon", 47L, 22L, 67L, 0L),
                        (change.EquipmentGuid, change.SphereId1, change.SphereId2, change.SphereId3, change.SphereId4));
                    return Reply(new ChangeSphereResponse {UserSyncData = new()
                    {
                        UserEquipmentDtoInfos = [new UserEquipmentDtoInfo(gear) {SphereId2 = 22}],
                        UserItemDtoInfo = [new() {ItemType = ItemType.Sphere, ItemId = 22, ItemCount = 0}]
                    }});
                default:
                    throw new InvalidOperationException(path);
            }
        });
        network.UserSyncData.UserItemEditorMergeUserSyncData(new UserSyncData
        {
            UserCharacterDtoInfos = [new() {Guid = "team", CharacterId = 1}],
            UserDeckDtoInfos = [new() {DeckUseContentType = DeckUseContentType.Boss, UserCharacterGuid1 = "team"}],
            UserEquipmentDtoInfos = [gear],
            UserItemDtoInfo =
            [
                new() {ItemType = ItemType.ExchangePlaceItem, ItemId = 4, ItemCount = tickets},
                new() {ItemType = ItemType.Gold, ItemId = 1, ItemCount = 3_000_000},
                new() {ItemType = ItemType.Sphere, ItemId = 22, ItemCount = stock}
            ]
        });
        using var db = MemoryDb();
        using var services = LogServices();
        var log = JobLog(services);
        var handler = new AutoSphereHandler(new GrowthTracker(db, log), log);

        var context = Context(network);
        await handler.ExecuteAsync(context);
        await handler.ExecuteAsync(context);

        string[] expected = upgrade
            ? tickets > 0 ? ["/tradeShop/getList", "/tradeShop/buyItem", "/equipment/changeSphere"] : ["/equipment/changeSphere"]
            : [];
        Assert.Equal(expected, calls);
    }
}
