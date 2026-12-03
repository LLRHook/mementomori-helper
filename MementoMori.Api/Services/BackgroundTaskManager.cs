using System.Collections.Concurrent;
using Injectio.Attributes;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Services;

/// <summary>
/// Background task type
/// </summary>
public enum BackgroundTaskType
{
    AutoBoss,
    AutoTower
}

/// <summary>
/// Background task session
/// </summary>
public class BackgroundTaskSession : IDisposable
{
    public long UserId { get; }
    public BackgroundTaskType TaskType { get; }
    public CancellationTokenSource CancellationTokenSource { get; }
    public Task? RunningTask { get; set; }
    public bool IsRunning => RunningTask != null && !RunningTask.IsCompleted;

    /// <summary>
    /// Progress info
    /// </summary>
    public object? Progress { get; set; }

    public BackgroundTaskSession(long userId, BackgroundTaskType taskType)
    {
        UserId = userId;
        TaskType = taskType;
        CancellationTokenSource = new CancellationTokenSource();
    }

    public void Dispose()
    {
        CancellationTokenSource.Cancel();
        CancellationTokenSource.Dispose();
    }
}

/// <summary>
/// Background task manager
/// Manages the user's long-running tasks (auto main-stage farming, auto tower climbing, etc.)
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class BackgroundTaskManager
{
    private readonly IServiceProvider _serviceProvider;
    private readonly AccountManager _accountManager;
    private readonly ILogger<BackgroundTaskManager> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly JobLogger _jobLogger;

    // User ID + task type -> session
    private readonly ConcurrentDictionary<(long, BackgroundTaskType), BackgroundTaskSession> _sessions = new();

    /// <summary>
    /// Start the auto main-stage farming task
    /// </summary>
    public async Task<bool> StartAutoBossChallengeAsync(long userId, long? targetQuestId = null)
    {
        var key = (userId, BackgroundTaskType.AutoBoss);

        // Check whether a task is already running
        if (_sessions.TryGetValue(key, out var existingSession) && existingSession.IsRunning)
        {
            _logger.LogWarning("Auto boss challenge already running for user {UserId}", userId);
            return false;
        }

        // Clean up the old session
        if (existingSession != null)
        {
            existingSession.Dispose();
            _sessions.TryRemove(key, out _);
        }

        // Create a new session
        var session = new BackgroundTaskSession(userId, BackgroundTaskType.AutoBoss);
        session.Progress = new AutoBossProgress();
        _sessions[key] = session;

        // Get the account context
        var context = await _accountManager.GetOrCreateAsync(userId);

        // Create and start the task
        var worker = new AutoBossChallengeWorker(
            _loggerFactory.CreateLogger<AutoBossChallengeWorker>());

        session.RunningTask = Task.Run(async () =>
        {
            try
            {
                await worker.ExecuteAsync(
                    context,
                    targetQuestId,
                    (AutoBossProgress)session.Progress!,
                    msg => UpdateProgress(session, msg),
                    session.CancellationTokenSource.Token);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Auto boss challenge failed for user {UserId}", userId);
                _ = _jobLogger.LogAsync(userId, Text.T("JobTaskFailed", ex.Message));
            }
            finally
            {
                if (session.Progress is AutoBossProgress progress)
                {
                    progress.IsCompleted = true;
                }
            }
        }, session.CancellationTokenSource.Token);

        _logger.LogInformation("Started auto boss challenge for user {UserId}", userId);
        return true;
    }

    /// <summary>
    /// Start the auto tower climbing task
    /// </summary>
    public async Task<bool> StartAutoTowerChallengeAsync(long userId, TowerType towerType, long? targetFloor = null)
    {
        var key = (userId, BackgroundTaskType.AutoTower);

        // Check whether a task is already running
        if (_sessions.TryGetValue(key, out var existingSession) && existingSession.IsRunning)
        {
            _logger.LogWarning("Auto tower challenge already running for user {UserId}", userId);
            return false;
        }

        // Clean up the old session
        if (existingSession != null)
        {
            existingSession.Dispose();
            _sessions.TryRemove(key, out _);
        }

        // Create a new session
        var session = new BackgroundTaskSession(userId, BackgroundTaskType.AutoTower);
        session.Progress = new AutoTowerProgress { TowerType = towerType };
        _sessions[key] = session;

        // Get the account context
        var context = await _accountManager.GetOrCreateAsync(userId);

        // Create and start the task
        var worker = new AutoTowerChallengeWorker(
            _loggerFactory.CreateLogger<AutoTowerChallengeWorker>());

        session.RunningTask = Task.Run(async () =>
        {
            try
            {
                await worker.ExecuteAsync(
                    context,
                    towerType,
                    targetFloor,
                    (AutoTowerProgress)session.Progress!,
                    msg => UpdateProgress(session, msg),
                    session.CancellationTokenSource.Token);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Auto tower challenge failed for user {UserId}", userId);
                _ = _jobLogger.LogAsync(userId, Text.T("JobTaskFailed", ex.Message));
            }
            finally
            {
                if (session.Progress is AutoTowerProgress progress)
                {
                    progress.IsCompleted = true;
                }
            }
        }, session.CancellationTokenSource.Token);

        _logger.LogInformation("Started auto tower challenge for user {UserId}, tower type: {TowerType}", userId, towerType);
        return true;
    }

    /// <summary>
    /// Stop the task
    /// </summary>
    public bool StopTask(long userId, BackgroundTaskType taskType)
    {
        var key = (userId, taskType);

        if (!_sessions.TryGetValue(key, out var session))
        {
            return false;
        }

        if (!session.IsRunning)
        {
            return false;
        }

        session.CancellationTokenSource.Cancel();
        _ = _jobLogger.LogAsync(userId, Text.T("JobTaskStopped"));

        _logger.LogInformation("Stopped {TaskType} for user {UserId}", taskType, userId);
        return true;
    }

    /// <summary>
    /// Get the task status
    /// </summary>
    public BackgroundTaskStatus GetStatus(long userId)
    {
        var status = new BackgroundTaskStatus();

        // Auto main-stage farming status
        if (_sessions.TryGetValue((userId, BackgroundTaskType.AutoBoss), out var bossSession))
        {
            status.IsAutoBossRunning = bossSession.IsRunning;
            if (bossSession.Progress is AutoBossProgress bossProgress)
            {
                status.AutoBossProgress = bossProgress;
            }
        }

        // Auto tower climbing status
        if (_sessions.TryGetValue((userId, BackgroundTaskType.AutoTower), out var towerSession))
        {
            status.IsAutoTowerRunning = towerSession.IsRunning;
            if (towerSession.Progress is AutoTowerProgress towerProgress)
            {
                status.AutoTowerProgress = towerProgress;
            }
        }

        return status;
    }

    /// <summary>
    /// Clean up completed task sessions
    /// </summary>
    public void CleanupCompletedSessions()
    {
        foreach (var kvp in _sessions)
        {
            if (!kvp.Value.IsRunning)
            {
                kvp.Value.Dispose();
                _sessions.TryRemove(kvp.Key, out _);
            }
        }
    }

    private void UpdateProgress(BackgroundTaskSession session, string message)
    {
        // Push to JobLogger (SignalR)
        _ = _jobLogger.LogAsync(session.UserId, message);

        // Update the progress object
        if (session.Progress is AutoBossProgress bossProgress)
        {
            bossProgress.LastMessage = message;
        }
        else if (session.Progress is AutoTowerProgress towerProgress)
        {
            towerProgress.LastMessage = message;
        }
    }
}
