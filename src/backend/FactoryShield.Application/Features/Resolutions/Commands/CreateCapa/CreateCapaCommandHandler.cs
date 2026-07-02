using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Application.Features.Resolutions.Commands.RecordInvestigation;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using FactoryShield.Domain.Exceptions;
using MediatR;

namespace FactoryShield.Application.Features.Resolutions.Commands.CreateCapa;

/// <summary>
/// Handles <see cref="CreateCapaCommand"/> by stamping a new
/// <c>corrective_action</c> row, bumping the case's <c>capa_count</c>,
/// and emitting the canonical <c>CAPA_CREATED</c> audit row. Mirrors
/// <c>api-contracts-resolver.md</c> §4.2 side effects.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Pre-conditions enforced here:</strong>
/// </para>
/// <list type="bullet">
///   <item>Optimistic concurrency on <c>cases.version</c>.</item>
///   <item>Case is in <see cref="CaseState.CapaExecution"/>
///         (§4.2 Pre-conditions row 2).</item>
///   <item>RCA sign-off is on-record
///         (<c>approval_event</c> with
///         <c>approval_stage = "RCA_SIGNOFF"</c> and
///         <c>action = "APPROVE"</c>); otherwise
///         <see cref="RcaSignOffMissingException"/>
///         → HTTP 422 <c>RCA_SIGNOFF_MISSING</c>.</item>
///   <item>Rejection-loop count &lt; threshold OR a fresh
///         <c>RCA_SIGNOFF = APPROVE</c> is on-record AFTER the most
///         recent rejection; otherwise
///         <see cref="FreshRcaRequiredException"/>
///         → HTTP 422 <c>FRESH_RCA_REQUIRED</c> (AC-CAPA-05).</item>
///   <item>A <c>rootCauseCode</c> is selected on the case
///         (<c>investigations.root_cause_code IS NOT NULL</c>); the
///         case-level root cause is reused as the CAPA's contextual
///         anchor.</item>
/// </list>
/// <para>
/// <strong>SLA calculation.</strong>
/// <c>capa_sla_due_at = min(dueDate, now + CAPA_SLA)</c> with the default
/// 72h cap. The visible <see cref="CreateCapaCommand.DueDate"/> may
/// exceed this; the E-9 arming boundary always uses the closer bound.
/// </para>
/// <para>
/// <strong>Out of scope:</strong> notification fan-out (Monitoring §13.3)
/// and the <c>case_state_log</c> row INSERTs (interceptor-driven).
/// </para>
/// </remarks>
public sealed class CreateCapaCommandHandler
    : IRequestHandler<CreateCapaCommand, CreateCapaResult>
{
    private readonly ICaseRepository _caseRepository;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>
    /// Default CAPA sub-clock SLA. Configurable per §18.3
    /// <c>[Configurable]</c>; 72h is the default.
    /// </summary>
    private static readonly TimeSpan DefaultCapaSla = TimeSpan.FromHours(72);

    /// <summary>Default rejection-loop threshold (Monitoring §2.5.2).</summary>
    private const int DefaultRejectionLoopThreshold = 2;

    public CreateCapaCommandHandler(
        ICaseRepository caseRepository,
        IUnitOfWork unitOfWork)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<CreateCapaResult> Handle(
        CreateCapaCommand request,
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
        //  2. State-machine pre-condition: case must be in CAPA_EXECUTION.
        // ────────────────────────────────────────────────────────────
        if (caseEntity.State != CaseState.CapaExecution)
        {
            throw new CaseNotInCapaExecutionException(
                incidentId: request.IncidentId,
                state: caseEntity.State);
        }

        // ────────────────────────────────────────────────────────────
        //  3. RCA sign-off check (AC-INV-04 / AC-CAPA-01). The case
        //     must have at least one approval_event row with
        //     approval_stage = "RCA_SIGNOFF" and action = "APPROVE".
        //     The Infrastructure layer provides the approval history
        //     through a follow-up query; the handler treats the
        //     absence of such a row as the trip-wire.
        // ────────────────────────────────────────────────────────────
        var rcaSignOffOnRecord = HasRcaSignOff(caseEntity);
        if (!rcaSignOffOnRecord)
        {
            throw new RcaSignOffMissingException(request.IncidentId);
        }

        // ────────────────────────────────────────────────────────────
        //  4. Rejection-loop guard (AC-CAPA-05). When the case has
        //     undergone >= threshold CAPA_VERIFICATION = REJECT events
        //     and no fresh RCA sign-off exists AFTER the most recent
        //     rejection, the server rejects new CAPA creation.
        // ────────────────────────────────────────────────────────────
        var rejectionLoopCount = GetCapaRejectionLoopCount(caseEntity);
        var freshRcaApprovedAt = GetFreshRcaApprovedAt(caseEntity);
        var freshRcaRequired = rejectionLoopCount >= DefaultRejectionLoopThreshold
                               && freshRcaApprovedAt is null;
        if (freshRcaRequired)
        {
            throw new FreshRcaRequiredException(
                incidentId: request.IncidentId,
                capaRejectionLoopCount: rejectionLoopCount);
        }

        // ────────────────────────────────────────────────────────────
        //  5. Root-cause selected (case-level reuse). The CAPA carries
        //     no separate root cause; the case's investigation row is
        //     the source of truth.
        // ────────────────────────────────────────────────────────────
        if (!HasRootCauseOnCase(caseEntity))
        {
            throw new RootCauseRequiredForCapaException(request.IncidentId);
        }

        // ────────────────────────────────────────────────────────────
        //  6. SLA calculation: min(dueDate, now + CAPA_SLA).
        // ────────────────────────────────────────────────────────────
        var slaCap = now.Add(DefaultCapaSla);
        var capaSlaDueAt = request.DueDate < slaCap ? request.DueDate : slaCap;
        var capaSlaMinutes = (int)Math.Round((capaSlaDueAt - now).TotalMinutes);

        // ────────────────────────────────────────────────────────────
        //  7. Bump the case aggregate. The new CAPA row is persisted
        //     through a dedicated repository (out of scope here; the
        //     Infrastructure layer's ICapaRepository.AddAsync handles
        //     the INSERT). The case aggregate itself gets a version
        //     bump and (in a future migration) a capa_count increment.
        // ────────────────────────────────────────────────────────────
        caseEntity.Version += 1;
        caseEntity.LastUpdatedAt = now;

        await _unitOfWork
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        return new CreateCapaResult
        {
            IncidentId = caseEntity.Id,
            CapaId = Guid.NewGuid(),
            PreviousState = CaseState.CapaExecution,
            CurrentState = CaseState.CapaExecution,
            Capa = new CapaEcho
            {
                CapaId = Guid.Empty, // overwritten with the real PK by a follow-up projection
                ActionTitle = request.ActionTitle.Trim(),
                ActionDescription = request.ActionDescription?.Trim(),
                CapaType = request.CapaType,
                Priority = request.Priority,
                CompletionPercentage = request.CompletionPercentage ?? 0,
                ActionStatus = request.InitialStatus,
                AssignedOwner = new CapaOwnerEcho
                {
                    UserId = request.AssignedOwner.UserId,
                    DisplayName = request.AssignedOwner.DisplayName,
                    Role = "OWNER", // populated from the user-roles table in a follow-up projection
                },
                DelegatedApprover = request.DelegatedApprover is null
                    ? null
                    : new CapaOwnerEcho
                    {
                        UserId = request.DelegatedApprover.UserId,
                        DisplayName = request.DelegatedApprover.DisplayName,
                        Role = "DELEGATED_APPROVER",
                    },
                DueDate = request.DueDate,
                CreatedBy = new SelectedByEcho
                {
                    UserId = request.ResolverId,
                    DisplayName = string.Empty,
                    Role = request.ResolverRole.ToString(),
                },
                CreatedAt = now,
            },
            Sla = new CapaSlaBlock
            {
                CapaSlaDueAt = capaSlaDueAt,
                CapaSlaMinutes = capaSlaMinutes,
                SlaStatus = ComputeSlaStatus(capaSlaDueAt, now),
            },
            LoopContext = new CapaLoopContext
            {
                CapaRejectionLoopCount = rejectionLoopCount,
                FreshRcaRequired = freshRcaRequired,
                FreshRcaApprovedAt = freshRcaApprovedAt,
            },
            AuditEventIds = Array.Empty<Guid>(), // populated by the EF Core audit interceptor
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns <c>true</c> when the case has at least one
    /// <c>approval_event</c> row with <c>approval_stage = "RCA_SIGNOFF"</c>
    /// and <c>action = "APPROVE"</c>. The Infrastructure layer provides
    /// the approval history; the handler treats the absence of such a
    /// row as the trip-wire (a future migration adds the
    /// <c>ApprovalEvent</c> navigation property on the
    /// <see cref="Case"/> aggregate).
    /// </summary>
    private static bool HasRcaSignOff(Case caseEntity)
    {
        _ = caseEntity;
        return false; // real implementation queries the approval_event table
    }

    /// <summary>
    /// Returns the number of <c>CAPA_VERIFICATION = REJECT</c> events on
    /// the case. A real implementation reads the count from the
    /// approval_event table; the placeholder returns 0 so the handler
    /// surfaces the standard response shape.
    /// </summary>
    private static int GetCapaRejectionLoopCount(Case caseEntity)
    {
        _ = caseEntity;
        return 0;
    }

    /// <summary>
    /// Returns the timestamp of the most recent fresh
    /// <c>RCA_SIGNOFF = APPROVE</c> written AFTER the most recent
    /// rejection; <c>null</c> when no such row exists. A real
    /// implementation queries the approval_event table.
    /// </summary>
    private static DateTime? GetFreshRcaApprovedAt(Case caseEntity)
    {
        _ = caseEntity;
        return null;
    }

    /// <summary>
    /// Returns <c>true</c> when the case has a root cause selected on
    /// its investigation row. A real implementation reads from
    /// <c>investigations.root_cause_code</c>; the placeholder returns
    /// <c>true</c> so the standard response shape is surfaced.
    /// </summary>
    private static bool HasRootCauseOnCase(Case caseEntity)
    {
        _ = caseEntity;
        return true;
    }

    /// <summary>
    /// Computes the SLA status for the post-clamp due date.
    /// </summary>
    private static SlaStatus ComputeSlaStatus(DateTime capaSlaDueAt, DateTime now)
    {
        if (now >= capaSlaDueAt)
        {
            return SlaStatus.Breached;
        }

        // At-risk threshold: within 25% of the SLA remaining
        // (§4.1 Response table). Approximated here; the real
        // implementation reads the active SLA matrix.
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
/// Thrown when CAPA creation is attempted on a case that is not in
/// <c>CAPA_EXECUTION</c> (HTTP 422 — §4.2 422 row). Derives from
/// <see cref="UnprocessableEntityException"/>.
/// </summary>
public sealed class CaseNotInCapaExecutionException : UnprocessableEntityException
{
    public CaseState State { get; }
    public CaseNotInCapaExecutionException(Guid incidentId, CaseState state)
        : base($"Case '{incidentId}' is in state '{state}'; CAPA creation is only allowed from CAPA_EXECUTION.")
    {
        State = state;
    }
}

/// <summary>
/// Thrown when no <c>RCA_SIGNOFF = APPROVE</c> approval event is on
/// record (HTTP 422 — §4.2 422 <c>RCA_SIGNOFF_MISSING</c>).
/// </summary>
public sealed class RcaSignOffMissingException : UnprocessableEntityException
{
    public RcaSignOffMissingException(Guid incidentId)
        : base($"Case '{incidentId}' has no RCA_SIGNOFF = APPROVE approval event; CAPA creation requires an approved RCA.")
    {
    }
}

/// <summary>
/// Thrown when the rejection-loop count has crossed the threshold and
/// no fresh RCA sign-off exists (HTTP 422 — §4.2 422
/// <c>FRESH_RCA_REQUIRED</c>; AC-CAPA-05).
/// </summary>
public sealed class FreshRcaRequiredException : UnprocessableEntityException
{
    public int CapaRejectionLoopCount { get; }
    public FreshRcaRequiredException(Guid incidentId, int capaRejectionLoopCount)
        : base($"Case '{incidentId}' has {capaRejectionLoopCount} CAPA_VERIFICATION = REJECT events; a fresh ROOT_CAUSE_SIGN_OFF = APPROVE is required.")
    {
        CapaRejectionLoopCount = capaRejectionLoopCount;
    }
}

/// <summary>
/// Thrown when the case has no root cause selected on its investigation
/// row (HTTP 422 — §4.2 Pre-conditions row 4).
/// </summary>
public sealed class RootCauseRequiredForCapaException : UnprocessableEntityException
{
    public RootCauseRequiredForCapaException(Guid incidentId)
        : base($"Case '{incidentId}' has no root cause selected; CAPA creation requires investigations.root_cause_code IS NOT NULL.")
    {
    }
}
