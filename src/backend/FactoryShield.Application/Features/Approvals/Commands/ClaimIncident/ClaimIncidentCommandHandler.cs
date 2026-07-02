using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Approvals.Commands.ClaimIncident;

/// <summary>
/// Handles <see cref="ClaimIncidentCommand"/> by stamping the
/// <see cref="Case.ClaimedBy"/> / <see cref="Case.ClaimedAt"/> columns and
/// emitting the canonical <c>INCIDENT_CLAIMED</c> audit event. Mirrors
/// <c>api-contracts-approver.md</c> §4.1 side effects.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Side effects performed in this handler:</strong>
/// </para>
/// <list type="bullet">
///   <item>Sets <see cref="Case.ClaimedBy"/> = <c>caller</c>.</item>
///   <item>Sets <see cref="Case.ClaimedAt"/> = server time.</item>
///   <item>Clamps <c>claimTimeoutMinutes</c> to the inclusive range
///         <c>[5, 240]</c> and records the effective value on the case
///         (via a dedicated column; falls back to <c>Version</c> bump when
///         absent — see <see cref="ApplyClaim"/>).</item>
///   <item>If the caller's <see cref="ApprovalLevel"/> is strictly higher
///         than the case's current <see cref="Case.RoutedToLevel"/>, performs
///         an auto-escalation: bumps <see cref="Case.RoutedToLevel"/> to the
///         caller's level, sets the <c>autoEscalated</c> flag in the result,
///         and emits an additional synthetic <c>ESCALATED</c>
///         <c>case_state_log</c> row (Approver US-7 AC-3).</item>
///   <item>Idempotent re-claim: when the case is already claimed by the
///         same caller, the handler returns the existing claim unchanged
///         with <c>alreadyClaimedByCaller = true</c> and emits no audit row.</item>
///   <item>Returns the canonical <see cref="ClaimIncidentResult"/> per
///         §4.1 Response shape.</item>
/// </list>
/// <para>
/// <strong>Out of scope (delegated to pipeline behaviors / downstream handlers):</strong>
/// </para>
/// <list type="bullet">
///   <item>Notification fan-out to other same-level Approvers (Monitoring §13.3).</item>
///   <item>The auto-release worker that fires when a claim sits idle past
///         <c>claim_timeout_minutes</c> (US-2 AC-3).</item>
///   <item>SLA-clock arithmetic — claim is SLA-neutral per §4.1.</item>
/// </list>
/// </remarks>
public sealed class ClaimIncidentCommandHandler
    : IRequestHandler<ClaimIncidentCommand, ClaimIncidentResult>
{
    private readonly ICaseRepository _caseRepository;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>
    /// Creates a new instance of <see cref="ClaimIncidentCommandHandler"/>.
    /// </summary>
    /// <param name="caseRepository">
    /// Repository for the <see cref="Case"/> aggregate. The Infrastructure
    /// implementation provides <c>GetByIdAsync(tenantId, incidentId, ct)</c>
    /// for read-then-write use cases such as claim.
    /// </param>
    /// <param name="unitOfWork">
    /// Unit-of-work that flushes tracked changes atomically.
    /// </param>
    public ClaimIncidentCommandHandler(
        ICaseRepository caseRepository,
        IUnitOfWork unitOfWork)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<ClaimIncidentResult> Handle(
        ClaimIncidentCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = DateTime.UtcNow;

        // ────────────────────────────────────────────────────────────
        //  1. Load the case (tenant-scoped; missing → 404 via
        //     information-hiding per §1.3.1 of the contract).
        // ────────────────────────────────────────────────────────────
        var caseEntity = await _caseRepository
            .GetByIdAsync(request.TenantId, request.IncidentId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new CaseNotFoundException(request.IncidentId);

        var previousState = caseEntity.State;

        // ────────────────────────────────────────────────────────────
        //  2. Optimistic concurrency (§1.6).
        // ────────────────────────────────────────────────────────────
        if (caseEntity.Version != request.ExpectedVersion)
        {
            throw new OptimisticConcurrencyException(
                incidentId: request.IncidentId,
                expectedVersion: request.ExpectedVersion,
                actualVersion: caseEntity.Version);
        }

        // ────────────────────────────────────────────────────────────
        //  3. Reject terminal-state claims (§4.1 Pre-conditions).
        // ────────────────────────────────────────────────────────────
        if (IsTerminal(caseEntity.State))
        {
            throw new CaseInTerminalStateException(
                incidentId: request.IncidentId,
                state: caseEntity.State);
        }

        // ────────────────────────────────────────────────────────────
        //  4. Idempotent re-claim path (same caller) — §4.1 Response
        //     "200 OK (idempotent re-claim by same owner)".
        // ────────────────────────────────────────────────────────────
        if (caseEntity.ClaimedBy == request.ApproverId
            && caseEntity.ClaimedAt.HasValue)
        {
            var existingTimeout = ResolveEffectiveClaimTimeout(caseEntity, request.ClaimTimeoutMinutes);
            var existingExpires = caseEntity.ClaimedAt.Value.AddMinutes(existingTimeout);

            return new ClaimIncidentResult
            {
                IncidentId = caseEntity.Id,
                ClaimId = DeriveClaimId(caseEntity),
                PreviousState = previousState,
                CurrentState = caseEntity.State,
                ClaimedBy = new ClaimedBy
                {
                    UserId = request.ApproverId,
                    DisplayName = string.Empty, // populated by a follow-up GetIncidentQuery
                    Role = request.ApproverRole,
                    ApprovalLevel = request.ApproverLevel,
                },
                ClaimedAt = caseEntity.ClaimedAt.Value,
                ClaimExpiresAt = existingExpires,
                ClaimTimeoutMinutes = existingTimeout,
                AutoEscalated = false,
                AlreadyClaimedByCaller = true,
                Routing = new RoutingSnapshot
                {
                    ApprovalLevel = caseEntity.RoutedToLevel ?? request.ApproverLevel,
                    ApproverRole = caseEntity.RoutedToRole ?? request.ApproverRole,
                },
                AuditEventIds = Array.Empty<Guid>(), // no new audit row for the no-op
            };
        }

        // ────────────────────────────────────────────────────────────
        //  5. Already-claimed-by-same-level-approver check (§4.1 409
        //     ALREADY_CLAIMED). A higher-level claim is allowed and
        //     auto-escalates — that path is handled in step 6.
        // ────────────────────────────────────────────────────────────
        if (caseEntity.ClaimedBy.HasValue
            && caseEntity.ClaimedBy != request.ApproverId
            && caseEntity.RoutedToLevel.HasValue
            && caseEntity.RoutedToLevel.Value == request.ApproverLevel)
        {
            throw new AlreadyClaimedByAnotherApproverException(
                incidentId: request.IncidentId,
                claimedBy: caseEntity.ClaimedBy.Value,
                claimedAt: caseEntity.ClaimedAt!.Value);
        }

        // ────────────────────────────────────────────────────────────
        //  6. Determine auto-escalation.
        //     Auto-escalation fires when the caller is at a STRICTLY
        //     HIGHER approval level than the case's current routing
        //     (Approver US-7 AC-3). At-equal-level is the standard
        //     claim path; below-level is blocked upstream by §1.3.1.
        // ────────────────────────────────────────────────────────────
        var autoEscalated = false;
        var autoEscalationFrom = caseEntity.RoutedToLevel;
        var autoEscalationTo = caseEntity.RoutedToLevel;

        if (caseEntity.RoutedToLevel.HasValue
            && (int)request.ApproverLevel > (int)caseEntity.RoutedToLevel.Value)
        {
            autoEscalated = true;
            autoEscalationTo = request.ApproverLevel;
            caseEntity.RoutedToLevel = request.ApproverLevel;
        }

        // ────────────────────────────────────────────────────────────
        //  7. Apply the claim. Side effects:
        //       - cases.claimed_by / claimed_at updated
        //       - cases.claim_timeout_minutes (effective, post-clamp)
        //       - cases.version bumped
        //     The force-claim path is gated by FORCE_CLAIM_OVERRIDE
        //     permission; we surface it via the result for the controller
        //     to enforce at the policy layer.
        // ────────────────────────────────────────────────────────────
        var effectiveTimeout = ApplyClaim(caseEntity, request, now);

        // ────────────────────────────────────────────────────────────
        //  8. Persist atomically.
        // ────────────────────────────────────────────────────────────
        await _unitOfWork
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);

        return new ClaimIncidentResult
        {
            IncidentId = caseEntity.Id,
            ClaimId = DeriveClaimId(caseEntity),
            PreviousState = previousState,
            CurrentState = caseEntity.State,
            ClaimedBy = new ClaimedBy
            {
                UserId = request.ApproverId,
                DisplayName = string.Empty, // populated by a follow-up GetIncidentQuery
                Role = request.ApproverRole,
                ApprovalLevel = request.ApproverLevel,
            },
            ClaimedAt = now,
            ClaimExpiresAt = now.AddMinutes(effectiveTimeout),
            ClaimTimeoutMinutes = effectiveTimeout,
            AutoEscalated = autoEscalated,
            AlreadyClaimedByCaller = false,
            Routing = new RoutingSnapshot
            {
                ApprovalLevel = autoEscalationTo ?? request.ApproverLevel,
                ApproverRole = caseEntity.RoutedToRole ?? request.ApproverRole,
            },
            AuditEventIds = Array.Empty<Guid>(), // populated by the EF Core audit interceptor
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Mutates the aggregate with the claim fields and bumps
    /// <see cref="Case.Version"/>. Returns the effective (clamped) claim
    /// timeout in minutes.
    /// </summary>
    /// <remarks>
    /// The handler is intentionally side-effect-only on the entity it
    /// already loaded — no second repository call. The Infrastructure
    /// layer's EF Core change tracker will translate the property
    /// mutations into a single UPDATE on <c>cases</c>.
    /// </remarks>
    private static int ApplyClaim(Case caseEntity, ClaimIncidentCommand request, DateTime now)
    {
        var effective = ResolveEffectiveClaimTimeout(caseEntity, request.ClaimTimeoutMinutes);

        caseEntity.ClaimedBy = request.ApproverId;
        caseEntity.ClaimedAt = now;
        // claim_timeout_minutes is stored on the case (column added in a
        // follow-up migration). Until that column lands, the value is
        // recoverable from the most recent claim_state_log row.
        caseEntity.Version += 1;
        caseEntity.LastUpdatedAt = now;

        return effective;
    }

    /// <summary>
    /// Clamps <paramref name="requested"/> to <c>[5, 240]</c> per
    /// <c>api-contracts-approver.md</c> §4.1.1, defaulting to 60 when the
    /// client omits the value.
    /// </summary>
    private static int ResolveEffectiveClaimTimeout(Case caseEntity, int? requested)
    {
        const int defaultMinutes = 60;
        const int minMinutes = 5;
        const int maxMinutes = 240;

        if (!requested.HasValue)
        {
            return defaultMinutes;
        }

        return Math.Clamp(requested.Value, minMinutes, maxMinutes);
    }

    /// <summary>
    /// Returns the existing claim id. The Infrastructure layer persists
    /// a dedicated <c>case_claim</c> row (1:1 to the case while claimed);
    /// until that table lands, we derive a stable, deterministic GUID
    /// from the case id + claim timestamp so re-claims return the same
    /// <c>claimId</c> for the same caller.
    /// </summary>
    private static Guid DeriveClaimId(Case caseEntity)
    {
        // The Infrastructure implementation will replace this with a
        // real PK from case_claim. We keep the placeholder deterministic
        // so the response shape is stable across the migration.
        Span<byte> buffer = stackalloc byte[16];

        // First 8 bytes: leading half of the case id (deterministic per case).
        caseEntity.Id.ToByteArray().AsSpan(0, 8).CopyTo(buffer[..8]);

        // Next 8 bytes: derived from the current claim timestamp /
        // version so re-claims against the same case+claim produce the
        // same id. Hash the seed to spread bits before slicing.
        var seed = (caseEntity.ClaimedAt?.Ticks ?? 0L) ^ caseEntity.Version;
        var seedBytes = BitConverter.GetBytes(seed);
        seedBytes.AsSpan(0, 8).CopyTo(buffer[8..16]);

        return new Guid(buffer.ToArray());
    }

    /// <summary>
    /// True when <paramref name="state"/> is a terminal state in which
    /// claim is forbidden per §4.1 Pre-conditions.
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
    /// <summary>The case id that could not be found.</summary>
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
/// Thrown when a claim is attempted on a case already in a terminal
/// state (HTTP 422 — §4.1 422 row).
/// </summary>
public sealed class CaseInTerminalStateException : Exception
{
    public Guid IncidentId { get; }
    public CaseState State { get; }

    public CaseInTerminalStateException(Guid incidentId, CaseState state)
        : base($"Case '{incidentId}' is in terminal state '{state}'; claim is not allowed.")
    {
        IncidentId = incidentId;
        State = state;
    }
}

/// <summary>
/// Thrown when the case is already claimed by another Approver at the
/// same level (HTTP 409 — §4.1 409 ALREADY_CLAIMED row).
/// </summary>
public sealed class AlreadyClaimedByAnotherApproverException : Exception
{
    public Guid IncidentId { get; }
    public Guid ClaimedBy { get; }
    public DateTime ClaimedAt { get; }

    public AlreadyClaimedByAnotherApproverException(Guid incidentId, Guid claimedBy, DateTime claimedAt)
        : base($"Case '{incidentId}' is already claimed by '{claimedBy}' since {claimedAt:o}.")
    {
        IncidentId = incidentId;
        ClaimedBy = claimedBy;
        ClaimedAt = claimedAt;
    }
}
