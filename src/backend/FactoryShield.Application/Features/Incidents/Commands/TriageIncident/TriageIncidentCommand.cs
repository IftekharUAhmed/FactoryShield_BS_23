using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Incidents.Commands.TriageIncident;

/// <summary>
/// CQRS command that performs the Initial Triage of a submitted incident.
/// Shape mirrors the request body of
/// <c>POST /v1/incidents/{incidentId}/triage</c>
/// (api-contracts-incident.md §5.1).
/// </summary>
/// <remarks>
/// <para>
/// Triage is the supervisor's first authoritative pass: it refines the
/// reporter-submitted category / severity, attaches or refines the RMG
/// context, optionally records the initial business-impact estimate, and
/// transitions the case from <see cref="CaseState.Submitted"/> to
/// <see cref="CaseState.Triaged"/> (and onwards per routing rules).
/// </para>
/// <para>
/// The full handler for this command lives in the Application layer's
/// incident workflow package; this file only declares the contract the
/// controller binds to.
/// </para>
/// </remarks>
public sealed record TriageIncidentCommand : IRequest<Unit>
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>Surrogate primary key of the case being triaged.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>
    /// Optimistic-concurrency token from the prior <c>GET /v1/incidents/{id}</c>
    /// response. Required; mismatch returns HTTP 409 (api-contracts §5.1.4).
    /// </summary>
    public long ExpectedVersion { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Classification — both fields use the {value, previousValue,
    //  changeReason} shape so the audit log captures before/after per
    //  Approver Epic 2 §US-6.
    // ──────────────────────────────────────────────────────────────

    /// <summary>Triager-authoritative category.</summary>
    public CategoryReclassification Category { get; init; } = default!;

    /// <summary>Triager-authoritative severity.</summary>
    public SeverityReclassification Severity { get; init; } = default!;

    // ──────────────────────────────────────────────────────────────
    //  1:1 child writes (both optional; RMG recommended, business impact
    //  optional at triage).
    // ──────────────────────────────────────────────────────────────

    /// <summary>Optional RMG context upsert (§12.1.11).</summary>
    public RmgContextInput? RmgContext { get; init; }

    /// <summary>Optional initial business-impact estimate (§12.1.12).</summary>
    public BusinessImpactInput? BusinessImpact { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Routing + post-triage transition
    // ──────────────────────────────────────────────────────────────

    /// <summary>Optional routing decisions (Approver Epic 2 §US-4).</summary>
    public RoutingDecision? Routing { get; init; }

    /// <summary>
    /// Free-text rationale; mirrored into <c>case_comment_log</c>
    /// (kind = <c>REVIEWER_COMMENT</c>).
    /// </summary>
    public string? TriageNotes { get; init; }

    /// <summary>
    /// When <c>true</c>, the case is auto-claimed by the calling supervisor
    /// (Approver Epic 2 §US-2). Defaults to <c>true</c> server-side.
    /// </summary>
    public bool ClaimIncident { get; init; } = true;

    // ──────────────────────────────────────────────────────────────
    //  Server-injected context (set by the controller from the JWT).
    // ──────────────────────────────────────────────────────────────

    /// <summary>Triager's user ID (sub claim).</summary>
    public Guid SupervisorId { get; init; }

    /// <summary>Tenant (facility) partitioning key from the JWT.</summary>
    public Guid TenantId { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Nested DTOs — one-to-one with the §5.1 request body.
    // ──────────────────────────────────────────────────────────────

    /// <summary>Triager-authoritative category, with before / after / change-reason.</summary>
    public sealed record CategoryReclassification
    {
        public IncidentCategory Value { get; init; }
        public IncidentCategory PreviousValue { get; init; }
        public string? ChangeReason { get; init; }
    }

    /// <summary>Triager-authoritative severity, with before / after / change-reason.</summary>
    public sealed record SeverityReclassification
    {
        public Severity Value { get; init; }
        public Severity PreviousValue { get; init; }
        public string? ChangeReason { get; init; }
    }

    /// <summary>RMG context upsert payload (§5.1.1 rmgContext.* fields).</summary>
    public sealed record RmgContextInput
    {
        public string BuyerName { get; init; } = string.Empty;
        public string StyleNumber { get; init; } = string.Empty;
        public string? ProductionOrderId { get; init; }
        public RmgSubCategory? SubCategory { get; init; }
        public RmgDepartment? Department { get; init; }
        public Guid? LineId { get; init; }
        public RmgContextSource Source { get; init; }
        public decimal? ConfidenceScore { get; init; }
    }

    /// <summary>Initial business-impact estimate (§5.1.1 businessImpact.* fields).</summary>
    public sealed record BusinessImpactInput
    {
        public int? AffectedQuantity { get; init; }
        public UnitOfMeasure? UnitOfMeasure { get; init; }
        public decimal? EstimatedLossUsd { get; init; }
        public string? CurrencyNative { get; init; }
        public decimal? LossNativeAmount { get; init; }
        public decimal? FxRateSnapshot { get; init; }
        public DateTime? FxRateSnapshotAt { get; init; }
        public ConfidenceLevel? Confidence { get; init; }
        public string? Notes { get; init; }
    }

    /// <summary>Routing decisions driven by the triager (§5.1.1 routing.* fields).</summary>
    public sealed record RoutingDecision
    {
        public bool NextApprovalLevelRequired { get; init; }
        public bool AssignDirectly { get; init; }
        public Guid? AssignedResolverId { get; init; }
        public string? HandoffNote { get; init; }
    }
}