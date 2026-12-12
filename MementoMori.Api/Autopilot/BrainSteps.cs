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
/// Same-name materials (duplicate cards) are free to use; same-element materials only use low-tier characters that are not in the recommended team/main team/level link/locked
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class SmartRankUpHandler : IGameActionHandler
{
    private readonly GrowthTracker _tracker;
    private readonly TierListService _tiers;
    private readonly PlayerSettingService _settings;
    private readonly JobLogger _log;
    public string ActionName => "Smart rank up";

    private static bool IsSpecialElement(long characterId) => CharacterTable.GetById(characterId)?.ElementType is ElementType.Light or ElementType.Dark;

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

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var config = await _settings.GetSettingAsync<AutopilotConfig>(userId, AutopilotJob.SettingKey) ?? new();
        var rules = CharacterRankUpMaterialTable.GetArray();
        var done = 0;
        for (var pass = 0; pass < 40; pass++)
        {
            var data = nm.UserSyncData;
            var chars = data.UserCharacterDtoInfos;
            var protectedGuids = _tiers.GetRecommendedTeam(data).Concat(_tiers.GetWantedTeam(data)).Concat(data.GetMainTeam()).Select(c => c.Guid)
                .Concat(data.UserLevelLinkMemberDtoInfos?.Select(m => m.UserCharacterGuid) ?? Enumerable.Empty<string>())
                .Concat(chars.Where(c => !data.IsLevelLinkMember(c.Guid)).OrderByDescending(c => c.Level).Take(5).Select(c => c.Guid))
                .ToHashSet();
            // Target priority: SR+ pairs first (see PairScore) → main/recommended team → tier → rarity
            var targets = chars.OrderByDescending(c => PairScore(c, chars)).ThenByDescending(c => protectedGuids.Contains(c.Guid))
                .ThenByDescending(c => _tiers.Score(c.CharacterId)).ThenByDescending(c => c.RarityFlags);
            CharacterRankUpMaterialInfo? job = null;
            var desc = "";
            foreach (var target in targets)
            {
                var cls = IsSpecialElement(target.CharacterId) ? ElementClassificationType.SpecialElement : ElementClassificationType.DefaultElement;
                var rule = rules.FirstOrDefault(r => r.RankFlags == target.RarityFlags && r.ElementClassification == cls);
                if (rule == null) continue;
                // Same-element fodder: any rarity when RankUpWithFodder is on; otherwise only low-rarity fodder, and only toward SR+
                if (rule.UpType == RankUpType.ElementType && !config.RankUpWithFodder
                    && (!LowFodder(rule, config.RankUpFodderMaxRarity) || PairScore(target, chars) == 0)) continue;
                var element = CharacterTable.GetById(target.CharacterId).ElementType;
                var used = new HashSet<string> {target.Guid};

                UserCharacterDtoInfo? Pick(CharacterRarityFlags rarity)
                {
                    if (rarity == CharacterRarityFlags.None) return null;
                    var pool = chars.Where(c => !used.Contains(c.Guid) && c.RarityFlags == rarity && !c.IsLocked);
                    pool = rule.UpType == RankUpType.SameName
                        ? pool.Where(c => c.CharacterId == target.CharacterId && !protectedGuids.Contains(c.Guid))
                        // Same element: must not consume good characters, nor same-name ones (keep same-name for ranking up the character itself)
                        : pool.Where(c => c.CharacterId != target.CharacterId && CharacterTable.GetById(c.CharacterId).ElementType == element
                                          && !protectedGuids.Contains(c.Guid) && _tiers.Score(c.CharacterId) <= 2 && _tiers.Score(c.CharacterId) < _tiers.Score(target.CharacterId) + 1);
                    // Same element: characters with copies to spare go first, and never the copies a character needs for its own SR+
                    var spare = rule.UpType == RankUpType.SameName ? null : pool.ToDictionary(c => c.Guid, c => Spare(c.CharacterId, rarity, chars, used));
                    var m = pool.Where(c => spare == null || spare[c.Guid] > 0)
                        .OrderByDescending(c => spare?[c.Guid] ?? 0).ThenBy(c => _tiers.Score(c.CharacterId)).ThenBy(c => c.Level).FirstOrDefault();
                    if (m != null) used.Add(m.Guid);
                    return m;
                }

                var m1 = Pick(rule.MaterialRankFlags);
                if (m1 == null) continue;
                var m2 = rule.MaterialRankSecondFlags == CharacterRarityFlags.None ? null : Pick(rule.MaterialRankSecondFlags);
                if (rule.MaterialRankSecondFlags != CharacterRarityFlags.None && m2 == null) continue;
                job = new CharacterRankUpMaterialInfo {TargetGuid = target.Guid, MaterialGuid1 = m1.Guid, MaterialGuid2 = m2?.Guid};
                var fodder = rule.UpType == RankUpType.SameName ? "duplicates" : string.Join(" + ", new[] {m1, m2}.Where(x => x != null).Select(x => CharName(x!.CharacterId)));
                desc = $"{CharName(target.CharacterId)} {target.RarityFlags} → {rule.RankUpResultRarityFlags} (used {fodder})";
                break;
            }

            if (job == null) break;
            try
            {
                await nm.SendRequest<RankUpRequest, RankUpResponse>(new RankUpRequest {RankUpList = new() {job}});
                await _tracker.TrackAsync(userId, GrowthKind.RankUp, desc);
                done++;
            }
            catch (Exception e)
            {
                await _log.LogAsync(userId, $"Rank up failed ({desc}): {e.Message}", "Warning");
                break;
            }
        }

        if (done == 0) await _log.LogAsync(userId, "Rank up: nothing to merge");
    }
}

public record BannerAdvice(long GachaCaseId, string Name, long PickupCharacterId, string? PickupTier,
    long? DiamondButtonId, long DiamondCost, long? TicketButtonId, string Verdict, bool Worth,
    string? TicketName, long TicketsOwned, long TicketCost, long FreeDiamonds)
{
    internal GachaSelectListType SelectPickupType { get; init; }
    internal bool NeedsSelection { get; init; }
}

/// <summary>
/// Banner evaluation: free diamonds are only worth spending on S/SS limited rate-ups, tickets can be used freely; paid diamonds are never touched
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class BannerAdvisor
{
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
                NeedsSelection = needsSelection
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
            var (spent, btn) = ChooseDraw(advice, config);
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
                    (spent, btn) = ChooseDraw([confirmed], config);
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

    private (BannerAdvice? Banner, long? ButtonId) ChooseDraw(List<BannerAdvice> advice, AutopilotConfig config)
    {
        var ticket = advice.FirstOrDefault(a => a.TicketButtonId != null
            && (a.SelectPickupType == GachaSelectListType.None || a.Worth
                && (!a.NeedsSelection || a.FreeDiamonds >= config.GachaDiamondReserve)));
        if (ticket != null) return (ticket, ticket.TicketButtonId);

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
