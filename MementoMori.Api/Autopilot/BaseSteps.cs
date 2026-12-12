using MementoMori.Api.Extensions;
using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using static MementoMori.Api.Autopilot.AutopilotExtensions;
using CharacterApi = MementoMori.Ortega.Share.Data.ApiInterface.Character;
using LevelLinkApi = MementoMori.Ortega.Share.Data.ApiInterface.LevelLink;

namespace MementoMori.Api.Autopilot;

/// <summary>
/// Level caps by rarity. The Level Link level is the 5th highest level among characters outside the link (the base five),
/// so it can only pass 100 once five characters outside the link are SR+ (cap 120) or better.
/// </summary>
public static class LevelCaps
{
    public static long Of(CharacterRarityFlags rarity) => OrtegaConst.Character.MaxCharacterLevel.GetValueOrDefault(rarity, 240);

    /// <summary>The base five as they count for the party level: highest level first, higher cap first on ties</summary>
    public static List<UserCharacterDtoInfo> BaseFive(IEnumerable<UserCharacterDtoInfo> outsideLink) => BaseFive(outsideLink, null);

    internal static List<UserCharacterDtoInfo> BaseFive(IEnumerable<UserCharacterDtoInfo> outsideLink, Func<UserCharacterDtoInfo, int>? promotability) =>
        outsideLink.OrderByDescending(c => c.Level).ThenByDescending(c => Of(c.RarityFlags))
            .ThenByDescending(c => promotability?.Invoke(c) ?? 0).Take(5).ToList();

    /// <summary>Gold/potions to take a character from one level to another</summary>
    public static List<UserItem> Cost(long from, long to)
    {
        var sum = new Dictionary<(ItemType, long), long>();
        foreach (var row in CharacterLevelTable.GetArray().Where(r => r.Level > from && r.Level <= to))
        foreach (var i in row.RequiredItemList.Where(i => i.ItemCount > 0))
            sum[(i.ItemType, i.ItemId)] = sum.GetValueOrDefault((i.ItemType, i.ItemId)) + i.ItemCount;
        return sum.Select(kv => new UserItem {ItemType = kv.Key.Item1, ItemId = kv.Key.Item2, ItemCount = kv.Value}).ToList();
    }
}

public record BaseSwap(UserCharacterDtoInfo Out, UserCharacterDtoInfo In);

