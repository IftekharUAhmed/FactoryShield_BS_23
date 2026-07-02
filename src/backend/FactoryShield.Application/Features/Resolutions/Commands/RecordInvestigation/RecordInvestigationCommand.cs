using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Resolutions.Commands.RecordInvestigation;

/// <summary>
/// CQRS command that records (or upserts) an Investigation for a case
/// in the post-triage pipeline. Shape mirrors the request body of
/// <c>POST /v1/incidents/{incidentId}/investigation</c>
/// (api-contracts-resolver.md §4.1).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Upsert semantics.</strong> The endpoint is idempotent for
/// re-saves: the upsert key is <c>(case_id, investigation_lead)</c>;
/// repeated calls by the same Resolver / Investigation Lead update the
/// existing <c>investigation</c> row rather than creating a new one. The
/// <c>case_state_log</c> mirror records every change (Monitoring §12.3).
/// </para>
/// <para>
/// <strong>State transitions.</strong> When the case is in
/// <see cref="CaseState.InProgress"/> and meets the §2.4 entry criteria,
/// the first call auto-transitions the case to
/// <see cref="CaseState.Investigation"/> and writes
/// <c>metadata_json.event_subtype = "INVESTIGATION_STARTED"</c>. When
/// <c>rootCauseCode</c> is supplied, the handler transitions
/// <c>investigation_status</c> from <see cref="InvestigationStatus.InProgress"/>
/// to <see cref="InvestigationStatus.RootCauseIdentified"/>.
/// </para>
/// <para>
/// <strong>Methodology lock.</strong> Methodology is locked once the
/// case transitions out of <see cref="CaseState.Investigation"/>;
/// subsequent changes write a new <c>case_state_log</c> row with
/// <c>event_subtype = "INVESTIGATION_METHODOLOGY_CHANGED"</c> (§4.1 side
/// effects).
/// </para>
/// </remarks>
public sealed record RecordInvestigationCommand : IRequest<RecordInvestigationResult>
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>Surrogate primary key of the case under investigation.</summary>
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
    //  Investigation content (§4.1.1)
    // ──────────────────────────────────────────────────────────────

    /// <summary>Free-text investigation notes (max 10,000 chars).</summary>
    public string? InvestigationNotes { get; init; }

    /// <summary>
    /// Current investigation status. One of
    /// <see cref="InvestigationStatus.NotStarted"/>,
    /// <see cref="InvestigationStatus.InProgress"/>,
    /// <see cref="InvestigationStatus.RootCauseIdentified"/>, or
    /// <see cref="InvestigationStatus.Blocked"/>.
    /// </summary>
    public InvestigationStatus InvestigationStatus { get; init; }

    /// <summary>
    /// Root cause selection. Required when
    /// <see cref="InvestigationStatus"/> is
    /// <see cref="InvestigationStatus.RootCauseIdentified"/>; ignored
    /// otherwise.
    /// </summary>
    public RootCauseInput? RootCause { get; init; }

    /// <summary>
    /// Methodology + rationale. Required on the first call that ticks
    /// <c>checklistProgress[itemIndex = 1, completed = true]</c>; ignored
    /// otherwise. <c>rationale</c> is mandatory (≥ 50 chars after trim)
    /// when <see cref="MethodologyInput.Value"/> is
    /// <see cref="InvestigationMethodology.Other"/> (Monitoring
    /// NFR-AUD-METH-02).
    /// </summary>
    public MethodologyInput? Methodology { get; init; }

    /// <summary>
    /// Checklist tick rows. Each row mirrors
    /// <c>investigation_checklist_progress</c> (§12.1.9). The first tick
    /// (where <c>itemIndex = 1</c> and <c>completed = true</c>) MUST
    /// include <see cref="Methodology"/>.
    /// </summary>
    public IReadOnlyList<ChecklistProgressInput> ChecklistProgress { get; init; }
        = Array.Empty<ChecklistProgressInput>();

    /// <summary>
    /// Reporter follow-up request. When <see cref="ReporterFollowupInput.Requested"/>
    /// is <c>true</c>, the system schedules a follow-up via the
    /// Reporter's contact channel (or <c>reference_token</c> for
    /// confidential / anonymous reports).
    /// </summary>
    public ReporterFollowupInput? ReporterFollowup { get; init; }

    /// <summary>
    /// Reason the investigation is blocked. Required when
    /// <see cref="InvestigationStatus"/> is
    /// <see cref="InvestigationStatus.Blocked"/>; ignored otherwise.
    /// </summary>
    public string? BlockedReason { get; init; }

    /// <summary>
    /// Optional client-declared checklist progress percentage (0–100).
    /// The server recomputes the authoritative value from
    /// <see cref="ChecklistProgress"/>; the client value is used for
    /// advisory idempotency checks only.
    /// </summary>
    public int? ExpectedChecklistProgressPercent { get; init; }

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
    //  Nested DTOs — one-to-one with the §4.1.1 request body.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Root cause selection block. Carries the controlled-vocabulary
    /// <see cref="RootCauseCode"/>, an optional free-text
    /// <see cref="Description"/>, the prior value
    /// <see cref="PreviousRootCause"/> for audit before/after capture,
    /// and a <see cref="ChangeReason"/> required when the value
    /// changed (§4.1.1).
    /// </summary>
    public sealed record RootCauseInput
    {
        public RootCauseCode Code { get; init; }
        public string? Description { get; init; }
        public RootCauseCode? PreviousRootCause { get; init; }
        public string? ChangeReason { get; init; }
    }

    /// <summary>
    /// Investigation methodology block. <see cref="Rationale"/> is
    /// mandatory (≥ 50 chars after trim) when
    /// <see cref="Value"/> is <see cref="InvestigationMethodology.Other"/>.
    /// </summary>
    public sealed record MethodologyInput
    {
        public InvestigationMethodology Value { get; init; }
        public string? Rationale { get; init; }
    }

    /// <summary>
    /// Single checklist tick. Mirrors
    /// <c>investigation_checklist_progress</c> (§12.1.9).
    /// </summary>
    public sealed record ChecklistProgressInput
    {
        public int ItemIndex { get; init; }
        public string ItemLabel { get; init; } = string.Empty;
        public bool Completed { get; init; }
        public string? Comment { get; init; }
    }

    /// <summary>
    /// Reporter follow-up request. <see cref="Note"/> is required when
    /// <see cref="Requested"/> is <c>true</c> (max 500 chars).
    /// </summary>
    public sealed record ReporterFollowupInput
    {
        public bool Requested { get; init; }
        public string? Note { get; init; }
    }
}

