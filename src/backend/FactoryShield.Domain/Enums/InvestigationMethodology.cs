namespace FactoryShield.Domain.Enums;

/// <summary>
/// Universal-factory investigation methodology (api-contracts-resolver
/// §2; Monitoring §2.4.3). Captured on the first
/// <c>investigation_checklist_progress</c> tick and locked on
/// transition out of <see cref="CaseState.Investigation"/>.
/// </summary>
/// <remarks>
/// <para>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </para>
/// <para>
/// <c>Other</c> requires a companion free-text
/// <c>methodology_rationale</c> of length &gt;= 50 characters after trim
/// (NFR-AUD-METH-02; HTTP 422
/// <c>METHODOLOGY_RATIONALE_TOO_SHORT</c> below that threshold).
/// </para>
/// </remarks>
public enum InvestigationMethodology
{
    /// <summary>
    /// Fishbone (Ishikawa) Diagram. Multi-cause incidents with
    /// cross-functional contributing factors (Man, Machine, Material,
    /// Method, Measurement, Environment).
    /// </summary>
    Fishbone = 1,

    /// <summary>
    /// 5-Whys. Single-fault, sequential-cause incidents. Lightweight;
    /// appropriate for L2/L3 cases where a single root cause is
    /// dominant.
    /// </summary>
    FiveWhys = 2,

    /// <summary>
    /// Fault Tree Analysis (FTA). High-severity (L1/L2) cases with
    /// potential cascading-failure paths. Quantitative; preferred when
    /// rule E-8 has fired.
    /// </summary>
    FaultTree = 3,

    /// <summary>
    /// Timeline / Chronological Reconstruction. Sequential incidents
    /// where time-ordering is the dominant evidence.
    /// </summary>
    Timeline = 4,

    /// <summary>
    /// Change Analysis (Pre-event vs. Post-event delta). Incidents
    /// triggered by a recent change-control event.
    /// </summary>
    ChangeAnalysis = 5,

    /// <summary>
    /// Pareto Analysis. Recurring-incident clusters (3+ similar in 7d).
    /// </summary>
    Pareto = 6,

    /// <summary>
    /// Other (free-text justification mandatory). Free-text
    /// justification of length &gt;= 50 characters is mandatory;
    /// reviewed weekly by Compliance Officer.
    /// </summary>
    Other = 7
}
