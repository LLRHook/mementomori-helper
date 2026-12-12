using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Equipment;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Item.Model;
using MementoMori.Ortega.Share.Master.Data;
using MessagePack;

namespace MementoMori.Api.Handlers;

[RegisterTransient]
[AutoConstructor]
public partial class SmeltJunkGearHandler : IGameActionHandler
{
    public const string SettingKey = "smelting";
    private const int KeepPerSlotAndJob = 5;
    private const int MaxCasts = 300;
    private static readonly JobFlags[] Jobs = [JobFlags.Warrior, JobFlags.Sniper, JobFlags.Sorcerer];
    private const JobFlags AllJobs = JobFlags.Warrior | JobFlags.Sniper | JobFlags.Sorcerer;

    private readonly PlayerSettingService _settings;
    private readonly JobLogger _log;

    public sealed class Settings
    {
        public bool Enabled { get; set; }
    }

    public string ActionName => "Smelt junk gear";

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;
        var enabled = (await _settings.GetSettingAsync<Settings>(userId, SettingKey))?.Enabled == true;
        UserSyncData? snapshot = null;
        long snapshotSequence = 0;
        await nm.SendRequest<GetUserDataRequest, GetUserDataResponse>(new(), data =>
        {
            snapshot = data == null ? null : CopySync(data);
            snapshotSequence = nm.RequestSequence;
        });
        var equipment = EquipmentTable.GetArray().ToDictionary(e => e.Id);
        var characters = CharacterTable.GetArray().ToDictionary(c => c.Id);
        var candidates = Plan(snapshot, equipment, characters);
        var total = candidates.Sum(c => c.Count);
        var breakdown = candidates.GroupBy(c => (c.Gear.RarityFlags, c.Gear.SlotType, Band: (c.Gear.EquipmentLv - 1) / 20 * 20 + 1))
            .Select(g => $"{g.Key.RarityFlags}/{g.Key.SlotType}/Lv{g.Key.Band}–{g.Key.Band + 19}: {g.Sum(c => c.Count)}");
        var summary = total == 0 ? "none" : string.Join(", ", breakdown);
        var mode = enabled ? "enabled" : "dry run";
        await _log.LogAsync(userId, $"Smelting {mode}: {total} candidates, keep {KeepPerSlotAndJob} per slot/class. {summary}");
        if (!enabled)
        {
            if (total > 0)
            {
                var first = candidates.SelectMany(c => Enumerable.Repeat(c, (int)Math.Min(20, c.Count))).Take(20)
                    .Select(c => $"{c.Gear.Id}/{c.Gear.RarityFlags}/{c.Gear.SlotType}/Lv{c.Gear.EquipmentLv}");
                await _log.LogAsync(userId, $"Smelting preview, first 20 candidates: {string.Join(", ", first)}");
            }
            return;
        }

        if (snapshot == null) return;

        var cast = 0;
        long fragments = 0;
        foreach (var candidate in candidates)
        {
            for (var i = 0L; i < candidate.Count && cast < MaxCasts; i++)
            {
                var before = 0L;
                var result = await nm.SendRequestIfAsync<CastRequest, CastResponse>(new()
                {
                    Guid = candidate.Instance?.Guid ?? "",
                    UserEquipment = candidate.Instance is { } e ? new UserEquipment(e) : new UserEquipment(candidate.Gear.Id, 1L)
                }, _ =>
                {
                    // An intervening request can make the snapshot stale. Only our own confirmed casts advance it.
                    if (nm.RequestSequence != snapshotSequence) return false;
                    before = Count(snapshot, candidate);
                    return before > 0 && Plan(snapshot, equipment, characters).Any(c => c.Key == candidate.Key);
                }, delta =>
                {
                    if (delta == null) return;
                    snapshot.UserItemEditorMergeUserSyncData(CopySync(delta));
                    snapshotSequence = nm.RequestSequence;
                });
                if (result == null)
                {
                    await _log.LogAsync(userId, $"Smelting stopped after {cast} confirmed casts because inventory changed. Received {fragments} gear fragments (13:2).", "Warning");
                    return;
                }

                if (result.UserSyncData == null || Count(snapshot, candidate) != before - 1)
                {
                    await _log.LogAsync(userId, $"Smelting stopped after {cast} confirmed casts. The last cast did not confirm a one-piece debit for item {candidate.Gear.Id}. Received {fragments} gear fragments (13:2).", "Warning");
                    return;
                }

                cast++;
                fragments += result.ResultItemList?.Where(i => i.ItemType == ItemType.ExchangePlaceItem && i.ItemId == 2).Sum(i => i.ItemCount) ?? 0;
            }

            if (cast >= MaxCasts) break;
        }

