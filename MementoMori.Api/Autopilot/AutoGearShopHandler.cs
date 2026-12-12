using MementoMori.Api.Extensions;
using MementoMori.Api.Handlers;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface.TradeShop;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Data.TradeShop;
using MementoMori.Ortega.Share.Master.Data;
using static MementoMori.Api.Autopilot.AutopilotExtensions;

namespace MementoMori.Api.Autopilot;

[RegisterTransient]
[AutoConstructor]
public partial class AutoGearShopHandler : IGameActionHandler
{
    private const int MaxPurchases = 3;
    private const long FragmentId = 2;
    private const long HolyFragmentId = 3;
    private readonly JobLogger _log;

    public string ActionName => "Buy gear upgrades";

    public async Task ExecuteAsync(AccountContext context)
    {
        var nm = context.NetworkManager;
        var userId = context.AccountInfo.UserId;
        for (var i = 0; i < MaxPurchases; i++)
        {
            var sequence = nm.RequestSequence;
            var catalog = await nm.SendRequest<GetListRequest, GetListResponse>(new());
            if (FindPurchase(nm.UserSyncData, catalog.TradeShopTabInfoList) is not { } purchase) return;

            var gearId = purchase.Offer.Gear.Id;
            var before = OwnedSpareCount(nm.UserSyncData, gearId);
            var confirmed = false;
            var result = await nm.SendRequestIfAsync<BuyItemRequest, BuyItemResponse>(new()
            {
                TradeShopTabId = purchase.Offer.TabId,
                TradeShopItemInfos =
                [
                    new()
                    {
                        TradeShopItemId = purchase.Offer.Item.TradeShopItemId,
                        DedicatedItemId = purchase.Offer.Item.DedicatedItemId,
                        TradeCount = 1
                    }
                ]
            }, _ => nm.RequestSequence == sequence + 1, delta =>
            {
                confirmed = delta != null && OwnedSpareCount(nm.UserSyncData, gearId) > before;
            });
            if (result == null) return;
            if (!confirmed)
            {
                await _log.LogAsync(userId, $"Gear shop did not confirm receipt of {EquipName(gearId)}. Stopping.", "Warning");
                return;
            }

            var cost = string.Join(" + ", purchase.Offer.Price.Select(item =>
                $"{item.ItemCount:N0} {(item.ItemId == FragmentId ? "Fragments" : "Holy Fragments")}"));
            await _log.LogAsync(userId, $"Gear shop bought {EquipName(gearId)} for {CharName(purchase.CharacterId)} ({cost}).");
        }
    }

    private static (Offer Offer, long CharacterId)? FindPurchase(UserSyncData data, List<TradeShopTabInfo>? catalog)
    {
        if (catalog == null || data.UserDeckDtoInfos == null || data.UserCharacterDtoInfos == null
            || data.UserEquipmentDtoInfos == null || data.UserItemDtoInfo == null) return null;

        var offers = catalog.Where(tab => tab.TradeShopTabId is 2 or 3)
            .OrderBy(tab => tab.TradeShopTabId)
            .SelectMany(tab => (tab.TradeShopItems ?? []).Select(item => EligibleOffer(data, tab.TradeShopTabId, item)))
            .OfType<Offer>().OrderByDescending(offer => offer.Gear.PerformancePoint).ToList();
        if (offers.Count == 0) return null;

        var deckGuids = data.UserDeckDtoInfos
            .Where(deck => deck.DeckUseContentType is >= DeckUseContentType.Auto and <= DeckUseContentType.BattleLeagueDefense)
            .OrderBy(deck => deck.DeckUseContentType != DeckUseContentType.Boss)
            .ThenBy(deck => deck.DeckUseContentType)
            .SelectMany(deck => deck.GetUserCharacterGuids()).Distinct();
        var characters = data.UserCharacterDtoInfos.ToLookup(character => character.Guid);
        var decked = deckGuids.SelectMany(guid => characters[guid]).ToList();
        var deckedGuids = decked.Select(character => character.Guid).ToHashSet();
        if (data.UserEquipmentDtoInfos.Any(gear => deckedGuids.Contains(gear.CharacterGuid)
            && EquipmentTable.GetById(gear.EquipmentId) == null)) return null;

        var stock = data.UserItemDtoInfo.Where(item => item.ItemType == ItemType.Equipment && item.ItemCount > 0)
            .GroupBy(item => item.ItemId).ToDictionary(group => group.Key, group => group.Sum(item => item.ItemCount));
        foreach (var gear in data.UserEquipmentDtoInfos.Where(gear => string.IsNullOrEmpty(gear.CharacterGuid)))
            stock[gear.EquipmentId] = stock.GetValueOrDefault(gear.EquipmentId) + 1;
        var spares = stock.Keys.Select(EquipmentTable.GetById).OfType<EquipmentMB>()
            .OrderByDescending(gear => gear.PerformancePoint).ToList();

        // Allocate owned spares in deck order. One spare can fill one slot, even for a character in several decks.
        foreach (var character in decked)
        {
            var master = CharacterTable.GetById(character.CharacterId);
            if (master == null || (data.IsLevelLinkMember(character.Guid) && data.UserLevelLinkDtoInfo == null)) continue;
            var level = data.GetEffectiveLevel(character);
            foreach (var (slot, worn) in data.GetEquipmentBySlot(character.Guid))
            {
                var power = worn == null ? -1 : EquipmentTable.GetById(worn.EquipmentId).PerformancePoint;
                var spare = spares.FirstOrDefault(gear => stock[gear.Id] > 0
                    && IsEquipmentUpgrade(gear, slot, master.JobFlags, level, power));
                if (spare != null)
                {
                    stock[spare.Id]--;
                    power = spare.PerformancePoint;
                }

                var upgrade = offers.FirstOrDefault(offer =>
                    IsEquipmentUpgrade(offer.Gear, slot, master.JobFlags, level, power));
                if (upgrade != null) return (upgrade, character.CharacterId);
            }
        }

        return null;
    }

    private static Offer? EligibleOffer(UserSyncData data, long tabId, TradeShopItem item)
    {
        if (item.Disabled || item.IsSoldOut() || item.TradeShopItemId <= 0 || item.RequiredCharacterId != 0
            || item.GiveItem is not {ItemType: ItemType.Equipment, ItemId: > 0, ItemCount: 1}) return null;

        var price = new[] {item.ConsumeItem1, item.ConsumeItem2}.OfType<UserItem>().ToArray();
        if (price.Length == 0 || price.Any(part => part is not
                {ItemType: ItemType.ExchangePlaceItem, ItemId: FragmentId or HolyFragmentId, ItemCount: > 0})
            || price.GroupBy(part => part.ItemId).Any(parts =>
                data.GetUserItemCount(ItemType.ExchangePlaceItem, parts.Key) < parts.Sum(part => part.ItemCount))) return null;

        var gear = EquipmentTable.GetById(item.GiveItem.ItemId);
        return gear is {IsIgnore: not true, EquipmentLv: > 0} ? new(tabId, item, gear, price) : null;
    }

    private static long OwnedSpareCount(UserSyncData data, long gearId) =>
        data.GetUserItemCount(ItemType.Equipment, gearId) +
        (data.UserEquipmentDtoInfos?.Count(gear => gear.EquipmentId == gearId && string.IsNullOrEmpty(gear.CharacterGuid)) ?? 0);

    private sealed record Offer(long TabId, TradeShopItem Item, EquipmentMB Gear, UserItem[] Price);
}
