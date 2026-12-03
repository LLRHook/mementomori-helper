using TypeGen.Core.TypeAnnotations;

namespace MementoMori.Api.Models;

/// <summary>
/// Player world info
/// </summary>
[ExportTsClass]
public class PlayerWorldDto
{
    public long WorldId { get; set; }
    public long PlayerId { get; set; }
    public string WorldName { get; set; } = string.Empty;
    public long LastLoginTime { get; set; }
}

/// <summary>
/// Player info
/// </summary>
[ExportTsClass]
public class PlayerInfoDto
{
    public long PlayerId { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    public int Level { get; set; }
    public long WorldId { get; set; }
}
