using MementoMori.Ortega.Share.Enums;
using TypeGen.Core.TypeAnnotations;

namespace MementoMori.Api.Models;

/// <summary>
/// Start auto main-stage farming request
/// </summary>
[ExportTsClass]
public class StartAutoBossRequest
{
    /// <summary>
    /// Target stage ID (optional; 0 or unset means unlimited)
    /// </summary>
    public long? TargetQuestId { get; set; }
}

/// <summary>
/// Start auto tower climbing request
/// </summary>
[ExportTsClass]
public class StartAutoTowerRequest
{
    /// <summary>
    /// Target tower type
    /// </summary>
    public TowerType TowerType { get; set; } = TowerType.Infinite;

    /// <summary>
    /// Target floor (optional; 0 or unset means unlimited)
    /// </summary>
    public long? TargetFloor { get; set; }
}

/// <summary>
/// Background task status
/// </summary>
[ExportTsClass]
public class BackgroundTaskStatus
{
    /// <summary>
    /// Whether auto main-stage farming is running
    /// </summary>
    public bool IsAutoBossRunning { get; set; }

    /// <summary>
    /// Whether auto tower climbing is running
    /// </summary>
    public bool IsAutoTowerRunning { get; set; }

    /// <summary>
    /// Current progress of auto main-stage farming
    /// </summary>
    public AutoBossProgress? AutoBossProgress { get; set; }

    /// <summary>
    /// Current progress of auto tower climbing
    /// </summary>
    public AutoTowerProgress? AutoTowerProgress { get; set; }
}

/// <summary>
/// Auto main-stage farming progress
/// </summary>
[ExportTsClass]
public class AutoBossProgress
{
    /// <summary>
    /// Currently challenged stage ID
    /// </summary>
    public long CurrentQuestId { get; set; }

    /// <summary>
    /// Total challenge count
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>
    /// Win count
    /// </summary>
    public int WinCount { get; set; }

    /// <summary>
    /// Error count
    /// </summary>
    public int ErrorCount { get; set; }

    /// <summary>
    /// Whether completed
    /// </summary>
    public bool IsCompleted { get; set; }

    /// <summary>
    /// Latest log message
    /// </summary>
    public string? LastMessage { get; set; }
}

/// <summary>
/// Auto tower climbing progress
/// </summary>
[ExportTsClass]
public class AutoTowerProgress
{
    /// <summary>
    /// Target tower type
    /// </summary>
    public TowerType TowerType { get; set; }

    /// <summary>
    /// Floor currently being challenged
    /// </summary>
    public long CurrentFloor { get; set; }

    /// <summary>
    /// Total challenge count
    /// </summary>
    public int TotalCount { get; set; }

    /// <summary>
    /// Win count
    /// </summary>
    public int WinCount { get; set; }

    /// <summary>
    /// Error count
    /// </summary>
    public int ErrorCount { get; set; }

    /// <summary>
    /// Floors cleared today (for elemental towers)
    /// </summary>
    public int TodayClearCount { get; set; }

    /// <summary>
    /// Whether completed
    /// </summary>
    public bool IsCompleted { get; set; }

    /// <summary>
    /// Latest log message
    /// </summary>
    public string? LastMessage { get; set; }
}
