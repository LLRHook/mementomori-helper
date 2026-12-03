using MementoMori.Api.Services;
using Quartz;

namespace MementoMori.Api.Jobs;

/// <summary>
/// Hourly rewards/stamina Job
/// </summary>
public class HourlyJob : AccountJobBase
{
    private readonly GameActionService _gameActionService;

    public HourlyJob(
        AccountManager accountManager,
        ILogger<HourlyJob> logger,
        IServiceProvider serviceProvider,
        GameActionService gameActionService)
        : base(accountManager, logger, serviceProvider)
    {
        _gameActionService = gameActionService;
    }

    protected override async Task ExecuteAsync(IJobExecutionContext context, AccountContext accountContext)
    {
        // The hourly job runs 14 specific lightweight actions (a subset of the original HourlyJob)
        // Excludes: VIP gifts, monthly card, equipment enhancement, BOSS battles, endless tower, guild check-in, friend management, achievements, dungeon, character promotion
        await _gameActionService.ExecuteHourlyActionAsync(accountContext.AccountInfo.UserId);
        // Progress snapshot: the Home page 24h changes and curves rely on it
        await ServiceProvider.GetRequiredService<Autopilot.GrowthTracker>().SnapshotAsync(accountContext.AccountInfo.UserId, accountContext.NetworkManager.UserSyncData);
    }
}
