using Microsoft.AspNetCore.Mvc;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using System.Text.Json;

namespace MementoMori.Api.Controllers
{
    /// <summary>
    /// Generic Ortega API proxy controller
    /// Dynamically handles all Ortega API requests
    /// </summary>
    [ApiController]
    [Route("api/ortega")]
    [AutoConstructor]
    public partial class OrtegaProxyController : ControllerBase
    {
        private readonly OrtegaApiDiscoveryService _discoveryService;
        private readonly OrtegaInvoker _invoker;
        private readonly BattleLogService _battleLogService;
        private readonly ILogger<OrtegaProxyController> _logger;
        private readonly AccountManager _accountManager;

        /// <summary>
        /// Generic Ortega API proxy endpoint
        /// </summary>
        /// <param name="category">API category (e.g. user, mission, shop)</param>
        /// <param name="ortegaAction">API action (e.g. getUserData, getMissionInfo)</param>
        /// <returns>API response</returns>
        [HttpPost("{category}/{ortegaAction}")]
        public async Task<IActionResult> ProxyRequest(
            [FromRoute] string category,
            [FromRoute] string ortegaAction)
        {
            try
            {
                // Build the Ortega API URI
                var apiUri = $"{category}/{ortegaAction}";

                _logger.LogInformation("ProxyRequest received: Category={Category}, Action={Action}, URI={ApiUri}", category, ortegaAction, apiUri);

                // Get the UserId from the header (set by UserIdAuthenticationMiddleware)
                if (!HttpContext.Items.TryGetValue("UserId", out var userIdObj) || userIdObj is not long userId)
                {
                    return Unauthorized(new { error = "User ID not found in request" });
                }

                // Intercept the user/getUserData request and return UserSyncData directly
                if (apiUri.Equals("user/getUserData", StringComparison.OrdinalIgnoreCase))
                {
                    var accountContext = await _accountManager.GetOrCreateAsync(userId);
                    var userSyncData = accountContext.NetworkManager.UserSyncData;
                    var interceptedResponse = new GetUserDataResponse
                    {
                        UserSyncData = userSyncData
                    };
                    _logger.LogInformation("Intercepted user/getUserData request, returning cached UserSyncData");
                    return Ok(interceptedResponse);
                }

                // Look up the API info
                var apiInfo = _discoveryService.GetApiInfo(apiUri);
                if (apiInfo == null)
                {
                    _logger.LogWarning("API lookup failed for URI: {ApiUri}. Available APIs count: {Count}", apiUri, _discoveryService.GetAllApis().Count);
                    return NotFound(new { error = $"API '{apiUri}' not found" });
                }

                // Read the request body
                string requestJson;
                using (var reader = new StreamReader(Request.Body))
                {
                    requestJson = await reader.ReadToEndAsync();
                    if (string.IsNullOrWhiteSpace(requestJson))
                    {
                        requestJson = "{}"; // empty request body
                    }
                }

                _logger.LogInformation("Proxying request to {ApiUri} for user {UserId}", apiUri, userId);

                // Call the Ortega API
                var response = await _invoker.InvokeAsync(userId, requestJson, apiInfo.RequestType, apiInfo.ResponseType);

                // Try to save the battle log (failure does not affect the main flow)
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await _battleLogService.TrySaveBattleLogAsync(userId, apiUri, response);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error while saving the battle log");
                    }
                });

                // Return the response
                return Ok(response);
            }
            catch (InvalidOperationException ex)
            {
                _logger.LogError(ex, "Invalid operation: {Message}", ex.Message);
                return BadRequest(new { error = ex.Message });
            }
            catch (NetworkManager.ApiErrorException ex)
            {
                _logger.LogError(ex, "Ortega API error: {ErrorCode}", ex.ErrorCode);
                return BadRequest(new
                {
                    error = TextResourceTable.GetErrorCodeMessage(ex.ErrorCode),
                    errorCode = ex.ErrorCode,
                    category,
                    ortegaAction
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error while proxying request to {Category}/{Action}", category, ortegaAction);
                return StatusCode(500, new { error = "Internal server error", details = ex.Message });
            }
        }

        /// <summary>
        /// Get the list of all available Ortega APIs
        /// </summary>
        /// <returns>API list</returns>
        [HttpGet("list")]
        public IActionResult ListApis()
        {
            var apis = _discoveryService.GetAllApis()
                .Select(kv => new
                {
                    uri = kv.Key,
                    requestType = kv.Value.RequestType.Name,
                    responseType = kv.Value.ResponseType.Name,
                    isRequiredLogin = kv.Value.IsRequiredLogin,
                    isIgnoreMaintenance = kv.Value.IsIgnoreMaintenance
                })
                .OrderBy(a => a.uri)
                .ToList();

            return Ok(new
            {
                total = apis.Count,
                apis
            });
        }


        /// <summary>
        /// Debug the API discovery logic
        /// </summary>
        [HttpGet("debug")]
        public IActionResult ListDebugInfo()
        {
            var logs = _discoveryService.DebugDiscovery();
            return Ok(logs);
        }
    }
}
