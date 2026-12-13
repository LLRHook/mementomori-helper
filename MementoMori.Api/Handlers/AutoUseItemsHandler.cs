using MementoMori.Api.Autopilot;
using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Item;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Auto use items handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoUseItemsHandler : IBudgetedActionHandler
{
    private const int MaxInvitationAttempts = 1;
    private const int PullHeadroom = 10;

    private readonly ILogger<AutoUseItemsHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly PlayerSettingService _playerSettingService;
    private readonly TierListService _tiers;

    public string ActionName => Text.T("ActionAutoUseItems");

    public Task ExecuteAsync(AccountContext context) => ExecuteAsync(context, new());

    Task IBudgetedActionHandler.ExecuteAsync(AccountContext context, ActionRunBudget budget) => ExecuteAsync(context, budget);

    private async Task ExecuteAsync(AccountContext context, ActionRunBudget budget)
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
            var invitationChecked = false;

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

                    if (treasureChestMb.Id == WitchInvitation.ChestId)
                    {
                        if (invitationChecked || budget.Attempts >= MaxInvitationAttempts
                            || !WitchInvitation.IsSupported(treasureChestMb) || CharacterRewardSlots(nm.UserSyncData) == 0)
                            continue;
                        invitationChecked = true;

                        GetLotteryItemListResponse pool;
                        try
                        {
                            pool = await nm.SendRequest<GetLotteryItemListRequest, GetLotteryItemListResponse>(
                                new GetLotteryItemListRequest {TreasureChestId = WitchInvitation.ChestId});
                        }
                        catch (Exception ex)
                        {
                            await _jobLogger.LogAsync(userId, $"Witch’s Invitation: could not read the server choice pool: {ex.Message}", "Warning");
                            if (ex is NetworkManager.ApiErrorException {MayHaveLostSession: true}) return;
                            continue;
                        }

                        var choices = WitchInvitation.Choices(pool?.TreasureChestRewardList);
                        var config = await _playerSettingService.GetSettingAsync<AutopilotConfig>(userId, AutopilotJob.SettingKey) ?? new();
                        var (choice, reason) = WitchInvitation.Pick(nm.UserSyncData, _tiers, config.RankUpWithFodder, choices);
                        if (choice == 0)
                        {
                            await _jobLogger.LogAsync(userId, "Witch’s Invitation: no eligible character in the server choice pool", "Warning");
                            continue;
                        }

                        var pick = $"Witch’s Invitation: {AutopilotExtensions.CharName(choice)} ({reason})";
                        try
                        {
                            var response = await nm.SendRequestIfAsync<OpenTreasureChestRequest, OpenTreasureChestResponse>(
                                new OpenTreasureChestRequest
                                {
                                    TreasureChestId = WitchInvitation.ChestId,
                                    OpenCount = 1,
                                    SelectedItemType = ItemType.Character,
                                    SelectedCharacterId = choice
                                },
                                data => data.GetUserItemCount(ItemType.TreasureChest, WitchInvitation.ChestId) > 0
                                    && CharacterRewardSlots(data) > 0
                                    && WitchInvitation.Pick(data, _tiers, config.RankUpWithFodder, choices).CharacterId == choice
                                    && budget.TryTake(MaxInvitationAttempts));
                            if (response == null) continue;
                            await _jobLogger.LogAsync(userId, pick);
                        }
                        catch (Exception ex)
                        {
                            await _jobLogger.LogAsync(userId, $"{pick} could not be opened: {ex.Message}", "Warning");
                            return;
                        }

                        openedCount++;
                        successOpen = true;
                        continue;
                    }

                    if (treasureChestMb.TreasureChestLotteryType != TreasureChestLotteryType.Fix &&
                        treasureChestMb.TreasureChestLotteryType != TreasureChestLotteryType.Random)
                        continue;

                    var charactersPerOpen = CharacterRewardsPerOpen(treasureChestMb);
                    var openCount = OpenCount(nm.UserSyncData, treasureChestMb, charactersPerOpen);
                    if (openCount <= 0) continue;

                    try
                    {
                        var request = new OpenTreasureChestRequest {OpenCount = openCount, TreasureChestId = treasureChestMb.Id};
                        var response = await nm.SendRequestIfAsync<OpenTreasureChestRequest, OpenTreasureChestResponse>(
                            request, data => OpenCount(data, treasureChestMb, charactersPerOpen) >= openCount);
                        if (response == null) continue;
                        if (charactersPerOpen > 0 && treasureChestMb.MinOpenCount > 1)
                        {
                            var name = TextResourceTable.Get(treasureChestMb.NameKey);
                            await _jobLogger.LogAsync(userId, $"Opened {name} ×{openCount / treasureChestMb.MinOpenCount} ({openCount:N0} shards)");
                        }
                        openedCount++;
                        successOpen = true;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to open chest {ChestId} for user {UserId}", treasureChestMb.Id, userId);
                        if (ex is NetworkManager.ApiErrorException {MayHaveLostSession: true}) return;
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

    private static long CharacterRewardsPerOpen(TreasureChestMB chest) =>
        (chest.TreasureChestItemIdList ?? []).Select(Masters.TreasureChestItemTable.GetById).Sum(item =>
            item?.TreasureChestItemListType == TreasureChestItemListType.GachaLotteryItemList ? 1L
                : item?.FixItemList?.Where(reward => reward.FixItem?.ItemType == ItemType.Character)
                    .Sum(reward => reward.FixItem.ItemCount) ?? 0);

    private static int OpenCount(UserSyncData data, TreasureChestMB chest, long charactersPerOpen)
    {
        if (chest.MinOpenCount <= 0) return 0;

        var available = data.GetUserItemCount(ItemType.TreasureChest, chest.Id);
        if (chest.ChestKeyItemId > 0)
            available = Math.Min(available, data.GetUserItemCount(ItemType.TreasureChestKey, chest.ChestKeyItemId));
        var bundles = Math.Min(available, int.MaxValue) / chest.MinOpenCount;
        if (charactersPerOpen > 0)
            bundles = Math.Min(bundles, CharacterRewardSlots(data) / charactersPerOpen);

        return (int) (bundles * chest.MinOpenCount);
    }

    private static long CharacterRewardSlots(UserSyncData data)
    {
        if (data.UserBoxSizeDtoInfo == null || data.UserStatusDtoInfo == null || data.UserCharacterDtoInfos == null)
            return 0;

        var box = Masters.CharacterBoxSizeTable.GetById(data.UserBoxSizeDtoInfo.CharacterBoxSizeId);
        var vip = Masters.VipTable.GetByLevel(data.UserStatusDtoInfo.Vip);
        return box == null || vip == null ? 0
            : Math.Max(0, box.BoxSize + vip.MaxCharacterBoxPlus - data.UserCharacterDtoInfos.Count - PullHeadroom);
    }

}
