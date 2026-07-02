namespace FactoryShield.Domain.Enums;

/// <summary>
/// Server-side response indicator describing what happened to the
/// <see cref="Entities.BusinessImpact"/> row during a triage operation
/// (contract §5.1.2, §5.1.3).
/// Maps to the API contract value <c>appliedChanges.businessImpact.action</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum BusinessImpactAction
{
    /// <summary>A new <c>business_impact</c> row was created.</summary>
    Created = 1,

    /// <summary>An existing <c>business_impact</c> row was refined (new estimation stage).</summary>
    Updated = 2,

    /// <summary>No <c>business_impact</c> row was provided in the triage request.</summary>
    Skipped = 3
}