using FactoryShield.Domain.Enums;
using FluentValidation;

namespace FactoryShield.Application.Features.Incidents.Commands.TriageIncident;

/// <summary>
/// Strict validator for the <see cref="TriageIncidentCommand"/>.
/// Rules are derived from <c>api-contracts-incident.md</c> §5.1.1
/// (field-by-field required / conditional / format constraints)
/// plus the Approver Epic 2 §US-6 reclassification envelope
/// (category / severity must carry their previousValue).
/// </summary>
/// <remarks>
/// <para>
/// <strong>What this validator enforces.</strong>
/// </para>
/// <list type="bullet">
///   <item>Identity / concurrency (incidentId, expectedVersion,
///         tenantId, supervisorId).</item>
///   <item>Reclassification envelope shape (Value +
///         PreviousValue both present and in-range).</item>
///   <item>Free-text <c>triageNotes</c> length cap.</item>
///   <item>Conditional rules on the optional <c>rmgContext</c>,
///         <c>businessImpact</c>, and <c>routing</c> blocks.</item>
/// </list>
/// <para>
/// <strong>What this validator does NOT enforce.</strong>
/// Engine-level rules — case-state pre-conditions, terminal-state
/// guards, optimistic-concurrency on <c>cases.version</c>, the
/// routing-blocked constraint, E-8 fire-check — depend on the
/// on-record case state and live in
/// <see cref="TriageIncidentCommandHandler"/>.
/// </para>
/// </remarks>
public sealed class TriageIncidentCommandValidator : AbstractValidator<TriageIncidentCommand>
{
    // ──────────────────────────────────────────────────────────────
    //  Length / range constants — mirrors api-contracts-incident.md
    //  §5.1.1 and the Monitoring & Governance Spec §12.1 row caps.
    // ──────────────────────────────────────────────────────────────

    private const int MaxTriageNotes = 2_000;
    private const int MaxBuyerName = 200;
    private const int MaxStyleNumber = 100;
    private const int MaxProductionOrderId = 100;
    private const int MaxRmgSubCategory = 100;
    private const int MaxRmgDepartment = 100;
    private const int MaxUnitOfMeasure = 50;
    private const int MaxCurrencyNative = 3;            // ISO-4217
    private const int MaxNotes = 2_000;
    private const int MaxHandoffNote = 2_000;
    private const decimal MaxEstimatedLossUsd = 1_000_000_000m;
    private const int MaxChangeReason = 500;

    public TriageIncidentCommandValidator()
    {
        // ────────────────────────────────────────────────────────────
        //  Identity & concurrency (§5.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IncidentId)
            .NotEqual(Guid.Empty).WithMessage("incidentId is required and must be a non-empty UUID.");

        RuleFor(c => c.ExpectedVersion)
            .GreaterThanOrEqualTo(0L).WithMessage("expectedVersion must be greater than or equal to 0.");

        // ────────────────────────────────────────────────────────────
        //  Reclassification envelope — both fields required, both
        //  must reference a defined enum member, the previousValue
        //  shape is enforced server-side by the handler.
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.Category.Value)
            .IsInEnum().WithMessage("category.value is required and must be a defined IncidentCategory.");

        RuleFor(c => c.Category.PreviousValue)
            .IsInEnum().WithMessage("category.previousValue is required and must match the on-record category.");

        RuleFor(c => c.Category.ChangeReason!)
            .MaximumLength(MaxChangeReason)
                .When(c => c.Category.ChangeReason is not null)
            .WithMessage($"category.changeReason must not exceed {MaxChangeReason} characters.");

        RuleFor(c => c.Severity.Value)
            .IsInEnum().WithMessage("severity.value is required and must be a defined Severity (LOW, MEDIUM, HIGH).");

        RuleFor(c => c.Severity.PreviousValue)
            .IsInEnum().WithMessage("severity.previousValue is required and must match the on-record severity.");

        RuleFor(c => c.Severity.ChangeReason!)
            .MaximumLength(MaxChangeReason)
                .When(c => c.Severity.ChangeReason is not null)
            .WithMessage($"severity.changeReason must not exceed {MaxChangeReason} characters.");

