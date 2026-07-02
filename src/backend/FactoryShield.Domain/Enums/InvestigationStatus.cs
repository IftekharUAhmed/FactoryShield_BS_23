namespace FactoryShield.Domain.Enums;

/// <summary>
/// Single-source-of-truth investigation status. Mirrors
/// api-contracts-resolver §2 enum values. Captured on the
/// <c>investigation_status</c> column of the case-level investigation
/// aggregate and surfaced to the
/// <c>POST /v1/incidents/{id}/investigation</c> response.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum InvestigationStatus
{
    /// <summary>Investigation not yet started (case awaiting lead pickup).</summary>
    NotStarted = 1,

    /// <summary>Investigation is underway; checklist ticks are accumulating.</summary>
    InProgress = 2,

    /// <summary>
    /// Root cause has been selected; the case is eligible to transition
    /// to <see cref="CaseState.RcaReview"/>.
    /// </summary>
    RootCauseIdentified = 3,

    /// <summary>
    /// Investigation is blocked by an external dependency
    /// (e.g., a witness is unreachable); SLA clock pauses.
    /// </summary>
    Blocked = 4
}
