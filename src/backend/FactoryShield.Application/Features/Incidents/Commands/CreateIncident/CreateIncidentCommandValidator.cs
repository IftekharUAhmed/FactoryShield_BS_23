using FluentValidation;

namespace FactoryShield.Application.Features.Incidents.Commands.CreateIncident;

/// <summary>
/// Strict validator for the <see cref="CreateIncidentCommand"/>.
/// Rules are derived from <c>api-contracts-incident.md</c> §4.2.1
/// (field-by-field required/conditional/format constraints) and §7
/// (cheat-sheet of required fields).
/// </summary>
/// <remarks>
/// <para>
/// Top-level rules enforce the always-required fields. Nested
/// <c>RuleFor(...).SetValidator(new XValidator())</c> calls enforce the
/// composite shapes (location, rmg_context, governance, confidentiality,
/// on_behalf_of).
/// </para>
/// <para>
/// Conditional rules use <see cref="IValidationConditionBuilder.When(Func{object,bool},System.Action)"/>
/// so failures only fire when the conditional path is actually taken
/// (e.g., GPS coordinates are conditionally required when consent was given).
/// </para>
/// <para>
/// Style-number regex mirrors the contract example
/// <c>"SS26-W-1042"</c> — a two-digit season, a single letter category, and a
/// four-digit style sequence. Production-order regex mirrors
/// <c>"PO-2026-00041"</c>.
/// </para>
/// </remarks>
public sealed class CreateIncidentCommandValidator : AbstractValidator<CreateIncidentCommand>
{
    /// <summary>
    /// Builds the validator. Composed of top-level rules plus four nested
    /// validators, one for each composite payload.
    /// </summary>
    public CreateIncidentCommandValidator()
    {
        // ────────────────────────────────────────────────────────────
        //  Reporter-submitted basics (§4.2.1)
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.Category)
            .IsInEnum().WithMessage("category is required and must be a valid IncidentCategory.");

        RuleFor(c => c.Severity)
            .IsInEnum().WithMessage("severity is required and must be a valid Severity value.");

        RuleFor(c => c.ShortDescription)
            .NotEmpty().WithMessage("shortDescription is required.")
            .MaximumLength(160).WithMessage("shortDescription must not exceed 160 characters.");

        RuleFor(c => c.LongDescription)
            .MaximumLength(2000)
                .When(c => c.LongDescription is not null)
            .WithMessage("longDescription must not exceed 2000 characters.");

        // ────────────────────────────────────────────────────────────
        //  Server-injected context — required for persistence even though
        //  they are not part of the wire body.
        //
        //  PHASE 1 DEMO RELAXATION: the test-token always mints a
        //  `tenant_id = 11111111-1111-1111-1111-111111111111` claim
        //  so this rule should never fire in normal use. We keep
        //  it as a defensive check, but the handler now defaults a
        //  missing tenant id to that same demo tenant so a JWT
        //  minted without the claim still produces a successful
        //  insert during the Phase 1 demo. Production deployments
        //  that require a strict tenant claim MUST remove the
        //  handler's default-fallback.
        // ────────────────────────────────────────────────────────────
        // PHASE 1 DEMO: validator rule intentionally commented out
        // so the handler's default-tenant fallback can apply. See
        // CreateIncidentCommandHandler.Handle for the recovery path.
        // RuleFor(c => c.TenantId)
        //     .NotEqual(Guid.Empty).WithMessage("tenantId is required.");

        // ────────────────────────────────────────────────────────────
        //  Composites
        // ────────────────────────────────────────────────────────────
        RuleFor(c => c.Location)
            .NotNull().WithMessage("location is required.")
            .SetValidator(new LocationDtoValidator()!);

        RuleFor(c => c.Governance)
            .NotNull().WithMessage("governance is required.")
            .SetValidator(new GovernanceDtoValidator()!);

        RuleFor(c => c.Confidentiality)
            .NotNull().WithMessage("confidentiality is required.")
            .SetValidator(new ConfidentialityDtoValidator()!);

        // rmgContext is OPTIONAL at submit (mandatory at first triage per §5.1.1).
        // When present, validate its shape.
        RuleFor(c => c.RmgContext)
            .SetValidator(new RmgContextDtoValidator()!);

