using System.Globalization;
using MementoMori.Api.Extensions;
using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Common.Utils;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Character;
using MementoMori.Ortega.Share.Data.ApiInterface.Gacha;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using MementoMori.Ortega.Share.Data.Character;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Gacha;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Master.Data;
using static MementoMori.Api.Autopilot.AutopilotExtensions;

namespace MementoMori.Api.Autopilot;

/// <summary>
/// Save the recommended team as the Main Quest / Idle / Infinite Tower / Arena / Phantom Temple / Dungeon teams
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoBuildTeamHandler : IGameActionHandler
{
    private static readonly DeckUseContentType[] Decks =
    {
        DeckUseContentType.Boss, DeckUseContentType.Auto, DeckUseContentType.Infinite, DeckUseContentType.BattleLeagueOffense, DeckUseContentType.BattleLeagueDefense,
        DeckUseContentType.LocalRaid, DeckUseContentType.DungeonBattle
    };

    private readonly GrowthTracker _tracker;
    private readonly TierListService _tiers;
    private readonly JobLogger _log;
    public string ActionName => "Build best team";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var team = _tiers.GetRecommendedTeam(nm.UserSyncData);
        if (team.Count == 0) return;
        var guids = team.Select(c => c.Guid).ToList();
        var before = nm.UserSyncData.GetMainTeam().Select(c => c.Guid).ToHashSet();
        foreach (var deck in Decks)
        {
            var existing = nm.UserSyncData.UserDeckDtoInfos?.FirstOrDefault(d => d.DeckUseContentType == deck);
            if (existing != null && existing.GetUserCharacterGuids().ToHashSet().SetEquals(guids)) continue;
            try
            {
                await nm.SendRequest<SaveUsedDeckRequest, SaveUsedDeckResponse>(new SaveUsedDeckRequest
                {
                    DeckUseContentType = deck, DeckNo = existing?.DeckNo ?? 1, UserCharacterGuids = guids
                });
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Save {deck} team: {e.Message}", "Warning");
            }
        }

        if (!before.SetEquals(guids))
            await _tracker.TrackAsync(userId, GrowthKind.Team, "New team: " + string.Join(", ", team.Select(c => $"{CharName(c.CharacterId)} ({_tiers.GetTier(c.CharacterId) ?? "?"})")));
    }
}