        await _log.LogAsync(userId, $"Smelted {cast} pieces and received {fragments} gear fragments (13:2).");
    }

    // Merging can share lists and DTOs with the input. The private snapshot must own its lists and entries.
    private static UserSyncData CopySync(UserSyncData data) =>
        MessagePackSerializer.Deserialize<UserSyncData>(MessagePackSerializer.Serialize(data));

    private sealed record Candidate(EquipmentMB Gear, UserEquipmentDtoInfo? Instance, long Count)
    {
        public (long Id, string? Guid) Key => (Gear.Id, Instance?.Guid);
    }

    private static IReadOnlyList<Candidate> Plan(UserSyncData? data, Dictionary<long, EquipmentMB> equipment,
        Dictionary<long, CharacterMB> characters)
    {
        if (data?.UserDeckDtoInfos is not {Count: > 0} || data.UserCharacterDtoInfos == null
            || data.UserEquipmentDtoInfos == null || data.UserItemDtoInfo == null) return [];

        var deckGuids = data.UserDeckDtoInfos.SelectMany(d => d.GetUserCharacterGuids()).ToHashSet();
        if (deckGuids.Count == 0) return [];
        var decked = data.UserCharacterDtoInfos.Where(c => deckGuids.Contains(c.Guid)).ToArray();
        if (decked.Length != deckGuids.Count || decked.Any(c => c.Level <= 0
            || !characters.TryGetValue(c.CharacterId, out var mb) || !Jobs.Contains(mb.JobFlags))) return [];
        if (data.UserLevelLinkDtoInfo == null && decked.Any(c => data.IsLevelLinkMember(c.Guid))) return [];

        var locks = data.LockedUserEquipmentDtoInfoListMap ?? new();
        if (locks.Values.Any(entries => entries == null) || data.LockedEquipmentCharacterGuidListMap?.Any(
                x => x.Value == null || (x.Value.Count > 0 && (!locks.TryGetValue(x.Key, out var gear) || gear.Count == 0))) == true)
            return [];
        var locked = locks.Values.SelectMany(entries => entries).ToArray();
        if (locked.Any(e => string.IsNullOrEmpty(e.Guid))) return [];
        var lockedGuids = locked.Select(e => e.Guid).ToHashSet();

        var worn = data.UserEquipmentDtoInfos.Concat(locked).Where(e => deckGuids.Contains(e.CharacterGuid ?? ""))
            .Select(e => (e.CharacterGuid, Gear: equipment.GetValueOrDefault(e.EquipmentId))).ToArray();
        if (worn.Any(e => !KnownGear(e.Gear))) return [];
        var comparisons = worn.ToLookup(e => (e.CharacterGuid, e.Gear!.SlotType), e => e.Gear!);
        var wearers = decked.Select(c => (c.Guid, Job: characters[c.CharacterId].JobFlags,
            Level: data.IsLevelLinkMember(c.Guid) ? Math.Max(c.Level, data.UserLevelLinkDtoInfo.PartyLevel) : c.Level)).ToArray();

        var stacks = data.UserItemDtoInfo
            .Where(i => i.ItemType == ItemType.Equipment && i.ItemCount > 0)
            .GroupBy(i => i.ItemId).Where(g => g.Count() == 1)
            .Select(g => new Candidate(equipment.GetValueOrDefault(g.Key)!, null, g.Single().ItemCount));
        var instances = data.UserEquipmentDtoInfos.Where(e => !string.IsNullOrEmpty(e.Guid))
            .GroupBy(e => e.Guid).Where(g => g.Count() == 1).Select(g => g.Single())
            .Where(e => !lockedGuids.Contains(e.Guid) && IsPlainInstance(e))
            .Select(e => new Candidate(equipment.GetValueOrDefault(e.EquipmentId)!, e, 1));

        var plain = stacks.Concat(instances).Where(c => IsPlainGear(c.Gear))
            .OrderByDescending(c => c.Gear.RarityFlags).ThenByDescending(c => c.Gear.EquipmentLv)
            .ThenByDescending(c => c.Gear.PerformancePoint).ThenBy(c => c.Gear.Id).ThenBy(c => c.Instance?.Guid, StringComparer.Ordinal)
            .ToArray();
        var reserve = new Dictionary<(long, string?), long>();
        foreach (var slot in plain.GroupBy(c => c.Gear.SlotType))
        foreach (var job in Jobs)
        {
            var remaining = (long)KeepPerSlotAndJob;
            foreach (var c in slot.Where(c => (c.Gear.EquippedJobFlags & job) != 0))
            {
                var keep = Math.Min(c.Count, remaining);
                reserve[c.Key] = Math.Max(reserve.GetValueOrDefault(c.Key), keep);
                remaining -= keep;
                if (remaining == 0) break;
            }
        }

        bool IsBelowWornGear(EquipmentMB candidate)
        {
            var hasComparison = false;
            foreach (var wearer in wearers.Where(w => (w.Job & candidate.EquippedJobFlags) != 0))
            {
                var gear = comparisons[(wearer.Guid, candidate.SlotType)].Where(e => (e.EquippedJobFlags & wearer.Job) != 0).ToArray();
                if (gear.Length == 0 && wearer.Level >= candidate.EquipmentLv) return false;
                if (gear.Any(e => e.EquipmentLv <= candidate.EquipmentLv || e.RarityFlags <= candidate.RarityFlags)) return false;
                hasComparison |= gear.Length > 0;
            }

            return hasComparison;
        }

        return plain.Reverse().Where(c => c.Count > reserve.GetValueOrDefault(c.Key) && IsBelowWornGear(c.Gear))
            .Select(c => c with {Count = c.Count - reserve.GetValueOrDefault(c.Key)}).ToArray();
    }

    private static bool KnownGear(EquipmentMB? mb) => mb is {EquipmentLv: > 0, EquippedJobFlags: not JobFlags.None}
        && (mb.EquippedJobFlags & ~AllJobs) == 0 && Enum.IsDefined(mb.SlotType)
        && mb.RarityFlags != EquipmentRarityFlags.None && Enum.IsDefined(mb.RarityFlags);

    private static bool IsPlainGear(EquipmentMB? mb) => KnownGear(mb)
        && mb is {Category: EquipmentCategory.Normal, EquipmentSetId: 0, EquipmentExclusiveSkillDescriptionId: 0,
            ExclusiveEffectId: 0, EquipmentEvolutionId: 0, AfterLevelEvolutionEquipmentId: 0, AfterRarityEvolutionEquipmentId: 0,
            RarityFlags: <= EquipmentRarityFlags.S};

    private static bool IsPlainInstance(UserEquipmentDtoInfo e) =>
        string.IsNullOrEmpty(e.CharacterGuid) && e.ReinforcementLv == 0 && e.SphereUnlockedCount == 0
        && e.SphereId1 == 0 && e.SphereId2 == 0 && e.SphereId3 == 0 && e.SphereId4 == 0
        && e.LegendSacredTreasureLv == 0 && e.LegendSacredTreasureExp == 0
        && e.MatchlessSacredTreasureLv == 0 && e.MatchlessSacredTreasureExp == 0
        && e.BeforeSynchroEquipmentId == 0 && e.SetBaseSynchroGroupId == 0;

    private static long Count(UserSyncData data, Candidate c) => c.Instance == null
        ? data.GetUserItemCount(ItemType.Equipment, c.Gear.Id)
        : data.UserEquipmentDtoInfos?.Count(e => e.Guid == c.Instance.Guid && e.EquipmentId == c.Gear.Id) ?? 0;
}
