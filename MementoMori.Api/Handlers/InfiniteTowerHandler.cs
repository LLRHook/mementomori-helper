using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.TowerBattle;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Infinite Tower quick battle handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class InfiniteTowerHandler : IGameActionHandler
{
    private readonly ILogger<InfiniteTowerHandler> _logger;
    private readonly JobLogger _jobLogger;

    public string ActionName => Text.T("ActionInfiniteTower");

    private bool IsBossBattleQuickAvailable(UserSyncData syncData)
    {
        var vip = Masters.VipTable.GetByLevel(syncData.UserStatusDtoInfo.Vip);
        var isQuickAvailable = vip.IsQuickBossBattleAvailable;
        if (!isQuickAvailable) isQuickAvailable = syncData.UserBattleBossDtoInfo.BossClearMaxQuestId >= Masters.OpenContentTable.GetByOpenCommandType(OpenCommandType.BossBattleQuick).OpenContentValue;

        return isQuickAvailable;
    }


    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("TowerInfiniteQuickStarting"));

        try
        {
            var tower = nm.UserSyncData.UserTowerBattleDtoInfos.FirstOrDefault(d => d.TowerType == TowerType.Infinite);
            if (tower == null)
            {
                await _jobLogger.LogAsync(userId, Text.T("TowerInfiniteNoData"));
                return;
            }

            // Check whether quick battle is available
            var isBossBattleQuickAvailable = IsBossBattleQuickAvailable(nm.UserSyncData);
            if (!isBossBattleQuickAvailable)
            {
                isBossBattleQuickAvailable = nm.UserSyncData.UserBattleBossDtoInfo.BossClearMaxQuestId >=
                    Masters.OpenContentTable.GetByOpenCommandType(OpenCommandType.BossBattleQuick).OpenContentValue;
            }

            // 3 free per day, only use what is left (previously a fixed 3 was sent, which errored if it had already been played that day)
            var remaining = 3 - tower.TodayBattleCount;
            if (remaining <= 0)
            {
                await _jobLogger.LogAsync(userId, Text.T("TowerInfiniteUsedUp"));
            }
            else if (isBossBattleQuickAvailable)
            {
                var diamonds = nm.UserSyncData.GetUserItemCount(ItemType.CurrencyFree, isAnyCurrency: true);
                var bossQuickResponse = await nm.SendRequest<TowerBattleQuickRequest, TowerBattleQuickResponse>(
                    new TowerBattleQuickRequest
                    {
                        TargetTowerType = TowerType.Infinite,
                        TowerBattleQuestId = tower.MaxTowerBattleId,
                        QuickCount = remaining
                    });
                var spent = diamonds - nm.UserSyncData.GetUserItemCount(ItemType.CurrencyFree, isAnyCurrency: true);
                await _jobLogger.LogAsync(userId, spent > 0 ? Text.T("TowerInfiniteSpentDiamonds", spent) : Text.T("TowerInfiniteQuickDone"), spent > 0 ? "Error" : "Info");
            }
            else
            {
                // Non-quick mode: run 3 normal battles
                for (var i = 0; i < remaining; i++)
                {
                    var bossQuickResponse = await nm.SendRequest<StartRequest, StartResponse>(
                        new StartRequest
                        {
                            TargetTowerType = TowerType.Infinite,
                            TowerBattleQuestId = tower.MaxTowerBattleId
                        });
                }
                await _jobLogger.LogAsync(userId, Text.T("TowerInfiniteNormalDone"));
            }
        }
        catch (NetworkManager.ApiErrorException ex) when (ex.Message.Contains("NotEnoughChallengeCount"))
        {
            await _jobLogger.LogAsync(userId, Text.T("TowerInfiniteNotEnoughAttempts"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Infinite Tower battle failed for user {UserId}", userId);
        }
    }
}
