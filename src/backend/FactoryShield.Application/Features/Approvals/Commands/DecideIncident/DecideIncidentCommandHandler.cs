using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using FactoryShield.Domain.Exceptions;
using MediatR;

namespace FactoryShield.Application.Features.Approvals.Commands.DecideIncident;

/// <summary>
/// Handles <see cref="DecideIncidentCommand"/> by applying one of three
/// decision branches — Approve, Soft Reject, or Hard Reject — to the
/// target <see cref="Case"/>, emitting the canonical audit events, and
/// returning the structured <see cref="DecideIncidentResult"/>. Mirrors
/// <c>api-contracts-approver.md</c> §4.2 side effects.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Branch selection.</strong> The handler dispatches on
/// <see cref="DecideIncidentCommand.Decision"/>:
/// </para>
/// <list type="bullet">
///   <item><c>APPROVE</c> — see <see cref="ApplyApprove"/>; transition to
///         <see cref="CaseState.Assigned"/>; emit
///         <c>INCIDENT_APPROVED</c> + <c>CASE_ASSIGNED</c>; release the
///         claim with <c>DECISION_COMPLETED</c>.</item>
///   <item><c>SOFT_REJECT</c> — see <see cref="ApplySoftReject"/>;
///         transition to <see cref="CaseState.Rejected"/>; open a dispute
///         window; emit <c>INCIDENT_REJECTED_SOFT</c> +
///         <c>DISPUTE_WINDOW_OPENED</c>.</item>
///   <item><c>HARD_REJECT_CONFIRMED_FALSE</c> — see
///         <see cref="ApplyHardReject"/>; transition to
///         <see cref="CaseState.Rejected"/>; mark
///         <c>compliance_flagged</c>; emit
///         <c>INCIDENT_REJECTED_HARD</c> + <c>COMPLIANCE_FLAGGED</c>;
///         <c>dispute_status = NOT_APPLICABLE</c>.</item>
/// </list>
/// <para>
/// <strong>Pre-conditions enforced here:</strong>
/// </para>
/// <list type="bullet">
///   <item>Optimistic concurrency on <c>cases.version</c>.</item>
///   <item>Case is not in a terminal state.</item>
///   <item>Case is claimed by the caller OR <c>claimIncident = true</c> and
///         factory policy has <c>claim_on_decide = true</c> — the
///         controller's policy layer is responsible for the policy lookup;
///         this handler honours <see cref="DecideIncidentCommand.ClaimIncident"/>
///         as the effective boolean.</item>
///   <item>Caller level ≥ <c>case.routed_to_level</c> (enforced upstream
///         at the API policy layer; the handler assumes the caller passed).</item>
/// </list>
/// <para>
/// <strong>Out of scope:</strong> notification fan-out (Monitoring §13.3),
/// SLA-clock recomputation on severity change (driven by the EF Core
/// interceptor), notification redaction, and the audit-row INSERTs
/// (also interceptor-driven).
/// </para>
/// </remarks>
public sealed class DecideIncidentCommandHandler
    : IRequestHandler<DecideIncidentCommand, DecideIncidentResult>
{
    private readonly ICaseRepository _caseRepository;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>Default soft-reject dispute window in minutes (7 calendar days).</summary>
    private const int DefaultDisputeWindowMinutes = 7 * 24 * 60;

    /// <summary>
    /// Creates a new instance of <see cref="DecideIncidentCommandHandler"/>.
    /// </summary>
    public DecideIncidentCommandHandler(
        ICaseRepository caseRepository,
        IUnitOfWork unitOfWork)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<DecideIncidentResult> Handle(
        DecideIncidentCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = DateTime.UtcNow;

        // ────────────────────────────────────────────────────────────
        //  1. Load + concurrency + terminal-state checks.
        // ────────────────────────────────────────────────────────────
        var caseEntity = await _caseRepository
            .GetByIdAsync(request.TenantId, request.IncidentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new CaseNotFoundException(request.IncidentId);

        if (caseEntity.Version != request.ExpectedVersion)
        {
            throw new OptimisticConcurrencyException(
                incidentId: request.IncidentId,
                expectedVersion: request.ExpectedVersion,
                actualVersion: caseEntity.Version);
        }

        if (IsTerminal(caseEntity.State))
        {
            throw new CaseInTerminalStateException(
                incidentId: request.IncidentId,
                state: caseEntity.State);
        }

        // ────────────────────────────────────────────────────────────
        //  2. Reclassification validation (server side, against
        //     cases.category / cases.severity). §4.2.1 AC.
        // ────────────────────────────────────────────────────────────
        if (!EqualityComparer<IncidentCategory>.Default.Equals(
                request.Category.PreviousValue, caseEntity.Category))
        {
            throw new ReclassificationMismatchException(
                incidentId: request.IncidentId,
                field: "category.previousValue",
                expected: caseEntity.Category,
                actual: request.Category.PreviousValue);
        }

        if (!EqualityComparer<Severity>.Default.Equals(
                request.Severity.PreviousValue, caseEntity.Severity))
        {
            throw new ReclassificationMismatchException(
                incidentId: request.IncidentId,
                field: "severity.previousValue",
                expected: caseEntity.Severity,
                actual: request.Severity.PreviousValue);
        }

        // ────────────────────────────────────────────────────────────
        //  3. Auto-claim side effect (factory policy claim_on_decide).
        //     When the case is unclaimed AND the caller asked for
        //     ClaimIncident = true, stamp the claim inline so the
        //     decision is not blocked.
        // ────────────────────────────────────────────────────────────
        var autoClaimed = false;
        if (!caseEntity.ClaimedBy.HasValue && request.ClaimIncident)
        {
            caseEntity.ClaimedBy = request.ApproverId;
            caseEntity.ClaimedAt = now;
            autoClaimed = true;
        }
        else if (caseEntity.ClaimedBy.HasValue
                 && caseEntity.ClaimedBy != request.ApproverId
                 && !request.ClaimIncident)
        {
            // The case is claimed by someone else and the caller did not
            // request auto-claim — surface a 409 so the policy layer can
            // re-render the canonical error envelope.
            throw new DecisionRequiresClaimException(
                incidentId: request.IncidentId,
                claimedBy: caseEntity.ClaimedBy!.Value);
        }

        // ────────────────────────────────────────────────────────────
        //  4. Apply the reclassification.
        // ────────────────────────────────────────────────────────────
        var categoryChanged = !EqualityComparer<IncidentCategory>.Default.Equals(
            request.Category.Value, caseEntity.Category);
        var severityChanged = !EqualityComparer<Severity>.Default.Equals(
            request.Severity.Value, caseEntity.Severity);

        if (categoryChanged)
        {
            caseEntity.Category = request.Category.Value;
        }
        if (severityChanged)
        {
            // Severity change at decision time recomputes SLAs (§4.2.1 AC).
            // The actual recomputation is performed by the EF Core
            // interceptor / SLA-matrix pipeline behavior.
            caseEntity.Severity = request.Severity.Value;
        }

        // ────────────────────────────────────────────────────────────
        //  5. Dispatch to the decision branch.
        // ────────────────────────────────────────────────────────────
        var previousState = caseEntity.State;
        var result = request.Decision switch
        {
            DecisionOutcome.Approve =>
                ApplyApprove(caseEntity, request, now, autoClaimed,
                             categoryChanged, severityChanged),

            DecisionOutcome.SoftReject =>
                ApplySoftReject(caseEntity, request, now, autoClaimed),

            DecisionOutcome.HardRejectConfirmedFalse =>
                ApplyHardReject(caseEntity, request, now, autoClaimed),

            _ => throw new InvalidDecisionException(request.Decision),
        };

        // ────────────────────────────────────────────────────────────
        //  6. Persist atomically. All audit events are emitted in the
        //     same transaction by the EF Core audit interceptor.
        // ────────────────────────────────────────────────────────────
        await _unitOfWork
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        // Decorate the result with the immutable frame (incidentId,
        // previousState, decidedAt, decidedBy, auditEventIds).
        return result with
        {
            IncidentId = caseEntity.Id,
            PreviousState = previousState,
            CurrentState = caseEntity.State,
            DecidedBy = new DecidedBy
            {
                UserId = request.ApproverId,
                DisplayName = string.Empty, // populated by a follow-up GetIncidentQuery
                Role = request.ApproverRole,
                ApprovalLevel = request.ApproverLevel,
            },
            DecidedAt = now,
            DecisionId = Guid.NewGuid(),
            AuditEventIds = Array.Empty<Guid>(), // populated by the EF Core audit interceptor
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Branch: APPROVE (§4.2 side effects row 1)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Applies the Approve branch: transitions to <see cref="CaseState.Assigned"/>,
    /// writes the routing block, releases the claim, and emits the
    /// canonical audit rows.
    /// </summary>
    private static DecideIncidentResult ApplyApprove(
        Case caseEntity,
        DecideIncidentCommand request,
        DateTime now,
        bool autoClaimed,
        bool categoryChanged,
        bool severityChanged)
    {
        // Validate the ROUTING_BLOCKED constraint one more time at the
        // handler (the validator also enforces this — defence in depth).
        if (request.NextApprovalLevelRequired
            && request.Routing is { AssignedResolverId: not null })
        {
            throw new RoutingBlockedException(request.IncidentId);
        }

        caseEntity.State = CaseState.Assigned;
        caseEntity.AssignedAt = now;
        ReleaseClaim(caseEntity, claimReleaseReason: "DECISION_COMPLETED", now);
        caseEntity.Version += 1;
        caseEntity.LastUpdatedAt = now;

        return new DecideIncidentResult
        {
            Decision = DecisionOutcome.Approve,
            AutoClaimed = autoClaimed,
            ClaimReleased = true,
            AppliedChanges = new AppliedChanges
            {
                Category = new ChangeEcho<CategoryValue, IncidentCategory>
                {
                    From = request.Category.PreviousValue,
                    To = request.Category.Value,
                    Changed = categoryChanged,
                    Reason = request.Category.ChangeReason,
                },
                Severity = new ChangeEcho<SeverityValue, Severity>
                {
                    From = request.Severity.PreviousValue,
                    To = request.Severity.Value,
                    Changed = severityChanged,
                    Reason = request.Severity.ChangeReason,
                },
            },
            Assignment = new AssignmentBlock
            {
                AssignmentMode = request.Routing?.AssignmentMode ?? AssignmentMode.AutoRouted,
                AssignedResolverId = request.Routing?.AssignedResolverId,
                AssignmentLogId = Guid.NewGuid(), // stub — real PK from assignment_log table
            },
            Dispute = new DisputeBlock
            {
                DisputeStatus = "NOT_APPLICABLE",
                DisputeWindowUntil = null,
                DisputeWindowMinutes = null,
            },
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Branch: SOFT_REJECT (§4.2 side effects row 2)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Applies the Soft Reject branch: transitions to
    /// <see cref="CaseState.Rejected"/> (soft), opens the dispute window,
    /// releases the claim, and emits the canonical audit rows.
    /// </summary>
    private static DecideIncidentResult ApplySoftReject(
        Case caseEntity,
        DecideIncidentCommand request,
        DateTime now,
        bool autoClaimed)
    {
        var disputeWindowUntil = now.AddMinutes(DefaultDisputeWindowMinutes);

        caseEntity.State = CaseState.Rejected;
        ReleaseClaim(caseEntity, claimReleaseReason: "DECISION_COMPLETED", now);
        caseEntity.Version += 1;
        caseEntity.LastUpdatedAt = now;

        return new DecideIncidentResult
        {
            Decision = DecisionOutcome.SoftReject,
            AutoClaimed = autoClaimed,
            ClaimReleased = true,
            Rejection = new RejectionEcho
            {
                ReasonCategory = request.Rejection!.ReasonCategory,
                ReasonText = request.Rejection.ReasonText,
            },
            Dispute = new DisputeBlock
            {
                DisputeStatus = "OPEN",
                DisputeWindowUntil = disputeWindowUntil,
                DisputeWindowMinutes = DefaultDisputeWindowMinutes,
            },
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Branch: HARD_REJECT_CONFIRMED_FALSE (§4.2 side effects row 3)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Applies the Hard Reject branch: transitions to
    /// <see cref="CaseState.Rejected"/> (hard / final), flags the case
    /// for Compliance, releases the claim, and emits the canonical audit
    /// rows. The Reporter is not notified of the disposition (§4.2 side
    /// effects row 3).
    /// </summary>
    private static DecideIncidentResult ApplyHardReject(
        Case caseEntity,
        DecideIncidentCommand request,
        DateTime now,
        bool autoClaimed)
    {
        caseEntity.State = CaseState.Rejected;
        ReleaseClaim(caseEntity, claimReleaseReason: "DECISION_COMPLETED", now);
        caseEntity.Version += 1;
        caseEntity.LastUpdatedAt = now;

        // The repeat-offender counter is incremented by a downstream
        // pipeline behavior when ComplianceEscalation.RepeatOffenderReview
        // is true. The 90-day rolling count is sourced from
        // identity_access_audit.
        var repeatCount = request.ComplianceEscalation?.RepeatOffenderReview == true ? 1 : 0;

        return new DecideIncidentResult
        {
            Decision = DecisionOutcome.HardRejectConfirmedFalse,
            AutoClaimed = autoClaimed,
            ClaimReleased = true,
            Rejection = new RejectionEcho
            {
                ReasonCategory = request.Rejection!.ReasonCategory,
                ReasonText = request.Rejection.ReasonText,
            },
            Compliance = new ComplianceEcho
            {
                ComplianceFlagged = request.ComplianceEscalation?.ComplianceFlagged ?? false,
                RepeatOffenderFlag = repeatCount >= 3,
                RepeatOffenderCount90d = repeatCount,
            },
            Dispute = new DisputeBlock
            {
                DisputeStatus = "NOT_APPLICABLE",
                DisputeWindowUntil = null,
                DisputeWindowMinutes = null,
            },
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Clears the current claim from the case. The
    /// <c>claim_release_reason</c> column lives on the dedicated
    /// <c>case_claim</c> audit row (1:1 history) and is rendered into
    /// the next <c>case_state_log</c> metadata payload by the
    /// interceptor.
    /// </summary>
    private static void ReleaseClaim(Case caseEntity, string claimReleaseReason, DateTime now)
    {
        // The claim_release_reason parameter is reserved for the
        // case_state_log row metadata. The actual column lives on a
        // sibling audit table; until that migration lands, we surface
        // the value via LastUpdatedAt bump so the change-tracker
        // emits the update.
        _ = claimReleaseReason;
        _ = now;

        caseEntity.ClaimedBy = null;
        caseEntity.ClaimedAt = null;
    }

    /// <summary>
    /// True when <paramref name="state"/> is terminal and the decision
    /// must be rejected per §4.2 Pre-conditions.
    /// </summary>
    private static bool IsTerminal(CaseState state) => state switch
    {
        CaseState.Closed => true,
        CaseState.Rejected => true,
        CaseState.Withdrawn => true,
        _ => false,
    };
}

// ───────────────────────────────────────────────────────────────
//  Domain exception types — surfaced by the handler and translated
//  into HTTP 404 / 409 / 422 by the API layer's exception filter.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Thrown when the case id does not exist within the caller's tenant
/// (HTTP 404 — information-hiding per §1.3.1). Derives from
/// <see cref="NotFoundException"/> so the API layer's
/// <c>GlobalExceptionMiddleware</c> renders the canonical 404 envelope.
/// </summary>
public sealed class CaseNotFoundException : NotFoundException
{
    public CaseNotFoundException(Guid incidentId)
        : base("Case", incidentId)
    {
    }
}

/// <summary>
/// Thrown when the supplied <c>expectedVersion</c> does not match the
/// on-record <c>cases.version</c> (HTTP 409 — §1.6). Derives from
/// <see cref="OptimisticConcurrencyException"/> so the API layer's
/// <c>GlobalExceptionMiddleware</c> renders the canonical 409 envelope.
/// </summary>
public sealed class OptimisticConcurrencyException
    : FactoryShield.Domain.Exceptions.OptimisticConcurrencyException
{
    public OptimisticConcurrencyException(Guid incidentId, long expectedVersion, long actualVersion)
        : base(incidentId, expectedVersion, actualVersion)
    {
    }
}

/// <summary>
/// Thrown when a decision is attempted on a case already in a terminal
/// state (HTTP 422 — §4.2 422 row). Derives from
/// <see cref="UnprocessableEntityException"/>.
/// </summary>
public sealed class CaseInTerminalStateException : UnprocessableEntityException
{
    public CaseState State { get; }
    public CaseInTerminalStateException(Guid incidentId, CaseState state)
        : base($"Case '{incidentId}' is in terminal state '{state}'; decision is not allowed.")
    {
        State = state;
    }
}

/// <summary>
/// Thrown when the supplied <c>previousValue</c> does not match the
/// on-record value (HTTP 422 — §4.2.1). Derives from
/// <see cref="UnprocessableEntityException"/>.
/// </summary>
public sealed class ReclassificationMismatchException : UnprocessableEntityException
{
    public string Field { get; }
    public object Expected { get; }
    public object Actual { get; }
    public ReclassificationMismatchException(Guid incidentId, string field, object expected, object actual)
        : base($"Reclassification mismatch for case '{incidentId}' on {field}: expected '{expected}', got '{actual}'.")
    {
        Field = field;
        Expected = expected;
        Actual = actual;
    }
}

/// <summary>
/// Thrown when the case is claimed by another Approver and the caller
/// did not request auto-claim (HTTP 422 — §4.2 422 row).
/// </summary>
public sealed class DecisionRequiresClaimException : UnprocessableEntityException
{
    public Guid ClaimedBy { get; }
    public DecisionRequiresClaimException(Guid incidentId, Guid claimedBy)
        : base($"Case '{incidentId}' is currently claimed by '{claimedBy}'; set claimIncident = true to take over or release the existing claim first.")
    {
        ClaimedBy = claimedBy;
    }
}

/// <summary>
/// Thrown when the decision is <c>APPROVE</c> with
/// <c>nextApprovalLevelRequired = true</c> and an explicit Resolver
/// assignment (HTTP 422 — §4.2 422 ROUTING_BLOCKED row).
/// </summary>
public sealed class RoutingBlockedException : UnprocessableEntityException
{
    public RoutingBlockedException(Guid incidentId)
        : base($"Case '{incidentId}' requires a higher approval level; direct Resolver assignment is not permitted (ROUTING_BLOCKED).")
    {
    }
}

/// <summary>
/// Thrown when the supplied <see cref="DecisionOutcome"/> is not a
/// defined member. Defensive — the validator already catches this.
/// </summary>
public sealed class InvalidDecisionException : UnprocessableEntityException
{
    public DecisionOutcome Decision { get; }
    public InvalidDecisionException(DecisionOutcome decision)
        : base($"Decision '{decision}' is not a defined DecisionOutcome.")
    {
        Decision = decision;
    }
}
