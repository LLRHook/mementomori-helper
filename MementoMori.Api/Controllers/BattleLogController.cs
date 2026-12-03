using Microsoft.AspNetCore.Mvc;
using MementoMori.Api.Infrastructure.Database;
using MementoMori.Api.Services;

namespace MementoMori.Api.Controllers;

/// <summary>
/// Battle log API controller
/// </summary>
[ApiController]
[Route("api/battle-logs")]
public class BattleLogController : ControllerBase
{
    private readonly BattleLogService _battleLogService;
    private readonly ILogger<BattleLogController> _logger;

    public BattleLogController(BattleLogService battleLogService, ILogger<BattleLogController> logger)
    {
        _battleLogService = battleLogService;
        _logger = logger;
    }

    /// <summary>
    /// Get the current user's battle log list
    /// </summary>
    /// <param name="battleType">Battle type filter (optional)</param>
    /// <param name="startDate">Start date (optional)</param>
    /// <param name="endDate">End date (optional)</param>
    /// <param name="page">Page number (default 1)</param>
    /// <param name="pageSize">Items per page (default 20)</param>
    [HttpGet]
    public async Task<IActionResult> GetLogs(
        [FromQuery] int? battleType = null,
        [FromQuery] DateTime? startDate = null,
        [FromQuery] DateTime? endDate = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        try
        {
            if (!HttpContext.Items.TryGetValue("UserId", out var userIdObj) || userIdObj is not long userId)
            {
                return Unauthorized(new { error = "User ID not found in request" });
            }

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 100);

            var logs = await _battleLogService.GetUserBattleLogsAsync(
                userId, battleType, startDate, endDate, page, pageSize);

            var total = await _battleLogService.GetUserBattleLogCountAsync(
                userId, battleType, startDate, endDate);

            return Ok(new
            {
                data = logs.Select(l => new
                {
                    l.BattleToken,
                    l.CreatedAt,
                    l.BattleType,
                    l.QuestId,
                    l.IsWin,
                    l.EndTurn,
                    l.BattleDurationMs,
                    l.ApiUri
                }),
                pagination = new
                {
                    page,
                    pageSize,
                    total,
                    totalPages = (int)Math.Ceiling((double)total / pageSize)
                }
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get the battle log list");
            return StatusCode(500, new { error = "Internal server error", details = ex.Message });
        }
    }

    /// <summary>
    /// Get the details of a single battle log
    /// </summary>
    /// <param name="battleToken">Battle token</param>
    [HttpGet("{battleToken}")]
    public async Task<IActionResult> GetDetail(string battleToken)
    {
        try
        {
            if (!HttpContext.Items.TryGetValue("UserId", out var userIdObj) || userIdObj is not long userId)
            {
                return Unauthorized(new { error = "User ID not found in request" });
            }

            var log = await _battleLogService.GetByTokenAsync(battleToken, userId);
            if (log == null)
            {
                return NotFound(new { error = "Battle log not found" });
            }

            return Ok(new
            {
                log.BattleToken,
                log.CreatedAt,
                log.BattleType,
                log.QuestId,
                log.IsWin,
                log.EndTurn,
                log.BattleDurationMs,
                log.ApiUri,
                log.BattleDataJson
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get battle log details: {BattleToken}", battleToken);
            return StatusCode(500, new { error = "Internal server error", details = ex.Message });
        }
    }

    /// <summary>
    /// Delete a battle log
    /// </summary>
    /// <param name="battleToken">Battle token</param>
    [HttpDelete("{battleToken}")]
    public async Task<IActionResult> Delete(string battleToken)
    {
        try
        {
            if (!HttpContext.Items.TryGetValue("UserId", out var userIdObj) || userIdObj is not long userId)
            {
                return Unauthorized(new { error = "User ID not found in request" });
            }

            var success = await _battleLogService.DeleteAsync(battleToken, userId);
            if (!success)
            {
                return NotFound(new { error = "Battle log not found" });
            }

            return Ok(new { message = "Battle log deleted successfully" });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete battle log: {BattleToken}", battleToken);
            return StatusCode(500, new { error = "Internal server error", details = ex.Message });
        }
    }
}
