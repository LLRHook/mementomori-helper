using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Guild;
using MementoMori.Ortega.Share.Data.ApiInterface.Mission;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Extensions;
using MementoMori.Ortega.Share;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Mission claim handler (claims rewards and activity points)
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class MissionRewardHandler : IGameActionHandler
{
    private readonly ILogger<MissionRewardHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly IServiceProvider _serviceProvider;

    public string ActionName => Text.T("ActionMissionReward");

    // One request per group: a group that is not open (MissionNotOpenMission) would fail the whole request, so even the event missions could not be claimed
    private static readonly MissionGroupType[] Groups =
    {
        MissionGroupType.Daily, MissionGroupType.Weekly, MissionGroupType.Main, MissionGroupType.Guild,
        MissionGroupType.Limited, MissionGroupType.Collab, MissionGroupType.Comeback, MissionGroupType.Beginner, MissionGroupType.NewCharacter,
        MissionGroupType.Panel, MissionGroupType.GuildTower, MissionGroupType.PopularityVote, MissionGroupType.BookSort, MissionGroupType.RentalRaid,
    };

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("MissionChecking"));

        // 1. Get the mission info
        var missionInfoResp = new GetMissionInfoResponse { MissionInfoDict = new() };
        foreach (var group in Groups)
        {
            try
            {
                var resp = await nm.SendRequest<GetMissionInfoRequest, GetMissionInfoResponse>(
                    new GetMissionInfoRequest { TargetMissionGroupList = new List<MissionGroupType> { group } });
                foreach (var (groupType, info) in resp.MissionInfoDict ?? new())
                    missionInfoResp.MissionInfoDict[groupType] = info;
            }
            catch (NetworkManager.ApiErrorException) { }
        }

        // 2. Claim the normal mission rewards: claim per group; a panel mission whose previous sheet is not cleared reports MissionNotClearedPrevSheetMission, so do not let it drag down the other groups
        foreach (var (groupType, group) in missionInfoResp.MissionInfoDict)
        {
            if (group.UserMissionDtoInfoDict == null) continue;
            var ids = group.UserMissionDtoInfoDict.Values.SelectMany(l => l)
                .SelectMany(m => m.MissionStatusHistory != null && m.MissionStatusHistory.TryGetValue(MissionStatusType.NotReceived, out var v) ? v : new List<long>())
                .ToList();
            if (ids.Count == 0) continue;
            try
            {
                await nm.SendRequest<RewardMissionRequest, RewardMissionResponse>(new RewardMissionRequest { TargetMissionIdList = ids });
                await _jobLogger.LogAsync(userId, Text.T("MissionRewardsClaimed", ids.Count));
            }
            catch (NetworkManager.ApiErrorException e)
            {
                _logger.LogWarning("Mission claim {Group} skipped: {Error}", groupType, e.Message);
            }
        }

        // 3. Claim the activity rewards (Activity Rewards)
        foreach (var pair in missionInfoResp.MissionInfoDict)
        {
            var activityInfo = pair.Value.UserMissionActivityDtoInfo;
            if (activityInfo?.RewardStatusDict == null) continue;

            foreach (var reward in activityInfo.RewardStatusDict)
            {
                if (reward.Value == MissionActivityRewardStatusType.NotReceived)
                {
                    var rewardMb = Masters.TotalActivityMedalRewardTable.GetById(reward.Key);
                    if (rewardMb == null) continue;

                    try
                    {
                        await nm.SendRequest<RewardMissionActivityRequest, RewardMissionActivityResponse>(new RewardMissionActivityRequest
                        {
                            MissionGroupType = pair.Key,
                            RequiredCount = rewardMb.RequiredActivityMedalCount
                        });

                        await _jobLogger.LogAsync(userId, Text.T("MissionActivityClaimed", pair.Key, rewardMb.RequiredActivityMedalCount));
                    }
                    catch (Exception ex)
                    {
                        // When this request errors, the game server drops the session (UncaughtException → NoSession), so do not try anything else
                        _logger.LogWarning(ex, "Failed to reward mission activity for user {UserId}", userId);
                        await _jobLogger.LogAsync(userId, Text.T("MissionCheckDone"));
                        return;
                    }
                }
            }
        }

        await _jobLogger.LogAsync(userId, Text.T("MissionCheckDone"));
    }
}
