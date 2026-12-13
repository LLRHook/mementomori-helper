using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.TreasureChest;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using static MementoMori.Api.Autopilot.AutopilotExtensions;

namespace MementoMori.Api.Autopilot;

internal static class WitchInvitation
{
    internal const long ChestId = 26;
    private const long RewardId = 29;

    internal static bool IsSupported(TreasureChestMB chest) =>
        chest.Id == ChestId && chest.IsIgnore != true && chest.ChestKeyItemId == 0 && chest.MinOpenCount == 1
        && chest.TreasureChestLotteryType == TreasureChestLotteryType.SelectCharacter
        && chest.TreasureChestItemIdList is [RewardId]
        && Masters.TreasureChestItemTable.GetById(RewardId) is
            {IsIgnore: not true, LotteryRewardId: RewardId, TreasureChestItemListType: TreasureChestItemListType.GachaLotteryItemList};

    internal static IReadOnlyList<CharacterMB> Choices(IReadOnlyList<TreasureChestReward>? rewards)
    {
        if (rewards == null || rewards.Any(reward => reward?.Item == null
            || reward.Item is {ItemType: ItemType.Character} item && (item.ItemId <= 0 || item.ItemCount != 1)))
            return [];

        return rewards.Where(r => r.Item.ItemType == ItemType.Character).Select(r => r.Item.ItemId).Distinct()
            .Select(Masters.CharacterTable.GetById)
            .Where(c => c is {IsIgnore: not true, RarityFlags: CharacterRarityFlags.SR, ElementType: not ElementType.None})
            .ToList();
    }

    internal static (long CharacterId, string Reason) Pick(UserSyncData data, TierListService tiers, bool withFodder,
        IReadOnlyList<CharacterMB> choices)
    {
        if (data.UserCharacterDtoInfos == null || choices.Count == 0) return (0, "");

        var fodder = SsrFodder.For(data, tiers, withFodder);
        var balance = fodder.BalanceByElement();
        var ranked = choices.OrderByDescending(c => tiers.Score(c.Id))
            .ThenByDescending(c => balance[c.ElementType].Shortfall).ThenBy(c => c.Id).ToList();
        if (withFodder)
        {
            var choiceSet = choices.Select(c => c.Id).ToHashSet();
            var pairs = data.UserCharacterDtoInfos.Where(c => c.RarityFlags == CharacterRarityFlags.SR && choiceSet.Contains(c.CharacterId));
            var best = (from demand in fodder.Demands.Values
                        where demand.Available.Count < demand.Need
                        from pair in pairs.Where(c => SsrFodder.IsSpecial(demand.Element)
                            ? fodder.CanUseDuplicate(demand.Target, c)
                            : fodder.CanUseOther(demand.Target, c)).GroupBy(c => c.CharacterId)
                        // An extra copy increases the number of eligible pairs only for an odd count.
                        where pair.Count() % 2 == 1
                        let immediate = demand.Available.Count + 1 == demand.Need
                        orderby immediate descending, balance[demand.Element].Shortfall descending, pair.Key
                        select new {CharacterId = pair.Key, Demand = demand, Immediate = immediate}).FirstOrDefault();
            if (best != null)
            {
                if (!best.Immediate)
                {
                    var owned = data.UserCharacterDtoInfos.Select(c => c.CharacterId).ToHashSet();
                    var unowned = ranked.FirstOrDefault(c => tiers.Score(c.Id) >= 3 && !owned.Contains(c.Id));
                    if (unowned != null)
                        return (unowned.Id, $"unowned tier {tiers.GetTier(unowned.Id)} character");
                }

                var reason = best.Immediate ? "can complete an SR pair and enable SSR for" : "can complete an SR+ fodder pair for";
                return (best.CharacterId, $"{reason} {CharName(best.Demand.Target.CharacterId)}");
            }
        }

        var fallback = ranked[0];
        return (fallback.Id, $"tier {tiers.GetTier(fallback.Id) ?? "unranked"}, {fallback.ElementType} SR+ shortfall {balance[fallback.ElementType].Shortfall}");
    }
}
