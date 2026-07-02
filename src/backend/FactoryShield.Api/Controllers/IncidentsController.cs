using System.Net.Mime;
using FactoryShield.Api.Filters;
using FactoryShield.Application.Features.Ai.Queries.GetAiSummary;
using FactoryShield.Application.Features.Incidents.Commands.CreateIncident;
using FactoryShield.Application.Features.Incidents.Commands.TriageIncident;
using FactoryShield.Application.Features.Incidents.Queries.GetIncidentById;
using FactoryShield.Application.Features.Incidents.Queries.GetReporterIncidents;
using FactoryShield.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FactoryShield.Api.Controllers;

/// <summary>
/// REST endpoints for the Reporter and Supervisor personas around incident
/// creation and initial triage. Maps directly to the routes in
/// api-contracts-incident.md §4.2 and §5.1.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Thin-controller rule.</strong> This class is intentionally a
/// transport adapter only. It:
/// </para>
/// <list type="bullet">
///   <item>Reads HTTP-level inputs (path, query, headers, body).</item>
///   <item>Builds the corresponding CQRS command.</item>
///   <item>Dispatches the command via <see cref="ISender"/> (MediatR).</item>
///   <item>Translates the command result into an HTTP response.</item>
/// </list>
/// <para>
/// No business logic — no state-machine transitions, no SLA computation,
/// no audit-event emission, no permission policy decisions. All of that
/// lives in the Application layer's command handlers.
/// </para>
/// <para>
/// <strong>Authorisation.</strong> Each endpoint declares the
/// <see cref="AuthorizeAttribute"/> with the role(s) permitted to invoke it
/// per the spec. Anonymous reporter paths (Guest / QR-Anonymous) bypass the
/// JWT requirement via the dedicated <c>X-Guest-Session-Id</c> /
/// <c>X-Qr-Code-Id</c> authentication handlers configured in
/// <c>Program.cs</c>.
/// </para>
/// </remarks>
[ApiController]
[Route("v1/incidents")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class IncidentsController : ControllerBase
{
    private readonly ISender _mediator;

    /// <summary>
    /// Creates a new instance of <see cref="IncidentsController"/>.
    /// </summary>
    /// <param name="mediator">
    /// MediatR sender used to dispatch commands. The controller depends on
    /// the narrow <see cref="ISender"/> interface so it can be mocked in
    /// integration tests without spinning up the full MediatR pipeline.
    /// </param>
    public IncidentsController(ISender mediator)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    // ──────────────────────────────────────────────────────────────
    //  POST /v1/incidents — Reporter submits a new incident
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Submit a new incident (Reporter → Server).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>POST /v1/incidents</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT (Reporter / Supervisor / EHS), or
    /// <c>X-Guest-Session-Id</c> for Guest mode, or <c>X-Qr-Code-Id</c> for
    /// QR-Anonymous. The route does not require a role claim — any
    /// authenticated caller qualifies — but a future policy may restrict the
    /// permitted <c>reportingMode</c> per role (Epic 1 US-5).
    /// </para>
    /// <para>
    /// <strong>Idempotency-Key:</strong> required header; prevents
    /// double-submit (api-contracts §1.5).
    /// </para>
    /// <para>
    /// Returns <c>201 Created</c> on success with the new incident's id and
    /// the upload URLs for any inline attachments (§4.2.3).
    /// </para>
    /// </remarks>
    /// <param name="command">
    /// The reporter-submitted incident payload. Server-injected fields
    /// (reporter id, tenant id, idempotency key) are populated by an MVC
    /// model binder or by the action filter in <c>Program.cs</c>; the
    /// controller copies them onto the command before dispatch.
    /// </param>
    /// <param name="idempotencyKey">
    /// The <c>Idempotency-Key</c> request header value, supplied by the
    /// client. Echoed back on the persisted row.
    /// </param>
    /// <param name="reporterId">
    /// Authenticated reporter id, populated from the JWT <c>sub</c> claim
    /// by the framework's authentication middleware. Null for guest / QR
    /// reporters.
    /// </param>
    /// <param name="tenantId">
    /// Tenant (facility) id from the JWT <c>tenant_id</c> claim.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="201">Incident created. Returns the new incident id.</response>
    /// <response code="400">Malformed JSON, missing required header.</response>
    /// <response code="401">Token expired or guest session expired.</response>
    /// <response code="403">Caller lacks permission for the chosen reportingMode.</response>
    /// <response code="409">Idempotency-Key reused with a different payload hash.</response>
    /// <response code="422">Validation error.</response>
    /// <response code="429">Rate-limited.</response>
    [HttpPost]
    [AllowAnonymous] // Anonymous reporters (Guest / QR) bypass the JWT requirement.
    [ProducesResponseType(typeof(CreateIncidentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CreateIncident(
        [FromBody] CreateIncidentCommand command,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromClaim("sub")] Guid? reporterId,
        [FromClaim("tenant_id")] Guid? tenantId,
        CancellationToken cancellationToken)
    {
        // Server-injected context — decorate the command with values the
        // transport layer is responsible for. We do not mutate the
        // body-bound fields; only the side-channel context fields.
        var enriched = command with
        {
            IdempotencyKey = idempotencyKey,
            ReporterId = reporterId,
            TenantId = tenantId ?? Guid.Empty,
        };

        var incidentId = await _mediator
            .Send(enriched, cancellationToken)
            .ConfigureAwait(false);

        // 201 Created with the canonical "Location" header pointing at the
        // canonical GET endpoint for the new resource.
        var response = new CreateIncidentResponse
        {
            IncidentId = incidentId,
            State = "SUBMITTED",
        };

        return CreatedAtAction(
            actionName: nameof(GetIncident),
            routeValues: new { incidentId = incidentId },
            value: response);
    }

    // ──────────────────────────────────────────────────────────────
    //  GET /v1/incidents/{incidentId} — read-side endpoint. Full
    //  detail projection with 1:1 RMG / business-impact children.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Fetch the full detail projection of a single incident by id.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>GET /v1/incidents/{incidentId}</c>.<br/>
    /// <strong>Auth:</strong> any authenticated caller
    /// (<c>[Authorize]</c>); visibility is further narrowed by the
    /// tenant filter inside the <see cref="GetIncidentByIdQueryHandler"/>
    /// (<c>c.TenantId == callerTenantId</c>) and by information-hiding
    /// (returns <c>404 Not Found</c> when the case does not exist in
    /// the caller's tenant, per api-contracts §1.3.1).
    /// </para>
    /// <para>
    /// <strong>Response shape:</strong> an <see cref="IncidentDetailDto"/>
    /// containing the lifecycle, classification, location, reporter
    /// context, SLA clocks, and — when populated — the 1:1 RMG context
    /// and business-impact rows. Confidential masking per §9.2 / §9.3
    /// is deferred to a follow-up phase.
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id (UUID v4).</param>
    /// <param name="tenantId">
    /// Tenant (facility) partitioning key from the JWT
    /// <c>tenant_id</c> claim. Server-injected; the handler treats
    /// this as the only visibility boundary for Phase 1.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Incident returned.</response>
    /// <response code="401">Caller is not authenticated.</response>
    /// <response code="404">
    /// Incident not found OR not visible to the caller's tenant
    /// (information-hiding — both cases render the same response).
    /// </response>
    [HttpGet("{incidentId:guid}", Name = nameof(GetIncident))]
    [Authorize]
    [ProducesResponseType(typeof(IncidentDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetIncident(
        [FromRoute] Guid incidentId,
        [FromClaim("tenant_id")] Guid? tenantId,
        CancellationToken cancellationToken)
    {
        var dto = await _mediator
            .Send(
                new GetIncidentByIdQuery(incidentId, tenantId ?? Guid.Empty),
                cancellationToken)
            .ConfigureAwait(false);

        // Information-hiding per api-contracts §1.3.1: do NOT
        // distinguish "not found" from "not visible" — both render
        // the canonical 404 envelope.
        return dto is null ? NotFound() : Ok(dto);
    }

    // ──────────────────────────────────────────────────────────────
    //  GET /v1/me/incidents — Reporter Dashboard (Foundation).
    //  Strictly caller-scoped to the authenticated reporter
    //  (Reporter Epic 1 §US-7; backend architecture audit §5.2.1).
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// List the cases the calling reporter has submitted
    /// (Reporter US-7 — "Status of My Submissions").
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>GET /v1/me/incidents</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT (any authenticated identity);
    /// results are STRICTLY filtered to the caller's
    /// <c>sub</c> claim via the
    /// <see cref="GetReporterIncidentsQueryHandler"/>. The
    /// <paramref name="reporterId"/> parameter is decorated with
    /// <see cref="FromClaimAttribute"/> and CANNOT be overridden by a
    /// query / header / body parameter — there is no `?reporterId=`
    /// binding on this endpoint.
    /// </para>
    /// <para>
    /// <strong>Universal-factory posture.</strong> The 1:1 RMG
    /// context is optional context only — when the reporter's
    /// submission did not include a buyer / style pair, the
    /// <c>rmgContext</c> field is <c>null</c>. The endpoint never
    /// requires RMG context to be populated in order to return a
    /// result.
    /// </para>
    /// <para>
    /// <strong>Query parameters:</strong>
    /// <list type="bullet">
    ///   <item><c>states</c> — optional, repeatable. When omitted, all
    ///         non-draft states are returned (drafts are invisible by
    ///         design per Monitoring &amp; Governance §2.1).</item>
    ///   <item><c>page</c> / <c>pageSize</c> — pagination.
    ///         <c>pageSize</c> is clamped to 200 by the handler.</item>
    /// </list>
    /// </para>
    /// <para>
    /// <strong>Sort:</strong> newest-first by <c>submittedAt</c>.
    /// </para>
    /// </remarks>
    /// <param name="reporterId">
    /// Reporter user id from the JWT <c>sub</c> claim. Server-injected;
    /// used as the strict scoping key — the query cannot be
    /// re-targeted at another user.
    /// </param>
    /// <param name="states">
    /// Optional state filter (repeatable). When null, all
    /// non-draft states are returned.
    /// </param>
    /// <param name="page">1-based page index. Defaults to 1.</param>
    /// <param name="pageSize">
    /// Items per page. Defaults to 50; clamped to the spec ceiling
    /// of 200 by the handler.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">
    /// Paged dashboard list. Empty <c>items</c> when the reporter
    /// has no submissions.
    /// </response>
    /// <response code="401">Missing or expired JWT.</response>
    [HttpGet("/v1/me/incidents")]
    [Authorize]
    [ProducesResponseType(typeof(ReporterIncidentsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetReporterIncidents(
        [FromClaim("sub")] Guid reporterId,
        [FromQuery(Name = "state")] IReadOnlyList<CaseState>? states,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "pageSize")] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var dto = await _mediator
            .Send(
                new GetReporterIncidentsQuery(
                    ReporterId: reporterId,
                    States: states,
                    Page: page,
                    PageSize: pageSize),
                cancellationToken)
            .ConfigureAwait(false);

        return Ok(dto);
    }

    // ──────────────────────────────────────────────────────────────
    //  POST /v1/incidents/{incidentId}/triage — Supervisor initial triage
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Initial triage of a submitted incident (Supervisor → Server).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>POST /v1/incidents/{incidentId}/triage</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role <c>SUPERVISOR</c> or
    /// higher (per the Monitoring &amp; Governance Spec §14 RACI Activity 3,
    /// "Triage incoming incidents"). Higher roles — EHS, Safety Officer,
    /// Plant Manager — are also accepted because they inherit SUPERVISOR's
    /// permissions per the role hierarchy.
    /// </para>
    /// <para>
    /// <strong>Pre-condition:</strong> The incident must currently be in
    /// state <c>SUBMITTED</c>. Optimistic concurrency on
    /// <c>expectedVersion</c> protects against lost updates (§6.3).
    /// </para>
    /// <para>
    /// Side effects — RMG context upsert, business-impact insert, SLA
    /// recalculation, E-8 fire-check, state transition, audit-event
    /// emission — are all performed by the Application-layer handler.
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id.</param>
    /// <param name="command">Triager's payload (§5.1 fields).</param>
    /// <param name="supervisorId">
    /// Triager's user id, populated from the JWT <c>sub</c> claim.
    /// </param>
    /// <param name="tenantId">
    /// Tenant (facility) id from the JWT <c>tenant_id</c> claim.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Triage applied. Returns the updated lifecycle block.</response>
    /// <response code="400">Malformed JSON, missing fields.</response>
    /// <response code="401">Caller not authenticated.</response>
    /// <response code="403">Caller lacks SUPERVISOR role.</response>
    /// <response code="404">Incident not found / not visible.</response>
    /// <response code="409">Optimistic-concurrency conflict (expectedVersion mismatch).</response>
    /// <response code="422">Validation error.</response>
    [HttpPost("{incidentId:guid}/triage")]
    [Authorize(Roles = "SUPERVISOR,EHS,SAFETY_OFFICER,COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(TriageIncidentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> TriageIncident(
        [FromRoute] Guid incidentId,
        [FromBody] TriageIncidentCommand command,
        [FromClaim("sub")] Guid? supervisorId,
        [FromClaim("tenant_id")] Guid? tenantId,
        CancellationToken cancellationToken)
    {
        // Build the full command: path id + body + server-injected fields.
        var enriched = command with
        {
            IncidentId = incidentId,
            SupervisorId = supervisorId ?? Guid.Empty,
            TenantId = tenantId ?? Guid.Empty,
        };

        await _mediator
            .Send(enriched, cancellationToken)
            .ConfigureAwait(false);

        // 200 OK — the full response shape (appliedChanges / lifecycle /
        // auditEventIds) is built by the handler / a future query. The
        // controller confirms success and returns a pointer to the
        // canonical GET endpoint so the client can re-fetch.
        var response = new TriageIncidentResponse
        {
            IncidentId = incidentId,
            PreviousState = "SUBMITTED",
            CurrentState = "TRIAGED",
        };

        return Ok(response);
    }

    // ──────────────────────────────────────────────────────────────
    //  GET /v1/incidents/{incidentId}/ai-summary
    //  Monitoring & Governance Spec §9.8.4 — AI Output Governance
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Fetch the latest AI summary pair (latest AI output + latest
    /// AI feedback) for a single incident.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>GET /v1/incidents/{incidentId}/ai-summary</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT (any authenticated identity).
    /// The endpoint is part of the §9.8.4 AI Output Governance widget
    /// and is reachable by Reporter, Approver, Resolver, and
    /// Compliance Officer roles. Visibility is further narrowed by
    /// the tenant filter inside the
    /// <see cref="GetAiSummaryQueryHandler"/> (information-hiding —
    /// returns <c>404 Not Found</c> when the case does not exist in
    /// the caller's tenant, per api-contracts §1.3.1).
    /// </para>
    /// <para>
    /// <strong>Response shape:</strong> an <see cref="AiSummaryDto"/>
    /// carrying the latest AI output row plus the latest AI feedback
    /// attached to it. Both fields may be <c>null</c> when the case
    /// has no AI activity yet — the controller renders this state as
    /// <c>404 Not Found</c> ("no AI summary available for this case
    /// yet"). The Phase 1 schema does not yet contain the
    /// <c>ai_output</c> / <c>ai_feedback</c> tables, so the endpoint
    /// always returns 404 in this build; it will start returning 200
    /// once the §9.8 migration lands.
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id (UUID v4).</param>
    /// <param name="tenantId">
    /// Tenant (facility) partitioning key from the JWT
    /// <c>tenant_id</c> claim. Server-injected; the handler treats
    /// this as the only visibility boundary.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">AI summary returned.</response>
    /// <response code="401">Caller is not authenticated.</response>
    /// <response code="404">
    /// Incident not found, not visible to the caller's tenant, OR no
    /// AI summary has been recorded for the case yet (information-hiding
    /// — all three cases render the same canonical 404 envelope).
    /// </response>
    [HttpGet("{incidentId:guid}/ai-summary", Name = nameof(GetAiSummary))]
    [Authorize]
    [ProducesResponseType(typeof(AiSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAiSummary(
        [FromRoute] Guid incidentId,
        [FromClaim("tenant_id")] Guid? tenantId,
        CancellationToken cancellationToken)
    {
        var dto = await _mediator
            .Send(
                new GetAiSummaryQuery(
                    TenantId: tenantId ?? Guid.Empty,
                    IncidentId: incidentId),
                cancellationToken)
            .ConfigureAwait(false);

        // Information-hiding per api-contracts §1.3.1: do NOT
        // distinguish "case not found" from "case not visible" from
        // "no AI summary yet" — all three render the canonical 404
        // envelope.
        return dto is null ? NotFound() : Ok(dto);
    }
}

// ──────────────────────────────────────────────────────────────
//  Response DTOs
// ──────────────────────────────────────────────────────────────
//
// These are deliberately minimal placeholders that mirror the
// document-level contract. The full response shapes (§4.2.3 / §5.1.2) —
// attachments[] / appliedChanges / lifecycle / auditEventIds — are
// produced by the query handlers in a follow-up task; the controller
// only confirms success here.

/// <summary>
/// Minimal acknowledgement body for <c>POST /v1/incidents</c> success.
/// Mirrors the canonical fields from api-contracts-incident.md §4.2.3.
/// </summary>
public sealed record CreateIncidentResponse
{
    /// <summary>Server-generated case id.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Always <c>SUBMITTED</c> on success.</summary>
    public string State { get; init; } = "SUBMITTED";

    /// <summary>Server-authoritative submit timestamp (ISO-8601).</summary>
    public DateTime ServerReceivedAt { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Minimal acknowledgement body for <c>POST /v1/incidents/{id}/triage</c>
/// success. Mirrors the canonical fields from
/// api-contracts-incident.md §5.1.2.
/// </summary>
public sealed record TriageIncidentResponse
{
    /// <summary>Case id being triaged.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>State before the triage write (always <c>SUBMITTED</c>).</summary>
    public string PreviousState { get; init; } = "SUBMITTED";

    /// <summary>State after the triage write (always <c>TRIAGED</c>).</summary>
    public string CurrentState { get; init; } = "TRIAGED";
}

