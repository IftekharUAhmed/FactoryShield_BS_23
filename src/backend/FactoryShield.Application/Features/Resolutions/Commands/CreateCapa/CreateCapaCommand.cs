using FactoryShield.Domain.Enums;
using FactoryShield.Application.Features.Resolutions.Commands.RecordInvestigation;
using MediatR;

namespace FactoryShield.Application.Features.Resolutions.Commands.CreateCapa;

/// <summary>
/// CQRS command that creates a new CAPA (Corrective and Preventive
/// Action) attached to an incident. Shape mirrors the request body of
/// <c>POST /v1/incidents/{incidentId}/capa</c>
/// (api-contracts-resolver.md §4.2).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Multi-call semantics.</strong> The endpoint is multi-call:
/// the Resolver may create one CAPA per call, but the API supports
/// creating multiple CAPAs for the same case via repeated calls (per
/// Resolver US-3 AC-3). The endpoint is NOT idempotent in the upsert
/// sense — distinct calls create distinct CAPAs; the <c>Idempotency-Key</c>
/// guards against duplicate submits on the same key (§4.2 Purpose).
/// </para>
/// <para>
/// <strong>Pre-conditions</strong> (engine-level guard; AC-INV-04 /
/// AC-CAPA-01):
/// </para>
/// <list type="bullet">
///   <item>An approved RCA exists: at least one <c>approval_event</c>
///         row with <c>approval_stage = "RCA_SIGNOFF"</c> and
///         <c>action = "APPROVE"</c> is on the case. Otherwise the
///         server returns HTTP 422 with <c>code = "RCA_SIGNOFF_MISSING"</c>.</item>
///   <item>The case is in <see cref="CaseState.CapaExecution"/>.</item>
///   <item>If the case has undergone ≥ 2 <c>CAPA_VERIFICATION = REJECT</c>
///         events (rejection-loop count threshold, default 2 per
///         Monitoring §2.5.2), a fresh <c>RCA_SIGNOFF = APPROVE</c>
///         written AFTER the most recent rejection is required. Otherwise
///         the server returns HTTP 422 with <c>code = "FRESH_RCA_REQUIRED"</c>
///         (AC-CAPA-05).</item>
///   <item>A <c>rootCauseCode</c> is already selected on the case
///         (<c>investigations.root_cause_code IS NOT NULL</c>); the
///         case-level root cause is reused as the CAPA's contextual
///         anchor.</item>
/// </list>
/// <para>
/// <strong>SLA calculation.</strong> The handler computes
/// <c>capa_sla_due_at = min(dueDate, now + CAPA_SLA)</c> (default 72h
/// per §4.5.1). The visible <see cref="DueDate"/> may exceed this; the
/// E-9 arming boundary always uses the closer bound.
/// </para>
/// </remarks>
public sealed record CreateCapaCommand : IRequest<CreateCapaResult>
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>Surrogate primary key of the case the CAPA is attached to.</summary>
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
    //  CAPA content (§4.2.1)
    // ──────────────────────────────────────────────────────────────

    /// <summary>Worker-facing title. Max 160 characters.</summary>
    public string ActionTitle { get; init; } = string.Empty;

    /// <summary>Free-text detail. Max 2,000 characters.</summary>
    public string? ActionDescription { get; init; }

    /// <summary>
    /// <see cref="CapaType.Corrective"/> vs <see cref="CapaType.Preventive"/>;
    /// a CAPA may be both — create two separate CAPAs in that case
    /// (§4.2.1).
    /// </summary>
    public CapaType CapaType { get; init; }

    /// <summary>Drives sub-clock weighting and notification priority.</summary>
    public CapaPriority Priority { get; init; }

    /// <summary>
    /// The named user responsible for executing the CAPA. The server
    /// validates that the user holds a role with department / facility
    /// match for the case (§4.2.1).
    /// </summary>
    public CapaOwnerInput AssignedOwner { get; init; } = default!;

    /// <summary>
    /// A second named user (often a department head) who co-signs
    /// completion. When present, a <c>CAPA_VERIFICATION</c> approval
    /// event requires this user's signature in addition to the
    /// Compliance Officer's (per §2.5 RACI Activity 16).
    /// </summary>
    public CapaOwnerInput? DelegatedApprover { get; init; }

    /// <summary>
    /// Mandatory per Resolver US-3 AC-2. The server validates
    /// <c>dueDate ≤ now + maxCapaHorizonDays</c> (configurable; default
    /// 30 days) and warns (HTTP 422 <c>DUE_DATE_OUT_OF_HORIZON</c>) if
    /// exceeded. The server ALSO computes
    /// <c>capa_sla_due_at = min(dueDate, now + CAPA_SLA)</c> and uses
    /// the closer bound for E-9 arming.
    /// </summary>
    public DateTime DueDate { get; init; }

    /// <summary>
    /// Initial completion percentage. Default 0. Allowed range
    /// <c>0 ≤ x ≤ 100</c>. When the value would imply a state transition
    /// (e.g., 100 without COMPLETED), the server treats it as a hint
    /// and re-derives <c>actionStatus</c> from the PATCH endpoint.
    /// </summary>
    public int? CompletionPercentage { get; init; }

    /// <summary>
    /// Initial status. Default <see cref="CapaActionStatus.Open"/>.
    /// Setting <see cref="CapaActionStatus.InProgress"/> on create is
    /// permitted (the CAPA is implicitly "in flight" when the assigned
    /// owner has already begun). <see cref="CapaActionStatus.Completed"/>,
    /// <see cref="CapaActionStatus.Cancelled"/>,
    /// <see cref="CapaActionStatus.Verified"/>, and
    /// <see cref="CapaActionStatus.Overdue"/> are rejected as
    /// <c>initialStatus</c> (HTTP 422 <c>INVALID_INITIAL_STATUS</c>).
    /// </summary>
    public CapaActionStatus InitialStatus { get; init; } = CapaActionStatus.Open;

    /// <summary>
    /// Cross-references to other CAPAs (e.g., this corrective CAPA
    /// executes a prior preventive CAPA's defined action). When
    /// provided, the server validates that every referenced CAPA exists
    /// on the same case and that the caller has visibility.
    /// </summary>
    public IReadOnlyList<Guid> LinkedCapaIds { get; init; }
        = Array.Empty<Guid>();

    /// <summary>Free-text note attached to the creation audit row.</summary>
    public string? EvidenceNote { get; init; }

    /// <summary>
    /// The Resolver's planning estimate. Defaults to the configured
    /// CAPA SLA (<c>[Default] 72h</c>). Stored for the Resolver
    /// dashboard; does NOT alter the SLA clock — that uses
    /// <c>capa_sla_due_at</c> derived from <see cref="DueDate"/>.
    /// </summary>
    public int? ExpectedClosureWindowHours { get; init; }

    /// <summary>
    /// Additional roles to copy (default empty). Honored subject to
    /// anti-spam dedupe (Monitoring §13.4).
    /// </summary>
    public IReadOnlyList<ApproverRole> Notify { get; init; }
        = Array.Empty<ApproverRole>();

    // ──────────────────────────────────────────────────────────────
    //  Server-injected context (set by the controller from the JWT)
    // ──────────────────────────────────────────────────────────────

    /// <summary>Resolver's user ID (sub claim).</summary>
    public Guid ResolverId { get; init; }

    /// <summary>Resolver's role (e.g., <see cref="ApproverRole.Resolver"/>).</summary>
    public ApproverRole ResolverRole { get; init; }

    /// <summary>Tenant (facility) partitioning key from the JWT.</summary>
    public Guid TenantId { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Nested DTOs — one-to-one with the §4.2.1 request body.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Named CAPA owner / co-signer. <see cref="UserId"/> is the
    /// system-of-record identity; <see cref="DisplayName"/> is
    /// server-echoed.
    /// </summary>
    public sealed record CapaOwnerInput
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
    }
}

