using FactoryShield.Domain.Enums;
using FactoryShield.Application.Features.Resolutions.Commands.CreateCapa;
using FactoryShield.Application.Features.Resolutions.Commands.RecordInvestigation;
using MediatR;

namespace FactoryShield.Application.Features.Resolutions.Commands.UpdateCapaStatus;

/// <summary>
/// CQRS command that updates the status of an existing CAPA. Shape
/// mirrors the request body of
/// <c>PATCH /v1/incidents/{incidentId}/capa/{capaId}/status</c>
/// (api-contracts-resolver.md §4.3).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Optimistic concurrency.</strong> The command carries TWO
/// concurrency tokens: <see cref="ExpectedVersion"/> on the case
/// (<c>cases.version</c>) and <see cref="ExpectedCapaVersion"/> on the
/// CAPA row (<c>corrective_action.version</c>). Mismatch on either
/// returns HTTP 409 (§5.4).
/// </para>
/// <para>
/// <strong>Status transition matrix.</strong> The §4.3.2 matrix is
/// enforced by the handler. Notable guards:
/// </para>
/// <list type="bullet">
///   <item><c>VERIFIED</c> is reserved for the verification approval
///         flow — this PATCH will not transition to it. The engine
///         requires a prior <c>CAPA_VERIFICATION = APPROVE</c>
///         <c>approval_event</c> row; otherwise the handler returns
///         HTTP 422 <c>VERIFICATION_APPROVAL_MISSING</c>.</item>
///   <item><c>OVERDUE</c> is engine-only — the SLA worker fires it
///         when <c>capa_sla_due_at &lt; now</c>. The Resolver cannot
///         SET it from this endpoint (HTTP 422
///         <c>INVALID_TRANSITION</c>).</item>
///   <item><c>COMPLETED</c> requires <c>completionPercentage = 100</c>
///         AND a <see cref="ClosureReason"/>.</item>
///   <item><c>CANCELLED</c> requires a <see cref="ClosureReason"/>.</item>
///   <item><c>BLOCKED</c> requires a <see cref="BlockedReason"/>.</item>
/// </list>
/// <para>
/// <strong>E-9 breach.</strong> When the CAPA's <c>capa_sla_due_at</c>
/// is in the past AND the caller is not the override path, the handler
/// returns HTTP 422 <c>E9_BREACH_ACKNOWLEDGMENT_REQUIRED</c> with
/// <c>minOverrideReasonLength = 20</c>. The override path is:
/// </para>
/// <list type="bullet">
///   <item><c>Override.IsOverride = true</c></item>
///   <item><c>Override.OverrideRole</c> is
///         <see cref="ApproverRole.PlantManager"/> (operational
///         override / E-9 remediation) or
///         <see cref="ApproverRole.ComplianceOfficer"/> (verification
///         override / E-9 remediation).</item>
///   <item><c>Override.OverrideReason</c> is supplied (enum) AND the
///         free-text <c>OverrideReasonText</c> is ≥ 20 chars.</item>
///   <item><c>Override.AcknowledgeE9Breach = true</c>.</item>
/// </list>
/// </remarks>
public sealed record UpdateCapaStatusCommand : IRequest<UpdateCapaStatusResult>
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>Surrogate primary key of the case the CAPA is attached to.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Surrogate primary key of the CAPA being updated.</summary>
    public Guid CapaId { get; init; }

    /// <summary>
    /// Optimistic-concurrency token from the prior <c>GET /v1/incidents/{id}</c>
    /// response. Mismatch returns HTTP 409 (api-contracts §1.6).
    /// </summary>
    public long ExpectedVersion { get; init; }

    /// <summary>
    /// Optimistic-concurrency token on the CAPA row. Mismatch returns
    /// HTTP 409 carrying <c>currentCapaVersion</c> in the response.
    /// </summary>
    public long ExpectedCapaVersion { get; init; }

    /// <summary>
    /// Idempotency-Key request header (UUID). Enforced upstream by the
    /// idempotency middleware; surfaced here for replay diagnostics.
    /// </summary>
    public Guid? IdempotencyKey { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Status update shape (§4.3.1)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Target status. Allowed target values depend on the current
    /// status; see §4.3.2 transition matrix.
    /// </summary>
    public CapaActionStatus ActionStatus { get; init; }

    /// <summary><c>0 ≤ x ≤ 100</c>. Required to be 100 when <see cref="ActionStatus"/> is <see cref="CapaActionStatus.Completed"/>.</summary>
    public int? CompletionPercentage { get; init; }

    /// <summary>Free-text note attached to the status-change audit row. Max 2,000 chars.</summary>
    public string? ProgressNote { get; init; }

    /// <summary>Free-text note linking the CAPA's evidence artifacts. Max 1,000 chars.</summary>
    public string? EvidenceNote { get; init; }

    /// <summary>
    /// Required when <see cref="ActionStatus"/> is
    /// <see cref="CapaActionStatus.Completed"/> or
    /// <see cref="CapaActionStatus.Cancelled"/>; ignored otherwise.
    /// </summary>
    public CapaClosureReason? ClosureReason { get; init; }

    /// <summary>
    /// Override block. When <see cref="CapaOverride.IsOverride"/> is
    /// <c>false</c>, the caller must hold owner-level authority
    /// (§1.3.1). When <c>true</c>, the caller must hold
    /// <see cref="ApproverRole.PlantManager"/> or
    /// <see cref="ApproverRole.ComplianceOfficer"/> role AND provide
    /// <see cref="CapaOverride.OverrideRole"/>,
    /// <see cref="CapaOverride.OverrideReason"/>, and (when an E-9
    /// breach is active) <see cref="CapaOverride.AcknowledgeE9Breach"/>
    /// = <c>true</c> with a free-text reason of length ≥ 20.
    /// </summary>
    public CapaOverride Override { get; init; } = default!;

    /// <summary>
    /// Optional cross-references added during this update. Each entry
    /// is validated against the on-record CAPAs on the same case.
    /// </summary>
    public IReadOnlyList<Guid> LinkedCapaIds { get; init; }
        = Array.Empty<Guid>();

    /// <summary>
    /// Required when <see cref="ActionStatus"/> is
    /// <see cref="CapaActionStatus.Blocked"/>; ignored otherwise.
    /// </summary>
    public string? BlockedReason { get; init; }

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
    //  Nested DTOs — one-to-one with the §4.3.1 request body.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// CAPA override block. Drives the override path for the
    /// <c>PLANT_MANAGER</c> / <c>COMPLIANCE_OFFICER</c> roles, the
    /// E-9 breach acknowledgment, and the verification-override
    /// reopens (§1.3.1 + §4.3 Pre-conditions).
    /// </summary>
    public sealed record CapaOverride
    {
        /// <summary>
        /// <c>true</c> when the caller is using an override path
        /// (must hold <see cref="ApproverRole.PlantManager"/> or
        /// <see cref="ApproverRole.ComplianceOfficer"/>).
        /// </summary>
        public bool IsOverride { get; init; }

        /// <summary>
        /// The role the caller is acting as on this update. Required
        /// when <see cref="IsOverride"/> is <c>true</c>.
        /// </summary>
        public ApproverRole? OverrideRole { get; init; }

        /// <summary>
        /// The override reason enum. Required when
        /// <see cref="IsOverride"/> is <c>true</c>.
        /// </summary>
        public CapaOverrideReason? OverrideReason { get; init; }

        /// <summary>
        /// Free-text justification, surfaced in the audit row. The
        /// validator enforces ≥ 20 chars when
        /// <see cref="AcknowledgeE9Breach"/> is <c>true</c>.
        /// </summary>
        public string? OverrideReasonText { get; init; }

        /// <summary>
        /// <c>true</c> when the caller is acknowledging an active E-9
        /// SLA breach. Required <c>true</c> when an E-9 breach is
        /// active and the caller wants the update accepted.
        /// </summary>
        public bool AcknowledgeE9Breach { get; init; }
    }
}