/// <summary>
/// Rank up automatically per the CharacterRankUpMaterialMB rules:
/// Same-name merges keep the stronger copy. Same-element fodder is limited to unprotected low-tier copies.
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class SmartRankUpHandler : IBudgetedActionHandler
{
    private readonly GrowthTracker _tracker;
    private readonly TierListService _tiers;
    private readonly PlayerSettingService _settings;
    private readonly JobLogger _log;
    public string ActionName => "Smart rank up";

    private const int MaxMerges = 10;

    internal sealed record Merge(UserCharacterDtoInfo Target, UserCharacterDtoInfo First, UserCharacterDtoInfo? Second,
        CharacterRankUpMaterialMB Rule, UserCharacterDtoInfo? ChainFor = null);

    internal static bool LowFodder(CharacterRankUpMaterialMB rule, CharacterRarityFlags max) =>
        max != CharacterRarityFlags.None && rule.MaterialRankFlags <= max && rule.MaterialRankSecondFlags <= max;

    /// <summary>
    /// How far a rank-up gets its character toward SR+, the first rarity whose level cap passes 100 (see AutoPromoteBase):
    /// 3 = SR + SR → SR+ now, 2 = R+ → SR completes a pair of SRs, 1 = R+ → SR starts one, 0 = no step toward a new SR+
    /// </summary>
    internal static int PairScore(UserCharacterDtoInfo target, IReadOnlyList<UserCharacterDtoInfo> chars)
    {
        var others = chars.Where(c => c.CharacterId == target.CharacterId && c.Guid != target.Guid).ToList();
        if (others.Any(c => c.RarityFlags >= CharacterRarityFlags.SRPlus)) return 0;
        var sr = others.Count(c => c.RarityFlags == CharacterRarityFlags.SR);
        return target.RarityFlags switch
        {
            CharacterRarityFlags.SR when sr > 0 => 3,
            CharacterRarityFlags.RPlus when sr > 0 => 2,
            CharacterRarityFlags.RPlus when others.Count(c => c.RarityFlags == CharacterRarityFlags.RPlus) > 0 => 1,
            _ => 0
        };
    }

    /// <summary>
    /// Copies of a character at this rarity beyond what it needs itself: an R+ character keeps 2 - (its SR copies) R+ copies
    /// to make its own pair of SRs, unless it already has an SR+
    /// </summary>
    internal static int Spare(long characterId, CharacterRarityFlags rarity, IReadOnlyList<UserCharacterDtoInfo> chars, ISet<string> used)
    {
        var mine = chars.Where(c => c.CharacterId == characterId).ToList();
        var have = mine.Count(c => c.RarityFlags == rarity && !used.Contains(c.Guid));
        if (rarity != CharacterRarityFlags.RPlus || mine.Any(c => c.RarityFlags >= CharacterRarityFlags.SRPlus)) return have;
        return have - Math.Max(0, 2 - mine.Count(c => c.RarityFlags == CharacterRarityFlags.SR));
    }

    internal static Merge? Plan(IReadOnlyList<UserCharacterDtoInfo> chars, IReadOnlyList<CharacterRankUpMaterialMB> rules,
        SsrFodder fodder, RankUpProtection protection, Func<long, ElementType> element, Func<long, int> tier,
        CharacterRarityFlags lowFodderMax, bool withFodder, bool canFinishChain)
    {
        CharacterRankUpMaterialMB? Rule(UserCharacterDtoInfo target)
        {
            var soul = element(target.CharacterId);
            if (soul == ElementType.None) return null;
            var classification = SsrFodder.IsSpecial(soul) ? ElementClassificationType.SpecialElement : ElementClassificationType.DefaultElement;
            return rules.FirstOrDefault(r => r.RankFlags == target.RarityFlags && r.ElementClassification == classification);
        }

        Merge? Find(UserCharacterDtoInfo target, bool allowReservedRPlus = false)
        {
            var rule = Rule(target);
            if (rule == null || rule.UpType is not (RankUpType.ElementType or RankUpType.SameName)) return null;
            var sameName = rule.UpType == RankUpType.SameName;
            if (!sameName && !withFodder && (!LowFodder(rule, lowFodderMax) || PairScore(target, chars) == 0)) return null;
            var keepReserved = withFodder && !fodder.Demands.ContainsKey(target.Guid);
            if (keepReserved && fodder.Reserved.Contains(target.Guid)) return null;

            var used = new HashSet<string> {target.Guid};
            UserCharacterDtoInfo? Pick(CharacterRarityFlags rarity)
            {
                var pool = chars.Where(c => c.RarityFlags == rarity && !used.Contains(c.Guid)
                    && (sameName ? fodder.CanUseDuplicate(target, c) : fodder.CanUseOther(target, c)));
                if (keepReserved) pool = pool.Where(c => !fodder.Reserved.Contains(c.Guid));
                if (sameName) return pool.MinBy(c => c.Level);

                return pool.Select(c => (Copy: c, Spare: Spare(c.CharacterId, rarity, chars, used)))
                    .Where(x => x.Spare > 0 || allowReservedRPlus)
                    .OrderByDescending(x => fodder.IsReservedFor(x.Copy.Guid, target.Guid))
                    .ThenByDescending(x => x.Spare).ThenBy(x => tier(x.Copy.CharacterId)).ThenBy(x => x.Copy.Level)
                    .Select(x => x.Copy).FirstOrDefault();
            }

            var first = Pick(rule.MaterialRankFlags);
            if (first == null) return null;
            used.Add(first.Guid);
            var second = rule.MaterialRankSecondFlags == CharacterRarityFlags.None ? null : Pick(rule.MaterialRankSecondFlags);
            return rule.MaterialRankSecondFlags != CharacterRarityFlags.None && second == null ? null : new Merge(target, first, second, rule);
        }

        var priority = fodder.Demands.Values.OrderByDescending(d => tier(d.Target.CharacterId)).ThenByDescending(d => d.Target.Level).ToList();
        foreach (var demand in priority)
        {
            if (Find(demand.Target) is {} ready) return ready;
        }

        if (withFodder)
        {
            foreach (var demand in priority.Where(d => !SsrFodder.IsSpecial(d.Element) && d.Available.Count < d.Need))
            {
                // The existing SR must be free too: otherwise the next merge could leave the finished SR+ protected.
                var pair = chars.Where(c => c.RarityFlags == CharacterRarityFlags.SR && fodder.CanUseOther(demand.Target, c)).ToList();
                foreach (var sr in pair.OrderByDescending(c => c.Level))
                {
                    if (Find(sr) is {} finish) return finish;
                }

                if (!canFinishChain) continue;
                var candidates = chars.Where(c => c.RarityFlags == CharacterRarityFlags.RPlus && fodder.CanUseOther(demand.Target, c)
                    && pair.Any(sr => sr.CharacterId == c.CharacterId)).OrderBy(c => tier(c.CharacterId));
                foreach (var candidate in candidates)
                {
                    if (Find(candidate, allowReservedRPlus: true) is {Rule.RankUpResultRarityFlags: CharacterRarityFlags.SR} start)
                        return start with {ChainFor = demand.Target};
                }
            }
        }

        var targets = chars.OrderByDescending(c => PairScore(c, chars)).ThenByDescending(c => protection.Materials.Contains(c.Guid))
            .ThenByDescending(c => tier(c.CharacterId)).ThenByDescending(c => c.RarityFlags).ThenByDescending(c => c.Level);
        foreach (var target in targets)
        {
            if (Find(target) is {} merge) return merge;
        }

        return null;
    }

    public Task ExecuteAsync(AccountContext context) => ExecuteAsync(context, new());

    Task IBudgetedActionHandler.ExecuteAsync(AccountContext context, ActionRunBudget budget) => ExecuteAsync(context, budget);

    internal async Task ExecuteAsync(AccountContext context, ActionRunBudget budget)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var config = await _settings.GetSettingAsync<AutopilotConfig>(userId, AutopilotJob.SettingKey) ?? new();
        var rules = CharacterRankUpMaterialTable.GetArray();
        var done = 0;
        while (budget.Attempts < MaxMerges)
        {
            var data = nm.UserSyncData;
            var protection = RankUpProtection.For(data, _tiers);
            var fodder = new SsrFodder(data.UserCharacterDtoInfos, protection, CharacterElement, _tiers.Score, CharacterBaseRarity, config.RankUpWithFodder);
            var move = Plan(data.UserCharacterDtoInfos, rules, fodder, protection, CharacterElement, _tiers.Score,
                config.RankUpFodderMaxRarity, config.RankUpWithFodder, canFinishChain: budget.Attempts + 1 < MaxMerges);
            if (move == null) break;

            var (target, first, second, rule, chainFor) = move;
            var job = new CharacterRankUpMaterialInfo {TargetGuid = target.Guid, MaterialGuid1 = first.Guid, MaterialGuid2 = second?.Guid};
            var donors = rule.UpType == RankUpType.SameName ? "duplicates"
                : string.Join(" + ", new[] {first, second}.Where(c => c != null).Select(c => CharName(c!.CharacterId)));
            var desc = $"{CharName(target.CharacterId)} {target.RarityFlags} → {rule.RankUpResultRarityFlags} (used {donors})";
            if (chainFor != null)
                await _log.LogAsync(userId, $"SR+ fodder chain for {CharName(chainFor.CharacterId)}: {CharName(target.CharacterId)} R+ → SR with {donors}, then merge its SR pair");

            try
            {
                var response = await nm.SendRequestIfAsync<RankUpRequest, RankUpResponse>(
                    new RankUpRequest {RankUpList = new() {job}}, _ => budget.TryTake(MaxMerges));
                if (response == null) break;
                await _tracker.TrackAsync(userId, GrowthKind.RankUp, desc);
                done++;
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Rank up failed ({desc}): {e.Message}", "Warning");
                break;
            }
        }

        var current = nm.UserSyncData;
        var balance = new SsrFodder(current.UserCharacterDtoInfos, RankUpProtection.For(current, _tiers),
            CharacterElement, _tiers.Score, CharacterBaseRarity, config.RankUpWithFodder);
        await _log.LogAsync(userId, balance.Summary());
        if (done == 0) await _log.LogAsync(userId, "Rank up: nothing to merge");
    }

}

