using Microsoft.AspNetCore.Mvc;
using MementoMori.Api.Services;
using MementoMori.Api.Models;

namespace MementoMori.Api.Controllers;

/// <summary>
/// Scheduled job management controller
/// </summary>
[ApiController]
[Route("api/[controller]")]
[AutoConstructor]
public partial class JobsController : ControllerBase
{
    private readonly JobManagerService _jobManager;
    private readonly PlayerSettingService _settingService;
    private readonly GameActionService _gameActionService;

    /// <summary>
    /// Get the status of all of the account's jobs
    /// </summary>
    [HttpGet("{userId}/status")]
    public async Task<ActionResult<List<JobStatusDto>>> GetJobStatus(long userId)
    {
        var status = await _jobManager.GetJobStatusAsync(userId);
        return Ok(status);
    }

    /// <summary>
    /// Get the account's automation config
    /// </summary>
    [HttpGet("{userId}/config")]
    public async Task<ActionResult<GameConfig.AutoJobModel>> GetJobConfig(long userId)
    {
        var config = await _settingService.GetSettingAsync<GameConfig.AutoJobModel>(userId, SettingKeys.AutoJob);
        return Ok(config ?? new GameConfig.AutoJobModel());
    }

    /// <summary>
    /// Update the account's automation config and refresh the jobs
    /// </summary>
    [HttpPost("{userId}/config")]
    public async Task<ActionResult> UpdateJobConfig(long userId, [FromBody] GameConfig.AutoJobModel config)
    {
        await _settingService.SaveSettingAsync(userId, SettingKeys.AutoJob, config);
        
        // Refresh the Quartz jobs
        await _jobManager.RegisterJobsAsync(userId);
        
        return Ok(new { Message = Text.T("ApiJobConfigSaved") });
    }

    public record PauseRequest(double? Hours);

    [HttpGet("{userId}/pause")]
    public Task<JobManagerService.PauseState> GetPause(long userId) => _jobManager.GetPauseAsync(userId);

    /// <summary>Pause all scheduled jobs; hours empty = pause until manually resumed</summary>
    [HttpPost("{userId}/pause")]
    public async Task<ActionResult> Pause(long userId, [FromBody] PauseRequest request)
    {
        await _jobManager.SetPauseAsync(userId, new JobManagerService.PauseState
        {
            Paused = true, Until = request.Hours is > 0 ? DateTime.Now.AddHours(request.Hours.Value) : null
        });
        return Ok();
    }

    [HttpDelete("{userId}/pause")]
    public async Task<ActionResult> Resume(long userId)
    {
        await _jobManager.SetPauseAsync(userId, new JobManagerService.PauseState());
        return Ok();
    }

    /// <summary>
    /// Run an action immediately (e.g. CharacterStoryReward) and return once it has finished
    /// </summary>
    [HttpPost("{userId}/action/{actionKey}")]
    public async Task<ActionResult> RunAction(long userId, string actionKey) =>
        await _gameActionService.ExecuteSingleActionAsync(userId, actionKey) ? Ok() : NotFound($"unknown action {actionKey}");

    /// <summary>
    /// Trigger a job immediately
    /// </summary>
    [HttpPost("{userId}/trigger")]
    public async Task<ActionResult> TriggerJob(long userId, [FromBody] TriggerJobRequest request)
    {
        // The immediate trigger here can be implemented via Quartz TriggerJob,
        // or by calling the corresponding GameActionService method directly.
        // To keep the Quartz state consistent, TriggerJob is recommended.
        
        // Trigger the Quartz job immediately
        await _jobManager.TriggerJobAsync(userId, request.JobType);
        return Ok(new { Message = Text.T("ApiJobTriggered", request.JobType) });
    }
}
