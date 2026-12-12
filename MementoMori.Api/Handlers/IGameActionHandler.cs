using MementoMori.Api.Services;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Game action handler interface
/// </summary>
public interface IGameActionHandler
{
    /// <summary>
    /// Action display name
    /// </summary>
    string ActionName { get; }

    /// <summary>
    /// Run the action logic
    /// </summary>
    /// <param name="context">Account context, containing the NetworkManager</param>
    Task ExecuteAsync(AccountContext context);
}

internal interface IBudgetedActionHandler : IGameActionHandler
{
    Task ExecuteAsync(AccountContext context, ActionRunBudget budget);
}

/// <summary>Request budget for one action in a job, including its session retry.</summary>
internal sealed class ActionRunBudget
{
    public int Attempts { get; private set; }
    public bool IsStopped { get; private set; }

    public bool TryTake(int limit)
    {
        if (IsStopped || Attempts >= limit) return false;
        Attempts++;
        return true;
    }

    public void Stop() => IsStopped = true;
}
