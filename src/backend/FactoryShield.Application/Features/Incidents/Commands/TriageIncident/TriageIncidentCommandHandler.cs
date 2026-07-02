using System.Text.Json;
using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using FactoryShield.Domain.Exceptions;
using MediatR;

namespace FactoryShield.Application.Features.Incidents.Commands.TriageIncident;

/// <summary>
/// Handles <see cref="TriageIncidentCommand"/> by applying the
/// supervisor's initial triage pass: server-side validation of the
/// reclassification envelope, optional RMG context / business-impact
/// upsert, auto-claim side effect, the SUBMITTED → TRIAGED state
/// transition (or TRIAGED → ASSIGNED when routing requests
/// direct assignment), and — within the same transactional commit —
/// the E-8 Financial Escalation audit emission when the estimated
/// loss crosses the configured threshold.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Pre-conditions enforced here:</strong>
/// </para>
/// <list type="bullet">
///   <item>Optimistic concurrency on <c>cases.version</c>
///         → HTTP 409.</item>
///   <item>Case is not in a terminal state
///         (<c>CLOSED</c>, <c>REJECTED</c>, <c>WITHDRAWN</c>).</item>
///   <item>Case is currently in <see cref="CaseState.Submitted"/>
///         (the only valid source state for triage).</item>
///   <item><c>category.previousValue</c> and
///         <c>severity.previousValue</c> match the on-record values
///         (Approver Epic 2 §US-6, AC §4.2.1) — otherwise the call
///         races another supervisor and is rejected with HTTP 422.</item>
///   <item>When <c>routing.assignDirectly = true</c>,
///         <c>routing.assignedResolverId</c> must be a non-empty
///         GUID.</item>
/// </list>
/// <para>
/// <strong>Auto-claim.</strong> Mirrors the
/// <c>DecideIncidentCommandHandler</c> policy: if the case is
/// unclaimed and <c>claimIncident = true</c>, the case is claimed by
/// the calling supervisor. Takeover from a different claim holder is
/// allowed in Phase 1; a <c>CLAIM_TAKEN_OVER</c> audit row is
/// written so the takeover is traceable.
/// </para>
/// <para>
/// <strong>E-8 audit emission.</strong>
/// When <c>businessImpact.estimatedLossUsd &gt;= 3_572m</c> after the
/// upsert, a single <c>case_state_log</c> row is appended with
/// <c>reason_code = "FINANCIAL_ESCALATION_FIRED"</c> and a JSONB
/// metadata payload that carries the threshold, the observed value,
/// and the rule wire constant <c>"E-8"</c>. The row INSERT is atomic
/// with the case-level write (NFR-REL-01) — both go through the
/// single <see cref="IUnitOfWork.SaveChangesAsync"/> call below.
/// </para>
/// </remarks>
public sealed class TriageIncidentCommandHandler
    : IRequestHandler<TriageIncidentCommand, Unit>
{
    private readonly ICaseRepository _caseRepository;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>
    /// E-8 financial-escalation threshold in USD. Configurable per
    /// §18.3 <c>[Configurable]</c>; 3,572 USD (~PKR 1,000,000) is the
    /// default per Monitoring &amp; Governance Spec §7.3 (NFR-PI-04).
    /// </summary>
    private const decimal FinancialEscalationThresholdUsd = 3_572m;

    public TriageIncidentCommandHandler(
        ICaseRepository caseRepository,
        IUnitOfWork unitOfWork)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<Unit> Handle(
        TriageIncidentCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = DateTime.UtcNow;

        // ────────────────────────────────────────────────────────────
        //  1. Load (tracked) + concurrency + terminal-state +
        //     state-precondition checks.
        // ────────────────────────────────────────────────────────────
        var caseEntity = await _caseRepository
            .GetByIdForUpdateAsync(request.TenantId, request.IncidentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new CaseNotFoundException(request.IncidentId);

        if (caseEntity.Version != request.ExpectedVersion)
        {
            throw new OptimisticConcurrencyException(
                request.IncidentId, request.ExpectedVersion, caseEntity.Version);
        }

        if (IsTerminal(caseEntity.State))
        {
            throw new CaseInTerminalStateException(request.IncidentId, caseEntity.State);
        }

        if (caseEntity.State != CaseState.Submitted)
        {
            // Only SUBMITTED is a valid source state for triage. Triaged →
            // Re-triaged is rejected here; the Approver Epic 2 §US-6
            // reclassification path is a separate command.
            throw new InvalidStateTransitionException(
                request.IncidentId, caseEntity.State, CaseState.Submitted);
        }

        // ────────────────────────────────────────────────────────────
        //  2. Reclassification validation (server side, against
        //     cases.category / cases.severity). Approver Epic 2
        //     §US-6 AC.
        // ────────────────────────────────────────────────────────────
        if (!EqualityComparer<IncidentCategory>.Default.Equals(
                request.Category.PreviousValue, caseEntity.Category))
        {
            throw new ReclassificationMismatchException(
                request.IncidentId,
                field: "category.previousValue",
                expected: caseEntity.Category,
                actual: request.Category.PreviousValue);
        }

        if (!EqualityComparer<Severity>.Default.Equals(
                request.Severity.PreviousValue, caseEntity.Severity))
        {
            throw new ReclassificationMismatchException(
                request.IncidentId,
                field: "severity.previousValue",
                expected: caseEntity.Severity,
                actual: request.Severity.PreviousValue);
        }

        // ────────────────────────────────────────────────────────────
        //  3. Auto-claim side effect. When the case is unclaimed AND
        //     the caller asked for claimIncident = true, stamp the
        //     claim inline. When the case is claimed by someone ELSE
        //     AND the caller did not pass claimIncident = true, reject
        //     with 422 so a stale view does not silently overwrite.
        //     Takeover (caller passes claimIncident = true while a
        //     different user holds the claim) is permitted and audited.
        // ────────────────────────────────────────────────────────────
        var claimTakenOver = false;
        if (caseEntity.ClaimedBy is null && request.ClaimIncident)
        {
            caseEntity.ClaimedBy = request.SupervisorId;
            caseEntity.ClaimedAt = now;
        }
        else if (caseEntity.ClaimedBy is not null
                 && caseEntity.ClaimedBy != request.SupervisorId
                 && !request.ClaimIncident)
        {
            throw new DecisionRequiresClaimException(
                request.IncidentId, caseEntity.ClaimedBy!.Value);
        }
        else if (caseEntity.ClaimedBy is not null
                 && caseEntity.ClaimedBy != request.SupervisorId
                 && request.ClaimIncident)
        {
            // Takeover: the caller is asserting authority (e.g., they
            // outrank the current claim holder). Allow, stamp, and
            // emit an audit row below so the takeover is traceable.
            var previousClaimer = caseEntity.ClaimedBy;
            caseEntity.ClaimedBy = request.SupervisorId;
            caseEntity.ClaimedAt = now;
            claimTakenOver = true;

            var takeoverMeta = JsonSerializer.Serialize(new ClaimTakeoverMetadata(
                PreviousClaimedBy: previousClaimer!.Value,
                NewClaimedBy: request.SupervisorId,
                EventSubtype: "CLAIM_TAKEN_OVER"));

            await _caseRepository.AppendStateLogAsync(
                caseId: caseEntity.Id,
                fromState: caseEntity.State,
                toState: caseEntity.State,
                actorId: request.SupervisorId,
                reasonCode: "CLAIM_TAKEN_OVER",
                metadataJson: takeoverMeta,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // ────────────────────────────────────────────────────────────
        //  4. Reclassification / mutation. The new category and
        //     severity replace the on-record values; SLA recompute
        //     happens in a future SLA-matrix pipeline behavior.
        // ────────────────────────────────────────────────────────────
        caseEntity.Category = request.Category.Value;
        caseEntity.Severity = request.Severity.Value;
        caseEntity.TriagedAt = now;

        // ────────────────────────────────────────────────────────────
        //  5. Optional 1:1 child upserts (RMG context, business
        //     impact). Both rows are owned by the Case aggregate so
        //     EF tracks them automatically when we assign the
        //     navigation property.
        // ────────────────────────────────────────────────────────────
        if (request.RmgContext is not null)
        {
            if (caseEntity.RmgContext is null)
            {
                caseEntity.RmgContext = new RmgContext
                {
                    Id = Guid.NewGuid(),
                    CaseId = caseEntity.Id,
                    BuyerName = request.RmgContext.BuyerName,
                    StyleNumber = request.RmgContext.StyleNumber,
                    ProductionOrderId = request.RmgContext.ProductionOrderId,
                    SubCategory = request.RmgContext.SubCategory,
                    Department = request.RmgContext.Department,
                    LineId = request.RmgContext.LineId,
                    Source = request.RmgContext.Source,
                    ConfidenceScore = request.RmgContext.ConfidenceScore,
                    PopulatedAt = now,
                    PopulatedBy = request.SupervisorId,
                };
            }
            else
            {
                caseEntity.RmgContext.BuyerName = request.RmgContext.BuyerName;
                caseEntity.RmgContext.StyleNumber = request.RmgContext.StyleNumber;
                caseEntity.RmgContext.ProductionOrderId = request.RmgContext.ProductionOrderId;
                caseEntity.RmgContext.SubCategory = request.RmgContext.SubCategory;
                caseEntity.RmgContext.Department = request.RmgContext.Department;
                caseEntity.RmgContext.LineId = request.RmgContext.LineId;
                caseEntity.RmgContext.Source = request.RmgContext.Source;
                caseEntity.RmgContext.ConfidenceScore = request.RmgContext.ConfidenceScore;
                caseEntity.RmgContext.PopulatedAt = now;
                caseEntity.RmgContext.PopulatedBy = request.SupervisorId;
            }
        }

        if (request.BusinessImpact is not null)
        {
            if (caseEntity.BusinessImpact is null)
            {
                caseEntity.BusinessImpact = new BusinessImpact
                {
                    Id = Guid.NewGuid(),
                    CaseId = caseEntity.Id,
                    AffectedQuantity = request.BusinessImpact.AffectedQuantity,
                    UnitOfMeasure = request.BusinessImpact.UnitOfMeasure,
                    EstimatedLossUsd = request.BusinessImpact.EstimatedLossUsd,
                    CurrencyNative = request.BusinessImpact.CurrencyNative,
                    LossNativeAmount = request.BusinessImpact.LossNativeAmount,
                    FxRateSnapshot = request.BusinessImpact.FxRateSnapshot,
                    FxRateSnapshotAt = request.BusinessImpact.FxRateSnapshotAt,
                    Confidence = request.BusinessImpact.Confidence,
                    Notes = request.BusinessImpact.Notes,
                    EstimationStage = EstimationStage.TriageInitial,
                    EstimatedBy = request.SupervisorId,
                    EstimatedAt = now,
                };
            }
            else
            {
                caseEntity.BusinessImpact.AffectedQuantity = request.BusinessImpact.AffectedQuantity;
                caseEntity.BusinessImpact.UnitOfMeasure = request.BusinessImpact.UnitOfMeasure;
                caseEntity.BusinessImpact.EstimatedLossUsd = request.BusinessImpact.EstimatedLossUsd;
                caseEntity.BusinessImpact.CurrencyNative = request.BusinessImpact.CurrencyNative;
                caseEntity.BusinessImpact.LossNativeAmount = request.BusinessImpact.LossNativeAmount;
                caseEntity.BusinessImpact.FxRateSnapshot = request.BusinessImpact.FxRateSnapshot;
                caseEntity.BusinessImpact.FxRateSnapshotAt = request.BusinessImpact.FxRateSnapshotAt;
                caseEntity.BusinessImpact.Confidence = request.BusinessImpact.Confidence;
                caseEntity.BusinessImpact.Notes = request.BusinessImpact.Notes;
                caseEntity.BusinessImpact.EstimationStage = EstimationStage.TriageInitial;
                caseEntity.BusinessImpact.EstimatedBy = request.SupervisorId;
                caseEntity.BusinessImpact.EstimatedAt = now;
            }
        }

        // ────────────────────────────────────────────────────────────
        //  6. Routing decision. Validate AssignDirectly requires an
        //     AssignedResolverId; then either transition straight to
        //     ASSIGNED (when AssignDirectly) or to TRIAGED (and let a
        //     follow-up DecideIncident/AssignIncident call route it).
        // ────────────────────────────────────────────────────────────
        var routedDirectly = request.Routing?.AssignDirectly == true;
        if (routedDirectly && request.Routing!.AssignedResolverId is null)
        {
            throw new InvalidRoutingDecisionException(
                request.IncidentId,
                "routing.assignDirectly = true requires routing.assignedResolverId.");
        }

        if (routedDirectly)
        {
            caseEntity.State = CaseState.Assigned;
            caseEntity.AssignedAt = now;
            // Default the routing target to the supervisor band; a
            // future routing-policy service may override this.
            caseEntity.RoutedToLevel = ApprovalLevel.Supervisor;
            caseEntity.RoutedToRole = ApproverRole.Supervisor;
        }
        else
        {
            caseEntity.State = CaseState.Triaged;
        }

        caseEntity.LastUpdatedAt = now;
        caseEntity.Version += 1;

        // ────────────────────────────────────────────────────────────
        //  7. E-8 Financial Escalation fire-check. When the on-record
        //     estimated loss crosses the threshold, append a single
        //     case_state_log row in the SAME SaveChangesAsync call so
        //     the emission is atomic with the triage write.
        // ────────────────────────────────────────────────────────────
        var estimatedLoss = caseEntity.BusinessImpact?.EstimatedLossUsd;
        if (estimatedLoss is decimal loss && loss >= FinancialEscalationThresholdUsd)
        {
            var metadata = JsonSerializer.Serialize(new FinancialEscalationMetadata(
                EventSubtype: "FINANCIAL_ESCALATION_FIRED",
                RuleId: EscalationRuleWireNames.E8,
                ThresholdUsd: FinancialEscalationThresholdUsd,
                EstimatedLossUsd: loss,
                TenantId: request.TenantId));

            await _caseRepository.AppendStateLogAsync(
                caseId: caseEntity.Id,
                fromState: caseEntity.State,
                toState: caseEntity.State,
                actorId: null,                                   // system-emitted
                reasonCode: "FINANCIAL_ESCALATION_FIRED",
                metadataJson: metadata,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        // ────────────────────────────────────────────────────────────
        //  8. Persist atomically. The audit row (E-8 and / or the
        //     takeover row) and the case-level writes all commit in a
        //     single transaction (NFR-REL-01).
        // ────────────────────────────────────────────────────────────
        await _unitOfWork
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        _ = claimTakenOver;     // reserved for a future handler-result DTO; kept for code-flow readability.
        return Unit.Value;
    }

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// True when <paramref name="state"/> is terminal and no further
    /// mutation may be applied.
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
//  Metadata payload records (System.Text.Json source-generated POCOs).
//  Declared at namespace scope so JSON serialisation produces clean
//  camelCase keys without reflection metadata noise.
// ───────────────────────────────────────────────────────────────

/// <summary>
/// JSON payload written to <c>case_state_log.metadata_json</c> when
/// rule E-8 (Financial Escalation) fires. Captures the threshold,
/// observed loss, and the rule wire constant verbatim.
/// </summary>
internal sealed record FinancialEscalationMetadata(
    string EventSubtype,
    string RuleId,
    decimal ThresholdUsd,
    decimal EstimatedLossUsd,
    Guid TenantId);

/// <summary>
/// JSON payload written to <c>case_state_log.metadata_json</c> when
/// a triage call takes over a case previously claimed by another
/// supervisor. Both user ids are captured for the audit trail.
/// </summary>
internal sealed record ClaimTakeoverMetadata(
    Guid PreviousClaimedBy,
    Guid NewClaimedBy,
    string EventSubtype);

// ───────────────────────────────────────────────────────────────
//  Domain exception types — surfaced by the handler and translated
//  into HTTP 404 / 409 / 422 by the API layer's exception filter.
//  Local declarations keep the grep-namespace convention established
//  in CreateCapaCommandHandler / DecideIncidentCommandHandler; each
//  derives from a FactoryShield.Domain.Exceptions base so the
//  GlobalExceptionMiddleware switch renders the correct status.
// ───────────────────────────────────────────────────────────────

/// <summary>Thrown when the case id does not exist within the caller's tenant (HTTP 404).</summary>
public sealed class CaseNotFoundException : NotFoundException
{
    public CaseNotFoundException(Guid incidentId)
        : base("Case", incidentId)
    {
    }
}

/// <summary>Thrown when the supplied expectedVersion does not match cases.version (HTTP 409).</summary>
public sealed class OptimisticConcurrencyException
    : FactoryShield.Domain.Exceptions.OptimisticConcurrencyException
{
    public OptimisticConcurrencyException(Guid incidentId, long expectedVersion, long actualVersion)
        : base(incidentId, expectedVersion, actualVersion)
    {
    }
}

/// <summary>Thrown when a mutation is attempted on a case in a terminal state (HTTP 422).</summary>
public sealed class CaseInTerminalStateException : UnprocessableEntityException
{
    public CaseState State { get; }
    public CaseInTerminalStateException(Guid incidentId, CaseState state)
        : base($"Case '{incidentId}' is in terminal state '{state}'; no further mutation is allowed.")
    {
        State = state;
    }
}

/// <summary>Thrown when category.previousValue / severity.previousValue does not match the on-record value (HTTP 422).</summary>
public sealed class ReclassificationMismatchException : UnprocessableEntityException
{
    public Guid IncidentId { get; }
    public string Field { get; }
    public object Expected { get; }
    public object Actual { get; }
    public ReclassificationMismatchException(Guid incidentId, string field, object expected, object actual)
        : base($"Reclassification mismatch for case '{incidentId}' on {field}: expected '{expected}', got '{actual}'.")
    {
        IncidentId = incidentId;
        Field = field;
        Expected = expected;
        Actual = actual;
    }
}

/// <summary>Thrown when the source state does not permit the requested transition (HTTP 422).</summary>
public sealed class InvalidStateTransitionException : UnprocessableEntityException
{
    /// <summary>Surrogate primary key of the case.</summary>
    public Guid IncidentId { get; }

    public CaseState CurrentState { get; }
    public CaseState ExpectedState { get; }

    public InvalidStateTransitionException(Guid incidentId, CaseState currentState, CaseState expectedState)
        : base($"Case '{incidentId}' is in state '{currentState}'; this operation requires '{expectedState}'.")
    {
        IncidentId = incidentId;
        CurrentState = currentState;
        ExpectedState = expectedState;
    }
}

/// <summary>Thrown when the case is claimed by another user and the caller did not request auto-claim (HTTP 422).</summary>
public sealed class DecisionRequiresClaimException : UnprocessableEntityException
{
    public Guid ClaimedBy { get; }
    public DecisionRequiresClaimException(Guid incidentId, Guid claimedBy)
        : base($"Case '{incidentId}' is currently claimed by '{claimedBy}'; set claimIncident = true to take over or release the existing claim first.")
    {
        ClaimedBy = claimedBy;
    }
}

/// <summary>Thrown when an invalid routing decision is supplied (HTTP 422).</summary>
public sealed class InvalidRoutingDecisionException : UnprocessableEntityException
{
    public InvalidRoutingDecisionException(Guid incidentId, string reason)
        : base($"Invalid routing decision for case '{incidentId}': {reason}")
    {
    }
}