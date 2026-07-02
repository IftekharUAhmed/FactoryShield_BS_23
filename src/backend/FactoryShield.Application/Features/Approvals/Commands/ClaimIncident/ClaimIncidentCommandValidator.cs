using FluentValidation;

namespace FactoryShield.Application.Features.Approvals.Commands.ClaimIncident;

/// <summary>
/// Strict validator for the <see cref="ClaimIncidentCommand"/>. Rules are
/// derived from <c>api-contracts-approver.md</c> §4.1.1
/// (field-by-field required / range / format constraints) and §6
/// (cheat-sheet of required fields).
/// </summary>
/// <remarks>
/// <para>
/// Top-level rules enforce the always-required identity + concurrency
/// fields, the role / level enums, and the optional <c>claimTimeoutMinutes</c>
/// range per §4.1.1. The free-text <c>handoffHint</c> is bounded at 500
/// characters per the contract and the wire format (snake-case) is mirrored
/// in every <see cref="FluentValidation.RuleBuilder{T,TProperty}.WithMessage"/>
/// string so the resulting <c>errors[].field</c> matches the response
/// envelope from <c>api-contracts-approver.md</c> §1.4.
/// </para>
/// <para>
/// Permission checks (e.g., <c>FORCE_CLAIM_OVERRIDE</c>) and visibility
/// checks are NOT performed here — they live in the handler / a downstream
/// pipeline behavior so this validator stays a pure-shape check.
/// </para>
/// </remarks>
public sealed class ClaimIncidentCommandValidator : AbstractValidator<ClaimIncidentCommand>
{
    /// <summary>
    /// Builds the validator. Composed of top-level rules only — the
    /// command has no nested DTOs.
    /// </summary>
    public ClaimIncidentCommandValidator()
    {
        // ────────────────────────────────────────────────────────────
        //  Identity & concurrency (§4.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IncidentId)
            .NotEqual(Guid.Empty).WithMessage("incidentId is required and must be a non-empty UUID.");

        RuleFor(c => c.ExpectedVersion)
            .GreaterThanOrEqualTo(0L).WithMessage("expectedVersion must be greater than or equal to 0.");

        // ────────────────────────────────────────────────────────────
        //  Optional claim-shape fields (§4.1.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.ClaimTimeoutMinutes)
            .InclusiveBetween(5, 240)
                .When(c => c.ClaimTimeoutMinutes.HasValue)
            .WithMessage("claimTimeoutMinutes must be in the inclusive range [5, 240] when provided.");

        RuleFor(c => c.HandoffHint!)
            .MaximumLength(500)
                .When(c => c.HandoffHint is not null)
            .WithMessage("handoffHint must not exceed 500 characters.");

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
        //  Idempotency-Key — when supplied, must be a non-empty UUID.
        //  The IdempotencyMiddleware is the actual enforcement point
        //  (24-hour cache, payload-hash conflict); this rule is purely
        //  defensive to catch empty-Guid headers early.
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IdempotencyKey)
            .NotEqual(Guid.Empty)
                .When(c => c.IdempotencyKey.HasValue)
            .WithMessage("idempotencyKey must be a non-empty UUID when provided.");
    }
}
