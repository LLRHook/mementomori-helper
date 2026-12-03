using Quartz;
using MementoMori.Api.Services;
using MementoMori.Api.Infrastructure;

namespace MementoMori.Api.Jobs;

/// <summary>
/// Arena auto-battle job (includes claiming mission rewards)
/// </summary>
public class PvpJob : AccountJobBase
{
    private readonly GameActionService _gameActionService;

    public PvpJob(
        AccountManager accountManager,
        ILogger<PvpJob> logger,
        IServiceProvider serviceProvider,
        GameActionService gameActionService)
        : base(accountManager, logger, serviceProvider)
    {
        _gameActionService = gameActionService;
    }

    protected override async Task ExecuteAsync(IJobExecutionContext context, AccountContext accountContext)
    {
        var userId = accountContext.AccountInfo.UserId;
        Logger.LogInformation("Starting PvpJob for user {UserId}", userId);
        
        // 1. Run the arena battles
        await _gameActionService.AutoArenaPvpAsync(userId);

        // 2. Claim mission rewards (original logic: CompleteMissions / RewardMissonActivity)
        await _gameActionService.ClaimMissionRewardsAsync(userId);
    }
}
