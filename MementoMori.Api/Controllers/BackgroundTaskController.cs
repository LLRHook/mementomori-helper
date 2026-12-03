using Microsoft.AspNetCore.Mvc;
using MementoMori.Api.Models;
using MementoMori.Api.Services;

namespace MementoMori.Api.Controllers;

/// <summary>
/// Background task controller
/// Manages the user's long-running tasks (auto main-quest farming, auto tower climbing, etc.)
/// </summary>
[ApiController]
[Route("api/[controller]")]
[AutoConstructor]
public partial class BackgroundTaskController : ControllerBase
{
    private readonly BackgroundTaskManager _taskManager;

    /// <summary>
    /// Start the auto main-quest farming task
    /// </summary>
    [HttpPost("{userId}/auto-boss/start")]
    public async Task<ActionResult> StartAutoBoss(long userId, [FromBody] StartAutoBossRequest? request = null)
    {
        var started = await _taskManager.StartAutoBossChallengeAsync(userId, request?.TargetQuestId);

        if (!started)
        {
            return BadRequest(new { Message = Text.T("ApiTaskAlreadyRunning") });
        }

        return Ok(new { Message = Text.T("ApiAutoBossTaskStarted") });
    }

    /// <summary>
    /// Stop the auto main-quest farming task
    /// </summary>
    [HttpPost("{userId}/auto-boss/stop")]
    public ActionResult StopAutoBoss(long userId)
    {
        var stopped = _taskManager.StopTask(userId, BackgroundTaskType.AutoBoss);

        if (!stopped)
        {
            return BadRequest(new { Message = Text.T("ApiNoRunningTask") });
        }

        return Ok(new { Message = Text.T("ApiAutoBossTaskStopped") });
    }

    /// <summary>
    /// Start the auto tower-climbing task
    /// </summary>
    [HttpPost("{userId}/auto-tower/start")]
    public async Task<ActionResult> StartAutoTower(long userId, [FromBody] StartAutoTowerRequest? request = null)
    {
        var towerType = request?.TowerType ?? Ortega.Share.Enums.TowerType.Infinite;
        var started = await _taskManager.StartAutoTowerChallengeAsync(userId, towerType, request?.TargetFloor);

        if (!started)
        {
            return BadRequest(new { Message = Text.T("ApiTaskAlreadyRunning") });
        }

        return Ok(new { Message = Text.T("ApiAutoTowerTaskStarted", towerType) });
    }

    /// <summary>
    /// Stop the auto tower-climbing task
    /// </summary>
    [HttpPost("{userId}/auto-tower/stop")]
    public ActionResult StopAutoTower(long userId)
    {
        var stopped = _taskManager.StopTask(userId, BackgroundTaskType.AutoTower);

        if (!stopped)
        {
            return BadRequest(new { Message = Text.T("ApiNoRunningTask") });
        }

        return Ok(new { Message = Text.T("ApiAutoTowerTaskStopped") });
    }

    /// <summary>
    /// Get the background task status
    /// </summary>
    [HttpGet("{userId}/status")]
    public ActionResult<BackgroundTaskStatus> GetStatus(long userId)
    {
        var status = _taskManager.GetStatus(userId);
        return Ok(status);
    }
}
