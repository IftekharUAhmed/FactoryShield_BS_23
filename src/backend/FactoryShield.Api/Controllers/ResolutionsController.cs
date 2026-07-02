using System.Net.Mime;
using FactoryShield.Api.Filters;
using FactoryShield.Application.Features.Resolutions.Commands.CreateCapa;
using FactoryShield.Application.Features.Resolutions.Commands.RecordInvestigation;
using FactoryShield.Application.Features.Resolutions.Commands.UpdateCapaStatus;
using FactoryShield.Application.Features.Resolutions.Queries.GetAssignedIncidents;
using FactoryShield.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FactoryShield.Api.Controllers;

/// <summary>
/// REST endpoints for the Resolver persona: record investigation and
/// root cause, create CAPAs, and update CAPA status. Maps directly to
/// the routes in <c>api-contracts-resolver.md</c> §4.1, §4.2, and §4.3.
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
/// No business logic — no state-machine transitions, no SLA
/// calculations, no audit-event emission, no permission policy
/// decisions. All of that lives in the Application layer's command
/// handlers.
/// </para>
/// <para>
/// <strong>Authorisation.</strong> Each endpoint declares the
/// <see cref="AuthorizeAttribute"/> with the role(s) permitted to invoke
/// it per the spec (§1.3.1 of <c>api-contracts-resolver.md</c>). The
/// override path on <c>PATCH /capa/{id}/status</c> is gated by the
/// controller's role check; the handler performs a defensive
/// re-validation.
/// </para>
/// <para>
/// <strong>Idempotency.</strong> All three endpoints require an
/// <c>Idempotency-Key</c> request header. The IdempotencyMiddleware
/// (registered in <c>Program.cs</c>) caches the response keyed by
/// <c>(route, identity, idempotency-key)</c> for 24 hours; reusing a
/// key with a different payload returns HTTP 409.
/// </para>
/// <para>
/// <strong>Optimistic concurrency.</strong> Every mutation accepts
/// <c>expectedVersion</c> in the body, matching <c>cases.version</c>.
/// The PATCH additionally accepts <c>expectedCapaVersion</c> matching
/// <c>corrective_action.version</c>; mismatch on either returns HTTP
/// 409 with the current state echoed in the response (§1.6 / §5.4).
/// </para>
/// </remarks>
[ApiController]
[Route("v1/incidents")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class ResolutionsController : ControllerBase
{
    private readonly ISender _mediator;

    /// <summary>
    /// Creates a new instance of <see cref="ResolutionsController"/>.
    /// </summary>
    /// <param name="mediator">
    /// MediatR sender used to dispatch commands. The controller depends
    /// on the narrow <see cref="ISender"/> interface so it can be mocked
    /// in integration tests without spinning up the full MediatR pipeline.
    /// </param>
    public ResolutionsController(ISender mediator)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    // ──────────────────────────────────────────────────────────────
    //  POST /v1/incidents/{incidentId}/investigation
    //  api-contracts-resolver.md §4.1
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Record (or update) investigation findings and select a root cause
    /// (Resolver US-2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>POST /v1/incidents/{incidentId}/investigation</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role <c>RESOLVER</c>,
    /// <c>INVESTIGATION_LEAD</c>, <c>COMPLIANCE_OFFICER</c>, or
    /// <c>PLANT_MANAGER</c> per §1.3.1.
    /// </para>
    /// <para>
    /// <strong>Idempotency:</strong> upsert semantics keyed on
    /// <c>(case_id, investigation_lead)</c>; repeated calls by the same
    /// Resolver / Investigation Lead update the existing record. The
    /// <c>case_state_log</c> mirror records every change.
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id.</param>
    /// <param name="command">Investigation payload (§4.1.1 fields).</param>
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> request header value.</param>
    /// <param name="resolverId">Resolver user id from the JWT <c>sub</c> claim.</param>
    /// <param name="resolverRole">Resolver role from the JWT <c>roles[]</c> claim.</param>
    /// <param name="tenantId">Tenant id from the JWT <c>tenant_id</c> claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Investigation recorded (or updated). Returns the lifecycle + stage-exit blocks.</response>
    /// <response code="400">Malformed JSON or missing <c>Idempotency-Key</c>.</response>
    /// <response code="401">Missing or expired JWT.</response>
    /// <response code="403">Role not in §1.3.1, or no case visibility.</response>
    /// <response code="404">Case not visible to caller.</response>
    /// <response code="409">Optimistic-concurrency conflict, or Idempotency-Key reused with a different payload.</response>
    /// <response code="422">Validation errors (<c>rootCause.code</c> missing when <c>ROOT_CAUSE_IDENTIFIED</c>; <c>methodology.rationale &lt; 50 chars</c> when <c>OTHER</c>; <c>blockedReason</c> missing when <c>BLOCKED</c>; <c>checklistProgress[].itemIndex</c> not in the active template; selecting a <c>rootCause.code</c> outside the controlled vocabulary).</response>
    /// <response code="429">Rate-limited.</response>
    [HttpPost("{incidentId:guid}/investigation")]
    [Authorize(Roles = "RESOLVER,INVESTIGATION_LEAD,COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(RecordInvestigationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> RecordInvestigation(
        [FromRoute] Guid incidentId,
        [FromBody] RecordInvestigationCommand command,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromClaim("sub")] Guid resolverId,
        [FromClaim("resolver_role")] ApproverRole resolverRole,
        [FromClaim("tenant_id")] Guid tenantId,
        CancellationToken cancellationToken)
    {
        // Build the full command: path id + body + server-injected fields.
        var enriched = command with
        {
            IncidentId = incidentId,
            IdempotencyKey = idempotencyKey,
            ResolverId = resolverId,
            ResolverRole = resolverRole,
            TenantId = tenantId,
        };

        var result = await _mediator
            .Send(enriched, cancellationToken)
            .ConfigureAwait(false);

        return Ok(MapRecordInvestigationResult(result));
    }

    // ──────────────────────────────────────────────────────────────
    //  POST /v1/incidents/{incidentId}/capa
    //  api-contracts-resolver.md §4.2
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Create a CAPA (Corrective and Preventive Action) attached to the
    /// incident (Resolver US-3).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>POST /v1/incidents/{incidentId}/capa</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role <c>RESOLVER</c> or
    /// <c>INVESTIGATION_LEAD</c> per §1.3.1. <c>COMPLIANCE_OFFICER</c>
    /// and <c>PLANT_MANAGER</c> are NOT permitted to create CAPAs
    /// (they sit on the verification / co-sign side per §2.5).
    /// </para>
    /// <para>
    /// <strong>Pre-conditions:</strong> an approved RCA exists on the
    /// case (<c>RCA_SIGNOFF = APPROVE</c>); the case is in
    /// <c>CAPA_EXECUTION</c>; the rejection-loop count is below the
    /// configured threshold OR a fresh RCA sign-off exists AFTER the
    /// most recent rejection (AC-CAPA-05).
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id.</param>
    /// <param name="command">CAPA payload (§4.2.1 fields).</param>
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> request header value.</param>
    /// <param name="resolverId">Resolver user id from the JWT <c>sub</c> claim.</param>
    /// <param name="resolverRole">Resolver role from the JWT <c>roles[]</c> claim.</param>
    /// <param name="tenantId">Tenant id from the JWT <c>tenant_id</c> claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="201">CAPA created. Returns the new CAPA id + SLA sub-clock block.</response>
    /// <response code="400">Malformed JSON or missing <c>Idempotency-Key</c>.</response>
    /// <response code="401">Missing or expired JWT.</response>
    /// <response code="403">Role not in §1.3.1, or no case visibility.</response>
    /// <response code="404">Case not visible to caller.</response>
    /// <response code="409">Optimistic-concurrency conflict, or Idempotency-Key reused with a different payload.</response>
    /// <response code="422">Validation errors (<c>RCA_SIGNOFF_MISSING</c>; <c>FRESH_RCA_REQUIRED</c> when loop ≥ threshold; <c>INVALID_INITIAL_STATUS</c>; <c>DUE_DATE_OUT_OF_HORIZON</c>; <c>assignedOwner</c> lacks case visibility; any <c>linkedCapaIds</c> not on this case).</response>
    /// <response code="429">Rate-limited.</response>
    [HttpPost("{incidentId:guid}/capa")]
    [Authorize(Roles = "RESOLVER,INVESTIGATION_LEAD")]
    [ProducesResponseType(typeof(CreateCapaResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> CreateCapa(
        [FromRoute] Guid incidentId,
        [FromBody] CreateCapaCommand command,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromClaim("sub")] Guid resolverId,
        [FromClaim("resolver_role")] ApproverRole resolverRole,
        [FromClaim("tenant_id")] Guid tenantId,
        CancellationToken cancellationToken)
    {
        // Build the full command: path id + body + server-injected fields.
        var enriched = command with
        {
            IncidentId = incidentId,
            IdempotencyKey = idempotencyKey,
            ResolverId = resolverId,
            ResolverRole = resolverRole,
            TenantId = tenantId,
        };

        var result = await _mediator
            .Send(enriched, cancellationToken)
            .ConfigureAwait(false);

        var response = MapCreateCapaResult(result);

        // 201 Created with a Location header pointing at the canonical
        // CAPA-status endpoint so the client can PATCH it next.
        return CreatedAtAction(
            actionName: nameof(UpdateCapaStatus),
            routeValues: new
            {
                incidentId = result.IncidentId,
                capaId = result.CapaId,
            },
            value: response);
    }

    // ──────────────────────────────────────────────────────────────
    //  PATCH /v1/incidents/{incidentId}/capa/{capaId}/status
    //  api-contracts-resolver.md §4.3
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Update the progress and status of an existing CAPA (Resolver US-6).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong>
    /// <c>PATCH /v1/incidents/{incidentId}/capa/{capaId}/status</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role <c>RESOLVER</c>,
    /// <c>INVESTIGATION_LEAD</c>, <c>COMPLIANCE_OFFICER</c>, or
    /// <c>PLANT_MANAGER</c> per §1.3.1. The override path requires
    /// <c>PLANT_MANAGER</c> (<c>OPERATIONAL_OVERRIDE</c> /
    /// <c>E9_REMEDIATION</c>) or <c>COMPLIANCE_OFFICER</c>
    /// (<c>VERIFICATION_OVERRIDE</c> / <c>E9_REMEDIATION</c>).
    /// </para>
    /// <para>
    /// <strong>Optimistic concurrency:</strong> two tokens are required —
    /// <c>expectedVersion</c> on the case AND
    /// <c>expectedCapaVersion</c> on the CAPA. Mismatch on either
    /// returns HTTP 409.
    /// </para>
    /// <para>
    /// <strong>E-9 breach:</strong> when the CAPA's SLA is breached, the
    /// caller must supply <c>override.isOverride = true</c> with
    /// <c>acknowledgeE9Breach = true</c> AND a free-text
    /// <c>overrideReasonText</c> of length ≥ 20.
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id.</param>
    /// <param name="capaId">Path-bound CAPA id.</param>
    /// <param name="command">Status-update payload (§4.3.1 fields).</param>
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> request header value.</param>
    /// <param name="resolverId">Resolver user id from the JWT <c>sub</c> claim.</param>
    /// <param name="resolverRole">Resolver role from the JWT <c>roles[]</c> claim.</param>
    /// <param name="tenantId">Tenant id from the JWT <c>tenant_id</c> claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">CAPA status updated. Returns the new optimistic-concurrency token + loop context.</response>
    /// <response code="400">Malformed JSON or missing <c>Idempotency-Key</c>.</response>
    /// <response code="401">Missing or expired JWT.</response>
    /// <response code="403">Caller is not the CAPA owner / case-of-record Resolver / override role; or no case visibility.</response>
    /// <response code="404">Case or CAPA not visible to caller.</response>
    /// <response code="409">Optimistic-concurrency conflict on <c>expectedVersion</c> OR <c>expectedCapaVersion</c>; or Idempotency-Key reused with a different payload.</response>
    /// <response code="422">Validation errors (<c>INVALID_TRANSITION</c>; <c>VERIFICATION_APPROVAL_MISSING</c>; <c>E9_BREACH_ACKNOWLEDGMENT_REQUIRED</c>; <c>closureReason</c> missing when transitioning to <c>COMPLETED</c> or <c>CANCELLED</c>; <c>blockedReason</c> missing when transitioning to <c>BLOCKED</c>; <c>completionPercentage != 100</c> when transitioning to <c>COMPLETED</c>; <c>OVERRIDE_FORBIDDEN</c>; <c>OVERRIDE_REQUIRED</c> when a terminal status is being reset).</response>
    /// <response code="429">Rate-limited.</response>
    [HttpPatch("{incidentId:guid}/capa/{capaId:guid}/status")]
    [Authorize(Roles = "RESOLVER,INVESTIGATION_LEAD,COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(UpdateCapaStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> UpdateCapaStatus(
        [FromRoute] Guid incidentId,
        [FromRoute] Guid capaId,
        [FromBody] UpdateCapaStatusCommand command,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromClaim("sub")] Guid resolverId,
        [FromClaim("resolver_role")] ApproverRole resolverRole,
        [FromClaim("tenant_id")] Guid tenantId,
        CancellationToken cancellationToken)
    {
        // Build the full command: path ids + body + server-injected fields.
        var enriched = command with
        {
            IncidentId = incidentId,
            CapaId = capaId,
            IdempotencyKey = idempotencyKey,
            ResolverId = resolverId,
            ResolverRole = resolverRole,
            TenantId = tenantId,
        };

        var result = await _mediator
            .Send(enriched, cancellationToken)
            .ConfigureAwait(false);

        return Ok(MapUpdateCapaStatusResult(result));
    }

    // ──────────────────────────────────────────────────────────────
    //  GET /v1/resolvers/me/incidents — Resolver Dashboard
    //  (Resolver Epic 2 §US-1; backend architecture audit §5.2.3).
    //  Strictly caller-scoped to the cases where the calling user
    //  is the named CAPA owner.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// List the cases assigned to the calling Resolver (Resolver
    /// US-1 — "My Assigned Incidents").
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>GET /v1/resolvers/me/incidents</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role
    /// <c>RESOLVER</c>, <c>INVESTIGATION_LEAD</c>,
    /// <c>COMPLIANCE_OFFICER</c>, or <c>PLANT_MANAGER</c>. The query
    /// is strictly filtered to cases where the caller is the named
    /// owner of at least one CAPA
    /// (<c>corrective_action.assigned_owner_user_id</c>, per
    /// Monitoring &amp; Governance §2.4 / §4.5), within the
    /// caller's tenant.
    /// </para>
    /// <para>
    /// <strong>No query-parameter override.</strong> The
    /// <paramref name="resolverId"/> parameter is decorated with
    /// <see cref="FromClaimAttribute"/> and CANNOT be widened by a
    /// query / header / body parameter — there is no
    /// <c>?resolverId=</c> binding on this endpoint.
    /// </para>
    /// <para>
    /// <strong>Universal-factory posture.</strong> The 1:1 RMG
    /// context is optional context only — the endpoint never
    /// requires RMG context to be populated in order to return a
    /// result.
    /// </para>
    /// <para>
    /// <strong>Query parameters:</strong>
    /// <list type="bullet">
    ///   <item><c>state</c> — optional, repeatable. When omitted,
    ///         all non-terminal states are returned (open
    ///         assignments).</item>
    ///   <item><c>page</c> / <c>pageSize</c> — pagination.
    ///         <c>pageSize</c> is clamped to 200 by the handler.</item>
    /// </list>
    /// </para>
    /// <para>
    /// <strong>Sort:</strong> most-recently-updated first.
    /// </para>
    /// </remarks>
    /// <param name="resolverId">
    /// Resolver user id from the JWT <c>sub</c> claim.
    /// Server-injected; used as the strict scoping key.
    /// </param>
    /// <param name="tenantId">
    /// Tenant (facility) partitioning key from the JWT
    /// <c>tenant_id</c> claim. Server-injected; the repository
    /// enforces a tenant filter at the SQL level.
    /// </param>
    /// <param name="states">
    /// Optional state filter (repeatable). When null, all
    /// non-terminal states are returned.
    /// </param>
    /// <param name="page">1-based page index. Defaults to 1.</param>
    /// <param name="pageSize">
    /// Items per page. Defaults to 50; clamped to the spec ceiling
    /// of 200 by the handler.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">
    /// Paged dashboard list. Empty <c>items</c> when the caller has
    /// no assigned cases.
    /// </response>
    /// <response code="401">Missing or expired JWT.</response>
    [HttpGet("/v1/resolvers/me/incidents")]
    [Authorize(Roles = "RESOLVER,INVESTIGATION_LEAD,COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(AssignedIncidentsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetAssignedIncidents(
        [FromClaim("sub")] Guid resolverId,
        [FromClaim("tenant_id")] Guid tenantId,
        [FromQuery(Name = "state")] IReadOnlyList<CaseState>? states,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "pageSize")] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var dto = await _mediator
            .Send(
                new GetAssignedIncidentsQuery(
                    TenantId: tenantId,
                    ResolverId: resolverId,
                    States: states,
                    Page: page,
                    PageSize: pageSize),
                cancellationToken)
            .ConfigureAwait(false);

        return Ok(dto);
    }

    // ──────────────────────────────────────────────────────────────
    //  Internal helpers — re-frame the handler results onto the wire
    //  shape. Keeps the response DTOs decoupled from the handler
    //  record types.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Frames a <see cref="RecordInvestigationResult"/> as a transport
    /// DTO matching the §4.1 wire shape.
    /// </summary>
    private static RecordInvestigationResponse MapRecordInvestigationResult(RecordInvestigationResult r)
    {
        return new RecordInvestigationResponse
        {
            IncidentId = r.IncidentId,
            InvestigationId = r.InvestigationId,
            InvestigationStatus = r.InvestigationStatus.ToString(),
            RootCause = r.RootCause is null
                ? null
                : new RecordInvestigationResponse.RootCauseResponse
                {
                    Code = r.RootCause.Code.ToString(),
                    Description = r.RootCause.Description,
                    SelectedBy = new RecordInvestigationResponse.SelectedByResponse
                    {
                        UserId = r.RootCause.SelectedBy.UserId,
                        DisplayName = r.RootCause.SelectedBy.DisplayName,
                        Role = r.RootCause.SelectedBy.Role,
                    },
                    SelectedAt = r.RootCause.SelectedAt,
                },
            Methodology = new RecordInvestigationResponse.MethodologyResponse
            {
                Value = r.Methodology.Value.ToString(),
                Rationale = r.Methodology.Rationale,
                LockedAt = r.Methodology.LockedAt,
            },
            ChecklistProgress = new RecordInvestigationResponse.ChecklistProgressResponse
            {
                CompletedCount = r.ChecklistProgress.CompletedCount,
                TotalCount = r.ChecklistProgress.TotalCount,
                Percent = r.ChecklistProgress.Percent,
                LastTickAt = r.ChecklistProgress.LastTickAt,
            },
            StageExitEligibility = new RecordInvestigationResponse.StageExitEligibilityResponse
            {
                CanTransitionToRcaReview = r.StageExitEligibility.CanTransitionToRcaReview,
                BlockReason = r.StageExitEligibility.BlockReason,
            },
            AuditEventIds = r.AuditEventIds.Select(id => id.ToString()).ToArray(),
        };
    }

    /// <summary>
    /// Frames a <see cref="CreateCapaResult"/> as a transport DTO
    /// matching the §4.2 wire shape.
    /// </summary>
    private static CreateCapaResponse MapCreateCapaResult(CreateCapaResult r)
    {
        return new CreateCapaResponse
        {
            IncidentId = r.IncidentId,
            CapaId = r.CapaId,
            PreviousState = r.PreviousState.ToString(),
            CurrentState = r.CurrentState.ToString(),
            Capa = new CreateCapaResponse.CapaResponse
            {
                CapaId = r.Capa.CapaId,
                ActionTitle = r.Capa.ActionTitle,
                ActionDescription = r.Capa.ActionDescription,
                CapaType = r.Capa.CapaType.ToString(),
                Priority = r.Capa.Priority.ToString(),
                CompletionPercentage = r.Capa.CompletionPercentage,
                ActionStatus = r.Capa.ActionStatus.ToString(),
                AssignedOwner = new CreateCapaResponse.CapaOwnerResponse
                {
                    UserId = r.Capa.AssignedOwner.UserId,
                    DisplayName = r.Capa.AssignedOwner.DisplayName,
                    Role = r.Capa.AssignedOwner.Role,
                },
                DelegatedApprover = r.Capa.DelegatedApprover is null
                    ? null
                    : new CreateCapaResponse.CapaOwnerResponse
                    {
                        UserId = r.Capa.DelegatedApprover.UserId,
                        DisplayName = r.Capa.DelegatedApprover.DisplayName,
                        Role = r.Capa.DelegatedApprover.Role,
                    },
                DueDate = r.Capa.DueDate,
                CreatedBy = new CreateCapaResponse.SelectedByResponse
                {
                    UserId = r.Capa.CreatedBy.UserId,
                    DisplayName = r.Capa.CreatedBy.DisplayName,
                    Role = r.Capa.CreatedBy.Role,
                },
                CreatedAt = r.Capa.CreatedAt,
            },
            Sla = new CreateCapaResponse.SlaResponse
            {
                CapaSlaDueAt = r.Sla.CapaSlaDueAt,
                CapaSlaMinutes = r.Sla.CapaSlaMinutes,
                SlaStatus = r.Sla.SlaStatus.ToString(),
            },
            LoopContext = new CreateCapaResponse.LoopContextResponse
            {
                CapaRejectionLoopCount = r.LoopContext.CapaRejectionLoopCount,
                FreshRcaRequired = r.LoopContext.FreshRcaRequired,
                FreshRcaApprovedAt = r.LoopContext.FreshRcaApprovedAt,
            },
            AuditEventIds = r.AuditEventIds.Select(id => id.ToString()).ToArray(),
        };
    }

    /// <summary>
    /// Frames a <see cref="UpdateCapaStatusResult"/> as a transport DTO
    /// matching the §4.3 wire shape.
    /// </summary>
    private static UpdateCapaStatusResponse MapUpdateCapaStatusResult(UpdateCapaStatusResult r)
    {
        return new UpdateCapaStatusResponse
        {
            IncidentId = r.IncidentId,
            CapaId = r.CapaId,
            CapaVersion = r.CapaVersion,
            PreviousStatus = r.PreviousStatus.ToString(),
            CurrentStatus = r.CurrentStatus.ToString(),
            CompletionPercentage = r.CompletionPercentage,
            CompletionDate = r.CompletionDate,
            ClosureReason = r.ClosureReason?.ToString(),
            Sla = new UpdateCapaStatusResponse.SlaResponse
            {
                CapaSlaDueAt = r.Sla.CapaSlaDueAt,
                CapaSlaRemainingSeconds = r.Sla.CapaSlaRemainingSeconds,
                SlaStatus = r.Sla.SlaStatus.ToString(),
                E9Armed = r.Sla.E9Armed,
                E9FiredAt = r.Sla.E9FiredAt,
                E9AcknowledgedAt = r.Sla.E9AcknowledgedAt,
            },
            LoopContext = new UpdateCapaStatusResponse.LoopContextResponse
            {
                CapaRejectionLoopCount = r.LoopContext.CapaRejectionLoopCount,
                FreshRcaRequired = r.LoopContext.FreshRcaRequired,
                Escalated = r.LoopContext.Escalated,
                Threshold = r.LoopContext.Threshold,
            },
            StageExitEligibility = r.StageExitEligibility is null
                ? null
                : new UpdateCapaStatusResponse.StageExitEligibilityResponse
                {
                    CanTransitionToVerification = r.StageExitEligibility.CanTransitionToRcaReview,
                    BlockReason = r.StageExitEligibility.BlockReason,
                },
            Lifecycle = new UpdateCapaStatusResponse.LifecycleResponse
            {
                State = r.Lifecycle.State.ToString(),
                RoutedTo = r.Lifecycle.RoutedTo is null
                    ? null
                    : new UpdateCapaStatusResponse.RoutingResponse
                    {
                        ApprovalLevel = r.Lifecycle.RoutedTo.ApprovalLevel,
                        ApproverRole = r.Lifecycle.RoutedTo.ApproverRole,
                    },
                AllCapasCompletedCount = r.Lifecycle.AllCapasCompletedCount,
                AllCapasTotalCount = r.Lifecycle.AllCapasTotalCount,
            },
            AuditEventIds = r.AuditEventIds.Select(id => id.ToString()).ToArray(),
        };
    }
}

// ───────────────────────────────────────────────────────────────
//  Response DTOs — transport-layer projections of the
//  handler results. The handler returns rich typed records; the
//  controller re-frames them so the wire shape exactly matches
//  api-contracts-resolver.md §4.1 / §4.2 / §4.3.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Response body for <c>POST /v1/incidents/{id}/investigation</c>.
/// Mirrors the canonical §4.1 shape.
/// </summary>
public sealed record RecordInvestigationResponse
{
    public Guid IncidentId { get; init; }
    public Guid InvestigationId { get; init; }
    public string InvestigationStatus { get; init; } = string.Empty;
    public RootCauseResponse? RootCause { get; init; }
    public MethodologyResponse Methodology { get; init; } = default!;
    public ChecklistProgressResponse ChecklistProgress { get; init; } = default!;
    public StageExitEligibilityResponse StageExitEligibility { get; init; } = default!;
    public IReadOnlyList<string> AuditEventIds { get; init; } = Array.Empty<string>();

    public sealed record RootCauseResponse
    {
        public string Code { get; init; } = string.Empty;
        public string? Description { get; init; }
        public SelectedByResponse SelectedBy { get; init; } = default!;
        public DateTime SelectedAt { get; init; }
    }

    public sealed record SelectedByResponse
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Role { get; init; } = string.Empty;
    }

    public sealed record MethodologyResponse
    {
        public string Value { get; init; } = string.Empty;
        public string? Rationale { get; init; }
        public DateTime? LockedAt { get; init; }
    }

    public sealed record ChecklistProgressResponse
    {
        public int CompletedCount { get; init; }
        public int TotalCount { get; init; }
        public int Percent { get; init; }
        public DateTime? LastTickAt { get; init; }
    }

    public sealed record StageExitEligibilityResponse
    {
        public bool CanTransitionToRcaReview { get; init; }
        public string? BlockReason { get; init; }
    }
}

/// <summary>
/// Response body for <c>POST /v1/incidents/{id}/capa</c>. Mirrors the
/// canonical §4.2 shape.
/// </summary>
public sealed record CreateCapaResponse
{
    public Guid IncidentId { get; init; }
    public Guid CapaId { get; init; }
    public string PreviousState { get; init; } = string.Empty;
    public string CurrentState { get; init; } = string.Empty;
    public CapaResponse Capa { get; init; } = default!;
    public SlaResponse Sla { get; init; } = default!;
    public LoopContextResponse LoopContext { get; init; } = default!;
    public IReadOnlyList<string> AuditEventIds { get; init; } = Array.Empty<string>();

    public sealed record CapaResponse
    {
        public Guid CapaId { get; init; }
        public string ActionTitle { get; init; } = string.Empty;
        public string? ActionDescription { get; init; }
        public string CapaType { get; init; } = string.Empty;
        public string Priority { get; init; } = string.Empty;
        public int CompletionPercentage { get; init; }
        public string ActionStatus { get; init; } = string.Empty;
        public CapaOwnerResponse AssignedOwner { get; init; } = default!;
        public CapaOwnerResponse? DelegatedApprover { get; init; }
        public DateTime DueDate { get; init; }
        public SelectedByResponse CreatedBy { get; init; } = default!;
        public DateTime CreatedAt { get; init; }
    }

    public sealed record CapaOwnerResponse
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Role { get; init; } = string.Empty;
    }

    public sealed record SelectedByResponse
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Role { get; init; } = string.Empty;
    }

    public sealed record SlaResponse
    {
        public DateTime CapaSlaDueAt { get; init; }
        public int CapaSlaMinutes { get; init; }
        public string SlaStatus { get; init; } = string.Empty;
    }

    public sealed record LoopContextResponse
    {
        public int CapaRejectionLoopCount { get; init; }
        public bool FreshRcaRequired { get; init; }
        public DateTime? FreshRcaApprovedAt { get; init; }
    }
}

