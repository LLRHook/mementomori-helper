using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Models.DTOs;

/// <summary>
/// Calculate/dispatch bounty quest request
/// </summary>
public class CalculateBountyQuestFormationRequest
{
    /// <summary>
    /// Bounty quest ID (single operation)
    /// </summary>
    public long? BountyQuestId { get; set; }

    /// <summary>
    /// Bounty quest type (batch operation)
    /// </summary>
    public BountyQuestType? BountyQuestType { get; set; }
}
