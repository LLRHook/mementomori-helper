using System.Text.Json.Serialization;
using FreeSql.DataAnnotations;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Autopilot;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GrowthKind
{
    Level, LevelLink, Equip, Reinforce, Quest, Tower, RankUp, Gacha, Team, Friend, Reward, Info
}

/// <summary>
/// Growth log: one entry each time the bot actually makes the account stronger; the UI uses it to show the bot is working
/// </summary>
[Index("idx_growth_user_time", "UserId,Time")]
public class GrowthEventEntity
{
    [Column(IsPrimary = true, IsIdentity = true)]
    public long Id { get; set; }

    public long UserId { get; set; }
    public DateTime Time { get; set; }

    [Column(MapType = typeof(string))]
    public GrowthKind Kind { get; set; }

    [Column(StringLength = -1)]
    public string Text { get; set; } = string.Empty;
}

/// <summary>
/// Progress snapshot at the end of each autopilot round, used to draw the progress curve
/// </summary>
[Index("idx_snapshot_user_time", "UserId,Time")]
public class ProgressSnapshotEntity
{
    [Column(IsPrimary = true, IsIdentity = true)]
    public long Id { get; set; }

    public long UserId { get; set; }
    public DateTime Time { get; set; }
    public long QuestId { get; set; }
    public string QuestName { get; set; } = string.Empty;
    public long LinkLevel { get; set; }
    public long PlayerRank { get; set; }
    public long Gold { get; set; }
    public long Diamonds { get; set; }

    /// <summary>Main-quest team power</summary>
    public long Power { get; set; }

    /// <summary>TowerType -> highest floor, JSON</summary>
    [Column(StringLength = -1)]
    public string TowersJson { get; set; } = "{}";
}

/// <summary>
/// Character tiers the user changed in the UI (global, not per account)
/// </summary>
public class TierOverrideEntity
{
    [Column(IsPrimary = true)]
    public long CharacterId { get; set; }

    public string Tier { get; set; } = string.Empty;
}

/// <summary>
/// Autopilot config: everything off by default; the user picks the steps to run
/// </summary>
public class AutopilotConfig
{
    public bool Enabled { get; set; }
    public string Cron { get; set; } = "0 30 * ? * *";

    /// <summary>Enabled steps (the handler ActionKey); execution order is decided by AutopilotSteps</summary>
    public List<string> Steps { get; set; } = new();

    /// <summary>Allow gacha with free diamonds; off by default, only gacha tickets are used</summary>
    public bool GachaSpendDiamonds { get; set; }

    /// <summary>Minimum free diamonds to keep after gacha</summary>
    public long GachaDiamondReserve { get; set; } = 3000;

    /// <summary>Minimum tier of a rate-up character worth spending diamonds on: 4 = S, 5 = SS</summary>
    public int GachaMinPickupTier { get; set; } = 4;

    /// <summary>
    /// When free diamonds exceed this number, the surplus is also spent on regular/non-S banners (they can still yield S/SS). 0 = off
    /// </summary>
    public long GachaSurplusAbove { get; set; }

    /// <summary>After clearing a main-quest stage, upload the team/equipment to tamamo.dev (with player ID/name/level); on by default, no key needed</summary>
    public bool UploadClears { get; set; } = true;

    /// <summary>When level-up materials run short, top up with the 1/2-hour idle-reward items; off by default</summary>
    public bool UseRewardTickets { get; set; }

    /// <summary>Allow consuming low-tier characters of the same element when ranking up (not just duplicate cards)</summary>
    public bool RankUpWithFodder { get; set; } = true;

    /// <summary>
    /// With RankUpWithFodder off, same-element fodder up to this rarity is still used, and only toward SR+ (the first rarity whose
    /// level cap passes 100, see AutoPromoteBase). Default R+: R+ → SR takes two R+ of the same element. None = duplicates only.
    /// </summary>
    public CharacterRarityFlags RankUpFodderMaxRarity { get; set; } = CharacterRarityFlags.RPlus;
}
