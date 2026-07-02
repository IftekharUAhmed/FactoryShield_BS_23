using System.Net.Mime;
using FactoryShield.Api.Filters;
using FactoryShield.Application.Features.Approvals.Commands.ClaimIncident;
using FactoryShield.Application.Features.Approvals.Commands.DecideIncident;
using FactoryShield.Application.Features.Approvals.Commands.EscalateIncident;
using FactoryShield.Application.Features.Approvals.Queries.GetReviewQueue;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace FactoryShield.Api.Controllers;

/// <summary>
/// REST endpoints for the Approver persona: claim, decide, and
/// manually escalate incidents. Maps directly to the routes in
/// <c>api-contracts-approver.md</c> §4.1, §4.2, and §4.3.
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
/// No business logic — no state-machine transitions, no claim
/// lifecycle management, no audit-event emission, no permission policy
/// decisions. All of that lives in the Application layer's command
/// handlers.
/// </para>
/// <para>
/// <strong>Authorisation.</strong> Each endpoint declares the
/// <see cref="AuthorizeAttribute"/> with the role(s) permitted to invoke
/// it per the spec (§1.3.1 of <c>api-contracts-approver.md</c>). The
/// <c>CONFIRM_FALSE_REJECT</c> and <c>FORCE_CLAIM_OVERRIDE</c> permission
/// gates are enforced by the API policy layer, not the controller.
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
/// <c>expectedVersion</c> in the body, matching <c>cases.version</c>;
/// mismatch returns HTTP 409 with the current state echoed in the
/// response (§1.6).
/// </para>
/// </remarks>
[ApiController]
[Route("v1/incidents")]
[Produces(MediaTypeNames.Application.Json)]
public sealed class ApprovalsController : ControllerBase
{
    private readonly ISender _mediator;

    /// <summary>
    /// Creates a new instance of <see cref="ApprovalsController"/>.
    /// </summary>
    /// <param name="mediator">
    /// MediatR sender used to dispatch commands. The controller depends
    /// on the narrow <see cref="ISender"/> interface so it can be mocked
    /// in integration tests without spinning up the full MediatR pipeline.
    /// </param>
    public ApprovalsController(ISender mediator)
    {
        _mediator = mediator ?? throw new ArgumentNullException(nameof(mediator));
    }

