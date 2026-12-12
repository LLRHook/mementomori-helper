using MementoMori.Api.Extensions;
using System.Reflection;
using System.Text.RegularExpressions;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.DtoInfo;
using Newtonsoft.Json;

namespace MementoMori.Api.Autopilot;

public record TierEntry(string Name, string Tier, string Role, string Element, string Notes)
{
    [JsonProperty]
    internal string? OfficialName { get; init; }
}

/// <summary>
/// Character tier table: built-in community tier list (matched by name) + user overrides (SQLite, CharacterId -> tier)
/// </summary>
[RegisterSingleton]
public class TierListService
{
    public static readonly string[] Tiers = {"SS", "S", "A", "B", "C"};

    private readonly IFreeSql _db;
    private readonly List<TierEntry> _builtin;
    private Dictionary<long, string>? _overrides;
    private readonly object _lock = new();

    public TierListService(IFreeSql db)
    {
        _db = db;
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("MementoMori.Api.tierlist.default.json");
        _builtin = stream == null ? new() : JsonConvert.DeserializeObject<List<TierEntry>>(new StreamReader(stream).ReadToEnd()) ?? new();
    }

    private Dictionary<long, string> Overrides
    {
        get
        {
            lock (_lock) return _overrides ??= _db.Select<TierOverrideEntity>().ToList().ToDictionary(o => o.CharacterId, o => o.Tier);
        }
    }

    public TierEntry? GetBuiltinEntry(long characterId)
    {
        var mb = CharacterTable.GetById(characterId);
        if (mb == null) return null;
        return MatchBuiltin(_builtin, TextResourceTable.Get(mb.NameKey), mb.GetCombinedName(" "), mb.ElementType);
    }

    internal static TierEntry? MatchBuiltin(IEnumerable<TierEntry> entries, string shortName, string fullName, ElementType element)
    {
        var name = NameWords(shortName);
        var full = NameWords(fullName);
        if (name.Length == 0 || !full.AsSpan().StartsWith(name)) return null;

        var tierElement = element switch
        {
            ElementType.Blue => "azure",
            ElementType.Red => "crimson",
            ElementType.Green => "emerald",
            ElementType.Yellow => "amber",
            ElementType.Light => "radiance",
            ElementType.Dark => "chaos",
            _ => null
        };
        if (tierElement == null) return null;
        var candidates = entries.Where(entry => string.Equals(entry.Element, tierElement, StringComparison.OrdinalIgnoreCase))
            .Select(entry => (Entry: entry, Words: NameWords(entry.OfficialName ?? entry.Name))).ToArray();
        var exact = candidates.FirstOrDefault(t => t.Words.AsSpan().SequenceEqual(full)).Entry;
        if (exact != null || full.Length == name.Length) return exact;

        var title = full[name.Length..];
        var titleWords = title.ToHashSet(StringComparer.Ordinal);
        var variant = candidates.FirstOrDefault(t => t.Entry.OfficialName == null
            && HasMatchingQualifier(t.Words, name, titleWords)).Entry;
        if (variant != null) return variant;

        // The Witches of Qlipha use Light or Dark and carry a lore title.
        return (element is ElementType.Light or ElementType.Dark) && title.Length > 3 && title.AsSpan().StartsWith(new[] {"the", "witch", "of"})
            ? candidates.FirstOrDefault(t => t.Entry.OfficialName == null && t.Words.AsSpan().SequenceEqual(name)).Entry
            : null;
    }

    private static bool HasMatchingQualifier(string[] entryWords, string[] name, HashSet<string> titleWords)
    {
        if (entryWords.Length <= name.Length) return false;
        for (var start = 0; start <= entryWords.Length - name.Length; start++)
        {
            if (entryWords.AsSpan(start, name.Length).SequenceEqual(name)
                && entryWords.Take(start).Concat(entryWords.Skip(start + name.Length)).All(titleWords.Contains))
                return true;
        }

        return false;
    }

    private static string[] NameWords(string text) =>
        Regex.Matches(text.ToLowerInvariant(), @"[\p{L}\p{M}\p{N}]+").Select(word => word.Value).ToArray();

    public string? GetTier(long characterId) =>
        Overrides.TryGetValue(characterId, out var t) ? t : GetBuiltinEntry(characterId)?.Tier;

    public bool IsOverridden(long characterId) => Overrides.ContainsKey(characterId);

    public void SetTier(long characterId, string? tier)
    {
        lock (_lock)
        {
            if (string.IsNullOrEmpty(tier) || tier == GetBuiltinEntry(characterId)?.Tier)
            {
                Overrides.Remove(characterId);
                _db.Delete<TierOverrideEntity>().Where(o => o.CharacterId == characterId).ExecuteAffrows();
            }
            else
            {
                Overrides[characterId] = tier;
                _db.InsertOrUpdate<TierOverrideEntity>().SetSource(new TierOverrideEntity {CharacterId = characterId, Tier = tier}).ExecuteAffrows();
            }
        }
    }

    /// <summary>SS=5 ... C=1, none=0</summary>
    public int Score(long characterId) => GetTier(characterId) switch
    {
        "SS" => 5, "S" => 4, "A" => 3, "B" => 2, "C" => 1, _ => 0
    };

    /// <summary>Ideal team: only looks at tier → rarity (ignoring level); decides who should enter the level link</summary>
    public List<UserCharacterDtoInfo> GetWantedTeam(UserSyncData data) => Pick(data, _ => true);

    /// <summary>
    /// Recommended team: only characters whose level keeps up take the field (effective level >= link level - 20). A new level-1 SS is first placed into the link by Fill Level Link and takes the field once caught up
    /// </summary>
    public List<UserCharacterDtoInfo> GetRecommendedTeam(UserSyncData data)
    {
        if (data?.UserCharacterDtoInfos == null) return new();
        var linkLevel = data.UserCharacterDtoInfos.Where(c => !data.IsLevelLinkMember(c.Guid))
            .OrderByDescending(c => c.Level).Take(5).Select(c => c.Level).DefaultIfEmpty(1).Min();
        return Pick(data, c => data.GetEffectiveLevel(c) >= linkLevel - 20);
    }

    /// <summary>Take the highest-rarity copy of each character, sort by can-take-the-field → tier → rarity → level, and guarantee one decent healer if available</summary>
    private List<UserCharacterDtoInfo> Pick(UserSyncData data, Func<UserCharacterDtoInfo, bool> ready)
    {
        if (data?.UserCharacterDtoInfos == null) return new();
        var pool = data.GetBestCopies()
            .OrderByDescending(ready).ThenByDescending(c => Score(c.CharacterId)).ThenByDescending(c => c.RarityFlags).ThenByDescending(c => data.GetEffectiveLevel(c))
            .ToList();
        var team = pool.Take(5).ToList();
        bool IsHealer(UserCharacterDtoInfo c) => GetBuiltinEntry(c.CharacterId)?.Role == "healer";
        if (team.Count == 5 && !team.Any(IsHealer))
        {
            var healer = pool.Skip(5).FirstOrDefault(c => IsHealer(c) && Score(c.CharacterId) >= 2 && ready(c));
            if (healer != null) team[4] = healer;
        }

        return team;
    }
}
