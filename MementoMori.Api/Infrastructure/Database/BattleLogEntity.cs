using FreeSql.DataAnnotations;

namespace MementoMori.Api.Infrastructure.Database;

/// <summary>
/// Battle log entity - stores battle results
/// </summary>
public class BattleLogEntity
{
    /// <summary>
    /// Unique battle identifier (BattleToken)
    /// </summary>
    [Column(IsPrimary = true, IsIdentity = false)]
    public string BattleToken { get; set; } = string.Empty;

    /// <summary>
    /// User ID
    /// </summary>
    public long UserId { get; set; }

    /// <summary>
    /// Record creation time
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Battle type (1=Auto, 2=Boss, 3=GuildBattle, 5=BattleLeague, 6=LegendLeague, 7=LocalRaid, 8=TowerBattle, 9=DungeonBattle, 11=GuildRaid, 12=GuildTower)
    /// </summary>
    public int BattleType { get; set; }

    /// <summary>
    /// Stage ID (optional)
    /// </summary>
    public long? QuestId { get; set; }

    /// <summary>
    /// Whether the battle was won
    /// </summary>
    public bool IsWin { get; set; }

    /// <summary>
    /// Number of turns at the end
    /// </summary>
    public int EndTurn { get; set; }

    /// <summary>
    /// Battle duration (milliseconds)
    /// </summary>
    public long BattleDurationMs { get; set; }

    /// <summary>
    /// API source path
    /// </summary>
    public string ApiUri { get; set; } = string.Empty;

    /// <summary>
    /// Full battle data (JSON format)
    /// </summary>
    [Column(StringLength = -1)] // TEXT type
    public string BattleDataJson { get; set; } = string.Empty;
}
