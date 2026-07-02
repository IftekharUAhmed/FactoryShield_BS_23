using FactoryShield.Domain.Enums;

namespace FactoryShield.Application.Features.Resolutions.Queries.GetAssignedIncidents;

/// <summary>
/// Paged response body for the Resolver Dashboard
/// (<c>GET /v1/resolvers/me/incidents</c>). Mirrors the canonical
/// envelope shape used by the other dashboard list endpoints.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Wire shape.</strong> The <c>items</c> array carries one
/// <see cref="AssignedIncidentItemDto"/> per case where the calling
/// Resolver is the named owner of at least one CAPA. Cases without
/// any CAPA (e.g., still in <c>TRIAGED</c>) are excluded — they
/// belong on the Approver queue, not the Resolver queue.
/// </para>
/// <para>
/// <strong>Universal-factory posture.</strong> The 1:1 RMG context
/// is optional context only — the endpoint never requires RMG
/// context to be populated in order to return a result.
/// </para>
/// </remarks>
public sealed record AssignedIncidentsDto(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<AssignedIncidentItemDto> Items);

/// <summary>
/// Single list-row projection for the Resolver Dashboard. Carries the
/// lifecycle snapshot, SLA clocks, claim state, routing target, and
/// the optional 1:1 RMG context summary.
/// </summary>
public sealed record AssignedIncidentItemDto(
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
/// the dashboard list rows. Null on the parent DTO when the case has
/// not been triaged with an RMG context yet — universal-factory
/// posture (RMG is optional context only).
/// </summary>
public sealed record RmgContextSummaryDto(
    string BuyerName,
    string StyleNumber,
    RmgSubCategory? SubCategory,
    RmgDepartment? Department);
