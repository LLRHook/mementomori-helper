using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.TowerBattle;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using MementoMori.Ortega.Share.Enums;
using static MementoMori.Ortega.Share.Masters;

namespace MementoMori.Api.Services;

/// <summary>
/// Auto tower climbing worker
/// Automatically advances tower floor challenges until a defeat or the target floor is reached
/// </summary>
public class AutoTowerChallengeWorker
{
    private readonly ILogger<AutoTowerChallengeWorker> _logger;
    private const int MaxErrorCount = 5;
    private const int ElementalTowerDailyLimit = 10;

    public AutoTowerChallengeWorker(ILogger<AutoTowerChallengeWorker> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Run auto tower climbing
    /// </summary>
    /// <param name="context">Account context</param>
    /// <param name="towerType">Tower type</param>
    /// <param name="targetFloor">Target floor (optional; null means unlimited)</param>
    /// <param name="progress">Progress object</param>
    /// <param name="log">Log output</param>
    /// <param name="token">Cancellation token</param>
    public async Task ExecuteAsync(
        AccountContext context,
        TowerType towerType,
        long? targetFloor,
        AutoTowerProgress progress,
        Action<string> log,
        CancellationToken token)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        progress.TowerType = towerType;
        var totalCount = 0;
        var winCount = 0;
        var errCount = 0;

        var towerTypeName = towerType switch
        {
            TowerType.Infinite => Text.T("TowerNameInfinite"),
            TowerType.Blue => Text.T("TowerNameBlue"),
            TowerType.Red => Text.T("TowerNameRed"),
            TowerType.Green => Text.T("TowerNameGreen"),
            TowerType.Yellow => Text.T("TowerNameYellow"),
            _ => Text.T("TowerNameUnknown")
        };

        log(Text.T("TowerAutoStarting", towerTypeName));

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

            // Check whether the tower is open
            if (towerType != TowerType.Infinite && !IsTowerAvailable(towerType, context))
            {
                log(Text.T("TowerNotOpenToday", towerTypeName));
                return;
            }

            while (!token.IsCancellationRequested)
            {
                try
                {
                    // Get the tower progress data
                    var towerBattleDtoInfos = nm.UserSyncData?.UserTowerBattleDtoInfos;
                    if (towerBattleDtoInfos == null || !towerBattleDtoInfos.Any())
                    {
                        log(Text.T("TowerNoData"));
                        break;
                    }

                    var towerBattleDtoInfo = towerBattleDtoInfos.FirstOrDefault(d => d.TowerType == towerType);

                    if (towerBattleDtoInfo == null)
                    {
                        log(Text.T("TowerDataNotFound", towerTypeName));
                        break;
                    }

                    // Check the elemental tower daily limit
                    if (towerType != TowerType.Infinite)
                    {
                        if (towerBattleDtoInfo.TodayClearNewFloorCount >= ElementalTowerDailyLimit)
                        {
                            log(Text.T("TowerDailyLimitReached", towerTypeName, towerBattleDtoInfo.TodayClearNewFloorCount));
                            break;
                        }
                    }

                    var currentFloor = towerBattleDtoInfo.MaxTowerBattleId;
                    var nextFloor = currentFloor + 1;

                    // Check whether the target is reached
                    if (targetFloor.HasValue && nextFloor > targetFloor.Value)
                    {
                        log(Text.T("TowerReachedTargetFloor", targetFloor.Value));
                        break;
                    }

                    // Run the tower battle
                    var response = await nm.SendRequest<StartRequest, StartResponse>(
                        new StartRequest
                        {
                            TargetTowerType = towerType,
                            TowerBattleQuestId = nextFloor
                        });

                    var win = response.BattleResult.SimulationResult.BattleEndInfo.IsWinAttacker();
                    totalCount++;

                    // Update progress
                    progress.CurrentFloor = nextFloor;
                    progress.TotalCount = totalCount;
                    progress.WinCount = winCount;
                    progress.ErrorCount = errCount;
                    progress.TodayClearCount = towerBattleDtoInfo.TodayClearNewFloorCount;

                    if (win)
                    {
                        winCount++;
                        progress.WinCount = winCount;
                        log(Text.T("TowerFloorVictory", nextFloor, totalCount, winCount, errCount));

                        // Only stop once the target floor is reached
                        if (targetFloor.HasValue && nextFloor >= targetFloor.Value)
                        {
                            log(Text.T("TowerReachedTargetFloor", targetFloor.Value));
                            break;
                        }
                    }
                    else
                    {
                        log(Text.T("TowerFloorDefeat", nextFloor, totalCount, winCount, errCount));
                        // A defeat does not stop the run; keep challenging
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

                    // If it is an API error, a new login may be needed
                    if (ex is NetworkManager.ApiErrorException apiEx)
                    {
                        // Check whether the challenge count is insufficient
                        if (apiEx.ErrorCode == ErrorCode.TowerBattleNotEnoughChallengeCount)
                        {
                            log(Text.T("TowerNotEnoughAttempts"));
                            break;
                        }

                        await Task.Delay(3000, token);
                    }
                }
            }

            log(Text.T("TowerAutoSummary", towerTypeName, totalCount, winCount));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in AutoTowerChallengeWorker for user {UserId}", userId);
            log(Text.T("TowerAutoFailed", ex.Message));
            throw;
        }
    }

    /// <summary>
    /// Check whether the elemental tower is open today
    /// </summary>
    private bool IsTowerAvailable(TowerType towerType, AccountContext context)
    {
        // Following the GetAvailableTower logic in the original code
        var now = DateTimeOffset.UtcNow.ToOffset(context.TimeManager.DiffFromUtc) - TimeSpan.FromHours(4);
        var dayOfWeek = now.DayOfWeek;

        return dayOfWeek switch
        {
            DayOfWeek.Sunday => true, // All towers are open
            DayOfWeek.Monday => towerType == TowerType.Blue,
            DayOfWeek.Tuesday => towerType == TowerType.Red,
            DayOfWeek.Wednesday => towerType == TowerType.Green,
            DayOfWeek.Thursday => towerType == TowerType.Yellow,
            DayOfWeek.Friday => towerType == TowerType.Blue || towerType == TowerType.Red,
            DayOfWeek.Saturday => towerType == TowerType.Yellow || towerType == TowerType.Green,
            _ => false
        };
    }
}
