using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.ApiInterface.TowerBattle;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Tower of Infinity replays using available attempts and Tickets of Infinity
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class InfiniteTowerHandler : IGameActionHandler
{
    private readonly ILogger<InfiniteTowerHandler> _logger;
    private readonly JobLogger _jobLogger;

    public string ActionName => Text.T("ActionInfiniteTower");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("TowerInfiniteQuickStarting"));

        try
        {
            UserTowerBattleDtoInfo? Tower() =>
                nm.UserSyncData.UserTowerBattleDtoInfos?.FirstOrDefault(d => d.TowerType == TowerType.Infinite);
            var tower = Tower();
            if (tower == null || tower.MaxTowerBattleId <= 0)
            {
                await _jobLogger.LogAsync(userId, Text.T("TowerInfiniteNoData"));
                return;
            }

            var floor = tower.MaxTowerBattleId;
            var quick = BossQuickBattleHandler.IsBossBattleQuickAvailable(nm.UserSyncData);
            long Tickets() => nm.UserSyncData.GetUserItemCount(ItemType.TowerBattleTicket, 1);
            int AvailableAttempts() => Tower() is { } state
                ? OrtegaConst.TowerBattle.FreeCountPerDay + state.BoughtCount - state.TodayBattleCount : 0;

            long Diamonds() => nm.UserSyncData.GetUserItemCount(ItemType.CurrencyFree, isAnyCurrency: true);

            async Task<bool> ReplayAsync(int count)
            {
                var battles = Tower()!.TodayBattleCount;
                bool CanReplay(UserSyncData _) => Tower()?.TodayBattleCount == battles && AvailableAttempts() >= count;
                var diamonds = Diamonds();
                var reward = quick
                    ? (await nm.SendRequestIfAsync<TowerBattleQuickRequest, TowerBattleQuickResponse>(new()
                    {
                        TargetTowerType = TowerType.Infinite, TowerBattleQuestId = floor, QuickCount = count
                    }, CanReplay))?.BattleRewardResult
                    : (await nm.SendRequestIfAsync<StartRequest, StartResponse>(new()
                    {
                        TargetTowerType = TowerType.Infinite, TowerBattleQuestId = floor
                    }, CanReplay))?.BattleRewardResult;
                if (Diamonds() < diamonds)
                {
                    await _jobLogger.LogAsync(userId, "Tower of Infinity replays stopped after the diamond balance decreased.", "Error");
                    return false;
                }

                if (reward == null || Tower()?.TodayBattleCount - battles != count)
                {
                    await _jobLogger.LogAsync(userId, "Tower of Infinity replay did not confirm all rewards. Stopping replays.", "Warning");
                    return false;
                }

                await _jobLogger.LogAsync(userId, $"Tower of Infinity replay rewarded at floor {floor} (×{count}).");
                return true;
            }

            var remaining = AvailableAttempts();
            while (remaining > 0)
            {
                var count = quick ? Math.Min(remaining, OrtegaConst.TowerBattle.FreeCountPerDay) : 1;
                if (!await ReplayAsync(count)) return;
                remaining = AvailableAttempts();
            }

            var budget = Tickets();
            for (var i = 0L; i < budget; i++)
            {
                var before = Tickets();
                if (before < 1) return;
                var diamonds = Diamonds();
                var purchased = await nm.SendRequestIfAsync<BuyRequest, BuyResponse>(new()
                {
                    BuyCount = 1, IsCurrency = false, TargetTowerType = TowerType.Infinite
                }, _ => Tickets() == before && AvailableAttempts() == 0);
                if (Diamonds() < diamonds)
                {
                    await _jobLogger.LogAsync(userId, "Tower of Infinity ticket purchases stopped after the diamond balance decreased.", "Error");
                    return;
                }

                if (purchased?.UserSyncData?.UserTowerBattleDtoInfos?.Any(d => d.TowerType == TowerType.Infinite) != true
                    || Tickets() != before - 1 || AvailableAttempts() != 1)
                {
                    await _jobLogger.LogAsync(userId, "Tower ticket purchase did not confirm one debit and one replay. Stopping replays.", "Warning");
                    return;
                }

                await _jobLogger.LogAsync(userId, "Tower replay attempt bought with one Ticket of Infinity.");
                if (!await ReplayAsync(1)) return;
            }
        }
        catch (NetworkManager.ApiErrorException ex) when (ex.ErrorCode == ErrorCode.TowerBattleNotEnoughChallengeCount)
        {
            await _jobLogger.LogAsync(userId, Text.T("TowerInfiniteNotEnoughAttempts"));
        }
        catch (Exception ex) when (ex is not NetworkManager.ApiErrorException {MayHaveLostSession: true})
        {
            _logger.LogWarning(ex, "Infinite Tower battle failed for user {UserId}", userId);
            await _jobLogger.LogAsync(userId, $"Tower of Infinity replay stopped: {ex.Message}", "Warning");
        }
    }
}
