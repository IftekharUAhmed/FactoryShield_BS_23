using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;

namespace FactoryShield.Application.Common.Abstractions.Persistence.Repositories;

// ──────────────────────────────────────────────────────────────────
//  Read filters — colocated POCOs that capture the dashboard
//  list-endpoint query parameters without leaking EF Core types.
// ──────────────────────────────────────────────────────────────────

/// <summary>
/// Read-side filter set for the Reporter Dashboard
/// (<c>GET /v1/me/incidents</c>). The reporter is identified via the
/// <c>reporterId</c> token — the dashboard is strictly caller-scoped
/// and cannot be re-targeted at another user by the API layer.
/// </summary>
public sealed record ReporterIncidentListFilter
{
    /// <summary>Reporter user id (<c>sub</c> claim).</summary>
    public Guid ReporterId { get; init; }

    /// <summary>Optional state filter — when empty, all non-terminal states plus recently-closed are returned.</summary>
    public IReadOnlyList<CaseState>? States { get; init; }

    /// <summary>Pagination — 1-based page index.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Pagination — items per page (capped at the controller layer).</summary>
    public int PageSize { get; init; } = 50;
}

/// <summary>
/// Read-side filter set for the Approver Review Queue
/// (<c>GET /v1/approvers/me/queue</c>). Supports state / severity
/// filtering and SLA-stage sort. The <c>RoutedToLevel</c> field narrows
/// the queue to the caller's current approval band; the handler
/// resolves it from the JWT <c>approval_level</c> claim.
/// </summary>
public sealed record ReviewQueueFilter
{
    /// <summary>Tenant (facility) partitioning key — from the JWT <c>tenant_id</c> claim.</summary>
    public Guid TenantId { get; init; }

    /// <summary>Approval level of the caller — used to filter by <c>case.routed_to_level</c>.</summary>
    public ApprovalLevel RoutedToLevel { get; init; }

    /// <summary>Optional state filter (defaults to <c>SUBMITTED, TRIAGED</c> per §4.5).</summary>
    public IReadOnlyList<CaseState>? States { get; init; }

    /// <summary>Optional severity filter.</summary>
    public IReadOnlyList<Severity>? Severities { get; init; }

    /// <summary>Sort mode — default is <c>slaDueAt:asc</c> per §4.5.</summary>
    public ReviewQueueSort Sort { get; init; } = ReviewQueueSort.SlaDueAtAsc;

    /// <summary>Pagination — 1-based page index.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Pagination — items per page.</summary>
    public int PageSize { get; init; } = 50;
}

/// <summary>Sort modes for the Approver Review Queue. Maps to the §4.5 <c>sort</c> query param.</summary>
public enum ReviewQueueSort
{
    /// <summary>Default — earliest SLA due first.</summary>
    SlaDueAtAsc = 1,

    /// <summary>Highest severity first.</summary>
    SeverityDesc = 2,

    /// <summary>Oldest first (longest un-worked).</summary>
    AgeDesc = 3
}

/// <summary>
/// Read-side filter set for the Resolver Dashboard
/// (<c>GET /v1/resolvers/me/incidents</c>). The <c>ResolverId</c> field
/// scopes to cases where the calling user is the named owner of at
/// least one CAPA attached to the case.
/// </summary>
public sealed record AssignedIncidentListFilter
{
    /// <summary>Tenant (facility) partitioning key.</summary>
    public Guid TenantId { get; init; }

    /// <summary>Resolver user id (<c>sub</c> claim).</summary>
    public Guid ResolverId { get; init; }

    /// <summary>Optional state filter — when null, open (non-terminal) cases are returned.</summary>
    public IReadOnlyList<CaseState>? States { get; init; }

    /// <summary>Pagination — 1-based page index.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Pagination — items per page.</summary>
    public int PageSize { get; init; } = 50;
}

// ──────────────────────────────────────────────────────────────────
//  Paged-result projection — colocated so the dashboard queries can
//  return a (items, totalCount, page, pageSize) tuple without
//  referencing any EF Core type at the Application boundary.
// ──────────────────────────────────────────────────────────────────

/// <summary>
/// Paged result envelope for dashboard list queries.
/// </summary>
/// <typeparam name="T">Item projection type.</typeparam>
public sealed record PagedResult<T>
{
    /// <summary>Current page (1-based).</summary>
    public int Page { get; init; }

    /// <summary>Items per page.</summary>
    public int PageSize { get; init; }

    /// <summary>Total matching row count (pre-pagination).</summary>
    public int TotalCount { get; init; }

    /// <summary>Items on this page.</summary>
    public IReadOnlyList<T> Items { get; init; } = Array.Empty<T>();
}

