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
