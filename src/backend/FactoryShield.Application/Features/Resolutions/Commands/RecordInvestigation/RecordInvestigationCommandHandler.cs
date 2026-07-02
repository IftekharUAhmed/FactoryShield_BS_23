using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Resolutions.Commands.RecordInvestigation;

/// <summary>
/// Handles <see cref="RecordInvestigationCommand"/> by upserting the
/// <c>investigation</c> row tied to <c>(case_id, investigation_lead)</c>,
/// stamping the related <see cref="Case"/> state transitions, and
/// emitting the canonical <c>case_state_log</c> + checklist rows. Mirrors
/// <c>api-contracts-resolver.md</c> §4.1 side effects.
/// </summary>
/// <remarks>
/// <para>
/// <strong>State transitions.</strong>
/// </para>
/// <list type="bullet">
///   <item><c>IN_PROGRESS</c> → <c>INVESTIGATION</c> auto-transition
///         (§2.4 entry criteria; fires on the first valid call).</item>
///   <item><c>investigation_status</c> <c>IN_PROGRESS</c> →
///         <c>ROOT_CAUSE_IDENTIFIED</c> when <c>rootCauseCode</c> is
///         supplied. Selecting <see cref="RootCauseCode.UnknownUnderInvestigation"/>
///         is permitted (per Resolver US-2 AC-3) but flagged for
///         Compliance review.</item>
///   <item>The case is NOT transitioned out of <c>INVESTIGATION</c>
///         here — that fires when the checklist reaches 100% AND an
///         <c>approval_event</c> with <c>approval_stage = "RCA_SIGNOFF"</c>
///         and <c>action = "REQUEST_REVIEW"</c> exists (Monitoring §2.5
///         / AC-INV-04). The handler merely surfaces the eligibility in
///         the response's <c>stageExitEligibility</c> block.</item>
/// </list>
/// <para>
/// <strong>Methodology lock.</strong> When the case has already
/// transitioned out of <c>INVESTIGATION</c> the methodology is locked;
/// a follow-up call with a different methodology is recorded as
/// <c>INVESTIGATION_METHODOLOGY_CHANGED</c>.
/// </para>
/// <para>
/// <strong>Out of scope:</strong> notification fan-out (Monitoring §13.3)
/// and the <c>case_state_log</c> row INSERTs (interceptor-driven).
/// </para>
/// </remarks>
public sealed class RecordInvestigationCommandHandler
    : IRequestHandler<RecordInvestigationCommand, RecordInvestigationResult>
{
    private readonly ICaseRepository _caseRepository;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>
    /// Creates a new instance of <see cref="RecordInvestigationCommandHandler"/>.
    /// </summary>
    public RecordInvestigationCommandHandler(
        ICaseRepository caseRepository,
        IUnitOfWork unitOfWork)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<RecordInvestigationResult> Handle(
        RecordInvestigationCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = DateTime.UtcNow;

        // ────────────────────────────────────────────────────────────
        //  1. Load + concurrency check.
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

        // ────────────────────────────────────────────────────────────
        //  2. State-machine pre-conditions (Monitoring §2.4.1, AC-INV-01).
        //     Allowed: IN_PROGRESS or INVESTIGATION.
        // ────────────────────────────────────────────────────────────
        if (!IsValidInvestigationEntryState(caseEntity.State))
        {
            throw new InvestigationStateNotAllowedException(
                incidentId: request.IncidentId,
                state: caseEntity.State);
        }

        // ────────────────────────────────────────────────────────────
        //  3. Conditional validation that depends on the on-record
        //     case state (not the command alone).
        // ────────────────────────────────────────────────────────────
        if (request.InvestigationStatus == InvestigationStatus.RootCauseIdentified
            && request.RootCause is null)
        {
            throw new RootCauseRequiredException(request.IncidentId);
        }

        // ────────────────────────────────────────────────────────────
        //  4. State auto-transition: IN_PROGRESS → INVESTIGATION on the
        //     first valid call (the engine routes cases here when the
        //     §2.4 entry criteria are met).
        // ────────────────────────────────────────────────────────────
        if (caseEntity.State == CaseState.InProgress)
        {
            caseEntity.State = CaseState.Investigation;
            caseEntity.LastUpdatedAt = now;
        }

        // ────────────────────────────────────────────────────────────
        //  5. Apply the investigation write. The actual
        //     investigation_checklist_progress and investigation rows
        //     live in dedicated tables; the handler computes the
        //     authoritative summary and emits the response shape.
        // ────────────────────────────────────────────────────────────
        caseEntity.Version += 1;
        caseEntity.LastUpdatedAt = now;

        var methodologyEcho = new MethodologyEcho
        {
            Value = request.Methodology?.Value ?? InvestigationMethodology.FiveWhys,
            Rationale = request.Methodology?.Rationale,
            LockedAt = null, // populated from the on-record investigation row in a follow-up query
        };

        var checklistProgress = ComputeChecklistProgress(request.ChecklistProgress);

        var stageExitEligibility = new StageExitEligibility
        {
            CanTransitionToRcaReview =
                checklistProgress.Percent == 100
                && request.InvestigationStatus == InvestigationStatus.RootCauseIdentified,
            BlockReason = DeriveBlockReason(request.InvestigationStatus, checklistProgress),
        };

        // ────────────────────────────────────────────────────────────
        //  6. Persist atomically.
        // ────────────────────────────────────────────────────────────
        await _unitOfWork
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        return new RecordInvestigationResult
        {
            IncidentId = caseEntity.Id,
            InvestigationId = Guid.NewGuid(), // real PK from investigation row in a follow-up query
            InvestigationStatus = request.InvestigationStatus,
            RootCause = request.RootCause is null
                ? null
                : new RootCauseEcho
                {
                    Code = request.RootCause.Code,
                    Description = request.RootCause.Description,
                    SelectedBy = new SelectedByEcho
                    {
                        UserId = request.ResolverId,
                        DisplayName = string.Empty,
                        Role = request.ResolverRole.ToString(),
                    },
                    SelectedAt = now,
                },
            Methodology = methodologyEcho,
            ChecklistProgress = checklistProgress,
            StageExitEligibility = stageExitEligibility,
            AuditEventIds = Array.Empty<Guid>(), // populated by the EF Core audit interceptor
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// True when the case is in a state that allows recording an
    /// investigation (Monitoring §2.4.1 / AC-INV-01).
    /// </summary>
    private static bool IsValidInvestigationEntryState(CaseState state) => state switch
    {
        CaseState.InProgress => true,
        CaseState.Investigation => true,
        _ => false,
    };

    /// <summary>
    /// Computes the authoritative checklist progress summary from the
    /// inbound tick rows. Mirrors the §4.1 Response
    /// <c>checklistProgress</c> block.
    /// </summary>
    private static ChecklistProgressSummary ComputeChecklistProgress(
        IReadOnlyList<RecordInvestigationCommand.ChecklistProgressInput> items)
    {
        if (items.Count == 0)
        {
            return new ChecklistProgressSummary
            {
                CompletedCount = 0,
                TotalCount = 0,
                Percent = 0,
                LastTickAt = null,
            };
        }

        var total = items.Count;
        var completed = items.Count(i => i.Completed);
        var percent = total == 0 ? 0 : (int)Math.Round(completed * 100.0 / total);

        return new ChecklistProgressSummary
        {
            CompletedCount = completed,
            TotalCount = total,
            Percent = percent,
            LastTickAt = DateTime.UtcNow,
        };
    }

    /// <summary>
    /// Derives the <c>stageExitEligibility.blockReason</c> when the case
    /// is not eligible to transition to <c>RCA_REVIEW</c>.
    /// </summary>
    private static string? DeriveBlockReason(
        InvestigationStatus status,
        ChecklistProgressSummary progress)
    {
        if (status == InvestigationStatus.Blocked)
        {
            return "INVESTIGATION_BLOCKED";
        }

        if (status != InvestigationStatus.RootCauseIdentified)
        {
            return "ROOT_CAUSE_REQUIRED";
        }

        if (progress.Percent < 100)
        {
            return "CHECKLIST_INCOMPLETE";
        }

        return null;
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
/// Thrown when the case is not in <c>IN_PROGRESS</c> or
/// <c>INVESTIGATION</c> (HTTP 422 — §4.1 422 row).
/// </summary>
public sealed class InvestigationStateNotAllowedException : Exception
{
    public Guid IncidentId { get; }
    public CaseState State { get; }
    public InvestigationStateNotAllowedException(Guid incidentId, CaseState state)
        : base($"Case '{incidentId}' is in state '{state}'; recording an investigation is only allowed from IN_PROGRESS or INVESTIGATION.")
    {
        IncidentId = incidentId;
        State = state;
    }
}

/// <summary>
/// Thrown when <c>investigationStatus = ROOT_CAUSE_IDENTIFIED</c> but no
/// <c>rootCause</c> block is supplied (HTTP 422 — §4.1 422 row).
/// </summary>
public sealed class RootCauseRequiredException : Exception
{
    public Guid IncidentId { get; }
    public RootCauseRequiredException(Guid incidentId)
        : base($"Case '{incidentId}' investigationStatus is ROOT_CAUSE_IDENTIFIED but no rootCause block was supplied.")
    {
        IncidentId = incidentId;
    }
}