// ───────────────────────────────────────────────────────────────
//  Result DTO — enums lifted to FactoryShield.Domain.Enums so the
//  CorrectiveAction aggregate root can reference them directly.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Result of <see cref="UpdateCapaStatusCommand"/>. Mirrors the
/// canonical response shape in <c>api-contracts-resolver.md</c> §4.3
/// Response.
/// </summary>
public sealed record UpdateCapaStatusResult
{
    /// <summary>Case id the CAPA is attached to.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>CAPA id that was updated.</summary>
    public Guid CapaId { get; init; }

    /// <summary>New optimistic-concurrency token on the CAPA row.</summary>
    public long CapaVersion { get; init; }

    /// <summary>Status before the update.</summary>
    public CapaActionStatus PreviousStatus { get; init; }

    /// <summary>Status after the update.</summary>
    public CapaActionStatus CurrentStatus { get; init; }

    /// <summary>Updated completion percentage.</summary>
    public int CompletionPercentage { get; init; }

    /// <summary>Closure timestamp; null unless the target status is <see cref="CapaActionStatus.Completed"/>.</summary>
    public DateTime? CompletionDate { get; init; }

    /// <summary>Closure reason; null unless the target status is <see cref="CapaActionStatus.Completed"/> or <see cref="CapaActionStatus.Cancelled"/>.</summary>
    public CapaClosureReason? ClosureReason { get; init; }

