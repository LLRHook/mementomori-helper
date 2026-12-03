using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Api.Utils;
using MementoMori.Ortega.Common.Utils;
using MementoMori.Ortega.Share.Data.ApiInterface.BountyQuest;
using MementoMori.Ortega.Share.Data.BountyQuest;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Extensions;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Bounty quest auto-dispatch handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class BountyQuestDispatchHandler : IGameActionHandler
{
    private readonly ILogger<BountyQuestDispatchHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly PlayerSettingService _settingService;

    public string ActionName => Text.T("ActionBountyQuestDispatch");

    /// <summary>
    /// Expected number of diamonds gained per refresh, which costs 20 diamonds (depends on the quest board level)
    /// Data source: https://x.com/bumiudi/status/1786553689932718292
    /// </summary>
    private static readonly Dictionary<long, double> DiamondExpectedCount = new()
    {
        [8] = 13,
        [7] = 11.6,
        [6] = 9.8,
        [5] = 7.9,
        [4] = 5.7
    };

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        // Check whether the bounty quest feature is unlocked
        var userSyncData = nm.UserSyncData;
        var openContentMb = OpenContentTable.GetByOpenCommandType(OpenCommandType.BountyQuest);
        var isAvailable = userSyncData?.UserBattleBossDtoInfo?.BossClearMaxQuestId >= openContentMb.OpenContentValue;
        
        if (!isAvailable)
        {
            await _jobLogger.LogAsync(userId, Text.T("BountyNotUnlocked"));
            return;
        }

        await _jobLogger.LogAsync(userId, Text.T("BountyDispatchStarting"));

        // Get the config
        var bountyQuestAuto = await _settingService.GetBountyQuestAutoSettingsAsync(userId);
        var bountyQuestOption = await _settingService.GetBountyQuestSettingsAsync(userId);

        // Get the bounty quest list
        var response1 = await GetBountyRequestInfo(nm);
        if (response1 == null) return;

        // Determine whether target items are configured
        if (bountyQuestAuto?.TargetItems.Count > 0)
        {
            var itemNames = string.Join(",", bountyQuestAuto.TargetItems.Select(ItemUtil.GetItemName));
            await _jobLogger.LogAsync(userId, Text.T("BountyTargetItems", itemNames));
            await _jobLogger.LogAsync(userId, Text.T("BountyDispatchingTargeted"));
            
            var bountyQuestStartInfos = BountyQuestAutoFormationUtil.CalcAutoFormation(response1, userSyncData!, bountyQuestAuto);
            await DispatchAsync(nm, bountyQuestStartInfos, userId);
        }
        else
        {
            await _jobLogger.LogAsync(userId, Text.T("BountyDispatchingAll"));
            var bountyQuestStartInfos = BountyQuestAutoFormationUtil.CalcAutoFormation(response1, userSyncData!, bountyQuestAuto ?? new GameConfig.BountyQuestAutoConfig(), force: true);
            await DispatchAsync(nm, bountyQuestStartInfos, userId);
        }

        // Refetch the quest list
        response1 = await GetBountyRequestInfo(nm);
        if (response1 == null) return;

        // Check whether a refresh is needed (only refresh when the target items include currency)
        if (!bountyQuestAuto!.TargetItems.Exists(d => d.IsCurrency())) return;

        // If refreshing is disabled, do not refresh
        if (bountyQuestOption.MaxRefreshCount == 0) return;

        // If the level is not in the list, do not refresh (level too low)
        if (!DiamondExpectedCount.ContainsKey(response1.UserBoardRank)) return;

        // Handle the daily refresh count
        var date = context.TimeManager.ServerNow.ToString("yyyy-MM-dd");
        if (!bountyQuestOption.TodayRefreshCount.ContainsKey(date))
        {
            bountyQuestOption.TodayRefreshCount.Clear();
            bountyQuestOption.TodayRefreshCount.Add(date, 0);
            
            // Save the updated config
            await _settingService.SaveSettingAsync(userId, SettingKeys.BountyQuest, bountyQuestOption);
        }

        // Auto-refresh logic (at most 100 loop iterations, to prevent an infinite loop)
        for (var i = 0; i < 100; i++)
        {
            response1 = await GetBountyRequestInfo(nm);
            if (response1 == null) return;

            // Get the undispatched quests
            var notDispatchedQuests = response1.BountyQuestInfos
                .Where(d => response1.UserBountyQuestDtoInfos.Find(x => d.BountyQuestId == x.BountyQuestId)?.BountyQuestEndTime == 0)
                .ToList();

            // Calculate the expected diamond gain
            var expectedDiamond = DiamondExpectedCount[response1.UserBoardRank] * notDispatchedQuests.Count;
            var eventMb = BountyQuestEventTable.GetByInTime(d => context.TimeManager.IsInTime(d));
            if (eventMb != null)
            {
                expectedDiamond *= 1 + eventMb.MultipleNumber / 100.0;
            }

            // If the expected gain is below 20 diamonds, dispatch directly without refreshing
            if (expectedDiamond < 20)
            {
                await _jobLogger.LogAsync(userId, Text.T("BountyLowExpectedValue"));
                var bountyQuestStartInfos = BountyQuestAutoFormationUtil.CalcAutoFormation(response1, userSyncData!, bountyQuestAuto, force: true);
                await DispatchAsync(nm, bountyQuestStartInfos, userId);
                break;
            }

            // If the refresh limit has been reached, dispatch directly
            if (bountyQuestOption.MaxRefreshCount <= bountyQuestOption.TodayRefreshCount[date])
            {
                await _jobLogger.LogAsync(userId, Text.T("BountyRefreshLimitReached", bountyQuestOption.TodayRefreshCount[date], bountyQuestOption.MaxRefreshCount));
                var bountyQuestStartInfos = BountyQuestAutoFormationUtil.CalcAutoFormation(response1, userSyncData!, bountyQuestAuto, force: true);
                await DispatchAsync(nm, bountyQuestStartInfos, userId);
                break;
            }

            // Perform the refresh
            await _jobLogger.LogAsync(userId, 
                Text.T("BountyRefreshing", expectedDiamond, bountyQuestOption.TodayRefreshCount[date], bountyQuestOption.MaxRefreshCount));

            await nm.SendRequest<RemakeRequest, RemakeResponse>(new RemakeRequest());
            
            // Update the refresh count
            bountyQuestOption.TodayRefreshCount[date]++;
            await _settingService.SaveSettingAsync(userId, SettingKeys.BountyQuest, bountyQuestOption);

            // Refetch the quest list
            response1 = await GetBountyRequestInfo(nm);
            if (response1 == null) return;

            // Get the undispatched quests after the refresh
            notDispatchedQuests = response1.BountyQuestInfos
                .Where(d => response1.UserBountyQuestDtoInfos.Find(x => d.BountyQuestId == x.BountyQuestId)?.BountyQuestEndTime == 0)
                .ToList();

            // Check whether there is a diamond quest
            var diamondQuests = notDispatchedQuests.Where(d => d.RewardItems.Exists(x => x.IsCurrency())).ToList();
            if (diamondQuests.Count > 0)
            {
                // There is a diamond quest: dispatch
                var bountyQuestStartInfos = BountyQuestAutoFormationUtil.CalcAutoFormation(response1, userSyncData!, bountyQuestAuto, diamondQuestOnly: true);
                await DispatchAsync(nm, bountyQuestStartInfos, userId);
            }
        }

        // Finally fetch the quest list once more to update the state
        await GetBountyRequestInfo(nm);
        await _jobLogger.LogAsync(userId, Text.T("BountyDispatchDone"));
    }

    private async Task<GetListResponse?> GetBountyRequestInfo(NetworkManager nm)
    {
        try
        {
            var response = await nm.SendRequest<GetListRequest, GetListResponse>(new GetListRequest());
            return response;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get bounty quest list");
            return null;
        }
    }

    private async Task DispatchAsync(NetworkManager nm, List<BountyQuestStartInfo> bountyQuestStartInfos, long userId)
    {
        foreach (var bountyQuestStartInfo in bountyQuestStartInfos)
        {
            try
            {
                var startResponse = await nm.SendRequest<StartRequest, StartResponse>(
                    new StartRequest { BountyQuestStartInfos = new List<BountyQuestStartInfo> { bountyQuestStartInfo } });
                
                await _jobLogger.LogAsync(userId, Text.T("BountyDispatched", bountyQuestStartInfo.BountyQuestId));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to dispatch bounty quest {BountyQuestId}", bountyQuestStartInfo.BountyQuestId);
            }
        }
    }
}
