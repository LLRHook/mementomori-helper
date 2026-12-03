using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Battle;
using MementoMori.Ortega.Share.Data.ApiInterface.Quest;
using static MementoMori.Ortega.Share.Masters;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Auto boss challenge handler (automatically advances through the main-quest boss stages)
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoBossChallengeHandler : IGameActionHandler
{
    private readonly ILogger<AutoBossChallengeHandler> _logger;
    private readonly JobLogger _jobLogger;
    private const int Max_Err_Count = 5;

    public string ActionName => Text.T("ActionAutoBossChallenge");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("BossAutoStarting"));

        var totalCount = 0;
        var winCount = 0;
        var errCount = 0;

        try
        {
            // Get the map info
            await nm.SendRequest<MapInfoRequest, MapInfoResponse>(
                new MapInfoRequest { IsUpdateOtherPlayerInfo = true });

            // Try to get the next quest
            try
            {
                await nm.SendRequest<NextQuestRequest, NextQuestResponse>(new NextQuestRequest());
            }
            catch (NetworkManager.ApiErrorException ex) when (ex.ErrorCode == ErrorCode.BattleAutoNextQuestNotFound)
            {
                // Ignore this error and carry on
            }

            // Keep challenging until a loss or the target is reached
            while (true)
            {
                try
                {
                    var targetQuestId = nm.UserSyncData.UserBattleBossDtoInfo.BossClearMaxQuestId + 1;
                    
                    // Get the quest info
                    await nm.SendRequest<GetQuestInfoRequest, GetQuestInfoResponse>(
                        new GetQuestInfoRequest { TargetQuestId = targetQuestId });
                    
                    // Run the boss battle
                    var bossResponse = await nm.SendRequest<BossRequest, BossResponse>(
                        new BossRequest { QuestId = targetQuestId });
                    
                    var win = bossResponse.BattleResult.SimulationResult.BattleEndInfo.IsWinAttacker();
                    totalCount++;
                    if (win) winCount++;

                    // Get the quest info for logging
                    var questInfo = QuestTable.GetById(targetQuestId);
                    var resultText = win ? Text.T("CommonVictory") : Text.T("CommonDefeat");
                    await _jobLogger.LogAsync(userId, 
                        Text.T("BossAutoStageResult", questInfo?.Memo ?? targetQuestId.ToString(), resultText, totalCount, winCount, errCount));

                    if (win)
                    {
                        // Update the map info after a win
                        await nm.SendRequest<MapInfoRequest, MapInfoResponse>(
                            new MapInfoRequest { IsUpdateOtherPlayerInfo = true });
                        
                        // Try to enter the next quest
                        try
                        {
                            await nm.SendRequest<NextQuestRequest, NextQuestResponse>(new NextQuestRequest());
                        }
                        catch (NetworkManager.ApiErrorException ex) when (ex.ErrorCode == ErrorCode.BattleAutoNextQuestNotFound)
                        {
                            await _jobLogger.LogAsync(userId, Text.T("BossReachedMaxStage"));
                            break;
                        }
                    }
                    else
                    {
                        // Stop on a loss
                        await _jobLogger.LogAsync(userId, Text.T("BossAutoLostStopping"));
                        break;
                    }

                    // Short delay to avoid sending requests too fast
                    await Task.Delay(1000);
                }
                catch (Exception ex)
                {
                    errCount++;
                    await _jobLogger.LogAsync(userId, Text.T("BossAutoError", ex.Message), "Error");
                    
                    if (errCount > Max_Err_Count)
                    {
                        await _jobLogger.LogAsync(userId, Text.T("BossAutoTooManyErrors", Max_Err_Count));
                        break;
                    }
                }
            }

            await _jobLogger.LogAsync(userId, Text.T("BossAutoSummary", totalCount, winCount));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AutoBossChallengeHandler for user {UserId}", userId);
            await _jobLogger.LogAsync(userId, Text.T("BossAutoFailed", ex.Message), "Error");
            throw;
        }
    }
}
