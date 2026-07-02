using FactoryShield.Domain.Enums;
using FluentValidation;

namespace FactoryShield.Application.Features.Resolutions.Commands.UpdateCapaStatus;

/// <summary>
/// Strict validator for the <see cref="UpdateCapaStatusCommand"/>. Rules
/// are derived from <c>api-contracts-resolver.md</c> §4.3.1
/// (field-by-field required / conditional / format constraints) and
/// §4.3.2 (status transition matrix).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Field-level guards.</strong>
/// </para>
/// <list type="bullet">
///   <item><c>actionStatus = VERIFIED</c> is rejected — the verification
///         flow is reserved for the engine's
///         <c>approval_event = CAPA_VERIFICATION / APPROVE</c> path.</item>
///   <item><c>actionStatus = OVERDUE</c> is rejected — engine-only.</item>
///   <item><c>actionStatus = COMPLETED</c> requires
///         <c>completionPercentage = 100</c> AND a
///         <see cref="CapaClosureReason"/>.</item>
///   <item><c>actionStatus = CANCELLED</c> requires a
///         <see cref="CapaClosureReason"/>.</item>
///   <item><c>actionStatus = BLOCKED</c> requires
///         <see cref="UpdateCapaStatusCommand.BlockedReason"/>.</item>
///   <item><c>override.isOverride = true</c> requires
///         <c>overrideRole</c> + <c>overrideReason</c>; when
///         <c>acknowledgeE9Breach = true</c>, the free-text
///         <c>overrideReasonText</c> must be ≥ 20 chars after trim
///         (§4.3 E-9 422 row).</item>
/// </list>
/// <para>
/// <strong>Out of matrix</strong> transitions (e.g.,
/// <c>OPEN → COMPLETED</c>, <c>VERIFIED → *</c>,
/// <c>COMPLETED → IN_PROGRESS</c> without override) are enforced in the
/// handler — they depend on the on-record CAPA current status, not the
/// command shape alone.
/// </para>
/// </remarks>
public sealed class UpdateCapaStatusCommandValidator : AbstractValidator<UpdateCapaStatusCommand>
{
    /// <summary>Maximum length of <c>progressNote</c>.</summary>
    private const int MaxProgressNoteLength = 2_000;

    /// <summary>Maximum length of <c>evidenceNote</c>.</summary>
    private const int MaxEvidenceNoteLength = 1_000;

    /// <summary>Maximum length of <c>overrideReasonText</c>.</summary>
    private const int MaxOverrideReasonTextLength = 1_000;

    /// <summary>Maximum length of <c>blockedReason</c>.</summary>
    private const int MaxBlockedReasonLength = 1_000;

    /// <summary>
    /// Minimum trim-length of <c>overrideReasonText</c> when
    /// <c>acknowledgeE9Breach = true</c> (§4.3 422 row).
    /// </summary>
    private const int MinOverrideReasonTextLength = 20;

    public UpdateCapaStatusCommandValidator()
    {
        // ────────────────────────────────────────────────────────────
        //  Identity & concurrency (§4.3)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IncidentId)
            .NotEqual(Guid.Empty).WithMessage("incidentId is required and must be a non-empty UUID.");

        RuleFor(c => c.CapaId)
            .NotEqual(Guid.Empty).WithMessage("capaId is required and must be a non-empty UUID.");

        RuleFor(c => c.ExpectedVersion)
            .GreaterThanOrEqualTo(0L).WithMessage("expectedVersion must be greater than or equal to 0.");

        RuleFor(c => c.ExpectedCapaVersion)
            .GreaterThanOrEqualTo(0L).WithMessage("expectedCapaVersion must be greater than or equal to 0.");

        // ────────────────────────────────────────────────────────────
        //  actionStatus — required, with branch restrictions
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.ActionStatus)
            .IsInEnum().WithMessage("actionStatus is required and must be a valid CapaActionStatus.")
            .Must(s => s != CapaActionStatus.Verified)
                .WithMessage("actionStatus = VERIFIED is reserved for the verification approval flow; this PATCH will not transition to VERIFIED (VERIFICATION_APPROVAL_MISSING).")
            .Must(s => s != CapaActionStatus.Overdue)
                .WithMessage("actionStatus = OVERDUE is engine-only; the Resolver cannot set it (INVALID_TRANSITION).");

