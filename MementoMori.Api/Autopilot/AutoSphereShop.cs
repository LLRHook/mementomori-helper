using MementoMori.Api.Extensions;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.Equipment;
using MementoMori.Ortega.Share.Data.ApiInterface.TradeShop;
using MementoMori.Ortega.Share.Data.DtoInfo;
using MementoMori.Ortega.Share.Data.Equipment;
using MementoMori.Ortega.Share.Master.Data;
using static MementoMori.Api.Autopilot.AutopilotExtensions;

namespace MementoMori.Api.Autopilot;

public partial class AutoSphereHandler
{
    private const int MaxRunePurchases = 10;
    private const long RuneTicketId = (long)ExchangePlaceItemType.SphereTicket;

    private async Task<bool> UpgradeMainStatRunesAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        var tabIds = TradeShopTabTable.GetArray().Where(t => t.TradeShopType == TradeShopType.Sphere && !t.IsHide
            && t.ConsumeItemInfos?.Any(i => i.ItemType == ItemType.ExchangePlaceItem && i.ItemId == RuneTicketId) == true)
            .Select(t => t.Id).ToHashSet();
        var prices = TradeShopSphereTable.GetArray().ToLookup(p => p.SphereLevel);
        var purchases = 0;
        long? tabId = null;

        try
        {
            while (PlanUpgrade(nm.UserSyncData, prices, tabIds.Count > 0 && purchases < MaxRunePurchases) is { } plan)
            {
                var rune = plan.Rune;
                var runeName = TextResourceTable.Get(rune.NameKey);
                if (plan.Price is { } price)
                {
                    if (tabId == null)
                    {
                        var shop = await nm.SendRequest<GetListRequest, GetListResponse>(new());
                        tabId = shop.TradeShopTabInfoList?.FirstOrDefault(t => tabIds.Contains(t.TradeShopTabId))?.TradeShopTabId;
                        if (tabId == null) tabIds.Clear();
                        // Re-evaluate the inventory and target after fetching the available shop tabs.
                        continue;
                    }

                    var tickets = nm.UserSyncData.GetUserItemCount(ItemType.ExchangePlaceItem, RuneTicketId);
                    var owned = nm.UserSyncData.GetUserItemCount(ItemType.Sphere, rune.Id);
                    var diamonds = nm.UserSyncData.GetUserItemCount(ItemType.CurrencyFree, isAnyCurrency: true);
                    var bought = await nm.SendRequestIfAsync<BuyItemRequest, BuyItemResponse>(new()
                    {
                        TradeShopTabId = tabId.Value, TradeShopSphereId = rune.Id, TradeSphereCount = 1
                    }, data => data.GetUserItemCount(ItemType.ExchangePlaceItem, RuneTicketId) == tickets
                        && data.GetUserItemCount(ItemType.Sphere, rune.Id) == owned
                        && data.GetUserItemCount(ItemType.Gold, 1) - (price.ConsumeItem2?.ItemCount ?? 0) >= ComposeGoldReserve
                        && CanApplyUpgrade(data, plan));
                    if (nm.UserSyncData.GetUserItemCount(ItemType.CurrencyFree, isAnyCurrency: true) < diamonds)
                    {
                        await _log.LogAsync(userId, "Rune purchases stopped after the diamond balance decreased.", "Error");
                        return false;
                    }

                    if (bought?.UserSyncData == null
                        || nm.UserSyncData.GetUserItemCount(ItemType.ExchangePlaceItem, RuneTicketId) != tickets - price.ConsumeItem1.ItemCount
                        || nm.UserSyncData.GetUserItemCount(ItemType.Sphere, rune.Id) != owned + 1)
                    {
                        await _log.LogAsync(userId, $"Rune shop did not confirm the ticket debit and receipt of {runeName} Lv{rune.Lv}.", "Warning");
                        return false;
                    }

                    purchases++;
                    await _log.LogAsync(userId, $"Bought {runeName} Lv{rune.Lv} for {price.ConsumeItem1.ItemCount} Rune Tickets and {price.ConsumeItem2?.ItemCount ?? 0} gold.");
                }

                var newSlots = (long[])plan.Slots.Clone();
                newSlots[plan.Index] = rune.Id;
                var socketed = await nm.SendRequestIfAsync<ChangeSphereRequest, ChangeSphereResponse>(
                    SocketRunesRequest(plan.Gear.Guid, newSlots),
                    data => data.GetUserItemCount(ItemType.Sphere, rune.Id) > 0 && CanApplyUpgrade(data, plan));
                var updated = nm.UserSyncData.UserEquipmentDtoInfos.Find(e => e.Guid == plan.Gear.Guid);
                if (socketed?.UserSyncData == null || updated == null || !updated.GetSphereIds().SequenceEqual(newSlots))
                {
                    await _log.LogAsync(userId, $"Rune socket change did not confirm {runeName} Lv{rune.Lv}.", "Warning");
                    return false;
                }

                var equipment = EquipmentTable.GetById(plan.Gear.EquipmentId);
                var previous = plan.PreviousLevel > 0 ? $"replacing Lv{plan.PreviousLevel}" : "filling an empty slot";
                await _log.LogAsync(userId, $"Socketed {runeName} Lv{rune.Lv} on {CharName(plan.CharacterId)}'s {equipment.SlotType}, {previous}.");
            }
        }
        catch (Exception ex) when (ex is not NetworkManager.ApiErrorException {MayHaveLostSession: true})
        {
            await _log.LogAsync(userId, $"Rune ticket upgrade stopped: {ex.Message}", "Warning");
            return false;
        }

