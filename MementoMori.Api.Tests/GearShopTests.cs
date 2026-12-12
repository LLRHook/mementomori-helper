using MementoMori.Api.Autopilot;
using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.TradeShop;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Data.TradeShop;
using MementoMori.Ortega.Share.Enums;
using MessagePack;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public async Task GearShop_BuysOnlyUnfilledDeckUpgradesWithFragments(bool stocked, bool credit, bool staleCatalog)
    {
        var order = AutopilotJob.Steps.Select(AutopilotJob.Key).ToList();
        var index = order.IndexOf("AutoGearShop");
        Assert.InRange(index, 0, order.IndexOf("AutoEquipBest") - 1);
        Masters.CharacterTable.Load(MessagePackSerializer.ConvertFromJson("""[{"Id":1,"JobFlags":4},{"Id":2,"JobFlags":1}]"""));
        Masters.EquipmentTable.Load(MessagePackSerializer.ConvertFromJson("""
            [
              {"Id":1,"SlotType":1,"EquipmentLv":100,"EquippedJobFlags":4,"PerformancePoint":100,"NameKey":"Old"},
              {"Id":2,"SlotType":1,"EquipmentLv":100,"EquippedJobFlags":4,"PerformancePoint":100,"NameKey":"Tie"},
              {"Id":3,"SlotType":1,"EquipmentLv":100,"EquippedJobFlags":1,"PerformancePoint":250,"NameKey":"Warrior"},
              {"Id":4,"SlotType":1,"EquipmentLv":130,"EquippedJobFlags":4,"PerformancePoint":250,"NameKey":"Over level"},
              {"Id":5,"SlotType":1,"EquipmentLv":120,"EquippedJobFlags":4,"PerformancePoint":200,"NameKey":"Sorcerer"},
              {"Id":6,"SlotType":1,"EquipmentLv":120,"EquippedJobFlags":4,"PerformancePoint":220,"NameKey":"Spare"},
              {"Id":7,"SlotType":2,"EquipmentLv":100,"EquippedJobFlags":7,"PerformancePoint":150,"NameKey":"Accessory"},
              {"Id":8,"SlotType":3,"EquipmentLv":100,"EquippedJobFlags":7,"PerformancePoint":150,"NameKey":"Gloves"},
              {"Id":9,"SlotType":4,"EquipmentLv":100,"EquippedJobFlags":7,"PerformancePoint":150,"NameKey":"Helmet"}
            ]
            """));
        UserItem Price(long id, long count) => new() {ItemType = ItemType.ExchangePlaceItem, ItemId = id, ItemCount = count};
        UserItemDtoInfo Balance(long id, long count) => new() {ItemType = ItemType.ExchangePlaceItem, ItemId = id, ItemCount = count};
        TradeShopItem Offer(long id, long gear, UserItem price, UserItem? second = null) => new()
        {
            TradeShopItemId = id, GiveItem = new() {ItemType = ItemType.Equipment, ItemId = gear, ItemCount = 1},
            ConsumeItem1 = price, ConsumeItem2 = second
        };

        var buys = new List<long>();
        var catalogReads = 0;
        using var network = OfflineNetwork((path, bytes) =>
        {
            if (path == "/tradeShop/getList")
            {
                catalogReads++;
                var soldOut = Offer(28, 5, Price(2, 1));
                soldOut.LimitTradeCount = soldOut.TradeCount = 1;
                return Reply(new GetListResponse
                {
                    TradeShopTabInfoList =
                    [
                        new() {TradeShopTabId = 1, TradeShopItems = [Offer(15, 5, Price(2, 1))]},
                        new() {TradeShopTabId = 2, TradeShopItems =
                        [
                            Offer(22, 2, Price(2, 2)), Offer(23, 3, Price(2, 2)), Offer(24, 4, Price(2, 2)),
                            Offer(25, 5, Price(2, 2), new() {ItemType = ItemType.CurrencyFree, ItemId = 1, ItemCount = 1}),
                            Offer(26, 5, Price(16, 1)), Offer(27, 5, Price(2, 10001)), soldOut,
                            Offer(29, 7, Price(2, 2))
                        ]},
                        new() {TradeShopTabId = 3, TradeShopItems =
                        [
                            Offer(35, 5, Price(2, 100), Price(3, 50)),
                            Offer(38, 8, Price(3, 10)),
                            Offer(39, 9, Price(2, 2))
                        ]}
                    ]
                });
            }
            Assert.Equal("/tradeShop/buyItem", path);
            var request = MessagePackSerializer.Deserialize<BuyItemRequest>(bytes);
            var line = Assert.Single(request.TradeShopItemInfos);
            Assert.Equal(1, line.TradeCount);
            Assert.Equal(line.TradeShopItemId == 29 ? 2 : 3, request.TradeShopTabId);
            buys.Add(line.TradeShopItemId);
            var gear = line.TradeShopItemId switch {35 => 5, 29 => 7, 38 => 8, 39 => 9, _ => throw new InvalidOperationException()};
            return Reply(new BuyItemResponse
            {
                UserSyncData = credit ? new()
                {
                    UserItemDtoInfo = [new() {ItemType = ItemType.Equipment, ItemId = gear, ItemCount = 1},
                        Balance(2, 9000), Balance(3, 900)]
                } : null
            });
        });
        network.UserSyncData.UserDeckDtoInfos =
        [
            new() {DeckUseContentType = DeckUseContentType.Boss, UserCharacterGuid1 = "main"},
            new() {DeckUseContentType = DeckUseContentType.BattleLeagueDefense, UserCharacterGuid1 = "main"},
            new() {DeckUseContentType = DeckUseContentType.LegendLeagueOffense, UserCharacterGuid1 = "outside"}
        ];
        network.UserSyncData.UserCharacterDtoInfos =
        [
            new() {Guid = "main", CharacterId = 1, Level = 1},
            new() {Guid = "outside", CharacterId = 2, Level = 120}
        ];
        network.UserSyncData.UserLevelLinkDtoInfo = new() {PartyLevel = 120};
        network.UserSyncData.UserLevelLinkMemberDtoInfos = [new() {UserCharacterGuid = "main"}];
        network.UserSyncData.UserEquipmentDtoInfos = [new() {Guid = "worn", CharacterGuid = "main", EquipmentId = 1}];
        if (stocked) network.UserSyncData.UserEquipmentDtoInfos.Add(new() {Guid = "spare", EquipmentId = 6});
        network.UserSyncData.UserItemDtoInfo = [Balance(2, 10000), Balance(3, 1000)];

        Task? interveningRead = null;
        network.UserId = 16000;
        void Intervene(long userId, object request, object response)
        {
            if (userId != network.UserId || request is not GetListRequest || interveningRead != null) return;
            interveningRead = network.SendRequest<GetListRequest, GetListResponse>(new());
        }

        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var handler = (IGameActionHandler)Activator.CreateInstance(AutopilotJob.Steps[index], JobLog(services))!;
        if (staleCatalog) NetworkManager.ResponseReceived += Intervene;
        try
        {
            await handler.ExecuteAsync(Context(network));
            if (interveningRead != null) await interveningRead;
        }
        finally
        {
            if (staleCatalog) NetworkManager.ResponseReceived -= Intervene;
        }

        if (staleCatalog)
        {
            Assert.Empty(buys);
            Assert.Equal(2, catalogReads);
        }
        else
        {
            Assert.Equal(!credit ? new long[] {35} : stocked ? [29, 38, 39] : [35, 29, 38], buys);
            Assert.Equal(credit ? 3 : 1, catalogReads);
        }
        Assert.Equal(credit && !staleCatalog ? 3 : 0, log.Entries.Count(e => e.Message.StartsWith("Gear shop bought")));
        if (!credit || staleCatalog) return;
        await handler.ExecuteAsync(Context(network));
        Assert.Equal(stocked ? new long[] {29, 38, 39} : [35, 29, 38, 39], buys);
    }
}