        // ────────────────────────────────────────────────────────────
        //  completionPercentage — optional, 0..100, must be 100 when
        //  transitioning to COMPLETED.
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.CompletionPercentage)
            .InclusiveBetween(0, 100)
                .When(c => c.CompletionPercentage.HasValue)
            .WithMessage("completionPercentage must be in the inclusive range [0, 100] when provided.");

        When(c => c.ActionStatus == CapaActionStatus.Completed, () =>
        {
            RuleFor(c => c.CompletionPercentage)
                .NotNull().WithMessage("completionPercentage is required when actionStatus = COMPLETED.")
                .Must(p => p == 100)
                    .When(c => c.CompletionPercentage.HasValue)
                .WithMessage("completionPercentage must be 100 when actionStatus = COMPLETED.");
        });

        // ────────────────────────────────────────────────────────────
        //  closureReason — required for COMPLETED / CANCELLED
        // ────────────────────────────────────────────────────────────
        When(c => c.ActionStatus is CapaActionStatus.Completed or CapaActionStatus.Cancelled,
            () =>
        {
            RuleFor(c => c.ClosureReason)
                .NotNull().WithMessage("closureReason is required when actionStatus = COMPLETED or CANCELLED.");

            RuleFor(c => c.ClosureReason!.Value)
                .IsInEnum()
                    .When(c => c.ClosureReason.HasValue)
                .WithMessage("closureReason must be a valid CapaClosureReason when provided.");
        });

        // ────────────────────────────────────────────────────────────
        //  blockedReason — required for BLOCKED
        // ────────────────────────────────────────────────────────────
        When(c => c.ActionStatus == CapaActionStatus.Blocked, () =>
        {
            RuleFor(c => c.BlockedReason)
                .NotEmpty().WithMessage("blockedReason is required when actionStatus = BLOCKED.")
                .MaximumLength(MaxBlockedReasonLength)
                    .WithMessage($"blockedReason must not exceed {MaxBlockedReasonLength} characters.");
        });

        // ────────────────────────────────────────────────────────────
        //  progressNote + evidenceNote — optional, bounded
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.ProgressNote!)
            .MaximumLength(MaxProgressNoteLength)
                .When(c => c.ProgressNote is not null)
            .WithMessage($"progressNote must not exceed {MaxProgressNoteLength} characters.");

        RuleFor(c => c.EvidenceNote!)
            .MaximumLength(MaxEvidenceNoteLength)
                .When(c => c.EvidenceNote is not null)
            .WithMessage($"evidenceNote must not exceed {MaxEvidenceNoteLength} characters.");

        // ────────────────────────────────────────────────────────────
        //  linkedCapaIds — each must be a non-empty UUID; cap at 32
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.LinkedCapaIds)
            .Must(ids => ids.Count <= 32)
                .When(c => c.LinkedCapaIds is not null)
            .WithMessage("linkedCapaIds must not contain more than 32 entries.");

        RuleForEach(c => c.LinkedCapaIds)
            .NotEqual(Guid.Empty)
                .When(c => c.LinkedCapaIds is not null)
            .WithMessage("linkedCapaIds entries must be non-empty UUIDs.");

        // ────────────────────────────────────────────────────────────
        //  override block
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.Override)
            .NotNull().WithMessage("override is required (use the default { isOverride = false, ... } for owner updates).");

        When(c => c.Override is not null, () =>
        {
            // When isOverride = true the overrideRole + overrideReason are
            // mandatory, and the role must be PLANT_MANAGER or COMPLIANCE_OFFICER.
            When(c => c.Override!.IsOverride, () =>
            {
                RuleFor(c => c.Override!.OverrideRole)
                    .NotNull().WithMessage("override.overrideRole is required when override.isOverride = true.")
                    .Must(r => r is ApproverRole.PlantManager or ApproverRole.ComplianceOfficer)
                        .When(c => c.Override!.OverrideRole.HasValue)
                    .WithMessage("override.overrideRole must be PLANT_MANAGER or COMPLIANCE_OFFICER.");

                RuleFor(c => c.Override!.OverrideReason)
                    .NotNull().WithMessage("override.overrideReason is required when override.isOverride = true.")
                    .Must(r => Enum.IsDefined(typeof(CapaOverrideReason), r!.Value))
                        .When(c => c.Override!.OverrideReason.HasValue)
                    .WithMessage("override.overrideReason must be a valid CapaOverrideReason (OPERATIONAL_OVERRIDE, VERIFICATION_OVERRIDE, E9_REMEDIATION).");

                RuleFor(c => c.Override!.OverrideReasonText!)
                    .MaximumLength(MaxOverrideReasonTextLength)
                        .When(c => c.Override!.OverrideReasonText is not null)
                    .WithMessage($"override.overrideReasonText must not exceed {MaxOverrideReasonTextLength} characters.");
            });

            // When acknowledgeE9Breach = true the overrideReasonText
            // must be ≥ 20 chars after trim (the E-9 acknowledgment
            // §4.3 422 row contract).
            When(c => c.Override!.AcknowledgeE9Breach, () =>
            {
                RuleFor(c => c.Override!.OverrideReasonText)
                    .NotEmpty().WithMessage("override.overrideReasonText is required when override.acknowledgeE9Breach = true.")
                    .Must(t => t is not null && t.Trim().Length >= MinOverrideReasonTextLength)
                        .WithMessage($"override.overrideReasonText must be at least {MinOverrideReasonTextLength} characters after trim when override.acknowledgeE9Breach = true (E9_BREACH_ACKNOWLEDGMENT_REQUIRED).");
            });
        });

        // ────────────────────────────────────────────────────────────
        //  Server-injected context (set by the controller from the JWT)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.ResolverId)
            .NotEqual(Guid.Empty).WithMessage("resolverId is required.");

        RuleFor(c => c.TenantId)
            .NotEqual(Guid.Empty).WithMessage("tenantId is required.");

        RuleFor(c => c.ResolverRole)
            .IsInEnum()
                .When(c => c.ResolverRole != default)
            .WithMessage("resolverRole must be a valid ApproverRole (RESOLVER, INVESTIGATION_LEAD, COMPLIANCE_OFFICER, PLANT_MANAGER, ...).");

        // ────────────────────────────────────────────────────────────
        //  Idempotency-Key — defensive empty-Guid check.
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IdempotencyKey)
            .NotEqual(Guid.Empty)
                .When(c => c.IdempotencyKey.HasValue)
            .WithMessage("idempotencyKey must be a non-empty UUID when provided.");
    }
}