        return true;
    }

    private sealed record RuneUpgrade(long CharacterId, UserEquipmentDtoInfo Gear, long[] Slots, int Index,
        long PreviousLevel, SphereMB Rune, TradeShopSphereMB? Price);

    private static bool CanApplyUpgrade(UserSyncData data, RuneUpgrade plan)
    {
        var current = data.UserEquipmentDtoInfos?.Find(e => e.Guid == plan.Gear.Guid);
        return current != null && current.CharacterGuid == plan.Gear.CharacterGuid && current.EquipmentId == plan.Gear.EquipmentId
            && current.SphereUnlockedCount > plan.Index && current.GetSphereIds().SequenceEqual(plan.Slots)
            && RuneTeam(data).Any(c => c.Guid == current.CharacterGuid);
    }

    private static List<UserCharacterDtoInfo> RuneTeam(UserSyncData data)
    {
        if (data.UserCharacterDtoInfos == null) return [];
        var boss = data.GetDeckCharacters(DeckUseContentType.Boss);
        return boss.Count > 0 ? boss : data.GetDeckCharacters(DeckUseContentType.Auto);
    }

    private static RuneUpgrade? PlanUpgrade(UserSyncData data, ILookup<int, TradeShopSphereMB> prices, bool canBuy)
    {
        if (data.UserEquipmentDtoInfos is not {Count: > 0} || data.UserItemDtoInfo == null) return null;

        var equipment = data.UserEquipmentDtoInfos.ToLookup(e => e.CharacterGuid);
        var team = RuneTeam(data).OrderByDescending(c => equipment[c.Guid]
            .Where(e => EquipmentTable.GetById(e.EquipmentId)?.SlotType == EquipmentSlotType.Weapon)
            .Select(e => (e.ReinforcementLv, EquipmentTable.GetById(e.EquipmentId).PerformancePoint))
            .DefaultIfEmpty().Max());
        var tickets = canBuy ? data.GetUserItemCount(ItemType.ExchangePlaceItem, RuneTicketId) : 0;
        var gold = data.GetUserItemCount(ItemType.Gold, 1);

        foreach (var character in team)
        {
            var stat = CharacterTable.GetById(character.CharacterId)?.JobFlags switch
            {
                JobFlags.Warrior => BaseParameterType.Muscle,
                JobFlags.Sniper => BaseParameterType.Energy,
                JobFlags.Sorcerer => BaseParameterType.Intelligence,
                _ => (BaseParameterType?)null
            };
            if (stat == null) continue;

            var runes = SphereTable.GetArray().Where(s => s.IsAttackType && s.BaseParameterChangeInfo?.BaseParameterType == stat)
                .OrderByDescending(s => s.Lv);
            foreach (var rune in runes)
            {
                TradeShopSphereMB? price = null;
                if (data.GetUserItemCount(ItemType.Sphere, rune.Id) <= 0)
                {
                    var costs = prices[(int)rune.Lv];
                    price = costs.Count() == 1 ? costs.Single() : null;
                    if (price == null || !IsRuneTicketPrice(price) || tickets < price.ConsumeItem1.ItemCount
                        || gold - (price.ConsumeItem2?.ItemCount ?? 0) < ComposeGoldReserve) continue;
                }

                var best = equipment[character.Guid].Where(e => e.SphereUnlockedCount > 0 && !string.IsNullOrEmpty(e.Guid)
                        && IsAttackSlot(EquipmentTable.GetById(e.EquipmentId)?.SlotType))
                    .Select(e => FindRuneSlot(character.CharacterId, e, rune, price))
                    .OfType<RuneUpgrade>()
                    .MinBy(target => target.PreviousLevel);
                if (best != null) return best;
            }
        }

        return null;
    }

    private static RuneUpgrade? FindRuneSlot(long characterId, UserEquipmentDtoInfo gear, SphereMB rune, TradeShopSphereMB? price)
    {
        var slots = gear.GetSphereIds();
        var slotted = slots.Select(SphereTable.GetById).ToArray();
        var sameCategory = Array.FindIndex(slotted, s => s?.CategoryId == rune.CategoryId);
        if (slots.Where((id, i) => id != 0 && slotted[i] == null).Any()
            || slotted.Count(s => s?.CategoryId == rune.CategoryId) > 1) return null;

        var index = Enumerable.Range(0, (int)Math.Min(slots.Length, gear.SphereUnlockedCount))
            .Where(i => (sameCategory < 0 || i == sameCategory) && (slotted[i]?.Lv ?? 0) < rune.Lv)
            .OrderBy(i => slotted[i]?.Lv ?? 0)
            .FirstOrDefault(-1);
        return index < 0 ? null : new(characterId, gear, slots, index, slotted[index]?.Lv ?? 0, rune, price);
    }

    private static bool IsRuneTicketPrice(TradeShopSphereMB price) =>
        price.ConsumeItem1 is {ItemType: ItemType.ExchangePlaceItem, ItemId: RuneTicketId, ItemCount: > 0}
        && (price.ConsumeItem2 is null or {ItemType: ItemType.Gold, ItemId: 1, ItemCount: > 0});

    private static bool IsAttackSlot(EquipmentSlotType? slot) =>
        slot is EquipmentSlotType.Weapon or EquipmentSlotType.Sub or EquipmentSlotType.Gauntlet;

    private static ChangeSphereRequest SocketRunesRequest(string guid, long[] slots) => new()
    {
        SphereChangeInfos = [new() {EquipmentGuid = guid, SphereId1 = slots[0], SphereId2 = slots[1], SphereId3 = slots[2], SphereId4 = slots[3]}]
    };
}
