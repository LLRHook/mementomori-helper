using MementoMori.Ortega.Share.Data.LocalRaid;
using TypeGen.Core.TypeAnnotations;

namespace MementoMori.Api.Models;

/// <summary>
/// LocalRaid session state
/// </summary>
[ExportTsClass]
public class LocalRaidSessionState
{
    /// <summary>
    /// Whether connected to MagicOnion
    /// </summary>
    public bool IsConnected { get; set; }
    
    /// <summary>
    /// Whether in a room
    /// </summary>
    public bool IsInRoom { get; set; }
    
    /// <summary>
    /// Current room info
    /// </summary>
    public LocalRaidPartyInfo? CurrentRoom { get; set; }
}

/// <summary>
/// LocalRaid error info
/// </summary>
[ExportTsClass]
public class LocalRaidError
{
    /// <summary>
    /// Error code
    /// </summary>
    public int ErrorCode { get; set; }
    
    /// <summary>
    /// Error message
    /// </summary>
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Session info
/// </summary>
[ExportTsClass]
public class LocalRaidSessionInfo
{
    /// <summary>
    /// User ID
    /// </summary>
    public long UserId { get; set; }
    
    /// <summary>
    /// Player ID
    /// </summary>
    public long PlayerId { get; set; }
    
    /// <summary>
    /// Player name
    /// </summary>
    public string PlayerName { get; set; } = string.Empty;
    
    /// <summary>
    /// Whether connected
    /// </summary>
    public bool IsConnected { get; set; }
}