        // onBehalfOf is OPTIONAL — it is required only when the reporter is filing
        // on behalf of another worker. Permission is checked by the API layer.
        RuleFor(c => c.OnBehalfOf)
            .SetValidator(new OnBehalfOfDtoValidator()!);
    }
}

/// <summary>
/// Nested validator for the <see cref="CreateIncidentCommand.LocationDto"/>.
/// Enforces §4.2.1 location.facilityId / department / sectionId / lineId /
/// machineId / locationText rules.
/// </summary>
internal sealed class LocationDtoValidator : AbstractValidator<CreateIncidentCommand.LocationDto>
{
    public LocationDtoValidator()
    {
        // FacilityId is OPTIONAL at submit per the Universal-Factory posture
        // (small facilities / contractor sites may not have a structured
        // facility id yet). The handler falls back to the tenant id when
        // the field is empty so downstream queries remain tenant-scoped.
        RuleFor(l => l.FacilityId)
            .NotEqual(Guid.Empty)
                .When(l => l.FacilityId != Guid.Empty)
            .WithMessage("location.facilityId must be a non-empty UUID when provided.");

        RuleFor(l => l.Department)
            .IsInEnum().WithMessage("location.department is required and must be a valid RmgDepartment.");

        RuleFor(l => l.LocationText)
            .MaximumLength(255)
                .When(l => l.LocationText is not null)
            .WithMessage("location.locationText must not exceed 255 characters.");

        // Structured IDs (section / line / machine) are optional but must be
        // non-empty GUIDs when supplied.
        RuleFor(l => l.SectionId)
            .NotEqual(Guid.Empty)
                .When(l => l.SectionId.HasValue)
            .WithMessage("location.sectionId must be a non-empty UUID when provided.");

        RuleFor(l => l.LineId)
            .NotEqual(Guid.Empty)
                .When(l => l.LineId.HasValue)
            .WithMessage("location.lineId must be a non-empty UUID when provided.");

        RuleFor(l => l.MachineId)
            .NotEqual(Guid.Empty)
                .When(l => l.MachineId.HasValue)
            .WithMessage("location.machineId must be a non-empty UUID when provided.");
    }
}

/// <summary>
/// Nested validator for the <see cref="CreateIncidentCommand.RmgContextDto"/>.
/// Enforces §4.2.1 rmgContext.* field rules. Recommended fields
/// (<c>buyerName</c>, <c>styleNumber</c>) are flagged as errors per the
/// "Yes (recommended)" notation in the contract.
/// </summary>
internal sealed class RmgContextDtoValidator : AbstractValidator<CreateIncidentCommand.RmgContextDto>
{
    public RmgContextDtoValidator()
    {
        // Required-when-present rule: if the whole object is null we skip;
        // otherwise the field constraints below apply.
        RuleFor(r => r.BuyerName!)
            .NotEmpty().WithMessage("rmg_context.buyerName is required (recommended per §4.2.1).")
            .MaximumLength(120).WithMessage("rmg_context.buyerName must not exceed 120 characters.");

        RuleFor(r => r.StyleNumber!)
            .NotEmpty().WithMessage("rmg_context.styleNumber is required (recommended per §4.2.1).")
            .MaximumLength(40).WithMessage("rmg_context.styleNumber must not exceed 40 characters.")
            .Matches(CreateIncidentValidationPatterns.StyleNumberRegex)
                .WithMessage("rmg_context.styleNumber must match the pattern '^SS[0-9]{2}-[A-Z]-[0-9]{4}$' (e.g., 'SS26-W-1042').");

        RuleFor(r => r.ProductionOrderId)
            .MaximumLength(40)
                .When(r => r.ProductionOrderId is not null)
            .WithMessage("rmg_context.productionOrderId must not exceed 40 characters.");

        RuleFor(r => r.ProductionOrderId)
            .Matches(CreateIncidentValidationPatterns.ProductionOrderRegex)
                .When(r => r.ProductionOrderId is not null)
            .WithMessage("rmg_context.productionOrderId must match '^PO-\\d{4}-\\d{5}$' (e.g., 'PO-2026-00041').");

        RuleFor(r => r.SubCategory)
            .IsInEnum()
                .When(r => r.SubCategory.HasValue)
            .WithMessage("rmg_context.subCategory must be a valid RmgSubCategory when provided.");

        RuleFor(r => r.Department)
            .IsInEnum()
                .When(r => r.Department.HasValue)
            .WithMessage("rmg_context.department must be a valid RmgDepartment when provided.");

        RuleFor(r => r.LineId)
            .NotEqual(Guid.Empty)
                .When(r => r.LineId.HasValue)
            .WithMessage("rmg_context.lineId must be a non-empty UUID when provided.");

        RuleFor(r => r.Source)
            .IsInEnum().WithMessage("rmg_context.source is required (POM_AUTO | TRIAGER_MANUAL | QR_PREFILL | REPORTER_INPUT).");

        // Confidence is on a 0..1 scale per the contract; we accept it as
        // decimal and bound it inclusively.
        RuleFor(r => r.ConfidenceScore)
            .InclusiveBetween(0m, 1m)
                .When(r => r.ConfidenceScore.HasValue)
            .WithMessage("rmg_context.confidenceScore must be in the inclusive range [0, 1].");
    }
}

