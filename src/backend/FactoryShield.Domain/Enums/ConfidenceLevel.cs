namespace FactoryShield.Domain.Enums;

/// <summary>
/// Triager-stated confidence in an estimate or RMG-context auto-population.
/// For RMG context, &lt; 0.85 (<see cref="Low"/>) triggers a confirmation prompt
/// in the triage UI (AC-PI-03).
/// Maps to the API contract values <c>businessImpact.confidence</c> and to the
/// 0..1 <c>confidenceScore</c> on the RMG context (different scale; same concept).
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum ConfidenceLevel
{
    /// <summary>Low confidence; reconsider or refine.</summary>
    Low = 1,

    /// <summary>Medium confidence; reasonable working estimate.</summary>
    Medium = 2,

    /// <summary>High confidence; defensible.</summary>
    High = 3
}
