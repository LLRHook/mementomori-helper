using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Mission;
using MementoMori.Ortega.Share.Data.ApiInterface.PictureBook;
using MementoMori.Ortega.Share.Data.Mission;
using MementoMori.Ortega.Share.Master.Data;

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
                var request = new GetMissionInfoRequest { TargetMissionGroupList = [group] };
                var resp = await nm.SendRequest<GetMissionInfoRequest, GetMissionInfoResponse>(request);
                foreach (var (groupType, info) in resp.MissionInfoDict ?? new())
                    missionInfoResp.MissionInfoDict[groupType] = info;

                if (group == MissionGroupType.Main && nm.UserSyncData.HasTransitionedPanelPictureBook == false
                    && resp.MissionInfoDict?.TryGetValue(group, out var main) == true && HasPendingPanelIndexMission(main))
                {
                    var transition = await nm.SendRequestIfAsync<TransitionPanelPictureBookRequest, TransitionPanelPictureBookResponse>(
                        new(), data => data.HasTransitionedPanelPictureBook == false);
                    if (transition != null)
                    {
                        var refreshed = await nm.SendRequest<GetMissionInfoRequest, GetMissionInfoResponse>(request);
                        if (refreshed.MissionInfoDict?.TryGetValue(group, out var updated) == true)
                            missionInfoResp.MissionInfoDict[group] = updated;
                    }
                }
            }
            catch (NetworkManager.ApiErrorException e)
            {
                if (e.MayHaveLostSession) return;
            }
        }

        // 2. Claim the normal mission rewards: claim per group; a panel mission whose previous sheet is not cleared reports MissionNotClearedPrevSheetMission, so do not let it drag down the other groups
        foreach (var (groupType, group) in missionInfoResp.MissionInfoDict)
        {
            // A group can end before its completed rewards stop being claimable.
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
                if (e.MayHaveLostSession) return;
            }
        }

        // 3. Claim the activity rewards (Activity Rewards)
        var clearCountRewards = MissionClearCountRewardTable.GetArray();
        var medalRewards = TotalActivityMedalRewardTable.GetArray();
        foreach (var (groupType, group) in missionInfoResp.MissionInfoDict)
        {
            var activityInfo = group.UserMissionActivityDtoInfo;
            if (activityInfo?.RewardStatusDict == null || activityInfo.MissionGroupType != groupType) continue;

            foreach (var reward in activityInfo.RewardStatusDict)
            {
                if (reward.Value != MissionActivityRewardStatusType.NotReceived) continue;
                if (RequiredActivityCount(groupType, reward.Key, clearCountRewards, medalRewards) is not { } count) continue;

                try
                {
                    await nm.SendRequest<RewardMissionActivityRequest, RewardMissionActivityResponse>(new RewardMissionActivityRequest
                    {
                        MissionGroupType = groupType,
                        RequiredCount = count
                    });

                    await _jobLogger.LogAsync(userId, Text.T("MissionActivityClaimed", groupType, count));
                }
                catch (Exception ex)
                {
                    // This endpoint can drop the session after an error.
                    _logger.LogWarning(ex, "Failed to reward mission activity for user {UserId}", userId);
                    await _jobLogger.LogAsync(userId, Text.T("MissionCheckDone"));
                    return;
                }
            }
        }

        await _jobLogger.LogAsync(userId, Text.T("MissionCheckDone"));
    }

    private static bool HasPendingPanelIndexMission(MissionInfo main) =>
        main.UserMissionDtoInfoDict?.Values.SelectMany(missions => missions)
            .Any(m => m.AchievementType == MissionAchievementType.PictureBookTransitionPanel
                && m.MissionStatusHistory != null && m.Any(MissionStatusType.Progress)) == true;

    internal static long? RequiredActivityCount(MissionGroupType group, long rewardId,
        IEnumerable<MissionClearCountRewardMB> clearCountRewards, IEnumerable<TotalActivityMedalRewardMB> medalRewards)
    {
        // The two tables reuse IDs. Match the mission group as well as the row ID.
        var count = group is MissionGroupType.Beginner or MissionGroupType.Limited
            ? clearCountRewards.FirstOrDefault(r => r.Id == rewardId && r.MissionGroupType == group)?.RequiredClearCount
            : medalRewards.FirstOrDefault(r => r.Id == rewardId && r.MissionGroupType == group)?.RequiredActivityMedalCount;
        return count > 0 ? count : null;
    }
}
