using MementoMori.Api.Handlers;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Equipment;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Enums;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Fact]
    public void Smelting_PreviewIsInTheDailyFlow()
    {
        Assert.Contains("SmeltJunkGear", GameActionRegistry.DefaultDailyActionKeys);
    }

    [Theory]
    [InlineData(false, false, false, 0)]
    [InlineData(true, false, false, 5)]
    [InlineData(true, true, false, 0)]
    [InlineData(true, false, true, 1)]
    [InlineData(true, false, false, 300, 400)]
    [InlineData(true, false, false, 8, 7, 7)]
    [InlineData(true, false, false, 4, 7, 1, true)]
    [InlineData(true, false, false, 1, 7, 1, false, false)]
    [InlineData(true, false, false, 0, 7, 1, true, true, true)]
    [InlineData(true, false, false, 5, 7, 1, false, true, false, true)]
    public async Task Smelting_OnlyCastsUnprotectedGearAboveReserve(bool enabled, bool missingDeckGear,
        bool loseGearInfoAfterCast, int expectedCasts, int initialCount = 7, int equalCount = 1,
        bool duplicateGuid = false, bool confirmDebit = true, bool interleaved = false, bool phantomEquippedGear = false)
    {
        Masters.CharacterTable.Load(MessagePackSerializer.ConvertFromJson("""[{"Id":1,"JobFlags":2}]"""));
        Masters.EquipmentTable.Load(MessagePackSerializer.ConvertFromJson("""
            [
              {"Id":1,"SlotType":1,"Category":1,"EquipmentLv":20,"RarityFlags":1,"EquippedJobFlags":2},
              {"Id":2,"SlotType":1,"Category":1,"EquipmentLv":20,"RarityFlags":16,"EquippedJobFlags":2},
              {"Id":3,"SlotType":1,"Category":1,"EquipmentLv":100,"RarityFlags":1,"EquippedJobFlags":2},
              {"Id":4,"SlotType":1,"Category":2,"EquipmentLv":20,"RarityFlags":1,"EquippedJobFlags":2},
              {"Id":5,"SlotType":1,"Category":3,"EquipmentLv":20,"RarityFlags":1,"EquippedJobFlags":2},
              {"Id":6,"SlotType":1,"Category":1,"EquipmentLv":20,"RarityFlags":1,"EquippedJobFlags":2,"EquipmentSetId":8},
              {"Id":7,"SlotType":1,"Category":1,"EquipmentLv":20,"RarityFlags":1,"EquippedJobFlags":2,"ExclusiveEffectId":8},
              {"Id":9,"SlotType":5,"Category":1,"EquipmentLv":20,"RarityFlags":1,"EquippedJobFlags":7},
              {"Id":10,"SlotType":1,"Category":1,"EquipmentLv":100,"RarityFlags":16,"EquippedJobFlags":2}
            ]
            """));

        var locked = new UserEquipmentDtoInfo {Guid = "locked", EquipmentId = 1};
        var equipment = new List<UserEquipmentDtoInfo>
        {
            new() {Guid = "plain", EquipmentId = 1},
            new() {Guid = "worn-by-bench", EquipmentId = 1, CharacterGuid = "bench"},
            new() {Guid = "reinforced", EquipmentId = 1, ReinforcementLv = 1},
            new() {Guid = "rune", EquipmentId = 1, SphereId4 = 16},
            new() {Guid = "opened", EquipmentId = 1, SphereUnlockedCount = 1},
            new() {Guid = "legend", EquipmentId = 1, LegendSacredTreasureLv = 1},
            new() {Guid = "matchless", EquipmentId = 1, MatchlessSacredTreasureExp = 1},
            new() {Guid = "synchro", EquipmentId = 1, BeforeSynchroEquipmentId = 1},
            locked
        };
        if (duplicateGuid) equipment.Add(new() {Guid = "plain", EquipmentId = 1});
        if (!missingDeckGear) equipment.Add(new() {Guid = "worn", EquipmentId = 10, CharacterGuid = "team"});
        var calls = new List<CastRequest>();
        var count = initialCount;
        UserItemDtoInfo Stack(long id, long size) => new() {ItemType = ItemType.Equipment, ItemId = id, ItemCount = size};
        var lockDeck = (LockEquipmentDeckType)1;
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/user/getUserData")
                return Reply(new GetUserDataResponse {UserSyncData = new()
                {
                    UserDeckDtoInfos = [new() {DeckUseContentType = DeckUseContentType.Boss, UserCharacterGuid1 = "team"}],
                    UserCharacterDtoInfos = [new() {Guid = "team", CharacterId = 1, Level = 120}],
                    UserEquipmentDtoInfos = equipment,
                    LockedUserEquipmentDtoInfoListMap = new() {[lockDeck] = [locked]},
                    UserItemDtoInfo = [Stack(1, count), .. Enumerable.Range(2, 7).Where(id => !interleaved || id != 2)
                        .Select(id => Stack(id, id <= 3 ? equalCount : 1)), Stack(9, 7)]
                }});

            Assert.True(enabled);
            Assert.Equal("/equipment/cast", path);
            var cast = MessagePackSerializer.Deserialize<CastRequest>(body);
            calls.Add(cast);
            Assert.Equal(1, cast.UserEquipment.ItemId);
            Assert.Equal(1, cast.UserEquipment.ItemCount);
            var sync = new UserSyncData();
            if (calls.Count == 1 && !duplicateGuid)
            {
                Assert.Equal("plain", cast.Guid);
                Assert.True(cast.UserEquipment.HasParameter);
                if (confirmDebit) sync.DeletedEquipmentGuidList = [cast.Guid];
                if (loseGearInfoAfterCast)
                    sync.UserEquipmentDtoInfos = [new() {Guid = "unrecognized-gear", CharacterGuid = "team", EquipmentId = 999}];
            }
            else
            {
                Assert.Empty(cast.Guid);
                Assert.False(cast.UserEquipment.HasParameter);
                sync.UserItemDtoInfo = [Stack(1, --count)];
            }

            return Reply(new CastResponse
            {
                UserSyncData = sync, ResultItemList =
                [
                    new UserItem {ItemType = ItemType.ExchangePlaceItem, ItemId = 2, ItemCount = 3},
                    new UserItem {ItemType = ItemType.ExchangePlaceItem, ItemId = 3, ItemCount = 50},
                    new UserItem {ItemType = ItemType.EquipmentFragment, ItemId = 1, ItemCount = 1}
                ]
            });
        });
        using var db = MemoryDb();
        var settings = new PlayerSettingService(db, NullLogger<PlayerSettingService>.Instance);
        if (enabled) await settings.SaveSettingAsync(1, SmeltJunkGearHandler.SettingKey, new SmeltJunkGearHandler.Settings {Enabled = true});
        var logs = new RecordingJobLog();
        if (phantomEquippedGear)
            network.UserSyncData.UserEquipmentDtoInfos = [new() {Guid = "stale-worn", CharacterGuid = "team", EquipmentId = 999}];
        if (interleaved)
        {
            network.UserSyncData.UserItemDtoInfo = [Stack(2, 5)];
            logs.OnMessage = async message =>
            {
                if (!message.StartsWith("Smelting enabled:")) return;
                count = 4;
                await network.SendRequest<GetUserDataRequest, GetUserDataResponse>(new());
            };
        }
        using var services = LogServices(logs);

        await new SmeltJunkGearHandler(settings, JobLog(services)).ExecuteAsync(Context(network));

        Assert.Equal(expectedCasts, calls.Count);
        if (!enabled)
        {
            Assert.Contains(logs.Entries, e => e.Message.Contains("5 candidates, keep 5 per slot/class. D/Weapon/Lv1–20: 5"));
            Assert.Contains(logs.Entries, e => e.Message.Contains("first 20 candidates: 1/D/Weapon/Lv20"));
        }
        if (interleaved) Assert.Contains(logs.Entries, e => e.Message.Contains("Smelting stopped") && e.Message.Contains("inventory changed"));
        if (!confirmDebit) Assert.Contains(logs.Entries, e => e.Message.Contains("did not confirm a one-piece debit"));
        if (loseGearInfoAfterCast) Assert.Contains(logs.Entries, e => e.Message.Contains("Smelting stopped") && e.Message.Contains("inventory changed"));
        if (enabled && !missingDeckGear && !loseGearInfoAfterCast && confirmDebit && !interleaved)
        {
            Assert.Equal(initialCount - expectedCasts + (duplicateGuid ? 0 : 1), count);
            Assert.Contains(logs.Entries, e => e.Message == $"Smelted {expectedCasts} pieces and received {expectedCasts * 3} gear fragments (13:2).");
        }
    }
}
