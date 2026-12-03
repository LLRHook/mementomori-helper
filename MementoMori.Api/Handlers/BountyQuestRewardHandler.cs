using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.BountyQuest;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Bounty quest reward claim handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class BountyQuestRewardHandler : IGameActionHandler
{
    private readonly ILogger<BountyQuestRewardHandler> _logger;
    private readonly JobLogger _jobLogger;

    public string ActionName => Text.T("ActionBountyQuestReward");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;
        var timeManager = context.TimeManager;

        // Check whether the bounty quest feature is unlocked
        var userSyncData = nm.UserSyncData;
        var openContentMb = OpenContentTable.GetByOpenCommandType(OpenCommandType.BountyQuest);
        var isAvailable = userSyncData?.UserBattleBossDtoInfo?.BossClearMaxQuestId >= openContentMb.OpenContentValue;
        
        if (!isAvailable)
        {
            return;
        }

        await _jobLogger.LogAsync(userId, Text.T("BountyRewardStarting"));

        // Get the bounty quest list
        var getListResponse = await nm.SendRequest<GetListRequest, GetListResponse>(
            new GetListRequest());

        // Find the quests that are completed and whose rewards are not yet claimed
        var serverNow = timeManager.ServerNow;
        var currentTimestamp = new DateTimeOffset(serverNow).ToUnixTimeMilliseconds();

        var questIds = getListResponse.UserBountyQuestDtoInfos
            .Where(d => d.BountyQuestEndTime > 0 && !d.IsReward && currentTimestamp > d.BountyQuestEndTime)
            .Select(d => d.BountyQuestId)
            .ToList();

        if (questIds.Count > 0)
        {
            // Claim one by one: claiming several at once (Claim All) needs a level unlock and reports 142019 if locked (the fix for master #118)
            foreach (var questId in questIds)
            {
                RewardResponse rewardResponse;
                try
                {
                    rewardResponse = await nm.SendRequest<RewardRequest, RewardResponse>(
                        new RewardRequest
                        {
                            BountyQuestIds = new List<long> { questId },
                            ConsumeCurrency = 0,
                            IsQuick = false
                        });
                }
                catch (NetworkManager.ApiErrorException e) when (e.ErrorCode != ErrorCode.CommonNoSession && e.ErrorCode != ErrorCode.CommonLoggedInAnotherDevice)
                {
                    // A single quest that cannot be claimed (BountyQuestInvalidRewardBountyQuest etc.) does not affect the others
                    _logger.LogWarning("Bounty quest {QuestId} claim skipped: {Error}", questId, e.Message);
                    continue;
                }

                foreach (var item in rewardResponse.RewardItems ?? new())
                    await _jobLogger.LogAsync(userId, Text.T("BountyRewardItem", item.ItemType, item.ItemCount));
            }

            // Refresh the quest list
            await nm.SendRequest<GetListRequest, GetListResponse>(new GetListRequest());
            
            await _jobLogger.LogAsync(userId, Text.T("BountyRewardsClaimed", questIds.Count));
        }
        else
        {
            await _jobLogger.LogAsync(userId, Text.T("BountyNoRewards"));
        }

        // Finally fetch the quest list once more to update the state
        await nm.SendRequest<GetListRequest, GetListResponse>(new GetListRequest());
    }
}
