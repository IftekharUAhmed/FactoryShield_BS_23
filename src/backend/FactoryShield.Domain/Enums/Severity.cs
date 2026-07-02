namespace FactoryShield.Domain.Enums;

/// <summary>
/// Reporter-supplied initial severity; refined by the supervisor at triage. Drives
/// SLA matrix lookup (§4.2, §7.1) and notification fan-out (High severity triggers
/// immediate notification per Epic 1 US-2 / §13).
/// Maps to the API contract value <c>severity</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum Severity
{
    /// <summary>Default value at submission per Epic 1 US-2.</summary>
    Low = 1,

    /// <summary>Material but non-life-threatening incident.</summary>
    Medium = 2,

    /// <summary>Urgent; triggers immediate escalation queue notification.</summary>
    High = 3
}
