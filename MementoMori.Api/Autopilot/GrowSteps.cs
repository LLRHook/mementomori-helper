using MementoMori.Api.Extensions;
using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Api.Utils;
using MementoMori.Ortega.Share.Data.ApiInterface.Equipment;
using MementoMori.Ortega.Share.Data.Equipment;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Master.Data;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Custom;
using MementoMori.Ortega.Common.Utils;
using static MementoMori.Api.Autopilot.AutopilotExtensions;
using CharacterApi = MementoMori.Ortega.Share.Data.ApiInterface.Character;
using LevelLinkApi = MementoMori.Ortega.Share.Data.ApiInterface.LevelLink;
using ItemApi = MementoMori.Ortega.Share.Data.ApiInterface.Item;

namespace MementoMori.Api.Autopilot;

/// <summary>
/// Level up: team mode levels step by step per LevelLinkMB; normal mode levels the lowest of the top 5
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoLevelUpHandler : IGameActionHandler
{
    private readonly GrowthTracker _tracker;
    private readonly PlayerSettingService _settings;
    private readonly JobLogger _log;
    public string ActionName => "Level up";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var data = nm.UserSyncData;
        var link = data.UserLevelLinkDtoInfo;
        if (link is {IsPartyMode: true})
        {
            // Team mode: addExp within the same level, levelUp across levels
            var before = $"{link.PartyLevel}.{link.PartySubLevel}";
            var table = LevelLinkTable.GetArray().OrderBy(d => d.Id).ToList();
            while (true)
            {
                link = nm.UserSyncData.UserLevelLinkDtoInfo;
                if (link.PartyLevel >= link.PartyMaxLevel && link.PartyMaxLevel > 0) break;
                var cur = table.FindIndex(d => d.PartyLevel == link.PartyLevel && d.PartySubLevel == link.PartySubLevel);
                if (cur < 0 || cur + 1 >= table.Count) break;
                var next = table[cur + 1];
                if (!nm.UserSyncData.CanAfford(next.RequiredLevelUpItems)) break;
                if (next.PartyLevel == link.PartyLevel)
                    await nm.SendRequest<LevelLinkApi.AddExpRequest, LevelLinkApi.AddExpResponse>(new LevelLinkApi.AddExpRequest());
                else
                    await nm.SendRequest<LevelLinkApi.LevelUpRequest, LevelLinkApi.LevelUpResponse>(new LevelLinkApi.LevelUpRequest());
            }

            link = nm.UserSyncData.UserLevelLinkDtoInfo;
            var after = $"{link.PartyLevel}.{link.PartySubLevel}";
            if (after != before) await _tracker.TrackAsync(userId, GrowthKind.LevelLink, $"Party level {before} → {after}");
            return;
        }

        // Normal mode: the level link level = the 5th highest level outside the link, so only characters whose rarity cap is above
        // it can raise it: level the lowest of the top 5 of those. Fewer than 5 → the link level is stuck at the cap (AutoPromoteBase fixes that)
        var start = data.UserCharacterDtoInfos.ToDictionary(d => d.Guid, d => d.Level);
        var linkBefore = link?.PartyLevel ?? 0;
        var skip = new HashSet<string>();
        var config = await _settings.GetSettingAsync<AutopilotConfig>(userId, AutopilotJob.SettingKey) ?? new();
        var ticketsLeft = config.UseRewardTickets ? 50 : 0; // use at most 50 per run
        int? capped = null; // set when fewer than 5 characters outside the link can pass the link level
        while (true)
        {
            data = nm.UserSyncData;
            var outside = data.UserCharacterDtoInfos.Where(d => !data.IsLevelLinkMember(d.Guid)).ToList();
            var able = LevelUpBase(outside, data.UserLevelLinkDtoInfo?.PartyLevel ?? 0);
            if (able.Count < Math.Min(5, outside.Count))
            {
                capped = able.Count;
                break;
            }

            var c = able.Where(d => !skip.Contains(d.Guid) && d.Level < LevelCaps.Of(d.RarityFlags)).MinBy(d => d.Level);
            if (c == null) break;
            // One request levels up until it "catches up with the second lowest" (as far as affordable)
            var cap = LevelCaps.Of(c.RarityFlags);
            var others = able.Where(d => d.Guid != c.Guid).ToList();
            var target = Math.Min(cap, Math.Max(c.Level + 1, others.Count > 0 ? others.Min(d => d.Level) : cap));
            var dest = c.Level;
            var spent = new Dictionary<(ItemType, long), long>();
            for (var lv = c.Level + 1; lv <= target; lv++)
            {
                var cost = CharacterLevelTable.GetArray().FirstOrDefault(d => d.Level == lv);
                if (cost == null) break;
                foreach (var i in cost.RequiredItemList) spent[(i.ItemType, i.ItemId)] = spent.GetValueOrDefault((i.ItemType, i.ItemId)) + i.ItemCount;
                if (spent.Any(kv => data.GetUserItemCount(kv.Key.Item1, kv.Key.Item2) < kv.Value)) break;
                dest = lv;
            }

            if (dest == c.Level)
            {
                // Next level materials are insufficient: top up with idle-reward items (gold/exp orbs/potential orbs, N hours), then recompute once topped up
                if (ticketsLeft > 0 && await UseRewardTicketAsync(nm, userId, CharacterLevelTable.GetArray().FirstOrDefault(d => d.Level == c.Level + 1)?.RequiredItemList))
                {
                    ticketsLeft--;
                    continue;
                }

                break;
            }

            try
            {
                await nm.SendRequest<CharacterApi.BulkLevelUpRequest, CharacterApi.BulkLevelUpResponse>(new CharacterApi.BulkLevelUpRequest {UserCharacterGuid = c.Guid, DestinationLevel = dest});
            }
            catch (Exception e)
            {
                // ponytail: the rarity cap is not computed exactly; skip this character on error
                await _log.LogAsync(userId, $"Level up {CharName(c.CharacterId)}: {e.Message}", "Warning");
                skip.Add(c.Guid);
            }
        }

        data = nm.UserSyncData;
        var changed = data.UserCharacterDtoInfos
            .Where(d => start.TryGetValue(d.Guid, out var lv) && d.Level > lv)
            .Select(d => $"{CharName(d.CharacterId)} {start[d.Guid]}→{d.Level}").ToList();
        if (changed.Count > 0) await _tracker.TrackAsync(userId, GrowthKind.Level, string.Join(", ", changed));
        var linkAfter = data.UserLevelLinkDtoInfo?.PartyLevel ?? 0;
        if (linkAfter > linkBefore) await _tracker.TrackAsync(userId, GrowthKind.LevelLink, $"Level Link {linkBefore} → {linkAfter}");
        if (changed.Count == 0)
            await _log.LogAsync(userId, capped != null && linkAfter > 0
                ? $"Level up: Level Link is capped at {linkAfter} until 5 characters outside the link can pass it ({capped} can)"
                : "Level up: not enough gold/potions");
    }

    /// <summary>The 5 highest characters outside the link whose rarity cap is above the party level: only they can raise it</summary>
    internal static List<UserCharacterDtoInfo> LevelUpBase(IEnumerable<UserCharacterDtoInfo> outsideLink, long partyLevel) =>
        outsideLink.Where(d => LevelCaps.Of(d.RarityFlags) > partyLevel).OrderByDescending(d => d.Level).Take(5).ToList();

    // Use whichever item covers the missing material, shortest first so little is left over; the growth set gives all three, so use it last.
    // The owner does not play by hand, so the 6/8/24-hour ones are used too once the short ones run out
    private static readonly Dictionary<(ItemType, long), QuestQuickTicketType[]> Tickets = new()
    {
        [(ItemType.Gold, 1)] = [QuestQuickTicketType.GoldHours1, QuestQuickTicketType.GoldHours2, QuestQuickTicketType.GoldHours6, QuestQuickTicketType.GoldHours8, QuestQuickTicketType.GoldHours24],
        [(ItemType.CharacterTrainingMaterial, 1)] = [QuestQuickTicketType.ExpHours1, QuestQuickTicketType.ExpHours2, QuestQuickTicketType.ExpHours6, QuestQuickTicketType.ExpHours8, QuestQuickTicketType.ExpHours24],
        [(ItemType.CharacterTrainingMaterial, 2)] = [QuestQuickTicketType.SeedHours1, QuestQuickTicketType.SeedHours2, QuestQuickTicketType.SeedHours6, QuestQuickTicketType.SeedHours8, QuestQuickTicketType.SeedHours24],
    };

    private static readonly QuestQuickTicketType[] Luxury =
        [QuestQuickTicketType.LuxuryHours1, QuestQuickTicketType.LuxuryHours2];

    /// <summary>Use up one item that covers the missing material; returns false if none is available</summary>
    private async Task<bool> UseRewardTicketAsync(NetworkManager nm, long userId, IEnumerable<UserItem>? cost)
    {
        if (cost == null) return false;
        var data = nm.UserSyncData;
        var missing = cost.Where(i => data.GetUserItemCount(i.ItemType, i.ItemId) < i.ItemCount).ToList();
        if (missing.Count == 0) return false;
        var candidates = missing.SelectMany(i => Tickets.GetValueOrDefault((i.ItemType, i.ItemId), [])).Concat(Luxury);
        var ticket = candidates.Cast<QuestQuickTicketType?>().FirstOrDefault(t => data.GetUserItemCount(ItemType.QuestQuickTicket, (long) t!) > 0);
        if (ticket == null) return false;
        try
        {
            await nm.SendRequest<ItemApi.UseAutoBattleRewardItemRequest, ItemApi.UseAutoBattleRewardItemResponse>(
                new ItemApi.UseAutoBattleRewardItemRequest {ItemType = ticket.Value, UseCount = 1});
            await _tracker.TrackAsync(userId, GrowthKind.Reward, $"Used {ItemUtil.GetItemName(ItemType.QuestQuickTicket, (long) ticket.Value)} to keep leveling");
            return true;
        }
        catch (Exception e)
        {
            await _log.LogAsync(userId, $"Use {ticket}: {e.Message}", "Warning");
            return false;
        }
    }
}

