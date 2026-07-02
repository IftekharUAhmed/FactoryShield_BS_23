using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using MediatR;

namespace FactoryShield.Application.Features.Monitoring.Queries.GetComplianceDashboard;

/// <summary>
/// Read-side query that returns the Compliance Dashboard
/// (<c>GET /v1/monitoring/compliance-dashboard</c>) aggregation:
/// total counts plus the first page of each widget block
/// (Overdue CAPAs, Repeat-Failure CAPAs, Financial Escalations).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Single-tenant scoping (§10.4).</strong> The
/// <see cref="TenantId"/> field is stamped from the JWT
/// <c>tenant_id</c> claim at the controller layer; the handler does
/// not accept a query-parameter override.
/// </para>
/// <para>
/// <strong>Page clamp.</strong> Each widget block is paged via the
/// <see cref="Page"/> / <see cref="PageSize"/> fields; the handler
/// clamps <c>pageSize</c> to the API contract ceiling of 200 before
/// delegating.
/// </para>
/// </remarks>
public sealed record GetComplianceDashboardQuery(
    Guid TenantId,
    int Page,
    int PageSize) : IRequest<ComplianceDashboardDto>;