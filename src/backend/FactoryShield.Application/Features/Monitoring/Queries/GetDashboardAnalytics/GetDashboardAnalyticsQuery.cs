using MediatR;

namespace FactoryShield.Application.Features.Monitoring.Queries.GetDashboardAnalytics;

/// <summary>
/// Read-side query that powers the executive Overview dashboard
/// (<c>GET /v1/monitoring/dashboard-analytics</c>).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Single-tenant scoping.</strong> The
/// <see cref="TenantId"/> field is stamped from the JWT
/// <c>tenant_id</c> claim at the controller layer; the handler does
/// not accept a query-parameter override.
/// </para>
/// <para>
/// <strong>Recent-incidents cap.</strong> <see cref="RecentLimit"/>
/// is the upper bound on the recent-incidents list (default 5);
/// the handler clamps the value to a sensible range so a malicious
/// caller cannot request an unbounded result set.
/// </para>
/// </remarks>
public sealed record GetDashboardAnalyticsQuery(
    Guid TenantId,
    int RecentLimit = 5) : IRequest<DashboardAnalyticsDto>;