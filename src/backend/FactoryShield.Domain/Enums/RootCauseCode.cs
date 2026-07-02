namespace FactoryShield.Domain.Enums;

/// <summary>
/// Universal-factory root-cause codes (api-contracts-resolver §2).
/// Stored on the case-level investigation aggregate via
/// <c>root_cause_code</c>. A <see cref="RootCauseCode"/> value MUST be
/// selected before CAPA creation (AC-CAPA engine-level guard) and is
/// reused as the CAPA's contextual anchor.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// The set is intentionally narrow to favor consistent reporting
/// across facilities; site-specific roots belong in the free-text
/// <c>description</c> field on the same row.
/// </remarks>
public enum RootCauseCode
{
    /// <summary>Mechanical / electrical / instrumentation failure.</summary>
    EquipmentFailure = 1,

    /// <summary>Missing, outdated, or ambiguous procedure documentation.</summary>
    ProcedureGap = 2,

    /// <summary>Operator / technician error — not procedure-driven.</summary>
    HumanError = 3,

    /// <summary>Upstream design / engineering defect.</summary>
    DesignDefect = 4,

    /// <summary>
    /// Off-site / supply-chain / environmental factor outside the
    /// facility's direct control.
    /// </summary>
    ExternalFactor = 5,

    /// <summary>
    /// Investigation is still underway — root cause has not yet been
    /// narrowed. CAPA creation is blocked until this clears (§2.4.1).
    /// </summary>
    UnknownUnderInvestigation = 6
}