/// <summary>
/// Replace base-five characters that are stuck at their level cap (N/R/R+/SR stop at 100) with characters that can go higher:
/// level the newcomer to the party level, then reset the old one (50 diamonds) to get its materials back for the next swap.
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoPromoteBaseHandler : IBudgetedActionHandler
{
    private const int MaxResets = 5;
    private const int MaxDailyResetAttempts = 20;
    private const long FreeDiamondReserve = 3_000;

    private readonly GrowthTracker _tracker;
    private readonly TierListService _tiers;
    private readonly PlayerSettingService _settings;
    private readonly JobLogger _log;
    public string ActionName => "Promote base";

    /// <summary>
    /// Weakest-capped base member out, best available character in. Characters in the Level Link only leave it when that
    /// completes five characters able to pass the party level: until then the swap gains nothing and costs a 24 h slot cooldown.
    /// </summary>
    internal static List<BaseSwap> Plan(IReadOnlyList<UserCharacterDtoInfo> chars, ISet<string> linked, long partyLevel,
        Func<UserCharacterDtoInfo, int>? promotability = null)
    {
        var baseFive = LevelCaps.BaseFive(chars.Where(c => !linked.Contains(c.Guid)), promotability);
        if (baseFive.Count < 5) return new();
        var weak = baseFive.AsEnumerable().Reverse().Where(c => LevelCaps.Of(c.RarityFlags) <= partyLevel).ToList();
        if (weak.Count == 0) return new();
        var baseGuids = baseFive.Select(c => c.Guid).ToHashSet();
        var strongIds = baseFive.Where(c => LevelCaps.Of(c.RarityFlags) > partyLevel).Select(c => c.CharacterId).ToHashSet();
        var candidates = chars.Where(c => !baseGuids.Contains(c.Guid) && !strongIds.Contains(c.CharacterId) && LevelCaps.Of(c.RarityFlags) > partyLevel)
            .GroupBy(c => c.CharacterId)
            .Select(g => g.OrderByDescending(c => c.RarityFlags).ThenBy(c => linked.Contains(c.Guid)).ThenByDescending(c => c.Level).First())
            .OrderByDescending(c => LevelCaps.Of(c.RarityFlags)).ThenBy(c => linked.Contains(c.Guid)).ThenByDescending(c => c.Level)
            .ToList();
        if (baseFive.Count - weak.Count + candidates.Count < 5)
            candidates = candidates.Where(c => !linked.Contains(c.Guid)).ToList();
        return weak.Zip(candidates, (o, i) => new BaseSwap(o, i)).ToList();
    }

    public Task ExecuteAsync(AccountContext context) => ExecuteAsync(context, new());

    Task IBudgetedActionHandler.ExecuteAsync(AccountContext context, ActionRunBudget budget) => ExecuteAsync(context, budget);

    internal async Task ExecuteAsync(AccountContext context, ActionRunBudget budget)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var link = nm.UserSyncData.UserLevelLinkDtoInfo;
        if (link == null || link.IsPartyMode) return;
        var party = link.PartyLevel;
        var data = nm.UserSyncData;
        var members = data.UserLevelLinkMemberDtoInfos ?? new();
        var linked = members.Where(m => !string.IsNullOrEmpty(m.UserCharacterGuid)).Select(m => m.UserCharacterGuid).ToHashSet();
        var considered = new HashSet<string>();
        var config = await _settings.GetSettingAsync<AutopilotConfig>(userId, AutopilotJob.SettingKey) ?? new();
        var fodder = new SsrFodder(data.UserCharacterDtoInfos, RankUpProtection.For(data, _tiers),
            CharacterElement, _tiers.Score, CharacterBaseRarity, config.RankUpWithFodder);
        int Promotability(UserCharacterDtoInfo copy) => fodder.Promotability(copy, config.RankUpWithFodder);

        foreach (var (old, add) in Plan(data.UserCharacterDtoInfos, linked, party, Promotability))
        {
            data = nm.UserSyncData;
            var wasInBase = LevelCaps.BaseFive(data.UserCharacterDtoInfos.Where(c => !data.IsLevelLinkMember(c.Guid)), Promotability).Any(c => c.Guid == old.Guid);
            var cost = LevelCaps.Cost(add.Level, party);
            if (!data.CanAfford(cost))
            {
                await _log.LogAsync(userId, $"Promote base: {CharName(add.CharacterId)} {add.RarityFlags} waits for materials to reach Lv {party} ("
                                            + string.Join(", ", cost.Select(i => $"{i.ItemType} {i.ItemCount:N0}")) + ")");
                break;
            }

            try
            {
                var cell = members.FirstOrDefault(m => m.UserCharacterGuid == add.Guid)?.CellNo;
                if (cell != null)
                    await nm.SendRequest<LevelLinkApi.UnSetMemberRequest, LevelLinkApi.UnSetMemberResponse>(new LevelLinkApi.UnSetMemberRequest {LevelLinkCellNo = cell.Value});
                if (add.Level < party)
                    await nm.SendRequest<CharacterApi.BulkLevelUpRequest, CharacterApi.BulkLevelUpResponse>(
                        new CharacterApi.BulkLevelUpRequest {UserCharacterGuid = add.Guid, DestinationLevel = (int) party});
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Promote base: {CharName(add.CharacterId)}: {e.Message}", "Warning");
                break;
            }

            var after = nm.UserSyncData;
            var outsideAfter = after.UserCharacterDtoInfos.Where(c => !after.IsLevelLinkMember(c.Guid)).ToList();
            var nowBase = LevelCaps.BaseFive(outsideAfter, Promotability);
            if (!nowBase.Any(c => c.Guid == add.Guid)) continue;
            var promoted = $"Base: {CharName(add.CharacterId)} {add.RarityFlags} (cap {LevelCaps.Of(add.RarityFlags)})";
            if (wasInBase && !nowBase.Any(c => c.Guid == old.Guid))
            {
                considered.Add(old.Guid);
                var refund = await ResetAsync(context, old, party, config, budget);
                promoted += $" replaced {CharName(old.CharacterId)} {old.RarityFlags} (cap {LevelCaps.Of(old.RarityFlags)}){refund}";
            }
            await _tracker.TrackAsync(userId, GrowthKind.LevelLink, promoted);
        }

        // Levels stranded outside the base (pushed out by level-ups rather than a swap): their materials are worth more back
        data = nm.UserSyncData;
        var outside = data.UserCharacterDtoInfos.Where(c => !data.IsLevelLinkMember(c.Guid)).ToList();
        foreach (var c in Stranded(outside, data.UserLevelLinkDtoInfo?.PartyLevel ?? party, Promotability))
        {
            if (!considered.Add(c.Guid)) continue;
            var refund = await ResetAsync(context, c, party, config, budget);
            if (refund.StartsWith("; ")) await _tracker.TrackAsync(userId, GrowthKind.LevelLink, $"Level reset {CharName(c.CharacterId)} {c.RarityFlags} Lv {c.Level}{refund}");
        }
    }

    /// <summary>Levelled characters outside the base five that cannot pass the party level.</summary>
    internal static List<UserCharacterDtoInfo> Stranded(IReadOnlyList<UserCharacterDtoInfo> outsideLink, long partyLevel,
        Func<UserCharacterDtoInfo, int>? promotability = null)
    {
        var baseFive = LevelCaps.BaseFive(outsideLink, promotability).Select(c => c.Guid).ToHashSet();
        return outsideLink.Where(c => c.Level > 1 && !baseFive.Contains(c.Guid) && LevelCaps.Of(c.RarityFlags) <= partyLevel).ToList();
    }

    internal static bool CanReset(IReadOnlyList<UserCharacterDtoInfo> outsideLink, string guid, long partyLevel,
        Func<UserCharacterDtoInfo, int>? promotability = null)
    {
        var baseFive = LevelCaps.BaseFive(outsideLink, promotability);
        return baseFive.Count == 5 && baseFive.All(c => c.Guid != guid && c.Level >= partyLevel);
    }

    private async Task<string> ResetAsync(AccountContext context, UserCharacterDtoInfo old, long party, AutopilotConfig config, ActionRunBudget budget)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        string? reasonToLog = null;
        long freeBefore = 0;
        var price = OrtegaConst.Character.ResetLevelRequiredCurrency;

        string? SkipReason(UserSyncData data)
        {
            if (budget.IsStopped) return "an earlier reset could not be confirmed";
            if (budget.Attempts >= MaxResets) return $"this job reached the {MaxResets}-reset limit";
            if (!context.TimeManager.HasServerClock) return "the server clock is unavailable";
            var outside = data.UserCharacterDtoInfos.Where(c => !data.IsLevelLinkMember(c.Guid)).ToList();
            var keep = data.GetMainTeam().Concat(_tiers.GetWantedTeam(data)).Select(c => c.Guid)
                .Concat(data.GetSavedDeckGuids()).ToHashSet();
            if (keep.Contains(old.Guid)) return "the copy is in a saved deck or protected team";
            if (!outside.Any(c => c.Guid == old.Guid && c.Level > 1)) return "the copy is linked, missing, or already level 1";

            var fodder = new SsrFodder(data.UserCharacterDtoInfos, RankUpProtection.For(data, _tiers), CharacterElement, _tiers.Score,
                CharacterBaseRarity, config.RankUpWithFodder);
            if (!CanReset(outside, old.Guid, Math.Max(party, data.UserLevelLinkDtoInfo?.PartyLevel ?? party),
                    c => fodder.Promotability(c, config.RankUpWithFodder)))
                return "the base five still need the copy or cannot sustain the party level";

            if (data.GetUserItemCount(ItemType.CurrencyPaid) > 0) return "the account holds paid diamonds";
            freeBefore = data.GetUserItemCount(ItemType.CurrencyFree);
            return freeBefore < FreeDiamondReserve + price ? $"the reset would leave fewer than {FreeDiamondReserve:N0} free diamonds" : null;
        }

        try
        {
            var request = new CharacterApi.ResetLevelRequest {UserCharacterGuid = old.Guid};
            var response = await nm.SendRequestIfAsync<CharacterApi.ResetLevelRequest, CharacterApi.ResetLevelResponse>(
                request, async data =>
                {
                    var reason = SkipReason(data);
                    if (reason == null)
                    {
                        var dayStart = context.TimeManager.ServerDayStart;
                        if (!await _settings.TryReserveLevelResetAsync(userId, dayStart, MaxDailyResetAttempts))
                            reason = $"the server day reached the {MaxDailyResetAttempts}-reset limit";
                        else if (dayStart != context.TimeManager.ServerDayStart)
                            reason = "the server day changed before the request";
                    }

                    if (reason == null)
                    {
                        context.LevelResetSkipReasons.Remove(old.Guid);
                        return budget.TryTake(MaxResets);
                    }

                    if (context.LevelResetSkipReasons.GetValueOrDefault(old.Guid) != reason)
                    {
                        context.LevelResetSkipReasons[old.Guid] = reason;
                        reasonToLog = reason;
                    }
                    return false;
                }, _ =>
                {
                    if (nm.UserSyncData.GetUserItemCount(ItemType.CurrencyFree) > freeBefore - price)
                        budget.Stop();
                });
            if (response == null)
            {
                if (reasonToLog != null)
                    await _log.LogAsync(userId, $"Promote base: skipped reset for {CharName(old.CharacterId)} ({reasonToLog})");
                return "";
            }
            if (budget.IsStopped)
                await _log.LogAsync(userId, $"Promote base: free-diamond debit for {CharName(old.CharacterId)} was not confirmed", "Warning");

            var back = (response.ReturnItemList ?? new()).Where(i => i.ItemCount > 0).Select(i => $"{i.ItemType} {i.ItemCount:N0}");
            return $"; level reset returned {string.Join(", ", back)}";
        }
        catch (Exception e) when (e is not NetworkManager.ApiErrorException {ErrorCode: ErrorCode.CommonNoSession})
        {
            budget.Stop();
            await _log.LogAsync(userId, $"Promote base: level reset {CharName(old.CharacterId)}: {e.Message}", "Warning");
            return " (level reset failed)";
        }
    }

}