    // ──────────────────────────────────────────────────────────────
    //  POST /v1/incidents/{incidentId}/claim
    //  api-contracts-approver.md §4.1
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Claim an incident before deciding on it (Approver US-2).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>POST /v1/incidents/{incidentId}/claim</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role <c>SUPERVISOR</c>,
    /// <c>SAFETY_OFFICER</c>, <c>COMPLIANCE_OFFICER</c>, or
    /// <c>PLANT_MANAGER</c> per §1.3.1. The caller's
    /// <c>approval_level</c> must be ≥ <c>case.routed_to_level</c>; a
    /// higher-level caller auto-escalates as a side effect and the
    /// response carries <c>autoEscalated = true</c>.
    /// </para>
    /// <para>
    /// <strong>Idempotency:</strong> re-claiming by the same caller
    /// returns the existing claim unchanged
    /// (<c>alreadyClaimedByCaller = true</c>). Re-claiming by another
    /// same-level Approver returns HTTP 409
    /// (<c>code = "ALREADY_CLAIMED"</c>).
    /// </para>
    /// <para>
    /// <strong>Force claim:</strong> setting <c>forceClaim = true</c>
    /// force-releases an existing claim from another Approver. Requires
    /// the <c>FORCE_CLAIM_OVERRIDE</c> permission; otherwise returns
    /// HTTP 403.
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id.</param>
    /// <param name="command">Claim payload (§4.1 fields).</param>
    /// <param name="idempotencyKey">
    /// The <c>Idempotency-Key</c> request header value.
    /// </param>
    /// <param name="approverId">Approver user id from the JWT <c>sub</c> claim.</param>
    /// <param name="approverRole">Approver role from the JWT <c>roles[]</c> claim.</param>
    /// <param name="approverLevel">Approver approval level from the JWT <c>approval_level</c> claim.</param>
    /// <param name="tenantId">Tenant id from the JWT <c>tenant_id</c> claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Claim succeeded (or idempotent re-claim by the same caller).</response>
    /// <response code="400">Malformed JSON or missing <c>Idempotency-Key</c>.</response>
    /// <response code="401">Missing or expired JWT.</response>
    /// <response code="403">Role not in §1.3.1, or <c>forceClaim = true</c> without <c>FORCE_CLAIM_OVERRIDE</c>.</response>
    /// <response code="404">Caller has no case visibility for this <c>incidentId</c>.</response>
    /// <response code="409">Optimistic-concurrency conflict, Idempotency-Key reused with a different payload, or case is already claimed by another same-level Approver.</response>
    /// <response code="422"><c>claimTimeoutMinutes</c> outside <c>[5, 240]</c>, or the case is in a terminal state.</response>
    /// <response code="429">Rate-limited.</response>
    [HttpPost("{incidentId:guid}/claim")]
    [Authorize(Roles = "SUPERVISOR,SAFETY_OFFICER,COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(ClaimIncidentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> ClaimIncident(
        [FromRoute] Guid incidentId,
        [FromBody] ClaimIncidentCommand command,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromClaim("sub")] Guid approverId,
        [FromClaim("approver_role")] ApproverRole approverRole,
        [FromClaim("approval_level")] ApprovalLevel approverLevel,
        [FromClaim("tenant_id")] Guid tenantId,
        CancellationToken cancellationToken)
    {
        // Build the full command: path id + body + server-injected fields.
        var enriched = command with
        {
            IncidentId = incidentId,
            IdempotencyKey = idempotencyKey,
            ApproverId = approverId,
            ApproverRole = approverRole,
            ApproverLevel = approverLevel,
            TenantId = tenantId,
        };

        var result = await _mediator
            .Send(enriched, cancellationToken)
            .ConfigureAwait(false);

        // The handler returns the canonical result. We re-frame it as a
        // transport DTO so the wire shape exactly matches §4.1 Response
        // (autoEscalated / alreadyClaimedByCaller / routing / auditEventIds
        // are echoed directly).
        return Ok(new ClaimIncidentResponse
        {
            IncidentId = result.IncidentId,
            ClaimId = result.ClaimId,
            PreviousState = result.PreviousState.ToString(),
            CurrentState = result.CurrentState.ToString(),
            ClaimedBy = new ClaimIncidentResponse.ClaimedByResponse
            {
                UserId = result.ClaimedBy.UserId,
                DisplayName = result.ClaimedBy.DisplayName,
                Role = result.ClaimedBy.Role.ToString(),
                ApprovalLevel = MapApprovalLevelToWire(result.ClaimedBy.ApprovalLevel),
            },
            ClaimedAt = result.ClaimedAt,
            ClaimExpiresAt = result.ClaimExpiresAt,
            ClaimTimeoutMinutes = result.ClaimTimeoutMinutes,
            AutoEscalated = result.AutoEscalated,
            AlreadyClaimedByCaller = result.AlreadyClaimedByCaller,
            Routing = new ClaimIncidentResponse.RoutingResponse
            {
                ApprovalLevel = MapApprovalLevelToWire(result.Routing.ApprovalLevel),
                ApproverRole = result.Routing.ApproverRole.ToString(),
            },
            AuditEventIds = result.AuditEventIds.Select(id => id.ToString()).ToArray(),
        });
    }

