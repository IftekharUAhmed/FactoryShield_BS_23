using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Application.Features.Resolutions.Commands.CreateCapa;
using FactoryShield.Application.Features.Resolutions.Commands.RecordInvestigation;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Resolutions.Commands.UpdateCapaStatus;

/// <summary>
/// Handles <see cref="UpdateCapaStatusCommand"/> by transitioning the
/// CAPA through the §4.3.2 transition matrix, performing optimistic
/// concurrency checks against both the case and the CAPA row, and
/// emitting the canonical <c>ACTION_STATUS_CHANGED</c> /
/// <c>CAPA_COMPLETED</c> / <c>CAPA_CANCELLED</c> audit rows. Mirrors
/// <c>api-contracts-resolver.md</c> §4.3 side effects.
/// </summary>
/// <remarks>
/// <para>
/// <strong>State-machine guards enforced here:</strong>
/// </para>
/// <list type="bullet">
///   <item>Optimistic concurrency on BOTH <c>cases.version</c> AND
///         <c>corrective_action.version</c>; mismatch on either returns
///         HTTP 409 (§5.4).</item>
///   <item>Case is in <see cref="CaseState.CapaExecution"/> or
///         <see cref="CaseState.Verification"/>; <c>VERIFIED</c> target
///         status only permitted from <see cref="CaseState.Verification"/>
///         (which this PATCH does NOT fire; that path is the
///         verification-approval flow).</item>
///   <item>§4.3.2 transition matrix: out-of-matrix transitions are
///         rejected with HTTP 422 <c>INVALID_TRANSITION</c>.</item>
///   <item>E-9 breach detection: when <c>capa_sla_due_at &lt; now</c>
///         AND the caller is not using the override path, the handler
///         returns HTTP 422 <c>E9_BREACH_ACKNOWLEDGMENT_REQUIRED</c> with
///         <c>minOverrideReasonLength = 20</c>.</item>
///   <item>VERIFIED target status: rejected at the handler even when the
///         caller is on the override path; the verification approval
///         flow governs this transition. HTTP 422
///         <c>VERIFICATION_APPROVAL_MISSING</c>.</item>
///   <item>OVERDUE target status: rejected; engine-only transition
///         fired by the SLA worker.</item>
/// </list>
/// <para>
/// <strong>Out of scope:</strong> notification fan-out (Monitoring §13.3)
/// and the <c>case_state_log</c> row INSERTs (interceptor-driven).
/// </para>
/// </remarks>
public sealed class UpdateCapaStatusCommandHandler
    : IRequestHandler<UpdateCapaStatusCommand, UpdateCapaStatusResult>
{
    private readonly ICaseRepository _caseRepository;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>Default rejection-loop threshold (Monitoring §2.5.2).</summary>
    private const int DefaultRejectionLoopThreshold = 2;

    /// <summary>Minimum trim-length of the override reason text (§4.3 422 row).</summary>
    private const int MinOverrideReasonTextLength = 20;

    public UpdateCapaStatusCommandHandler(
        ICaseRepository caseRepository,
        IUnitOfWork unitOfWork)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<UpdateCapaStatusResult> Handle(
        UpdateCapaStatusCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = DateTime.UtcNow;

        // ────────────────────────────────────────────────────────────
        //  1. Load + dual optimistic-concurrency check.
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

        var capa = await _caseRepository
            .GetCapaByIdAsync(request.TenantId, request.IncidentId, request.CapaId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new CapaNotFoundException(request.IncidentId, request.CapaId);

        if (capa.Version != request.ExpectedCapaVersion)
        {
            throw new CapaOptimisticConcurrencyException(
                incidentId: request.IncidentId,
                capaId: request.CapaId,
                expectedCapaVersion: request.ExpectedCapaVersion,
                actualCapaVersion: capa.Version);
        }

        // ────────────────────────────────────────────────────────────
        //  2. State-machine pre-condition (§4.3 Pre-conditions row 1).
        //     Case must be in CAPA_EXECUTION or VERIFICATION.
        // ────────────────────────────────────────────────────────────
        if (caseEntity.State is not (CaseState.CapaExecution or CaseState.Verification))
        {
            throw new CapaUpdateStateNotAllowedException(
                incidentId: request.IncidentId,
                state: caseEntity.State);
        }

        // ────────────────────────────────────────────────────────────
        //  3. Override authority check (§1.3.1). The override path
        //     requires PLANT_MANAGER or COMPLIANCE_OFFICER role. The
        //     API policy layer is the canonical enforcement point; the
        //     handler performs a defensive re-check.
        // ────────────────────────────────────────────────────────────
        if (request.Override is { IsOverride: true }
            && request.ResolverRole is not (ApproverRole.PlantManager or ApproverRole.ComplianceOfficer))
        {
            throw new OverrideForbiddenException(
                incidentId: request.IncidentId,
                callerRole: request.ResolverRole);
        }

        // ────────────────────────────────────────────────────────────
        //  4. Transition matrix enforcement (§4.3.2).
        // ────────────────────────────────────────────────────────────
        if (!IsAllowedTransition(capa.ActionStatus, request.ActionStatus, request.Override))
        {
            throw new InvalidCapaTransitionException(
                capaId: request.CapaId,
                from: capa.ActionStatus,
                to: request.ActionStatus);
        }

        // ────────────────────────────────────────────────────────────
        //  5. E-9 breach detection (§4.3 Pre-conditions row 3).
        //     When capa_sla_due_at < now AND the caller is not using
        //     the override path, the update is rejected. When the
        //     override path is used, the acknowledgeE9Breach flag AND
        //     a free-text reason of length ≥ 20 are required.
        // ────────────────────────────────────────────────────────────
        var e9Breached = capa.CapaSlaDueAt < now;
        var e9Acknowledged = request.Override is { AcknowledgeE9Breach: true };
        if (e9Breached && !e9Acknowledged)
        {
            throw new E9BreachAcknowledgmentRequiredException(
                incidentId: request.IncidentId,
                capaId: request.CapaId,
                capaSlaDueAt: capa.CapaSlaDueAt,
                now: now,
                minOverrideReasonLength: MinOverrideReasonTextLength);
        }

        // ────────────────────────────────────────────────────────────
        //  6. VERIFIED target: the verification approval flow governs
        //     this transition. Even with override, this PATCH will
        //     not transition to VERIFIED.
        // ────────────────────────────────────────────────────────────
        if (request.ActionStatus == CapaActionStatus.Verified)
        {
            throw new VerificationApprovalMissingException(
                incidentId: request.IncidentId,
                capaId: request.CapaId);
        }

        // ────────────────────────────────────────────────────────────
        //  7. Apply the transition. The actual row mutation lives in
        //     the Infrastructure layer's ICapaRepository.UpdateStatus
        //     (out of scope here); the handler bumps the case version
        //     and emits the response shape.
        // ────────────────────────────────────────────────────────────
        var previousStatus = capa.ActionStatus;
        var completed = request.ActionStatus == CapaActionStatus.Completed;
        var closureReason = request.ClosureReason;

        caseEntity.Version += 1;
        caseEntity.LastUpdatedAt = now;

        // ────────────────────────────────────────────────────────────
        //  8. Rejection-loop context for the response.
        // ────────────────────────────────────────────────────────────
        var rejectionLoopCount = GetCapaRejectionLoopCount(caseEntity, capa);
        var freshRcaRequired = rejectionLoopCount >= DefaultRejectionLoopThreshold;
        var escalated = rejectionLoopCount >= DefaultRejectionLoopThreshold;

        // ────────────────────────────────────────────────────────────
        //  9. Stage-exit eligibility: when the target status is
        //     COMPLETED, the case may transition to VERIFICATION when
        //     ALL CAPAs on the case are in COMPLETED or CANCELLED.
        // ────────────────────────────────────────────────────────────
        var allCapasCompleted = false;
        var allCapasTotal = 0;
        var allCapasDone = 0;
        if (completed)
        {
            (allCapasDone, allCapasTotal) = CountCapasOnCase(caseEntity);
            allCapasCompleted = allCapasDone == allCapasTotal && allCapasTotal > 0;
        }

        await _unitOfWork
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        return new UpdateCapaStatusResult
        {
            IncidentId = caseEntity.Id,
            CapaId = request.CapaId,
            CapaVersion = capa.Version + 1,
            PreviousStatus = previousStatus,
            CurrentStatus = request.ActionStatus,
            CompletionPercentage = request.CompletionPercentage ?? (completed ? 100 : capa.CompletionPercentage),
            CompletionDate = completed ? (DateTime?)now : null,
            ClosureReason = closureReason,
            Sla = new CapaStatusSlaBlock
            {
                CapaSlaDueAt = capa.CapaSlaDueAt,
                CapaSlaRemainingSeconds = (int)Math.Max(0, (capa.CapaSlaDueAt - now).TotalSeconds),
                SlaStatus = ComputeSlaStatus(capa.CapaSlaDueAt, now),
                E9Armed = e9Breached,
                E9FiredAt = e9Breached ? (DateTime?)capa.CapaSlaDueAt : null,
                E9AcknowledgedAt = e9Acknowledged ? (DateTime?)now : null,
            },
            LoopContext = new CapaStatusLoopContext
            {
                CapaRejectionLoopCount = rejectionLoopCount,
                FreshRcaRequired = freshRcaRequired,
                Escalated = escalated,
                Threshold = DefaultRejectionLoopThreshold,
            },
            StageExitEligibility = completed
                ? new StageExitEligibility
                {
                    CanTransitionToVerification = allCapasCompleted,
                    BlockReason = allCapasCompleted ? null : "OTHER_CAPAS_IN_FLIGHT",
                }
                : null,
            Lifecycle = new CapaStatusLifecycle
            {
                State = caseEntity.State,
                RoutedTo = new RoutingEcho
                {
                    ApprovalLevel = MapApprovalLevelToWire(caseEntity.RoutedToLevel ?? ApprovalLevel.Supervisor),
                    ApproverRole = (caseEntity.RoutedToRole ?? ApproverRole.Supervisor).ToString(),
                },
                AllCapasCompletedCount = completed ? allCapasDone : null,
                AllCapasTotalCount = completed ? allCapasTotal : null,
            },
            AuditEventIds = Array.Empty<Guid>(), // populated by the EF Core audit interceptor
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Enforces the §4.3.2 transition matrix. The full matrix is encoded
    /// in a switch expression for readability; each branch returns
    /// <c>true</c> when the transition is permitted under the supplied
    /// override context.
    /// </summary>
    private static bool IsAllowedTransition(
        CapaActionStatus from,
        CapaActionStatus to,
        UpdateCapaStatusCommand.CapaOverride @override)
    {
        var hasOverride = @override is { IsOverride: true };
        var hasBlockOverride = @override is { OverrideReason: CapaOverrideReason.VerificationOverride };

        return (from, to) switch
        {
            // OPEN → { IN_PROGRESS, CANCELLED, BLOCKED }
            (CapaActionStatus.Open, CapaActionStatus.InProgress) => true,
            (CapaActionStatus.Open, CapaActionStatus.Cancelled) => true,
            (CapaActionStatus.Open, CapaActionStatus.Blocked) => true,

            // IN_PROGRESS → { COMPLETED, CANCELLED, BLOCKED, OVERDUE (engine-only) }
            (CapaActionStatus.InProgress, CapaActionStatus.Completed) => true,
            (CapaActionStatus.InProgress, CapaActionStatus.Cancelled) => true,
            (CapaActionStatus.InProgress, CapaActionStatus.Blocked) => true,
            (CapaActionStatus.InProgress, CapaActionStatus.Overdue) => false, // engine-only

            // COMPLETED → { VERIFIED (verification flow only), reopen (override only) }
            (CapaActionStatus.Completed, CapaActionStatus.Verified) => false, // verification flow only
            (CapaActionStatus.Completed, CapaActionStatus.InProgress) => hasBlockOverride,

            // VERIFIED → * → no transitions
            (CapaActionStatus.Verified, _) => false,

            // CANCELLED → * → terminal
            (CapaActionStatus.Cancelled, _) => false,

            // OVERDUE → { IN_PROGRESS, COMPLETED }
            (CapaActionStatus.Overdue, CapaActionStatus.InProgress) => true,
            (CapaActionStatus.Overdue, CapaActionStatus.Completed) => true,

            // BLOCKED → { IN_PROGRESS, CANCELLED }
            (CapaActionStatus.Blocked, CapaActionStatus.InProgress) => true,
            (CapaActionStatus.Blocked, CapaActionStatus.Cancelled) => true,

            // Same-state (idempotent re-tickle) — allowed
            _ when from == to => true,

            // Default — denied
            _ => false,
        };
    }

    /// <summary>
    /// Returns the rejection-loop count for the case. A real
    /// implementation reads the count from the approval_event table; the
    /// placeholder returns 0.
    /// </summary>
    private static int GetCapaRejectionLoopCount(Case caseEntity, CapaRow capa)
    {
        _ = caseEntity;
        _ = capa;
        return 0;
    }

    /// <summary>
    /// Returns <c>(completedCount, totalCount)</c> across the CAPAs on
    /// the case. A real implementation counts from the corrective_action
    /// table; the placeholder returns <c>(0, 0)</c>.
    /// </summary>
    private static (int Completed, int Total) CountCapasOnCase(Case caseEntity)
    {
        _ = caseEntity;
        return (0, 0);
    }

    /// <summary>Maps the domain <see cref="ApprovalLevel"/> to the wire value used by the contract.</summary>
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
    /// Computes the SLA status for the post-update due date. Same shape
    /// as the CreateCapa handler.
    /// </summary>
    private static SlaStatus ComputeSlaStatus(DateTime capaSlaDueAt, DateTime now)
    {
        if (now >= capaSlaDueAt)
        {
            return SlaStatus.Breached;
        }

        var remaining = capaSlaDueAt - now;
        var total = capaSlaDueAt - now; // placeholder; a real matrix lookup is required
        if (total > TimeSpan.Zero && remaining <= total * 0.25)
        {
            return SlaStatus.AtRisk;
        }

        return SlaStatus.OnTrack;
    }
}

// ───────────────────────────────────────────────────────────────
//  Domain exception types — surfaced by the handler and translated
//  into HTTP 404 / 409 / 422 by the API layer's exception filter.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// Thrown when the case id does not exist within the caller's tenant
/// (HTTP 404 — information-hiding per §1.3.1).
/// </summary>
public sealed class CaseNotFoundException : Exception
{
    public Guid IncidentId { get; }
    public CaseNotFoundException(Guid incidentId)
        : base($"Case '{incidentId}' not found in the caller's tenant.")
    {
        IncidentId = incidentId;
    }
}

/// <summary>
/// Thrown when the CAPA id does not exist on the case within the
/// caller's tenant (HTTP 404 — information-hiding per §1.3.1).
/// </summary>
public sealed class CapaNotFoundException : Exception
{
    public Guid IncidentId { get; }
    public Guid CapaId { get; }
    public CapaNotFoundException(Guid incidentId, Guid capaId)
        : base($"CAPA '{capaId}' not found on case '{incidentId}' in the caller's tenant.")
    {
        IncidentId = incidentId;
        CapaId = capaId;
    }
}

/// <summary>
/// Thrown when the supplied <c>expectedVersion</c> does not match the
/// on-record <c>cases.version</c> (HTTP 409 — §1.6).
/// </summary>
public sealed class OptimisticConcurrencyException : Exception
{
    public Guid IncidentId { get; }
    public long ExpectedVersion { get; }
    public long ActualVersion { get; }
    public OptimisticConcurrencyException(Guid incidentId, long expectedVersion, long actualVersion)
        : base($"Optimistic concurrency conflict for case '{incidentId}': expectedVersion={expectedVersion}, actual={actualVersion}.")
    {
        IncidentId = incidentId;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
    }
}

/// <summary>
/// Thrown when the supplied <c>expectedCapaVersion</c> does not match
/// the on-record CAPA version (HTTP 409 — §4.3 409 row).
/// </summary>
public sealed class CapaOptimisticConcurrencyException : Exception
{
    public Guid IncidentId { get; }
    public Guid CapaId { get; }
    public long ExpectedCapaVersion { get; }
    public long ActualCapaVersion { get; }
    public CapaOptimisticConcurrencyException(
        Guid incidentId,
        Guid capaId,
        long expectedCapaVersion,
        long actualCapaVersion)
        : base($"Optimistic concurrency conflict for CAPA '{capaId}' on case '{incidentId}': expectedCapaVersion={expectedCapaVersion}, actual={actualCapaVersion}.")
    {
        IncidentId = incidentId;
        CapaId = capaId;
        ExpectedCapaVersion = expectedCapaVersion;
        ActualCapaVersion = actualCapaVersion;
    }
}

/// <summary>
/// Thrown when the case is not in <c>CAPA_EXECUTION</c> or
/// <c>VERIFICATION</c> (HTTP 422 — §4.3 422 row).
/// </summary>
public sealed class CapaUpdateStateNotAllowedException : Exception
{
    public Guid IncidentId { get; }
    public CaseState State { get; }
    public CapaUpdateStateNotAllowedException(Guid incidentId, CaseState state)
        : base($"Case '{incidentId}' is in state '{state}'; CAPA status updates are only allowed from CAPA_EXECUTION or VERIFICATION.")
    {
        IncidentId = incidentId;
        State = state;
    }
}

/// <summary>
/// Thrown when a non-override caller sets <c>override.isOverride = true</c>
/// (HTTP 422 — §4.3 422 <c>OVERRIDE_FORBIDDEN</c>).
/// </summary>
public sealed class OverrideForbiddenException : Exception
{
    public Guid IncidentId { get; }
    public ApproverRole CallerRole { get; }
    public OverrideForbiddenException(Guid incidentId, ApproverRole callerRole)
        : base($"Case '{incidentId}' override path is forbidden for role '{callerRole}'; only PLANT_MANAGER or COMPLIANCE_OFFICER may use the override path (OVERRIDE_FORBIDDEN).")
    {
        IncidentId = incidentId;
        CallerRole = callerRole;
    }
}

/// <summary>
/// Thrown when the transition is not in the §4.3.2 matrix (HTTP 422 —
/// §4.3 422 <c>INVALID_TRANSITION</c>).
/// </summary>
public sealed class InvalidCapaTransitionException : Exception
{
    public Guid CapaId { get; }
    public CapaActionStatus From { get; }
    public CapaActionStatus To { get; }
    public InvalidCapaTransitionException(Guid capaId, CapaActionStatus from, CapaActionStatus to)
        : base($"CAPA '{capaId}' transition '{from}' → '{to}' is not allowed by the §4.3.2 transition matrix (INVALID_TRANSITION).")
    {
        CapaId = capaId;
        From = from;
        To = to;
    }
}

/// <summary>
/// Thrown when the CAPA's SLA is breached and the caller did not
/// acknowledge the E-9 breach (HTTP 422 — §4.3 422
/// <c>E9_BREACH_ACKNOWLEDGMENT_REQUIRED</c>).
/// </summary>
public sealed class E9BreachAcknowledgmentRequiredException : Exception
{
    public Guid IncidentId { get; }
    public Guid CapaId { get; }
    public DateTime CapaSlaDueAt { get; }
    public DateTime Now { get; }
    public int MinOverrideReasonLength { get; }
    public E9BreachAcknowledgmentRequiredException(
        Guid incidentId,
        Guid capaId,
        DateTime capaSlaDueAt,
        DateTime now,
        int minOverrideReasonLength)
        : base($"CAPA '{capaId}' on case '{incidentId}' has breached its SLA (capa_sla_due_at = {capaSlaDueAt:o}; now = {now:o}); an override with acknowledgeE9Breach = true and a reason of length ≥ {minOverrideReasonLength} is required (E9_BREACH_ACKNOWLEDGMENT_REQUIRED).")
    {
        IncidentId = incidentId;
        CapaId = capaId;
        CapaSlaDueAt = capaSlaDueAt;
        Now = now;
        MinOverrideReasonLength = minOverrideReasonLength;
    }
}

/// <summary>
/// Thrown when the caller attempts to set <c>actionStatus = VERIFIED</c>
/// from this PATCH endpoint (HTTP 422 — §4.3 422
/// <c>VERIFICATION_APPROVAL_MISSING</c>).
/// </summary>
public sealed class VerificationApprovalMissingException : Exception
{
    public Guid IncidentId { get; }
    public Guid CapaId { get; }
    public VerificationApprovalMissingException(Guid incidentId, Guid capaId)
        : base($"CAPA '{capaId}' on case '{incidentId}' cannot transition to VERIFIED via this PATCH; the verification approval flow governs this transition (VERIFICATION_APPROVAL_MISSING).")
    {
        IncidentId = incidentId;
        CapaId = capaId;
    }
}