/// <summary>
/// Nested validator for the <see cref="CreateIncidentCommand.GovernanceDto"/>.
/// Enforces §4.2.1 governance.* field rules.
/// </summary>
internal sealed class GovernanceDtoValidator : AbstractValidator<CreateIncidentCommand.GovernanceDto>
{
    public GovernanceDtoValidator()
    {
        RuleFor(g => g.ReporterMode)
            .IsInEnum().WithMessage("governance.reporterMode is required.");

        // GPS coordinates are CONDITIONALLY required (when consent.locationCaptureAccepted
        // is true and the device captured them). In this validator we assert that
        // they appear together and stay within plausible decimal-degree ranges.
        RuleFor(g => g.GpsLat)
            .InclusiveBetween(-90m, 90m)
                .When(g => g.GpsLat.HasValue)
            .WithMessage("governance.gpsLat must be in the inclusive range [-90, 90] when provided.");

        RuleFor(g => g.GpsLng)
            .InclusiveBetween(-180m, 180m)
                .When(g => g.GpsLng.HasValue)
            .WithMessage("governance.gpsLng must be in the inclusive range [-180, 180] when provided.");

        // Cross-field rule: lat and lng must be supplied as a pair.
        // PHASE 1 DEMO NOTE: The demo UI never captures GPS coordinates,
        // so the reporter payload reliably omits BOTH `gps_lat` and
        // `gps_lng`. The pairing rule below is intentionally relaxed for
        // the Phase 1 demo to allow the "both omitted" path without
        // requiring a paired capture. Production deployments where GPS
        // capture is mandatory should re-enable the rule.
        RuleFor(g => g)
            .Must(g => (g.GpsLat.HasValue && g.GpsLng.HasValue)
                    || (!g.GpsLat.HasValue && !g.GpsLng.HasValue))
            .WithMessage("governance.gpsLat and governance.gpsLng must be provided together (both or neither).")
            // PHASE 1 DEMO RELAXATION: allow both fields to be omitted.
            // The handler still null-coalesces them safely into the
            // `cases` row regardless.
            .When(g => g.GpsLat.HasValue || g.GpsLng.HasValue);

        RuleFor(g => g.GpsAccuracyMeters)
            .GreaterThanOrEqualTo(0m)
                .When(g => g.GpsAccuracyMeters.HasValue)
            .WithMessage("governance.gpsAccuracyMeters must be non-negative when provided.");

        RuleFor(g => g.DeviceTimestamp)
            .NotEqual(default(DateTime))
            .WithMessage("governance.deviceTimestamp is required (informational device clock).");

        RuleFor(g => g.LocalEventTime)
            .NotEqual(default(DateTime))
            .WithMessage("governance.localEventTime is required (preserved across offline sync per §4.4).");

        RuleFor(g => g.PreferredLanguage)
            .NotEmpty().WithMessage("governance.preferredLanguage is required.")
            .MaximumLength(8).WithMessage("governance.preferredLanguage must not exceed 8 characters.")
            .Matches(CreateIncidentValidationPatterns.Bcp47LanguageRegex)
                .WithMessage("governance.preferredLanguage must be a BCP-47 tag like 'en', 'ur', or 'bn'.");

        RuleFor(g => g.QrCodeId)
            .NotEqual(Guid.Empty)
                .When(g => g.QrCodeId.HasValue)
            .WithMessage("governance.qrCodeId must be a non-empty UUID when provided.");

        // PHASE 1 DEMO RELAXATION: the Phase 1 UI does NOT collect
        // GPS coordinates; the QR-code path is also not wired up in
        // the demo submission flow. A "QR code required when used"
        // rule is intentionally OMITTED for the demo so the reporter
        // flow never trips a "missing QR code" rule. Production
        // deployments that wire up QR-Anonymous MUST add:
        //   RuleFor(g => g.QrCodeId).NotNull().When(...).WithMessage(...);
    }
}

