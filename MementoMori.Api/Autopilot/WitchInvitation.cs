using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Master.Data;
using static MementoMori.Api.Autopilot.AutopilotExtensions;

namespace MementoMori.Api.Autopilot;

internal static class WitchInvitation
{
    internal const long ChestId = 26;
    private const long RewardId = 29;

    // The client master names reward 29 but does not include its members.
    // Match the published Invitation pool against the Character master before selecting.
    // https://altema.jp/mememori/majyosyoutaijyo
    private static readonly long[] ChoiceIds = [5, 6, 7, 8, 10, 15, 16, 17, 18, 20, 25, 26, 27, 28, 29, 35, 36, 37, 38, 39, 41, 46];

    internal static bool IsSupported(TreasureChestMB chest) =>
        chest.Id == ChestId && chest.IsIgnore != true && chest.ChestKeyItemId == 0 && chest.MinOpenCount == 1
        && chest.TreasureChestLotteryType == TreasureChestLotteryType.SelectCharacter
        && chest.TreasureChestItemIdList is [RewardId]
        && Masters.TreasureChestItemTable.GetById(RewardId) is
            {IsIgnore: not true, LotteryRewardId: RewardId, TreasureChestItemListType: TreasureChestItemListType.GachaLotteryItemList};

    internal static (long CharacterId, string Reason) Pick(UserSyncData data, TierListService tiers, bool withFodder)
    {
        if (data.UserCharacterDtoInfos == null) return (0, "");

        var choices = ChoiceIds.Select(Masters.CharacterTable.GetById)
            .Where(c => c is {IsIgnore: not true, RarityFlags: CharacterRarityFlags.SR, ElementType: not ElementType.None})
            .ToList();
        if (choices.Count == 0) return (0, "");

        var fodder = SsrFodder.For(data, tiers, withFodder);
        var balance = fodder.BalanceByElement();
        if (withFodder)
        {
            var choiceSet = choices.Select(c => c.Id).ToHashSet();
            var pairs = data.UserCharacterDtoInfos.Where(c => c.RarityFlags == CharacterRarityFlags.SR && choiceSet.Contains(c.CharacterId));
            var best = (from demand in fodder.Demands.Values
                        where balance[demand.Element].Shortfall > 0 && demand.Available.Count < demand.Need
                        from pair in pairs.Where(c => SsrFodder.IsSpecial(demand.Element)
                            ? fodder.CanUseDuplicate(demand.Target, c)
                            : fodder.CanUseOther(demand.Target, c)).GroupBy(c => c.CharacterId)
                        where pair.Count() % 2 == 1
                        let immediate = demand.Available.Count + 1 == demand.Need
                        orderby immediate descending, balance[demand.Element].Shortfall descending, pair.Key
                        select new {CharacterId = pair.Key, Demand = demand, Immediate = immediate}).FirstOrDefault();
            if (best != null)
            {
                var reason = best.Immediate ? "can complete an SR pair and enable SSR for" : "can complete an SR+ fodder pair for";
                return (best.CharacterId, $"{reason} {CharName(best.Demand.Target.CharacterId)}");
            }
        }

        var fallback = choices.OrderByDescending(c => tiers.Score(c.Id))
            .ThenByDescending(c => balance[c.ElementType].Shortfall).ThenBy(c => c.Id).First();
        return (fallback.Id, $"tier {tiers.GetTier(fallback.Id) ?? "unranked"}, {fallback.ElementType} SR+ shortfall {balance[fallback.ElementType].Shortfall}");
    }
}
