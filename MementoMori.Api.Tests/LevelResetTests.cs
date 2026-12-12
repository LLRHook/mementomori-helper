using MementoMori.Api.Autopilot;
using MementoMori.Api.Handlers;
using MementoMori.Api.Extensions;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Character;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;
using static MementoMori.Ortega.Share.Enums.CharacterRarityFlags;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Fact]
    public async Task Batch4_ResetLimitSurvivesRestartAndRenewsTheNextServerDay()
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(Enumerable.Range(411, 25).Select(i => PathCopy($"stranded-{i}", i, SR, 50))).ToList();
        LoadPathMasters(chars);
        var dbPath = Path.Combine(Path.GetTempPath(), $"L26-resets-{Guid.NewGuid():N}.db");
        IFreeSql OpenDb() => new FreeSql.FreeSqlBuilder()
            .UseConnectionString(FreeSql.DataType.Sqlite, $"Data Source={dbPath};Pooling=false").UseAutoSyncStructure(true).Build();
        var calls = new List<string>();
        long free = 5_000;
        using var services = LogServices();
        var logger = JobLog(services);

        async Task RunJobs(int jobs, string offset)
        {
            using var db = OpenDb();
            using var network = OfflineNetwork((path, body) =>
            {
                Assert.Equal("/character/resetLevel", path);
                var guid = MessagePackSerializer.Deserialize<ResetLevelRequest>(body).UserCharacterGuid;
                calls.Add(guid);
                return PathResetReply(guid, long.Parse(guid.Split('-')[1]), free -= 50);
            });
            SeedPath(network, chars.Where(c => !calls.Contains(c.Guid)).ToList(), baseFive[0].Guid, free);
            var context = Context(network);
            context.TimeManager.SetTimeServerMb(new TimeServerMB(4, null, "", "", default, offset, default, default, "", []));
            var handler = new AutoPromoteBaseHandler(new GrowthTracker(db, logger), PathTiers(db, baseFive), PathSettings(db), logger);
            for (var i = 0; i < jobs; i++) await handler.ExecuteAsync(context);
        }

        try
        {
            await RunJobs(4, "-07:00:00");
            Assert.Equal(20, calls.Count);
            await RunJobs(1, "-07:00:00");
            Assert.Equal(20, calls.Count);
            await RunJobs(1, "17:00:00");
            Assert.Equal(25, calls.Count);
            Assert.Equal(3_750, free);
        }
        finally
        {
            File.Delete(dbPath);
        }
    }

    [Fact]
    public async Task Batch4_LogsSkippedResetOnlyWhenTheReasonChanges()
    {
        var baseFive = PathBase();
        var chars = baseFive.Append(PathCopy("stranded", 411, SR, 50)).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        using var network = OfflineNetwork((path, _) => new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest));
        SeedPath(network, chars, baseFive[0].Guid, 3_049);
        var context = ResetPathContext(network);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);
        var handler = new AutoPromoteBaseHandler(new GrowthTracker(db, logger), PathTiers(db, baseFive), PathSettings(db), logger);

        await handler.ExecuteAsync(context);
        await handler.ExecuteAsync(context);
        network.UserSyncData.UserDeckDtoInfos.Add(PathDeck(DeckUseContentType.BlueTower, "stranded"));
        await handler.ExecuteAsync(context);
        await handler.ExecuteAsync(context);
        network.UserSyncData.UserDeckDtoInfos.RemoveAt(1);
        await handler.ExecuteAsync(context);

        var skips = log.Entries.Where(e => e.Message.Contains("skipped reset")).Select(e => e.Message).ToList();
        Assert.Equal(3, skips.Count);
        Assert.Contains("fewer than 3,000", skips[0]);
        Assert.Contains("saved deck", skips[1]);
        Assert.Contains("fewer than 3,000", skips[2]);
    }

    [Fact]
    public async Task Batch4_DoesNotResetWhenTheServerClockIsUnavailable()
    {
        var baseFive = PathBase();
        var chars = baseFive.Append(PathCopy("stranded", 411, SR, 50)).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var sent = 0;
        using var network = OfflineNetwork((path, _) =>
        {
            sent++;
            return new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest);
        });
        SeedPath(network, chars, baseFive[0].Guid);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);
        await new AutoPromoteBaseHandler(new GrowthTracker(db, logger), PathTiers(db, baseFive), PathSettings(db), logger)
            .ExecuteAsync(Context(network));
        Assert.Equal(0, sent);
        Assert.Contains(log.Entries, e => e.Message.Contains("the server clock is unavailable"));
    }

    [Fact]
    public async Task Batch4_AWantedTeamCopyOutsideEveryDeckIsNotReset()
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(new[] {PathCopy("wanted", 471, SR, 50), PathCopy("plain", 472, SR, 50)}).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        tiers.SetTier(471, "SS");
        var calls = new List<string>();
        long free = 3500;
        using var network = OfflineNetwork((path, body) =>
        {
            Assert.Equal("/character/resetLevel", path);
            var guid = MessagePackSerializer.Deserialize<ResetLevelRequest>(body).UserCharacterGuid;
            calls.Add(guid);
            return PathResetReply(guid, 472, free -= OrtegaConst.Character.ResetLevelRequiredCurrency);
        });
        SeedPath(network, chars, baseFive[0].Guid, free);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);
        Assert.Contains("wanted", tiers.GetWantedTeam(network.UserSyncData).Select(c => c.Guid));
        Assert.DoesNotContain("wanted", network.UserSyncData.GetSavedDeckGuids());

        await new AutoPromoteBaseHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger).ExecuteAsync(ResetPathContext(network));

        Assert.Equal(new[] {"plain"}, calls);
        Assert.Contains(log.Entries, e => e.Message.Contains("skipped reset") && e.Message.Contains("saved deck or protected team"));
    }

    /// <summary>A reset the server rejects (not a session loss) ends resets for the job: the outcome of the spend is unknown.</summary>
    [Fact]
    public async Task Batch4_ARejectedResetStopsFurtherResetsInTheJob()
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(Enumerable.Range(481, 3).Select(i => PathCopy($"stranded-{i}", i, SR, 50))).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        var calls = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            calls.Add(MessagePackSerializer.Deserialize<ResetLevelRequest>(body).UserCharacterGuid);
            return Error(ErrorCode.InvalidRequestHeader);
        });
        SeedPath(network, chars, baseFive[0].Guid, 3500);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);
        var budget = new ActionRunBudget();
        IBudgetedActionHandler handler = new AutoPromoteBaseHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger);

        var context = ResetPathContext(network);
        await handler.ExecuteAsync(context, budget);
        await handler.ExecuteAsync(context, budget);

        Assert.Equal(new[] {"stranded-481"}, calls);
        Assert.True(budget.IsStopped);
        Assert.Equal(3, log.Entries.Count(e => e.Message.Contains("skipped reset") && e.Message.Contains("could not be confirmed")));
    }

    /// <summary>A copy that moved into the Level Link after the sweep listed it is not reset.</summary>
    [Fact]
    public async Task Batch4_ACopyThatEnteredTheLinkAfterPlanningIsNotReset()
    {
        var baseFive = PathBase();
        var chars = baseFive.Concat(new[] {PathCopy("first", 491, SR, 50), PathCopy("now-linked", 492, SR, 50)}).ToList();
        LoadPathMasters(chars);
        using var db = MemoryDb();
        var tiers = PathTiers(db, baseFive);
        var calls = new List<string>();
        using var network = OfflineNetwork((path, body) =>
        {
            calls.Add(MessagePackSerializer.Deserialize<ResetLevelRequest>(body).UserCharacterGuid);
            return Reply(new ResetLevelResponse {UserSyncData = new()
            {
                UserCharacterDtoInfos = [PathCopy("first", 491, SR)],
                UserItemDtoInfo = [PathCurrency(ItemType.CurrencyFree, 3450)],
                UserLevelLinkMemberDtoInfos = [new UserLevelLinkMemberDtoInfo {CellNo = 0, UserCharacterGuid = "now-linked", CharacterId = 492}]
            }});
        });
        SeedPath(network, chars, baseFive[0].Guid, 3500);
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var logger = JobLog(services);

        await new AutoPromoteBaseHandler(new GrowthTracker(db, logger), tiers, PathSettings(db), logger).ExecuteAsync(ResetPathContext(network));

        Assert.True(network.UserSyncData.IsLevelLinkMember("now-linked"));
        Assert.Equal(new[] {"first"}, calls);
        Assert.Contains(log.Entries, e => e.Message.Contains("skipped reset") && e.Message.Contains("linked, missing, or already level 1"));
    }

}
