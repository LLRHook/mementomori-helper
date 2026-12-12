using MementoMori.Api.Autopilot;
using MementoMori.Api.Handlers;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Item;
using MementoMori.Ortega.Share.Enums;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using static MementoMori.Ortega.Share.Enums.CharacterRarityFlags;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(11, 2, 180)]
    [InlineData(13, 2, 60)]
    [InlineData(14, 2, 0)]
    [InlineData(14, 3, 0)]
    [InlineData(12, 3, 0)]
    public async Task Batch4_ShardsLeaveSpaceForTenPulls(int roster, long boxId, int expected)
    {
        LoadBatch4ChestMasters();
        var counts = new List<int>();
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/item/openTreasureChest", path);
            var req = MessagePackSerializer.Deserialize<OpenTreasureChestRequest>(body);
            Assert.Equal(27, req.TreasureChestId);
            counts.Add(req.OpenCount);
            return Reply(new OpenTreasureChestResponse {UserSyncData = new() {UserItemDtoInfo = [ChestItem(27, 54)]}});
        });
        network.UserSyncData.UserBoxSizeDtoInfo = new() {CharacterBoxSizeId = boxId};
        network.UserSyncData.UserStatusDtoInfo = new() {Vip = 1};
        network.UserSyncData.UserCharacterDtoInfos = Enumerable.Range(1, roster).Select(id => PathCopy($"copy-{id}", id, R)).ToList();
        network.UserSyncData.UserItemDtoInfo = [ChestItem(27, 354)];
        using var db = MemoryDb();
        using var services = LogServices();

        await EnableAndRunAutoItems(db, services, Context(network));

        Assert.Equal(expected == 0 ? [] : [expected], counts);
    }

    [Theory]
    [InlineData(true, false, false, 36, "enable SSR")]
    [InlineData(true, false, true, 36, "could not be opened")]
    [InlineData(false, false, false, 26, "tier SS")]
    [InlineData(true, true, false, 25, "SR+ fodder pair")]
    public async Task Batch4_InvitationFollowsTheApprovedPolicy(bool useFodder, bool lockYellowPairs, bool rejected,
        long expected, string loggedReason)
    {
        var baseFive = PathBase();
        var tropon = PathCopy("tropon", 36, SR);
        var olivia = PathCopy("olivia", 38, SR);
        tropon.IsLocked = olivia.IsLocked = lockYellowPairs;
        var chars = baseFive.Concat([PathCopy("cordie", 27, SRPlus), PathCopy("merlyn", 26, SRPlus),
            PathCopy("primavera", 39, SRPlus), PathCopy("yellow-fodder", 490, SRPlus),
            PathCopy("green-pair", 25, SR), tropon, olivia]).ToList();
        LoadPathMasters(chars, id => id is 36 or 38 or 39 or 490 ? ElementType.Yellow : ElementType.Green,
            id => id == 490 ? R : SR);
        LoadBatch4ChestMasters();
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        foreach (var id in new[] {26, 27, 39}) tiers.SetTier(id, "SS");
        foreach (var id in new[] {25, 36, 38}) tiers.SetTier(id, "C");
        await PathSettings(db).SaveSettingAsync(1, AutopilotJob.SettingKey, new AutopilotConfig {RankUpWithFodder = useFodder});
        var requests = new List<OpenTreasureChestRequest>();
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/item/openTreasureChest", path);
            var request = MessagePackSerializer.Deserialize<OpenTreasureChestRequest>(body);
            requests.Add(request);
            if (rejected) return Error(MementoMori.Ortega.Share.ErrorCode.ItemOpenTreasureChestNotSelected);
            return Reply(new OpenTreasureChestResponse {UserSyncData = new()
            {
                UserItemDtoInfo = [ChestItem(26, 1)],
                UserCharacterDtoInfos = [PathCopy("new", request.SelectedCharacterId, SR)]
            }});
        });
        SeedPath(network, chars, "primavera");
        network.UserSyncData.UserBoxSizeDtoInfo = new() {CharacterBoxSizeId = 2};
        network.UserSyncData.UserStatusDtoInfo = new() {Vip = 1};
        network.UserSyncData.UserItemDtoInfo = rejected
            ? [ChestItem(99, 1), ChestItem(26, 2), ChestItem(27, 60)] : [ChestItem(99, 1), ChestItem(26, 2)];

        var log = new RecordingJobLog();
        using var services = LogServices(log);
        await EnableAndRunAutoItems(db, services, Context(network), tiers);

        var open = Assert.Single(requests);
        Assert.Equal(26, open.TreasureChestId);
        Assert.Equal(1, open.OpenCount);
        Assert.Equal(expected, open.SelectedCharacterId);
        var entry = Assert.Single(log.Entries, e => e.Message.StartsWith("Witch’s Invitation:"));
        Assert.Contains(loggedReason, entry.Message);
        Assert.Equal(rejected ? "Warning" : "Info", entry.Level);
    }

    private static MementoMori.Ortega.Share.Data.DtoInfo.UserItemDtoInfo ChestItem(long id, long count) =>
        new() {ItemType = ItemType.TreasureChest, ItemId = id, ItemCount = count};

    private static void LoadBatch4ChestMasters()
    {
        Masters.TreasureChestTable.Load(MessagePackSerializer.ConvertFromJson("""
            [
              {"Id":26,"BulkUseEnabled":false,"MinOpenCount":1,"TreasureChestLotteryType":2,"TreasureChestItemIdList":[29]},
              {"Id":27,"BulkUseEnabled":true,"MinOpenCount":60,"TreasureChestLotteryType":0,"TreasureChestItemIdList":[30]},
              {"Id":28,"BulkUseEnabled":true,"MinOpenCount":60,"TreasureChestLotteryType":0,"TreasureChestItemIdList":[31]},
              {"Id":99,"BulkUseEnabled":false,"MinOpenCount":1,"TreasureChestLotteryType":2,"TreasureChestItemIdList":[29]}
            ]
            """));
        Masters.TreasureChestItemTable.Load(MessagePackSerializer.ConvertFromJson("""
            [{"Id":29,"LotteryRewardId":29,"TreasureChestItemListType":2},
             {"Id":30,"LotteryRewardId":30,"TreasureChestItemListType":2},
             {"Id":31,"LotteryRewardId":31,"TreasureChestItemListType":2}]
            """));
        Masters.CharacterBoxSizeTable.Load(MessagePackSerializer.ConvertFromJson("""[{"Id":2,"BoxSize":20,"Lv":2}]"""));
        Masters.VipTable.Load(MessagePackSerializer.ConvertFromJson("""[{"Id":1,"Lv":1,"MaxCharacterBoxPlus":4}]"""));
    }

    private static async Task EnableAndRunAutoItems(IFreeSql db, IServiceProvider services, AccountContext context, TierListService? tiers = null)
    {
        var settings = PathSettings(db);
        await settings.SaveSettingAsync(1, SettingKeys.AutoJob, new GameConfig.AutoJobModel {AutoUseItems = true});
        var handler = new AutoUseItemsHandler(NullLogger<AutoUseItemsHandler>.Instance, JobLog(services), settings, tiers ?? new TierListService(db));
        await handler.ExecuteAsync(context);
    }

}
