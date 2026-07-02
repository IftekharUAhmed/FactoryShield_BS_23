using FactoryShield.Domain.Enums;

namespace FactoryShield.Application.Features.Approvals.Queries.GetReviewQueue;

/// <summary>
/// Paged response body for the Approver Review Queue
/// (<c>GET /v1/approvers/me/queue</c>). Mirrors the canonical
/// envelope shape used by the other dashboard list endpoints.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Wire shape.</strong> The <c>items</c> array carries one
/// <see cref="ReviewQueueItemDto"/> per case currently routed to
/// the caller's approval level. RMG context is optional
/// (universal-factory posture).
/// </para>
/// </remarks>
public sealed record ReviewQueueDto(
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<ReviewQueueItemDto> Items);

/// <summary>
/// Single list-row projection for the Approver Review Queue. Carries
/// the lifecycle snapshot, SLA clocks, claim state, routing target,
/// and the optional 1:1 RMG context summary.
/// </summary>
public sealed record ReviewQueueItemDto(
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
    ApprovalLevel RoutedToLevel,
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
