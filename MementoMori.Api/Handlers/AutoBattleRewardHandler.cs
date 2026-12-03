using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Battle;
using MementoMori.Ortega.Share.Data.ApiInterface.Quest;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Auto-battle reward claim handler (idle income)
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoBattleRewardHandler : IGameActionHandler
{
    private readonly ILogger<AutoBattleRewardHandler> _logger;
    private readonly JobLogger _jobLogger;

    public string ActionName => Text.T("ActionAutoBattleReward");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("JobClaimingAutoBattleRewards"));

        try
        {
            // 1. Get the map info
            await nm.SendRequest<MapInfoRequest, MapInfoResponse>(
                new MapInfoRequest { IsUpdateOtherPlayerInfo = true });

            // 2. Send the auto-battle request
            var autoResponse = await nm.SendRequest<AutoRequest, AutoResponse>(
                new AutoRequest());

            // 3. Claim the rewards
            var bonus = await nm.SendRequest<RewardAutoBattleRequest, RewardAutoBattleResponse>(
                new RewardAutoBattleRequest());

            var result = bonus.AutoBattleRewardResult;
            
            await _jobLogger.LogAsync(userId, 
                Text.T("JobAutoBattleRewardSummary", result.BattleCountWin, result.BattleCountAll - result.BattleCountWin, TimeSpan.FromMilliseconds(result.BattleTotalTime)));

            // Record the income
            if (result.GoldByPopulation > 0)
            {
                await _jobLogger.LogAsync(userId, Text.T("JobGoldIncome", result.GoldByPopulation));
            }
            if (result.PotentialJewelByPopulation > 0)
            {
                await _jobLogger.LogAsync(userId, Text.T("JobPotentialJewelIncome", result.PotentialJewelByPopulation));
            }
            if (result.BattleRewardResult?.FixedItemList?.Count > 0)
            {
                var items = string.Join(", ", result.BattleRewardResult.FixedItemList.Select(i => $"{i.ItemType}:{i.ItemId} x{i.ItemCount}"));
                await _jobLogger.LogAsync(userId, Text.T("JobFixedDrops", items));
            }
            if (result.BattleRewardResult?.DropItemList?.Count > 0)
            {
                var items = string.Join(", ", result.BattleRewardResult.DropItemList.Select(i => $"{i.ItemType}:{i.ItemId} x{i.ItemCount}"));
                await _jobLogger.LogAsync(userId, Text.T("JobRandomDrops", items));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AutoBattleRewardHandler for user {UserId}", userId);
            await _jobLogger.LogAsync(userId, Text.T("JobAutoBattleRewardFailed", ex.Message), "Error");
            throw;
        }
    }
}
