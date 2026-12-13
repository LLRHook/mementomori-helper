using MementoMori.Api.Infrastructure;
using MementoMori.Api.Autopilot;
using MementoMori.Api.Handlers;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Item;
using MementoMori.Ortega.Share.Data.TreasureChest;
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
            if (path == "/item/getLotteryItemList") return InvitationPool(25, 26, 27, 36, 38, 39);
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

    [Theory]
    [InlineData("eligible")]
    [InlineData("null")]
    [InlineData("empty")]
    [InlineData("malformed")]
    [InlineData("no character")]
    public async Task InvitationRequiresLivePoolAndSendsTheClientSelectionFields(string poolKind)
    {
        var chars = PathBase().Append(PathCopy("merlyn", 26, SR)).ToList();
        LoadPathMasters(chars.Append(PathCopy("lunalynn", 46, SR)),
            id => id == 46 ? ElementType.Dark : ElementType.Green, _ => SR);
        LoadBatch4ChestMasters();
        using var db = MemoryDb();
        var tiers = PathTiers(db, chars);
        tiers.SetTier(26, "SS");
        var reward = InvitationReward(46);
        List<TreasureChestReward>? pool = poolKind switch
        {
            "null" => null,
            "empty" => [],
            "malformed" => [reward, new TreasureChestReward()],
            "no character" => [new() {Item = new() {ItemType = ItemType.Gold, ItemId = 1, ItemCount = 1}}],
            _ => [reward]
        };
        var requests = new List<(string Path, byte[] Body)>();
        using var network = OfflineNetwork((path, body) =>
        {
            requests.Add((path, body));
            if (path == "/item/getLotteryItemList")
                return Reply(new GetLotteryItemListResponse {TreasureChestRewardList = pool!});
            return Reply(new OpenTreasureChestResponse {UserSyncData = new() {UserItemDtoInfo = [ChestItem(26, 1)]}});
        });
        SeedPath(network, chars, chars[0].Guid);
        network.UserSyncData.UserBoxSizeDtoInfo = new() {CharacterBoxSizeId = 2};
        network.UserSyncData.UserStatusDtoInfo = new() {Vip = 1};
        network.UserSyncData.UserItemDtoInfo = [ChestItem(26, 2)];
        var log = new RecordingJobLog();
        using var services = LogServices(log);

        await EnableAndRunAutoItems(db, services, Context(network), tiers);

        var read = Assert.Single(requests, request => request.Path == "/item/getLotteryItemList");
        Assert.Equal(26, MessagePackSerializer.Deserialize<GetLotteryItemListRequest>(read.Body).TreasureChestId);
        if (poolKind == "eligible")
        {
            Assert.Equal(["/item/getLotteryItemList", "/item/openTreasureChest"], requests.Select(request => request.Path));
            var open = MessagePackSerializer.Deserialize<OpenTreasureChestRequest>(requests[1].Body);
            Assert.Equal(26, open.TreasureChestId);
            Assert.Equal(1, open.OpenCount);
            Assert.Equal(ItemType.Character, open.SelectedItemType);
            Assert.Equal(46, open.SelectedCharacterId);
            Assert.Equal(0, open.SelectedItemId);
            Assert.Equal(0, open.SelectedTreasureItemListIndex);
        }
        else
        {
            Assert.Single(requests);
            Assert.Contains(log.Entries, entry => entry.Level == "Warning" && entry.Message.Contains("choice pool"));
        }
    }

    private static TreasureChestReward InvitationReward(long id) => new()
    {
        Item = new() {ItemType = ItemType.Character, ItemId = id, ItemCount = 1}, RarityFlags = SR
    };

    private static HttpResponseMessage InvitationPool(params long[] ids) =>
        Reply(new GetLotteryItemListResponse {TreasureChestRewardList = ids.Select(InvitationReward).ToList()});

    private static (long CharacterId, string Reason) PickInvitation(NetworkManager network, TierListService tiers,
        bool withFodder, params long[] ids) => WitchInvitation.Pick(network.UserSyncData, tiers, withFodder,
            WitchInvitation.Choices(ids.Select(InvitationReward).ToList()));

    [Theory]
    [InlineData(42, ElementType.Light, 41, 26)]
    [InlineData(41, ElementType.Light, 41, 41)]
    [InlineData(42, ElementType.Dark, 46, 26)]
    [InlineData(46, ElementType.Dark, 46, 46)]
    public void Round1_InvitationUsesOnlySameNameSpecialElementFodder(
        long targetId, ElementType element, long spareId, long expected)
    {
        var baseFive = PathBase();
        var target = PathCopy("special-target", targetId, SRPlus, 100);
        var spare = PathCopy("special-spare", spareId, SR);
        var fallback = PathCopy("merlyn", 26, SR);
        var chars = baseFive.Concat([target, spare, fallback]).ToList();
        LoadPathMasters(chars, id => id == targetId || id == spareId ? element : ElementType.Green, _ => SR);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        tiers.SetTier(targetId, "A");
        if (spareId != targetId) tiers.SetTier(spareId, "B");
        tiers.SetTier(26, "SS");
        using var network = OfflineNetwork((_, _) => Reply(new OpenTreasureChestResponse()));
        SeedPath(network, chars, target.Guid);

        var pick = PickInvitation(network, tiers, true, 26, spareId);

        Assert.Equal(expected, pick.CharacterId);
        Assert.Contains(targetId == spareId ? "enable SSR" : "tier SS", pick.Reason);
        if (targetId != spareId) return;

        spare.IsLocked = true;
        Assert.Equal(26, PickInvitation(network, tiers, true, 26, spareId).CharacterId);
        spare.IsLocked = false;
        spare.Level = 110;
        Assert.Equal(26, PickInvitation(network, tiers, true, 26, spareId).CharacterId);
    }

    [Theory]
    [InlineData(1, 36)]
    [InlineData(2, 26)]
    [InlineData(3, 36)]
    public void Round1_InvitationPairsOnlyWhenAnotherCopyCompletesAPair(int copies, long expected)
    {
        var baseFive = PathBase();
        var target = PathCopy("primavera", 39, SRPlus);
        var chars = baseFive.Concat([target, PathCopy("merlyn", 26, SR)])
            .Concat(Enumerable.Range(1, copies).Select(i => PathCopy($"tropon-{i}", 36, SR))).ToList();
        LoadPathMasters(chars, id => id is 36 or 39 ? ElementType.Yellow : ElementType.Green, _ => SR);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        tiers.SetTier(26, "SS");
        tiers.SetTier(39, "A");
        tiers.SetTier(36, "C");
        using var network = OfflineNetwork((_, _) => Reply(new OpenTreasureChestResponse()));
        SeedPath(network, chars, target.Guid);

        Assert.Equal(expected, PickInvitation(network, tiers, true, 26, 36).CharacterId);
    }

    [Theory]
    [InlineData(false, false, 46)]
    [InlineData(true, false, 36)]
    [InlineData(false, true, 36)]
    public void InvitationChoosesTheNewUpperTierUnitOverPartialFodder(bool immediatelyEnablesSsr, bool alreadyOwned, long expected)
    {
        var target = PathCopy("primavera", 39, SRPlus);
        var unowned = PathCopy("lunalynn", 46, SR);
        var baseFive = PathBase();
        var chars = baseFive.Concat([target, PathCopy("tropon", 36, SR)]).ToList();
        if (immediatelyEnablesSsr) chars.Add(PathCopy("eligible-yellow-sr-plus", 38, SRPlus));
        if (alreadyOwned) chars.Add(unowned);
        LoadPathMasters(chars.Append(unowned), id => id == 46 ? ElementType.Dark : ElementType.Yellow, _ => SR);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive.Concat([target, unowned]));
        tiers.SetTier(36, "C");
        tiers.SetTier(38, "C");
        using var network = OfflineNetwork((_, _) => Reply(new OpenTreasureChestResponse()));
        SeedPath(network, chars, target.Guid);

        Assert.Equal(expected, PickInvitation(network, tiers, true, 36, 46).CharacterId);
    }

    [Fact]
    public void InvitationUsesTargetSpecificSameNameShortfall()
    {
        var baseFour = PathBase().Take(4).ToList();
        var other = PathCopy("other-light-target", 42, SRPlus, 120);
        var target = PathCopy("natasha", 41, SRPlus, 100);
        var chars = baseFour.Concat([other, target, PathCopy("merlyn", 26, SR), PathCopy("natasha-sr", 41, SR),
            PathCopy("other-light-copy1", 42, SRPlus), PathCopy("other-light-copy2", 42, SRPlus)]).ToList();
        LoadPathMasters(chars, id => id is 41 or 42 ? ElementType.Light : ElementType.Green, _ => SR);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFour);
        tiers.SetTier(26, "SS");
        using var network = OfflineNetwork((_, _) => Reply(new OpenTreasureChestResponse()));
        SeedPath(network, chars, target.Guid);

        var balance = SsrFodder.For(network.UserSyncData, tiers, true).BalanceByElement()[ElementType.Light];
        Assert.Equal(0, balance.Shortfall);
        Assert.Equal(41, PickInvitation(network, tiers, true, 26, 41).CharacterId);
    }

    [Fact]
    public void Round1_InvitationFallbackBreaksTierTiesByElementShortfall()
    {
        var merlyn = PathCopy("merlyn", 26, SRPlus, 120);
        var primavera = PathCopy("primavera", 39, SRPlus, 120);
        var yellow = PathCopy("yellow", 440, SRPlus, 120);
        var chars = PathBase().Concat([merlyn, primavera, yellow]).ToList();
        LoadPathMasters(chars, id => id is 39 or 440 ? ElementType.Yellow : ElementType.Green, _ => SR);
        using var db = MemoryDb();
        var tiers = PathTiers(db, chars);
        tiers.SetTier(26, "SS");
        tiers.SetTier(39, "SS");
        using var network = OfflineNetwork((_, _) => Reply(new OpenTreasureChestResponse()));
        SeedPath(network, chars, yellow.Guid);

        Assert.Equal(39, PickInvitation(network, tiers, false, 26, 39).CharacterId);
    }

    [Fact]
    public async Task Round1_InvitationBudgetSpansTheJobEntriesAndSessionRetry()
    {
        var baseFive = PathBase();
        var chars = baseFive.Append(PathCopy("merlyn", 26, SR)).ToList();
        LoadPathMasters(chars, _ => ElementType.Green, _ => SR);
        LoadBatch4ChestMasters();
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        tiers.SetTier(26, "SS");
        var settings = PathSettings(db);
        await settings.SaveSettingAsync(1, SettingKeys.AutoJob, new GameConfig.AutoJobModel {AutoUseItems = true});
        var sent = new List<long>();
        var poolRequests = 0;
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/item/getLotteryItemList")
            {
                poolRequests++;
                return InvitationPool(26);
            }
            var request = MessagePackSerializer.Deserialize<OpenTreasureChestRequest>(body);
            sent.Add(request.TreasureChestId);
            if (request.TreasureChestId == 26)
                return Reply(new OpenTreasureChestResponse {UserSyncData = new() {UserItemDtoInfo = [ChestItem(26, 2)]}});
            if (sent.Count(id => id == 27) == 1) return Error(ErrorCode.CommonNoSession);
            return Reply(new OpenTreasureChestResponse {UserSyncData = new() {UserItemDtoInfo = [ChestItem(27, 0)]}});
        });
        SeedPath(network, chars, baseFive[0].Guid);
        network.UserSyncData.UserBoxSizeDtoInfo = new() {CharacterBoxSizeId = 2};
        network.UserSyncData.UserStatusDtoInfo = new() {Vip = 1};
        network.UserSyncData.UserItemDtoInfo = [ChestItem(26, 3), ChestItem(27, 60)];
        var context = Context(network);
        network.SessionLost += () => context.AccountInfo.IsLoggedIn = false;
        using var services = LogServices();
        var logger = JobLog(services);
        var executor = new ActionExecutor(NullLogger<ActionExecutor>.Instance, logger, services);
        var first = new AutoUseItemsHandler(NullLogger<AutoUseItemsHandler>.Instance, logger, settings, tiers);
        var second = new AutoUseItemsHandler(NullLogger<AutoUseItemsHandler>.Instance, logger, settings, tiers);
        var relogins = 0;
        Task<bool> Relogin(AccountContext account)
        {
            relogins++;
            account.AccountInfo.IsLoggedIn = true;
            return Task.FromResult(true);
        }

        await executor.ExecuteActionsAsync(context, [first, second], Relogin, () => Task.CompletedTask);

        Assert.Equal(1, relogins);
        Assert.Equal(1, poolRequests);
        Assert.Equal([26L, 27L, 27L], sent);
        await executor.ExecuteActionsAsync(context, [second], Relogin, () => Task.CompletedTask);
        Assert.Equal(2, poolRequests);
        Assert.Equal([26L, 27L, 27L, 26L], sent);
    }

    [Theory]
    [InlineData(26, 1, 14, 0)]
    [InlineData(17, 3, 13, 1)]
    [InlineData(10000, 3, 14, 0)]
    [InlineData(10001, 120, 13, 60)]
    [InlineData(10001, 120, 14, 0)]
    [InlineData(10002, 3, 11, 1)]
    [InlineData(10002, 3, 13, 0)]
    [InlineData(10003, 3, 14, 3)]
    public async Task Round1_ChestCapacityUsesMasterRewardType(long chestId, int owned, int roster, int open)
    {
        var chars = Enumerable.Range(1, roster).Select(i => PathCopy($"copy-{i}", 26, SR)).ToList();
        LoadPathMasters(chars, _ => ElementType.Green, _ => SR);
        LoadBatch4ChestMasters();
        using var db = MemoryDb();
        var requests = new List<OpenTreasureChestRequest>();
        using var network = OfflineNetwork((_, body) =>
        {
            requests.Add(MessagePackSerializer.Deserialize<OpenTreasureChestRequest>(body));
            return Reply(new OpenTreasureChestResponse {UserSyncData = new() {UserItemDtoInfo = [ChestItem(chestId, 0)]}});
        });
        SeedPath(network, chars, chars[0].Guid);
        network.UserSyncData.UserItemDtoInfo = [ChestItem(chestId, owned)];
        network.UserSyncData.UserBoxSizeDtoInfo = new() {CharacterBoxSizeId = 2};
        network.UserSyncData.UserStatusDtoInfo = new() {Vip = 1};
        using var services = LogServices();

        await EnableAndRunAutoItems(db, services, Context(network));

        Assert.Equal(open == 0 ? [] : [open], requests.Select(r => r.OpenCount));
    }

    [Fact]
    public async Task Round1_LettersAndShardsShareTheRemainingCharacterSlots()
    {
        var chars = Enumerable.Range(1, 12).Select(i => PathCopy($"copy-{i}", 26, SR)).ToList();
        LoadPathMasters(chars, _ => ElementType.Green, _ => SR);
        LoadBatch4ChestMasters();
        using var db = MemoryDb();
        var sent = new List<(long Chest, int Count)>();
        using var network = OfflineNetwork((_, body) =>
        {
            var request = MessagePackSerializer.Deserialize<OpenTreasureChestRequest>(body);
            sent.Add((request.TreasureChestId, request.OpenCount));
            var remaining = request.TreasureChestId == 10001 ? 120 - request.OpenCount : 0;
            return Reply(new OpenTreasureChestResponse {UserSyncData = new()
            {
                UserItemDtoInfo = [ChestItem(request.TreasureChestId, remaining)],
                UserCharacterDtoInfos = [PathCopy($"reward-{sent.Count}", 26, SR)]
            }});
        });
        SeedPath(network, chars, chars[0].Guid);
        network.UserSyncData.UserItemDtoInfo = [ChestItem(17, 1), ChestItem(10001, 120), ChestItem(27, 60)];
        network.UserSyncData.UserBoxSizeDtoInfo = new() {CharacterBoxSizeId = 2};
        network.UserSyncData.UserStatusDtoInfo = new() {Vip = 1};
        using var services = LogServices();

        await EnableAndRunAutoItems(db, services, Context(network));

        Assert.Equal([(17L, 1), (10001L, 60)], sent);
        Assert.Equal(14, network.UserSyncData.UserCharacterDtoInfos.Count);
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
              {"Id":99,"BulkUseEnabled":false,"MinOpenCount":1,"TreasureChestLotteryType":2,"TreasureChestItemIdList":[29]},
              {"Id":17,"MinOpenCount":1,"TreasureChestLotteryType":0,"TreasureChestItemIdList":[17]},
              {"Id":10000,"MinOpenCount":1,"TreasureChestLotteryType":0,"TreasureChestItemIdList":[10000]},
              {"Id":10001,"MinOpenCount":60,"TreasureChestLotteryType":0,"TreasureChestItemIdList":[10001]},
              {"Id":10002,"MinOpenCount":1,"TreasureChestLotteryType":5,"TreasureChestItemIdList":[10002]},
              {"Id":10003,"MinOpenCount":1,"TreasureChestLotteryType":5,"TreasureChestItemIdList":[10003]}
            ]
            """));
        Masters.TreasureChestItemTable.Load(MessagePackSerializer.ConvertFromJson("""
            [{"Id":29,"LotteryRewardId":29,"TreasureChestItemListType":2},
             {"Id":30,"LotteryRewardId":30,"TreasureChestItemListType":2},
             {"Id":31,"LotteryRewardId":31,"TreasureChestItemListType":2},
             {"Id":17,"LotteryRewardId":17,"TreasureChestItemListType":2},
             {"Id":10000,"LotteryRewardId":10000,"TreasureChestItemListType":2},
             {"Id":10001,"LotteryRewardId":10001,"TreasureChestItemListType":2},
             {"Id":10002,"FixItemList":[{"FixItem":{"ItemCount":2,"ItemType":6}}]},
             {"Id":10003,"FixItemList":[{"FixItem":{"ItemCount":2,"ItemType":1}}]}]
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