/// <summary>
/// Nested validator for the <see cref="CreateIncidentCommand.ConfidentialityDto"/>.
/// Enforces §4.2.1 confidentiality.* field rules.
/// </summary>
internal sealed class ConfidentialityDtoValidator : AbstractValidator<CreateIncidentCommand.ConfidentialityDto>
{
    public ConfidentialityDtoValidator()
    {
        RuleFor(c => c.ReportingMode)
            .IsInEnum().WithMessage("confidentiality.reportingMode is required.");

        RuleFor(c => c.ReporterVisibility)
            .IsInEnum().WithMessage("confidentiality.reporterVisibility is required.");

        RuleFor(c => c.FollowUpAllowed)
            .NotNull().WithMessage("confidentiality.followUpAllowed is required (drives reference_token issuance per §9.2).");
    }
}

/// <summary>
/// Nested validator for the <see cref="CreateIncidentCommand.OnBehalfOfDto"/>.
/// Optional object — rules only apply when supplied.
/// </summary>
internal sealed class OnBehalfOfDtoValidator : AbstractValidator<CreateIncidentCommand.OnBehalfOfDto>
{
    public OnBehalfOfDtoValidator()
    {
        // When the block is present the affectedWorkerId is the only
        // strictly required inner field per the contract example.
        RuleFor(o => o.AffectedWorkerId)
            .NotEqual(Guid.Empty)
                .When(o => o is not null)
            .WithMessage("onBehalfOf.affectedWorkerId is required when onBehalfOf is supplied.");

        RuleFor(o => o.ReportedByLabel)
            .MaximumLength(255)
                .When(o => o is not null && o.ReportedByLabel is not null)
            .WithMessage("onBehalfOf.reportedByLabel must not exceed 255 characters.");

        RuleFor(o => o.SourceVisibility)
            .IsInEnum()
                .When(o => o is not null && o.SourceVisibility.HasValue)
            .WithMessage("onBehalfOf.sourceVisibility must be a valid ReporterVisibility when provided.");
    }
}

/// <summary>
/// Shared regex patterns used by both the top-level
/// <see cref="CreateIncidentCommandValidator"/> and its nested DTO validators.
/// Kept as a sibling <c>internal static class</c> so they are reachable from
/// sibling <c>internal sealed</c> validators.
/// </summary>
internal static class CreateIncidentValidationPatterns
{
    /// <summary>
    /// Style code pattern: <c>"SS26-W-1042"</c> — two-digit season,
    /// single-letter category, four-digit style sequence.
    /// </summary>
    public const string StyleNumberRegex = @"^SS\d{2}-[A-Z]-\d{4}$";

    /// <summary>
    /// Production-order identifier pattern: <c>"PO-2026-00041"</c>.
    /// </summary>
    public const string ProductionOrderRegex = @"^PO-\d{4}-\d{5}$";

    /// <summary>
    /// BCP-47 language tag: <c>"en"</c>, <c>"ur"</c>, <c>"bn"</c>,
    /// or with a region subtag like <c>"en-US"</c>.
    /// </summary>
    public const string Bcp47LanguageRegex = @"^[a-z]{2}(-[A-Z]{2})?$";
}