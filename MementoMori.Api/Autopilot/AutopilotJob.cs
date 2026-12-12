using MementoMori.Api.Handlers;
using MementoMori.Api.Jobs;
using MementoMori.Api.Services;
using Quartz;

namespace MementoMori.Api.Autopilot;

/// <summary>
/// Autopilot: gacha → rank up → team → level link → grow → quest push/tower climb → grow again → snapshot
/// Only runs the steps the user ticked
/// </summary>
[DisallowConcurrentExecution]
public class AutopilotJob : AccountJobBase
{
    public const string SettingKey = "autopilot";

    /// <summary>Order in which the steps are executed</summary>
    public static readonly Type[] Steps =
    {
        typeof(AutoPullGachaHandler), typeof(AutoUnlockCharacterHandler), typeof(SmartRankUpHandler), typeof(AutoArcanaHandler), typeof(AutoBuildTeamHandler),
        typeof(AutoPromoteBaseHandler), typeof(AutoFillLevelLinkHandler),
        typeof(AutoLevelUpHandler), typeof(AutoGearShopHandler), typeof(AutoEquipBestHandler), typeof(AutoReinforceTeamHandler), typeof(AutoSphereHandler),
        typeof(AutoClimbQuestHandler), typeof(AutoClimbTowerHandler)
    };

    // Grow once more with the resources gained from quest push/tower climb
    private static readonly Type[] GrowAgain = {typeof(AutoLevelUpHandler), typeof(AutoEquipBestHandler), typeof(AutoReinforceTeamHandler)};
    private static readonly Type[] Climbs = {typeof(AutoClimbQuestHandler), typeof(AutoClimbTowerHandler)};

    public static string Key(Type t) => GameActionRegistry.GetActionKey(t);

    private readonly PlayerSettingService _settings;
    private readonly ActionExecutor _executor;
    private readonly GrowthTracker _tracker;

    public AutopilotJob(AccountManager accountManager, ILogger<AutopilotJob> logger, IServiceProvider serviceProvider,
        PlayerSettingService settings, ActionExecutor executor, GrowthTracker tracker)
        : base(accountManager, logger, serviceProvider)
    {
        _settings = settings;
        _executor = executor;
        _tracker = tracker;
    }

    protected override async Task ExecuteAsync(IJobExecutionContext context, AccountContext accountContext)
    {
        var userId = accountContext.AccountInfo.UserId;
        var config = await _settings.GetSettingAsync<AutopilotConfig>(userId, SettingKey) ?? new();
        // When a single step is clicked in the UI, run only that step
        context.MergedJobDataMap.TryGetString("step", out var only);
        var enabled = Steps.Where(t => only != null ? Key(t) == only : config.Steps.Contains(Key(t))).ToList();
        var handlers = enabled.ToList();
        if (enabled.Intersect(Climbs).Any()) handlers.AddRange(GrowAgain.Where(enabled.Contains));

        await _executor.ExecuteActionsAsync(accountContext, handlers.Select(t => (IGameActionHandler) ServiceProvider.GetRequiredService(t)));
        await _tracker.SnapshotAsync(userId, accountContext.NetworkManager.UserSyncData);
    }
}