/// <summary>
/// Swap in the highest-power equippable gear for every slot of the main team (inheriting the reinforcement level)
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoEquipBestHandler : IGameActionHandler
{
    private readonly GrowthTracker _tracker;
    private readonly JobLogger _log;
    public string ActionName => "Equip best gear";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        foreach (var c in nm.UserSyncData.GetMainTeam())
        {
            var data = nm.UserSyncData;
            var job = CharacterTable.GetById(c.CharacterId).JobFlags;
            var level = data.GetEffectiveLevel(c);
            var changes = new List<EquipmentChangeInfo>();
            var descriptions = new List<string>();
            foreach (var (slot, current) in data.GetEquipmentBySlot(c.Guid))
            {
                var currentPower = current == null ? -1 : EquipmentTable.GetById(current.EquipmentId).PerformancePoint;
                bool Fits(EquipmentMB mb) => mb.SlotType == slot && (mb.EquippedJobFlags & job) != 0 && mb.EquipmentLv <= level && mb.PerformancePoint > currentPower;

                // In the inventory: unreinforced ones are stacked in item, reinforced ones are ownerless EquipmentDtoInfo
                var bestItem = data.UserItemDtoInfo
                    .Where(d => d.ItemType == ItemType.Equipment && d.ItemCount > 0)
                    .Select(d => EquipmentTable.GetById(d.ItemId)).Where(mb => mb != null && Fits(mb))
                    .MaxBy(mb => mb.PerformancePoint);
                var bestDto = data.UserEquipmentDtoInfos
                    .Where(d => string.IsNullOrEmpty(d.CharacterGuid))
                    .Select(d => (dto: d, mb: EquipmentTable.GetById(d.EquipmentId))).Where(x => x.mb != null && Fits(x.mb))
                    .OrderByDescending(x => x.mb.PerformancePoint).FirstOrDefault();
                if (bestItem == null && bestDto.dto == null) continue;

                var useDto = bestDto.dto != null && (bestItem == null || bestDto.mb.PerformancePoint >= bestItem.PerformancePoint);
                var mb = useDto ? bestDto.mb : bestItem!;
                changes.Add(new EquipmentChangeInfo
                {
                    EquipmentGuid = useDto ? bestDto.dto.Guid : null,
                    EquipmentId = mb.Id,
                    EquipmentSlotType = slot,
                    // Only inherit if the new equipment has not been reinforced, to avoid overwriting
                    IsInherit = current != null && (!useDto || bestDto.dto.ReinforcementLv == 0),
                    // null = inherit everything (selective inheritance needs to be unlocked first, otherwise 232061)
                    EquipmentInheritanceTypeList = null
                });
                descriptions.Add(current == null ? $"{slot}: {EquipName(mb.Id)}" : $"{slot}: {EquipName(current.EquipmentId)} → {EquipName(mb.Id)}");
            }

            if (changes.Count == 0) continue;
            try
            {
                await nm.SendRequest<ChangeEquipmentRequest, ChangeEquipmentResponse>(new ChangeEquipmentRequest
                {
                    UserCharacterGuid = c.Guid, EquipmentChangeInfos = changes
                });
                await _tracker.TrackAsync(userId, GrowthKind.Equip, $"{CharName(c.CharacterId)} — {string.Join("; ", descriptions)}");
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Equip {CharName(c.CharacterId)}: {e.Message}", "Warning");
            }
        }
    }
}

