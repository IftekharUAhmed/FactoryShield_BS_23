using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Approvals.Commands.EscalateIncident;

/// <summary>
/// CQRS command that records a manual escalation of an incident to the
/// next configured approval level. Shape mirrors the request body of
/// <c>POST /v1/incidents/{incidentId}/escalate</c>
/// (api-contracts-approver.md §4.3).
/// </summary>
/// <remarks>
/// <para>
/// Per Approver Epic 2 §US-7, manual escalation is distinct from
/// engine-initiated <c>SLA_AUTO</c> escalation — the latter is fired by
/// the SLA worker when a configured clock elapses without action. This
/// command always uses <see cref="EscalationType.ManualOverride"/>;
/// <see cref="EscalationType.SlaAuto"/> is rejected at the validator
/// (§4.3 422 row).
/// </para>
/// <para>
/// <strong>Side effects:</strong> updates <c>cases.routed_to_level</c> /
/// <c>routed_to_role</c>, increments <c>reroute_count</c>, clears the
/// current claim, emits a <c>case_state_log</c> row with
/// <c>event_subtype = "ESCALATED"</c> and an <c>escalation_event</c> row
/// with <c>rule_id = "MANUAL_ESCALATION"</c>.
/// </para>
/// <para>
/// <strong>Loop guard</strong> (Approver §US-6 AC-4): if the case has
/// previously been routed to the target level and rejected back, the
/// handler returns HTTP 422 with <c>code = "LOOP_GUARD_TRIGGERED"</c>
/// and <c>tiebreakPending = true</c>.
/// </para>
/// </remarks>
public sealed record EscalateIncidentCommand : IRequest<EscalateIncidentResult>
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>Surrogate primary key of the case being escalated.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>
    /// Optimistic-concurrency token from the prior <c>GET /v1/incidents/{id}</c>
    /// response. Required; mismatch returns HTTP 409.
    /// </summary>
    public long ExpectedVersion { get; init; }

    /// <summary>
    /// Idempotency-Key request header (UUID). Enforced upstream by the
    /// idempotency middleware; surfaced here for replay diagnostics.
    /// </summary>
    public Guid? IdempotencyKey { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Escalation shape (§4.3.1)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Free-text rationale. Mandatory per Approver US-7 AC-4. Logged on
    /// <c>escalation_event.escalation_reason</c> and mirrored into
    /// <c>case_state_log.metadata_json.escalation_reason</c>. Max 2000
    /// characters.
    /// </summary>
    public string EscalationReason { get; init; } = string.Empty;

    /// <summary>
    /// Always <see cref="EscalationType.ManualOverride"/> on this endpoint;
    /// <see cref="EscalationType.SlaAuto"/> is reserved for engine-initiated
    /// escalations and returns HTTP 422 (§4.3.1 + §4.3 422 row).
    /// </summary>
    public EscalationType EscalationType { get; init; } = EscalationType.ManualOverride;

    /// <summary>
    /// Optional hint for the next approval level. When omitted, the
    /// server resolves the next level from the factory's escalation chain
    /// configuration (<c>routing.escalation_chain</c>). When provided, the
    /// server validates that it equals the resolved level; mismatch
    /// returns HTTP 422.
    /// </summary>
    public ApprovalLevel? TargetLevelHint { get; init; }

    /// <summary>
    /// Additional roles to copy (e.g., <see cref="ApproverRole.PlantManager"/>,
    /// <see cref="ApproverRole.ComplianceOfficer"/>). Default: empty.
    /// Honored subject to anti-spam dedupe per Monitoring §13.4.
    /// </summary>
    public IReadOnlyList<ApproverRole> NotifyAlso { get; init; }
        = Array.Empty<ApproverRole>();

    /// <summary>
    /// The Approver must affirm that they understand the SLA stage may
    /// transition to <c>CRITICAL</c> or <c>BREACHED</c> after escalation.
    /// The server records this acknowledgement on
    /// <c>case_state_log.metadata_json.acknowledged_sla_risk = true</c>.
    /// </summary>
    public bool AcknowledgeSlaRisk { get; init; }

    /// <summary>
    /// Reason for releasing the existing claim. Default
    /// <see cref="ClaimReleaseReason.SlaAutoEscalation"/> for manual
    /// escalation; <see cref="ClaimReleaseReason.Reassigned"/> when the
    /// current Approver cannot proceed (§4.3.1).
    /// </summary>
    public ClaimReleaseReason? ClaimReleaseReason { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Server-injected context (set by the controller from the JWT)
    // ──────────────────────────────────────────────────────────────

    /// <summary>Escalator's user ID (sub claim).</summary>
    public Guid ApproverId { get; init; }

    /// <summary>Escalator's role (e.g., <see cref="ApproverRole.Supervisor"/>).</summary>
    public ApproverRole ApproverRole { get; init; }

    /// <summary>Escalator's approval level (e.g., <see cref="ApprovalLevel.Supervisor"/>).</summary>
    public ApprovalLevel ApproverLevel { get; init; }

    /// <summary>Tenant (facility) partitioning key from the JWT.</summary>
    public Guid TenantId { get; init; }
}

// ───────────────────────────────────────────────────────────────
//  Enumerations local to the Escalate command.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Escalation source enum. Mirrors
/// <c>api-contracts-approver.md</c> §2 enum values.
/// </summary>
public enum EscalationType
{
    /// <summary>Approver-initiated escalation via <c>POST /escalate</c>.</summary>
    ManualOverride = 1,

    /// <summary>
    /// Engine-initiated escalation fired by the SLA worker when a
    /// configured clock elapses without action. Reserved; rejected at the
    /// validator when present on the manual endpoint.
    /// </summary>
    SlaAuto = 2
}

/// <summary>
/// Reason a claim was released. Mirrors
/// <c>api-contracts-approver.md</c> §2 enum values.
/// </summary>
public enum ClaimReleaseReason
{
    /// <summary>Owner released the claim themselves.</summary>
    ManualReleaseByOwner = 1,

    /// <summary>Auto-release worker fired after <c>claimTimeoutMinutes</c>.</summary>
    ClaimTimeoutAuto = 2,

    /// <summary>Claim released automatically after the decision completed.</summary>
    DecisionCompleted = 3,

    /// <summary>SLA worker escalated the case, releasing the claim.</summary>
    SlaAutoEscalation = 4,

    /// <summary>Case was reassigned to another Approver.</summary>
    Reassigned = 5,

    /// <summary>Case merged into a primary case.</summary>
    MergedIntoPrimary = 6
}

// ───────────────────────────────────────────────────────────────
//  Result DTO
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Result of <see cref="EscalateIncidentCommand"/>. Mirrors the canonical
/// response shape in <c>api-contracts-approver.md</c> §4.3 Response.
/// </summary>
public sealed record EscalateIncidentResult
{
    /// <summary>Case id that was escalated.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Server-generated escalation id. Mirrors <c>escalation_event.id</c>.</summary>
    public Guid EscalationId { get; init; }

    /// <summary>State before the escalation write.</summary>
    public CaseState PreviousState { get; init; }

    /// <summary>State after the escalation write.</summary>
    public CaseState CurrentState { get; init; }

    /// <summary>Routing snapshot before the escalation.</summary>
    public RoutingSnapshot PreviousRouting { get; init; } = default!;

    /// <summary>Routing snapshot after the escalation.</summary>
    public RoutingSnapshot NewRouting { get; init; } = default!;

    /// <summary>Escalated-by identity.</summary>
    public EscalatedBy EscalatedBy { get; init; } = default!;

    /// <summary>Server-authoritative escalation timestamp.</summary>
    public DateTime EscalatedAt { get; init; }

    /// <summary>Always <see cref="EscalationType.ManualOverride"/> on this endpoint.</summary>
    public EscalationType EscalationSource { get; init; }

    /// <summary><c>true</c> when the existing claim was released as part of escalation.</summary>
    public bool ClaimReleased { get; init; }

    /// <summary>Effective release reason applied to the claim.</summary>
    public ClaimReleaseReason ClaimReleaseReasonValue { get; init; }

    /// <summary>Updated reroute count.</summary>
    public int RerouteCount { get; init; }

    /// <summary>
    /// <c>true</c> when the route would bounce back (target level has
    /// already rejected the case once); in this case
    /// <see cref="EscalationExhausted"/> is also <c>true</c>.
    /// </summary>
    public bool LoopGuardTriggered { get; init; }

    /// <summary>
    /// <c>true</c> when no further configured level exists and the
    /// fallback role has been notified (Approver US-7 AC-5).
    /// </summary>
    public bool EscalationExhausted { get; init; }

    /// <summary>
    /// Role that received the <c>ESCALATED</c> notification when
    /// <see cref="EscalationExhausted"/> is <c>true</c> (e.g., PLANT_MANAGER).
    /// </summary>
    public ApproverRole? FallbackNotifiedRole { get; init; }

    /// <summary>User ids notified by this escalation.</summary>
    public IReadOnlyList<Guid> NotifiedUserIds { get; init; } = Array.Empty<Guid>();

    /// <summary>Audit event ids produced by the handler.</summary>
    public IReadOnlyList<Guid> AuditEventIds { get; init; } = Array.Empty<Guid>();
}

/// <summary>Routing snapshot DTO reused from <c>ClaimIncident</c>.</summary>
public sealed record RoutingSnapshot
{
    public ApprovalLevel ApprovalLevel { get; init; }
    public ApproverRole ApproverRole { get; init; }
}

/// <summary>Nested identity DTO for <see cref="EscalateIncidentResult.EscalatedBy"/>.</summary>
public sealed record EscalatedBy
{
    public Guid UserId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public ApproverRole Role { get; init; }
    public ApprovalLevel ApprovalLevel { get; init; }
}
