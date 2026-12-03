using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Api.Utils;
using MementoMori.Ortega.Share.Data.ApiInterface.BookSort;
using MementoMori.Ortega.Share.Data.ApiInterface.Mission;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using System.Linq;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Library Spring Cleaning (book sort) auto-sweep handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class BookSortAutoHandler : IGameActionHandler
{
    private readonly ILogger<BookSortAutoHandler> _logger;
    private readonly JobLogger _jobLogger;

    public string ActionName => Text.T("ActionBookSortAuto");

    // Grid constants
    private const int GridWidth = 7;
    private const int GridHeight = 5;
    private const int TotalCells = GridWidth * GridHeight;

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("BookSortStarting"));

        // Check whether the event is within its open period
        var bookSortEventMb = Masters.BookSortEventTable.GetArray().FirstOrDefault(context.TimeManager.IsInTime);
        if (bookSortEventMb == null)
        {
            await _jobLogger.LogAsync(userId, Text.T("BookSortNotActive"));
            return;
        }

        // Get the user progress
        var userSyncData = nm.UserSyncData;
        var maxClearQuestId = userSyncData?.UserBattleBossDtoInfo?.BossClearMaxQuestId ?? 0;

        int maxIterations = 50; // prevent an endless loop
        int iterations = 0;

        while (iterations < maxIterations)
        {
            iterations++;

            try
            {
                // Get the current state
                var infoRequest = new BookSortGetInfoRequest();
                var infoResponse = await nm.SendRequest<BookSortGetInfoRequest, BookSortGetInfoResponse>(infoRequest);

                var syncData = infoResponse.BookSortSyncData;
                if (syncData == null)
                {
                    await _jobLogger.LogAsync(userId, Text.T("BookSortFetchFailed"));
                    break;
                }

                // 1. Handle the reward floor
                bool isBonusFloor = syncData.CurrentFloor % 5 == 0;
                if (isBonusFloor && syncData.SelectedBonusFloorRewardIndex == -1)
                {
                    // Get the reward config for the current floor
                    var selectItemsList = Masters.BookSortBonusFloorRewardTable.GetSelectItemsListByFloor(syncData.CurrentFloor);

                    if (selectItemsList != null && selectItemsList.Count > 0)
                    {
                        // Find the highest eligible reward index (the last reward in the list that satisfies maxClearQuestId)
                        int bestIndex = -1;
                        for (int i = 0; i < selectItemsList.Count; i++)
                        {
                            var selectItem = selectItemsList[i];
                            if (selectItem.StartMaxClearQuestId <= maxClearQuestId && selectItem.EndMaxClearQuestId >= maxClearQuestId)
                            {
                                bestIndex = i;
                            }
                        }

                        if (bestIndex != -1)
                        {
                            await _jobLogger.LogAsync(userId, Text.T("BookSortRewardFloor", syncData.CurrentFloor, bestIndex));
                            var selectReq = new BookSortSelectBonusFloorRewardRequest { BonusFloorRewardIndex = bestIndex };
                            await nm.SendRequest<BookSortSelectBonusFloorRewardRequest, BookSortSelectBonusFloorRewardResponse>(selectReq);

                            // After choosing the reward, go to the next loop iteration to refetch the data
                            continue;
                        }
                    }
                }

                // 2. Check whether the conditions for entering the next floor are met
                if (syncData.IsUnlockedWinAndKeyGridCell())
                {
                    await _jobLogger.LogAsync(userId, Text.T("BookSortKeyAndRewardFound", syncData.CurrentFloor));
                    await nm.SendRequest<BookSortUpFloorRequest, BookSortUpFloorResponse>(new BookSortUpFloorRequest());
                    continue;
                }

                // Get the unlocked cells
                var unlockedIndexes = syncData.UnlockedGridCellInfoList?.Select(x => x.GridCellIndex).ToHashSet() ?? new HashSet<int>();
                if (unlockedIndexes.Count >= TotalCells)
                {
                    await _jobLogger.LogAsync(userId, Text.T("BookSortFloorCleared", syncData.CurrentFloor));
                    await nm.SendRequest<BookSortUpFloorRequest, BookSortUpFloorResponse>(new BookSortUpFloorRequest());
                    continue;
                }

                // 3. Do the sweeping
                // Filter the items in the inventory that belong to BookSortGridCellUnlockItem
                var unlockItemsList = nm.UserSyncData.UserItemDtoInfo
                    .Where(x => x.ItemType == ItemType.BookSortGridCellUnlockItem && x.ItemCount > 0)
                    .ToList();

                if (!unlockItemsList.Any())
                {
                    // No sweeping items; still do not exit, and let the later logic carry on to try claiming the mission rewards
                }

                bool acted = false;

                // Try precision strikes with the big items
                var largeItems = unlockItemsList.Where(x => x.ItemId > 1).OrderByDescending(x => GetItemAreaShape(x.ItemId).Count).ToList();

                if (largeItems.Any())
                {
                    // Look for the optimal solution
                    int bestItemId = -1;
                    int bestGridIndex = -1;
                    int maxYield = 0;
                    int minWasteArea = int.MaxValue;

                    foreach (var uItem in largeItems)
                    {
                        var shapeOffsets = GetItemAreaShape(uItem.ItemId);
                        int itemArea = shapeOffsets.Count;

                        // Iterate over all possible center points (0 to 34)
                        for (int c = 0; c < TotalCells; c++)
                        {
                            int centerCol = c % GridWidth;
                            int centerRow = c / GridWidth;
                            int yield = 0;

                            foreach (var (cOff, rOff) in shapeOffsets)
                            {
                                int col = centerCol + cOff;
                                int row = centerRow + rOff;

                                // Out-of-bounds check
                                if (col >= 0 && col < GridWidth && row >= 0 && row < GridHeight)
                                {
                                    int index = row * GridWidth + col;
                                    if (!unlockedIndexes.Contains(index))
                                    {
                                        yield++;
                                    }
                                }
                            }

                            // The primary goal is to cover as many locked cells as possible.
                            // When the expected gain is equal, prefer the big item with the smaller footprint, to avoid waste
                            if (yield > maxYield || (yield == maxYield && yield > 0 && itemArea < minWasteArea))
                            {
                                maxYield = yield;
                                bestItemId = (int) uItem.ItemId;
                                bestGridIndex = c;
                                minWasteArea = itemArea;
                            }
                        }
                    }

                    // Only if it can sweep >= 2 cells do we consider using a big item worthwhile
                    if (maxYield >= 2)
                    {
                        await _jobLogger.LogAsync(userId, Text.T("BookSortUseBigItem", bestItemId, bestGridIndex, maxYield));
                        var unlockReq = new BookSortUnlockGridCellRequest
                        {
                            GridCellUnlockItemId = bestItemId,
                            GridCellIndex = bestGridIndex
                        };

                        await nm.SendRequest<BookSortUnlockGridCellRequest, BookSortUnlockGridCellResponse>(unlockReq);
                        acted = true;
                    }
                }

                // When the big items run out, or only scattered cells remain, sweep in bulk with the regular dusters
                if (!acted)
                {
                    var normalDuster = unlockItemsList.FirstOrDefault(x => x.ItemId == 1);
                    if (normalDuster != null && normalDuster.ItemCount > 0)
                    {
                        await _jobLogger.LogAsync(userId, Text.T("BookSortUseDuster"));
                        var bulkUnlockReq = new BookSortBulkUnlockGridCellRequest();
                        await nm.SendRequest<BookSortBulkUnlockGridCellRequest, BookSortBulkUnlockGridCellResponse>(bulkUnlockReq);
                        acted = true;
                    }
                }

                // If no action was taken (e.g. out of sweeping items, or no item 1 and the big item can only open 1 cell), try claiming the mission rewards to see whether new items can be obtained
                if (!acted)
                {
                    bool missionClaimed = await TryClaimBookSortMissionsAsync(nm, userId);
                    if (missionClaimed)
                    {
                        // Rewards were claimed, which may yield new brooms; continue with the next loop iteration
                        continue;
                    }

                    await _jobLogger.LogAsync(userId, Text.T("BookSortNothingLeft"));
                    break;
                }

            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error while running the Library Spring Cleaning automation for user {UserId}", userId);
                break;
            }
        }

        await _jobLogger.LogAsync(userId, Text.T("BookSortFinished"));
    }

    /// <summary>
    /// Auto-claim the mission rewards of Library Spring Cleaning
    /// </summary>
    /// <returns>Whether any claim action was performed</returns>
    private async Task<bool> TryClaimBookSortMissionsAsync(NetworkManager nm, long userId)
    {
        try
        {
            var missionInfoResp = await nm.SendRequest<GetMissionInfoRequest, GetMissionInfoResponse>(
                new GetMissionInfoRequest { TargetMissionGroupList = new List<MissionGroupType> { MissionGroupType.BookSort } });

            if (missionInfoResp.MissionInfoDict != null)
            {
                var allMissionIds = new List<long>();
                foreach (var group in missionInfoResp.MissionInfoDict.Values)
                {
                    if (group.UserMissionDtoInfoDict == null) continue;
                    foreach (var missionList in group.UserMissionDtoInfoDict.Values)
                    {
                        foreach (var mission in missionList)
                        {
                            if (mission.MissionStatusHistory != null &&
                                mission.MissionStatusHistory.TryGetValue(MissionStatusType.NotReceived, out var ids))
                            {
                                allMissionIds.AddRange(ids);
                            }
                        }
                    }
                }

                if (allMissionIds.Count > 0)
                {
                    var rewardResp = await nm.SendRequest<RewardMissionRequest, RewardMissionResponse>(
                        new RewardMissionRequest { TargetMissionIdList = allMissionIds });

                    await _jobLogger.LogAsync(userId, Text.T("BookSortMissionRewardsClaimed", allMissionIds.Count));
                    return true;
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to auto-claim the library mission rewards for user {UserId}", userId);
        }

        return false;
    }

    /// <summary>
    /// Get the coordinate offset list for an item shape (relative to the center point 0,0)
    /// Return value: column offset (x), row offset (y)
    /// </summary>
    private List<(int colOffset, int rowOffset)> GetItemAreaShape(long itemId)
    {
        return itemId switch
        {
            // ID:2 Old Broom (2x1), assumed to point right
            2 => new List<(int, int)> { (0, 0), (1, 0) },

            // ID:3 Green Broom (horizontal) (4x1)
            3 => new List<(int, int)> { (0, 0), (1, 0), (2, 0), (3, 0) },

            // ID:4 Green Broom (vertical) (1x4)
            4 => new List<(int, int)> { (0, 0), (0, 1), (0, 2), (0, 3) },

            // ID:5 Breeze Duster (2x2)
            5 => new List<(int, int)> { (0, 0), (1, 0), (0, 1), (1, 1) },

            // ID:6 Library Big Bucket (cross shape) (plus shape, 9 cells, 2 above/below/left/right of the center)
            //  #
            //  #
            // ##X##
            //  #
            //  #
            6 => new List<(int, int)> {
                (0, 0),
                (-1, 0), (-2, 0), (1, 0), (2, 0),
                (0, -1), (0, -2), (0, 1), (0, 2)
            },

            // ID:7 Library Big Bucket (X shape) (X shape, 9 cells)
            // #   #
            //  # # 
            //   X
            //  # #
            // #   #
            7 => new List<(int, int)> {
                (0, 0),
                (-1, -1), (-2, -2),
                (-1, 1), (-2, 2),
                (1, -1), (2, -2),
                (1, 1), (2, 2)
            },

            // ID:8 Dust Cyclone (3x3 shape, 9 cells)
            8 => new List<(int, int)> {
                (-1, -1), (0, -1), (1, -1),
                (-1, 0),  (0, 0),  (1, 0),
                (-1, 1),  (0, 1),  (1, 1)
            },

            // Unknown/regular ones only cover their own cell
            _ => new List<(int, int)> { (0, 0) }
        };
    }
}
