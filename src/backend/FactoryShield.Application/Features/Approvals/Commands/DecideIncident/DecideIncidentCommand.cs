using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Approvals.Commands.DecideIncident;

/// <summary>
/// CQRS command that records an authoritative decision on a claimed
/// incident: <c>APPROVE</c>, <c>SOFT_REJECT</c>, or
/// <c>HARD_REJECT_CONFIRMED_FALSE</c>. Shape mirrors the request body of
/// <c>POST /v1/incidents/{incidentId}/decide</c>
/// (api-contracts-approver.md §4.2).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Decision branches.</strong> The <see cref="Decision"/> enum
/// drives the side effects performed by the handler:
/// </para>
/// <list type="bullet">
///   <item><c>APPROVE</c> — transition to <see cref="CaseState.Assigned"/>,
///         emit <c>INCIDENT_APPROVED</c> + <c>CASE_ASSIGNED</c> audit rows,
///         release the claim with <c>claim_release_reason =
///         DECISION_COMPLETED</c>.</item>
///   <item><c>SOFT_REJECT</c> — transition to <see cref="CaseState.Rejected"/>
///         (soft), open a dispute window, emit <c>INCIDENT_REJECTED_SOFT</c>
///         + <c>DISPUTE_WINDOW_OPENED</c> audit rows.</item>
///   <item><c>HARD_REJECT_CONFIRMED_FALSE</c> — transition to
///         <see cref="CaseState.Rejected"/> (hard / final), require the
///         <c>CONFIRM_FALSE_REJECT</c> permission, emit
///         <c>INCIDENT_REJECTED_HARD</c> + <c>COMPLIANCE_FLAGGED</c> audit
///         rows. The Reporter is not notified of the disposition (contract
///         §4.2 side effects table).</item>
/// </list>
/// <para>
/// <strong>Reclassification.</strong> The <see cref="Category"/> and
/// <see cref="Severity"/> blocks are required even when unchanged so the
/// audit log captures the {value, previousValue, changeReason} triple
/// (Approver Epic 2 §US-6). Severity changes at decision time recompute SLAs
/// — the response lifecycle block carries the revised deadlines.
/// </para>
/// <para>
/// <strong>Auto-claim.</strong> When <see cref="ClaimIncident"/> is true
/// (the default) and the case is unclaimed, the handler claims as a side
/// effect so the decision is not blocked by missing-claim precondition
/// (factory policy <c>claim_on_decide</c> per §4.2 Pre-conditions).
/// </para>
/// </remarks>
public sealed record DecideIncidentCommand : IRequest<DecideIncidentResult>
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>Surrogate primary key of the case being decided.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>
    /// Optimistic-concurrency token from the prior <c>GET /v1/incidents/{id}</c>
    /// response. Required; mismatch returns HTTP 409 (api-contracts §1.6).
    /// </summary>
    public long ExpectedVersion { get; init; }

    /// <summary>
    /// Idempotency-Key request header (UUID). Enforced upstream by the
    /// idempotency middleware; surfaced here for replay diagnostics.
    /// </summary>
    public Guid? IdempotencyKey { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Decision shape (§4.2.1)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Authoritative decision. Drives every other validation rule and
    /// side effect. One of <see cref="DecisionOutcome.Approve"/>,
    /// <see cref="DecisionOutcome.SoftReject"/>, or
    /// <see cref="DecisionOutcome.HardRejectConfirmedFalse"/>.
    /// </summary>
    public DecisionOutcome Decision { get; init; }

    /// <summary>
    /// Optional free-text justification stored on
    /// <c>case_state_log.metadata_json.decision_notes</c>. Max 2000
    /// characters (enforced by the validator).
    /// </summary>
    public string? DecisionNotes { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Reclassification (required even when unchanged)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Triager / Approver-authoritative category with before / after
    /// capture. Required for audit (Approver §US-6).
    /// </summary>
    public Reclassification<CategoryValue, IncidentCategory> Category { get; init; } = default!;

    /// <summary>
    /// Triager / Approver-authoritative severity with before / after
    /// capture. Severity changes at decision time recompute SLAs.
    /// </summary>
    public Reclassification<SeverityValue, Severity> Severity { get; init; } = default!;

    // ──────────────────────────────────────────────────────────────
    //  Approve-only shape
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Routing decisions for <see cref="DecisionOutcome.Approve"/>. Ignored
    /// for Reject variants. Required when the caller's intent is to assign
    /// a Resolver; optional when the case must be held at the current
    /// approval level (i.e., <see cref="NextApprovalLevelRequired"/> is
    /// <c>true</c>).
    /// </summary>
    public RoutingDecisionInput? Routing { get; init; }

    /// <summary>
    /// When <c>true</c>, the case is held at the current approval level
    /// and does not auto-assign to a Resolver. The server returns
    /// <c>code = "ROUTING_BLOCKED"</c> if the Approver also tried to
    /// assign a Resolver directly (§4.2 422 row).
    /// </summary>
    public bool NextApprovalLevelRequired { get; init; }

    /// <summary>
    /// When <c>true</c> (the default) and the case is unclaimed, the
    /// handler claims as a side effect so the decision is not blocked.
    /// Honored subject to factory policy <c>claim_on_decide</c>.
    /// </summary>
    public bool ClaimIncident { get; init; } = true;

    // ──────────────────────────────────────────────────────────────
    //  Reject-only shape
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Rejection justification. Required when
    /// <see cref="Decision"/> is <see cref="DecisionOutcome.SoftReject"/>
    /// or <see cref="DecisionOutcome.HardRejectConfirmedFalse"/>; ignored
    /// for <see cref="DecisionOutcome.Approve"/>.
    /// </summary>
    public RejectionInput? Rejection { get; init; }

    /// <summary>
    /// Hard-Reject-only compliance escalation block. Required when
    /// <see cref="Decision"/> is
    /// <see cref="DecisionOutcome.HardRejectConfirmedFalse"/>; ignored for
    /// the other branches. Drives the <c>compliance_flagged</c> /
    /// <c>repeat_offender_flag</c> columns and (optionally) the §9.4
    /// identity-unmask path.
    /// </summary>
    public ComplianceEscalationInput? ComplianceEscalation { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Server-injected context (set by the controller from the JWT)
    // ──────────────────────────────────────────────────────────────

    /// <summary>Approver's user ID (sub claim).</summary>
    public Guid ApproverId { get; init; }

    /// <summary>Approver's role (e.g., <see cref="ApproverRole.Supervisor"/>).</summary>
    public ApproverRole ApproverRole { get; init; }

    /// <summary>Approver's approval level (e.g., <see cref="ApprovalLevel.Supervisor"/>).</summary>
    public ApprovalLevel ApproverLevel { get; init; }

    /// <summary>Tenant (facility) partitioning key from the JWT.</summary>
    public Guid TenantId { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Nested DTOs — one-to-one with the §4.2.1 request body.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Generic {value, previousValue, changeReason} envelope reused for
    /// category and severity reclassification at decision time. Mirrors
    /// the same shape used at triage (api-contracts-incident.md §5.1.1).
    /// </summary>
    /// <typeparam name="TMarker">
    /// Phantom marker type so the validator can give field-level messages
    /// like <c>category.previousValue</c> vs <c>severity.previousValue</c>.
    /// </typeparam>
    /// <typeparam name="TEnum">Concrete enum type of the field.</typeparam>
    public sealed record Reclassification<TMarker, TEnum>
        where TEnum : struct, Enum
    {
        /// <summary>Approver-authoritative value (post-decision).</summary>
        public TEnum Value { get; init; }

        /// <summary>
        /// Value on the case record at the time of the read. Server
        /// validates against <c>cases.category</c> / <c>cases.severity</c>;
        /// mismatch returns HTTP 422 (§4.2.1).
        /// </summary>
        public TEnum PreviousValue { get; init; }

        /// <summary>
        /// Required when <see cref="Value"/> differs from
        /// <see cref="PreviousValue"/>. Max 500 characters.
        /// </summary>
        public string? ChangeReason { get; init; }
    }

    /// <summary>
    /// Routing decisions driven by the Approver at decision time
    /// (§4.2.1 routing.* fields).
    /// </summary>
    public sealed record RoutingDecisionInput
    {
        /// <summary>
        /// <c>MANUAL</c> when the Approver names a specific Resolver;
        /// <c>AUTO_ROUTED</c> when the engine picks the Resolver from
        /// the configured ruleset.
        /// </summary>
        public AssignmentMode AssignmentMode { get; init; } = AssignmentMode.AutoRouted;

        /// <summary>
        /// Required when <see cref="AssignmentMode"/> is
        /// <see cref="AssignmentMode.Manual"/>.
        /// </summary>
        public Guid? AssignedResolverId { get; init; }

        /// <summary>
        /// Required when the Approver overrides an auto-routing rule.
        /// Logged as <c>assignment_log.requested_by = caller</c>.
        /// Max 500 characters.
        /// </summary>
        public string? AssignmentModeOverrideReason { get; init; }

        /// <summary>
        /// Free-text handoff note that travels with the case to the
        /// Resolver (Approver US-4 AC-3). Max 2000 characters.
        /// </summary>
        public string? HandoffNote { get; init; }
    }

    /// <summary>
    /// Rejection justification block. Required for Soft Reject and Hard
    /// Reject decisions; ignored for Approve.
    /// </summary>
    public sealed record RejectionInput
    {
        /// <summary>
        /// Coarse rejection category per §2 enum values
        /// (<c>INSUFFICIENT_DETAIL</c>, <c>MISCATEGORIZED</c>, ...).
        /// </summary>
        public RejectReasonCategory ReasonCategory { get; init; }

        /// <summary>
        /// Free-text justification surfaced to the Reporter for Soft
        /// Reject, and to Compliance Officer + Plant Manager for Hard
        /// Reject. Max 1000 characters.
        /// </summary>
        public string ReasonText { get; init; } = string.Empty;
    }

    /// <summary>
    /// Hard-Reject-only compliance escalation block. Drives the
    /// <c>compliance_flagged</c> and <c>repeat_offender_flag</c> columns
    /// and (optionally) the §9.4 identity-unmask path.
    /// </summary>
    public sealed record ComplianceEscalationInput
    {
        /// <summary>
        /// When <c>true</c>, the case becomes visible on the Compliance
        /// Dashboard and is mirrored into <c>identity_access_audit</c>
        /// for §9.6 Anti-Retaliation monitoring.
        /// </summary>
        public bool ComplianceFlagged { get; init; }

        /// <summary>
        /// When <c>true</c>, increments the reporter's rolling 90-day
        /// hard-reject count; surfaces as <c>repeat_offender_flag = true</c>
        /// once threshold ≥ 3.
        /// </summary>
        public bool RepeatOffenderReview { get; init; }

        /// <summary>
        /// When present, triggers an identity-access unmask path under
        /// §9.4 dual-control (Compliance + Plant Manager OR
        /// Compliance + COO). The unmask action itself is recorded in
        /// <c>identity_access_audit</c>.
        /// </summary>
        public LawfulDemandInput? LawfulDemand { get; init; }
    }

    /// <summary>
    /// Optional lawful-demand payload for the §9.4 dual-control unmask
    /// path. Carries a free-text justification and an optional attachment
    /// reference (e.g., a regulator letter scan).
    /// </summary>
    public sealed record LawfulDemandInput
    {
        /// <summary>Free-text justification for the unmask. Max 1000 chars.</summary>
        public string ReasonText { get; init; } = string.Empty;

        /// <summary>Optional regulator-issued reference / case number.</summary>
        public string? Reference { get; init; }

        /// <summary>Optional attachment id uploaded via the binary-upload path.</summary>
        public Guid? AttachmentId { get; init; }
    }
}

/// <summary>Marker type used to differentiate category vs severity reclassification.</summary>
public sealed record CategoryValue;

/// <summary>Marker type used to differentiate category vs severity reclassification.</summary>
public sealed record SeverityValue;

// ───────────────────────────────────────────────────────────────
//  Enumerations local to the Decide command — kept as a
//  Domain.Enums-parallel set so the API layer can serialise them
//  via JsonStringEnumConverter without polluting the Domain layer
//  with contract-only enums.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Authoritative decision outcomes. Mirrors
/// <c>api-contracts-approver.md</c> §2 enum values.
/// </summary>
public enum DecisionOutcome
{
    /// <summary>Approve the incident and route to a Resolver.</summary>
    Approve = 1,

    /// <summary>
    /// Reject with a dispute window — the Reporter may update and
    /// resubmit.
    /// </summary>
    SoftReject = 2,

    /// <summary>
    /// Confirmed false / malicious report. Final. Requires the
    /// <c>CONFIRM_FALSE_REJECT</c> permission (§1.3.1).
    /// </summary>
    HardRejectConfirmedFalse = 3
}

/// <summary>
/// Rejection reason categories. Mirrors
/// <c>api-contracts-approver.md</c> §2 enum values.
/// </summary>
public enum RejectReasonCategory
{
    InsufficientDetail = 1,
    Miscategorized = 2,
    NotAnIncident = 3,
    DuplicateOfOther = 4,
    ConfirmedFalseReport = 5,
    MaliciousReport = 6,
    Other = 7
}

/// <summary>
/// Assignment mode for an Approve decision. Mirrors
/// <c>api-contracts-approver.md</c> §2 enum values.
/// </summary>
public enum AssignmentMode
{
    /// <summary>Approver names a specific Resolver.</summary>
    Manual = 1,

    /// <summary>Engine picks the Resolver from the configured ruleset.</summary>
    AutoRouted = 2
}

// ───────────────────────────────────────────────────────────────
//  Result DTO
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Result of <see cref="DecideIncidentCommand"/>. Mirrors the canonical
/// response shape in <c>api-contracts-approver.md</c> §4.2 (Approve /
/// Soft Reject / Hard Reject variants — the handler populates the
/// fields applicable to the chosen branch and leaves the rest null).
/// </summary>
public sealed record DecideIncidentResult
{
    /// <summary>Case id being decided.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Decision branch that was applied.</summary>
    public DecisionOutcome Decision { get; init; }

    /// <summary>Server-generated decision id.</summary>
    public Guid DecisionId { get; init; }

    /// <summary>State before the decision write.</summary>
    public CaseState PreviousState { get; init; }

    /// <summary>State after the decision write.</summary>
    public CaseState CurrentState { get; init; }

    /// <summary>Decided-by identity.</summary>
    public DecidedBy DecidedBy { get; init; } = default!;

    /// <summary>Server-authoritative decision timestamp.</summary>
    public DateTime DecidedAt { get; init; }

    /// <summary>
    /// <c>true</c> when the handler auto-claimed the case as a side effect
    /// (factory policy <c>claim_on_decide</c>).
    /// </summary>
    public bool AutoClaimed { get; init; }

    /// <summary><c>true</c> when the claim was released by this decision.</summary>
    public bool ClaimReleased { get; init; }

    /// <summary>Approve-only reclassification echo (per §4.2 Response).</summary>
    public AppliedChanges? AppliedChanges { get; init; }

    /// <summary>Approve-only assignment block (per §4.2 Response).</summary>
    public AssignmentBlock? Assignment { get; init; }

    /// <summary>Reject-only rejection echo (per §4.2 Response).</summary>
    public RejectionEcho? Rejection { get; init; }

    /// <summary>Hard-Reject-only compliance echo (per §4.2 Response).</summary>
    public ComplianceEcho? Compliance { get; init; }

    /// <summary>Dispute-window block (always present; <c>NOT_APPLICABLE</c> for Hard Reject).</summary>
    public DisputeBlock Dispute { get; init; } = default!;

    /// <summary>Audit event ids produced by the handler.</summary>
    public IReadOnlyList<Guid> AuditEventIds { get; init; } = Array.Empty<Guid>();
}

/// <summary>Nested identity DTO for <see cref="DecideIncidentResult.DecidedBy"/>.</summary>
public sealed record DecidedBy
{
    public Guid UserId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public ApproverRole Role { get; init; }
    public ApprovalLevel ApprovalLevel { get; init; }
}

/// <summary>Reclassification echo for <see cref="DecideIncidentResult.AppliedChanges"/>.</summary>
public sealed record AppliedChanges
{
    public ChangeEcho<CategoryValue, IncidentCategory>? Category { get; init; }
    public ChangeEcho<SeverityValue, Severity>? Severity { get; init; }
}

/// <summary>Single field reclassification echo.</summary>
public sealed record ChangeEcho<TMarker, TEnum>
    where TEnum : struct, Enum
{
    public TEnum From { get; init; }
    public TEnum To { get; init; }
    public bool Changed { get; init; }
    public string? Reason { get; init; }
}

/// <summary>Assignment block for <see cref="DecideIncidentResult.Assignment"/>.</summary>
public sealed record AssignmentBlock
{
    public AssignmentMode AssignmentMode { get; init; }
    public Guid? AssignedResolverId { get; init; }
    public Guid? AssignmentLogId { get; init; }
}

/// <summary>Rejection echo for <see cref="DecideIncidentResult.Rejection"/>.</summary>
public sealed record RejectionEcho
{
    public RejectReasonCategory ReasonCategory { get; init; }
    public string ReasonText { get; init; } = string.Empty;
}

/// <summary>Compliance echo for <see cref="DecideIncidentResult.Compliance"/>.</summary>
public sealed record ComplianceEcho
{
    public bool ComplianceFlagged { get; init; }
    public bool RepeatOffenderFlag { get; init; }
    public int RepeatOffenderCount90d { get; init; }
}

/// <summary>Dispute-window block for <see cref="DecideIncidentResult.Dispute"/>.</summary>
public sealed record DisputeBlock
{
    /// <summary>
    /// One of <c>OPEN</c>, <c>RESOLVED</c>, <c>EXPIRED</c>, or
    /// <c>NOT_APPLICABLE</c> (Hard Reject always returns the latter).
    /// </summary>
    public string DisputeStatus { get; init; } = "NOT_APPLICABLE";

    /// <summary>Dispute window close timestamp; null for Hard Reject.</summary>
    public DateTime? DisputeWindowUntil { get; init; }

    /// <summary>Dispute window length in minutes; null for Hard Reject.</summary>
    public int? DisputeWindowMinutes { get; init; }
}
