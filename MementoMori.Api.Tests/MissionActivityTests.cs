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
    [InlineData(false, 5)]
    [InlineData(true, 0)]
    public async Task Mission_BeginnerUsesClearCountAndSkipsExpiredGroups(bool expired, long expected)
    {
        Masters.MissionClearCountRewardTable.Load(MessagePackSerializer.Serialize(new[]
        {
            new MissionClearCountRewardMB(1, null, "", MissionGroupType.Beginner, 5, [], [])
        }));
        Masters.TotalActivityMedalRewardTable.Load(MessagePackSerializer.Serialize(new[]
        {
            new TotalActivityMedalRewardMB(1, null, "", MissionGroupType.Daily, 20, 0, [], "", "", 0, [], 0)
        }));

        var counts = new List<long>();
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
                            UserMissionActivityDtoInfo = new() {MissionGroupType = group, RewardStatusDict = new() {{1, MissionActivityRewardStatusType.NotReceived}}},
                            UserMissionDtoInfoDict = expired ? new()
                            {
                                [default] = [new UserMissionDtoInfo {MissionStatusHistory = new() {{MissionStatusType.NotReceived, [100]}}}]
                            } : null!
                        }
                    }
                });
            }

            Assert.Equal("/mission/rewardMissionActivity", path);
            counts.Add(MessagePackSerializer.Deserialize<RewardMissionActivityRequest>(body).RequiredCount);
            return Reply(new RewardMissionActivityResponse());
        });
        using var services = LogServices();
        var handler = new MissionRewardHandler(NullLogger<MissionRewardHandler>.Instance, JobLog(services), services);

        await handler.ExecuteAsync(Context(network));

        Assert.Equal(expected == 0 ? [] : new[] {expected}, counts);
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

    [Theory]
    [InlineData(1796875200000, 10, false)]
    [InlineData(1796875200000, 11, true)]
    [InlineData(-1, 11, false)]
    [InlineData(0, 11, false)]
    public void Mission_ExpirationUsesServerWallClock(long expiration, int utcHour, bool expired)
    {
        var now = new DateTimeOffset(2026, 12, 10, utcHour, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        Assert.Equal(expired, MissionRewardHandler.IsExpired(expiration, now, TimeSpan.FromHours(-7)));
    }
}