/// <summary>Raise each Arcana (character collection) as soon as its characters reach the required rarity: free stats</summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoArcanaHandler : IGameActionHandler
{
    private readonly GrowthTracker _tracker;
    private readonly JobLogger _log;
    public string ActionName => "Claim Arcana";

    internal static List<long> Claimable(IEnumerable<CharacterCollectionMB> collections, IReadOnlyList<CharacterCollectionLevelMB> levels,
        IReadOnlyDictionary<long, int> current, IReadOnlyDictionary<long, CharacterRarityFlags> bestRarity, long partyLevel) =>
        collections.Where(c => partyLevel >= c.RequiredPartyLv)
            .Where(c => levels.FirstOrDefault(l => l.CollectionId == c.Id && l.CollectionLevel == current.GetValueOrDefault(c.Id) + 1) is { } next
                        && c.RequiredCharacterIds.All(id => bestRarity.GetValueOrDefault(id) >= next.CharacterRarityFlags))
            .Select(c => c.Id).ToList();

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var levels = CharacterCollectionLevelTable.GetArray().ToList();
        var failed = new HashSet<long>();
        for (var round = 0; round < 50; round++)
        {
            var data = nm.UserSyncData;
            var best = new Dictionary<long, CharacterRarityFlags>();
            foreach (var b in data.UserCharacterBookDtoInfos ?? new()) best[b.CharacterId] = b.MaxCharacterRarityFlags;
            foreach (var c in data.UserCharacterDtoInfos)
                if (c.RarityFlags > best.GetValueOrDefault(c.CharacterId)) best[c.CharacterId] = c.RarityFlags;
            var current = (data.UserCharacterCollectionDtoInfos ?? new()).ToDictionary(c => c.CharacterCollectionId, c => c.CollectionLevel);
            var id = Claimable(CharacterCollectionTable.GetArray(), levels, current, best, data.UserLevelLinkDtoInfo?.PartyLevel ?? 0)
                .FirstOrDefault(i => !failed.Contains(i));
            if (id == 0) break;
            var name = CharacterCollectionTable.GetById(id) is { } col ? string.Join(", ", col.RequiredCharacterIds.Select(CharName)) : id.ToString();
            try
            {
                var r = await nm.SendRequest<CharacterApi.CollectionRequest, CharacterApi.CollectionResponse>(new CharacterApi.CollectionRequest {CharacterCollectionId = id});
                await _tracker.TrackAsync(userId, GrowthKind.Reward, $"Arcana {id} ({name}) → Lv {r.CollectionLevel}");
            }
            catch (Exception e)
            {
                failed.Add(id);
                await _log.LogAsync(userId, $"Arcana {id} ({name}): {e.Message}", "Warning");
            }
        }
    }
}

