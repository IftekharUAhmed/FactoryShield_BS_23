namespace FactoryShield.Domain.Enums;

/// <summary>
/// Coarse lifecycle actions written to the audit trail (<c>audit_event</c>)
/// and surfaced in the case timeline endpoint (contract §5.2). The full
/// event taxonomy is <c>case_state_log.metadata_json.event_subtype</c>; this
/// enum captures the high-level action identifiers used in the
/// <c>actor.action</c> field.
/// Maps to the API contract value <c>events[].action</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum LifecycleAction
{
    /// <summary>Reporter submitted a new incident.</summary>
    IncidentSubmitted = 1,

    /// <summary>An approver claimed the incident (Approver Epic 2 §US-2).</summary>
    IncidentClaimed = 2,

    /// <summary>Supervisor performed the Initial Triage.</summary>
    IncidentTriaged = 3,

    /// <summary>State transitioned (e.g., SUBMITTED → TRIAGED).</summary>
    StateTransition = 4,

    /// <summary>Category was reclassified.</summary>
    CategoryReclassified = 5,

    /// <summary>Severity was reclassified.</summary>
    SeverityReclassified = 6,

    /// <summary>RMG context was inserted or updated.</summary>
    RmgContextUpserted = 7,

    /// <summary>Business-impact estimate was recorded.</summary>
    BusinessImpactRecorded = 8,

    /// <summary>Rule E-8 (financial escalation threshold crossed) fired.</summary>
    FinancialEscalationFired = 9,

    /// <summary>Attachment metadata was accepted; pre-signed URL issued.</summary>
    AttachmentRegistered = 10,

    /// <summary>Attachment binary upload completed.</summary>
    AttachmentUploaded = 11
}