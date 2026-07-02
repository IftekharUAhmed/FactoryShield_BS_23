using FactoryShield.Domain.Enums;
using FluentValidation;

namespace FactoryShield.Application.Features.Resolutions.Commands.CreateCapa;

/// <summary>
/// Strict validator for the <see cref="CreateCapaCommand"/>. Rules are
/// derived from <c>api-contracts-resolver.md</c> §4.2.1
/// (field-by-field required / conditional / format constraints) and §6
/// (cheat-sheet of required fields).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Conditional rules.</strong> The validator applies
/// branch-specific constraints via <c>When</c>:
/// </para>
/// <list type="bullet">
///   <item><c>initialStatus</c> may only be
///         <see cref="CapaActionStatus.Open"/> or
///         <see cref="CapaActionStatus.InProgress"/>; any other value
///         surfaces HTTP 422 <c>INVALID_INITIAL_STATUS</c>.</item>
///   <item><c>dueDate</c> must be in the future and within the
///         configured horizon (default 30 days). Past or out-of-horizon
///         values surface HTTP 422 <c>DUE_DATE_OUT_OF_HORIZON</c>.</item>
///   <item><c>assignedOwner.userId</c> is required and must be a
///         non-empty UUID.</item>
/// </list>
/// <para>
/// <strong>Engine-level guards</strong> (RCA sign-off,
/// <c>FRESH_RCA_REQUIRED</c>, case-in-<c>CAPA_EXECUTION</c>,
/// root-cause selected) are enforced in the handler — they depend on the
/// on-record case state.
/// </para>
/// </remarks>
public sealed class CreateCapaCommandValidator : AbstractValidator<CreateCapaCommand>
{
    /// <summary>Maximum length of <c>actionTitle</c>.</summary>
    private const int MaxActionTitleLength = 160;

    /// <summary>Maximum length of <c>actionDescription</c>.</summary>
    private const int MaxActionDescriptionLength = 2_000;

    /// <summary>Maximum length of <c>evidenceNote</c>.</summary>
    private const int MaxEvidenceNoteLength = 1_000;

    /// <summary>Maximum length of <c>displayName</c> in the owner blocks.</summary>
    private const int MaxDisplayNameLength = 200;

    /// <summary>
    /// Hard cap on the Resolver's <c>dueDate</c> relative to now.
    /// The contract value is configurable per §18.3 <c>[Configurable]</c>;
    /// 30 days is the default.
    /// </summary>
    private static readonly TimeSpan MaxCapaHorizon = TimeSpan.FromDays(30);

    public CreateCapaCommandValidator()
    {
        // ────────────────────────────────────────────────────────────
        //  Identity & concurrency (§4.2)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IncidentId)
            .NotEqual(Guid.Empty).WithMessage("incidentId is required and must be a non-empty UUID.");

        RuleFor(c => c.ExpectedVersion)
            .GreaterThanOrEqualTo(0L).WithMessage("expectedVersion must be greater than or equal to 0.");

        // ────────────────────────────────────────────────────────────
        //  CAPA content (§4.2.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.ActionTitle)
            .NotEmpty().WithMessage("actionTitle is required.")
            .MaximumLength(MaxActionTitleLength)
                .WithMessage($"actionTitle must not exceed {MaxActionTitleLength} characters.");

        RuleFor(c => c.ActionDescription!)
            .MaximumLength(MaxActionDescriptionLength)
                .When(c => c.ActionDescription is not null)
            .WithMessage($"actionDescription must not exceed {MaxActionDescriptionLength} characters.");

        RuleFor(c => c.CapaType)
            .IsInEnum().WithMessage("capaType is required and must be CORRECTIVE or PREVENTIVE.");

        RuleFor(c => c.Priority)
            .IsInEnum().WithMessage("priority is required and must be LOW, MEDIUM, HIGH, or CRITICAL.");

        // ────────────────────────────────────────────────────────────
        //  Assigned owner (§4.2.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.AssignedOwner)
            .NotNull().WithMessage("assignedOwner is required.");

        When(c => c.AssignedOwner is not null, () =>
        {
            RuleFor(c => c.AssignedOwner!.UserId)
                .NotEqual(Guid.Empty).WithMessage("assignedOwner.userId is required and must be a non-empty UUID.");

            RuleFor(c => c.AssignedOwner!.DisplayName)
                .NotEmpty().WithMessage("assignedOwner.displayName is required.")
                .MaximumLength(MaxDisplayNameLength)
                    .WithMessage($"assignedOwner.displayName must not exceed {MaxDisplayNameLength} characters.");
        });

        When(c => c.DelegatedApprover is not null, () =>
        {
            RuleFor(c => c.DelegatedApprover!.UserId)
                .NotEqual(Guid.Empty).WithMessage("delegatedApprover.userId must be a non-empty UUID when delegatedApprover is provided.");

            RuleFor(c => c.DelegatedApprover!.DisplayName)
                .NotEmpty().WithMessage("delegatedApprover.displayName is required when delegatedApprover is provided.")
                .MaximumLength(MaxDisplayNameLength)
                    .WithMessage($"delegatedApprover.displayName must not exceed {MaxDisplayNameLength} characters.");
        });

        // ────────────────────────────────────────────────────────────
        //  dueDate — mandatory, in the future, within horizon
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.DueDate)
            .NotEqual(default(DateTime)).WithMessage("dueDate is required.")
            .Must(BeWithinHorizon)
                .WithMessage($"dueDate must be within the configured CAPA horizon (≤ {{MaxValue:O}} from now).");