// ───────────────────────────────────────────────────────────────
//  Result DTO — enums lifted to FactoryShield.Domain.Enums so the
//  CorrectiveAction aggregate root can reference them directly.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Result of <see cref="CreateCapaCommand"/>. Mirrors the canonical
/// response shape in <c>api-contracts-resolver.md</c> §4.2 Response.
/// </summary>
public sealed record CreateCapaResult
{
    /// <summary>Case id the CAPA is attached to.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Server-generated CAPA id.</summary>
    public Guid CapaId { get; init; }

    /// <summary>State before the CAPA create (always <c>CAPA_EXECUTION</c>).</summary>
    public CaseState PreviousState { get; init; }

    /// <summary>State after the CAPA create (always <c>CAPA_EXECUTION</c>).</summary>
    public CaseState CurrentState { get; init; }

    /// <summary>Persisted CAPA block.</summary>
    public CapaEcho Capa { get; init; } = default!;

    /// <summary>SLA sub-clock block (post-clamp to <c>min(dueDate, now + CAPA_SLA)</c>).</summary>
    public CapaSlaBlock Sla { get; init; } = default!;

    /// <summary>Rejection-loop context block.</summary>
    public CapaLoopContext LoopContext { get; init; } = default!;

    /// <summary>Audit event ids produced by the handler.</summary>
    public IReadOnlyList<Guid> AuditEventIds { get; init; } = Array.Empty<Guid>();
}

/// <summary>Persisted CAPA echo for <see cref="CreateCapaResult.Capa"/>.</summary>
public sealed record CapaEcho
{
    public Guid CapaId { get; init; }
    public string ActionTitle { get; init; } = string.Empty;
    public string? ActionDescription { get; init; }
    public CapaType CapaType { get; init; }
    public CapaPriority Priority { get; init; }
    public int CompletionPercentage { get; init; }
    public CapaActionStatus ActionStatus { get; init; }
    public CapaOwnerEcho AssignedOwner { get; init; } = default!;
    public CapaOwnerEcho? DelegatedApprover { get; init; }
    public DateTime DueDate { get; init; }
    public SelectedByEcho CreatedBy { get; init; } = default!;
    public DateTime CreatedAt { get; init; }
}

/// <summary>CAPA owner echo (shared with Investigation).</summary>
public sealed record CapaOwnerEcho
{
    public Guid UserId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
}

/// <summary>SLA sub-clock block for <see cref="CreateCapaResult.Sla"/>.</summary>
public sealed record CapaSlaBlock
{
    public DateTime CapaSlaDueAt { get; init; }
    public int CapaSlaMinutes { get; init; }
    public SlaStatus SlaStatus { get; init; }
}

/// <summary>Rejection-loop context block for <see cref="CreateCapaResult.LoopContext"/>.</summary>
public sealed record CapaLoopContext
{
    public int CapaRejectionLoopCount { get; init; }
    public bool FreshRcaRequired { get; init; }
    public DateTime? FreshRcaApprovedAt { get; init; }
}

/// <summary>SLA status. Mirrors <c>api-contracts-resolver.md</c> §2 enum values.</summary>
public enum SlaStatus
{
    OnTrack = 1,
    AtRisk = 2,
    Breached = 3
}
