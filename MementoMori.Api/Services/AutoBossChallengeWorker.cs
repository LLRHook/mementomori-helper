using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Battle;
using MementoMori.Ortega.Share.Data.ApiInterface.Quest;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using static MementoMori.Ortega.Share.Masters;

namespace MementoMori.Api.Services;

/// <summary>
/// Auto main-stage farming worker
/// Automatically advances main-story Boss battles until a defeat or the target stage is reached
/// </summary>
public class AutoBossChallengeWorker
{
    private readonly ILogger<AutoBossChallengeWorker> _logger;
    private const int MaxErrorCount = 5;

    public AutoBossChallengeWorker(ILogger<AutoBossChallengeWorker> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Run auto main-stage farming
    /// </summary>
    /// <param name="context">Account context</param>
    /// <param name="targetQuestId">Target stage ID (optional; null means unlimited)</param>
    /// <param name="progress">Progress object</param>
    /// <param name="log">Log output</param>
    /// <param name="token">Cancellation token</param>
    public async Task ExecuteAsync(
        AccountContext context,
        long? targetQuestId,
        AutoBossProgress progress,
        Action<string> log,
        CancellationToken token)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        var totalCount = 0;
        var winCount = 0;
        var errCount = 0;

        log(Text.T("BossMainQuestStarting"));

        try
        {
            // Sync user data first
            log(Text.T("JobSyncingUserData"));
            try
            {
                await nm.SendRequest<GetUserDataRequest, GetUserDataResponse>(new GetUserDataRequest());
                log(Text.T("JobUserDataSynced"));
            }
            catch (Exception ex)
            {
                log(Text.T("JobUserDataSyncFailed", ex.Message));
                return;
            }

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
                // Ignore this error and continue
            }

            // Keep challenging until a defeat or the target is reached
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var questId = nm.UserSyncData.UserBattleBossDtoInfo.BossClearMaxQuestId + 1;

                    // Check whether the target is reached
                    if (targetQuestId.HasValue && questId > targetQuestId.Value)
                    {
                        log(Text.T("BossReachedTargetQuest", targetQuestId.Value));
                        break;
                    }

                    // Get the quest info
                    await nm.SendRequest<GetQuestInfoRequest, GetQuestInfoResponse>(
                        new GetQuestInfoRequest { TargetQuestId = questId });

                    // Run the BOSS battle
                    var bossResponse = await nm.SendRequest<BossRequest, BossResponse>(
                        new BossRequest { QuestId = questId });

                    var win = bossResponse.BattleResult.SimulationResult.BattleEndInfo.IsWinAttacker();
                    totalCount++;

                    if (win)
                    {
                        winCount++;

                        // Update progress
                        progress.CurrentQuestId = questId;
                        progress.TotalCount = totalCount;
                        progress.WinCount = winCount;
                        progress.ErrorCount = errCount;

                        // Get the quest info for logging
                        var questInfo = QuestTable.GetById(questId);
                        log(Text.T("BossQuestVictory", questInfo?.Memo ?? questId.ToString(), totalCount, winCount, errCount));

                        // Update the map info after a win
                        await nm.SendRequest<MapInfoRequest, MapInfoResponse>(
                            new MapInfoRequest { IsUpdateOtherPlayerInfo = true });

                        // Check whether the target stage is reached
                        if (targetQuestId.HasValue && questId >= targetQuestId.Value)
                        {
                            log(Text.T("BossReachedTargetQuest", targetQuestId.Value));
                            break;
                        }

                        // Try to move on to the next quest
                        try
                        {
                            await nm.SendRequest<NextQuestRequest, NextQuestResponse>(new NextQuestRequest());
                        }
                        catch (NetworkManager.ApiErrorException ex) when (ex.ErrorCode == ErrorCode.BattleAutoNextQuestNotFound)
                        {
                            log(Text.T("BossReachedMaxStage"));
                            break;
                        }
                    }
                    else
                    {
                        // Update progress (also on a defeat)
                        progress.CurrentQuestId = questId;
                        progress.TotalCount = totalCount;
                        progress.WinCount = winCount;
                        progress.ErrorCount = errCount;

                        // A defeat does not stop the run; keep challenging the same stage
                        var questInfo = QuestTable.GetById(questId);
                        log(Text.T("BossQuestDefeat", questInfo?.Memo ?? questId.ToString(), totalCount, winCount, errCount));
                    }
                }
                catch (OperationCanceledException)
                {
                    log(Text.T("JobTaskCancelled"));
                    break;
                }
                catch (Exception ex)
                {
                    errCount++;
                    progress.TotalCount = totalCount;
                    progress.WinCount = winCount;
                    progress.ErrorCount = errCount;
                    log(Text.T("JobChallengeError", ex.Message));

                    if (errCount > MaxErrorCount)
                    {
                        log(Text.T("JobTooManyErrorsStopping", MaxErrorCount));
                        break;
                    }

                    // If it is an API error, try to log in again
                    if (ex is NetworkManager.ApiErrorException)
                    {
                        // Re-login logic could be added here
                        await Task.Delay(3000, token);
                    }
                }
            }

            log(Text.T("BossMainQuestSummary", totalCount, winCount));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AutoBossChallengeWorker for user {UserId}", userId);
            log(Text.T("BossMainQuestFailed", ex.Message));
            throw;
        }
    }
}
