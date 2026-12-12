using MementoMori.Api.Extensions;
using System.Reflection;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.DtoInfo;
using Newtonsoft.Json;

namespace MementoMori.Api.Autopilot;

public record TierEntry(string Name, string Tier, string Role, string Element, string Notes);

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
        return MatchBuiltin(_builtin, TextResourceTable.Get(mb.NameKey), mb.GetCombinedName(), mb.ElementType);
    }

    internal static TierEntry? MatchBuiltin(IEnumerable<TierEntry> entries, string shortName, string fullName, ElementType element)
    {
        var name = Normalize(shortName);
        if (name.Length == 0) return null;
        var full = Normalize(fullName);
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
        var named = entries.Select(entry => (Entry: entry, Name: Normalize(entry.Name))).ToList();
        bool SameElement(TierEntry entry) => tierElement != null && string.Equals(entry.Element, tierElement, StringComparison.OrdinalIgnoreCase);

        return named.FirstOrDefault(t => t.Name == full && (full != name || SameElement(t.Entry))).Entry
            ?? named.FirstOrDefault(t => t.Name != name && t.Name.Contains(name, StringComparison.Ordinal) && SameElement(t.Entry)).Entry
            ?? named.FirstOrDefault(t => t.Name == name && SameElement(t.Entry)).Entry;
    }

    private static string Normalize(string? s) => new string((s ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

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
