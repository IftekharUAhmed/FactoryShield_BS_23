namespace FactoryShield.Domain.Enums;

/// <summary>
/// Server-side response indicator describing what happened to the
/// <see cref="Entities.RmgContext"/> row during a triage operation
/// (contract §5.1.2). The 1:1 relationship (§12.1.11) means triage
/// performs an upsert on the existing row, not a fresh insert.
/// Maps to the API contract value <c>appliedChanges.rmgContext.action</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum RmgContextAction
{
    /// <summary>First authoritative <c>rmg_context</c> row created.</summary>
    Created = 1,

    /// <summary>Existing <c>rmg_context</c> row refined by the triager.</summary>
    Updated = 2,

    /// <summary>No <c>rmg_context</c> row was provided in the triage request.</summary>
    Skipped = 3
}