using FactoryShield.Domain.Enums;

namespace FactoryShield.Application.Features.Monitoring.Queries.GetComplianceDashboard;

/// <summary>
/// Compliance Dashboard response body
/// (<c>GET /v1/monitoring/compliance-dashboard</c>).
/// Mirrors the §10.4 widget layout: top-level counts plus three
/// paged widget blocks.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Widget blocks.</strong> The <see cref="OverdueCapas"/> /
/// <see cref="RepeatFailureCapas"/> / <see cref="FinancialEscalations"/>
/// arrays are paged projections — each carries its own
/// <c>page</c> / <c>pageSize</c> / <c>totalCount</c> envelope so
/// the Compliance Officer can paginate per widget without losing
/// the dashboard-level snapshot.
/// </para>
/// </remarks>
public sealed record ComplianceDashboardDto(
    ComplianceDashboardCountsDto Counts,
    PagedWidget<OverdueCapaItemDto> OverdueCapas,
    PagedWidget<RepeatFailureCapaItemDto> RepeatFailureCapas,
    PagedWidget<FinancialEscalationItemDto> FinancialEscalations);

/// <summary>
/// Top-of-page count band (the three totals at the head of the
/// Compliance Dashboard).
/// </summary>
public sealed record ComplianceDashboardCountsDto(
    int OverdueCapaCount,
    int RepeatFailureCapaCount,
    int FinancialEscalationCount,
    Guid TenantId,
    DateTime SnapshotAt);

/// <summary>
/// Paged-envelope used for each widget block.
/// </summary>
/// <typeparam name="T">Widget item projection type.</typeparam>
public sealed record PagedWidget<T>(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<T> Items);

/// <summary>
/// Single overdue-CAPA widget row (Compliance Dashboard widget #1).
/// Captures the CAPA context the Compliance Officer needs to chase
/// the breach without a follow-up detail fetch.
/// </summary>
public sealed record OverdueCapaItemDto(
    Guid CapaId,
    Guid CaseId,
    string CaseShortDescription,
    Severity CaseSeverity,
    CaseState CaseState,
    string CapaActionTitle,
    CapaPriority CapaPriority,
    CapaActionStatus ActionStatus,
    Guid AssignedOwnerUserId,
    string AssignedOwnerDisplayName,
    DateTime CapaSlaDueAt,
    double OverdueHours,
    Guid TenantId);

/// <summary>
/// Single repeat-failure CAPA widget row (Compliance Dashboard
/// widget #2). Surfaces the rejection count and most recent
/// verification-stage rejection timestamp so the Compliance Officer
/// can audit the loop.
/// </summary>
public sealed record RepeatFailureCapaItemDto(
    Guid CaseId,
    string CaseShortDescription,
    Severity CaseSeverity,
    CaseState CaseState,
    Guid? LatestCapaId,
    string? LatestCapaActionTitle,
    int RejectionCount,
    DateTime? LastRejectionAt,
    Guid TenantId);

/// <summary>
/// Single financial-escalation widget row (Compliance Dashboard
/// widget #3). Detected by <see cref="ApprovalStage"/> = E-8 firings
/// on the owning case.
/// </summary>
public sealed record FinancialEscalationItemDto(
    Guid CaseId,
    string CaseShortDescription,
    Severity CaseSeverity,
    CaseState CaseState,
    Guid EscalationEventId,
    DateTime FiredAt,
    decimal? EstimatedLossUsd,
    IReadOnlyList<Guid> NotifiedUserIds,
    Guid TenantId);