/// <summary>
/// Main-team equipment takes turns getting +1 until out of gold/materials (the equipment level is the reinforcement cap)
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoReinforceTeamHandler : IGameActionHandler
{
    private readonly GrowthTracker _tracker;
    public string ActionName => "Reinforce team gear";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var team = nm.UserSyncData.GetMainTeam().ToDictionary(c => c.Guid, c => c.CharacterId);
        bool OnTeam(UserEquipmentDtoInfo d) => team.ContainsKey(d.CharacterGuid ?? "");
        var start = nm.UserSyncData.UserEquipmentDtoInfos.Where(OnTeam).ToDictionary(d => d.Guid, d => d.ReinforcementLv);
        while (true)
        {
            var e = nm.UserSyncData.UserEquipmentDtoInfos
                .Where(d => OnTeam(d) && EquipmentTable.GetById(d.EquipmentId).EquipmentLv > d.ReinforcementLv)
                .MinBy(d => d.ReinforcementLv);
            if (e == null) break;
            var mat = EquipmentReinforcementMaterialTable.GetArray().FirstOrDefault(d => d.ReinforcementLevel == e.ReinforcementLv + 1);
            if (mat == null) break;
            var cost = EquipmentTable.GetById(e.EquipmentId).SlotType == EquipmentSlotType.Weapon ? mat.WeaponRequiredItemList : mat.OthersRequiredItemList;
            if (!nm.UserSyncData.CanAfford(cost)) break;
            await nm.SendRequest<ReinforcementRequest, ReinforcementResponse>(new ReinforcementRequest {EquipmentGuid = e.Guid, NumberOfTimes = 1});
        }

        var perChar = nm.UserSyncData.UserEquipmentDtoInfos
            .Where(d => OnTeam(d) && start.TryGetValue(d.Guid, out var lv) && d.ReinforcementLv > lv)
            .GroupBy(d => d.CharacterGuid)
            .Select(g => $"{CharName(team[g.Key])}: " + string.Join(", ", g.Select(d => $"{EquipmentTable.GetById(d.EquipmentId).SlotType} +{start[d.Guid]}→+{d.ReinforcementLv}")))
            .ToList();
        if (perChar.Count > 0) await _tracker.TrackAsync(context.AccountInfo.UserId, GrowthKind.Reinforce, string.Join(" | ", perChar));
    }
}

