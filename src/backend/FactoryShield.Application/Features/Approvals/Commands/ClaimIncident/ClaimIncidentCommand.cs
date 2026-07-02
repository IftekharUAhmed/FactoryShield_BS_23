using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Approvals.Commands.ClaimIncident;

/// <summary>
/// CQRS command that records an explicit claim of an incident by an Approver
/// (Supervisor / Safety Officer / Compliance Officer / Plant Manager).
/// Shape mirrors the request body of <c>POST /v1/incidents/{incidentId}/claim</c>
/// (api-contracts-approver.md §4.1).
/// </summary>
/// <remarks>
/// <para>
/// Per Approver Epic 2 US-2, claiming is a precondition for any decision
/// action. The endpoint is idempotent for the same caller — re-claiming
/// by the current claim owner returns the existing claim unchanged.
/// </para>
/// <para>
/// If the caller's <see cref="ApprovalLevel"/> is higher than the case's
/// current routing level, the handler auto-escalates the case as a side
/// effect (Approver Epic 2 US-7 AC-3) and the response carries
/// <c>autoEscalated = true</c>.
/// </para>
/// </remarks>
public sealed record ClaimIncidentCommand : IRequest<ClaimIncidentResult>
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>Surrogate primary key of the case being claimed.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>
    /// Optimistic-concurrency token from the prior <c>GET /v1/incidents/{id}</c>
    /// response. Required; mismatch returns HTTP 409 (api-contracts §4.1.1).
    /// </summary>
    public long ExpectedVersion { get; init; }

    /// <summary>
    /// Idempotency-Key request header (UUID). Enforced upstream by the
    /// idempotency middleware; surfaced here so the handler can persist it
    /// alongside the claim for replay diagnostics.
    /// </summary>
    public Guid? IdempotencyKey { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Claim shape (§4.1 fields)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Minutes until the auto-release worker releases an inactive claim
    /// (default 60, allowed range 5–240 per the contract).
    /// </summary>
    public int? ClaimTimeoutMinutes { get; init; }

    /// <summary>
    /// Free-text hint visible only inside the case timeline
    /// (<c>case_state_log.metadata_json.handoff_hint</c>). Max 500 characters.
    /// </summary>
    public string? HandoffHint { get; init; }

    /// <summary>
    /// Admin / Compliance-only. When <c>true</c>, the caller force-releases
    /// an existing claim from another Approver. Requires
    /// <c>FORCE_CLAIM_OVERRIDE</c> permission.
    /// </summary>
    public bool ForceClaim { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Server-injected context (set by the controller from the JWT).
    // ──────────────────────────────────────────────────────────────

    /// <summary>Approver's user ID (sub claim).</summary>
    public Guid ApproverId { get; init; }

    /// <summary>Approver's role (e.g., <see cref="ApproverRole.Supervisor"/>).</summary>
    public ApproverRole ApproverRole { get; init; }

    /// <summary>Approver's approval level (e.g., <see cref="ApprovalLevel.Supervisor"/>).</summary>
    public ApprovalLevel ApproverLevel { get; init; }

    /// <summary>Tenant (facility) partitioning key from the JWT.</summary>
    public Guid TenantId { get; init; }
}

/// <summary>
/// Result of <see cref="ClaimIncidentCommand"/>. Mirrors the canonical
/// response shape in api-contracts-approver.md §4.1.
/// </summary>
public sealed record ClaimIncidentResult
{
    /// <summary>Case id that was claimed.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Server-generated claim id.</summary>
    public Guid ClaimId { get; init; }

    /// <summary>State before the claim write.</summary>
    public CaseState PreviousState { get; init; }

    /// <summary>State after the claim write.</summary>
    public CaseState CurrentState { get; init; }

    /// <summary>Claimed-by identity.</summary>
    public ClaimedBy ClaimedBy { get; init; } = default!;

    /// <summary>Server-authoritative claim timestamp.</summary>
    public DateTime ClaimedAt { get; init; }

    /// <summary>Auto-release boundary (<c>claimedAt + claimTimeoutMinutes</c>).</summary>
    public DateTime ClaimExpiresAt { get; init; }

    /// <summary>Effective claim timeout (post-clamping).</summary>
    public int ClaimTimeoutMinutes { get; init; }

    /// <summary>
    /// <c>true</c> when the caller was at a higher approval level than the
    /// case's current <c>routed_to_level</c> and an implicit escalation was
    /// applied (Approver US-7 AC-3).
    /// </summary>
    public bool AutoEscalated { get; init; }

    /// <summary>
    /// <c>true</c> when this call was an idempotent re-claim by the same
    /// caller (no state mutation).
    /// </summary>
    public bool AlreadyClaimedByCaller { get; init; }

    /// <summary>
    /// Routing snapshot after the claim. When <see cref="AutoEscalated"/>
    /// is <c>true</c>, this reflects the caller's level.
    /// </summary>
    public RoutingSnapshot Routing { get; init; } = default!;

    /// <summary>Audit event ids produced by the handler.</summary>
    public IReadOnlyList<Guid> AuditEventIds { get; init; } = Array.Empty<Guid>();
}

/// <summary>Nested identity DTO for <see cref="ClaimIncidentResult.ClaimedBy"/>.</summary>
public sealed record ClaimedBy
{
    public Guid UserId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public ApproverRole Role { get; init; }
    public ApprovalLevel ApprovalLevel { get; init; }
}

/// <summary>Nested routing snapshot for <see cref="ClaimIncidentResult.Routing"/>.</summary>
public sealed record RoutingSnapshot
{
    public ApprovalLevel ApprovalLevel { get; init; }
    public ApproverRole ApproverRole { get; init; }
}