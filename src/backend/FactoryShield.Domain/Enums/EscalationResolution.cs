namespace FactoryShield.Domain.Enums;

/// <summary>
/// Resolution state of an
/// <see cref="FactoryShield.Domain.Entities.EscalationEvent"/> row.
/// The default on INSERT is <see cref="Pending"/>; the row is moved
/// to <see cref="Acknowledged"/> when the first owner action arrives,
/// to <see cref="Overridden"/> when Compliance Officer pauses the rule
/// with a documented reason (AC-ESC-05), or to
/// <see cref="AutoResolved"/> when the engine itself self-heals the
/// alert (e.g., a CAPA breach that resolved within the 4-hour
/// substantive-progress window, Monitoring §4.5 GrillMe).
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum EscalationResolution
{
    /// <summary>
    /// Default on write; alert has been fired but no owner action yet.
    /// </summary>
    Pending = 1,

    /// <summary>Owner acknowledged the alert; no further action required.</summary>
    Acknowledged = 2,

    /// <summary>
    /// Compliance Officer paused / overrode the rule with a documented
    /// reason (AC-ESC-05).
    /// </summary>
    Overridden = 3,

    /// <summary>
    /// Engine self-healed the alert (e.g., a CAPA Overdue that cleared
    /// via substantive progress within 4h, Monitoring §4.5 GrillMe row).
    /// </summary>
    AutoResolved = 4
}