    // ──────────────────────────────────────────────────────────────
    //  POST /v1/incidents/{incidentId}/decide
    //  api-contracts-approver.md §4.2
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Make an authoritative decision on a claimed incident: Approve,
    /// Soft Reject, or Hard Reject (Approver US-4 / US-5).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>POST /v1/incidents/{incidentId}/decide</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role <c>SUPERVISOR</c>,
    /// <c>SAFETY_OFFICER</c>, <c>COMPLIANCE_OFFICER</c>, or
    /// <c>PLANT_MANAGER</c> per §1.3.1. For
    /// <c>decision = HARD_REJECT_CONFIRMED_FALSE</c> the caller must
    /// additionally hold the <c>CONFIRM_FALSE_REJECT</c> permission.
    /// </para>
    /// <para>
    /// <strong>Pre-conditions:</strong> the incident is not in a
    /// terminal state, and is claimed by the calling user — or factory
    /// policy has <c>claim_on_decide = true</c> and the request sets
    /// <c>claimIncident = true</c> (the default).
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id.</param>
    /// <param name="command">Decision payload (§4.2.1 fields).</param>
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> request header value.</param>
    /// <param name="approverId">Approver user id from the JWT <c>sub</c> claim.</param>
    /// <param name="approverRole">Approver role from the JWT <c>roles[]</c> claim.</param>
    /// <param name="approverLevel">Approver approval level from the JWT <c>approval_level</c> claim.</param>
    /// <param name="tenantId">Tenant id from the JWT <c>tenant_id</c> claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Decision applied. Returns the updated lifecycle block.</response>
    /// <response code="400">Malformed JSON or missing <c>Idempotency-Key</c>.</response>
    /// <response code="401">Missing or expired JWT.</response>
    /// <response code="403">Role not in §1.3.1, missing <c>CONFIRM_FALSE_REJECT</c> for Hard Reject, or no case visibility.</response>
    /// <response code="404">Case not visible to caller.</response>
    /// <response code="409">Optimistic-concurrency conflict, Idempotency-Key reused with a different payload, or case is in a terminal state.</response>
    /// <response code="422">Validation errors (<c>previousValue</c> mismatch, <c>routing.assignedResolverId</c> missing for <c>MANUAL</c> Approve, Hard Reject without <c>complianceEscalation</c>, <c>ROUTING_BLOCKED</c>).</response>
    /// <response code="429">Rate-limited.</response>
    [HttpPost("{incidentId:guid}/decide")]
    [Authorize(Roles = "SUPERVISOR,SAFETY_OFFICER,COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(DecideIncidentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> DecideIncident(
        [FromRoute] Guid incidentId,
        [FromBody] DecideIncidentCommand command,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromClaim("sub")] Guid approverId,
        [FromClaim("approver_role")] ApproverRole approverRole,
        [FromClaim("approval_level")] ApprovalLevel approverLevel,
        [FromClaim("tenant_id")] Guid tenantId,
        CancellationToken cancellationToken)
    {
        // Build the full command: path id + body + server-injected fields.
        var enriched = command with
        {
            IncidentId = incidentId,
            IdempotencyKey = idempotencyKey,
            ApproverId = approverId,
            ApproverRole = approverRole,
            ApproverLevel = approverLevel,
            TenantId = tenantId,
        };

        var result = await _mediator
            .Send(enriched, cancellationToken)
            .ConfigureAwait(false);

        // The handler returns the canonical result. We re-frame it as a
        // transport DTO so the wire shape exactly matches §4.2 Response
        // (the optional blocks — assignment / rejection / compliance /
        // appliedChanges — are populated only by the relevant branch).
        return Ok(MapDecideResult(result));
    }

