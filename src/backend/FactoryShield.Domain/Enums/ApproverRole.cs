namespace FactoryShield.Domain.Enums;

/// <summary>
/// Functional role of the approver currently holding the case. Drives routing
/// and SLA escalation chain. Lifted out of <see cref="ApprovalLevel"/> so a
/// given level can have multiple roles configured per facility.
/// Maps to the API contract value <c>routedTo.approverRole</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum ApproverRole
{
    /// <summary>Line or shift supervisor (Level 1).</summary>
    Supervisor = 1,

    /// <summary>Safety / EHS officer.</summary>
    SafetyOfficer = 2,

    /// <summary>Compliance / audit officer.</summary>
    ComplianceOfficer = 3,

    /// <summary>Plant manager — operational A on approval stages.</summary>
    PlantManager = 4,

    /// <summary>Resolution owner (engineering, maintenance, EHS).</summary>
    Resolver = 5,

    /// <summary>
    /// Named investigation lead (Resolver Epic 2 §US-2). Distinct from
    /// <see cref="Resolver"/> in that the lead is on the hook for
    /// investigation findings + root-cause selection; CAPA creation
    /// authority is shared with the case-of-record Resolver.
    /// Maps to the API contract value <c>roles[] = "INVESTIGATION_LEAD"</c>.
    /// </summary>
    InvestigationLead = 7,

    /// <summary>Factory administrator (tiebreak, configuration, identity unmask).</summary>
    Administrator = 6
}
