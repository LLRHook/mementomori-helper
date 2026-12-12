using MementoMori.Api.Handlers;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Mission;
using MementoMori.Ortega.Share.Data.Mission;
using MementoMori.Ortega.Share.Enums;
using MessagePack;
using Microsoft.Extensions.Logging.Abstractions;

namespace MementoMori.Api.Tests;

public partial class RewardAndBannerRegressionTests
{
    [Theory]
    [InlineData(false, true, false, 1, 1)]
    [InlineData(false, true, true, 2, 0)]
    [InlineData(true, true, false, 0, 1)]
    [InlineData(null, true, false, 0, 0)]
    [InlineData(false, false, false, 0, 0)]
    [InlineData(false, true, false, 1, 1, false)]
    public async Task PanelIndex_VisitsOnceAndClaimsOnlyAfterServerMarksReady(bool? visited, bool hasMission,
        bool rejectVisit, int expectedVisits, int expectedClaims, bool includesFlag = true)
    {
        var transitions = 0;
        var claims = new List<long>();
        using var network = OfflineNetwork((path, body) =>
        {
            if (path == "/mission/getMissionInfo")
            {
                var group = MessagePackSerializer.Deserialize<GetMissionInfoRequest>(body).TargetMissionGroupList.Single();
                return Reply(new GetMissionInfoResponse
                {
                    MissionInfoDict = group != MissionGroupType.Main ? new() : new()
                    {
                        [group] = new MissionInfo
                        {
                            UserMissionDtoInfoDict = new()
                            {
                                [MissionType.Main] =
                                [
                                    new() {AchievementType = MissionAchievementType.PictureBookTransitionPanel,
                                        MissionStatusHistory = hasMission ? new()
                                        {
                                            [claims.Count > 0 ? MissionStatusType.Received
                                                : visited == true ? MissionStatusType.NotReceived : MissionStatusType.Progress] = [1184]
                                        } : new()},
                                    new() {MissionStatusHistory = new() {[MissionStatusType.Progress] = [14, 18]}}
                                ]
                            }
                        }
                    }
                });
            }
            if (path == "/pictureBook/transitionPanelPictureBook")
            {
                transitions++;
                if (rejectVisit) return Error(ErrorCode.GachaNotOpen);
                visited = true;
                return new HttpResponseMessage
                {
                    Content = new ByteArrayContent(MessagePackSerializer.ConvertFromJson(includesFlag
                        ? """{"UserSyncData":{"HasTransitionedPanelPictureBook":true}}"""
                        : """{"UserSyncData":null}"""))
                };
            }
            Assert.Equal("/mission/rewardMission", path);
            claims.AddRange(MessagePackSerializer.Deserialize<RewardMissionRequest>(body).TargetMissionIdList);
            return Reply(new RewardMissionResponse());
        });
        network.UserSyncData.HasTransitionedPanelPictureBook = visited;
        var log = new RecordingJobLog();
        using var services = LogServices(log);
        var handler = new MissionRewardHandler(NullLogger<MissionRewardHandler>.Instance, JobLog(services), services);
        var context = Context(network);

        await handler.ExecuteAsync(context);
        Assert.Equal(Enumerable.Repeat(1184L, expectedClaims), claims);
        await handler.ExecuteAsync(context);

        Assert.Equal(expectedVisits, transitions);
        Assert.Equal(Enumerable.Repeat(1184L, expectedClaims), claims);
    }
}
