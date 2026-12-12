using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Mission;
using MementoMori.Ortega.Share.Data.ApiInterface.PictureBook;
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

    [Fact]
    public async Task PanelIndex_RechecksVisitInsideTheRequestLock()
    {
        var allowVisitResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<TransitionPanelPictureBookResponse>? concurrentVisit = null;
        var transitionRequests = 0;
        NetworkManager network = null!;
        using var offline = OfflineNetwork(async (path, body) =>
        {
            if (path == "/pictureBook/transitionPanelPictureBook")
            {
                transitionRequests++;
                await allowVisitResponse.Task;
                return Reply(new TransitionPanelPictureBookResponse
                {
                    UserSyncData = new() {HasTransitionedPanelPictureBook = true}
                });
            }

            Assert.Equal("/mission/getMissionInfo", path);
            var group = MessagePackSerializer.Deserialize<GetMissionInfoRequest>(body).TargetMissionGroupList.Single();
            if (group != MissionGroupType.Main) return Reply(new GetMissionInfoResponse());
            // Queue the other visit while this request holds the semaphore. Its response
            // can only update sync data after the handler has made its outer check.
            concurrentVisit ??= network.SendRequest<TransitionPanelPictureBookRequest, TransitionPanelPictureBookResponse>(new());
            return Reply(new GetMissionInfoResponse
            {
                MissionInfoDict = new()
                {
                    [MissionGroupType.Main] = new MissionInfo
                    {
                        UserMissionDtoInfoDict = new()
                        {
                            [MissionType.Main] =
                            [
                                new() {AchievementType = MissionAchievementType.PictureBookTransitionPanel,
                                    MissionStatusHistory = new() {[MissionStatusType.Progress] = [1184]}}
                            ]
                        }
                    }
                }
            });
        });
        network = offline;
        network.UserSyncData.HasTransitionedPanelPictureBook = false;
        using var services = LogServices();
        var handler = new MissionRewardHandler(NullLogger<MissionRewardHandler>.Instance, JobLog(services), services);

        var missionRun = handler.ExecuteAsync(Context(network));
        try
        {
            Assert.NotNull(concurrentVisit);
            Assert.False(missionRun.IsCompleted);
            Assert.False(network.UserSyncData.HasTransitionedPanelPictureBook);
        }
        finally
        {
            allowVisitResponse.SetResult();
            await missionRun;
        }

        Assert.True(network.UserSyncData.HasTransitionedPanelPictureBook);
        Assert.Equal(1, transitionRequests);
    }
}
