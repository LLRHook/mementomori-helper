namespace MementoMori.Api.Models;

/// <summary>
/// Player config item key name constants
/// </summary>
public static class SettingKeys
{
    /// <summary>
    /// Auto job config
    /// </summary>
    public const string AutoJob = "autojob";

    /// <summary>
    /// Shop config
    /// </summary>
    public const string Shop = "shop";

    /// <summary>
    /// Dungeon battle config
    /// </summary>
    public const string DungeonBattle = "dungeonbattle";

    /// <summary>
    /// Item config
    /// </summary>
    public const string Items = "items";

    /// <summary>
    /// Local Raid config
    /// </summary>
    public const string LocalRaid = "localraid";

    /// <summary>
    /// Bounty quest auto config
    /// </summary>
    public const string BountyQuestAuto = "bountyquestauto";

    /// <summary>
    /// Friend management config
    /// </summary>
    public const string FriendManage = "friendmanage";

    /// <summary>
    /// Guild tower config
    /// </summary>
    public const string GuildTower = "guildtower";

    /// <summary>
    /// Gacha config (keeps the key names the frontend already uses, to avoid invalidating old data)
    /// </summary>
    public const string Gacha = "gachaconfig";

    /// <summary>
    /// Arena config
    /// </summary>
    public const string BattleLeague = "battleleague";

    /// <summary>
    /// Legend League config
    /// </summary>
    public const string LegendLeague = "legendleague";

    /// <summary>
    /// Bounty quest config (refresh count, etc.)
    /// </summary>
    public const string BountyQuest = "bountyquest";

    /// <summary>
    /// Legacy aggregate config key, used only to read old data; new code reads and writes by the per-item keys above
    /// </summary>
    public const string LegacyPlayerOption = "PlayerOption";
}
