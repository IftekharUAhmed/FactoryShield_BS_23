using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Incidents.Commands.CreateIncident;

/// <summary>
/// CQRS command that creates a new incident (case) on behalf of a Reporter.
/// Shape mirrors the request body of <c>POST /v1/incidents</c>
/// (api-contracts-incident.md §4.2).
/// </summary>
/// <remarks>
/// <para>
/// The command carries only data — it never depends on Infrastructure or
/// API types. The handler (<see cref="CreateIncidentCommandHandler"/>) maps
/// these DTOs onto the Domain aggregate (<see cref="Domain.Entities.Case"/>)
/// and its 1:1 children (<see cref="Domain.Entities.RmgContext"/>,
/// <see cref="Domain.Entities.BusinessImpact"/>).
/// </para>
/// <para>
/// Nested DTOs are kept inside this file because the wire shape is currently
/// only consumed here. If another feature needs the same shape the DTOs
/// should be promoted to a shared record under
/// <c>FactoryShield.Application/Common/Dtos</c>.
/// </para>
/// <para>
/// Attachments: inline <c>attachments[]</c> metadata from §4.2.1 is accepted
/// as data on this command but is not persisted here — attachment rows live
/// in their own aggregate (out of scope for this command). They are exposed
/// to the handler as a read-only list so it can emit pre-signed URLs in the
/// 201 response via a downstream pipeline behavior.
/// </para>
/// </remarks>
public sealed record CreateIncidentCommand : IRequest<Guid>
{
    // ──────────────────────────────────────────────────────────────
    //  Reporter-submitted basics (§4.2.1)
    // ──────────────────────────────────────────────────────────────

    /// <summary>Reporter-chosen initial category; triager may refine at triage (§5).</summary>
    public IncidentCategory Category { get; init; }

    /// <summary>Reporter-supplied severity. Defaults to <see cref="Severity.Low"/> per Epic 1 US-2.</summary>
    public Severity Severity { get; init; }

    /// <summary>Worker-facing headline. Max 160 characters.</summary>
    public string ShortDescription { get; init; } = string.Empty;

    /// <summary>Optional longer detail / voice-to-text transcript. Max 2000 characters.</summary>
    public string? LongDescription { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Composites — mapped onto Case columns by the handler
    // ──────────────────────────────────────────────────────────────

    /// <summary>Structured location payload (§4.2.1 location.* fields).</summary>
    public LocationDto Location { get; init; } = default!;

    /// <summary>RMG business context (§4.2.1 rmgContext.* fields). Optional at submit.</summary>
    public RmgContextDto? RmgContext { get; init; }

    /// <summary>Governance / operational metadata (§4.2.1 governance.* fields).</summary>
    public GovernanceDto Governance { get; init; } = default!;

    /// <summary>Confidentiality / reporting-mode payload (§4.2.1 confidentiality.* fields).</summary>
    public ConfidentialityDto Confidentiality { get; init; } = default!;

    /// <summary>On-behalf-of details (Epic 1 US-8). Optional.</summary>
    public OnBehalfOfDto? OnBehalfOf { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Server-injected context (set by the controller from auth + headers).
    //  These are NOT part of the wire body but are required for persistence.
    // ──────────────────────────────────────────────────────────────

    /// <summary>Authenticated reporter's user ID. Null for guest / anonymous QR reporters.</summary>
    public Guid? ReporterId { get; init; }

    /// <summary>Device fingerprint hash; persisted even in anonymous mode per §3.2.</summary>
    public string? DeviceFingerprintHash { get; init; }

    /// <summary>Tenant (facility) partitioning key.</summary>
    public Guid TenantId { get; init; }

    /// <summary>Idempotency-Key header value (UUID). Enforced upstream by middleware.</summary>
    public Guid? IdempotencyKey { get; init; }

    // ──────────────────────────────────────────────────────────────
    //  Nested DTOs — one-to-one with the §4.2.1 request body.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Structured location payload. Maps onto <c>cases.facility_id</c>,
    /// <c>cases.department</c>, <c>cases.section_id</c>, <c>cases.line_id</c>,
    /// <c>cases.machine_id</c>, and <c>cases.location_text</c>.
    /// </summary>
    public sealed record LocationDto
    {
        public Guid FacilityId { get; init; }
        public RmgDepartment Department { get; init; }
        public Guid? SectionId { get; init; }
        public Guid? LineId { get; init; }
        public Guid? MachineId { get; init; }
        public string? LocationText { get; init; }
    }

    /// <summary>
    /// Ready-Made Garment business context. Maps onto the <c>rmg_context</c>
    /// 1:1 child row (§12.1.11). Optional at submit; mandatory at first triage.
    /// </summary>
    public sealed record RmgContextDto
    {
        public string BuyerName { get; init; } = string.Empty;
        public string StyleNumber { get; init; } = string.Empty;
        public string? ProductionOrderId { get; init; }
        public RmgSubCategory? SubCategory { get; init; }
        public RmgDepartment? Department { get; init; }
        public Guid? LineId { get; init; }
        public RmgContextSource Source { get; init; }
        public decimal? ConfidenceScore { get; init; }
    }

    /// <summary>
    /// Governance / operational metadata. Maps onto the corresponding
    /// <c>cases</c> columns (<c>reporter_mode</c>, <c>gps_*</c>,
    /// <c>device_timestamp</c>, <c>local_event_time</c>,
    /// <c>preferred_language</c>, <c>qr_code_id</c>).
    /// </summary>
    public sealed record GovernanceDto
    {
        public ReporterMode ReporterMode { get; init; }
        public decimal? GpsLat { get; init; }
        public decimal? GpsLng { get; init; }
        public decimal? GpsAccuracyMeters { get; init; }
        public DateTime DeviceTimestamp { get; init; }
        public DateTime LocalEventTime { get; init; }
        public string PreferredLanguage { get; init; } = "en";
        public Guid? QrCodeId { get; init; }
    }

    /// <summary>
    /// Confidentiality / reporting-mode payload. Drives identity visibility
    /// for back-office viewers (§9.2 / §9.3).
    /// </summary>
    public sealed record ConfidentialityDto
    {
        public ReportingMode ReportingMode { get; init; }
        public ReporterVisibility ReporterVisibility { get; init; }
        public bool FollowUpAllowed { get; init; }
    }

    /// <summary>
    /// On-behalf-of payload (Epic 1 US-8). When set, the caller must have
    /// the <c>report_on_behalf</c> permission (otherwise the API layer
    /// returns HTTP 403).
    /// </summary>
    public sealed record OnBehalfOfDto
    {
        public Guid? AffectedWorkerId { get; init; }
        public string? ReportedByLabel { get; init; }
        public DateTime? VerbalReportReceivedAt { get; init; }
        public ReporterVisibility? SourceVisibility { get; init; }
    }
}