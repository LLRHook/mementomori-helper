using MementoMori.Api.Extensions;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.DtoInfo;

namespace MementoMori.Api.Autopilot;

internal sealed record RankUpProtection(HashSet<string> Targets, HashSet<string> Materials)
{
    internal static RankUpProtection For(UserSyncData data, TierListService tiers) =>
        Create(data, data.GetMainTeam().Concat(tiers.GetRecommendedTeam(data)).Concat(tiers.GetWantedTeam(data)));

    internal static RankUpProtection Create(UserSyncData data, IEnumerable<UserCharacterDtoInfo> team)
    {
        var link = (data.UserLevelLinkMemberDtoInfos ?? new()).Select(m => m.UserCharacterGuid).ToHashSet();
        var outside = data.UserCharacterDtoInfos.Where(c => !link.Contains(c.Guid)).ToList();
        var baseFive = LevelCaps.BaseFive(outside);
        var targets = team.Concat(baseFive).Select(c => c.Guid).ToHashSet();
        var decks = data.GetSavedDeckGuids();
        // Promotion can prefer a different equally levelled SR+ at the cutoff. Protect every copy in that tie.
        var tied = baseFive.LastOrDefault() is {Level: 120, RarityFlags: CharacterRarityFlags.SRPlus}
            ? outside.Where(c => c.Level == 120 && c.RarityFlags == CharacterRarityFlags.SRPlus).Select(c => c.Guid)
            : Enumerable.Empty<string>();
        return new RankUpProtection(targets, targets.Concat(link).Concat(tied).Concat(decks).ToHashSet());
    }
}

internal sealed record SsrFodderDemand(UserCharacterDtoInfo Target, ElementType Element, int Need, HashSet<string> Available);

internal readonly record struct SsrFodderBalance(int Have, int Need)
{
    public int Shortfall => Math.Max(0, Need - Have);
}

internal sealed class SsrFodder
{
    private readonly Func<long, ElementType> _element;
    private readonly Func<long, int> _tier;
    private readonly Func<long, CharacterRarityFlags> _baseRarity;
    private readonly Dictionary<string, string> _allocations = new();
    private readonly RankUpProtection _protection;
    private readonly IReadOnlyList<UserCharacterDtoInfo> _roster;

    public SsrFodder(IReadOnlyList<UserCharacterDtoInfo> roster, RankUpProtection protection, Func<long, ElementType> element,
        Func<long, int> tier, Func<long, CharacterRarityFlags> baseRarity, bool withFodder)
    {
        _roster = roster;
        _protection = protection;
        _element = element;
        _tier = tier;
        _baseRarity = baseRarity;

        Demands = roster.Where(c => c.RarityFlags == CharacterRarityFlags.SRPlus && protection.Targets.Contains(c.Guid))
            .Select(DemandFor)
            .Where(d => d.Element != ElementType.None)
            .ToDictionary(d => d.Target.Guid);
        if (withFodder) Allocate();
        Reserved = _allocations.Keys.ToHashSet();
    }

    public static SsrFodder For(UserSyncData data, TierListService tiers, bool withFodder) =>
        new(data.UserCharacterDtoInfos, RankUpProtection.For(data, tiers), AutopilotExtensions.CharacterElement,
            tiers.Score, AutopilotExtensions.CharacterBaseRarity, withFodder);

    public Dictionary<string, SsrFodderDemand> Demands { get; }
    public HashSet<string> Reserved { get; }

    public bool IsReservedFor(string copy, string target) => _allocations.GetValueOrDefault(copy) == target;

