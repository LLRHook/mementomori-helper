using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Battle;
using MementoMori.Ortega.Share.Data.ApiInterface.Character;
using MementoMori.Ortega.Share.Data.Character;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Extensions;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Common.Enums;
using MementoMori.Ortega.Share.Data.Battle;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Legend League auto-battle handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class LegendLeagueHandler : IGameActionHandler
{
    private readonly ILogger<LegendLeagueHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly IServiceProvider _serviceProvider;

    public string ActionName => Text.T("ActionLegendLeague");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        // Get the config
        using var scope = _serviceProvider.CreateScope();
        var settingService = scope.ServiceProvider.GetRequiredService<PlayerSettingService>();
        var legendLeague = await settingService.GetLegendLeagueSettingsAsync(userId);

        await _jobLogger.LogAsync(userId, Text.T("LegendChecking"));

        var characterDetailInfoDict = new Dictionary<long, List<(string? guid, CharacterDetailInfo? details)>>();
        int count = 10; // limit each job to at most 10 fights, to prevent an endless loop

        while (count-- > 0)
        {
            try
            {
                // 1. Get the arena info
                var leagueInfoResp = await nm.SendRequest<GetLegendLeagueInfoRequest, GetLegendLeagueInfoResponse>(new GetLegendLeagueInfoRequest());

                if (!leagueInfoResp.IsInTimeCanChallenge)
                {
                    _logger.LogInformation("Legend league is not open for user {UserId}.", userId);
                    await _jobLogger.LogAsync(userId, Text.T("LegendNotOpen"));
                    return;
                }

                // Open, but this account has not qualified yet: the server sends no rivals and no ranking
                if (leagueInfoResp.MatchingRivalList == null)
                {
                    await _jobLogger.LogAsync(userId, "Legend League: not qualified yet (no rivals offered).");
                    return;
                }

                // 2. Check the remaining attempts
                if (nm.UserSyncData.UserBattleLegendLeagueDtoInfo != null && 
                    nm.UserSyncData.UserBattleLegendLeagueDtoInfo.LegendLeagueTodayCount >= 2) // OrtegaConst.BattlePvp.MaxLegendLeagueBattleFreeCount = 2
                {
                    _logger.LogInformation("User {UserId} has no free challenge counts left.", userId);
                    await _jobLogger.LogAsync(userId, Text.T("LegendFreeUsedUp"));
                    return;
                }

                // 3. Build the opponent list
                var rivals = new List<(long playerId, long defenseBattlePower, List<(long characterId, string? guid)> characters)>();
                foreach (var rival in leagueInfoResp.MatchingRivalList)
                {
                    rivals.Add((
                        rival.PlayerInfo.PlayerId, 
                        rival.DefenseBattlePower, 
                        rival.UserCharacterDtoInfoList.Select(x => (x.CharacterId, x.Guid)).ToList()
                    ));
                }

                // 4. Pick a target
                var targetPlayerId = await SelectTargetAsync(nm, legendLeague, rivals, characterDetailInfoDict);
                if (targetPlayerId == 0)
                {
                    _logger.LogInformation("No suitable target found for user {UserId} in Legend League.", userId);
                    await _jobLogger.LogAsync(userId, Text.T("LegendNoRival"));
                    break;
                }

                // 5. Start the battle
                var startResp = await nm.SendRequest<LegendLeagueStartRequest, LegendLeagueStartResponse>(
                    new LegendLeagueStartRequest { RivalPlayerId = targetPlayerId });

                bool isWin = startResp.BattleResult.SimulationResult.BattleEndInfo.IsWinAttacker();
                string rivalName = startResp.RivalPlayerInfo?.PlayerName ?? "Unknown";
                
                await _jobLogger.LogAsync(userId, Text.T("LegendBattleResult", rivalName, (isWin ? Text.T("CommonVictory") : Text.T("CommonDefeat")), startResp.GetPoint));
                
                // Short delay
                await Task.Delay(Random.Shared.Next(1000, 3000));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in LegendLeagueHandler for user {UserId}", userId);
                await _jobLogger.LogAsync(userId, Text.T("ArenaBattleError", ex.Message), "Error");
                break;
            }
        }
    }

    private async Task<long> SelectTargetAsync(
        NetworkManager nm, 
        PvpOption option, 
        List<(long playerId, long defenseBattlePower, List<(long characterId, string? guid)> characters)> rivals,
        Dictionary<long, List<(string? guid, CharacterDetailInfo? details)>> cache)
    {
        var filtered = rivals.Where(r => !option.ExcludePlayerIds.Contains(r.playerId)).ToList();

        // Character filter logic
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
                // The PropertyMoreThanSelf logic is complex and involves many detail requests; not implemented for now, only basic filtering
            }
            filtered.RemoveAll(r => toRemove.Contains(r.playerId));
        }

        if (filtered.Count == 0) return 0;

        // Sort according to the strategy
        return option.SelectStrategy switch
        {
            TargetSelectStrategy.LowestBattlePower => filtered.OrderBy(r => r.defenseBattlePower).First().playerId,
            TargetSelectStrategy.HighestBattlePower => filtered.OrderByDescending(r => r.defenseBattlePower).First().playerId,
            _ => filtered.OrderBy(_ => Guid.NewGuid()).First().playerId // Random
        };
    }
}