    // ──────────────────────────────────────────────────────────────
    //  POST /v1/incidents/{incidentId}/escalate
    //  api-contracts-approver.md §4.3
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Manually escalate an incident to the next configured approval
    /// level (Approver US-7).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>POST /v1/incidents/{incidentId}/escalate</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role <c>SUPERVISOR</c>,
    /// <c>SAFETY_OFFICER</c>, <c>COMPLIANCE_OFFICER</c>, or
    /// <c>PLANT_MANAGER</c> per §1.3.1. The caller's
    /// <c>approval_level</c> must be ≥ <c>case.routed_to_level</c>.
    /// </para>
    /// <para>
    /// <strong>Pre-conditions:</strong> the incident is not in a
    /// terminal state, and at least one further configured level
    /// exists OR the factory policy defines a <c>fallbackNotifiedRole</c>.
    /// </para>
    /// <para>
    /// <strong>Loop guard</strong> (Approver §US-6 AC-4): if the case has
    /// previously been routed to the target level and rejected back, the
    /// endpoint returns HTTP 422 with <c>code = "LOOP_GUARD_TRIGGERED"</c>.
    /// </para>
    /// </remarks>
    /// <param name="incidentId">Path-bound case id.</param>
    /// <param name="command">Escalation payload (§4.3.1 fields).</param>
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> request header value.</param>
    /// <param name="approverId">Escalator user id from the JWT <c>sub</c> claim.</param>
    /// <param name="approverRole">Escalator role from the JWT <c>roles[]</c> claim.</param>
    /// <param name="approverLevel">Escalator approval level from the JWT <c>approval_level</c> claim.</param>
    /// <param name="tenantId">Tenant id from the JWT <c>tenant_id</c> claim.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Escalation applied. Returns the updated routing snapshot.</response>
    /// <response code="400">Malformed JSON or missing <c>Idempotency-Key</c>.</response>
    /// <response code="401">Missing or expired JWT.</response>
    /// <response code="403">Role not in §1.3.1, or no case visibility.</response>
    /// <response code="404">Case not visible to caller.</response>
    /// <response code="409">Optimistic-concurrency conflict, Idempotency-Key reused with a different payload, or case is in a terminal state.</response>
    /// <response code="422"><c>escalationType = SLA_AUTO</c> (engine-only), <c>escalationReason</c> empty, loop guard triggered, escalation exhausted, or <c>targetLevelHint</c> mismatch.</response>
    /// <response code="429">Rate-limited.</response>
    [HttpPost("{incidentId:guid}/escalate")]
    [Authorize(Roles = "SUPERVISOR,SAFETY_OFFICER,COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(EscalateIncidentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> EscalateIncident(
        [FromRoute] Guid incidentId,
        [FromBody] EscalateIncidentCommand command,
        [FromHeader(Name = "Idempotency-Key")] Guid? idempotencyKey,
        [FromClaim("sub")] Guid approverId,
        [FromClaim("approver_role")] ApproverRole approverRole,
        [FromClaim("approval_level")] ApprovalLevel approverLevel,
        [FromClaim("tenant_id")] Guid tenantId,
        CancellationToken cancellationToken)
    {
        // Build the full command: path id + body + server-injected fields.
        var enriched = command with
        {
            IncidentId = incidentId,
            IdempotencyKey = idempotencyKey,
            ApproverId = approverId,
            ApproverRole = approverRole,
            ApproverLevel = approverLevel,
            TenantId = tenantId,
        };

        var result = await _mediator
            .Send(enriched, cancellationToken)
            .ConfigureAwait(false);

        return Ok(new EscalateIncidentResponse
        {
            IncidentId = result.IncidentId,
            EscalationId = result.EscalationId,
            PreviousState = result.PreviousState.ToString(),
            CurrentState = result.CurrentState.ToString(),
            PreviousRouting = new EscalateIncidentResponse.RoutingResponse
            {
                ApprovalLevel = MapApprovalLevelToWire(result.PreviousRouting.ApprovalLevel),
                ApproverRole = result.PreviousRouting.ApproverRole.ToString(),
            },
            NewRouting = new EscalateIncidentResponse.RoutingResponse
            {
                ApprovalLevel = MapApprovalLevelToWire(result.NewRouting.ApprovalLevel),
                ApproverRole = result.NewRouting.ApproverRole.ToString(),
            },
            EscalatedBy = new EscalateIncidentResponse.EscalatedByResponse
            {
                UserId = result.EscalatedBy.UserId,
                DisplayName = result.EscalatedBy.DisplayName,
                Role = result.EscalatedBy.Role.ToString(),
                ApprovalLevel = MapApprovalLevelToWire(result.EscalatedBy.ApprovalLevel),
            },
            EscalatedAt = result.EscalatedAt,
            EscalationSource = result.EscalationSource.ToString(),
            ClaimReleased = result.ClaimReleased,
            ClaimReleaseReason = result.ClaimReleaseReasonValue.ToString(),
            RerouteCount = result.RerouteCount,
            LoopGuardTriggered = result.LoopGuardTriggered,
            EscalationExhausted = result.EscalationExhausted,
            FallbackNotifiedRole = result.FallbackNotifiedRole?.ToString(),
            NotifiedUserIds = result.NotifiedUserIds.Select(id => id.ToString()).ToArray(),
            AuditEventIds = result.AuditEventIds.Select(id => id.ToString()).ToArray(),
        });
    }

    // ──────────────────────────────────────────────────────────────
    //  GET /v1/approvers/me/queue — Approver Review Queue
    //  (Approver Epic 2 §US-1; backend architecture audit §5.2.2).
    //  Strictly caller-scoped to the caller's approval_level and
    //  tenant — no query-parameter override.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// List the cases currently routed to the calling Approver's
    /// approval level (Approver US-1 — "Review Queue").
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Route:</strong> <c>GET /v1/approvers/me/queue</c>.<br/>
    /// <strong>Auth:</strong> Bearer JWT with role
    /// <c>SUPERVISOR</c>, <c>SAFETY_OFFICER</c>,
    /// <c>COMPLIANCE_OFFICER</c>, or <c>PLANT_MANAGER</c>. The queue
    /// is strictly filtered to the caller's approval level (from the
    /// <c>approval_level</c> claim) and tenant (from <c>tenant_id</c>);
    /// there is no query-parameter override for either.
    /// </para>
    /// <para>
    /// <strong>Universal-factory posture.</strong> The 1:1 RMG
    /// context is optional context only — the endpoint never requires
    /// RMG context to be populated in order to return a result.
    /// </para>
    /// <para>
    /// <strong>Query parameters:</strong>
    /// <list type="bullet">
    ///   <item><c>state</c> — optional, repeatable. When omitted, the
    ///         canonical §4.5 default <c>SUBMITTED, TRIAGED</c> is
    ///         applied (so the page lands on the "needs-triage"
    ///         subset).</item>
    ///   <item><c>severity</c> — optional, repeatable.</item>
    ///   <item><c>sort</c> — <c>slaDueAt:asc</c> (default),
    ///         <c>severity:desc</c>, or <c>age:desc</c>.</item>
    ///   <item><c>page</c> / <c>pageSize</c> — pagination.
    ///         <c>pageSize</c> is clamped to 200 by the handler.</item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <param name="tenantId">
    /// Tenant (facility) partitioning key from the JWT
    /// <c>tenant_id</c> claim. Server-injected; used as the strict
    /// tenant scope.
    /// </param>
    /// <param name="routedToLevel">
    /// Approval level of the caller, from the JWT
    /// <c>approval_level</c> claim. Server-injected; the queue is
    /// hard-gated by this value.
    /// </param>
    /// <param name="states">
    /// Optional state filter (repeatable). When null, the §4.5
    /// default (<c>SUBMITTED, TRIAGED</c>) is applied.
    /// </param>
    /// <param name="severities">Optional severity filter (repeatable).</param>
    /// <param name="sort">Sort mode (defaults to <c>SlaDueAtAsc</c>).</param>
    /// <param name="page">1-based page index. Defaults to 1.</param>
    /// <param name="pageSize">
    /// Items per page. Defaults to 50; clamped to the spec ceiling
    /// of 200 by the handler.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">
    /// Paged queue. Empty <c>items</c> when no cases match the
    /// caller's filter.
    /// </response>
    /// <response code="401">Missing or expired JWT.</response>
    [HttpGet("/v1/approvers/me/queue")]
    [Authorize(Roles = "SUPERVISOR,SAFETY_OFFICER,COMPLIANCE_OFFICER,PLANT_MANAGER")]
    [ProducesResponseType(typeof(ReviewQueueDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetReviewQueue(
        [FromClaim("tenant_id")] Guid tenantId,
        [FromClaim("approval_level")] ApprovalLevel routedToLevel,
        [FromQuery(Name = "state")] IReadOnlyList<CaseState>? states,
        [FromQuery(Name = "severity")] IReadOnlyList<Severity>? severities,
        [FromQuery(Name = "sort")] ReviewQueueSort sort = ReviewQueueSort.SlaDueAtAsc,
        [FromQuery(Name = "page")] int page = 1,
        [FromQuery(Name = "pageSize")] int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var dto = await _mediator
            .Send(
                new GetReviewQueueQuery(
                    TenantId: tenantId,
                    RoutedToLevel: routedToLevel,
                    States: states,
                    Severities: severities,
                    Sort: sort,
                    Page: page,
                    PageSize: pageSize),
                cancellationToken)
            .ConfigureAwait(false);

        return Ok(dto);
    }

    // ──────────────────────────────────────────────────────────────
    //  Internal helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Maps the domain <see cref="ApprovalLevel"/> enum to the wire
    /// value used by the Approver contract (<c>L1</c> / <c>L2</c> /
    /// <c>L3</c> / <c>L4</c>). The domain enum uses longer descriptive
    /// names (<c>SUPERVISOR</c> / <c>SAFETY</c> / ...); the API layer
    /// is responsible for the contract-faithful mapping.
    /// </summary>
    private static string MapApprovalLevelToWire(ApprovalLevel level) => level switch
    {
        ApprovalLevel.Supervisor => "L1",
        ApprovalLevel.Safety => "L2",
        ApprovalLevel.Compliance => "L3",
        ApprovalLevel.PlantManager => "L4",
        ApprovalLevel.AdminTiebreak => "L5",
        _ => "L1",
    };

    /// <summary>
    /// Frames a <see cref="DecideIncidentResult"/> as a transport DTO
    /// matching the §4.2 wire shape. The handler returns the optional
    /// blocks (<c>AppliedChanges</c>, <c>Assignment</c>, <c>Rejection</c>,
    /// <c>Compliance</c>, <c>Dispute</c>) only for the relevant branch;
    /// this method projects them onto the response object conditionally.
    /// </summary>
    private static DecideIncidentResponse MapDecideResult(DecideIncidentResult result)
    {
        return new DecideIncidentResponse
        {
            IncidentId = result.IncidentId,
            Decision = result.Decision.ToString(),
            DecisionId = result.DecisionId,
            PreviousState = result.PreviousState.ToString(),
            CurrentState = result.CurrentState.ToString(),
            DecidedBy = new DecideIncidentResponse.DecidedByResponse
            {
                UserId = result.DecidedBy.UserId,
                DisplayName = result.DecidedBy.DisplayName,
                Role = result.DecidedBy.Role.ToString(),
                ApprovalLevel = MapApprovalLevelToWire(result.DecidedBy.ApprovalLevel),
            },
            DecidedAt = result.DecidedAt,
            AutoClaimed = result.AutoClaimed,
            ClaimReleased = result.ClaimReleased,
            AppliedChanges = result.AppliedChanges is null
                ? null
                : new DecideIncidentResponse.AppliedChangesResponse
                {
                    Category = result.AppliedChanges.Category is null
                        ? null
                        : new DecideIncidentResponse.ChangeEchoResponse
                        {
                            From = result.AppliedChanges.Category.From.ToString(),
                            To = result.AppliedChanges.Category.To.ToString(),
                            Changed = result.AppliedChanges.Category.Changed,
                            Reason = result.AppliedChanges.Category.Reason,
                        },
                    Severity = result.AppliedChanges.Severity is null
                        ? null
                        : new DecideIncidentResponse.ChangeEchoResponse
                        {
                            From = result.AppliedChanges.Severity.From.ToString(),
                            To = result.AppliedChanges.Severity.To.ToString(),
                            Changed = result.AppliedChanges.Severity.Changed,
                            Reason = result.AppliedChanges.Severity.Reason,
                        },
                },
            Assignment = result.Assignment is null
                ? null
                : new DecideIncidentResponse.AssignmentResponse
                {
                    AssignmentMode = result.Assignment.AssignmentMode.ToString(),
                    AssignedResolverId = result.Assignment.AssignedResolverId,
                    AssignmentLogId = result.Assignment.AssignmentLogId,
                },
            Rejection = result.Rejection is null
                ? null
                : new DecideIncidentResponse.RejectionResponse
                {
                    ReasonCategory = result.Rejection.ReasonCategory.ToString(),
                    ReasonText = result.Rejection.ReasonText,
                },
            Compliance = result.Compliance is null
                ? null
                : new DecideIncidentResponse.ComplianceResponse
                {
                    ComplianceFlagged = result.Compliance.ComplianceFlagged,
                    RepeatOffenderFlag = result.Compliance.RepeatOffenderFlag,
                    RepeatOffenderCount90d = result.Compliance.RepeatOffenderCount90d,
                },
            Dispute = new DecideIncidentResponse.DisputeResponse
            {
                DisputeStatus = result.Dispute.DisputeStatus,
                DisputeWindowUntil = result.Dispute.DisputeWindowUntil,
                DisputeWindowMinutes = result.Dispute.DisputeWindowMinutes,
            },
            AuditEventIds = result.AuditEventIds.Select(id => id.ToString()).ToArray(),
        };
    }
}

// ───────────────────────────────────────────────────────────────
//  Response DTOs — transport-layer projections of the
//  handler results. The handler returns rich typed records; the
//  controller re-frames them so the wire shape exactly matches
//  api-contracts-approver.md §4.1 / §4.2 / §4.3.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Response body for <c>POST /v1/incidents/{id}/claim</c>. Mirrors the
/// canonical §4.1 shape.
/// </summary>
public sealed record ClaimIncidentResponse
{
    /// <summary>Case id that was claimed.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Server-generated claim id.</summary>
    public Guid ClaimId { get; init; }

    /// <summary>State before the claim write.</summary>
    public string PreviousState { get; init; } = string.Empty;

    /// <summary>State after the claim write.</summary>
    public string CurrentState { get; init; } = string.Empty;

    /// <summary>Claimed-by identity.</summary>
    public ClaimedByResponse ClaimedBy { get; init; } = default!;

    /// <summary>Server-authoritative claim timestamp (ISO-8601).</summary>
    public DateTime ClaimedAt { get; init; }

    /// <summary>Auto-release boundary (<c>claimedAt + claimTimeoutMinutes</c>).</summary>
    public DateTime ClaimExpiresAt { get; init; }

    /// <summary>Effective claim timeout (post-clamping).</summary>
    public int ClaimTimeoutMinutes { get; init; }

    /// <summary><c>true</c> when the caller was at a higher level and an auto-escalation was applied.</summary>
    public bool AutoEscalated { get; init; }

    /// <summary><c>true</c> when this call was an idempotent re-claim by the same caller.</summary>
    public bool AlreadyClaimedByCaller { get; init; }

    /// <summary>Routing snapshot after the claim.</summary>
    public RoutingResponse Routing { get; init; } = default!;

    /// <summary>Audit event ids produced by the handler.</summary>
    public IReadOnlyList<string> AuditEventIds { get; init; } = Array.Empty<string>();

    /// <summary>Nested claimed-by DTO.</summary>
    public sealed record ClaimedByResponse
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Role { get; init; } = string.Empty;
        public string ApprovalLevel { get; init; } = string.Empty;
    }

    /// <summary>Nested routing DTO.</summary>
    public sealed record RoutingResponse
    {
        public string ApprovalLevel { get; init; } = string.Empty;
        public string ApproverRole { get; init; } = string.Empty;
    }
}

/// <summary>
/// Response body for <c>POST /v1/incidents/{id}/decide</c>. Mirrors the
/// canonical §4.2 shape; the optional blocks (<c>AppliedChanges</c>,
/// <c>Assignment</c>, <c>Rejection</c>, <c>Compliance</c>) are
/// populated only by the relevant branch.
/// </summary>
public sealed record DecideIncidentResponse
{
    public Guid IncidentId { get; init; }
    public string Decision { get; init; } = string.Empty;
    public Guid DecisionId { get; init; }
    public string PreviousState { get; init; } = string.Empty;
    public string CurrentState { get; init; } = string.Empty;
    public DecidedByResponse DecidedBy { get; init; } = default!;
    public DateTime DecidedAt { get; init; }
    public bool AutoClaimed { get; init; }
    public bool ClaimReleased { get; init; }
    public AppliedChangesResponse? AppliedChanges { get; init; }
    public AssignmentResponse? Assignment { get; init; }
    public RejectionResponse? Rejection { get; init; }
    public ComplianceResponse? Compliance { get; init; }
    public DisputeResponse Dispute { get; init; } = default!;
    public IReadOnlyList<string> AuditEventIds { get; init; } = Array.Empty<string>();

    public sealed record DecidedByResponse
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Role { get; init; } = string.Empty;
        public string ApprovalLevel { get; init; } = string.Empty;
    }

    public sealed record AppliedChangesResponse
    {
        public ChangeEchoResponse? Category { get; init; }
        public ChangeEchoResponse? Severity { get; init; }
    }

    public sealed record ChangeEchoResponse
    {
        public string From { get; init; } = string.Empty;
        public string To { get; init; } = string.Empty;
        public bool Changed { get; init; }
        public string? Reason { get; init; }
    }

    public sealed record AssignmentResponse
    {
        public string AssignmentMode { get; init; } = string.Empty;
        public Guid? AssignedResolverId { get; init; }
        public Guid? AssignmentLogId { get; init; }
    }

    public sealed record RejectionResponse
    {
        public string ReasonCategory { get; init; } = string.Empty;
        public string ReasonText { get; init; } = string.Empty;
    }

    public sealed record ComplianceResponse
    {
        public bool ComplianceFlagged { get; init; }
        public bool RepeatOffenderFlag { get; init; }
        public int RepeatOffenderCount90d { get; init; }
    }

    public sealed record DisputeResponse
    {
        public string DisputeStatus { get; init; } = "NOT_APPLICABLE";
        public DateTime? DisputeWindowUntil { get; init; }
        public int? DisputeWindowMinutes { get; init; }
    }
}

/// <summary>
/// Response body for <c>POST /v1/incidents/{id}/escalate</c>. Mirrors
/// the canonical §4.3 shape.
/// </summary>
public sealed record EscalateIncidentResponse
{
    public Guid IncidentId { get; init; }
    public Guid EscalationId { get; init; }
    public string PreviousState { get; init; } = string.Empty;
    public string CurrentState { get; init; } = string.Empty;
    public RoutingResponse PreviousRouting { get; init; } = default!;
    public RoutingResponse NewRouting { get; init; } = default!;
    public EscalatedByResponse EscalatedBy { get; init; } = default!;
    public DateTime EscalatedAt { get; init; }
    public string EscalationSource { get; init; } = string.Empty;
    public bool ClaimReleased { get; init; }
    public string ClaimReleaseReason { get; init; } = string.Empty;
    public int RerouteCount { get; init; }
    public bool LoopGuardTriggered { get; init; }
    public bool EscalationExhausted { get; init; }
    public string? FallbackNotifiedRole { get; init; }
    public IReadOnlyList<string> NotifiedUserIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> AuditEventIds { get; init; } = Array.Empty<string>();

    public sealed record RoutingResponse
    {
        public string ApprovalLevel { get; init; } = string.Empty;
        public string ApproverRole { get; init; } = string.Empty;
    }

    public sealed record EscalatedByResponse
    {
        public Guid UserId { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Role { get; init; } = string.Empty;
        public string ApprovalLevel { get; init; } = string.Empty;
    }
}
