using MementoMori.Api.Infrastructure;
using MementoMori.Api.Handlers;
using MementoMori.Api.Handlers.LocalRaid;
using MementoMori.Api.Models;

namespace MementoMori.Api.Services;

/// <summary>
/// Game business action service - coordinates the execution of various Handlers
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class GameActionService
{
    private readonly ILogger<GameActionService> _logger;
    private readonly AccountManager _accountManager;
    private readonly JobLogger _jobLogger;
    private readonly IServiceProvider _serviceProvider;
    private readonly ActionExecutor _executor;
    private readonly PlayerSettingService _settingService;

    /// <summary>
    /// Run a single action only (clicked on its own in the UI); a key that does not exist returns false
    /// </summary>
    public async Task<bool> ExecuteSingleActionAsync(long userId, string actionKey)
    {
        var metadata = GameActionRegistry.GetMetadata(actionKey);
        if (metadata == null || _serviceProvider.GetService(metadata.HandlerType) is not IGameActionHandler handler) return false;
        var context = await _accountManager.GetOrCreateAsync(userId);
        await _executor.ExecuteActionsAsync(context, new[] {handler});
        return true;
    }

    /// <summary>
    /// Run all daily automation tasks (used by DailyJob)
    /// </summary>
    public async Task ExecuteDailyActionAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var autoJobConfig = await _settingService.GetAutoJobSettingsAsync(userId);
        await _jobLogger.LogAsync(userId, Text.T("JobFullRunStarting"));

        var handlers = new List<IGameActionHandler>();
        var disabledActions = autoJobConfig.DisabledDailyActions ?? new List<string>();

        foreach (var actionKey in GameActionRegistry.DefaultDailyActionKeys)
        {
            if (disabledActions.Contains(actionKey))
            {
                continue;
            }

            var metadata = GameActionRegistry.GetMetadata(actionKey);
            if (metadata == null) continue;
            if (_serviceProvider.GetService(metadata.HandlerType) is IGameActionHandler handler)
            {
                handlers.Add(handler);
            }
        }

        await _executor.ExecuteActionsAsync(context, handlers);

        await _jobLogger.LogAsync(userId, Text.T("JobFullRunDone"));
    }

    /// <summary>
    /// Run the hourly automation tasks (the lightweight version used by HourlyJob)
    /// </summary>
    public async Task ExecuteHourlyActionAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var autoJobConfig = await _settingService.GetAutoJobSettingsAsync(userId);
        await _jobLogger.LogAsync(userId, Text.T("JobHourlyRunStarting"));

        var handlers = new List<IGameActionHandler>();
        var disabledActions = autoJobConfig.DisabledHourlyActions ?? new List<string>();

        foreach (var actionKey in GameActionRegistry.DefaultHourlyActionKeys)
        {
            if (disabledActions.Contains(actionKey))
            {
                continue;
            }

            var metadata = GameActionRegistry.GetMetadata(actionKey);
            if (metadata == null) continue;
            if (_serviceProvider.GetService(metadata.HandlerType) is IGameActionHandler handler)
            {
                handlers.Add(handler);
            }
        }

        await _executor.ExecuteActionsAsync(context, handlers);

        await _jobLogger.LogAsync(userId, Text.T("JobHourlyRunDone"));
    }

    /// <summary>
    /// Run only the auto-buy shop
    /// </summary>
    public async Task AutoBuyShopItemAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<ShopAutoBuyHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run only the auto-change Relic target
    /// </summary>
    public async Task AutoSetGachaRelicAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<GachaRelicChangeHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run only the auto-draw Relic
    /// </summary>
    public async Task AutoDrawGachaRelicAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<GachaRelicDrawHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run only the auto-open guild raid
    /// </summary>
    public async Task OpenGuildRaidAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<GuildRaidOpenHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run only the auto Legend League battle
    /// </summary>
    public async Task AutoLegendLeagueAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<LegendLeagueHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run only the auto Local Raid
    /// </summary>
    public async Task AutoLocalRaidAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<LocalRaidHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run only the auto arena battle
    /// </summary>
    public async Task AutoArenaPvpAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<ArenaPvpHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Claim all mission rewards
    /// </summary>
    public async Task ClaimMissionRewardsAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<MissionRewardHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Claim auto-battle rewards
    /// </summary>
    public async Task GetAutoBattleRewardAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<AutoBattleRewardHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run a BOSS quick battle
    /// </summary>
    public async Task BossQuickBattleAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<BossQuickBattleHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run a BOSS high-speed battle
    /// </summary>
    public async Task BossHighSpeedBattleAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<BossHighSpeedBattleHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }

    /// <summary>
    /// Run the auto BOSS challenge
    /// </summary>
    public async Task AutoBossChallengeAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var handler = _serviceProvider.GetRequiredService<AutoBossChallengeHandler>();

        await _executor.ExecuteActionsAsync(context, [handler]);
    }
}