/// <summary>
/// Repository abstraction for the <see cref="Case"/> aggregate root.
/// Implementation lives in the Infrastructure layer.
/// </summary>
/// <remarks>
/// <para>
/// The repository exposes only the operations the Application layer
/// actually needs. It deliberately omits <c>IQueryable</c> / specification
/// patterns — read-side queries live behind query handlers that can target
/// a dedicated read model if needed.
/// </para>
/// </remarks>
public interface ICaseRepository
{
    /// <summary>
    /// Adds a new <see cref="Case"/> aggregate (and its 1:1 children) to the
    /// unit-of-work change tracker. The aggregate is persisted when the
    /// surrounding <see cref="IUnitOfWork"/> is saved.
    /// </summary>
    /// <param name="case">Aggregate root to add.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task AddAsync(Case @case, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a <see cref="Case"/> aggregate by its surrogate id, scoped to
    /// the caller's tenant. Returns <c>null</c> when the case is not found
    /// OR not visible to the caller's tenant — both cases must produce the
    /// same response at the API layer (information-hiding per
    /// <c>api-contracts-approver.md</c> §1.3.1).
    /// </summary>
    /// <remarks>
    /// Returns an <c>AsNoTracking()</c> aggregate — safe for read-only
    /// projection to a DTO. Callers that need to mutate the entity should
    /// use <see cref="GetByIdForUpdateAsync"/> instead.
    /// </remarks>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="incidentId">Surrogate primary key of the case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The untracked <see cref="Case"/> aggregate, or <c>null</c> when not
    /// found / not visible. Callers should treat <c>null</c> as
    /// <c>404 Not Found</c> at the API layer.
    /// </returns>
    Task<Case?> GetByIdAsync(
        Guid tenantId,
        Guid incidentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Tracked counterpart to <see cref="GetByIdAsync"/>. Loads the
    /// <see cref="Case"/> aggregate with its 1:1 children
    /// (<see cref="RmgContext"/>, <see cref="BusinessImpact"/>) eager-loaded
    /// so update paths (e.g., the initial-triage endpoint) can mutate the
    /// aggregate and have the changes persisted by the surrounding
    /// <see cref="IUnitOfWork"/>.
    /// </summary>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="incidentId">Surrogate primary key of the case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The tracked <see cref="Case"/> aggregate with both 1:1 children
    /// attached, or <c>null</c> when not found / not visible.
    /// </returns>
    Task<Case?> GetByIdForUpdateAsync(
        Guid tenantId,
        Guid incidentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Appends a row to the <c>case_state_log</c> table. The INSERT is
    /// staged on the shared <c>DbContext</c> change tracker and is
    /// committed by the surrounding
    /// <see cref="IUnitOfWork.SaveChangesAsync"/> call so the audit
    /// emission is atomic with the case-level write that triggered it
    /// (NFR-REL-01).
    /// </summary>
    /// <param name="caseId">Owning case id.</param>
    /// <param name="fromState">Previous lifecycle state.</param>
    /// <param name="toState">New lifecycle state.</param>
    /// <param name="actorId">
    /// User who triggered the event. <c>null</c> for system-emitted
    /// events (e.g., the SLA worker firing rule E-8).
    /// </param>
    /// <param name="reasonCode">
    /// Stable reason-code from the canonical vocabulary
    /// (e.g., <c>"TRIAGE_COMPLETED"</c>,
    /// <c>"FINANCIAL_ESCALATION_FIRED"</c>).
    /// </param>
    /// <param name="metadataJson">
    /// Optional JSONB-encoded metadata payload. Use a typed POCO +
    /// <c>System.Text.Json.JsonSerializer.Serialize</c> for
    /// injection-safe construction.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task AppendStateLogAsync(
        Guid caseId,
        CaseState fromState,
        CaseState toState,
        Guid? actorId,
        string reasonCode,
        string? metadataJson,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a CAPA row by its surrogate id, scoped to the caller's tenant
    /// AND the owning case. Returns <c>null</c> when not found / not visible
    /// — both cases must produce the same response at the API layer
    /// (information-hiding per <c>api-contracts-resolver.md</c> §1.3.1).
    /// </summary>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="incidentId">Case id owning the CAPA.</param>
    /// <param name="capaId">Surrogate primary key of the CAPA row.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The tracked CAPA projection with the minimal fields the
    /// <c>UpdateCapaStatus</c> handler needs:
    /// <c>Id</c>, <c>CaseId</c>, <c>AssignedOwnerUserId</c>,
    /// <c>ActionStatus</c>, <c>CompletionPercentage</c>,
    /// <c>CapaSlaDueAt</c>, <c>Version</c>. Or <c>null</c> when not
    /// found / not visible.
    /// </returns>
    Task<CapaRow?> GetCapaByIdAsync(
        Guid tenantId,
        Guid incidentId,
        Guid capaId,
        CancellationToken cancellationToken = default);

    // ──────────────────────────────────────────────────────────────
    //  Dashboard read methods — AsNoTracking list projections used
    //  by the three persona dashboards (Reporter, Approver, Resolver).
    //  All three are caller-scoped — the caller identity is taken
    //  from the JWT claims and stamped into the filter, never read
    //  from a query parameter.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the page of cases the given reporter has submitted. Used
    /// by <c>GET /v1/me/incidents</c>. The query is <c>AsNoTracking()</c>
    /// and eager-loads the 1:1 RMG context row (universal-factory data —
    /// null when no RMG context has been populated).
    /// </summary>
    /// <param name="filter">Caller-scoped filter set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paged result with summary projections.</returns>
    Task<PagedResult<CaseSummaryRow>> GetListByReporterIdAsync(
        ReporterIncidentListFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the page of cases currently routed to the caller's
    /// approval level — the Approver Review Queue
    /// (<c>GET /v1/approvers/me/queue</c>). The query is
    /// <c>AsNoTracking()</c> and eager-loads the 1:1 RMG context row.
    /// </summary>
    /// <param name="filter">Caller-scoped filter set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paged result with summary projections.</returns>
    Task<PagedResult<CaseSummaryRow>> GetReviewQueueAsync(
        ReviewQueueFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the page of cases where the calling user is the named
    /// owner of at least one CAPA — the Resolver Dashboard
    /// (<c>GET /v1/resolvers/me/incidents</c>). The query is
    /// <c>AsNoTracking()</c>.
    /// </summary>
    /// <remarks>
    /// The resolver-of-record signal lives in <c>corrective_action.assigned_owner_user_id</c>
    /// — the canonical "who owns the fix" pointer for the post-triage
    /// operational pipeline (§2.4). Cases without any CAPA are
    /// excluded — those belong on the Approver queue, not the
    /// Resolver queue.
    /// </remarks>
    /// <param name="filter">Caller-scoped filter set.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paged result with summary projections.</returns>
    Task<PagedResult<CaseSummaryRow>> GetAssignedListAsync(
        AssignedIncidentListFilter filter,
        CancellationToken cancellationToken = default);

    // ──────────────────────────────────────────────────────────────
    //  Monitoring read methods — Compliance Dashboard aggregations
    //  (Monitoring & Governance Spec §10.4). All three return
    //  AsNoTracking() projections scoped strictly by the caller's
    //  tenant; ordering is newest-first by the timestamp field that
    //  drove the rule fire.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the CAPAs currently overdue (rule E-9 — see §4.5 /
    /// §7.3) within the caller's tenant. A CAPA is overdue when its
    /// <c>capa_sla_due_at</c> is in the past AND its
    /// <see cref="CorrectiveAction.ActionStatus"/> is in an
    /// open state (not <c>Completed</c> / <c>Cancelled</c> /
    /// <c>Verified</c>). Used by widget #1 of the Compliance
    /// Dashboard.
    /// </summary>
    /// <param name="filter">Caller-scoped filter (tenant + pagination).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paged result with overdue CAPA summary rows.</returns>
    Task<PagedResult<OverdueCapaRow>> GetOverdueCapasAsync(
        MonitoringListFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the CAPAs marked Repeat-Failure (§2.3 GrillMe:
    /// "more than twice" auto-escalates via E-9 and flags the case
    /// as a Repeat-Failure CAPA). Detected by counting
    /// <see cref="ApprovalEvent"/> rows with
    /// <c>action = REJECT</c> / <c>REQUEST_CHANGES</c> at
    /// <see cref="ApprovalStage.CapaVerification"/> on the owning
    /// case and keeping the cases where the count is &gt; 2.
    /// Used by widget #2 of the Compliance Dashboard.
    /// </summary>
    /// <param name="filter">Caller-scoped filter (tenant + pagination).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paged result with repeat-failure CAPA summary rows.</returns>
    Task<PagedResult<RepeatFailureCapaRow>> GetRepeatFailureCapasAsync(
        MonitoringListFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the cases currently flagged with a Financial
    /// Escalation (rule E-8, §7.3). Detected by reading
    /// <see cref="EscalationEvent"/> rows with
    /// <c>rule_id = "E-8"</c>. Used by widget #3 of the Compliance
    /// Dashboard.
    /// </summary>
    /// <param name="filter">Caller-scoped filter (tenant + pagination).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Paged result with financial escalation summary rows.</returns>
    Task<PagedResult<FinancialEscalationRow>> GetFinancialEscalationsAsync(
        MonitoringListFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the row counts for the Compliance Dashboard widget
    /// blocks (overdue CAPA, repeat-failure CAPA, financial
    /// escalation). Single round-trip per Metric, scoped to the
    /// tenant.
    /// </summary>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Tuple of (overdueCapas, repeatFailureCapas, financialEscalations).</returns>
    Task<ComplianceDashboardCounts> GetComplianceCountsAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the most recent AI-output rows for a single case
    /// (Monitoring §9.8.4). Used by the
    /// <c>GET /v1/incidents/{id}/ai-summary</c> endpoint.
    /// </summary>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="incidentId">Case id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// Tuple of (latestAiOutput, latestAiFeedback), or a tuple whose
    /// fields are both <c>null</c> when the case has no AI outputs.
    /// Callers should treat <c>null</c> as
    /// <c>404 Not Found</c> at the API layer.
    /// </returns>
    Task<AiSummaryPair?> GetAiSummaryAsync(
        Guid tenantId,
        Guid incidentId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Aggregates the data the executive Overview dashboard needs in a
    /// single repository call (Monitoring &amp; Governance Spec §10.4 +
    /// Overview Dashboard §10.1): the eight KPI counts, the severity
    /// mix breakdown, the incidents-by-department counts, and the most
    /// recent N incidents — all tenant-scoped.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Purpose.</strong> Replaces what would otherwise be a fan
    /// of five independent repository calls (counts, three severity
    /// counts, a group-by department, and a recent-incidents page).
    /// Implementation may use a single SQL statement with multiple
    /// aggregations, or a small parallel fan-out — the contract only
    /// commits to the tenant-scoped, <c>AsNoTracking()</c> read path.
    /// </para>
    /// </remarks>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="recentLimit">
    /// Upper bound on the recent-incidents list (handler clamps to a
    /// sensible range).
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// <see cref="DashboardAnalyticsRow"/> projection with the counts,
    /// severity mix, per-department counts, and recent incidents.
    /// </returns>
    Task<DashboardAnalyticsRow> GetDashboardAnalyticsAsync(
        Guid tenantId,
        int recentLimit,
        CancellationToken cancellationToken = default);
}

// ──────────────────────────────────────────────────────────────────
//  Summary row projection — used by the dashboard list endpoints.
//  Minimal-field projection; omits the 1:1 children (RMG / business
//  impact) so the dashboards can page cheaply. RMG context is
//  populated inline (it's the most common dashboard read).
// ──────────────────────────────────────────────────────────────────

/// <summary>
/// Minimal read-side projection of a <see cref="Case"/> for the
/// dashboard list endpoints. Captures the lifecycle snapshot, SLA
/// clocks, the 1:1 RMG context summary, and the universal-factory
/// reporting governance fields — everything the three persona
/// dashboards need to render a list row without a follow-up detail
/// fetch.
/// </summary>
public sealed record CaseSummaryRow
{
    /// <summary>Surrogate primary key (UUID v4).</summary>
    public Guid Id { get; init; }

    /// <summary>Optimistic-concurrency token — surfaced as <c>version</c> on the wire.</summary>
    public long Version { get; init; }

    /// <summary>Current lifecycle state.</summary>
    public CaseState State { get; init; }

    /// <summary>Reporter-chosen category.</summary>
    public IncidentCategory Category { get; init; }

    /// <summary>Authoritative severity (post-triage).</summary>
    public Severity Severity { get; init; }

    /// <summary>Worker-facing headline.</summary>
    public string ShortDescription { get; init; } = string.Empty;

    /// <summary>Facility id.</summary>
    public Guid FacilityId { get; init; }

    /// <summary>Production department.</summary>
    public RmgDepartment Department { get; init; }

    /// <summary>Server-authoritative submit timestamp (UTC).</summary>
    public DateTime SubmittedAt { get; init; }

    /// <summary>Last state / activity change timestamp (UTC).</summary>
    public DateTime LastUpdatedAt { get; init; }

    /// <summary>Current routing approval level (null when not yet routed).</summary>
    public ApprovalLevel? RoutedToLevel { get; init; }

    /// <summary>Current routing approver role (null when not yet routed).</summary>
    public ApproverRole? RoutedToRole { get; init; }

    /// <summary>Approver who currently claims the case (null when unclaimed).</summary>
    public Guid? ClaimedBy { get; init; }

    /// <summary>Timestamp of the current claim (null when unclaimed).</summary>
    public DateTime? ClaimedAt { get; init; }

    /// <summary>SLA deadline for the Triage Clock.</summary>
    public DateTime? TriageSlaDueAt { get; init; }

    /// <summary>SLA deadline for the Assignment Clock.</summary>
    public DateTime? AssignmentSlaDueAt { get; init; }

    /// <summary>SLA deadline for the end-to-end Resolution Clock.</summary>
    public DateTime? ResolutionSlaDueAt { get; init; }

    /// <summary>Tenant (facility) partitioning key — for the wire.</summary>
    public Guid TenantId { get; init; }

    /// <summary>
    /// 1:1 RMG context summary (null when not yet populated — RMG is
    /// optional context, universal-factory posture).
    /// </summary>
    public RmgContextSummary? RmgContext { get; init; }
}

/// <summary>
/// Minimal projection of the 1:1 <c>rmg_context</c> row, surfaced in
/// the dashboard list rows so the client can render the buyer / style
/// pill without a follow-up detail fetch. Null on the parent DTO when
/// the case has not been triaged with an RMG context yet.
/// </summary>
public sealed record RmgContextSummary
{
    /// <summary>Buyer name.</summary>
    public string BuyerName { get; init; } = string.Empty;

    /// <summary>Style number.</summary>
    public string StyleNumber { get; init; } = string.Empty;

    /// <summary>Optional sub-category.</summary>
    public RmgSubCategory? SubCategory { get; init; }

    /// <summary>Optional department (may differ from the case-level <c>Department</c>).</summary>
    public RmgDepartment? Department { get; init; }
}

/// <summary>
/// Minimal CAPA row projection read by the
/// <see cref="Features.Resolutions.Commands.UpdateCapaStatus.UpdateCapaStatusCommandHandler"/>.
/// Implementation lives in the Infrastructure layer; the
/// Application-layer handler treats the projection as opaque beyond the
/// fields required by the §4.3 transition matrix.
/// </summary>
/// <remarks>
/// A dedicated <see cref="Domain.Entities.CorrectiveAction"/> aggregate
/// will replace this projection once the v1.2 migration lands; until
/// then, the Application layer depends only on the minimal field set
/// here to keep the contract-faithful handler compilable.
/// </remarks>
public sealed record CapaRow
{
    /// <summary>Surrogate primary key of the CAPA.</summary>
    public Guid Id { get; init; }

    /// <summary>Case id owning the CAPA.</summary>
    public Guid CaseId { get; init; }

    /// <summary>User id of the named CAPA owner.</summary>
    public Guid AssignedOwnerUserId { get; init; }

    /// <summary>Current CAPA action status.</summary>
    public CapaActionStatus ActionStatus { get; init; }

    /// <summary>Current completion percentage.</summary>
    public int CompletionPercentage { get; init; }

    /// <summary>CAPA SLA due timestamp (post-clamp to <c>min(dueDate, now + CAPA_SLA)</c>).</summary>
    public DateTime CapaSlaDueAt { get; init; }

    /// <summary>Optimistic-concurrency token on the CAPA row.</summary>
    public long Version { get; init; }
}

// ──────────────────────────────────────────────────────────────────
//  Monitoring read projections — Compliance Dashboard (§10.4) and
//  AI Summary (§9.8) return-shape POCOs. Colocated here so the
//  Application layer can compose DTOs without referencing any
//  Infrastructure type.
// ──────────────────────────────────────────────────────────────────

/// <summary>
/// Read-side filter for the Compliance Dashboard list endpoints
/// (<c>GET /v1/monitoring/compliance-dashboard</c> sub-queries).
/// Tenant-scoped; pagination enforced at the handler layer.
/// </summary>
public sealed record MonitoringListFilter
{
    /// <summary>Tenant (facility) partitioning key — from the JWT <c>tenant_id</c> claim.</summary>
    public Guid TenantId { get; init; }

    /// <summary>Pagination — 1-based page index.</summary>
    public int Page { get; init; } = 1;

    /// <summary>Pagination — items per page (handler clamps to the API contract ceiling).</summary>
    public int PageSize { get; init; } = 50;
}

/// <summary>
/// Single overdue-CAPA row for widget #1 of the Compliance Dashboard.
/// Captures the owning case's headline context, the CAPA's overdue
/// delta, and the named owner — the three pieces a Compliance Officer
/// needs to chase the breach without a follow-up detail fetch.
/// </summary>
public sealed record OverdueCapaRow
{
    /// <summary>CAPA surrogate primary key.</summary>
    public Guid CapaId { get; init; }

    /// <summary>Owning case id.</summary>
    public Guid CaseId { get; init; }

    /// <summary>Case worker-facing headline.</summary>
    public string CaseShortDescription { get; init; } = string.Empty;

    /// <summary>Authoritative case severity.</summary>
    public Severity CaseSeverity { get; init; }

    /// <summary>Current lifecycle state of the case.</summary>
    public CaseState CaseState { get; init; }

    /// <summary>CAPA action title.</summary>
    public string CapaActionTitle { get; init; } = string.Empty;

    /// <summary>CAPA priority band.</summary>
    public CapaPriority CapaPriority { get; init; }

    /// <summary>Current CAPA action status (always an open-state value when overdue).</summary>
    public CapaActionStatus ActionStatus { get; init; }

    /// <summary>CAPA owner user id.</summary>
    public Guid AssignedOwnerUserId { get; init; }

    /// <summary>Denormalized owner display name.</summary>
    public string AssignedOwnerDisplayName { get; init; } = string.Empty;

    /// <summary>CAPA SLA due timestamp — drives the overdue detection.</summary>
    public DateTime CapaSlaDueAt { get; init; }

    /// <summary>Server-side breach age in hours (positive = overdue, computed at read time).</summary>
    public double OverdueHours { get; init; }

    /// <summary>Tenant (facility) partitioning key.</summary>
    public Guid TenantId { get; init; }
}

/// <summary>
/// Single repeat-failure CAPA row for widget #2 of the Compliance
/// Dashboard. Captures the case headline plus the rejection count at
/// <see cref="ApprovalStage.CapaVerification"/> — the threshold
/// signal that flagged the case as a Repeat-Failure CAPA.
/// </summary>
public sealed record RepeatFailureCapaRow
{
    /// <summary>Owning case id.</summary>
    public Guid CaseId { get; init; }

    /// <summary>Case worker-facing headline.</summary>
    public string CaseShortDescription { get; init; } = string.Empty;

    /// <summary>Authoritative case severity.</summary>
    public Severity CaseSeverity { get; init; }

    /// <summary>Current lifecycle state of the case.</summary>
    public CaseState CaseState { get; init; }

    /// <summary>Most recent CAPA surrogate primary key on the case (if any).</summary>
    public Guid? LatestCapaId { get; init; }

    /// <summary>Most recent CAPA title (if any).</summary>
    public string? LatestCapaActionTitle { get; init; }

    /// <summary>Count of REJECT / REQUEST_CHANGES approval events at <see cref="ApprovalStage.CapaVerification"/>.</summary>
    public int RejectionCount { get; init; }

    /// <summary>Timestamp of the most recent verification-stage rejection.</summary>
    public DateTime? LastRejectionAt { get; init; }

    /// <summary>Tenant (facility) partitioning key.</summary>
    public Guid TenantId { get; init; }
}

/// <summary>
/// Single financial-escalation row for widget #3 of the Compliance
/// Dashboard. Detected by reading
/// <see cref="EscalationEvent"/> rows with <c>rule_id = "E-8"</c>
/// (Monitoring §7.3).
/// </summary>
public sealed record FinancialEscalationRow
{
    /// <summary>Owning case id.</summary>
    public Guid CaseId { get; init; }

    /// <summary>Case worker-facing headline.</summary>
    public string CaseShortDescription { get; init; } = string.Empty;

    /// <summary>Authoritative case severity.</summary>
    public Severity CaseSeverity { get; init; }

    /// <summary>Current lifecycle state of the case.</summary>
    public CaseState CaseState { get; init; }

    /// <summary>Most recent financial-escalation <see cref="EscalationEvent"/> id.</summary>
    public Guid EscalationEventId { get; init; }

    /// <summary>Server-side timestamp at which rule E-8 fired.</summary>
    public DateTime FiredAt { get; init; }

    /// <summary>Estimated loss in USD at the moment of fire (from <c>business_impact.estimated_loss_usd</c>).</summary>
    public decimal? EstimatedLossUsd { get; init; }

    /// <summary>User ids that received the alert.</summary>
    public IReadOnlyList<Guid> NotifiedUserIds { get; init; } = Array.Empty<Guid>();

    /// <summary>Tenant (facility) partitioning key.</summary>
    public Guid TenantId { get; init; }
}

/// <summary>
/// Tuple of total row counts for the Compliance Dashboard widget
/// blocks. Single round-trip per metric, scoped to the tenant.
/// </summary>
public sealed record ComplianceDashboardCounts
{
    /// <summary>Count of CAPAs currently past <c>capa_sla_due_at</c> with an open status.</summary>
    public int OverdueCapaCount { get; init; }

    /// <summary>Count of cases flagged as Repeat-Failure CAPA (rejection-loop threshold breached).</summary>
    public int RepeatFailureCapaCount { get; init; }

    /// <summary>Count of cases currently flagged with a Financial Escalation (rule E-8).</summary>
    public int FinancialEscalationCount { get; init; }

    /// <summary>Tenant (facility) partitioning key — for the wire.</summary>
    public Guid TenantId { get; init; }

    /// <summary>Server-side timestamp the snapshot was assembled (UTC).</summary>
    public DateTime SnapshotAt { get; init; }
}

/// <summary>
/// Pair of (latestAiOutput, latestAiFeedback) rows for the
/// <c>GET /v1/incidents/{id}/ai-summary</c> endpoint. Both fields
/// may be <c>null</c> when no AI outputs / feedback exist on the
/// case yet (the spec §9.8 onboarding phase).
/// </summary>
/// <remarks>
/// The Application layer treats this projection as opaque — the
/// shape is dictated by the AI Output Governance widget (§9.8.4).
/// Today neither row set has a DB mapping; the projection exists so
/// the Application handler + DTO can be exercised end-to-end through
/// Swagger without a missing-claim 500. A future migration adds the
/// <c>ai_output</c> / <c>ai_feedback</c> tables and the repository
/// method swaps to a real LINQ query.
/// </remarks>
public sealed record AiSummaryPair
{
    /// <summary>Latest AI output row, or <c>null</c> when the case has none.</summary>
    public AiOutputRow? LatestAiOutput { get; init; }

    /// <summary>Latest AI feedback row attached to the latest AI output, or <c>null</c>.</summary>
    public AiFeedbackRow? LatestAiFeedback { get; init; }

    /// <summary>Tenant (facility) partitioning key.</summary>
    public Guid TenantId { get; init; }
}

/// <summary>
/// Minimal AI-output row projection surfaced on the
/// <c>ai-summary</c> endpoint. Captures the prompt, the model
/// response, the governance version, and the producer timestamp.
/// </summary>
public sealed record AiOutputRow
{
    /// <summary>Surrogate primary key of the AI output row.</summary>
    public Guid Id { get; init; }

    /// <summary>Owning case id.</summary>
    public Guid CaseId { get; init; }

    /// <summary>Name of the AI capability (e.g. <c>"INCIDENT_TRIAGE_SUMMARY"</c>).</summary>
    public string CapabilityName { get; init; } = string.Empty;

    /// <summary>Prompt rendered for this AI call (truncated server-side to the contract max).</summary>
    public string PromptText { get; init; } = string.Empty;

    /// <summary>Raw model response (verbatim).</summary>
    public string ResponseText { get; init; } = string.Empty;

    /// <summary>Confidence band returned by the model (e.g. <c>"HIGH"</c>, <c>"MEDIUM"</c>, <c>"LOW"</c>).</summary>
    public string? ConfidenceLevel { get; init; }

    /// <summary>Governance schema version that produced this output.</summary>
    public int GovernanceSchemaVersion { get; init; }

    /// <summary>Server-side production timestamp (UTC).</summary>
    public DateTime GeneratedAt { get; init; }
}

/// <summary>
/// Minimal AI-feedback row projection — the user's accept / reject
/// decision on the AI output. Surfaced alongside the AI output on
/// the <c>ai-summary</c> endpoint so reviewers can see whether the
/// AI summary was trusted.
/// </summary>
public sealed record AiFeedbackRow
{
    /// <summary>Surrogate primary key of the AI feedback row.</summary>
    public Guid Id { get; init; }

    /// <summary>FK to the AI output row being rated.</summary>
    public Guid AiOutputId { get; init; }

    /// <summary>FK to the user that submitted the feedback.</summary>
    public Guid ReviewerUserId { get; init; }

    /// <summary>Acceptance decision — true = accepted, false = rejected.</summary>
    public bool Accepted { get; init; }

    /// <summary>Optional reviewer rationale (free text, max 1,000 chars).</summary>
    public string? Rationale { get; init; }

    /// <summary>Server-side feedback timestamp (UTC).</summary>
    public DateTime SubmittedAt { get; init; }
}

// ──────────────────────────────────────────────────────────────────
//  Dashboard analytics projection — powers the executive Overview
//  dashboard (Monitoring & Governance Spec §10.1 / §10.4). A single
//  repository call returns the eight KPI counts, severity mix,
//  per-department counts, and the recent-incidents list — all
//  tenant-scoped.
// ──────────────────────────────────────────────────────────────────

/// <summary>
/// Single-row aggregation produced by
/// <see cref="ICaseRepository.GetDashboardAnalyticsAsync"/>.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Open vs InProgress.</strong> <see cref="OpenIncidents"/>
/// aggregates the pre-work states (Submitted + Triaged), while
/// <see cref="InProgressIncidents"/> captures the active-work states
/// (Assigned through Verification). The split keeps the executive
/// dashboard readable without burying the open queue under in-flight
/// counts.
/// </para>
/// <para>
/// <strong>Critical.</strong> The wire severity enum is
/// <c>LOW/MEDIUM/HIGH</c>; the dashboard's "Critical" tile collapses
/// <c>HIGH</c> into the critical band so it maps 1:1 to operational
/// urgency. <see cref="SeverityHighCount"/> is the source-of-truth for
/// that tile.
/// </para>
/// </remarks>
public sealed record DashboardAnalyticsRow
{
    /// <summary>All cases in the tenant (any lifecycle state).</summary>
    public int TotalIncidents { get; init; }

    /// <summary>Cases in the pre-work queue (Submitted + Triaged).</summary>
    public int OpenIncidents { get; init; }

    /// <summary>Cases currently being worked (Assigned through Verification).</summary>
    public int InProgressIncidents { get; init; }

    /// <summary>Cases at severity LOW.</summary>
    public int SeverityLowCount { get; init; }

    /// <summary>Cases at severity MEDIUM.</summary>
    public int SeverityMediumCount { get; init; }

    /// <summary>Cases at severity HIGH (UI "critical").</summary>
    public int SeverityHighCount { get; init; }

    /// <summary>Cases submitted today (UTC calendar day).</summary>
    public int IncidentsToday { get; init; }

    /// <summary>Per-department counts — one row per department that has any cases.</summary>
    public IReadOnlyList<DashboardDepartmentCountRow> DepartmentCounts { get; init; }
        = Array.Empty<DashboardDepartmentCountRow>();

    /// <summary>Most recent incidents (newest first).</summary>
    public IReadOnlyList<DashboardRecentIncidentRow> RecentIncidents { get; init; }
        = Array.Empty<DashboardRecentIncidentRow>();

    /// <summary>
    /// Per-month incident counts for the last 6 calendar months
    /// (current month and 5 prior). Padded with zeros for months with
    /// no submissions so the chart always renders six points; the
    /// order is oldest-first (left) → newest (right) so the X axis
    /// matches the rest of the dashboard's "time flows left-to-right"
    /// convention.
    /// </summary>
    public IReadOnlyList<DashboardIncidentTrendPoint> IncidentTrend { get; init; }
        = Array.Empty<DashboardIncidentTrendPoint>();

    /// <summary>Tenant (facility) partitioning key.</summary>
    public Guid TenantId { get; init; }

    /// <summary>Server-side timestamp the snapshot was assembled (UTC).</summary>
    public DateTime SnapshotAt { get; init; }
}

/// <summary>
/// Single month-bucket on the Incident Trend chart. Carries the
/// three-letter month label the widget displays on the X axis and
/// the case count for that month. Always emitted by the repository
/// — empty months are explicitly <c>Count = 0</c> so the React SVG
/// renders a flat line at zero instead of crashing on missing
/// datapoints.
/// </summary>
public sealed record DashboardIncidentTrendPoint
{
    /// <summary>
    /// Month label — three-letter abbreviation ("Jan", "Feb" …) so
    /// the React widget can render X-axis ticks without a
    /// per-tenant dictionary.
    /// </summary>
    public string Month { get; init; } = string.Empty;

    /// <summary>
    /// Case count submitted in this calendar month, scoped to the
    /// calling tenant. Padded with 0 when no cases exist so the
    /// downstream chart receives exactly 6 points per request.
    /// </summary>
    public int Count { get; init; }

    /// <summary>
    /// First day of the month (UTC, midnight). Lets the React chart
    /// keep its labels in sync with the date if the tenant's locale
    /// differs from the server's.
    /// </summary>
    public DateTime MonthStartUtc { get; init; }
}

/// <summary>
/// One row in the per-department aggregation surfaced by the
/// Overview dashboard's "Incidents by Department" bar chart.
/// </summary>
public sealed record DashboardDepartmentCountRow
{
    /// <summary>Department enum value.</summary>
    public RmgDepartment Department { get; init; }

    /// <summary>Total case count at this department.</summary>
    public int Count { get; init; }
}

/// <summary>
/// Minimal projection for the Overview dashboard's "Recent Incidents"
/// list. Captures the lifecycle snapshot the list row needs without
/// forcing a follow-up detail fetch.
/// </summary>
public sealed record DashboardRecentIncidentRow
{
    /// <summary>Surrogate primary key of the case.</summary>
    public Guid Id { get; init; }

    /// <summary>Worker-facing headline.</summary>
    public string ShortDescription { get; init; } = string.Empty;

    /// <summary>Current lifecycle state.</summary>
    public CaseState State { get; init; }

    /// <summary>Authoritative severity (post-triage).</summary>
    public Severity Severity { get; init; }

    /// <summary>Production department.</summary>
    public RmgDepartment Department { get; init; }

    /// <summary>Server-authoritative submit timestamp (UTC).</summary>
    public DateTime SubmittedAt { get; init; }
}