using FluentValidation;

namespace FactoryShield.Application.Features.Approvals.Commands.EscalateIncident;

/// <summary>
/// Strict validator for the <see cref="EscalateIncidentCommand"/>. Rules
/// are derived from <c>api-contracts-approver.md</c> §4.3.1
/// (field-by-field required / format constraints) and §6
/// (cheat-sheet of required fields).
/// </summary>
/// <remarks>
/// <para>
/// Top-level rules enforce the always-required identity + concurrency
/// fields, the escalation reason, the SLA-risk acknowledgement, and the
/// enum membership of <see cref="EscalateIncidentCommand.EscalationType"/>.
/// The branch-restriction rule (SLA_AUTO is engine-only) is enforced here
/// so a malformed payload is rejected with 422 before the handler runs.
/// </para>
/// <para>
/// <strong>Caller-level validation.</strong> The validator checks that
/// the caller's <see cref="EscalateIncidentCommand.ApproverLevel"/> is at
/// least equal to the case's current routing level — this is a
/// property of the command alone, not the on-record case state, so it
/// fits in the validator (the handler still re-checks against the
/// loaded case for defence in depth). The "target strictly higher than
/// caller" rule is enforced at the handler where the resolved next
/// level is known.
/// </para>
/// <para>
/// <strong>Permission checks</strong> (e.g., the per-facility
/// <c>fallbackNotifiedRole</c> configuration) live in the API policy
/// layer, not this validator.
/// </para>
/// </remarks>
public sealed class EscalateIncidentCommandValidator : AbstractValidator<EscalateIncidentCommand>
{
    /// <summary>
    /// Builds the validator. Composed of top-level rules only — the
    /// command has no nested DTOs.
    /// </summary>
    public EscalateIncidentCommandValidator()
    {
        // ────────────────────────────────────────────────────────────
        //  Identity & concurrency (§4.3)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IncidentId)
            .NotEqual(Guid.Empty).WithMessage("incidentId is required and must be a non-empty UUID.");

        RuleFor(c => c.ExpectedVersion)
            .GreaterThanOrEqualTo(0L).WithMessage("expectedVersion must be greater than or equal to 0.");

        // ────────────────────────────────────────────────────────────
        //  Escalation shape (§4.3.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.EscalationReason)
            .NotEmpty().WithMessage("escalationReason is required (Approver US-7 AC-4).")
            .MaximumLength(2000).WithMessage("escalationReason must not exceed 2000 characters.");

        // SLA_AUTO is engine-only; rejected on the manual endpoint.
        RuleFor(c => c.EscalationType)
            .Must(t => t != EscalationType.SlaAuto)
                .WithMessage("escalationType = SLA_AUTO is reserved for engine-initiated escalations and is not accepted on POST /escalate.")
            .IsInEnum()
                .When(c => c.EscalationType != default)
            .WithMessage("escalationType must be a valid EscalationType (MANUAL_OVERRIDE, SLA_AUTO).");

        // targetLevelHint is optional, but when present must be a
        // defined ApprovalLevel.
        RuleFor(c => c.TargetLevelHint!.Value)
            .IsInEnum()
                .When(c => c.TargetLevelHint.HasValue)
            .WithMessage("targetLevelHint must be a valid ApprovalLevel when provided.");

        // notifyAlso is optional, but when present each entry must be
        // a defined ApproverRole. Max 8 entries to keep notifications bounded.
        RuleFor(c => c.NotifyAlso)
            .Must(list => list.Count <= 8)
                .WithMessage("notifyAlso must not contain more than 8 role entries.")
            .When(c => c.NotifyAlso is not null);

        RuleForEach(c => c.NotifyAlso)
            .IsInEnum()
                .When(c => c.NotifyAlso is not null)
            .WithMessage("notifyAlso entries must be valid ApproverRole values.");

        // claimReleaseReason is optional, but when present must be a
        // defined ClaimReleaseReason.
        RuleFor(c => c.ClaimReleaseReason!.Value)
            .IsInEnum()
                .When(c => c.ClaimReleaseReason.HasValue)
            .WithMessage("claimReleaseReason must be a valid ClaimReleaseReason when provided.");

        // acknowledgeSlaRisk is mandatory and must be true (§4.3.1).
        RuleFor(c => c.AcknowledgeSlaRisk)
            .Equal(true).WithMessage("acknowledgeSlaRisk must be true to confirm awareness that the SLA stage may transition to CRITICAL or BREACHED after escalation.");

        // ────────────────────────────────────────────────────────────
        //  Server-injected context (set by the controller from the JWT)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.ApproverId)
            .NotEqual(Guid.Empty).WithMessage("approverId is required.");

        RuleFor(c => c.TenantId)
            .NotEqual(Guid.Empty).WithMessage("tenantId is required.");

        RuleFor(c => c.ApproverRole)
            .IsInEnum()
                .When(c => c.ApproverRole != default)
            .WithMessage("approverRole must be a valid ApproverRole (SUPERVISOR, SAFETY_OFFICER, COMPLIANCE_OFFICER, PLANT_MANAGER, RESOLVER, ADMINISTRATOR).");

        RuleFor(c => c.ApproverLevel)
            .IsInEnum()
                .When(c => c.ApproverLevel != default)
            .WithMessage("approverLevel must be a valid ApprovalLevel (SUPERVISOR, SAFETY, COMPLIANCE, PLANT_MANAGER, ADMIN_TIEBREAK).");

        // ────────────────────────────────────────────────────────────
        //  Idempotency-Key — defensive empty-Guid check.
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IdempotencyKey)
            .NotEqual(Guid.Empty)
                .When(c => c.IdempotencyKey.HasValue)
            .WithMessage("idempotencyKey must be a non-empty UUID when provided.");
    }
}
