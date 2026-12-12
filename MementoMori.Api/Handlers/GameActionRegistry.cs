using System.Collections.ObjectModel;

namespace MementoMori.Api.Handlers;

/// <summary>
/// Game action registry - manages all available game actions and their metadata
/// </summary>
public static class GameActionRegistry
{
    /// <summary>
    /// Action metadata
    /// </summary>
    public class GameActionMetadata
    {
        public string ActionKey { get; set; } = string.Empty;
        public Type HandlerType { get; set; } = typeof(IGameActionHandler);
        public string LocalizationKey { get; set; } = string.Empty;
    }

    public static string GetActionKey(Type t) => t.Name.EndsWith("Handler") ? t.Name[..^7] : t.Name;

    private static readonly Dictionary<string, GameActionMetadata> _actions = typeof(GameActionRegistry).Assembly
        .GetTypes()
        .Where(t => typeof(IGameActionHandler).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract)
        .Select(t =>
        {
            var actionKey = GetActionKey(t);
            return new GameActionMetadata
            {
                ActionKey = actionKey,
                HandlerType = t,
                LocalizationKey = $"ACTION_{actionKey}"
            };
        })
        .ToDictionary(m => m.ActionKey);

    /// <summary>
    /// Get all actions
    /// </summary>
    public static ReadOnlyDictionary<string, GameActionMetadata> AllActions => new(_actions);

    /// <summary>
    /// Default action list of the daily jobs (in the original order)
    /// </summary>
    public static readonly List<string> DefaultDailyActionKeys = new List<Type>
    {
        typeof(DailyLoginBonusHandler),
        typeof(VipDailyGiftHandler),
        typeof(MonthlyBoostHandler),
        typeof(AutoBattleRewardHandler),
        typeof(FriendPointTransferHandler),
        typeof(PresentReceiveHandler),
        typeof(EquipmentReinforcementHandler),
        typeof(SmeltJunkGearHandler),
        typeof(BossQuickBattleHandler),
        typeof(InfiniteTowerHandler),
        typeof(BossHighSpeedBattleHandler),
        typeof(GvgRewardHandler),
        typeof(GuildCheckinHandler),
        typeof(GuildRaidBattleHandler),
        typeof(GuildTowerHandler),
        typeof(FriendManageHandler),
        typeof(AchievementRewardHandler),
        typeof(BountyQuestRewardHandler),
        typeof(BountyQuestDispatchHandler),
        typeof(DungeonBattleHandler),
        typeof(MissionRewardHandler),
        typeof(AutoUseItemsHandler),
        typeof(FreeGachaHandler),
        typeof(AutoUseItemsHandler), // again on purpose: free gacha can give items that are auto-used
        typeof(CharacterRankUpHandler),
        // Freebies: rewards that are only claimed and never cost anything
        typeof(Freebies.CharacterStoryRewardHandler),
        typeof(Freebies.FriendMissionRewardHandler),
        typeof(Freebies.PanelBingoRewardHandler),
        typeof(Freebies.PopularityVoteRewardHandler),
        typeof(Freebies.RentalRaidShareRewardHandler),
        typeof(Freebies.EquipmentSynchroMissionHandler)
    }.Select(GetActionKey).ToList();

    /// <summary>
    /// Default action list of the hourly jobs (in the original order)
    /// </summary>
    public static readonly List<string> DefaultHourlyActionKeys = new List<Type>
    {
        typeof(DailyLoginBonusHandler),
        typeof(BountyQuestDispatchHandler),
        typeof(PresentReceiveHandler),
        typeof(AutoBattleRewardHandler),
        typeof(GuildRaidBattleHandler),
        typeof(GuildTowerHandler),
        typeof(GvgRewardHandler),
        typeof(FriendPointTransferHandler),
        typeof(BountyQuestRewardHandler),
        typeof(MissionRewardHandler),
        typeof(FreeGachaHandler),
        typeof(AutoUseItemsHandler),
        typeof(BookSortAutoHandler)
    }.Select(GetActionKey).ToList();

    /// <summary>
    /// Get the metadata by action key
    /// </summary>
    public static GameActionMetadata? GetMetadata(string actionKey)
    {
        return _actions.TryGetValue(actionKey, out var metadata) ? metadata : null;
    }
}