        // ────────────────────────────────────────────────────────────
        //  completionPercentage — optional, 0..100
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.CompletionPercentage)
            .InclusiveBetween(0, 100)
                .When(c => c.CompletionPercentage.HasValue)
            .WithMessage("completionPercentage must be in the inclusive range [0, 100] when provided.");

        // ────────────────────────────────────────────────────────────
        //  initialStatus — only OPEN or IN_PROGRESS allowed (§4.2.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.InitialStatus)
            .Must(s => s is CapaActionStatus.Open or CapaActionStatus.InProgress)
                .WithMessage("initialStatus must be OPEN or IN_PROGRESS; COMPLETED, CANCELLED, VERIFIED, and OVERDUE are rejected (INVALID_INITIAL_STATUS).");

        // ────────────────────────────────────────────────────────────
        //  linkedCapaIds — each must be a non-empty UUID; cap at 32
        //  to keep the cross-reference set bounded.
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
        //  evidenceNote — optional, bounded
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.EvidenceNote!)
            .MaximumLength(MaxEvidenceNoteLength)
                .When(c => c.EvidenceNote is not null)
            .WithMessage($"evidenceNote must not exceed {MaxEvidenceNoteLength} characters.");

        // ────────────────────────────────────────────────────────────
        //  expectedClosureWindowHours — optional, 0..24*30
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.ExpectedClosureWindowHours)
            .InclusiveBetween(0, (int)MaxCapaHorizon.TotalHours)
                .When(c => c.ExpectedClosureWindowHours.HasValue)
            .WithMessage($"expectedClosureWindowHours must be in the inclusive range [0, {(int)MaxCapaHorizon.TotalHours}] when provided.");

        // ────────────────────────────────────────────────────────────
        //  notify — optional, bounded, valid enum entries
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.Notify)
            .Must(list => list.Count <= 8)
                .When(c => c.Notify is not null)
            .WithMessage("notify must not contain more than 8 role entries.");

        RuleForEach(c => c.Notify)
            .IsInEnum()
                .When(c => c.Notify is not null)
            .WithMessage("notify entries must be valid ApproverRole values.");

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

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns <c>true</c> when <paramref name="dueDate"/> is strictly in
    /// the future AND within <see cref="MaxCapaHorizon"/> from now.
    /// Out-of-horizon values surface HTTP 422 <c>DUE_DATE_OUT_OF_HORIZON</c>.
    /// </summary>
    private static bool BeWithinHorizon(DateTime dueDate)
    {
        var now = DateTime.UtcNow;
        return dueDate > now && (dueDate - now) <= MaxCapaHorizon;
    }
}
