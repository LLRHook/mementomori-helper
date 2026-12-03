using TypeGen.Core.TypeAnnotations;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Data.Mission;

namespace MementoMori.Api.Models;

/// <summary>
/// Get mission info request
/// </summary>
[ExportTsClass]
public class ApiGetMissionInfoRequest
{
    public List<MissionGroupType> MissionGroupTypes { get; set; } = new();
}

/// <summary>
/// Get mission info response
/// </summary>
[ExportTsClass]
public class ApiGetMissionInfoResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public Dictionary<MissionGroupType, MissionInfo>? MissionInfoDict { get; set; }
}

/// <summary>
/// Claim mission reward request
/// </summary>
[ExportTsClass]
public class ApiClaimMissionRequest
{
    public List<long> MissionIds { get; set; } = new();
}

/// <summary>
/// Claim mission reward response
/// </summary>
[ExportTsClass]
public class ApiClaimMissionResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public AcquisitionMissionRewardInfo? RewardInfo { get; set; }
}

/// <summary>
/// Claim merit/activity reward request
/// </summary>
[ExportTsClass]
public class ApiClaimActivityRewardRequest
{
    public MissionGroupType MissionGroupType { get; set; }
    public long RequiredCount { get; set; }
}

/// <summary>
/// Claim merit/activity reward response
/// </summary>
[ExportTsClass]
public class ApiClaimActivityRewardResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public AcquisitionMissionRewardInfo? RewardInfo { get; set; }
}
