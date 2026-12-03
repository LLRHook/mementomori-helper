using Quartz;
using MementoMori.Api.Services;
using MementoMori.Api.Infrastructure;

namespace MementoMori.Api.Jobs;

/// <summary>
/// Auto-buy shop items job
/// </summary>
public class AutoBuyShopItemJob : AccountJobBase
{
    private readonly GameActionService _gameActionService;

    public AutoBuyShopItemJob(
        AccountManager accountManager,
        ILogger<AutoBuyShopItemJob> logger,
        IServiceProvider serviceProvider,
        GameActionService gameActionService)
        : base(accountManager, logger, serviceProvider)
    {
        _gameActionService = gameActionService;
    }

    protected override async Task ExecuteAsync(IJobExecutionContext context, AccountContext accountContext)
    {
        var userId = accountContext.AccountInfo.UserId;
        Logger.LogInformation("Starting AutoBuyShopItemJob for user {UserId}", userId);
        
        await _gameActionService.AutoBuyShopItemAsync(userId);
    }
}
