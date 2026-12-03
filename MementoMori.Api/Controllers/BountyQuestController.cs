using Microsoft.AspNetCore.Mvc;
using MementoMori.Api.Models;
using MementoMori.Api.Models.DTOs;
using MementoMori.Api.Services;
using MementoMori.Api.Utils;
using MementoMori.Ortega.Share.Data.ApiInterface.BountyQuest;
using MementoMori.Ortega.Share.Data.BountyQuest;

namespace MementoMori.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[AutoConstructor]
public partial class BountyQuestController : ControllerBase
{
    private readonly ILogger<BountyQuestController> _logger;
    private readonly AccountManager _accountManager;
    private readonly PlayerSettingService _settingService;

    /// <summary>
    /// Dispatch bounty quests (single, or in bulk by type)
    /// </summary>
    [HttpPost("dispatch")]
    public async Task<IActionResult> Dispatch([FromBody] CalculateBountyQuestFormationRequest request)
    {
        try
        {
            // 1. Get the user context
            if (!HttpContext.Items.TryGetValue("UserId", out var userIdObj) || userIdObj is not long userId)
            {
                return Unauthorized(new { error = "User ID not found in request" });
            }

            var context = await _accountManager.GetOrCreateAsync(userId);
            var nm = context.NetworkManager;

            // 2. Get the current bounty list and player data
            var getListResponse = await nm.SendRequest<GetListRequest, GetListResponse>(new GetListRequest());
            var userSyncData = nm.UserSyncData;
            var bountyQuestAuto = await _settingService.GetBountyQuestAutoSettingsAsync(userId);

            // 3. Filter the quests that need dispatching
            var questsToCalculate = getListResponse.BountyQuestInfos.AsEnumerable();
            if (request.BountyQuestId.HasValue)
            {
                questsToCalculate = questsToCalculate.Where(q => q.BountyQuestId == request.BountyQuestId.Value);
            }
            else if (request.BountyQuestType.HasValue)
            {
                questsToCalculate = questsToCalculate.Where(q => q.BountyQuestType == request.BountyQuestType.Value);
            }
            else
            {
                return BadRequest(new { error = "Either BountyQuestId or BountyQuestType must be provided" });
            }

            // Exclude quests that are already in progress
            var ongoingQuestIds = getListResponse.UserBountyQuestDtoInfos
                .Where(d => d.BountyQuestEndTime > 0)
                .Select(d => d.BountyQuestId)
                .ToHashSet();
            
            var targetQuests = questsToCalculate.Where(q => !ongoingQuestIds.Contains(q.BountyQuestId)).ToList();
            
            if (targetQuests.Count == 0)
            {
                return Ok(new { successCount = 0, message = Text.T("BountyNoPendingQuests") });
            }

            // 4. Call the calculation logic
            // Temporarily replace the quest list in getListResponse so CalcAutoFormation can be reused
            var originalInfos = getListResponse.BountyQuestInfos;
            getListResponse.BountyQuestInfos = targetQuests;

            try
            {
                var formations = BountyQuestAutoFormationUtil.CalcAutoFormation(getListResponse, userSyncData, bountyQuestAuto, force: true);
                
                int successCount = 0;
                var results = new List<object>();

                foreach (var formation in formations)
                {
                    try
                    {
                        var startResponse = await nm.SendRequest<StartRequest, StartResponse>(new StartRequest
                        {
                            BountyQuestStartInfos = new List<BountyQuestStartInfo> { formation }
                        });
                        
                        successCount++;
                        results.Add(new { questId = formation.BountyQuestId, success = true });
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Failed to dispatch quest {QuestId}", formation.BountyQuestId);
                        results.Add(new { questId = formation.BountyQuestId, success = false, error = ex.Message });
                    }
                }

                return Ok(new 
                { 
                    successCount, 
                    totalAttempted = formations.Count,
                    totalRequested = targetQuests.Count,
                    results 
                });
            }
            finally
            {
                getListResponse.BountyQuestInfos = originalInfos;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in BountyQuest Dispatch");
            return StatusCode(500, new { error = "Internal server error", message = ex.Message });
        }
    }
}
