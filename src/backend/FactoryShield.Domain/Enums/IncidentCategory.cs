namespace FactoryShield.Domain.Enums;

/// <summary>
/// Master incident category. The active subset is factory-configurable; values
/// not enabled for a facility are not surfaced to the reporter UI and are rejected
/// at the API layer (HTTP 422).
/// Maps to the API contract value <c>category</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum IncidentCategory
{
    /// <summary>Health, fire, near-miss, personal-safety events.</summary>
    Safety = 1,

    /// <summary>Defects, measurement failures, rework, customer-complaint precursors.</summary>
    Quality = 2,

    /// <summary>Equipment failures, scheduled/unscheduled maintenance signals.</summary>
    Maintenance = 3,

    /// <summary>Chemical spill, waste handling, environmental compliance events.</summary>
    Environment = 4,

    /// <summary>Access control, theft, perimeter, surveillance events.</summary>
    Security = 5,

    /// <summary>Workplace concern, HR escalation, conflict, harassment (per Epic 1 §1).</summary>
    Grievance = 6,

    /// <summary>Non-incident improvement idea; lowest severity by default.</summary>
    Suggestion = 7,

    /// <summary>Anything that does not fit the canonical list.</summary>
    Other = 8
}
