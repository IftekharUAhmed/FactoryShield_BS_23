using System.Net.Mime;
using FactoryShield.Api.Filters;
using FactoryShield.Application.Features.Monitoring.Queries.GetComplianceDashboard;
using FactoryShield.Application.Features.Monitoring.Queries.GetDashboardAnalytics;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FactoryShield.Api.Controllers;

/// <summary>
/// REST endpoints for the Compliance Officer / Monitoring persona.
/// Maps directly to the routes in
/// <c>api-contracts-monitoring.md</c> §4 and
/// Monitoring &amp; Governance Spec §10.4 (Compliance Dashboard).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Thin-controller rule.</strong> This class is intentionally
/// a transport adapter only. It:
/// </para>
/// <list type="bullet">
///   <item>Reads HTTP-level inputs (path, query, headers, body).</item>
///   <item>Builds the corresponding CQRS query.</item>
///   <item>Dispatches the query via <see cref="ISender"/> (MediatR).</item>
///   <item>Translates the query result into an HTTP response.</item>
/// </list>
/// <para>
/// No business logic — no widget aggregation, no SLA computation, no
/// rule-fire evaluation. All of that lives in the Application layer's
/// query handlers against <see cref="FactoryShield.Application.Common.Abstractions.Persistence.Repositories.ICaseRepository"/>.
/// </para>
/// <para>
/// <strong>Authorisation.</strong> Each endpoint declares the
/// <see cref="AuthorizeAttribute"/> with the role(s) permitted to invoke
/// it per the spec (§10.4 — Compliance Officer / Plant Manager). The
/// caller identity (tenant id) is stamped from the JWT <c>tenant_id</c>
/// claim; the handler does not accept a query-parameter override.
/// </para>
/// </remarks>
[ApiController]
[Route("v1/monitoring")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class MonitoringController : ControllerBase
{
    private readonly ISender _mediator;

    /// <summary>
    /// Creates a new instance of <see cref="MonitoringController"/>.
    /// </summary>
    /// <param name="mediator">
    /// MediatR sender used to dispatch queries. The controller depends
    /// on the narrow <see cref="ISender"/> interface so it can be
    /// mocked in integration tests without spinning up the full
    /// MediatR pipeline.
    /// </param>
    public MonitoringController(ISender mediator)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    // ──────────────────────────────────────────────────────────────
    //  GET /v1/monitoring/compliance-dashboard
    //  Monitoring & Governance Spec §10.4
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Fetch the Compliance Dashboard snapshot for the caller's
    /// tenant.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>GET /v1/monitoring/compliance-dashboard</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role
    /// <c>COMPLIANCE_OFFICER</c> or <c>PLANT_MANAGER</c> per the §10.4
    /// dashboard ownership. Higher roles inherit COMPLIANCE_OFFICER's
    /// permissions per the role hierarchy.
    /// </para>
    /// <para>
    /// <strong>Response shape:</strong> a
    /// <see cref="ComplianceDashboardDto"/> containing the three
    /// top-level counts (overdue CAPAs, repeat-failure CAPAs,
    /// financial escalations) plus a paged projection of each
    /// widget's first page. Each widget is paged independently via
    /// <c>page</c> / <c>pageSize</c>; the
    /// <see cref="ComplianceDashboardCountsDto.SnapshotAt"/> field
    /// is the server-side timestamp the snapshot was assembled
    /// (single round-trip, parallel fan-out).
    /// </para>
    /// <para>
    /// <strong>Query parameters:</strong>
    /// <list type="bullet">
    ///   <item><c>page</c> — 1-based page index. Defaults to 1.</item>
    ///   <item><c>pageSize</c> — items per page per widget. Defaults
    ///         to 50; clamped to the API contract ceiling of 200 by
    ///         the handler.</item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <param name="tenantId">
    /// Tenant (facility) partitioning key from the JWT
    /// <c>tenant_id</c> claim. Server-injected; the dashboard cannot
    /// be re-targeted at another tenant.
    /// </param>
    /// <param name="page">1-based page index. Defaults to 1.</param>
    /// <param name="pageSize">
    /// Items per page per widget. Defaults to 50; clamped to 200.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Dashboard snapshot returned.</response>
    /// <response code="401">Missing or expired JWT.</response>
    /// <response code="403">Caller lacks COMPLIANCE_OFFICER role.</response>
    [HttpGet("compliance-dashboard")]
    [Authorize(Roles = "COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(ComplianceDashboardDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetComplianceDashboard(
        [FromClaim("tenant_id")] Guid? tenantId,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "pageSize")] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var dto = await _mediator
            .Send(
                new GetComplianceDashboardQuery(
                    TenantId: tenantId ?? Guid.Empty,
                    Page: page,
                    PageSize: pageSize),
                cancellationToken)
            .ConfigureAwait(false);

        return Ok(dto);
    }

    // ──────────────────────────────────────────────────────────────
    //  GET /v1/monitoring/dashboard-analytics
    //  Executive Overview dashboard (Monitoring & Governance §10.1)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Fetch the aggregated Overview-dashboard snapshot for the
    /// caller's tenant. Powers the executive landing page's KPI
    /// tiles, severity mix donut, incidents-by-department chart,
    /// and recent-incidents list.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>GET /v1/monitoring/dashboard-analytics</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT (any authenticated role).
    /// The tenant id is stamped from the JWT <c>tenant_id</c> claim;
    /// the handler does not accept a query-parameter override.
    /// </para>
    /// <para>
    /// <strong>Response shape:</strong> a <see cref="DashboardAnalyticsDto"/>
    /// with the eight KPI counts (TotalIncidents, OpenIncidents,
    /// InProgress, CriticalIncidents, IncidentsToday), the severity
    /// mix percentages, the per-department counts, and the most
    /// recent N incidents.
    /// </para>
    /// <para>
    /// <strong>Query parameters:</strong>
    /// <list type="bullet">
    ///   <item><c>recentLimit</c> — upper bound on the recent-incidents
    ///         list. Defaults to 5; clamped to 50 by the handler.</item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <param name="tenantId">
    /// Tenant (facility) partitioning key from the JWT
    /// <c>tenant_id</c> claim. Server-injected.
    /// </param>
    /// <param name="recentLimit">
    /// Maximum number of recent incidents to include in the response.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Analytics snapshot returned.</response>
    /// <response code="401">Missing or expired JWT.</response>
    [HttpGet("dashboard-analytics")]
    [Authorize]
    [ProducesResponseType(typeof(DashboardAnalyticsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetDashboardAnalytics(
        [FromClaim("tenant_id")] Guid? tenantId,
        [FromQuery(Name = "recentLimit")] int recentLimit = 5,
        CancellationToken cancellationToken = default)
    {
        var dto = await _mediator
            .Send(
                new GetDashboardAnalyticsQuery(
                    TenantId: tenantId ?? Guid.Empty,
                    RecentLimit: recentLimit),
                cancellationToken)
            .ConfigureAwait(false);

        return Ok(dto);
    }
}