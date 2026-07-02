namespace FactoryShield.Domain.Enums;

/// <summary>
/// Distinguishes evidence supplied at submission from post-submission
/// supplemental evidence (Epic 1 US-3 AC-4: post-submission evidence
/// is a timeline update and never overwrites original submitted data).
/// Maps to the API contract value <c>isInitialEvidence</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum AttachmentStage
{
    /// <summary>Supplied as part of the original submission.</summary>
    Initial = 1,

    /// <summary>Appended after the incident was submitted.</summary>
    Supplemental = 2
}