namespace FactoryShield.Domain.Enums;

/// <summary>
/// Server-enforced case lifecycle state machine derived from the Monitoring
/// &amp; Governance Spec §2.1 / §2.2. Transitions are append-only and logged
/// in <c>case_state_log</c>.
/// Maps to the API contract values <c>state</c> / <c>previousState</c> / <c>currentState</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// Allowed transitions are enforced in the Application layer and at the DB trigger level
/// (e.g., <c>CAPA_EXECUTION</c> cannot begin without an <c>RCA_SIGNOFF = APPROVE</c> event).
/// </remarks>
public enum CaseState
{
    /// <summary>Reporter is inside the form, has not yet submitted.</summary>
    Draft = 1,

    /// <summary>Submitted on-device, awaiting sync (§8 critical monitoring blind spot).</summary>
    SubmittedLocal = 2,

    /// <summary>Server has received and persisted the report; SLA clock starts here.</summary>
    Submitted = 3,

    /// <summary>Supervisor has reviewed and assigned severity / category.</summary>
    Triaged = 4,

    /// <summary>Named owner (Supervisor / Engineer / EHS) is on the hook.</summary>
    Assigned = 5,

    /// <summary>Owner has logged active work (evidence of motion).</summary>
    InProgress = 6,

    /// <summary>Awaiting reporter upload or third-party information; idle clock paused, not reset.</summary>
    PendingEvidence = 7,

    /// <summary>v1.2 NEW — Investigation lead gathering facts against a checklist (§2.4).</summary>
    Investigation = 8,

    /// <summary>v1.2 NEW — RCA document drafted, routed for multi-stage approval.</summary>
    RcaReview = 9,

    /// <summary>v1.2 NEW — Corrective and Preventive Actions being implemented.</summary>
    CapaExecution = 10,

    /// <summary>v1.2 NEW — Independent verification of CAPA effectiveness.</summary>
    Verification = 11,

    /// <summary>Owner marks complete with resolution note; subject to resolution SLA.</summary>
    Resolved = 12,

    /// <summary>Compliance / Supervisor accepts resolution; archived read-only after T+30 days.</summary>
    Closed = 13,

    /// <summary>Triage determines report is invalid; tracked, never deleted.</summary>
    Rejected = 14,

    /// <summary>Reporter voluntarily retracts (manual or confidential).</summary>
    Withdrawn = 15
}