/// <summary>
/// Response body for
/// <c>PATCH /v1/incidents/{id}/capa/{capaId}/status</c>. Mirrors the
/// canonical §4.3 shape.
/// </summary>
public sealed record UpdateCapaStatusResponse
{
    public Guid IncidentId { get; init; }
    public Guid CapaId { get; init; }
    public long CapaVersion { get; init; }
    public string PreviousStatus { get; init; } = string.Empty;
    public string CurrentStatus { get; init; } = string.Empty;
    public int CompletionPercentage { get; init; }
    public DateTime? CompletionDate { get; init; }
    public string? ClosureReason { get; init; }
    public SlaResponse Sla { get; init; } = default!;
    public LoopContextResponse LoopContext { get; init; } = default!;
    public StageExitEligibilityResponse? StageExitEligibility { get; init; }
    public LifecycleResponse Lifecycle { get; init; } = default!;
    public IReadOnlyList<string> AuditEventIds { get; init; } = Array.Empty<string>();

    public sealed record SlaResponse
    {
        public DateTime CapaSlaDueAt { get; init; }
        public int CapaSlaRemainingSeconds { get; init; }
        public string SlaStatus { get; init; } = string.Empty;
        public bool E9Armed { get; init; }
        public DateTime? E9FiredAt { get; init; }
        public DateTime? E9AcknowledgedAt { get; init; }
    }

    public sealed record LoopContextResponse
    {
        public int CapaRejectionLoopCount { get; init; }
        public bool FreshRcaRequired { get; init; }
        public bool Escalated { get; init; }
        public int Threshold { get; init; }
    }

    public sealed record StageExitEligibilityResponse
    {
        public bool CanTransitionToVerification { get; init; }
        public string? BlockReason { get; init; }
    }

    public sealed record LifecycleResponse
    {
        public string State { get; init; } = string.Empty;
        public RoutingResponse? RoutedTo { get; init; }
        public int? AllCapasCompletedCount { get; init; }
        public int? AllCapasTotalCount { get; init; }
    }

    public sealed record RoutingResponse
    {
        public string ApprovalLevel { get; init; } = string.Empty;
        public string ApproverRole { get; init; } = string.Empty;
    }
}
