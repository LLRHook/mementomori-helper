using System.Text.Json;
using MementoMori.Api.Autopilot;
using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Character;
using MementoMori.Ortega.Share.Data.ApiInterface.LevelLink;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using static MementoMori.Ortega.Share.Enums.CharacterRarityFlags;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Fact]
    public async Task SmartRankUpReportsDemandForMainAndWantedTargetsEvenWhenNeitherIsRecommended()
    {
        var main = PathCopy("main", 201, SRPlus);
        var wanted = PathCopy("wanted", 202, SRPlus);
        var baseFive = PathBase();
        var chars = baseFive.Concat(new[] { main, wanted, PathCopy("blue", 203, SRPlus), PathCopy("yellow", 204, SRPlus) }).ToList();
        LoadPathMasters(chars, id => id is 201 or 203 ? ElementType.Blue : ElementType.Yellow);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        tiers.SetTier(201, "C");
        tiers.SetTier(202, "SS");
        var calls = new List<string>();
        using var network = OfflineNetwork((path, _) =>
        {
            calls.Add(path);
            return Reply(new RankUpResponse {UserSyncData = new()});
        });
        SeedPath(network, chars, main.Guid);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);

        Assert.Equal(baseFive.Select(c => c.Guid), tiers.GetRecommendedTeam(network.UserSyncData).Select(c => c.Guid));
        Assert.Contains(wanted.Guid, tiers.GetWantedTeam(network.UserSyncData).Select(c => c.Guid));
        Assert.DoesNotContain(main.Guid, tiers.GetWantedTeam(network.UserSyncData).Select(c => c.Guid));

        await new SmartRankUpHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger).ExecuteAsync(Context(network));

        Assert.Empty(calls);
        var balance = Assert.Single(log.Entries.Where(e => e.Message.StartsWith("SR+ fodder by element:")));
        Assert.Contains("Blue 1/2", balance.Message);
        Assert.Contains("Yellow 1/2", balance.Message);
    }

    [Fact]
    public async Task SmartRankUpUsesActualDeckProtectionsAndMasterBaseRarity()
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(new[] { PathCopy("cordie", 211, SRPlus, 120), PathCopy("deck", 212, SRPlus),
            PathCopy("free", 213, SRPlus), PathCopy("unranked-new-sr", 214, SRPlus) }).ToList();
        LoadPathMasters(chars, baseRarity: id => id == 214 ? SR : R);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        tiers.SetTier(211, "SS");
        var calls = new List<string>();
        using var network = OfflineNetwork((path, _) =>
        {
            calls.Add(path);
            return Reply(new RankUpResponse {UserSyncData = new()});
        });
        SeedPath(network, chars, "cordie");
        network.UserSyncData.UserDeckDtoInfos.Add(PathDeck(DeckUseContentType.GreenTower, "deck"));
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);

        await new SmartRankUpHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger).ExecuteAsync(Context(network));

        Assert.Empty(calls);
        Assert.Contains(log.Entries, e => e.Message.Contains("Green 1/2"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SmartRankUpStopsAtTenRequestsAcrossTheSameJobsRetry(bool loseSession)
    {
        var baseFive = PathBase();
        var groups = Enumerable.Range(301, 12).SelectMany(i => new[] {PathCopy($"first-{i}", i, SR), PathCopy($"second-{i}", i, SR)});
        var chars = baseFive.Concat(groups).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        var calls = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/character/rankUp", path);
            var material = Assert.Single(MessagePackSerializer.Deserialize<RankUpRequest>(body).RankUpList);
            calls.Add(material.TargetGuid);
            if (loseSession && calls.Count == 6) return Error(ErrorCode.CommonNoSession);
            var id = long.Parse(material.TargetGuid.Split('-')[1]);
            return Reply(new RankUpResponse {UserSyncData = new()
            {
                UserCharacterDtoInfos = [PathCopy(material.TargetGuid, id, SRPlus)],
                DeletedCharacterGuidList = [material.MaterialGuid1]
            }});
        });
        SeedPath(network, chars, baseFive[0].Guid);
        using var services = LogServices();
        var logger = JobLog(services);
        IBudgetedActionHandler handler = new SmartRankUpHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger);
        var context = Context(network);
        var budget = new ActionRunBudget();

        await handler.ExecuteAsync(context, budget);
        if (loseSession)
        {
            Assert.Equal(6, calls.Count);
            await handler.ExecuteAsync(context, budget);
        }

        Assert.Equal(10, calls.Count);
        Assert.Equal(10, budget.Attempts);
        Assert.Equal(loseSession ? 9 : 10, network.UserSyncData.UserCharacterDtoInfos.Count(c => c.RarityFlags == SRPlus));
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 3)]
    public async Task FillLevelLinkHonorsTheSettingAndNeverSeatsAReservedCharactersWeakerCopy(bool withFodder, int expected)
    {
        var baseFive = PathBase().Take(4).Append(PathCopy("cordie", 221, SRPlus, 120)).ToList();
        var chars = baseFive.Concat(Enumerable.Range(222, 5).Select(i => PathCopy($"fodder-{i}", i, SRPlus)))
            .Append(PathCopy("weaker", 222, SR)).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        var settings = PathSettings(db);
        await settings.SaveSettingAsync(1, AutopilotJob.SettingKey, new AutopilotConfig {RankUpWithFodder = withFodder});
        var calls = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/levelLink/setMember", path);
            var add = MessagePackSerializer.Deserialize<SetMemberRequest>(body);
            calls.Add(add.UserCharacterGuid);
            return Reply(new SetMemberResponse {UserSyncData = new()});
        });
        SeedPath(network, chars, "cordie");
        using var services = LogServices();
        var logger = JobLog(services);

        await new AutoFillLevelLinkHandler(new GrowthTracker(db, logger), tiers, settings, logger).ExecuteAsync(Context(network));

        Assert.Equal(expected, calls.Count);
        Assert.DoesNotContain("weaker", calls);
        Assert.Equal(!withFodder, calls.Contains("fodder-222"));
        Assert.Equal(!withFodder, calls.Contains("fodder-223"));
    }

    [Theory]
    [InlineData(3500, 0, 5, "5-reset limit")]
    [InlineData(3250, 0, 5, "5-reset limit")]
    [InlineData(3050, 0, 1, "3,000 free diamonds")]
    [InlineData(3049, 0, 0, "3,000 free diamonds")]
    [InlineData(3500, 1, 0, "holds paid diamonds")]
    public async Task PromoteBaseCapsRequestsAndPreservesFreeDiamonds(long free, long paid, int expected, string reason)
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(Enumerable.Range(401, 7).Select(i => PathCopy($"stranded-{i}", i, SR, 50))).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        var calls = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/character/resetLevel", path);
            var guid = MessagePackSerializer.Deserialize<ResetLevelRequest>(body).UserCharacterGuid;
            calls.Add(guid);
            return PathResetReply(guid, long.Parse(guid.Split('-')[1]), free -= OrtegaConst.Character.ResetLevelRequiredCurrency);
        });
        SeedPath(network, chars, baseFive[0].Guid, free, paid);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);

        await new AutoPromoteBaseHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger).ExecuteAsync(ResetPathContext(network));

        Assert.Equal(expected, calls.Count);
        Assert.Contains(log.Entries, e => e.Message.Contains("skipped reset") && e.Message.Contains(reason));
        Assert.True(free >= 3000);
    }

    [Fact]
    public async Task PromoteBaseSharesItsResetBudgetAcrossItsJobsRetry()
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(Enumerable.Range(411, 7).Select(i => PathCopy($"stranded-{i}", i, SR, 50))).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        var calls = new List<string>();
        long free = 3500;
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/character/resetLevel", path);
            var guid = MessagePackSerializer.Deserialize<ResetLevelRequest>(body).UserCharacterGuid;
            calls.Add(guid);
            if (calls.Count == 3) return Error(ErrorCode.CommonNoSession);
            return PathResetReply(guid, long.Parse(guid.Split('-')[1]), free -= OrtegaConst.Character.ResetLevelRequiredCurrency);
        });
        SeedPath(network, chars, baseFive[0].Guid, free);
        using var services = LogServices();
        var logger = JobLog(services);
        IBudgetedActionHandler handler = new AutoPromoteBaseHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger);
        var context = ResetPathContext(network);
        network.SessionLost += () => context.AccountInfo.IsLoggedIn = false;
        var executor = new ActionExecutor(NullLogger<ActionExecutor>.Instance, logger, services);
        var relogins = 0;

        await executor.ExecuteActionsAsync(context, [handler], account =>
        {
            relogins++;
            Assert.Equal(3, calls.Count);
            Assert.Equal(ErrorCode.CommonNoSession, network.LastSessionError);
            account.AccountInfo.IsLoggedIn = true;
            return Task.FromResult(true);
        }, () => Task.CompletedTask);

        Assert.Equal(1, relogins);

        Assert.Equal(5, calls.Count);
        Assert.Equal(3300, free);
    }

    [Fact]
    public async Task PromoteBaseRechecksCurrentBaseAndEverythingDeckedBeforeEveryReset()
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(new[] {PathCopy("safe", 421, SR, 50), PathCopy("moves-into-base", 422, SR, 50),
            PathCopy("already-decked", 423, SR, 50), PathCopy("moves-into-deck", 424, SR, 50)}).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        var calls = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/character/resetLevel", path);
            var guid = MessagePackSerializer.Deserialize<ResetLevelRequest>(body).UserCharacterGuid;
            calls.Add(guid);
            if (guid != "safe") return Reply(new ResetLevelResponse {UserSyncData = new()});

            return Reply(new ResetLevelResponse {UserSyncData = new()
            {
                UserCharacterDtoInfos = [PathCopy("safe", 421, SR), PathCopy("moves-into-base", 422, SSR, 130)],
                UserItemDtoInfo = [PathCurrency(ItemType.CurrencyFree, 3450)],
                UserDeckDtoInfos = [PathDeck(DeckUseContentType.BlueTower, "moves-into-deck")]
            }});
        });
        SeedPath(network, chars, baseFive[0].Guid, 3500);
        network.UserSyncData.UserDeckDtoInfos.Add(PathDeck(DeckUseContentType.GreenTower, "already-decked"));
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);

        await new AutoPromoteBaseHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger).ExecuteAsync(ResetPathContext(network));

        Assert.Equal(new[] {"safe"}, calls);
        Assert.Contains(log.Entries, e => e.Message.Contains("base five still need the copy"));
        Assert.Equal(2, log.Entries.Count(e => e.Message.Contains("saved deck or protected team")));
    }

    [Fact]
    public async Task PromoteBaseDoesNotResetAnAlreadyDisplacedCopyDuringASubsequentSwap()
    {
        var baseFive = PathBase().Take(3).Concat(new[] { PathCopy("old-second", 431, SRPlus, 120),
            PathCopy("old-first", 432, SRPlus, 120) }).ToList();
        var chars = baseFive.Concat(new[] {PathCopy("incoming-first", 433, SSR), PathCopy("incoming-second", 434, SSR),
            PathCopy("other-levelling", 435, SSR)}).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive.Take(3));
        foreach (var id in new long[] {433, 434, 435}) tiers.SetTier(id, "A");
        long free = 3500;
        var timeline = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/character/bulkLevelUp")
            {
                var move = MessagePackSerializer.Deserialize<BulkLevelUpRequest>(body);
                timeline.Add(move.UserCharacterGuid);
                return Reply(new BulkLevelUpResponse {UserSyncData = new()
                {
                    UserCharacterDtoInfos = move.UserCharacterGuid == "incoming-first"
                        ? [PathCopy("incoming-first", 433, SSR, 120), PathCopy("other-levelling", 435, SSR, 120)]
                        : [PathCopy("incoming-second", 434, SSR, 121)]
                }});
            }
            Assert.Equal("/character/resetLevel", path);
            var reset = MessagePackSerializer.Deserialize<ResetLevelRequest>(body);
            timeline.Add(reset.UserCharacterGuid);
            return PathResetReply(reset.UserCharacterGuid, reset.UserCharacterGuid == "old-first" ? 432 : 431,
                free -= OrtegaConst.Character.ResetLevelRequiredCurrency, SRPlus);
        });
        SeedPath(network, chars, baseFive[0].Guid, free);
        var log = new RecordingJobLog
        {
            OnMessage = message =>
            {
                if (message.StartsWith("[LevelLink] Base:")) timeline.Add("promotion logged");
                return Task.CompletedTask;
            }
        };
        using var services = LogServices(log);
        var logger = JobLog(services);

        await new AutoPromoteBaseHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger).ExecuteAsync(ResetPathContext(network));

        Assert.Equal(new[] {"incoming-first", "old-first", "promotion logged", "incoming-second", "promotion logged", "old-second"}, timeline);
    }

    [Fact]
    public async Task PromoteBaseStopsWhenTheServerDoesNotConfirmTheDiamondDebit()
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(new[] { PathCopy("first", 441, SR, 50), PathCopy("other", 442, SR, 50) }).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        var calls = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/character/resetLevel", path);
            calls.Add(MessagePackSerializer.Deserialize<ResetLevelRequest>(body).UserCharacterGuid);
            return Reply(new ResetLevelResponse {UserSyncData = new() {UserCharacterDtoInfos = [PathCopy("first", 441, SR)]}});
        });
        SeedPath(network, chars, baseFive[0].Guid, 3050);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);

        await new AutoPromoteBaseHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger).ExecuteAsync(ResetPathContext(network));

        Assert.Equal(new[] {"first"}, calls);
        Assert.Contains(log.Entries, e => e.Message.Contains("free-diamond debit") && e.Level == "Warning");
        Assert.Contains(log.Entries, e => e.Message.Contains("skipped reset") && e.Message.Contains("could not be confirmed"));
    }

    private static AccountContext ResetPathContext(NetworkManager network)
    {
        var context = Context(network);
        context.TimeManager.SetTimeServerMb(new TimeServerMB(4, null, "", "", default, "-07:00:00", default, default, "", []));
        return context;
    }

    private static UserCharacterDtoInfo PathCopy(string guid, long id, CharacterRarityFlags rarity, long level = 1) =>
        new() {Guid = guid, CharacterId = id, RarityFlags = rarity, Level = level};

    private static List<UserCharacterDtoInfo> PathBase() =>
        Enumerable.Range(101, 5).Select(id => PathCopy($"base-{id}", id, SSR, 120)).ToList();

    private static TierListService PathTiers(IFreeSql db, IEnumerable<UserCharacterDtoInfo> highTier)
    {
        var tiers = new TierListService(db);
        foreach (var character in highTier) tiers.SetTier(character.CharacterId, "A");
        return tiers;
    }

    private static PlayerSettingService PathSettings(IFreeSql db) => new(db, NullLogger<PlayerSettingService>.Instance);

    private static void LoadPathMasters(IEnumerable<UserCharacterDtoInfo> chars,
        Func<long, ElementType>? element = null, Func<long, CharacterRarityFlags>? baseRarity = null)
    {
        Masters.CharacterTable.Load(MessagePackSerializer.ConvertFromJson(JsonSerializer.Serialize(chars.Select(c => c.CharacterId)
            .Distinct().Select(id => new {Id = id, ElementType = element?.Invoke(id) ?? ElementType.Green,
                RarityFlags = baseRarity?.Invoke(id) ?? R, NameKey = $"path-character-{id}", Name2Key = ""}))));
        Masters.CharacterRankUpMaterialTable.Load(MessagePackSerializer.Serialize(new CharacterRankUpMaterialMB[]
        {
            new(103, null, "", ElementClassificationType.DefaultElement, RankUpType.SameName, SR, SR, None, SRPlus),
            new(104, null, "", ElementClassificationType.DefaultElement, RankUpType.ElementType, SRPlus, SRPlus, SRPlus, SSR)
        }));
        Masters.CharacterLevelTable.Load(MessagePackSerializer.Serialize(Array.Empty<CharacterLevelMB>()));
    }

    private static void SeedPath(NetworkManager network, List<UserCharacterDtoInfo> chars, string main, long free = 3500, long paid = 0)
    {
        network.UserSyncData.UserCharacterDtoInfos = chars.ToList();
        network.UserSyncData.UserDeckDtoInfos = [PathDeck(DeckUseContentType.Boss, main)];
        network.UserSyncData.UserLevelLinkMemberDtoInfos = [];
        network.UserSyncData.UserLevelLinkDtoInfo = new() {PartyLevel = 120, MemberMaxCount = 8};
        network.UserSyncData.UserItemDtoInfo = [PathCurrency(ItemType.CurrencyFree, free), PathCurrency(ItemType.CurrencyPaid, paid)];
    }

    private static UserDeckDtoInfo PathDeck(DeckUseContentType type, string guid) => new() {DeckUseContentType = type, UserCharacterGuid1 = guid};
    private static UserItemDtoInfo PathCurrency(ItemType type, long count) => new() {ItemType = type, ItemId = 1, ItemCount = count};

    private static HttpResponseMessage PathResetReply(string guid, long id, long free, CharacterRarityFlags rarity = SR) =>
        Reply(new ResetLevelResponse {UserSyncData = new()
        {
            UserCharacterDtoInfos = [PathCopy(guid, id, rarity)],
            UserItemDtoInfo = [PathCurrency(ItemType.CurrencyFree, free)]
        }});
}
