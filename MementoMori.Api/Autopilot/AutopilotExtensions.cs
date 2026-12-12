using MementoMori.Api.Extensions;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Utils;

namespace MementoMori.Api.Autopilot;

public static class AutopilotExtensions
{
    public static Dictionary<EquipmentSlotType, UserEquipmentDtoInfo?> GetEquipmentBySlot(this UserSyncData data, string characterGuid)
    {
        var result = EnumUtil.GetValueList<EquipmentSlotType>().ToDictionary(s => s, _ => (UserEquipmentDtoInfo?) null);
        foreach (var e in data.UserEquipmentDtoInfos.Where(d => d.CharacterGuid == characterGuid))
            result[EquipmentTable.GetById(e.EquipmentId).SlotType] = e;
        return result;
    }

    public static List<UserCharacterDtoInfo> GetDeckCharacters(this UserSyncData data, DeckUseContentType deck)
    {
        var info = data.UserDeckDtoInfos?.Find(d => d.DeckUseContentType == deck);
        if (info == null) return new();
        var guids = info.GetUserCharacterGuids();
        return data.UserCharacterDtoInfos.Where(d => guids.Contains(d.Guid)).ToList();
    }

    /// <summary>Main team: Boss team (used for the main quest) → Auto team; if neither exists, the 5 highest-level characters</summary>
    public static List<UserCharacterDtoInfo> GetMainTeam(this UserSyncData data)
    {
        if (data?.UserCharacterDtoInfos == null) return new();
        var team = data.GetDeckCharacters(DeckUseContentType.Boss);
        if (team.Count == 0) team = data.GetDeckCharacters(DeckUseContentType.Auto);
        return team.Count > 0 ? team : data.UserCharacterDtoInfos.OrderByDescending(d => d.Level).Take(5).ToList();
    }

    internal static IEnumerable<string> GetSavedDeckGuids(this UserSyncData data) =>
        (data.UserDeckDtoInfos ?? new()).SelectMany(d => d.GetUserCharacterGuids());

    internal static CharacterRarityFlags CharacterBaseRarity(long characterId) =>
        CharacterTable.GetById(characterId)?.RarityFlags ?? CharacterRarityFlags.None;

    public static long GetEffectiveLevel(this UserSyncData data, UserCharacterDtoInfo c) =>
        data.IsLevelLinkMember(c.Guid) ? data.GetLevelLinkLevel(c.CharacterId) : c.Level;

    /// <summary>Number of gear pieces each character copy wears, by character guid</summary>
    public static Dictionary<string, int> GetGearCounts(this UserSyncData data) =>
        (data.UserEquipmentDtoInfos ?? new()).Where(e => !string.IsNullOrEmpty(e.CharacterGuid))
        .GroupBy(e => e.CharacterGuid).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>
    /// The strongest copy of each owned character: highest effective level, then rarity, then the copy wearing the most gear.
    /// Picking by rarity alone took the first of equal-rarity copies, so a level-1 duplicate could bench the levelled one.
    /// </summary>
    public static List<UserCharacterDtoInfo> GetBestCopies(this UserSyncData data)
    {
        if (data?.UserCharacterDtoInfos == null) return new();
        var gear = data.GetGearCounts();
        return data.UserCharacterDtoInfos.GroupBy(c => c.CharacterId)
            .Select(g => g.MaxBy(c => (data.GetEffectiveLevel(c), c.RarityFlags, gear.GetValueOrDefault(c.Guid)))!)
            .ToList();
    }

    public static bool CanAfford(this UserSyncData data, IEnumerable<UserItem> items) =>
        items.All(i => i.ItemCount <= 0 || data.GetUserItemCount(i.ItemType, i.ItemId) >= i.ItemCount);

    internal static ElementType CharacterElement(long characterId) => CharacterTable.GetById(characterId)?.ElementType ?? ElementType.None;

    /// <summary>Name only, without the title</summary>
    public static string CharName(long characterId)
    {
        var mb = CharacterTable.GetById(characterId);
        return mb == null ? characterId.ToString() : TextResourceTable.Get(mb.NameKey);
    }

    public static string EquipName(long equipmentId)
    {
        var mb = EquipmentTable.GetById(equipmentId);
        return mb == null ? equipmentId.ToString() : $"{TextResourceTable.Get(mb.NameKey)} ({mb.RarityFlags} Lv{mb.EquipmentLv})";
    }
}
