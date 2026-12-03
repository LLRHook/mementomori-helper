using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Item;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Auto use items handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoUseItemsHandler : IGameActionHandler
{
    private readonly ILogger<AutoUseItemsHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly PlayerSettingService _playerSettingService;

    public string ActionName => Text.T("ActionAutoUseItems");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("JobCheckingAutoUseItems"));

        try
        {
            var autoJobSettings = await _playerSettingService.GetAutoJobSettingsAsync(userId);
            if (!autoJobSettings.AutoUseItems)
            {
                await _jobLogger.LogAsync(userId, Text.T("JobAutoUseItemsDisabled"));
                return;
            }

            // The item type setting is not in the UI and was always empty → previously no chest was ever opened; the AutoUseItems switch is enough

            var openedCount = 0;
            var maxIterations = 20; // prevent an infinite loop
            var iterations = 0;

            while (iterations < maxIterations)
            {
                iterations++;
                var successOpen = false;

                foreach (var userItemDtoInfo in nm.UserSyncData.UserItemDtoInfo
                    .Where(d => d.ItemCount > 0 && d.ItemType == ItemType.TreasureChest)
                    .ToList())
                {
                    var treasureChestMb = Masters.TreasureChestTable.GetById(userItemDtoInfo.ItemId);
                    if (treasureChestMb == null) continue;

                    if (treasureChestMb.TreasureChestLotteryType != TreasureChestLotteryType.Fix &&
                        treasureChestMb.TreasureChestLotteryType != TreasureChestLotteryType.Random)
                        continue;

                    if (userItemDtoInfo.ItemCount < treasureChestMb.MinOpenCount)
                        continue;

                    long openCount;
                    if (treasureChestMb.ChestKeyItemId > 0)
                    {
                        var keyCount = nm.UserSyncData.GetUserItemCount(ItemType.TreasureChestKey, treasureChestMb.ChestKeyItemId);
                        var available = Math.Min(userItemDtoInfo.ItemCount, keyCount);
                        if (available <= 0) continue;
                        openCount = available / treasureChestMb.MinOpenCount * treasureChestMb.MinOpenCount;
                    }
                    else
                    {
                        openCount = userItemDtoInfo.ItemCount / treasureChestMb.MinOpenCount * treasureChestMb.MinOpenCount;
                    }

                    if (openCount <= 0) continue;

                    try
                    {
                        await nm.SendRequest<OpenTreasureChestRequest, OpenTreasureChestResponse>(
                            new OpenTreasureChestRequest
                            {
                                OpenCount = (int) openCount,
                                TreasureChestId = treasureChestMb.Id
                            });
                        openedCount++;
                        successOpen = true;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to open chest {ChestId} for user {UserId}", treasureChestMb.Id, userId);
                    }
                }

                if (!successOpen) break;
            }

            if (openedCount > 0)
            {
                await _jobLogger.LogAsync(userId, Text.T("JobChestsOpened", openedCount));
            }
            else
            {
                await _jobLogger.LogAsync(userId, Text.T("JobNoUsableItems"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to auto-use items for user {UserId}", userId);
        }
    }
}
