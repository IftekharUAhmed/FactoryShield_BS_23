using FluentValidation;

namespace FactoryShield.Application.Features.Approvals.Commands.DecideIncident;

/// <summary>
/// Strict validator for the <see cref="DecideIncidentCommand"/>. Rules are
/// derived from <c>api-contracts-approver.md</c> §4.2.1
/// (field-by-field required / conditional / format constraints) and §6
/// (cheat-sheet of required fields).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Decision-branch rules.</strong> The validator applies branch-specific
/// constraints via <see cref="IRuleBuilder{T,TProperty}.When(Func{T,bool},Action)"/>:
/// </para>
/// <list type="bullet">
///   <item><c>APPROVE</c> — category/severity mandatory; routing optional
///         (default <c>AUTO_ROUTED</c>); <c>routing.assignedResolverId</c>
///         required when <c>routing.assignmentMode = MANUAL</c>.</item>
///   <item><c>SOFT_REJECT</c> — <c>rejection</c> mandatory; routing ignored.</item>
///   <item><c>HARD_REJECT_CONFIRMED_FALSE</c> — <c>rejection</c> and
///         <c>complianceEscalation</c> mandatory; <c>CONFIRM_FALSE_REJECT</c>
///         permission is enforced by the API policy layer (not this validator).</item>
/// </list>
/// <para>
/// <strong>Reclassification.</strong> The {value, previousValue, changeReason}
/// triple is required for both <c>category</c> and <c>severity</c> regardless
/// of whether the value changed. <c>changeReason</c> becomes mandatory
/// when <c>value != previousValue</c> (Approver §US-6).
/// </para>
/// <para>
/// The CONFIRM_FALSE_REJECT permission check is intentionally NOT in this
/// validator — the API policy layer translates it into a 403 response per
/// §1.3.1 of the contract.
/// </para>
/// </remarks>
public sealed class DecideIncidentCommandValidator : AbstractValidator<DecideIncidentCommand>
{
    /// <summary>
    /// Builds the validator. Composed of top-level rules plus two
    /// nested reclassification validators; decision-branch rules are
    /// applied via <c>When</c> at the top level.
    /// </summary>
    public DecideIncidentCommandValidator()
    {
        // ────────────────────────────────────────────────────────────
        //  Identity & concurrency (§4.2)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IncidentId)
            .NotEqual(Guid.Empty).WithMessage("incidentId is required and must be a non-empty UUID.");

        RuleFor(c => c.ExpectedVersion)
            .GreaterThanOrEqualTo(0L).WithMessage("expectedVersion must be greater than or equal to 0.");

        // ────────────────────────────────────────────────────────────
        //  Decision + notes (§4.2.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.Decision)
            .IsInEnum().WithMessage("decision is required and must be APPROVE, SOFT_REJECT, or HARD_REJECT_CONFIRMED_FALSE.");

        RuleFor(c => c.DecisionNotes!)
            .MaximumLength(2000)
                .When(c => c.DecisionNotes is not null)
            .WithMessage("decisionNotes must not exceed 2000 characters.");

        // ────────────────────────────────────────────────────────────
        //  Reclassification (always required, even when unchanged)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.Category)
            .NotNull().WithMessage("category is required (audit before/after capture per Approver §US-6).")
            .SetValidator(new ReclassificationValidator<CategoryValue, Domain.Enums.IncidentCategory>(
                fieldPrefix: "category",
                isDefined: v => Enum.IsDefined(typeof(Domain.Enums.IncidentCategory), v)));

        RuleFor(c => c.Severity)
            .NotNull().WithMessage("severity is required (audit before/after capture per Approver §US-6).")
            .SetValidator(new ReclassificationValidator<SeverityValue, Domain.Enums.Severity>(
                fieldPrefix: "severity",
                isDefined: v => Enum.IsDefined(typeof(Domain.Enums.Severity), v)));

        // ────────────────────────────────────────────────────────────
        //  Branch-specific rules
        // ────────────────────────────────────────────────────────────

        // ROUTING_BLOCKED — Approve with both nextApprovalLevelRequired=true
        // and an explicit Resolver assignment. Enforce at the validator so
        // the 422 surfaces a clear, machine-readable code.
        RuleFor(c => c)
            .Must(c => !(c.Decision == DecisionOutcome.Approve
                      && c.NextApprovalLevelRequired
                      && c.Routing is { AssignedResolverId: not null }))
            .WithMessage("routing.assignedResolverId must not be set when nextApprovalLevelRequired = true (ROUTING_BLOCKED).");

        // APPROVE-only: routing is optional, but if present must validate.
        When(c => c.Decision == DecisionOutcome.Approve, () =>
        {
            RuleFor(c => c.Routing!.AssignmentMode)
                .IsInEnum()
                    .When(c => c.Routing is not null)
                .WithMessage("routing.assignmentMode must be MANUAL or AUTO_ROUTED when routing is provided.");

            RuleFor(c => c.Routing!.AssignedResolverId)
                .NotEqual(Guid.Empty)
                    .When(c => c.Routing is { AssignmentMode: AssignmentMode.Manual })
                .WithMessage("routing.assignedResolverId is required when routing.assignmentMode = MANUAL.");

            RuleFor(c => c.Routing!.AssignmentModeOverrideReason!)
                .NotEmpty()
                    .When(c => c.Routing is { AssignmentMode: AssignmentMode.Manual })
                .MaximumLength(500)
                    .When(c => c.Routing is { AssignmentModeOverrideReason: not null })
                .WithMessage("routing.assignmentModeOverrideReason is required (max 500 chars) when the Approver overrides the auto-routing rule.");

            RuleFor(c => c.Routing!.HandoffNote!)
                .MaximumLength(2000)
                    .When(c => c.Routing is { HandoffNote: not null })
                .WithMessage("routing.handoffNote must not exceed 2000 characters.");
        });

        // SOFT_REJECT / HARD_REJECT: rejection block required.
        When(c => c.Decision is DecisionOutcome.SoftReject or DecisionOutcome.HardRejectConfirmedFalse,
            () =>
        {
            RuleFor(c => c.Rejection)
                .NotNull().WithMessage("rejection is required for SOFT_REJECT and HARD_REJECT_CONFIRMED_FALSE decisions.");

            RuleFor(c => c.Rejection!.ReasonCategory)
                .IsInEnum()
                    .When(c => c.Rejection is not null)
                .WithMessage("rejection.reasonCategory is required and must be a valid RejectReasonCategory.");

            RuleFor(c => c.Rejection!.ReasonText)
                .NotEmpty()
                    .When(c => c.Rejection is not null)
                .WithMessage("rejection.reasonText is required.")
                .MaximumLength(1000)
                    .When(c => c.Rejection is { ReasonText: not null })
                .WithMessage("rejection.reasonText must not exceed 1000 characters.");
        });

        // HARD_REJECT-only: complianceEscalation block required.
        When(c => c.Decision == DecisionOutcome.HardRejectConfirmedFalse, () =>
        {
            RuleFor(c => c.ComplianceEscalation)
                .NotNull().WithMessage("complianceEscalation is required for HARD_REJECT_CONFIRMED_FALSE decisions.");

            // When lawfulDemand is present, validate its inner fields.
            RuleFor(c => c.ComplianceEscalation!.LawfulDemand!.ReasonText)
                .NotEmpty()
                    .When(c => c.ComplianceEscalation?.LawfulDemand is not null)
                .MaximumLength(1000)
                    .When(c => c.ComplianceEscalation?.LawfulDemand is { ReasonText: not null })
                .WithMessage("complianceEscalation.lawfulDemand.reasonText must not exceed 1000 characters.");

            RuleFor(c => c.ComplianceEscalation!.LawfulDemand!.Reference!)
                .MaximumLength(200)
                    .When(c => c.ComplianceEscalation?.LawfulDemand is { Reference: not null })
                .WithMessage("complianceEscalation.lawfulDemand.reference must not exceed 200 characters.");

            RuleFor(c => c.ComplianceEscalation!.LawfulDemand!.AttachmentId)
                .NotEqual(Guid.Empty)
                    .When(c => c.ComplianceEscalation?.LawfulDemand?.AttachmentId.HasValue == true)
                .WithMessage("complianceEscalation.lawfulDemand.attachmentId must be a non-empty UUID when provided.");
        });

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

/// <summary>
/// Nested validator for the {value, previousValue, changeReason}
/// reclassification envelope shared between category and severity.
/// </summary>
/// <typeparam name="TMarker">
/// Phantom marker used purely so the validator instance for
/// <c>category</c> reports <c>category.value</c> etc. and the one for
/// <c>severity</c> reports <c>severity.value</c> — even though both
/// target the same shape.
/// </typeparam>
/// <typeparam name="TEnum">Concrete enum type of the field.</typeparam>
internal sealed class ReclassificationValidator<TMarker, TEnum>
    : AbstractValidator<DecideIncidentCommand.Reclassification<TMarker, TEnum>>
    where TEnum : struct, Enum
{
    /// <summary>
    /// Builds the validator. <paramref name="fieldPrefix"/> is prepended
    /// to every <c>WithMessage</c> string so the resulting
    /// <c>errors[].field</c> matches the contract's wire shape.
    /// </summary>
    /// <param name="fieldPrefix">
    /// Either <c>"category"</c> or <c>"severity"</c> depending on which
    /// reclassification the parent command holds.
    /// </param>
    /// <param name="isDefined">
    /// Delegate that returns true when the supplied enum value is a
    /// defined member. Avoids a hard cast to a specific enum type.
    /// </param>
    public ReclassificationValidator(
        string fieldPrefix,
        Func<TEnum, bool> isDefined)
    {
        ArgumentException.ThrowIfNullOrEmpty(fieldPrefix);
        ArgumentNullException.ThrowIfNull(isDefined);

        RuleFor(r => r.Value)
            .Must(v => isDefined(v))
                .WithMessage($"{fieldPrefix}.value is required and must be a defined {typeof(TEnum).Name}.");

        RuleFor(r => r.PreviousValue)
            .Must(v => isDefined(v))
                .WithMessage($"{fieldPrefix}.previousValue is required and must match the on-record value.");

        // changeReason becomes mandatory when value != previousValue.
        // (Approver §US-6: "Required when value != previousValue".)
        RuleFor(r => r.ChangeReason!)
            .NotEmpty()
                .When(r => !EqualityComparer<TEnum>.Default.Equals(r.Value, r.PreviousValue))
            .WithMessage($"{fieldPrefix}.changeReason is required when {fieldPrefix}.value differs from {fieldPrefix}.previousValue.")
            .MaximumLength(500)
                .When(r => r.ChangeReason is not null)
            .WithMessage($"{fieldPrefix}.changeReason must not exceed 500 characters.");
    }
}
