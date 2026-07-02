using FactoryShield.Domain.Enums;

namespace FactoryShield.Application.Features.Incidents.Queries.GetReporterIncidents;

/// <summary>
/// Paged response body for the Reporter Dashboard
/// (<c>GET /v1/me/incidents</c>). Mirrors the canonical envelope
/// shape used by the other dashboard list endpoints (page, pageSize,
/// totalCount, items[]).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Wire shape.</strong> The <c>items</c> array carries one
/// <see cref="ReporterIncidentItemDto"/> per submitted case the
/// reporter is permitted to see (caller-scoped, so this is exactly
/// the set the caller submitted, modulo any delete / hard-archive
/// rules deferred to a later phase).
/// </para>
/// <para>
/// <para>
/// <strong>Universal-factory posture.</strong> The 1:1 RMG context
/// is optional — when the reporter's submission did not include a
/// buyer / style pair (universal-factory) the field is
/// <c>null</c>. RMG is NEVER required for this query to function.
/// </para>
/// </remarks>
public sealed record ReporterIncidentsDto(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<ReporterIncidentItemDto> Items);

/// <summary>
/// Single list-row projection for the Reporter Dashboard. Captures
/// the lifecycle snapshot, SLA clocks, and the 1:1 RMG context
/// summary — everything the Reporter dashboard needs to render a
/// list row without a follow-up detail fetch.
/// </summary>
public sealed record ReporterIncidentItemDto(
    Guid Id,
    long Version,
    CaseState State,
    IncidentCategory Category,
    Severity Severity,
    string ShortDescription,
    Guid FacilityId,
    RmgDepartment Department,
    DateTime SubmittedAt,
    DateTime LastUpdatedAt,
    ApprovalLevel? RoutedToLevel,
    ApproverRole? RoutedToRole,
    Guid? ClaimedBy,
    DateTime? ClaimedAt,
    DateTime? TriageSlaDueAt,
    DateTime? AssignmentSlaDueAt,
    DateTime? ResolutionSlaDueAt,
    Guid TenantId,
    RmgContextSummaryDto? RmgContext);

/// <summary>
/// Minimal projection of the 1:1 <c>rmg_context</c> row, surfaced in
/// the dashboard list rows so the client can render the buyer /
/// style pill without a follow-up detail fetch. Null on the parent
/// DTO when the case has not been triaged with an RMG context yet —
/// universal-factory posture (RMG is optional context only).
/// </summary>
public sealed record RmgContextSummaryDto(
    string BuyerName,
    string StyleNumber,
    RmgSubCategory? SubCategory,
    RmgDepartment? Department);
