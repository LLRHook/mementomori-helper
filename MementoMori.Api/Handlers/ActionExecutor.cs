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
    public Task ExecuteActionsAsync(AccountContext context, IEnumerable<IGameActionHandler> handlers) =>
        ExecuteActionsAsync(context, handlers, ReloginAsync, () => Task.Delay(TimeSpan.FromSeconds(2)));

    internal async Task ExecuteActionsAsync(AccountContext context, IEnumerable<IGameActionHandler> handlers,
        Func<AccountContext, Task<bool>> relogin, Func<Task> delay)
    {
        var userId = context.AccountInfo.UserId;
        var relogged = false;
        // The daily job runs item use before and after free gacha.
        var itemUseBudget = new ActionRunBudget();

        foreach (var handler in handlers)
        {
            if (!context.AccountInfo.IsLoggedIn)
            {
                // Nobody logged in elsewhere (just NoSession, e.g. a game server error dropped the session): log in again right away and carry on
                if (CanRelogin(relogged, context.NetworkManager.LastSessionError) && await relogin(context))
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

            var budget = handler is AutoUseItemsHandler ? itemUseBudget : new ActionRunBudget();
            await RunAsync(context, handler, budget, delay);

            // The handler lost the session partway and swallowed the error (the league handlers log it and stop):
            // log back in and run it once more, or a single-handler job such as the Legend League one does nothing that day.
            if (RetryAfterSessionLoss(relogged, context.AccountInfo.IsLoggedIn, context.NetworkManager.LastSessionError) && await relogin(context))
            {
                relogged = true;
                await RunAsync(context, handler, budget, delay);
            }
        }
    }

    /// <summary>Only a plain NoSession is repaired, once per run; CommonLoggedInAnotherDevice means the player is on the account</summary>
    public static bool CanRelogin(bool relogged, ErrorCode? lastSessionError) =>
        !relogged && lastSessionError == ErrorCode.CommonNoSession;

    /// <summary>The session was lost while the handler ran (it is logged out now), and logging back in is allowed</summary>
    public static bool RetryAfterSessionLoss(bool relogged, bool isLoggedIn, ErrorCode? lastSessionError) =>
        !isLoggedIn && CanRelogin(relogged, lastSessionError);

    private async Task RunAsync(AccountContext context, IGameActionHandler handler, ActionRunBudget budget, Func<Task> delay)
    {
        var userId = context.AccountInfo.UserId;
        try
        {
            _logger.LogInformation("Starting action {ActionName} for user {UserId}", handler.ActionName, userId);

            if (handler is IBudgetedActionHandler budgeted)
                await budgeted.ExecuteAsync(context, budget);
            else
                await handler.ExecuteAsync(context);

            // A small delay between actions, to mimic a realistic pace of play
            await delay();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Action {ActionName} failed for user {UserId}", handler.ActionName, userId);
            await _jobLogger.LogAsync(userId, Text.T("JobActionFailed", handler.ActionName, ex.Message), "Error");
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