/// <summary>Turn character fragments (cave and event shops) into copies: 60 make an SR, which the rank-up step can merge</summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoUnlockCharacterHandler : IGameActionHandler
{
    private readonly GrowthTracker _tracker;
    private readonly JobLogger _log;
    public string ActionName => "Unlock characters";

    /// <summary>(character id, copies) for each fragment stack that makes at least one SR copy</summary>
    internal static List<(long CharacterId, int Copies)> Unlockable(IEnumerable<(long CharacterId, long Count, CharacterRarityFlags Rarity)> fragments) =>
        fragments.Where(f => f.Rarity == CharacterRarityFlags.SR)
            .Select(f => (f.CharacterId, Copies: (int) (f.Count / OrtegaConst.CharacterShardReversion.SRCharacterReturnItemCountDict[CharacterRarityFlags.SR])))
            .Where(f => f.Copies > 0).ToList();

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var fragments = (nm.UserSyncData.UserItemDtoInfo ?? new()).Where(i => i.ItemType == ItemType.CharacterFragment && i.ItemCount > 0)
            .Select(i => (i.ItemId, i.ItemCount, CharacterTable.GetById(i.ItemId)?.RarityFlags ?? CharacterRarityFlags.None));
        foreach (var (id, copies) in Unlockable(fragments))
        {
            try
            {
                await nm.SendRequest<CharacterApi.UnlockCharacterRequest, CharacterApi.UnlockCharacterResponse>(new CharacterApi.UnlockCharacterRequest {CharacterId = id, Count = copies});
                await _tracker.TrackAsync(userId, GrowthKind.RankUp, $"{CharName(id)}: fragments → {copies} SR cop{(copies == 1 ? "y" : "ies")}");
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Unlock {CharName(id)} from fragments: {e.Message}", "Warning");
            }
        }
    }
}

