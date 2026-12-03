using MementoMori.Ortega.Share.Enums;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Action execution coordinator
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class ActionExecutor
{
    private readonly ILogger<ActionExecutor> _logger;
    private readonly JobLogger _jobLogger;
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Execute a series of actions in order
    /// </summary>
    public async Task ExecuteActionsAsync(AccountContext context, IEnumerable<IGameActionHandler> handlers)
    {
        var userId = context.AccountInfo.UserId;
        var relogged = false;

        foreach (var handler in handlers)
        {
            if (!context.AccountInfo.IsLoggedIn)
            {
                // Nobody logged in elsewhere (just NoSession, e.g. a game server error dropped the session): log in again right away and carry on
                if (!relogged && context.NetworkManager.LastSessionError == ErrorCode.CommonNoSession && await ReloginAsync(context))
                {
                    relogged = true;
                }
                else
                {
                    // Someone logged in elsewhere (the player is playing): do not take over, the next job will log in again
                    await _jobLogger.LogAsync(userId, "Session lost (logged in on another device?), stopping this run. Next run logs back in.", "Warning");
                    break;
                }
            }

            try
            {
                _logger.LogInformation("Starting action {ActionName} for user {UserId}", handler.ActionName, userId);
                // await _jobLogger.LogAsync(userId, $"Starting: {handler.ActionName}");
                
                await handler.ExecuteAsync(context);
                
                // A small delay between actions, to mimic a realistic pace of play
                await Task.Delay(TimeSpan.FromSeconds(2));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Action {ActionName} failed for user {UserId}", handler.ActionName, userId);
                await _jobLogger.LogAsync(userId, Text.T("JobActionFailed", handler.ActionName, ex.Message), "Error");
            }
        }
    }

    private async Task<bool> ReloginAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var resp = await scope.ServiceProvider.GetRequiredService<AccountService>().LoginAsync(userId, context.AccountInfo.ClientKey);
            await _jobLogger.LogAsync(userId, resp.Success ? "Session expired on the game server, logged back in." : $"Re-login failed: {resp.Message}", resp.Success ? "Info" : "Warning");
            return resp.Success;
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Re-login failed for user {UserId}", userId);
            return false;
        }
    }
}
