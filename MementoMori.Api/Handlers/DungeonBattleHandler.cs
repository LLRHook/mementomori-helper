using System.Collections.Concurrent;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Api.Utils;
using MementoMori.Ortega.Common.Utils;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.Battle;
using MementoMori.Ortega.Share.Data.ApiInterface.DungeonBattle;
using MementoMori.Ortega.Share.Data.ApiInterface.Equipment;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.DungeonBattle;
using MementoMori.Ortega.Share.Data.Equipment;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Cave of Space-Time. Port of the old MementoMori/Funcs/DungeonBattle.cs:
/// best path per layer (event items > shops with wanted items > treasure chests (PreferTreasureChest) > battles > recovery > revival),
/// every grid type (guests, boss without relic, special event battles, battle + relic reinforce), shop purchases from
/// ShopTargetItems, unequip during events (AutoRemoveEquipment) and hard mode on layer 3 when unlocked.
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class DungeonBattleHandler : IGameActionHandler
{
    private readonly ILogger<DungeonBattleHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly PlayerSettingService _playerSettingService;

    // 11 rows per layer (1,2,3,2,3,2,3,2,3,2,1 grids); a full run is a few dozen steps, this only stops a stuck loop.
    private const int MaxSteps = 300;

    // A path is avoided when one of its fights is stronger than this many times our best 5 (the special event fight
    // is ~1.8M while early teams are ~0.6-0.8M; enemy damage carries over, so up to ~1.3x falls with retries).
    private const double MaxEnemyRatio = 1.3;

    // Term end (ms) per user once this process has entered the term; gear only comes off before the first entry.
    private static readonly ConcurrentDictionary<long, long> EnteredUntil = new();

    public string ActionName => Text.T("ActionDungeonBattle");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        await _jobLogger.LogAsync(userId, Text.T("DungeonChecking"));

        try
        {
            var settings = await _playerSettingService.GetDungeonBattleSettingsAsync(userId);
            var autoJobSettings = await _playerSettingService.GetAutoJobSettingsAsync(userId);
            if (!autoJobSettings.AutoDungeonBattle)
            {
                await _jobLogger.LogAsync(userId, Text.T("DungeonAutoDisabled"));
                return;
            }

            if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= EnteredUntil.GetValueOrDefault(userId))
                await UnequipForEventAsync(nm, userId, settings);

            var info = await GetInfo(nm);
            EnteredUntil[userId] = TermEndUtcMs(info.UtcEndTimeStamp, context.TimeManager.DiffFromUtc);
            if (info.UserDungeonDtoInfo.IsDoneRewardClearLayer(3))
            {
                await _jobLogger.LogAsync(userId, Text.T("DungeonAlreadyCleared"));
                return;
            }

            await _jobLogger.LogAsync(userId, Text.T("DungeonStarting", info.CurrentDungeonBattleLayer?.LayerCount ?? 0));

            var bestPaths = new Dictionary<int, List<DungeonBattleGrid>>();
            var gridData = new Dictionary<string, GetBattleGridDataResponse>();

            for (var step = 0; step < MaxSteps; step++)
            {
                info = await GetInfo(nm);
                if (info.UserDungeonDtoInfo.IsDoneRewardClearLayer(3))
                {
                    await _jobLogger.LogAsync(userId, Text.T("DungeonCompleted"));
                    return;
                }

                var layer = info.CurrentDungeonBattleLayer;
                if (layer == null) break;
                var gridMbs = layer.DungeonGrids.ToDictionary(g => g.DungeonGridGuid, g => Masters.DungeonBattleGridTable.GetById(g.DungeonGridId));

                // Rewards of battle grids (event items) for path scoring; fetched once per grid.
                foreach (var g in layer.DungeonGrids)
                {
                    if (gridData.ContainsKey(g.DungeonGridGuid) || !gridMbs[g.DungeonGridGuid].IsBattleType()) continue;
                    gridData[g.DungeonGridGuid] = await nm.SendRequest<GetBattleGridDataRequest, GetBattleGridDataResponse>(
                        new GetBattleGridDataRequest { CurrentTermId = info.CurrentTermId, DungeonGridGuid = g.DungeonGridGuid });
                }

                var current = layer.DungeonGrids.FirstOrDefault(g => g.DungeonGridGuid == info.UserDungeonDtoInfo.CurrentGridGuid);
                if (current == null) break;
                var type = gridMbs[current.DungeonGridGuid].DungeonGridType;

                switch (info.UserDungeonDtoInfo.CurrentGridState)
                {
                    case DungeonBattleGridState.Done:
                    {
                        var next = NextOnBestPath(info, layer, current, gridMbs, gridData, bestPaths, settings, TeamStrength(nm, info));
                        if (next == null)
                        {
                            if (!info.UserDungeonDtoInfo.IsDoneRewardClearLayer(layer.LayerCount))
                            {
                                await nm.SendRequest<RewardClearLayerRequest, RewardClearLayerResponse>(new RewardClearLayerRequest
                                {
                                    ClearedLayer = layer.LayerCount,
                                    CurrentTermId = info.CurrentTermId,
                                    DungeonBattleDifficultyType = layer.DungeonDifficultyType
                                });
                            }

                            if (layer.LayerCount >= 3)
                            {
                                await _jobLogger.LogAsync(userId, Text.T("DungeonCompleted"));
                                return;
                            }

                            var difficulty = layer.LayerCount == 2 && IsHardModeAvailable(nm) ? DungeonBattleDifficultyType.Hard : DungeonBattleDifficultyType.Normal;
                            await nm.SendRequest<ProceedLayerRequest, ProceedLayerResponse>(new ProceedLayerRequest
                            {
                                CurrentTermId = info.CurrentTermId,
                                DungeonDifficultyType = difficulty
                            });
                        }
                        else if (gridMbs[next.DungeonGridGuid].DungeonGridType == DungeonBattleGridType.JoinCharacter)
                        {
                            await JoinGuestAsync(nm, info, next, userId);
                        }
                        else
                        {
                            await nm.SendRequest<SelectGridRequest, SelectGridResponse>(new SelectGridRequest
                            {
                                CurrentTermId = info.CurrentTermId,
                                DungeonGridGuid = next.DungeonGridGuid
                            });
                        }

                        break;
                    }
                    case DungeonBattleGridState.Selected:
                        if (!await ExecuteGridAsync(nm, info, current, type, userId, settings)) return;
                        break;
                    case DungeonBattleGridState.Reward:
                        if (type == DungeonBattleGridType.BattleAndRelicReinforce)
                            await ReinforceRelicAsync(nm, info, current, userId);
                        else
                            await nm.SendRequest<RewardBattleReceiveRelicRequest, RewardBattleReceiveRelicResponse>(new RewardBattleReceiveRelicRequest
                            {
                                CurrentTermId = info.CurrentTermId,
                                DungeonGridGuid = current.DungeonGridGuid,
                                SelectedRelicId = info.RewardRelicIds?.FirstOrDefault() ?? 0
                            });
                        break;
                    default:
                        _logger.LogWarning("Cave: unexpected grid state {State} for user {UserId}", info.UserDungeonDtoInfo.CurrentGridState, userId);
                        return;
                }
            }

            await _jobLogger.LogAsync(userId, Text.T("DungeonDone"));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Dungeon battle failed for user {UserId}", userId);
            await _jobLogger.LogAsync(userId, $"{Text.T("ActionDungeonBattle")}: {ex.Message}", "Error");
        }
    }

    /// <summary>
    /// UtcEndTimeStamp is the server's wall clock written as epoch ms: term 37 said 04:00 "UTC" and really ended at
    /// 04:00 UTC-7 (the server's daily reset), 7 hours later.
    /// </summary>
    internal static long TermEndUtcMs(long utcEndTimeStamp, TimeSpan diffFromUtc) =>
        utcEndTimeStamp - (long)diffFromUtc.TotalMilliseconds;

    private static Task<GetDungeonBattleInfoResponse> GetInfo(NetworkManager nm) =>
        nm.SendRequest<GetDungeonBattleInfoRequest, GetDungeonBattleInfoResponse>(new GetDungeonBattleInfoRequest());

    private static bool IsHardModeAvailable(NetworkManager nm) =>
        nm.UserSyncData.UserBattleBossDtoInfo?.BossClearMaxQuestId >=
        Masters.OpenContentTable.GetByOpenCommandType(OpenCommandType.DungeonBattleHardMode).OpenContentValue;

    /// <summary>
    /// Event Cave: characters enter with their stats as they are, so take gear off, enter, and put it back.
    /// Only the first entry of a term counts, so later runs in the same term skip this.
    /// </summary>
    private async Task UnequipForEventAsync(NetworkManager nm, long userId, GameConfig.DungeonBattleConfig settings)
    {
        if (!settings.AutoRemoveEquipment) return;
        var competition = await nm.SendRequest<GetCompetitionInfoRequest, GetCompetitionInfoResponse>(new GetCompetitionInfoRequest());
        if (!competition.IsDungeonBattleEventOpen) return;

        var equips = nm.UserSyncData.UserEquipmentDtoInfos.Where(d => !string.IsNullOrEmpty(d.CharacterGuid)).GroupBy(d => d.CharacterGuid).ToList();
        if (equips.Count == 0) return;
        await _jobLogger.LogAsync(userId, Text.T("DungeonUnequipping", equips.Count));
        foreach (var g in equips)
        {
            await nm.SendRequest<RemoveEquipmentRequest, RemoveEquipmentResponse>(new RemoveEquipmentRequest
            {
                UserCharacterGuid = g.Key,
                EquipmentSlotTypes = g.Select(d => Masters.EquipmentTable.GetById(d.EquipmentId).SlotType).ToList()
            });
        }

        await GetInfo(nm); // entering locks in the unequipped stats

        foreach (var g in equips)
        {
            await nm.SendRequest<ChangeEquipmentRequest, ChangeEquipmentResponse>(new ChangeEquipmentRequest
            {
                UserCharacterGuid = g.Key,
                EquipmentChangeInfos = g.Select(d => new EquipmentChangeInfo
                {
                    EquipmentGuid = d.Guid,
                    EquipmentId = d.EquipmentId,
                    EquipmentSlotType = Masters.EquipmentTable.GetById(d.EquipmentId).SlotType,
                    IsInherit = false
                }).ToList()
            });
        }
        await _jobLogger.LogAsync(userId, Text.T("DungeonReequipped", equips.Count));
    }

    /// <summary>Returns false when the run can't continue (everyone down, no recovery items left).</summary>
    private async Task<bool> ExecuteGridAsync(NetworkManager nm, GetDungeonBattleInfoResponse info, DungeonBattleGrid current,
        DungeonBattleGridType type, long userId, GameConfig.DungeonBattleConfig settings)
    {
        switch (type)
        {
            case DungeonBattleGridType.Start:
            case DungeonBattleGridType.JoinCharacter:
                return true;
            case DungeonBattleGridType.BattleNormal:
            case DungeonBattleGridType.BattleElite:
            case DungeonBattleGridType.BattleBoss:
            case DungeonBattleGridType.BattleBossNoRelic:
            case DungeonBattleGridType.EventBattleNormal:
            case DungeonBattleGridType.EventBattleElite:
            case DungeonBattleGridType.EventBattleSpecial:
            case DungeonBattleGridType.TreasureChest:
                return await DoBattleAsync(nm, info, current, userId, settings);
            case DungeonBattleGridType.BattleAndRelicReinforce:
                if (!await DoBattleAsync(nm, info, current, userId, settings)) return false;
                await ReinforceRelicAsync(nm, await GetInfo(nm), current, userId);
                return true;
            case DungeonBattleGridType.Recovery:
                await nm.SendRequest<ExecRecoveryRequest, ExecRecoveryResponse>(new ExecRecoveryRequest
                    { CurrentTermId = info.CurrentTermId, DungeonGridGuid = current.DungeonGridGuid, IsHealed = true });
                return true;
            case DungeonBattleGridType.Revival:
                await nm.SendRequest<ExecReviveRequest, ExecReviveResponse>(new ExecReviveRequest
                    { CurrentTermId = info.CurrentTermId, DungeonGridGuid = current.DungeonGridGuid, IsRevived = true });
                return true;
            case DungeonBattleGridType.RelicReinforce:
                await nm.SendRequest<ExecReinforceRelicRequest, ExecReinforceRelicResponse>(new ExecReinforceRelicRequest
                    { CurrentTermId = info.CurrentTermId, DungeonGridGuid = current.DungeonGridGuid });
                return true;
            case DungeonBattleGridType.Shop:
                await ShopAsync(nm, info, current, userId, settings);
                return true;
            default:
                _logger.LogWarning("Cave: unhandled grid type {Type} for user {UserId}", type, userId);
                return false;
        }
    }

    private async Task<bool> DoBattleAsync(NetworkManager nm, GetDungeonBattleInfoResponse info, DungeonBattleGrid current,
        long userId, GameConfig.DungeonBattleConfig settings)
    {
        // The Cave deck first, then the strongest living characters to fill 5 slots.
        var guids = new List<string>();
        var deck = nm.UserSyncData.UserDeckDtoInfos.FirstOrDefault(d => d.DeckUseContentType == DeckUseContentType.DungeonBattle);
        foreach (var guid in deck?.GetUserCharacterGuids() ?? new List<string>())
        {
            var c = info.UserDungeonBattleCharacterDtoInfos.FirstOrDefault(d => d.Guid == guid);
            if (c != null && c.CurrentHpPerMill > 0) guids.Add(guid);
        }

        guids.AddRange(info.UserDungeonBattleCharacterDtoInfos
            .Where(d => !guids.Contains(d.Guid) && d.CurrentHpPerMill > 0)
            .OrderByDescending(d => BattlePowerCalculatorUtil.GetUserCharacterBattlePower(nm, d.Guid))
            .Select(d => d.Guid)
            .Take(5 - guids.Count));

        if (guids.Count == 0)
        {
            var held = nm.UserSyncData.UserItemDtoInfo?.Where(d => d.ItemType == ItemType.DungeonRecoveryItem).Sum(d => d.ItemCount) ?? 0;
            if (CanUseRecoveryItem(info.UserDungeonDtoInfo.UseDungeonRecoveryItemCount, settings.MaxUseRecoveryItem, held))
            {
                await nm.SendRequest<UseRecoveryItemRequest, UseRecoveryItemResponse>(new UseRecoveryItemRequest { CurrentTermId = info.CurrentTermId });
                return true;
            }

            await _jobLogger.LogAsync(userId, Text.T("DungeonAllDown"));
            return false;
        }

        await nm.SendRequest<ExecBattleRequest, ExecBattleResponse>(new ExecBattleRequest
            { CurrentTermId = info.CurrentTermId, DungeonGridGuid = current.DungeonGridGuid, CharacterGuids = guids });
        await nm.SendRequest<FinishBattleRequest, FinishBattleResponse>(new FinishBattleRequest
            { DungeonGridGuid = current.DungeonGridGuid, CurrentTermId = info.CurrentTermId, VisitDungeonCount = 0 });
        return true;
    }

    /// <summary>A recovery item helps only while the per-term limit allows it and one is held (they can't be bought).</summary>
    internal static bool CanUseRecoveryItem(int usedThisTerm, int maxPerTerm, long held) => held > 0 && usedThisTerm < maxPerTerm;

    private async Task ShopAsync(NetworkManager nm, GetDungeonBattleInfoResponse info, DungeonBattleGrid current, long userId,
        GameConfig.DungeonBattleConfig settings)
    {
        var shop = info.UserDungeonBattleShopDtoInfos?.FirstOrDefault(d => d.GridGuid == current.DungeonGridGuid);
        foreach (var item in shop?.TradeShopItemList ?? new())
        {
            var wanted = settings.ShopTargetItems.Any(t => t.ItemType == item.GiveItem.ItemType && t.ItemId == item.GiveItem.ItemId && item.SalePercent >= t.MinDiscountPercent);
            if (!wanted) continue;
            try
            {
                await nm.SendRequest<ExecShopRequest, ExecShopResponse>(new ExecShopRequest
                    { CurrentTermId = info.CurrentTermId, DungeonGridGuid = current.DungeonGridGuid, TradeShopItemId = item.TradeShopItemId });
                await _jobLogger.LogAsync(userId, Text.T("DungeonBought", ItemUtil.GetItemName(item.GiveItem.ItemType, item.GiveItem.ItemId), item.GiveItem.ItemCount));
            }
            catch (NetworkManager.ApiErrorException e)
            {
                // Usually not enough currency; keep going with the rest of the run.
                await _jobLogger.LogAsync(userId, $"{ItemUtil.GetItemName(item.GiveItem.ItemType, item.GiveItem.ItemId)}: {Masters.TextResourceTable.GetErrorCodeMessage(e.ErrorCode)}");
            }
        }

        await nm.SendRequest<LeaveShopRequest, LeaveShopResponse>(new LeaveShopRequest
            { CurrentTermId = info.CurrentTermId, DungeonGridGuid = current.DungeonGridGuid });
    }

    private async Task JoinGuestAsync(NetworkManager nm, GetDungeonBattleInfoResponse info, DungeonBattleGrid next, long userId)
    {
        // GuestCharacterMap holds DungeonBattleGuest master ids; ExecGuest takes that id (not the character id).
        var offered = info.UserDungeonDtoInfo.GuestCharacterMap.TryGetValue(next.DungeonGridGuid, out var ids) ? ids : new List<long>();
        foreach (var guestId in GuestsByPower(offered, id => Masters.DungeonBattleGuestTable.GetById(id).CharacterId,
                     info.UserDungeonBattleGuestCharacterDtoInfos ?? new()))
        {
            var characterId = Masters.DungeonBattleGuestTable.GetById(guestId).CharacterId;
            try
            {
                await nm.SendRequest<ExecGuestRequest, ExecGuestResponse>(new ExecGuestRequest
                    { DungeonGridGuid = next.DungeonGridGuid, GuestMBId = guestId, CurrentTermId = info.CurrentTermId });
                await _jobLogger.LogAsync(userId, Text.T("DungeonGuestJoined",
                    Masters.TextResourceTable.Get(Masters.CharacterTable.GetById(characterId).NameKey)));
                return;
            }
            catch (NetworkManager.ApiErrorException e)
            {
                _logger.LogWarning("Cave: guest {GuestId} (character {CharacterId}) refused ({Error})", guestId, characterId, e.ErrorCode);
            }
        }
    }

    /// <summary>Offered guest master ids, strongest character first (power from the guest DTOs; unknown counts as 0).</summary>
    internal static IEnumerable<long> GuestsByPower(IEnumerable<long> offered, Func<long, long> characterOf,
        IEnumerable<UserDungeonBattleGuestCharacterDtoInfo> guests)
    {
        var power = guests.GroupBy(d => d.CharacterId).ToDictionary(g => g.Key, g => g.Max(d => d.BattlePower));
        return offered.OrderByDescending(id => power.GetValueOrDefault(characterOf(id)));
    }

    /// <summary>Upgrade a relic you hold whose upgraded form you don't have yet (first one that works).</summary>
    private async Task ReinforceRelicAsync(NetworkManager nm, GetDungeonBattleInfoResponse info, DungeonBattleGrid current, long userId)
    {
        var held = info.UserDungeonDtoInfo.RelicIds ?? new List<long>();
        foreach (var relicId in held)
        {
            var upgraded = Masters.DungeonBattleRelicTable.GetByReinforceFrom(relicId);
            if (upgraded == null || held.Contains(upgraded.Id)) continue;
            try
            {
                await nm.SendRequest<RewardBattleReinforceRelicRequest, RewardBattleReinforceRelicResponse>(new RewardBattleReinforceRelicRequest
                    { CurrentTermId = info.CurrentTermId, DungeonGridGuid = current.DungeonGridGuid, SelectedRelicId = relicId });
                return;
            }
            catch (NetworkManager.ApiErrorException e) when (e.ErrorCode == ErrorCode.DungeonBattleAlreadyHaveRelic)
            {
            }
        }
    }

    // ── path ─────────────────────────────────────────────────────────────────

    /// <summary>Battle power of the 5 strongest living characters (guests included).</summary>
    private static long TeamStrength(NetworkManager nm, GetDungeonBattleInfoResponse info)
    {
        var guests = (info.UserDungeonBattleGuestCharacterDtoInfos ?? new()).Where(g => g.Guid != null)
            .GroupBy(g => g.Guid).ToDictionary(g => g.Key, g => g.First().BattlePower);
        return info.UserDungeonBattleCharacterDtoInfos
            .Where(d => d.CurrentHpPerMill > 0)
            .Select(d => guests.TryGetValue(d.Guid, out var p) ? p : BattlePowerCalculatorUtil.GetUserCharacterBattlePower(nm, d.Guid))
            .OrderByDescending(p => p)
            .Take(5)
            .Sum();
    }

    internal static DungeonBattleGrid? NextOnBestPath(GetDungeonBattleInfoResponse info, DungeonBattleLayer layer, DungeonBattleGrid current,
        Dictionary<string, DungeonBattleGridMB> gridMbs, Dictionary<string, GetBattleGridDataResponse> gridData,
        Dictionary<int, List<DungeonBattleGrid>> bestPaths, GameConfig.DungeonBattleConfig settings, long strength)
    {
        var rows = layer.DungeonGrids.GroupBy(d => d.Y).OrderBy(d => d.Key).Select(d => d.OrderBy(x => x.X).ToArray()).ToArray();

        if (!bestPaths.TryGetValue(layer.LayerCount, out var best) || best.All(d => d.DungeonGridGuid != current.DungeonGridGuid))
        {
            var paths = new List<List<DungeonBattleGrid>>();
            Walk(current, new List<DungeonBattleGrid>());
            if (paths.Count == 0) return null;
            best = paths.OrderByDescending(p => Score(p)).First();
            bestPaths[layer.LayerCount] = best;

            void Walk(DungeonBattleGrid grid, List<DungeonBattleGrid> path)
            {
                path.Add(grid);
                if (grid.Y >= rows.Length - 1)
                    paths.Add(new List<DungeonBattleGrid>(path));
                else
                    foreach (var n in rows[grid.Y + 1].Where(n => IsAdjacent(grid, n))) Walk(n, path);
                path.RemoveAt(path.Count - 1);
            }
        }

        var index = best.FindIndex(d => d.DungeonGridGuid == current.DungeonGridGuid);
        return index < best.Count - 1 ? best[index + 1] : null;

        bool IsAdjacent(DungeonBattleGrid from, DungeonBattleGrid to) =>
            rows[from.Y].Length > rows[to.Y].Length
                ? to.X == from.X || to.X == from.X - 1
                : to.X == from.X || to.X == from.X + 1;

        DungeonBattleGridType TypeOf(DungeonBattleGrid g) => gridMbs[g.DungeonGridGuid].DungeonGridType;

        // Compared in order: least danger (the strongest fight above MaxEnemyRatio x our best 5; 0 when none), then like
        // the old version: event items, wanted shops, chests, battles, recovery, revival.
        (long, long, int, int, int, int, int) Score(List<DungeonBattleGrid> path) => (
            -path.Max(Danger),
            path.Sum(EventItems),
            path.Count(WantedShop),
            settings.PreferTreasureChest ? path.Count(g => TypeOf(g) == DungeonBattleGridType.TreasureChest) : 0,
            path.Count(g => gridMbs[g.DungeonGridGuid].IsBattleType()),
            path.Count(g => TypeOf(g) == DungeonBattleGridType.Recovery),
            path.Count(g => TypeOf(g) == DungeonBattleGridType.Revival));

        long Danger(DungeonBattleGrid g)
        {
            if (g.DungeonGridGuid == current.DungeonGridGuid || !gridMbs[g.DungeonGridGuid].IsBattleType()) return 0;
            var power = info.GridBattlePowerDict?.GetValueOrDefault(g.DungeonGridGuid) ?? 0;
            return strength > 0 && power > strength * MaxEnemyRatio ? power : 0;
        }

        long EventItems(DungeonBattleGrid g)
        {
            var t = TypeOf(g);
            if (t != DungeonBattleGridType.EventBattleNormal && t != DungeonBattleGridType.EventBattleElite && t != DungeonBattleGridType.EventBattleSpecial) return 0;
            return gridData.TryGetValue(g.DungeonGridGuid, out var data)
                ? data.NormalRewardItemList?.FirstOrDefault(x => x.ItemType == info.EventItemType && x.ItemId == info.EventItemId)?.ItemCount ?? 0
                : 0;
        }

        bool WantedShop(DungeonBattleGrid g)
        {
            if (TypeOf(g) != DungeonBattleGridType.Shop || settings.ShopTargetItems.Count == 0) return false;
            var shop = info.UserDungeonBattleShopDtoInfos?.FirstOrDefault(s => s.GridGuid == g.DungeonGridGuid);
            return shop?.TradeShopItemList?.Any(i => settings.ShopTargetItems.Any(t =>
                i.SalePercent >= t.MinDiscountPercent && i.GiveItem.ItemType == t.ItemType && i.GiveItem.ItemId == t.ItemId)) == true;
        }
    }
}