// ───────────────────────────────────────────────────────────────
//  Result DTO — enums lifted to FactoryShield.Domain.Enums so the
//  InvestigationChecklistProgress aggregate can reference them directly.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Result of <see cref="RecordInvestigationCommand"/>. Mirrors the
/// canonical response shape in <c>api-contracts-resolver.md</c> §4.1
/// Response.
/// </summary>
public sealed record RecordInvestigationResult
{
    /// <summary>Case id under investigation.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Server-generated investigation id.</summary>
    public Guid InvestigationId { get; init; }

    /// <summary>Current investigation status after the write.</summary>
    public InvestigationStatus InvestigationStatus { get; init; }

    /// <summary>Root-cause block (post-write).</summary>
    public RootCauseEcho? RootCause { get; init; }

    /// <summary>Methodology block (post-write).</summary>
    public MethodologyEcho Methodology { get; init; } = default!;

    /// <summary>Checklist progress block (post-write).</summary>
    public ChecklistProgressSummary ChecklistProgress { get; init; } = default!;

    /// <summary>Stage-exit eligibility block.</summary>
    public StageExitEligibility StageExitEligibility { get; init; } = default!;

    /// <summary>Audit event ids produced by the handler.</summary>
    public IReadOnlyList<Guid> AuditEventIds { get; init; } = Array.Empty<Guid>();
}

/// <summary>Root-cause echo for <see cref="RecordInvestigationResult.RootCause"/>.</summary>
public sealed record RootCauseEcho
{
    public RootCauseCode Code { get; init; }
    public string? Description { get; init; }
    public SelectedByEcho SelectedBy { get; init; } = default!;
    public DateTime SelectedAt { get; init; }
}

/// <summary>Selected-by echo (shared across Investigation + CAPA responses).</summary>
public sealed record SelectedByEcho
{
    public Guid UserId { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
}

/// <summary>Methodology echo for <see cref="RecordInvestigationResult.Methodology"/>.</summary>
public sealed record MethodologyEcho
{
    public InvestigationMethodology Value { get; init; }
    public string? Rationale { get; init; }
    public DateTime? LockedAt { get; init; }
}

/// <summary>
/// Checklist progress summary for
/// <see cref="RecordInvestigationResult.ChecklistProgress"/>.
/// </summary>
public sealed record ChecklistProgressSummary
{
    public int CompletedCount { get; init; }
    public int TotalCount { get; init; }
    public int Percent { get; init; }
    public DateTime? LastTickAt { get; init; }
}

/// <summary>
/// Stage-exit eligibility block per §4.1 Response.
/// </summary>
public sealed record StageExitEligibility
{
    public bool CanTransitionToRcaReview { get; init; }
    public bool CanTransitionToVerification { get; init; }
    public string? BlockReason { get; init; }
}
