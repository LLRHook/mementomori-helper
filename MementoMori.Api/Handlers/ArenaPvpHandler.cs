using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Common.Enums;
using MementoMori.Ortega.Share.Data.ApiInterface.Battle;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Extensions;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.Battle;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Arena auto-battle handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class ArenaPvpHandler : IGameActionHandler
{
    private readonly ILogger<ArenaPvpHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly IServiceProvider _serviceProvider;

    public string ActionName => Text.T("ActionArenaPvp");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        // Get the config
        using var scope = _serviceProvider.CreateScope();
        var settingService = scope.ServiceProvider.GetRequiredService<PlayerSettingService>();
        var battleLeague = await settingService.GetBattleLeagueSettingsAsync(userId);

        await _jobLogger.LogAsync(userId, Text.T("ArenaChecking"));

        int count = 10; // limit the maximum number of battles per job
        while (count-- > 0)
        {
            try
            {
                // 1. Get the arena info
                var pvpInfoResp = await nm.SendRequest<GetPvpInfoRequest, GetPvpInfoResponse>(new GetPvpInfoRequest());

                // 2. Check the remaining attempts
                if (nm.UserSyncData.UserBattlePvpDtoInfo.PvpTodayCount >= OrtegaConst.BattlePvp.MaxPvpBattleFreeCount)
                {
                    _logger.LogInformation("User {UserId} has no free arena challenge counts left.", userId);
                    await _jobLogger.LogAsync(userId, Text.T("ArenaFreeUsedUp"));
                    return;
                }

                // 3. Build the opponent list
                var rivals = new List<(long playerId, long defenseBattlePower, List<(long characterId, string? guid)> characters, long rank)>();
                foreach (var rival in pvpInfoResp.MatchingRivalList)
                {
                    rivals.Add((
                        rival.PlayerInfo.PlayerId, 
                        rival.DefenseBattlePower, 
                        rival.UserCharacterInfoList.Select(x => (x.CharacterId, x.Guid)).ToList(),
                        rival.CurrentRank
                    ));
                }

                // 4. Pick a target (reusing the simple selection logic of LegendLeague)
                var target = SelectTarget(battleLeague, rivals);
                if (target.playerId == 0)
                {
                    _logger.LogInformation("No suitable arena target found for user {UserId}.", userId);
                    await _jobLogger.LogAsync(userId, Text.T("ArenaNoRival"));
                    break;
                }

                // 5. Start the battle
                var startResp = await nm.SendRequest<PvpStartRequest, PvpStartResponse>(new PvpStartRequest
                {
                    RivalPlayerId = target.playerId,
                    RivalPlayerRank = target.rank
                });

                bool isWin = startResp.BattleResult.SimulationResult.BattleEndInfo.IsWinAttacker();
                string rivalName = startResp.RivalPlayerInfo?.PlayerName ?? "Unknown";
                
                await _jobLogger.LogAsync(userId, Text.T("ArenaBattleResult", rivalName, target.rank, (isWin ? Text.T("CommonVictory") : Text.T("CommonDefeat"))));
                
                // Delay
                await Task.Delay(Random.Shared.Next(1000, 3000));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in ArenaPvpHandler for user {UserId}", userId);
                await _jobLogger.LogAsync(userId, Text.T("ArenaBattleError", ex.Message), "Error");
                break;
            }
        }
    }

    private (long playerId, long rank) SelectTarget(
        PvpOption option, 
        List<(long playerId, long defenseBattlePower, List<(long characterId, string? guid)> characters, long rank)> rivals)
    {
        var filtered = rivals.Where(r => !option.ExcludePlayerIds.Contains(r.playerId)).ToList();

        // Character filter
        if (option.CharacterFilters.Count > 0)
        {
            var toRemove = new HashSet<long>();
            foreach (var filter in option.CharacterFilters)
            {
                if (filter.FilterStrategy == CharacterFilterStrategy.Character)
                {
                    foreach (var rival in filtered)
                    {
                        if (rival.characters.Any(c => c.characterId == filter.CharacterId))
                        {
                            toRemove.Add(rival.playerId);
                        }
                    }
                }
            }
            filtered.RemoveAll(r => toRemove.Contains(r.playerId));
        }

        if (filtered.Count == 0) return (0, 0);

        // Sorting strategy
        var selected = option.SelectStrategy switch
        {
            TargetSelectStrategy.LowestBattlePower => filtered.OrderBy(r => r.defenseBattlePower).First(),
            TargetSelectStrategy.HighestBattlePower => filtered.OrderByDescending(r => r.defenseBattlePower).First(),
            _ => filtered.OrderBy(_ => Guid.NewGuid()).First() // Random
        };

        return (selected.playerId, selected.rank);
    }
}