/// <summary>
/// Sell N characters to free roster space for pulls: N cannot rank up, and N levels are capped at 100. Keeps anything locked, in a
/// deck, in the Level Link or levelled. Arcana and the character book remember characters that were sold.
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class SellNCharactersHandler : IGameActionHandler
{
    private readonly GrowthTracker _tracker;
    private readonly JobLogger _log;
    public string ActionName => "Sell N characters";

    internal static List<UserCharacterDtoInfo> Sellable(IEnumerable<UserCharacterDtoInfo> chars, ISet<string> inUse) =>
        chars.Where(c => c.RarityFlags == CharacterRarityFlags.N && !c.IsLocked && c.Level <= 1 && !inUse.Contains(c.Guid)).ToList();

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var data = nm.UserSyncData;
        var inUse = (data.UserDeckDtoInfos ?? new()).SelectMany(d => d.GetUserCharacterGuids())
            .Concat((data.UserLevelLinkMemberDtoInfos ?? new()).Select(m => m.UserCharacterGuid))
            .Where(g => !string.IsNullOrEmpty(g)).ToHashSet();
        var sell = Sellable(data.UserCharacterDtoInfos, inUse);
        if (sell.Count == 0) return;
        var gold = data.GetUserItemCount(ItemType.Gold);
        var sold = new List<UserCharacterDtoInfo>();
        foreach (var batch in sell.Chunk(10))
        {
            try
            {
                await nm.SendRequest<CharacterApi.SellRequest, CharacterApi.SellResponse>(new CharacterApi.SellRequest {UserCharacterGuids = batch.Select(c => c.Guid).ToList()});
                sold.AddRange(batch);
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Sell N characters: {e.Message}", "Warning");
                break;
            }
        }

        if (sold.Count == 0) return;
        var names = string.Join(", ", sold.GroupBy(c => c.CharacterId).Select(g => $"{CharName(g.Key)} ×{g.Count()}"));
        var earned = nm.UserSyncData.GetUserItemCount(ItemType.Gold) - gold;
        await _tracker.TrackAsync(userId, GrowthKind.Info, $"Sold {sold.Count} N characters ({names}){(earned > 0 ? $" for {earned:N0} gold" : "")}");
    }
}
