using MementoMori.Api.Handlers;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Mission;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Mission;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Mission_ClaimsAvailableRewardsEvenAfterExpiration(bool expired, bool loseSession)
    {
        long[] thresholds = [5, 15, 30, 50, 70];
        Masters.MissionClearCountRewardTable.Load(MessagePackSerializer.Serialize(thresholds.Select((count, index) =>
            new MissionClearCountRewardMB(index + 1, null, "", MissionGroupType.Beginner, count, [], [])).ToArray()));
        Masters.TotalActivityMedalRewardTable.Load(MessagePackSerializer.Serialize(new[]
        {
            new TotalActivityMedalRewardMB(1, null, "", MissionGroupType.Daily, 20, 0, [], "", "", 0, [], 0)
        }));

        var counts = new List<long>();
        var missions = new List<long>();
        var claimed = new HashSet<long>();
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/mission/getMissionInfo")
            {
                var group = MessagePackSerializer.Deserialize<GetMissionInfoRequest>(body).TargetMissionGroupList.Single();
                return Reply(new GetMissionInfoResponse
                {
                    MissionInfoDict = group != MissionGroupType.Beginner ? new() : new()
                    {
                        [group] = new MissionInfo
                        {
                            MissionExpirationTimeStamp = DateTimeOffset.UtcNow.AddHours(expired ? -1 : 1).ToUnixTimeMilliseconds(),
                            UserMissionActivityDtoInfo = new()
                            {
                                MissionGroupType = group,
                                RewardStatusDict = thresholds.Select((count, index) => (Key: (long)index + 1, count))
                                    .ToDictionary(x => x.Key, x => claimed.Contains(x.count)
                                        ? MissionActivityRewardStatusType.Received : MissionActivityRewardStatusType.NotReceived)
                            },
                            UserMissionDtoInfoDict = new()
                            {
                                [default] = [new UserMissionDtoInfo {MissionStatusHistory = new()
                                {
                                    [missions.Count > 0 ? MissionStatusType.Received : MissionStatusType.NotReceived] = [100],
                                    [MissionStatusType.Progress] = [101]
                                }}]
                            }
                        }
                    }
                });
            }

            if (path == "/mission/rewardMission")
            {
                missions.AddRange(MessagePackSerializer.Deserialize<RewardMissionRequest>(body).TargetMissionIdList);
                return Reply(new RewardMissionResponse());
            }

            Assert.Equal("/mission/rewardMissionActivity", path);
            var request = MessagePackSerializer.Deserialize<RewardMissionActivityRequest>(body);
            Assert.Equal(MissionGroupType.Beginner, request.MissionGroupType);
            counts.Add(request.RequiredCount);
            if (loseSession) return Error(ErrorCode.CommonNoSession);
            claimed.Add(request.RequiredCount);
            return Reply(new RewardMissionActivityResponse());
        });
        using var services = LogServices();
        var handler = new MissionRewardHandler(NullLogger<MissionRewardHandler>.Instance, JobLog(services), services);
        var context = Context(network);

        await handler.ExecuteAsync(context);
        if (!loseSession) await handler.ExecuteAsync(context);

        Assert.Equal(new long[] {100}, missions);
        Assert.Equal(loseSession ? thresholds.Take(1) : thresholds, counts);
    }

    [Theory]
    [InlineData(MissionGroupType.Beginner, 1, 5L)]
    [InlineData(MissionGroupType.Limited, 6, 5L)]
    [InlineData(MissionGroupType.Daily, 1, 20L)]
    [InlineData(MissionGroupType.Weekly, 6, 20L)]
    [InlineData(MissionGroupType.Guild, 104, 3000L)]
    [InlineData(MissionGroupType.DailyBonus, 1001, 20L)]
    [InlineData(MissionGroupType.Collab, 1006, 10L)]
    [InlineData(MissionGroupType.Beginner, 6, null)]
    [InlineData(MissionGroupType.Limited, 1, null)]
    [InlineData(MissionGroupType.Daily, 6, null)]
    [InlineData(MissionGroupType.Weekly, 1, null)]
    [InlineData(MissionGroupType.Main, 1, null)]
    [InlineData(MissionGroupType.Comeback, 1, null)]
    [InlineData(MissionGroupType.NewCharacter, 1, null)]
    [InlineData(MissionGroupType.Panel, 1, null)]
    [InlineData(MissionGroupType.GuildTower, 1, null)]
    [InlineData(MissionGroupType.PopularityVote, 1, null)]
    [InlineData(MissionGroupType.BookSort, 1, null)]
    [InlineData(MissionGroupType.RentalRaid, 1, null)]
    [InlineData(MissionGroupType.MiningQuest, 1, null)]
    [InlineData(MissionGroupType.Collab, 0, null)]
    public void Mission_MapsOnlyRewardKeysInTheCorrectTableAndGroup(MissionGroupType group, long id, long? expected)
    {
        var clearCounts = new[]
        {
            new MissionClearCountRewardMB(1, null, "", MissionGroupType.Beginner, 5, [], []),
            new MissionClearCountRewardMB(6, null, "", MissionGroupType.Limited, 5, [], [])
        };
        var medalCounts = new[]
        {
            new TotalActivityMedalRewardMB(1, null, "", MissionGroupType.Daily, 20, 0, [], "", "", 0, [], 0),
            new TotalActivityMedalRewardMB(6, null, "", MissionGroupType.Weekly, 20, 0, [], "", "", 0, [], 0),
            new TotalActivityMedalRewardMB(104, null, "", MissionGroupType.Guild, 3000, 6, [], "", "", 0, [], 0),
            new TotalActivityMedalRewardMB(1001, null, "", MissionGroupType.DailyBonus, 20, 0, [], "", "", 0, [], 0),
            new TotalActivityMedalRewardMB(1006, null, "", MissionGroupType.Collab, 10, 0, [], "", "", 0, [], 0),
            new TotalActivityMedalRewardMB(0, null, "", MissionGroupType.Collab, 0, 0, [], "", "", 0, [], 0)
        };

        Assert.Equal(expected, MissionRewardHandler.RequiredActivityCount(group, id, clearCounts, medalCounts));
    }
}
