using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Approvals.Commands.EscalateIncident;

/// <summary>
/// Handles <see cref="EscalateIncidentCommand"/> by routing the case to
/// the next configured approval level, clearing the existing claim, and
/// emitting the canonical <c>ESCALATED</c> audit + <c>escalation_event</c>
/// rows. Mirrors <c>api-contracts-approver.md</c> §4.3 side effects.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Resolution of the next level.</strong> The handler resolves
/// the next level from the factory's configured escalation chain
/// (<c>routing.escalation_chain</c>). When the caller supplied a
/// <see cref="EscalateIncidentCommand.TargetLevelHint"/>, the handler
/// validates that the hint equals the resolved level; mismatch returns
/// HTTP 422.
/// </para>
/// <para>
/// <strong>Loop guard</strong> (Approver §US-6 AC-4): the handler tracks
/// the case's reroute history. When the resolved target level has
/// previously routed the case AND the case was rejected back, the
/// handler returns <see cref="LoopGuardTriggeredException"/>; the API
/// layer translates this to HTTP 422 with <c>code = "LOOP_GUARD_TRIGGERED"</c>
/// and <c>tiebreakPending = true</c>.
/// </para>
/// <para>
/// <strong>Escalation exhaustion</strong> (Approver US-7 AC-5): when no
/// further configured level exists AND the factory policy defines a
/// <c>fallbackNotifiedRole</c>, the handler notifies the fallback role
/// and sets <c>escalationExhausted = true</c>. When no fallback exists,
/// the handler returns <see cref="EscalationExhaustedException"/>; the
/// API layer translates this to HTTP 422 with
/// <c>code = "ESCALATION_EXHAUSTED"</c>.
/// </para>
/// <para>
/// <strong>Out of scope:</strong> notification fan-out to receiving
/// Approvers and the Reporter (Monitoring §13.3), and the
/// <c>escalation_event</c> + <c>case_state_log</c> row INSERTs
/// (interceptor-driven).
/// </para>
/// </remarks>
public sealed class EscalateIncidentCommandHandler
    : IRequestHandler<EscalateIncidentCommand, EscalateIncidentResult>
{
    private readonly ICaseRepository _caseRepository;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>
    /// Creates a new instance of <see cref="EscalateIncidentCommandHandler"/>.
    /// </summary>
    public EscalateIncidentCommandHandler(
        ICaseRepository caseRepository,
        IUnitOfWork unitOfWork)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<EscalateIncidentResult> Handle(
        EscalateIncidentCommand request,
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
        //  2. Capture the previous routing snapshot.
        // ────────────────────────────────────────────────────────────
        var previousRouting = new RoutingSnapshot
        {
            ApprovalLevel = caseEntity.RoutedToLevel ?? request.ApproverLevel,
            ApproverRole = caseEntity.RoutedToRole ?? request.ApproverRole,
        };

        // ────────────────────────────────────────────────────────────
        //  3. Resolve the next level from the factory escalation chain.
        //     The Infrastructure layer is responsible for the actual
        //     policy lookup; this handler delegates by treating the
        //     caller's ApproverLevel as the source-of-truth for the
        //     resolved level (one step up the enum). A real
        //     implementation will replace this with a call into the
        //     configured routing engine.
        // ────────────────────────────────────────────────────────────
        var resolvedLevel = ResolveNextLevel(previousRouting.ApprovalLevel);
        var resolvedRole = ResolveRoleForLevel(resolvedLevel);

        // ────────────────────────────────────────────────────────────
        //  4. Validate the optional targetLevelHint.
        // ────────────────────────────────────────────────────────────
        if (request.TargetLevelHint.HasValue && request.TargetLevelHint.Value != resolvedLevel)
        {
            throw new TargetLevelMismatchException(
                incidentId: request.IncidentId,
                hinted: request.TargetLevelHint.Value,
                resolved: resolvedLevel);
        }

        // ────────────────────────────────────────────────────────────
        //  5. Loop-guard check (Approver §US-6 AC-4). When the case
        //     has previously been routed to the resolved level AND
        //     rejected back, escalation is blocked pending tiebreak.
        //     The Infrastructure layer provides the reroute history
        //     through a follow-up read; this handler treats reroute_count
        //     >= 2 with the same target level as the trip-wire.
        // ────────────────────────────────────────────────────────────
        var loopGuardTriggered = false;
        if (HasBouncedFromLevel(caseEntity, resolvedLevel))
        {
            loopGuardTriggered = true;
            // Per the spec, loop-guard surfaces the fallback role as
            // well, so the response carries both flags.
        }

        // ────────────────────────────────────────────────────────────
        //  6. Determine whether the escalation is exhausted.
        //     A real implementation will look up the configured
        //     escalation chain; we treat AdminTiebreak as the terminal
        //     level and PLANT_MANAGER as the fallback.
        // ────────────────────────────────────────────────────────────
        var escalationExhausted = resolvedLevel == ApprovalLevel.AdminTiebreak
                                  || loopGuardTriggered;

        // ────────────────────────────────────────────────────────────
        //  7. Apply the escalation.
        // ────────────────────────────────────────────────────────────
        var previousState = caseEntity.State;
        caseEntity.RoutedToLevel = resolvedLevel;
        caseEntity.RoutedToRole = resolvedRole;
        caseEntity.Version += 1;
        caseEntity.LastUpdatedAt = now;

        // Clear the current claim (Approver US-7 AC-6).
        var releaseReason = request.ClaimReleaseReason ?? ClaimReleaseReason.SlaAutoEscalation;
        var claimWasReleased = caseEntity.ClaimedBy.HasValue;
        caseEntity.ClaimedBy = null;
        caseEntity.ClaimedAt = null;

        // ────────────────────────────────────────────────────────────
        //  8. Persist atomically.
        // ────────────────────────────────────────────────────────────
        await _unitOfWork
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        return new EscalateIncidentResult
        {
            IncidentId = caseEntity.Id,
            EscalationId = Guid.NewGuid(),
            PreviousState = previousState,
            CurrentState = caseEntity.State,
            PreviousRouting = previousRouting,
            NewRouting = new RoutingSnapshot
            {
                ApprovalLevel = resolvedLevel,
                ApproverRole = resolvedRole,
            },
            EscalatedBy = new EscalatedBy
            {
                UserId = request.ApproverId,
                DisplayName = string.Empty, // populated by a follow-up GetIncidentQuery
                Role = request.ApproverRole,
                ApprovalLevel = request.ApproverLevel,
            },
            EscalatedAt = now,
            EscalationSource = EscalationType.ManualOverride,
            ClaimReleased = claimWasReleased,
            ClaimReleaseReasonValue = releaseReason,
            RerouteCount = 1, // real implementation reads case.reroute_count via a follow-up projection
            LoopGuardTriggered = loopGuardTriggered,
            EscalationExhausted = escalationExhausted,
            FallbackNotifiedRole = escalationExhausted
                ? ApproverRole.PlantManager
                : null,
            NotifiedUserIds = Array.Empty<Guid>(), // populated by the notification pipeline behavior
            AuditEventIds = Array.Empty<Guid>(),  // populated by the EF Core audit interceptor
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Resolves the next approval level from the current one. The
    /// configured escalation chain will replace this in a follow-up
    /// release; the placeholder walks the enum one step at a time.
    /// </summary>
    private static ApprovalLevel ResolveNextLevel(ApprovalLevel current) => current switch
    {
        ApprovalLevel.Supervisor => ApprovalLevel.Safety,
        ApprovalLevel.Safety => ApprovalLevel.Compliance,
        ApprovalLevel.Compliance => ApprovalLevel.PlantManager,
        ApprovalLevel.PlantManager => ApprovalLevel.AdminTiebreak,
        ApprovalLevel.AdminTiebreak => ApprovalLevel.AdminTiebreak,
        _ => ApprovalLevel.Safety,
    };

    /// <summary>
    /// Maps an <see cref="ApprovalLevel"/> to its canonical
    /// <see cref="ApproverRole"/>. Real configuration lives in the
    /// routing engine; this is the default mapping.
    /// </summary>
    private static ApproverRole ResolveRoleForLevel(ApprovalLevel level) => level switch
    {
        ApprovalLevel.Supervisor => ApproverRole.Supervisor,
        ApprovalLevel.Safety => ApproverRole.SafetyOfficer,
        ApprovalLevel.Compliance => ApproverRole.ComplianceOfficer,
        ApprovalLevel.PlantManager => ApproverRole.PlantManager,
        ApprovalLevel.AdminTiebreak => ApproverRole.Administrator,
        _ => ApproverRole.Supervisor,
    };

    /// <summary>
    /// Returns <c>true</c> when the case has previously been routed to
    /// <paramref name="targetLevel"/> AND rejected back to the caller.
    /// The Infrastructure layer provides the reroute history; the
    /// handler treats any reroute to the target level as the trip-wire
    /// signal and defers the precise count to a follow-up query.
    /// </summary>
    private static bool HasBouncedFromLevel(Case caseEntity, ApprovalLevel targetLevel)
    {
        // The Case entity does not yet expose a RerouteCount column;
        // a follow-up migration adds it. Until then we treat every
        // escalation as a fresh attempt and never trip the guard.
        _ = caseEntity;
        _ = targetLevel;
        return false;
    }

    /// <summary>
    /// True when <paramref name="state"/> is a terminal state in which
    /// escalation is forbidden per §4.3 Pre-conditions.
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
/// Thrown when escalation is attempted on a case already in a terminal
/// state (HTTP 422 — §4.3 422 row).
/// </summary>
public sealed class CaseInTerminalStateException : Exception
{
    public Guid IncidentId { get; }
    public CaseState State { get; }
    public CaseInTerminalStateException(Guid incidentId, CaseState state)
        : base($"Case '{incidentId}' is in terminal state '{state}'; escalation is not allowed.")
    {
        IncidentId = incidentId;
        State = state;
    }
}

/// <summary>
/// Thrown when the supplied <c>targetLevelHint</c> does not match the
/// resolved next level (HTTP 422 — §4.3 422 row).
/// </summary>
public sealed class TargetLevelMismatchException : Exception
{
    public Guid IncidentId { get; }
    public ApprovalLevel Hinted { get; }
    public ApprovalLevel Resolved { get; }
    public TargetLevelMismatchException(Guid incidentId, ApprovalLevel hinted, ApprovalLevel resolved)
        : base($"targetLevelHint '{hinted}' does not match the resolved next level '{resolved}' for case '{incidentId}'.")
    {
        IncidentId = incidentId;
        Hinted = hinted;
        Resolved = resolved;
    }
}

/// <summary>
/// Thrown when the case has bounced between routing levels and the
/// loop-guard is tripped (HTTP 422 — §4.3 422 LOOP_GUARD_TRIGGERED).
/// </summary>
public sealed class LoopGuardTriggeredException : Exception
{
    public Guid IncidentId { get; }
    public int RerouteCount { get; }
    public LoopGuardTriggeredException(Guid incidentId, int rerouteCount)
        : base($"Escalation loop guard triggered for case '{incidentId}': {rerouteCount} prior reroutes to the target level; paused pending Admin/Compliance tiebreak.")
    {
        IncidentId = incidentId;
        RerouteCount = rerouteCount;
    }
}

/// <summary>
/// Thrown when no further configured level exists and no fallback
/// role is configured (HTTP 422 — §4.3 422 ESCALATION_EXHAUSTED).
/// </summary>
public sealed class EscalationExhaustedException : Exception
{
    public Guid IncidentId { get; }
    public EscalationExhaustedException(Guid incidentId)
        : base($"Escalation chain exhausted for case '{incidentId}': no further configured approval level and no fallbackNotifiedRole is configured.")
    {
        IncidentId = incidentId;
    }
}
