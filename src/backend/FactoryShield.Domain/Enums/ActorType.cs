namespace FactoryShield.Domain.Enums;

/// <summary>
/// Coarse categorization of the actor responsible for a timeline event.
/// Distinct from a full RBAC role; this drives UI rendering and audit grouping.
/// Maps to the API contract value <c>events[].actor.type</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum ActorType
{
    /// <summary>The reporter (any <see cref="Enums.ReporterMode"/>).</summary>
    Reporter = 1,

    /// <summary>Authenticated Supervisor at Level 1.</summary>
    Supervisor = 2,

    /// <summary>Safety / EHS officer at Level 2.</summary>
    SafetyOfficer = 3,

    /// <summary>Compliance / audit officer at Level 3.</summary>
    ComplianceOfficer = 4,

    /// <summary>Plant manager.</summary>
    PlantManager = 5,

    /// <summary>Named resolver.</summary>
    Resolver = 6,

    /// <summary>Factory administrator.</summary>
    Administrator = 7,

    /// <summary>Automated system actor (e.g., SLA auto-escalation, E-8 trigger).</summary>
    System = 8
}