/// <summary>
/// Runes: upgrade main-stat sockets, then combine low-level inventory runes and fill empty sockets.
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoSphereHandler : IGameActionHandler
{
    // ponytail: merging only costs gold (Lv1-5); below this amount of gold, do not merge, and keep the gold for leveling up
    private const long ComposeGoldReserve = 1_000_000;

    private readonly GrowthTracker _tracker;
    private readonly JobLogger _log;
    public string ActionName => "Socket runes";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        if (!await UpgradeMainStatRunesAsync(context)) return;

        var team = nm.UserSyncData.GetMainTeam().ToDictionary(c => c.Guid, c => c.CharacterId);
        long Gold() => nm.UserSyncData.GetUserItemCount(ItemType.Gold, 1);
        List<(long id, long count)> Owned() => nm.UserSyncData.UserItemDtoInfo
            .Where(d => d.ItemType == ItemType.Sphere && d.ItemCount > 0)
            .Select(d => (d.ItemId, d.ItemCount)).ToList();

        var cats = Owned().Where(s => s.count >= 2 && SphereTable.GetById(s.id).Lv <= 5)
            .Select(s => SphereTable.GetById(s.id).CategoryId).Distinct().ToList();
        if (cats.Count > 0 && Gold() >= ComposeGoldReserve)
        {
            try
            {
                var resp = await nm.SendRequest<ComposeManySphereRequest, ComposeManySphereResponse>(new ComposeManySphereRequest {CategoryIdList = cats});
                if (resp.IsSucceeded)
                    await _tracker.TrackAsync(userId, GrowthKind.Equip, "[Rune] Combined: " + string.Join(", ", resp.ResultItemList.Select(i => $"{TextResourceTable.Get(SphereTable.GetById(i.ItemId).NameKey)} ×{i.ItemCount}")));
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Rune combine: {e.Message}", "Warning");
            }
        }

        var placed = new List<string>();
        foreach (var eq in nm.UserSyncData.UserEquipmentDtoInfos.Where(d => team.ContainsKey(d.CharacterGuid ?? "")).ToList())
        {
            if (Owned().Count == 0) break;
            var mb = EquipmentTable.GetById(eq.EquipmentId);
            var who = $"{CharName(team[eq.CharacterGuid])} {mb.SlotType}";
            if (eq.SphereUnlockedCount == 0)
            {
                if (mb.GoldRequiredToOpeningFirstSphereSlot <= 0 || Gold() < mb.GoldRequiredToOpeningFirstSphereSlot) continue;
                try
                {
                    await nm.SendRequest<UnlockSphereSlotRequest, UnlockSphereSlotResponse>(new UnlockSphereSlotRequest {EquipmentGuid = eq.Guid, UnlockCount = 1});
                }
                catch (Exception e)
                {
                    await _log.LogAsync(userId, $"Rune slot {who}: {e.Message}", "Warning");
                    continue;
                }
            }

            var current = nm.UserSyncData.UserEquipmentDtoInfos.First(d => d.Guid == eq.Guid);
            var slots = new[] {current.SphereId1, current.SphereId2, current.SphereId3, current.SphereId4};
            var used = slots.Where(id => id > 0).Select(id => SphereTable.GetById(id).CategoryId).ToHashSet();
            var pool = Owned().SelectMany(s => Enumerable.Repeat(s.id, (int) Math.Min(s.count, 4))).ToList();
            var added = new List<string>();
            // Attack runes can only go into weapon/accessory/gloves, defense runes only into helmet/armor/boots (ErrorCode 232001)
            var attackSlot = IsAttackSlot(mb.SlotType);
            for (var i = 0; i < current.SphereUnlockedCount && i < 4; i++)
            {
                if (slots[i] > 0) continue;
                var best = pool.Where(id => !used.Contains(SphereTable.GetById(id).CategoryId) && SphereTable.GetById(id).IsAttackType == attackSlot)
                    .OrderByDescending(id => SphereTable.GetById(id).Lv).FirstOrDefault();
                if (best == 0) break;
                slots[i] = best;
                pool.Remove(best);
                used.Add(SphereTable.GetById(best).CategoryId);
                added.Add($"{who}: {TextResourceTable.Get(SphereTable.GetById(best).NameKey)}");
            }

            if (added.Count == 0) continue;
            try
            {
                await nm.SendRequest<ChangeSphereRequest, ChangeSphereResponse>(SocketRunesRequest(eq.Guid, slots));
                placed.AddRange(added);
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Rune equip {who}: {e.Message}", "Warning");
            }
        }

        if (placed.Count > 0) await _tracker.TrackAsync(userId, GrowthKind.Equip, "[Rune] " + string.Join(" | ", placed));
    }
}

