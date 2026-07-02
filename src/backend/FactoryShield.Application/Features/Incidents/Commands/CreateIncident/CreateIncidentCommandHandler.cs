using System.Security.Cryptography;
using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using FactoryShield.Domain.Exceptions;
using MediatR;

namespace FactoryShield.Application.Features.Incidents.Commands.CreateIncident;

/// <summary>
/// Handles <see cref="CreateIncidentCommand"/> by materialising a new
/// <see cref="Case"/> aggregate (and its optional 1:1 children) into the
/// FactoryShield persistence store.
/// </summary>
/// <remarks>
/// <para>
/// Responsibilities:
/// </para>
/// <list type="bullet">
///   <item>Generate the server-side surrogate key (<see cref="Case.Id"/>).</item>
///   <item>Stamp the server-authoritative timestamps (<c>SubmittedAt</c>,
///         <c>LastUpdatedAt</c>).</item>
///   <item>Set the initial lifecycle state to <see cref="CaseState.Submitted"/>.</item>
///   <item>Issue a <c>referenceToken</c> when <c>FollowUpAllowed = true</c> (§9.2).</item>
///   <item>Map the optional <c>rmgContext</c> block onto an
///         <see cref="RmgContext"/> row, defaulting <c>Department</c> from
///         <c>location.department</c> when the client omitted it.</item>
///   <item>Persist via the <see cref="IUnitOfWork"/> and return the new
///         <c>IncidentId</c>.</item>
/// </list>
/// <para>
/// Out of scope (delegated to pipeline behaviors / downstream handlers):
/// </para>
/// <list type="bullet">
///   <item>SLA due-at calculation.</item>
///   <item>Initial routing target selection.</item>
///   <item>Notification fan-out (§13).</item>
///   <item>Attachment upload URL signing.</item>
///   <item>Emitting the <c>audit_event</c> for <c>INCIDENT_SUBMITTED</c>
///         (performed by an EF Core interceptor in the Infrastructure layer).</item>
/// </list>
/// </remarks>
public sealed class CreateIncidentCommandHandler
    : IRequestHandler<CreateIncidentCommand, Guid>
{
    private readonly ICaseRepository _caseRepository;
    private readonly IUnitOfWork _unitOfWork;

    /// <summary>
    /// Creates a new instance of <see cref="CreateIncidentCommandHandler"/>.
    /// </summary>
    /// <param name="caseRepository">
    /// Repository for the <see cref="Case"/> aggregate. Owned by the request scope.
    /// </param>
    /// <param name="unitOfWork">
    /// Unit-of-work that flushes tracked changes atomically. Owned by the request scope.
    /// </param>
    public CreateIncidentCommandHandler(
        ICaseRepository caseRepository,
        IUnitOfWork unitOfWork)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
        _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
    }

    /// <inheritdoc />
    public async Task<Guid> Handle(
        CreateIncidentCommand request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = DateTime.UtcNow;
        var incidentId = Guid.NewGuid();

        // ────────────────────────────────────────────────────────────
        //  PHASE 1 DEMO DEFAULT-FALLBACK
        //
        //  The controller decorates the command with the JWT
        //  `tenant_id` claim. When a demo reporter submits without
        //  a tenant claim (e.g., a guest-session / integration-test
        //  path) the claim is null and the controller sets
        //  `TenantId = Guid.Empty`. The validator would normally
        //  reject that, but for the Phase 1 demo we default to the
        //  same synthetic tenant the AuthController mints so the
        //  insert always lands in the demo tenant's row space.
        //
        //  Production deployments that require a strict tenant
        //  claim MUST remove this fallback AND re-enable the
        //  `RuleFor(c => c.TenantId).NotEqual(Guid.Empty)` rule
        //  in CreateIncidentCommandValidator.
        // ────────────────────────────────────────────────────────────
        var effectiveTenantId = request.TenantId == Guid.Empty
            ? Guid.Parse("11111111-1111-1111-1111-111111111111")
            : request.TenantId;

        // ────────────────────────────────────────────────────────────
        //  1. Build the Case aggregate root (§12.1.1)
        // ────────────────────────────────────────────────────────────
        var caseEntity = new Case
        {
            Id = incidentId,

            // Concurrency starts at 0; every write bumps it.
            Version = 0,

            // Reference token: opaque 16-char string, issued only when the
            // reporter opted into follow-up (§9.2).
            ReferenceToken = request.Confidentiality.FollowUpAllowed
                ? GenerateReferenceToken()
                : null,

            // Reporter-submitted basics (§4.2.1).
            Category = request.Category,
            Severity = request.Severity,
            ShortDescription = request.ShortDescription.Trim(),
            LongDescription = string.IsNullOrWhiteSpace(request.LongDescription)
                ? null
                : request.LongDescription.Trim(),

            // Location columns (denormalised onto the Case for query simplicity).
            // When the reporter did not supply a facilityId, default it to
            // the tenantId so the row remains tenant-scoped on read paths
            // (Universal-Factory posture — small facilities / contractor
            // sites may not yet have a structured facility id).
            FacilityId = request.Location.FacilityId == Guid.Empty
                ? effectiveTenantId
                : request.Location.FacilityId,
            Department = request.Location.Department,
            SectionId = request.Location.SectionId,
            LineId = request.Location.LineId,
            MachineId = request.Location.MachineId,
            LocationText = string.IsNullOrWhiteSpace(request.Location.LocationText)
                ? null
                : request.Location.LocationText.Trim(),

            // Offline sync fields (null for the online path; populated on the
            // bulk /v1/incidents/sync path).
            LocalDraftId = null,
            DeviceId = null,
            OfflinePayloadHash = null,
            SyncAttemptCount = null,
            LastSyncError = null,

            // Governance block (§4.2.1 governance.*).
            ReporterMode = request.Governance.ReporterMode,
            ReportingMode = request.Confidentiality.ReportingMode,
            ReporterVisibility = request.Confidentiality.ReporterVisibility,
            FollowUpAllowed = request.Confidentiality.FollowUpAllowed,
            GpsLat = request.Governance.GpsLat,
            GpsLng = request.Governance.GpsLng,
            GpsAccuracyMeters = request.Governance.GpsAccuracyMeters,
            // PHASE 1 DEMO DEFAULT-FALLBACK: if the binding produced
            // a `default(DateTime)` (e.g., a malformed wire timestamp
            // that the binder silently dropped to `0001-01-01`), fall
            // back to `now` so the INSERT never lands with a
            // pre-historic timestamp. Production deployments that
            // require a strict device-supplied timestamp MUST remove
            // this fallback AND re-enable the
            // `RuleFor(g => g.DeviceTimestamp).NotEqual(default(DateTime))`
            // rule in CreateIncidentCommandValidator.
            DeviceTimestamp = request.Governance.DeviceTimestamp == default
                ? now
                : ToUtc(request.Governance.DeviceTimestamp),
            LocalEventTime = request.Governance.LocalEventTime == default
                ? now
                : ToUtc(request.Governance.LocalEventTime),
            PreferredLanguage = string.IsNullOrWhiteSpace(request.Governance.PreferredLanguage)
                ? "en"
                : request.Governance.PreferredLanguage,
            QrCodeId = request.Governance.QrCodeId,

            // Reporter identity (§3.2 + §9.2 / §9.3).
            ReporterId = request.ReporterId,
            DeviceFingerprintHash = request.DeviceFingerprintHash,

            // On-behalf-of block (Epic 1 US-8).
            AffectedWorkerId = request.OnBehalfOf?.AffectedWorkerId,
            ReportedByLabel = request.OnBehalfOf?.ReportedByLabel,
            ReportOnBehalf = request.OnBehalfOf is not null,
            VerbalReportReceivedAt = request.OnBehalfOf?.VerbalReportReceivedAt is { } verbal
                ? ToUtc(verbal)
                : null,
            SourceVisibility = request.OnBehalfOf?.SourceVisibility,

            // Lifecycle — server sets these authoritatively.
            State = CaseState.Submitted,
            RoutedToLevel = null,     // set by the routing pipeline behavior
            RoutedToRole = null,      // set by the routing pipeline behavior
            ClaimedBy = null,
            ClaimedAt = null,
            IdempotencyKey = request.IdempotencyKey,

            // SLA clocks — computed by the SLA-matrix pipeline behavior from
            // severity + sla_matrix_version.
            SubmittedAt = now,
            TriagedAt = null,
            AssignedAt = null,
            LastUpdatedAt = now,
            TriageSlaDueAt = null,
            AssignmentSlaDueAt = null,
            ResolutionSlaDueAt = null,

            // Audit / lineage.
            TenantId = effectiveTenantId,
            RowVersion = null,        // populated by the DB on INSERT
        };

        // ────────────────────────────────────────────────────────────
        //  2. Attach the optional RMG context row (§12.1.11)
        // ────────────────────────────────────────────────────────────
        if (request.RmgContext is { } rmg)
        {
            caseEntity.RmgContext = new RmgContext
            {
                Id = Guid.NewGuid(),
                CaseId = caseEntity.Id,
                BuyerName = rmg.BuyerName.Trim(),
                StyleNumber = rmg.StyleNumber.Trim(),
                ProductionOrderId = rmg.ProductionOrderId?.Trim(),
                SubCategory = rmg.SubCategory,
                // Default RmgContext.Department from location.department when the
                // client omitted it (per §4.2.1 contract note).
                Department = rmg.Department ?? caseEntity.Department,
                LineId = rmg.LineId ?? caseEntity.LineId,
                PopulatedAt = now,
                PopulatedBy = request.ReporterId,
                Source = rmg.Source,
                ConfidenceScore = rmg.ConfidenceScore,
                RowVersion = null,
            };
        }

        // ────────────────────────────────────────────────────────────
        //  3. Persist atomically.
        //     Adding the Case aggregate root with its populated
        //     RmgContext navigation causes the EF Core implementation
        //     to INSERT both rows in the same transaction.
        //
        //     The `UnitOfWork` implementation wraps the EF Core
        //     `DbUpdateException` and rethrows it as an
        //     `UnprocessableEntityException` carrying the inner
        //     Postgres message — without that rewrap the API client
        //     sees the generic "An error occurred while saving the
        //     entity changes" envelope and cannot tell whether the
        //     failure was a FK violation, a column-length truncation,
        //     or a not-null constraint. Catching the typed
        //     `UnprocessableEntityException` here lets us forward
        //     the precise message — including which column /
        //     constraint / length was violated — without the handler
        //     having to take a hard dependency on the EF Core types
        //     in the Application layer (Clean Architecture boundary
        //     preserved).
        // ────────────────────────────────────────────────────────────
        await _caseRepository.AddAsync(caseEntity, cancellationToken).ConfigureAwait(false);

        // Defensive truncation: ReferenceToken column is CHAR(16) fixed-length.
        // The generator above already produces exactly 16 chars, but we
        // belt-and-braces truncate here so any future refactor can never
        // crash the database with `22001: value too long for type character(16)`.
        if (caseEntity.ReferenceToken is { Length: > 16 } rt)
        {
            caseEntity.ReferenceToken = rt.Substring(0, 16);
        }

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateWrappedException ex)
        {
            // Surface the inner Postgres exception. The middleware
            // will translate this into an HTTP 422 with the precise
            // message (`null value in column "x" violates not-null
            // constraint`, `value too long for type character
            // varying(32)`, `insert or update on table "cases"
            // violates foreign key constraint "fk_..."`, etc.).
            throw new UnprocessableEntityException(
                $"DB rejected insert for case {caseEntity.Id}: {ex.InnerMessage}");
        }

        return caseEntity.Id;
    }

    // ────────────────────────────────────────────────────────────
    //  Helpers
    // ────────────────────────────────────────────────────────────

    /// <summary>
    /// Generates the 16-character reporter-visible reference token issued when
    /// <c>confidentiality.followUpAllowed = true</c> (§9.2).
    /// </summary>
    /// <remarks>
    /// The token uses a URL-safe uppercase alphabet (<c>A-Z 0-9</c>) with
    /// hyphens for readability. It is generated from
    /// <see cref="RandomNumberGenerator"/> so it is independent of the
    /// reporter identity and unguessable.
    /// </remarks>
    private static string GenerateReferenceToken()
    {
        // No 0/O/1/I confusion.
        // The column is fixed-length CHAR(16) (IsFixedLength, HasMaxLength(16)),
        // so the token MUST be exactly 16 characters with NO hyphens. The
        // previous 4×4 grouped "XXXX-XXXX-XXXX-XXXX" format (19 chars) crashed
        // Postgres with `22001: value too long for type character(16)`.
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);

        // 16 contiguous characters: e.g., "A2B3C4D5E6F7G8H9".
        var chars = new char[16];
        for (var i = 0; i < 16; i++)
        {
            chars[i] = alphabet[bytes[i] % alphabet.Length];
        }

        return new string(chars);
    }

    /// <summary>
    /// Normalises any inbound <see cref="DateTime"/> to
    /// <see cref="DateTimeKind.Utc"/>. <see cref="DateTimeKind.Unspecified"/>
    /// values are assumed to already be UTC.
    /// </summary>
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}