    private void Allocate()
    {
        var slots = Demands.Values.Where(d => !IsSpecial(d.Element) || _tier(d.Target.CharacterId) <= 2)
            .OrderByDescending(d => _tier(d.Target.CharacterId)).ThenByDescending(d => d.Target.Level)
            .SelectMany(d => Enumerable.Repeat(d, d.Need)).ToList();
        var copies = _roster.OrderBy(c => _tier(c.CharacterId)).ThenBy(c => c.Level).ToList();
        var choices = slots.Select(d => copies.Where(c => d.Available.Contains(c.Guid)).Select(c => c.Guid).ToList()).ToList();
        var holders = new Dictionary<string, int>();

        // An assignment may move to another copy when a later slot has fewer legal options.
        bool Fill(int slot, HashSet<string> visited)
        {
            foreach (var guid in choices[slot])
            {
                if (!visited.Add(guid)) continue;
                if (holders.TryGetValue(guid, out var holder) && !Fill(holder, visited)) continue;
                holders[guid] = slot;
                return true;
            }

            return false;
        }

        for (var slot = 0; slot < slots.Count; slot++)
            Fill(slot, new());
        foreach (var (guid, slot) in holders)
            _allocations.Add(guid, slots[slot].Target.Guid);
    }

    public static bool IsSpecial(ElementType element) => element is ElementType.Light or ElementType.Dark;

    private bool IsFree(UserCharacterDtoInfo copy) => !copy.IsLocked && !_protection.Materials.Contains(copy.Guid);

    public bool CanUseOther(UserCharacterDtoInfo target, UserCharacterDtoInfo copy)
    {
        var soul = _element(target.CharacterId);
        return copy.CharacterId != target.CharacterId && copy.RarityFlags <= CharacterRarityFlags.SRPlus
            && IsFree(copy) && soul != ElementType.None && soul == _element(copy.CharacterId)
            && _tier(copy.CharacterId) <= Math.Min(2, _tier(target.CharacterId)) && IsKnownFodder(copy.CharacterId);
    }

    private bool IsKnownFodder(long characterId) =>
        _tier(characterId) != 0 || _baseRarity(characterId) is CharacterRarityFlags.N or CharacterRarityFlags.R;

    public bool CanUseDuplicate(UserCharacterDtoInfo target, UserCharacterDtoInfo copy) =>
        copy.Guid != target.Guid && copy.CharacterId == target.CharacterId && IsFree(copy)
        && target.Level >= copy.Level;

    private SsrFodderDemand DemandFor(UserCharacterDtoInfo target)
    {
        var soul = _element(target.CharacterId);
        var special = IsSpecial(soul);
        var available = _roster.Where(c => c.RarityFlags == CharacterRarityFlags.SRPlus
            && (special ? CanUseDuplicate(target, c) : CanUseOther(target, c))).Select(c => c.Guid).ToHashSet();
        return new SsrFodderDemand(target, soul, special ? 1 : 2, available);
    }

    public int Promotability(UserCharacterDtoInfo copy, bool withFodder)
    {
        if (copy.RarityFlags != CharacterRarityFlags.SRPlus) return 0;
        var demand = Demands.GetValueOrDefault(copy.Guid) ?? DemandFor(copy);
        if (demand.Element == ElementType.None || (!IsSpecial(demand.Element) && !withFodder)) return 0;
        if (demand.Available.Count >= demand.Need) return 3;
        if (demand.Available.Count > 0) return 2;
        return IsSpecial(demand.Element) ? 0 : 1;
    }

    public Dictionary<ElementType, SsrFodderBalance> BalanceByElement()
    {
        var elements = Enum.GetValues<ElementType>().Where(e => e != ElementType.None);
        return elements.ToDictionary(element => element, element =>
        {
            var demands = Demands.Values.Where(d => d.Element == element).ToList();
            // The same available card can qualify for several targets. Count it only once.
            var have = demands.Count > 0
                ? demands.SelectMany(d => d.Available).Distinct().Count()
                : _roster.Count(c => !IsSpecial(element) && c.RarityFlags == CharacterRarityFlags.SRPlus
                    && IsFree(c) && _element(c.CharacterId) == element && _tier(c.CharacterId) <= 2 && IsKnownFodder(c.CharacterId));
            return new SsrFodderBalance(have, demands.Sum(d => d.Need));
        });
    }

    public string Summary() => "SR+ fodder by element: " + string.Join(", ",
        BalanceByElement().Select(pair => $"{pair.Key} {pair.Value.Have}/{pair.Value.Need}"));
}
