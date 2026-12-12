using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Battle;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using MementoMori.Ortega.Share.Data.Battle.Result;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Boss replays using available attempts and Boss Challenge Tickets
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class BossQuickBattleHandler : IGameActionHandler
{
    private readonly ILogger<BossQuickBattleHandler> _logger;
    private readonly JobLogger _jobLogger;

    public string ActionName => Text.T("ActionBossQuickBattle");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("BossQuickStarting"));

        try
        {
            var fresh = (await nm.SendRequest<GetUserDataRequest, GetUserDataResponse>(new())).UserSyncData;
            var boss = fresh?.UserBattleBossDtoInfo;
            if (boss == null || boss.BossClearMaxQuestId <= 0) return;
            var questId = boss.BossClearMaxQuestId;
            var quick = IsBossBattleQuickAvailable(nm.UserSyncData);
            long Tickets() => nm.UserSyncData.GetUserItemCount(ItemType.BossChallengeTicket, 1);

            bool IsCurrentDay(UserSyncData data) => !context.TimeManager.IsEarlierServerDay(data.UserBattleBossDtoInfo.BossLastChallengeTime);
            long Wins(UserSyncData data) => IsCurrentDay(data) ? data.UserBattleBossDtoInfo.BossTodayWinCount : 0;
            long AvailableAttempts(UserSyncData data) => OrtegaConst.BattleBoss.MaxBossBattleFreeCount
                + (IsCurrentDay(data) ? data.UserBattleBossDtoInfo.BossTodayUseTicketCount
                    + data.UserBattleBossDtoInfo.BossTodayUseCurrencyCount - data.UserBattleBossDtoInfo.BossTodayWinCount : 0);

            long Diamonds() => nm.UserSyncData.GetUserItemCount(ItemType.CurrencyFree, isAnyCurrency: true);

            async Task<bool> ReplayAsync(int count)
            {
                var wins = Wins(nm.UserSyncData);
                bool CanReplay(UserSyncData data) => Wins(data) == wins
                    && AvailableAttempts(data) >= count;
                var diamonds = Diamonds();
                var reward = quick
                    ? (await nm.SendRequestIfAsync<BossQuickRequest, BossQuickResponse>(new()
                    {
                        QuestId = questId, QuickCount = count, IsAvailableBossChallengeTicket = false
                    }, CanReplay))?.BattleRewardResult
                    : (await nm.SendRequestIfAsync<BossRequest, BossResponse>(new() {QuestId = questId}, CanReplay))?.BattleRewardResult;
                if (Diamonds() < diamonds)
                {
                    await _jobLogger.LogAsync(userId, "Boss replays stopped after the diamond balance decreased.", "Error");
                    return false;
                }

                if (reward == null || Wins(nm.UserSyncData) - wins != count)
                {
                    await _jobLogger.LogAsync(userId, "Boss replay did not confirm all rewards. Stopping replays.", "Warning");
                    return false;
                }

                await _jobLogger.LogAsync(userId, $"Boss replay rewarded at quest {questId} (×{count}).");
                await LogBattleReward(userId, reward);
                return true;
            }

            var remaining = AvailableAttempts(nm.UserSyncData);
            while (remaining > 0)
            {
                var count = quick ? (int)Math.Min(remaining, OrtegaConst.BattleBoss.MaxBossBattleFreeCount) : 1;
                if (!await ReplayAsync(count)) return;
                remaining = AvailableAttempts(nm.UserSyncData);
            }

            var budget = Math.Min(Tickets(), fresh.GetUserItemCount(ItemType.BossChallengeTicket, 1));
            for (var i = 0L; i < budget; i++)
            {
                var before = Tickets();
                if (before < 1) return;
                var diamonds = Diamonds();
                var purchased = await nm.SendRequestIfAsync<BuyBossChallengeRequest, BuyBossChallengeResponse>(new()
                {
                    BuyCount = 1, IsUseCurrency = false
                }, data => data.GetUserItemCount(ItemType.BossChallengeTicket, 1) == before && AvailableAttempts(data) == 0);
                if (Diamonds() < diamonds)
                {
                    await _jobLogger.LogAsync(userId, "Boss ticket purchases stopped after the diamond balance decreased.", "Error");
                    return;
                }

                if (purchased?.UserSyncData?.UserBattleBossDtoInfo == null
                    || Tickets() != before - 1 || AvailableAttempts(nm.UserSyncData) != 1)
                {
                    await _jobLogger.LogAsync(userId, "Boss ticket purchase did not confirm one debit and one replay. Stopping replays.", "Warning");
                    return;
                }

                await _jobLogger.LogAsync(userId, "Boss replay attempt bought with one Boss Challenge Ticket.");
                if (!await ReplayAsync(1)) return;
            }
        }
        catch (NetworkManager.ApiErrorException ex) when (ex.ErrorCode == ErrorCode.BattleBossNotEnoughBossChallengeCount)
        {
            await _jobLogger.LogAsync(userId, Text.T("BossNotEnoughAttempts"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in BossQuickBattleHandler for user {UserId}", userId);
            await _jobLogger.LogAsync(userId, Text.T("BossQuickFailed", ex.Message), "Error");
            throw;
        }
    }

    internal static bool IsBossBattleQuickAvailable(UserSyncData data)
    {
        var vip = Masters.VipTable.GetByLevel(data.UserStatusDtoInfo?.Vip ?? 0);
        if (vip?.IsQuickBossBattleAvailable == true) return true;
        var openContent = Masters.OpenContentTable.GetByOpenCommandType(OpenCommandType.BossBattleQuick);
        return openContent != null && data.UserBattleBossDtoInfo?.BossClearMaxQuestId >= openContent.OpenContentValue;
    }

    private async Task LogBattleReward(long userId, BattleRewardResult rewardResult)
    {
        if (rewardResult.FixedItemList?.Count > 0)
        {
            var items = string.Join(", ", rewardResult.FixedItemList.Select(i => $"{i.ItemType}:{i.ItemId} x{i.ItemCount}"));
            await _jobLogger.LogAsync(userId, Text.T("BossFixedRewards", items));
        }
        if (rewardResult.DropItemList?.Count > 0)
        {
            var items = string.Join(", ", rewardResult.DropItemList.Select(i => $"{i.ItemType}:{i.ItemId} x{i.ItemCount}"));
            await _jobLogger.LogAsync(userId, Text.T("BossDropRewards", items));
        }
    }
}