/// <summary>
/// Fill the empty level link slots (main team first, then higher rarity), leaving the top 5 base characters alone
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoFillLevelLinkHandler : IGameActionHandler
{
    private readonly GrowthTracker _tracker;
    private readonly TierListService _tiers;
    private readonly PlayerSettingService _settings;
    private readonly JobLogger _log;
    public string ActionName => "Fill Level Link";

    /// <summary>
    /// Slots (numbered from 0) that are empty and off cooldown. Slots on cooldown cannot be filled, so skip them to avoid
    /// an error every time; UnavailableTime is on the server's clock (see <see cref="TimeManager.ServerStampToUtcMs(long, TimeSpan)"/>).
    /// </summary>
    internal static List<int> FreeCells(int memberMaxCount, IEnumerable<UserLevelLinkMemberDtoInfo> members, long nowUtcMs, TimeSpan diffFromUtc) =>
        Enumerable.Range(0, memberMaxCount)
            .Where(n => !members.Any(m => m.CellNo == n && (!string.IsNullOrEmpty(m.UserCharacterGuid)
                                                            || TimeManager.ServerStampToUtcMs(m.UnavailableTime, diffFromUtc) > nowUtcMs)))
            .ToList();

    internal static List<UserCharacterDtoInfo> LinkCandidates(IReadOnlyList<UserCharacterDtoInfo> chars, ISet<string> baseFive,
        ISet<long> linkedIds, ISet<long> wanted, ISet<string> team, ISet<string> reserved, IReadOnlyDictionary<string, int> gear,
        long partyLevel)
    {
        var baseIds = chars.Where(c => baseFive.Contains(c.Guid)).Select(c => c.CharacterId).ToHashSet();
        (CharacterRarityFlags Rarity, int Gear, long Level) Strength(UserCharacterDtoInfo c) =>
            (c.RarityFlags, gear.GetValueOrDefault(c.Guid), c.Level);
        var reservedBest = chars.Where(c => reserved.Contains(c.Guid)).GroupBy(c => c.CharacterId)
            .ToDictionary(g => g.Key, g => g.Max(Strength));

        return chars.Where(c => !baseIds.Contains(c.CharacterId) && !linkedIds.Contains(c.CharacterId)
                && !reserved.Contains(c.Guid)
                && (!reservedBest.TryGetValue(c.CharacterId, out var best) || Strength(c).CompareTo(best) >= 0)
                && c.Level < partyLevel)
            .GroupBy(c => c.CharacterId)
            .Select(g => g.MaxBy(Strength)!)
            .OrderByDescending(c => wanted.Contains(c.CharacterId)).ThenByDescending(c => team.Contains(c.Guid))
            .ThenByDescending(c => c.RarityFlags).ThenByDescending(c => c.Level).ToList();
    }

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var data = nm.UserSyncData;
        var link = data.UserLevelLinkDtoInfo;
        if (link == null) return;
        var members = data.UserLevelLinkMemberDtoInfos ?? new();
        var baseFive = LevelCaps.BaseFive(data.UserCharacterDtoInfos.Where(d => !data.IsLevelLinkMember(d.Guid))).Select(d => d.Guid).ToHashSet();
        var team = data.GetMainTeam().Select(d => d.Guid).ToHashSet();
        var wanted = _tiers.GetWantedTeam(data).Select(d => d.CharacterId).ToHashSet();
        var linkedIds = members.Where(m => !string.IsNullOrEmpty(m.UserCharacterGuid)).Select(m => m.CharacterId).ToHashSet();
        var config = await _settings.GetSettingAsync<AutopilotConfig>(userId, AutopilotJob.SettingKey) ?? new();
        var fodder = new SsrFodder(data.UserCharacterDtoInfos, RankUpProtection.For(data, _tiers), CharacterElement, _tiers.Score,
            CharacterBaseRarity, config.RankUpWithFodder);
        var candidates = LinkCandidates(data.UserCharacterDtoInfos, baseFive, linkedIds, wanted, team, fodder.Reserved,
            data.GetGearCounts(), link.PartyLevel);
        var freeCells = FreeCells(link.MemberMaxCount, members, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), context.TimeManager.DiffFromUtc);

        // Someone in the ideal team cannot enter the link (link is full) → remove the weakest character in the link who is not in the ideal team/main team; the slot needs to cool down, so they get placed in a later run
        var emptyCells = link.MemberMaxCount - members.Count(m => !string.IsNullOrEmpty(m.UserCharacterGuid));
        var waiting = candidates.Count(c => wanted.Contains(c.CharacterId)) - emptyCells;
        if (waiting > 0)
        {
            var victims = members.Where(m => !string.IsNullOrEmpty(m.UserCharacterGuid) && !wanted.Contains(m.CharacterId) && !team.Contains(m.UserCharacterGuid))
                .OrderBy(m => _tiers.Score(m.CharacterId)).Take(waiting).ToList();
            foreach (var m in victims)
            {
                try
                {
                    await nm.SendRequest<LevelLinkApi.UnSetMemberRequest, LevelLinkApi.UnSetMemberResponse>(new LevelLinkApi.UnSetMemberRequest {LevelLinkCellNo = m.CellNo});
                    await _tracker.TrackAsync(userId, GrowthKind.LevelLink, $"{CharName(m.CharacterId)} left Level Link (slot {m.CellNo}) to make room for a stronger character");
                }
                catch (Exception e)
                {
                    await _log.LogAsync(userId, $"Level Link remove slot {m.CellNo}: {e.Message}", "Warning");
                }
            }
        }
        foreach (var (cell, c) in freeCells.Zip(candidates))
        {
            try
            {
                await nm.SendRequest<LevelLinkApi.SetMemberRequest, LevelLinkApi.SetMemberResponse>(new LevelLinkApi.SetMemberRequest {LevelLinkCellNo = cell, UserCharacterGuid = c.Guid});
                await _tracker.TrackAsync(userId, GrowthKind.LevelLink, $"{CharName(c.CharacterId)} joined Level Link (slot {cell})");
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Level Link slot {cell}: {e.Message}", "Warning"); // slots on cooldown raise an error, skip
            }
        }
    }
}
