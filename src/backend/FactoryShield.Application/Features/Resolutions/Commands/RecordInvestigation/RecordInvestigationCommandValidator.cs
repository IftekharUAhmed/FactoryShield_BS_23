using FactoryShield.Domain.Enums;
using FluentValidation;

namespace FactoryShield.Application.Features.Resolutions.Commands.RecordInvestigation;

/// <summary>
/// Strict validator for the <see cref="RecordInvestigationCommand"/>.
/// Rules are derived from <c>api-contracts-resolver.md</c> §4.1.1
/// (field-by-field required / conditional / format constraints) and §6
/// (cheat-sheet of required fields).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Conditional rules.</strong> Several fields are gated by the
/// value of <see cref="RecordInvestigationCommand.InvestigationStatus"/>:
/// </para>
/// <list type="bullet">
///   <item><c>rootCause</c> is required when the status is
///         <see cref="InvestigationStatus.RootCauseIdentified"/>.</item>
///   <item><c>blockedReason</c> is required when the status is
///         <see cref="InvestigationStatus.Blocked"/>.</item>
///   <item><c>methodology</c> is required when the first checklist tick
///         is at <c>itemIndex = 1, completed = true</c>; <c>rationale</c>
///         must be ≥ 50 chars when <c>value = OTHER</c>
///         (NFR-AUD-METH-02).</item>
/// </list>
/// <para>
/// <strong>Methodology rationale</strong> is checked character-count after
/// trim — the DB-layer CHECK constraint is the second line of defence.
/// </para>
/// <para>
/// <strong>State-machine pre-conditions</strong> (e.g., case must be in
/// <c>IN_PROGRESS</c> or <c>INVESTIGATION</c>) are enforced in the
/// handler — they depend on the on-record case state, not the command
/// shape alone.
/// </para>
/// </remarks>
public sealed class RecordInvestigationCommandValidator : AbstractValidator<RecordInvestigationCommand>
{
    /// <summary>Minimum trim-length of <c>methodology.rationale</c> when <c>value = OTHER</c>.</summary>
    private const int MinMethodologyRationaleLength = 50;

    /// <summary>Maximum length of an <c>investigationNotes</c> payload.</summary>
    private const int MaxInvestigationNotesLength = 10_000;

    /// <summary>Maximum length of a <c>rootCause.description</c> payload.</summary>
    private const int MaxRootCauseDescriptionLength = 500;

    /// <summary>Maximum length of a <c>rootCause.changeReason</c> payload.</summary>
    private const int MaxChangeReasonLength = 500;

    /// <summary>Maximum length of a single <c>checklistProgress[].comment</c>.</summary>
    private const int MaxChecklistCommentLength = 1_000;

    /// <summary>Maximum length of a <c>reporterFollowup.note</c> payload.</summary>
    private const int MaxReporterFollowupNoteLength = 500;

    /// <summary>Maximum length of a <c>blockedReason</c> payload.</summary>
    private const int MaxBlockedReasonLength = 1_000;

    public RecordInvestigationCommandValidator()
    {
        // ────────────────────────────────────────────────────────────
        //  Identity & concurrency (§4.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.IncidentId)
            .NotEqual(Guid.Empty).WithMessage("incidentId is required and must be a non-empty UUID.");

        RuleFor(c => c.ExpectedVersion)
            .GreaterThanOrEqualTo(0L).WithMessage("expectedVersion must be greater than or equal to 0.");

        // ────────────────────────────────────────────────────────────
        //  Investigation content (§4.1.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.InvestigationStatus)
            .IsInEnum().WithMessage("investigationStatus is required and must be NOT_STARTED, IN_PROGRESS, ROOT_CAUSE_IDENTIFIED, or BLOCKED.");

        RuleFor(c => c.InvestigationNotes!)
            .MaximumLength(MaxInvestigationNotesLength)
                .When(c => c.InvestigationNotes is not null)
            .WithMessage($"investigationNotes must not exceed {MaxInvestigationNotesLength} characters.");

        RuleFor(c => c.ExpectedChecklistProgressPercent)
            .InclusiveBetween(0, 100)
                .When(c => c.ExpectedChecklistProgressPercent.HasValue)
            .WithMessage("expectedChecklistProgressPercent must be in the inclusive range [0, 100] when provided.");

        // ────────────────────────────────────────────────────────────
        //  Root cause (required when status = ROOT_CAUSE_IDENTIFIED)
        // ────────────────────────────────────────────────────────────
        When(c => c.InvestigationStatus == InvestigationStatus.RootCauseIdentified, () =>
        {
            RuleFor(c => c.RootCause)
                .NotNull().WithMessage("rootCause is required when investigationStatus = ROOT_CAUSE_IDENTIFIED.");

            RuleFor(c => c.RootCause!.Code)
                .IsInEnum()
                    .When(c => c.RootCause is not null)
                .WithMessage("rootCause.code is required and must be a valid RootCauseCode.");

            RuleFor(c => c.RootCause!.Description!)
                .MaximumLength(MaxRootCauseDescriptionLength)
                    .When(c => c.RootCause is { Description: not null })
                .WithMessage($"rootCause.description must not exceed {MaxRootCauseDescriptionLength} characters.");

            RuleFor(c => c.RootCause!.ChangeReason!)
                .NotEmpty()
                    .When(c => c.RootCause is not null
                            && c.RootCause.PreviousRootCause.HasValue
                            && c.RootCause.PreviousRootCause.Value != c.RootCause.Code)
                .WithMessage("rootCause.changeReason is required when rootCause.code differs from rootCause.previousRootCause.")
                .MaximumLength(MaxChangeReasonLength)
                    .When(c => c.RootCause is { ChangeReason: not null })
                .WithMessage($"rootCause.changeReason must not exceed {MaxChangeReasonLength} characters.");
        });

        // ────────────────────────────────────────────────────────────
        //  Blocked reason (required when status = BLOCKED)
        // ────────────────────────────────────────────────────────────
        When(c => c.InvestigationStatus == InvestigationStatus.Blocked, () =>
        {
            RuleFor(c => c.BlockedReason)
                .NotEmpty().WithMessage("blockedReason is required when investigationStatus = BLOCKED.")
                .MaximumLength(MaxBlockedReasonLength).WithMessage($"blockedReason must not exceed {MaxBlockedReasonLength} characters.");
        });

        // ────────────────────────────────────────────────────────────
        //  Methodology (required on the first checklist tick;
        //  rationale ≥ 50 chars when value = OTHER).
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c)
            .Must(c => FirstChecklistTickRequiresMethodology(c))
            .WithMessage("methodology is required when checklistProgress contains itemIndex = 1 with completed = true.");

