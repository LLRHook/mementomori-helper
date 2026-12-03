using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Gacha;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Extensions;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Auto change relic target handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class GachaRelicChangeHandler : IGameActionHandler
{
    private readonly ILogger<GachaRelicChangeHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly IServiceProvider _serviceProvider;

    public string ActionName => Text.T("ActionGachaRelicChange");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        // Get the config
        using var scope = _serviceProvider.CreateScope();
        var settingService = scope.ServiceProvider.GetRequiredService<PlayerSettingService>();
        var gachaConfig = await settingService.GetGachaSettingsAsync(userId);

        var targetRelicType = gachaConfig?.TargetRelicType ?? GachaRelicType.None;
        if (targetRelicType == GachaRelicType.None)
        {
            _logger.LogDebug("User {UserId} has no target relic type configured, skipping.", userId);
            return;
        }

        _logger.LogInformation("Checking gacha relic target for user {UserId}, target: {Target}", userId, targetRelicType);

        // 1. Get the banner list (false means do not use the Auth API)
        var listResp = await nm.SendRequest<GetListRequest, GetListResponse>(new GetListRequest());
        
        // 2. Check whether a free change is possible
        if (!listResp.IsFreeChangeRelicGacha)
        {
            _logger.LogDebug("User {UserId} cannot change relic gacha for free right now.", userId);
            return;
        }

        // 3. Find the target banner (HolyAngel)
        var gachaCaseInfo = listResp.GachaCaseInfoList?.FirstOrDefault(d => d.GachaGroupType == GachaGroupType.HolyAngel);
        if (gachaCaseInfo == null)
        {
            _logger.LogWarning("HolyAngel gacha case not found for user {UserId}.", userId);
            return;
        }

        // 4. Check whether a change is needed
        if (gachaCaseInfo.GachaRelicType == targetRelicType)
        {
            _logger.LogDebug("User {UserId} already has the target relic type {Target} set.", userId, targetRelicType);
            return;
        }

        // 5. Check the pity progress (protect the player's pity)
        if (gachaCaseInfo.GachaBonusDrawCount > 0)
        {
            _logger.LogInformation("User {UserId} has gacha bonus progress ({Count}/10), skipping auto-change to preserve progress.", 
                userId, gachaCaseInfo.GachaBonusDrawCount);
            await _jobLogger.LogAsync(userId, Text.T("GachaRelicHasPity", gachaCaseInfo.GachaBonusDrawCount));
            return;
        }

        // 6. Perform the change
        try
        {
            await nm.SendRequest<ChangeGachaRelicRequest, ChangeGachaRelicResponse>(
                new ChangeGachaRelicRequest { GachaRelicType = targetRelicType });

            await _jobLogger.LogAsync(userId, Text.T("GachaRelicChanged", targetRelicType));
            _logger.LogInformation("Successfully changed gacha relic target to {Target} for user {UserId}", targetRelicType, userId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to change gacha relic target for user {UserId}", userId);
            await _jobLogger.LogAsync(userId, Text.T("GachaRelicChangeFailed", ex.Message), "Error");
        }
    }
}
