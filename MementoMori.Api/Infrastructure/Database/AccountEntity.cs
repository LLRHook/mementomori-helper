using FreeSql.DataAnnotations;

namespace MementoMori.Api.Infrastructure.Database;

/// <summary>
/// Player account entity - persistent storage
/// </summary>
public class AccountEntity
{
    /// <summary>
    /// Unique player ID
    /// </summary>
    [Column(IsPrimary = true, IsIdentity = false)]
    public long UserId { get; set; }

    /// <summary>
    /// Client key
    /// </summary>
    public string ClientKey { get; set; } = string.Empty;

    /// <summary>
    /// Player note / display name
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// Whether to log in automatically at startup; null/true = automatic login, false = manual login only
    /// (AutoLogin from the legacy appsettings.user.json; new accounts default to null)
    /// </summary>
    public bool? AutoLogin { get; set; }

    /// <summary>
    /// Last login time
    /// </summary>
    public DateTime? LastLoginTime { get; set; }

    /// <summary>
    /// World ID of the last login
    /// </summary>
    public long? CurrentWorldId { get; set; }

    /// <summary>
    /// Ortega AccessToken (reused to keep the session after a restart)
    /// </summary>
    public string OrtegaAccessToken { get; set; } = string.Empty;

    /// <summary>
    /// Game API Host of the previous session (used to restore it directly after a restart)
    /// </summary>
    public string GameApiHost { get; set; } = string.Empty;

    /// <summary>
    /// Unique Ortega device identifier (avoids session conflicts between devices in different locations)
    /// </summary>
    public string OrtegaUuid { get; set; } = string.Empty;
}