        When(c => c.Methodology is not null, () =>
        {
            RuleFor(c => c.Methodology!.Value)
                .IsInEnum().WithMessage("methodology.value is required and must be a valid InvestigationMethodology.");

            When(c => c.Methodology!.Value == InvestigationMethodology.Other, () =>
            {
                RuleFor(c => c.Methodology!.Rationale)
                    .NotEmpty().WithMessage("methodology.rationale is required when methodology.value = OTHER.")
                    .Must(r => r is not null && r.Trim().Length >= MinMethodologyRationaleLength)
                        .WithMessage($"methodology.rationale must be at least {MinMethodologyRationaleLength} characters after trim when methodology.value = OTHER (METHODOLOGY_RATIONALE_TOO_SHORT).");
            });
        });

        // ────────────────────────────────────────────────────────────
        //  Checklist progress
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.ChecklistProgress)
            .Must(items => items.Count <= 64)
                .When(c => c.ChecklistProgress is not null)
            .WithMessage("checklistProgress must not contain more than 64 entries.");

        RuleForEach(c => c.ChecklistProgress)
            .ChildRules(item =>
            {
                item.RuleFor(i => i.ItemIndex)
                    .GreaterThanOrEqualTo(1).WithMessage("checklistProgress[].itemIndex must be a 1-based index ≥ 1.");

                item.RuleFor(i => i.ItemLabel)
                    .NotEmpty().WithMessage("checklistProgress[].itemLabel is required.")
                    .MaximumLength(200).WithMessage("checklistProgress[].itemLabel must not exceed 200 characters.");

                item.RuleFor(i => i.Comment!)
                    .MaximumLength(MaxChecklistCommentLength)
                        .When(i => i.Comment is not null)
                    .WithMessage($"checklistProgress[].comment must not exceed {MaxChecklistCommentLength} characters.");
            });

        // ────────────────────────────────────────────────────────────
        //  Reporter follow-up
        // ────────────────────────────────────────────────────────────
        When(c => c.ReporterFollowup is not null, () =>
        {
            RuleFor(c => c.ReporterFollowup!.Note)
                .NotEmpty()
                    .When(c => c.ReporterFollowup!.Requested)
                .WithMessage("reporterFollowup.note is required when reporterFollowup.requested = true.")
                .MaximumLength(MaxReporterFollowupNoteLength)
                    .When(c => c.ReporterFollowup is { Note: not null })
                .WithMessage($"reporterFollowup.note must not exceed {MaxReporterFollowupNoteLength} characters.");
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

    // ──────────────────────────────────────────────────────────────
    //  Helpers
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns <c>true</c> when the first checklist tick
    /// (<c>itemIndex = 1, completed = true</c>) is present in the payload
    /// AND no <see cref="RecordInvestigationCommand.Methodology"/> was
    /// supplied. The inverse — a methodology was supplied but the first
    /// tick is not present — is permitted; methodology is allowed to be
    /// sent ahead of the first tick (the DB upserts it and the next
    /// tick uses it).
    /// </summary>
    private static bool FirstChecklistTickRequiresMethodology(RecordInvestigationCommand command)
    {
        if (command.Methodology is not null)
        {
            return true; // methodology supplied — rule satisfied
        }

        var firstTickCompleted = command.ChecklistProgress
            .Any(item => item.ItemIndex == 1 && item.Completed);

        return !firstTickCompleted; // pass when no first-tick-completed OR methodology supplied
    }
}
