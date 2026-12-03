using FreeSql.DataAnnotations;

namespace MementoMori.Api.Infrastructure.Database;

/// <summary>
/// Player setting entity - stores various config sub-items (such as AutoJob, Shop, etc.)
/// </summary>
public class PlayerSettingEntity
{
    /// <summary>
    /// Player ID
    /// </summary>
    [Column(IsPrimary = true)]
    public long UserId { get; set; }

    /// <summary>
    /// Config sub-item key (e.g. 'AutoJob', 'Shop')
    /// </summary>
    [Column(IsPrimary = true)]
    public string SettingKey { get; set; } = string.Empty;

    /// <summary>
    /// JSON-serialized config content
    /// </summary>
    [Column(StringLength = -1)] // TEXT type, unlimited length
    public string JsonValue { get; set; } = string.Empty;

    /// <summary>
    /// Last update time
    /// </summary>
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}
