using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Ranking;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Achievement reward claim handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AchievementRewardHandler : IGameActionHandler
{
    private readonly ILogger<AchievementRewardHandler> _logger;
    private readonly JobLogger _jobLogger;

    public string ActionName => Text.T("ActionAchievementReward");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("JobCheckingAchievementRewards"));

        try
        {
            await nm.SendRequest<GetPlayerRankingRequest, GetPlayerRankingResponse>(new GetPlayerRankingRequest());

            var claimedCount = 0;
            if (nm.UserSyncData.ReceivableAchieveRankingRewardIdMap != null)
            {
                foreach (var (rankingDataType, mbId) in nm.UserSyncData.ReceivableAchieveRankingRewardIdMap)
                {
                    foreach (var mb in Masters.AchieveRankingRewardTable.GetByRankingDataType(rankingDataType))
                    {
                        if (mb.Id > mbId || nm.UserSyncData.ReceivedAchieveRankingRewardIdList.Contains(mb.Id))
                            continue;

                        try
                        {
                            var response = await nm.SendRequest<ReceiveAchieveRankingRewardRequest, ReceiveAchieveRankingRewardResponse>(
                                new ReceiveAchieveRankingRewardRequest { AchieveRankingRewardMBId = mb.Id });
                            claimedCount++;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to claim achievement reward {MbId} for user {UserId}", mb.Id, userId);
                        }
                    }
                }
            }

            if (claimedCount > 0)
            {
                await _jobLogger.LogAsync(userId, Text.T("JobAchievementRewardsClaimed", claimedCount));
            }
            else
            {
                await _jobLogger.LogAsync(userId, Text.T("JobNoAchievementRewards"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check achievement rewards for user {UserId}", userId);
        }
    }
}
