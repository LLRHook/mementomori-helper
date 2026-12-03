using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Gacha;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Extensions;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Auto relic draw handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class GachaRelicDrawHandler : IGameActionHandler
{
    private readonly ILogger<GachaRelicDrawHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly IServiceProvider _serviceProvider;

    public string ActionName => Text.T("ActionGachaRelicDraw");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        // Get the config
        using var scope = _serviceProvider.CreateScope();
        var settingService = scope.ServiceProvider.GetRequiredService<PlayerSettingService>();
        var gachaConfig = await settingService.GetGachaSettingsAsync(userId);

        if (gachaConfig == null || !gachaConfig.AutoGachaRelic)
        {
            _logger.LogDebug("User {UserId} has not enabled auto gacha relic, skipping.", userId);
            return;
        }

        _logger.LogInformation("Checking gacha relic draw for user {UserId}", userId);

        // 1. Get the banner list
        var listResp = await nm.SendRequest<GetListRequest, GetListResponse>(new GetListRequest());
        
        // 2. Find the target banner (HolyAngel)
        var gachaCaseInfo = listResp.GachaCaseInfoList?.FirstOrDefault(d => d.GachaGroupType == GachaGroupType.HolyAngel);
        if (gachaCaseInfo == null)
        {
            _logger.LogWarning("HolyAngel gacha case not found for user {UserId}.", userId);
            return;
        }

        // 3. Check the pity progress (if it is already at 10, stop drawing)
        if (gachaCaseInfo.GachaBonusDrawCount >= 10)
        {
            _logger.LogInformation("User {UserId} already completed gacha bonus (10/10), skipping.", userId);
            return;
        }

        // 4. Draw in a loop (the original logic tried at most 3 times)
        int drawCount = 0;
        while (drawCount < 3 && gachaCaseInfo.GachaBonusDrawCount < 10)
        {
            // Find the single-draw button (300 diamonds)
            var buttonInfo = gachaCaseInfo.GachaButtonInfoList?.FirstOrDefault(d => 
                d.ConsumeUserItem != null && 
                d.ConsumeUserItem.ItemType == ItemType.CurrencyFree && 
                d.ConsumeUserItem.ItemCount == 300);

            if (buttonInfo == null)
            {
                _logger.LogWarning("300 diamond gacha button not found for user {UserId}.", userId);
                break;
            }

            // Check the balance
            var currentCurrency = nm.UserSyncData.GetUserItemCount(ItemType.CurrencyFree, 1, true);
            if (currentCurrency < 300)
            {
                _logger.LogInformation("User {UserId} has insufficient diamonds ({Current}/300).", userId, currentCurrency);
                await _jobLogger.LogAsync(userId, Text.T("GachaRelicNoDiamonds"));
                break;
            }

            // Perform the draw
            try
            {
                var drawResp = await nm.SendRequest<DrawRequest, DrawResponse>(new DrawRequest { GachaButtonId = buttonInfo.GachaButtonId });
                drawCount++;
                
                // Update the progress info (take the latest banner info from the response)
                gachaCaseInfo = drawResp.GachaCaseInfoList?.FirstOrDefault(d => d.GachaGroupType == GachaGroupType.HolyAngel) ?? gachaCaseInfo;

                await _jobLogger.LogAsync(userId, Text.T("GachaRelicDrawn", gachaCaseInfo.GachaBonusDrawCount));
                _logger.LogInformation("Successfully drew gacha for user {UserId}, count: {Count}, new progress: {Progress}", 
                    userId, drawCount, gachaCaseInfo.GachaBonusDrawCount);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to draw gacha for user {UserId}", userId);
                await _jobLogger.LogAsync(userId, Text.T("GachaRelicDrawFailed", ex.Message), "Error");
                break;
            }
        }
    }
}