        // ────────────────────────────────────────────────────────────
        //  Free-text triageNotes — optional, bounded.
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.TriageNotes!)
            .MaximumLength(MaxTriageNotes)
                .When(c => c.TriageNotes is not null)
            .WithMessage($"triageNotes must not exceed {MaxTriageNotes} characters.");

        // ────────────────────────────────────────────────────────────
        //  Optional RMG context block.
        // ────────────────────────────────────────────────────────────
        When(c => c.RmgContext is not null, () =>
        {
            RuleFor(c => c.RmgContext!.BuyerName)
                .NotEmpty().WithMessage("rmgContext.buyerName is required when rmgContext is provided.")
                .MaximumLength(MaxBuyerName)
                    .WithMessage($"rmgContext.buyerName must not exceed {MaxBuyerName} characters.");

            RuleFor(c => c.RmgContext!.StyleNumber)
                .NotEmpty().WithMessage("rmgContext.styleNumber is required when rmgContext is provided.")
                .MaximumLength(MaxStyleNumber)
                    .WithMessage($"rmgContext.styleNumber must not exceed {MaxStyleNumber} characters.");

            RuleFor(c => c.RmgContext!.ProductionOrderId!)
                .MaximumLength(MaxProductionOrderId)
                    .When(c => c.RmgContext!.ProductionOrderId is not null)
                .WithMessage($"rmgContext.productionOrderId must not exceed {MaxProductionOrderId} characters.");

            RuleFor(c => c.RmgContext!.SubCategory!.Value)
                .IsInEnum()
                    .When(c => c.RmgContext!.SubCategory.HasValue)
                .WithMessage("rmgContext.subCategory must be a defined RmgSubCategory when provided.");

            RuleFor(c => c.RmgContext!.Department!.Value)
                .IsInEnum()
                    .When(c => c.RmgContext!.Department.HasValue)
                .WithMessage("rmgContext.department must be a defined RmgDepartment when provided.");

            RuleFor(c => c.RmgContext!.LineId!.Value)
                .NotEqual(Guid.Empty)
                    .When(c => c.RmgContext!.LineId.HasValue)
                .WithMessage("rmgContext.lineId must be a non-empty UUID when provided.");

            RuleFor(c => c.RmgContext!.Source)
                .IsInEnum().WithMessage("rmgContext.source is required and must be a defined RmgContextSource.");

            RuleFor(c => c.RmgContext!.ConfidenceScore!.Value)
                .InclusiveBetween(0m, 1m)
                    .When(c => c.RmgContext!.ConfidenceScore.HasValue)
                .WithMessage("rmgContext.confidenceScore must be in the inclusive range [0, 1] when provided.");
        });

        // ────────────────────────────────────────────────────────────
        //  Optional business-impact block.
        // ────────────────────────────────────────────────────────────
        When(c => c.BusinessImpact is not null, () =>
        {
            RuleFor(c => c.BusinessImpact!.AffectedQuantity!.Value)
                .GreaterThanOrEqualTo(0)
                    .When(c => c.BusinessImpact!.AffectedQuantity.HasValue)
                .WithMessage("businessImpact.affectedQuantity must be greater than or equal to 0 when provided.");

            RuleFor(c => c.BusinessImpact!.UnitOfMeasure!.Value)
                .IsInEnum()
                    .When(c => c.BusinessImpact!.UnitOfMeasure.HasValue)
                .WithMessage("businessImpact.unitOfMeasure must be a defined UnitOfMeasure when provided.");

            RuleFor(c => c.BusinessImpact!.EstimatedLossUsd!.Value)
                .GreaterThanOrEqualTo(0)
                    .When(c => c.BusinessImpact!.EstimatedLossUsd.HasValue)
                .WithMessage("businessImpact.estimatedLossUsd must be greater than or equal to 0 when provided.")
                .LessThanOrEqualTo(MaxEstimatedLossUsd)
                    .When(c => c.BusinessImpact!.EstimatedLossUsd.HasValue)
                .WithMessage($"businessImpact.estimatedLossUsd must not exceed {MaxEstimatedLossUsd}.");

            RuleFor(c => c.BusinessImpact!.CurrencyNative!)
                .Length(MaxCurrencyNative)
                    .When(c => !string.IsNullOrEmpty(c.BusinessImpact!.CurrencyNative))
                .WithMessage($"businessImpact.currencyNative must be exactly {MaxCurrencyNative} characters (ISO-4217).");

            RuleFor(c => c.BusinessImpact!.LossNativeAmount!.Value)
                .GreaterThanOrEqualTo(0)
                    .When(c => c.BusinessImpact!.LossNativeAmount.HasValue)
                .WithMessage("businessImpact.lossNativeAmount must be greater than or equal to 0 when provided.");

            RuleFor(c => c.BusinessImpact!.FxRateSnapshot!.Value)
                .GreaterThanOrEqualTo(0)
                    .When(c => c.BusinessImpact!.FxRateSnapshot.HasValue)
                .WithMessage("businessImpact.fxRateSnapshot must be greater than or equal to 0 when provided.");

            RuleFor(c => c.BusinessImpact!.Confidence!.Value)
                .IsInEnum()
                    .When(c => c.BusinessImpact!.Confidence.HasValue)
                .WithMessage("businessImpact.confidence must be a defined ConfidenceLevel when provided.");

            RuleFor(c => c.BusinessImpact!.Notes!)
                .MaximumLength(MaxNotes)
                    .When(c => c.BusinessImpact!.Notes is not null)
                .WithMessage($"businessImpact.notes must not exceed {MaxNotes} characters.");
        });

        // ────────────────────────────────────────────────────────────
        //  Optional routing block.
        // ────────────────────────────────────────────────────────────
        When(c => c.Routing is not null, () =>
        {
            RuleFor(c => c.Routing!.AssignedResolverId!.Value)
                .NotEqual(Guid.Empty)
                    .When(c => c.Routing!.AssignDirectly)
                .WithMessage("routing.assignedResolverId is required when routing.assignDirectly = true.");

            RuleFor(c => c.Routing!.HandoffNote!)
                .MaximumLength(MaxHandoffNote)
                    .When(c => c.Routing!.HandoffNote is not null)
                .WithMessage($"routing.handoffNote must not exceed {MaxHandoffNote} characters.");
        });

        // ────────────────────────────────────────────────────────────
        //  Server-injected context (set by the controller from the JWT).
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.SupervisorId)
            .NotEqual(Guid.Empty).WithMessage("supervisorId is required.");

        RuleFor(c => c.TenantId)
            .NotEqual(Guid.Empty).WithMessage("tenantId is required.");
    }
}