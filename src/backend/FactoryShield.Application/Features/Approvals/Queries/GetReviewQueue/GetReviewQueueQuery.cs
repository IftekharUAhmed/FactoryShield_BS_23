using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using MediatR;

namespace FactoryShield.Application.Features.Approvals.Queries.GetReviewQueue;

/// <summary>
/// Read-side query that returns the page of cases currently routed
/// to the caller's approval level — the Approver Review Queue
/// (<c>GET /v1/approvers/me/queue</c>).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Why the approval level is on the query.</strong> The
/// queue is strictly scoped to the caller's <c>approval_level</c>
/// claim — the JWT-derived value is the hard gate that prevents an
/// L1 caller from seeing L2-routed work. The handler forwards it
/// into the repository filter unchanged; a query-parameter override
/// is explicitly NOT supported.
/// </para>
/// <para>
/// <strong>Default state filter.</strong> Per
/// <c>api-contracts-incident.md §4.5</c>, the default queue is
/// <c>SUBMITTED, TRIAGED</c>. The handler applies this default when
/// the caller does not supply a state filter; an explicit
/// <see cref="States"/> value overrides the default.
/// </para>
/// <para>
/// <strong>Sort.</strong> Default is <c>SlaDueAtAsc</c> (earliest SLA
/// due first) per §4.5. Severity-desc and age-desc are available
/// via <see cref="Sort"/>.
/// </para>
/// </remarks>
public sealed record GetReviewQueueQuery(
    Guid TenantId,
    Domain.Enums.ApprovalLevel RoutedToLevel,
    IReadOnlyList<Domain.Enums.CaseState>? States,
    IReadOnlyList<Domain.Enums.Severity>? Severities,
    ReviewQueueSort Sort,
    int Page,
    int PageSize) : IRequest<ReviewQueueDto>;