    /// <summary>SLA sub-clock block (post-update).</summary>
    public CapaStatusSlaBlock Sla { get; init; } = default!;

    /// <summary>Rejection-loop context block.</summary>
    public CapaStatusLoopContext LoopContext { get; init; } = default!;

    /// <summary>Stage-exit eligibility block (populated when the target status is <see cref="CapaActionStatus.Completed"/>).</summary>
    public StageExitEligibility? StageExitEligibility { get; init; }

    /// <summary>Lifecycle block (case state + CAPA progress counters).</summary>
    public CapaStatusLifecycle Lifecycle { get; init; } = default!;

    /// <summary>Audit event ids produced by the handler.</summary>
    public IReadOnlyList<Guid> AuditEventIds { get; init; } = Array.Empty<Guid>();
}

/// <summary>SLA sub-clock block for <see cref="UpdateCapaStatusResult.Sla"/>.</summary>
public sealed record CapaStatusSlaBlock
{
    public DateTime CapaSlaDueAt { get; init; }
    public int CapaSlaRemainingSeconds { get; init; }
    public SlaStatus SlaStatus { get; init; }
    public bool E9Armed { get; init; }
    public DateTime? E9FiredAt { get; init; }
    public DateTime? E9AcknowledgedAt { get; init; }
}

/// <summary>Rejection-loop context block for <see cref="UpdateCapaStatusResult.LoopContext"/>.</summary>
public sealed record CapaStatusLoopContext
{
    public int CapaRejectionLoopCount { get; init; }
    public bool FreshRcaRequired { get; init; }
    public bool Escalated { get; init; }
    public int Threshold { get; init; }
}

/// <summary>Lifecycle block for <see cref="UpdateCapaStatusResult.Lifecycle"/>.</summary>
public sealed record CapaStatusLifecycle
{
    public CaseState State { get; init; }
    public RoutingEcho? RoutedTo { get; init; }
    public int? AllCapasCompletedCount { get; init; }
    public int? AllCapasTotalCount { get; init; }
}

/// <summary>Routing snapshot (reused across the API).</summary>
public sealed record RoutingEcho
{
    public string ApprovalLevel { get; init; } = string.Empty;
    public string ApproverRole { get; init; } = string.Empty;
}