public record BannerAdvice(long GachaCaseId, string Name, long PickupCharacterId, string? PickupTier,
    long? DiamondButtonId, long DiamondCost, long? TicketButtonId, string Verdict, bool Worth,
    string? TicketName, long TicketsOwned, long TicketCost, long FreeDiamonds)
{
    internal GachaSelectListType SelectPickupType { get; init; }
    internal bool NeedsSelection { get; init; }
    internal ElementType SoulTicketElement { get; init; }
}

/// <summary>
/// Banner evaluation: free diamonds are only worth spending on S/SS limited rate-ups, tickets can be used freely; paid diamonds are never touched
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class BannerAdvisor
{
    private const long TicketOfSoulsId = 3;
    private readonly TierListService _tiers;
    private readonly GrowthTracker _tracker;

    public async Task<List<BannerAdvice>> EvaluateAsync(NetworkManager nm, AutopilotConfig config)
    {
        var list = await nm.SendRequest<GetListRequest, GetListResponse>(new GetListRequest());
        var data = nm.UserSyncData;
        var diamonds = data.GetUserItemCount(ItemType.CurrencyFree); // Count free diamonds only
        var timeServer = nm.TimeServerMb;
        var clock = timeServer == null ? new OrtegaTimeManager() : new OrtegaTimeManager(timeServer);
        var serverNow = clock.GetLocalTimestamp();
        var jstNow = clock.GetJstDateTime();
        var rotation = list.GachaElementInfo;
        var advice = new List<BannerAdvice>();
        foreach (var c in list.GachaCaseInfoList.Where(c => c.GachaCategoryType == GachaCategoryType.Character && c.GachaGroupType != GachaGroupType.HolyAngel))
        {
            var ui = GachaCaseUiTable.GetById(c.GachaCaseUiId);
            var isSelectPickup = c.GachaSelectListType is GachaSelectListType.SelectablePickUp or GachaSelectListType.SpecialSelectablePickUp;
            var (pickup, needsSelection) = isSelectPickup
                ? ResolveSelectPickup(c, list, serverNow, jstNow)
                : (ui?.PickUpCharacterId ?? 0, false);
            var name = ui == null ? c.GachaCaseId.ToString() : TextResourceTable.Get(ui.NameKey);
            // The list can advertise all four prayers. Use the server clock to evaluate their expiry.
            var closedElement = c.GachaGroupType == GachaGroupType.Element
                && (timeServer == null
                    || (rotation is {ServerOpenElementType: not ElementType.None}
                        && c.ElementType != rotation.ServerOpenElementType
                        && ElementOpenUntil(rotation, c.ElementType) <= serverNow));
            var availableButtons = closedElement || (isSelectPickup && pickup == 0) ? null : c.GachaButtonInfoList;
            var diamondBtn = availableButtons?.Where(b => b.ConsumeUserItem?.ItemType == ItemType.CurrencyFree).MaxBy(b => b.LotteryCount);
            var ticketBtn = availableButtons?.Where(b => b.ConsumeUserItem?.ItemType == ItemType.GachaTicket
                                                          && data.GetUserItemCount(ItemType.GachaTicket, b.ConsumeUserItem.ItemId) >= b.ConsumeUserItem.ItemCount)
                .MaxBy(b => b.LotteryCount);
            // For display: how many tickets this banner has (whether or not enough for one pull)
            var anyTicket = c.GachaButtonInfoList?.Where(b => b.ConsumeUserItem?.ItemType == ItemType.GachaTicket).MinBy(b => b.LotteryCount)?.ConsumeUserItem;
            var tier = pickup > 0 ? _tiers.GetTier(pickup) : null;
            var worth = pickup > 0 && _tiers.Score(pickup) >= config.GachaMinPickupTier;
            var verdict = closedElement ? "Elemental prayer is closed"
                : pickup > 0
                    ? worth
                        ? $"{(needsSelection ? "Select" : "Pull")}: {CharName(pickup)} is {tier}-tier"
                        : $"Skip: {CharName(pickup)} is {tier ?? "unranked"} — save diamonds"
                    : isSelectPickup ? "No confirmed or available pickup"
                        : ticketBtn != null ? "Use tickets (free value)" : "Standard pool — not worth diamonds";
            var cost = diamondBtn?.ConsumeUserItem.ItemCount ?? 0;
            if (diamondBtn != null && worth && diamonds - cost < config.GachaDiamondReserve)
                verdict += $" (need {cost + config.GachaDiamondReserve - diamonds:N0} more diamonds above reserve)";
            advice.Add(new BannerAdvice(c.GachaCaseId, name, pickup, tier, diamondBtn?.GachaButtonId, cost, ticketBtn?.GachaButtonId, verdict, worth,
                anyTicket == null ? null : ItemUtil.GetItemName(ItemType.GachaTicket, anyTicket.ItemId),
                anyTicket == null ? 0 : data.GetUserItemCount(ItemType.GachaTicket, anyTicket.ItemId), anyTicket?.ItemCount ?? 0, diamonds)
            {
                SelectPickupType = isSelectPickup ? c.GachaSelectListType : GachaSelectListType.None,
                NeedsSelection = needsSelection,
                SoulTicketElement = c.GachaGroupType == GachaGroupType.Element && ticketBtn?.ConsumeUserItem.ItemId == TicketOfSoulsId
                    ? c.ElementType : ElementType.None
            });
        }

        return advice.OrderByDescending(a => a.Worth).ThenByDescending(a => a.TicketButtonId != null).ToList();
    }

    private static long ElementOpenUntil(GachaElementInfo info, ElementType element) => element switch
    {
        ElementType.Blue => info.EndTimeOpenBlue,
        ElementType.Red => info.EndTimeOpenRed,
        ElementType.Green => info.EndTimeOpenGreen,
        ElementType.Yellow => info.EndTimeOpenYellow,
        _ => 0
    };

    private (long CharacterId, bool NeedsSelection) ResolveSelectPickup(GachaCaseInfo banner, GetListResponse list, long serverNow, DateTime jstNow)
    {
        if (serverNow < banner.DrawStartTime || serverNow >= banner.EndTime) return (0, false);

        // Prefer the case-specific selection. The type-wide map stores saved choices and may be shared across cases.
        if (banner.GachaSelectCharacterIdList is { Count: > 0 } perCase)
            return (perCase.Count == 1 && perCase[0] > 0 ? perCase[0] : 0, false);

        if (list.GachaSelectListCharacterIdMap?.TryGetValue(banner.GachaSelectListType, out var saved) != true || saved == null)
            return (0, false);

        var singleCase = list.GachaCaseInfoList.Count(c => c.GachaSelectListType == banner.GachaSelectListType
            && serverNow >= c.DrawStartTime && serverNow < c.EndTime) == 1;
        if (!singleCase) return (0, false);
        if (saved.Count > 0) return (saved.Count == 1 && saved[0] > 0 ? saved[0] : 0, false);

        if (banner.GachaDrawCount > 0) return (0, false);
        var pool = SelectPool(banner.GachaCaseId, banner.GachaSelectListType, GachaSelectListTable.GetArray(), jstNow);
        var best = pool?.CharacterIdList?.Where(id => id > 0).OrderByDescending(_tiers.Score).FirstOrDefault() ?? 0;
        return (best, best > 0);
    }

    internal static GachaSelectListMB? SelectPool(long caseId, GachaSelectListType type, IEnumerable<GachaSelectListMB> rows, DateTime jstNow) =>
        rows.Where(row => row.GachaSelectListType == type && row.IsIgnore != true
                    && (type != GachaSelectListType.SpecialSelectablePickUp || row.Id == caseId)
                    && DateTime.TryParse(row.StartTimeFixJST, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                    && DateTime.TryParse(row.EndTimeFixJST, CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
                    && start <= jstNow && jstNow <= end)
            .MaxBy(row => row.OrderNumber);

    internal async Task<BannerAdvice?> ConfirmSelectionAsync(NetworkManager nm, AutopilotConfig config, BannerAdvice banner)
    {
        var response = await nm.SendRequest<SetSelectListRequest, SetSelectListResponse>(new SetSelectListRequest
        {
            GachaCaseId = banner.GachaCaseId,
            GachaSelectListType = banner.SelectPickupType,
            CharacterIdList = [banner.PickupCharacterId]
        });
        var refreshed = (await EvaluateAsync(nm, config)).FirstOrDefault(a => a.GachaCaseId == banner.GachaCaseId);
        return response.GachaSelectListType == banner.SelectPickupType
               && response.SetCharacterIdList is [var id] && id == banner.PickupCharacterId
               && refreshed is { NeedsSelection: false }
               && refreshed.SelectPickupType == banner.SelectPickupType && refreshed.PickupCharacterId == id
            ? refreshed
            : null;
    }

    public async Task DrawAsync(long userId, NetworkManager nm, long gachaButtonId, string bannerName)
    {
        var resp = await nm.SendRequest<DrawRequest, DrawResponse>(new DrawRequest {GachaButtonId = gachaButtonId});
        var got = (resp.GachaRewardItemList ?? new()).Concat(resp.BonusRewardItemList ?? new())
            .Where(i => i.ItemType == ItemType.Character)
            .Select(i => $"{CharName(i.ItemId)} {i.CharacterRarityFlags}{(_tiers.GetTier(i.ItemId) is { } t ? $" [{t}]" : "")}")
            .ToList();
        await _tracker.TrackAsync(userId, GrowthKind.Gacha, $"{bannerName}: {(got.Count == 0 ? "no characters" : string.Join(", ", got))}");
    }
}

/// <summary>
/// Auto gacha: use up all tickets first, then spend free diamonds only on S/SS limited rate-ups, keeping a reserve
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class AutoPullGachaHandler : IGameActionHandler
{
    private readonly BannerAdvisor _advisor;
    private readonly PlayerSettingService _settings;
    private readonly TierListService _tiers;
    private readonly JobLogger _log;
    public string ActionName => "Pull gacha";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var config = await _settings.GetSettingAsync<AutopilotConfig>(userId, AutopilotJob.SettingKey) ?? new();
        var skippedCases = new HashSet<long>();
        for (var round = 0; round < 20; round++)
        {
            var advice = (await _advisor.EvaluateAsync(nm, config))
                .Where(a => !skippedCases.Contains(a.GachaCaseId)).ToList();
            var (spent, btn) = ChooseDraw(advice, config, nm.UserSyncData);
            if (spent == null || btn == null) break;
            var name = spent.Name;
            if (spent.NeedsSelection)
            {
                var caseId = spent.GachaCaseId;
                try
                {
                    var confirmed = await _advisor.ConfirmSelectionAsync(nm, config, spent)
                        ?? throw new InvalidOperationException("the server did not confirm the pickup");
                    await _log.LogAsync(userId, $"Select banner {name}: selected {CharName(confirmed.PickupCharacterId)} ({confirmed.PickupTier})");
                    (spent, btn) = ChooseDraw([confirmed], config, nm.UserSyncData);
                    if (spent == null || btn == null)
                        throw new InvalidOperationException("the refreshed banner does not meet the draw policy");
                }
                catch (Exception e)
                {
                    await _log.LogAsync(userId, $"Select banner {name}: {e.Message}", "Warning");
                    if (e is NetworkManager.ApiErrorException { MayHaveLostSession: true }) break;
                    skippedCases.Add(caseId);
                    continue;
                }
            }

            await _log.LogAsync(userId, btn == spent.TicketButtonId
                ? $"Gacha {name}: using tickets ({spent.TicketName} ×{spent.TicketsOwned:N0} owned)"
                : $"Gacha {name}: spending {spent.DiamondCost:N0} of {spent.FreeDiamonds:N0} free diamonds");
            try
            {
                await _advisor.DrawAsync(userId, nm, btn.Value, name);
            }
            catch (NetworkManager.ApiErrorException e) when (e.ErrorCode == ErrorCode.GachaNotOpen)
            {
                await _log.LogAsync(userId, $"Gacha {name}: no draw ({e.ErrorCode})", "Warning");
                skippedCases.Add(spent.GachaCaseId);
                continue;
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Gacha {name}: {e.Message}", "Warning");
                break;
            }

            await Task.Delay(1000);
        }
    }

    private (BannerAdvice? Banner, long? ButtonId) ChooseDraw(List<BannerAdvice> advice, AutopilotConfig config, UserSyncData data)
    {
        var tickets = advice.Where(a => a.TicketButtonId != null
            && (a.SelectPickupType == GachaSelectListType.None || a.Worth
                && (!a.NeedsSelection || a.FreeDiamonds >= config.GachaDiamondReserve)));
        var ticket = tickets.FirstOrDefault();
        if (ticket != null)
        {
            if (ticket.SoulTicketElement != ElementType.None && data.UserCharacterDtoInfos is {Count: > 0})
            {
                var balances = SsrFodder.For(data, _tiers, config.RankUpWithFodder).BalanceByElement();
                ticket = tickets.Where(a => a.SoulTicketElement != ElementType.None)
                    .MaxBy(a => balances.GetValueOrDefault(a.SoulTicketElement).Shortfall)!;
            }
            return (ticket, ticket.TicketButtonId);
        }

        if (!config.GachaSpendDiamonds) return (null, null);
        var pull = advice.FirstOrDefault(a => a.Worth && a.DiamondButtonId != null
            && a.FreeDiamonds - a.DiamondCost >= config.GachaDiamondReserve);
        if (pull != null) return (pull, pull.DiamondButtonId);

        // Keep the optional surplus rule for ordinary banners. A select pickup always uses the tier and reserve rule.
        if (config.GachaSurplusAbove <= 0) return (null, null);
        var surplus = advice.Where(a => a.SelectPickupType == GachaSelectListType.None && a.DiamondButtonId != null
                                       && a.FreeDiamonds - a.DiamondCost >= config.GachaSurplusAbove)
            .OrderByDescending(a => a.PickupCharacterId > 0 ? _tiers.Score(a.PickupCharacterId) : 0).FirstOrDefault();
        return (surplus, surplus?.DiamondButtonId);
    }
}
