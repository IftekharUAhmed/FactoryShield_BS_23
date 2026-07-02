using FactoryShield.Domain.Enums;

namespace FactoryShield.Domain.Entities;

/// <summary>
/// Aggregate root for an incident case. Centralizes the reporter-submitted
/// payload, RMG and governance metadata, confidentiality protections, and the
/// server-enforced lifecycle state machine (Monitoring &amp; Governance Spec §2).
/// </summary>
/// <remarks>
/// <para>
/// This entity is a pure POCO with no EF Core data annotations. All
/// mapping configuration (column types, indexes, <c>rowversion</c>,
/// unique constraints, value comparers for <c>Location</c> /
/// <c>Governance</c> / <c>Confidentiality</c>) lives in the Infrastructure
/// layer via Fluent API or
/// <c>IEntityTypeConfiguration&lt;Case&gt;</c>.
/// </para>
/// <para>
/// Persisted as the <c>cases</c> table. State transitions are enforced at
/// the application + database level (§2.2). The 1:1 child rows
/// (<see cref="RmgContext"/>, <see cref="BusinessImpact"/>) are upserted
/// during Triage rather than inserted fresh on every refinement.
/// </para>
/// </remarks>
public class Case
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Server-generated surrogate primary key (UUID v4). The opaque
    /// <c>incidentId</c> returned to the client and surfaced in URLs and
    /// timeline events.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Optimistic concurrency token. Required on the
    /// <c>POST /v1/incidents/{id}/triage</c> request as
    /// <c>expectedVersion</c>; a stale token returns HTTP 409 (contract §5.1.4).
    /// </summary>
    public long Version { get; set; }

    /// <summary>
    /// 16-character opaque reference token returned to the reporter when
    /// <c>confidentiality.followUpAllowed = true</c>. Used in the URL path
    /// for anonymous status lookups (§9.2). Generated server-side; never
    /// derived from the reporter identity.
    /// </summary>
    public string? ReferenceToken { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Reporter-submitted basics
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Reporter-chosen initial category. Refined by the supervisor at
    /// triage (and again at Approver Epic 2 §US-6).
    /// </summary>
    public IncidentCategory Category { get; set; }

    /// <summary>
    /// Reporter-supplied severity. Defaults to <see cref="Severity.Low"/>
    /// per Epic 1 US-2. Drives SLA matrix lookup (§4.2, §7.1).
    /// </summary>
    public Severity Severity { get; set; }

    /// <summary>
    /// Worker-facing headline. Max 160 characters per the contract.
    /// </summary>
    public string ShortDescription { get; set; } = string.Empty;

    /// <summary>
    /// Optional longer detail / voice-to-text transcript. Max 2000 characters.
    /// </summary>
    public string? LongDescription { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Location (Composite — could be a value object in a richer design;
    //  modeled as owned properties here for EF Core simplicity)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Facility the incident occurred at.
    /// </summary>
    public Guid FacilityId { get; set; }

    /// <summary>
    /// Production department.
    /// </summary>
    public RmgDepartment Department { get; set; }

    /// <summary>
    /// Section within the facility. Prefilled from QR (§20) or manual.
    /// </summary>
    public Guid? SectionId { get; set; }

    /// <summary>
    /// Line within the section.
    /// </summary>
    public Guid? LineId { get; set; }

    /// <summary>
    /// Machine / equipment identifier, when applicable.
    /// </summary>
    public Guid? MachineId { get; set; }

    /// <summary>
    /// Free-text location fallback when structured fields are unavailable
    /// (Epic 1 US-6). Max 255 characters.
    /// </summary>
    public string? LocationText { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Offline sync (Epic 1 US-4 / §8)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Client-generated local draft identifier. Opaque to the server;
    /// unique per device. Used together with <see cref="OfflinePayloadHash"/>
    /// for idempotent bulk sync (§4.3.2 dedupe rule).
    /// </summary>
    public string? LocalDraftId { get; set; }

    /// <summary>
    /// Client device identifier; stable per physical device. Supports dedupe
    /// across retries.
    /// </summary>
    public Guid? DeviceId { get; set; }

    /// <summary>
    /// SHA-256 of the canonicalized payload at submit time. Used to detect
    /// duplicate syncs of the same draft.
    /// </summary>
    public string? OfflinePayloadHash { get; set; }

    /// <summary>
    /// Local event time — the moment the incident actually occurred in the
    /// reporter's local timezone. Preserved through offline sync so
    /// reporters are not penalized for offline dwell (§4.4 GrillMe row).
    /// </summary>
    public DateTime LocalEventTime { get; set; }

    /// <summary>
    /// Reporter's device clock at capture time. Informational only — the
    /// server clock is authoritative for SLA (§4.4 GrillMe row).
    /// </summary>
    public DateTime? DeviceTimestamp { get; set; }

    /// <summary>
    /// Number of sync attempts reported by the client. Used in dedupe and
    /// for backoff at the §8 monitoring layer.
    /// </summary>
    public int? SyncAttemptCount { get; set; }

    /// <summary>
    /// Most recent sync error message reported by the client.
    /// </summary>
    public string? LastSyncError { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Governance & RMG (Reporter context — drives analytics + KPIs)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// How the reporter reached FactoryShield at submission time.
    /// Drives identity visibility and audit routing.
    /// </summary>
    public ReporterMode ReporterMode { get; set; }

    /// <summary>
    /// Privacy classification of the report. Drives identity masking for
    /// non-authorized viewers (§9.2 / §9.3).
    /// </summary>
    public ReportingMode ReportingMode { get; set; }

    /// <summary>
    /// Whether the reporter identity fields render for a particular viewer.
    /// Driven by <see cref="ReportingMode"/> + viewer role.
    /// </summary>
    public ReporterVisibility ReporterVisibility { get; set; }

    /// <summary>
    /// True when the reporter opted in to receive a reference token for
    /// status follow-up (Anonymous reporting still allows follow-up).
    /// </summary>
    public bool FollowUpAllowed { get; set; }

    /// <summary>
    /// GPS latitude in decimal degrees. Auto-captured on device per Epic 1 §3.4.
    /// Server-side geofence plausibility is derived at read time, not stored.
    /// </summary>
    public decimal? GpsLat { get; set; }

    /// <summary>
    /// GPS longitude in decimal degrees.
    /// </summary>
    public decimal? GpsLng { get; set; }

    /// <summary>
    /// Reported by-device GPS accuracy in meters.
    /// </summary>
    public decimal? GpsAccuracyMeters { get; set; }

    /// <summary>
    /// BCP-47 language tag for UI and notification templating (§13.5).
    /// </summary>
    public string PreferredLanguage { get; set; } = "en";

    /// <summary>
    /// Entry QR code identifier when access was via QR (§20).
    /// </summary>
    public Guid? QrCodeId { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Reporter identity (null/masked for anonymous + confidential)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Authenticated reporter's user ID. Null for guest / anonymous QR / on-behalf reporters.
    /// </summary>
    public Guid? ReporterId { get; set; }

    /// <summary>
    /// Device fingerprint hash for the reporter's device. NEVER the raw fingerprint.
    /// Used for abuse-trend analytics; persisted even in anonymous mode per §3.2.
    /// </summary>
    public string? DeviceFingerprintHash { get; set; }

    /// <summary>
    /// Affected-worker identifier when the reporter is filing on behalf of
    /// someone else (Epic 1 US-8). Visibility follows the same confidentiality
    /// rules as the reporter identity.
    /// </summary>
    public Guid? AffectedWorkerId { get; set; }

    /// <summary>
    /// Free-text label for the worker who verbally reported the incident
    /// (e.g., "Line Leader — Asma Bibi").
    /// </summary>
    public string? ReportedByLabel { get; set; }

    /// <summary>
    /// True when the reporter is authorized to file on behalf of another worker.
    /// </summary>
    public bool ReportOnBehalf { get; set; }

    /// <summary>
    /// Timestamp at which a verbal report was received in person.
    /// </summary>
    public DateTime? VerbalReportReceivedAt { get; set; }

    /// <summary>
    /// Visibility classification for the on-behalf source worker.
    /// </summary>
    public ReporterVisibility? SourceVisibility { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Lifecycle / routing / claim (Approver Epic 2 §US-1 / §US-2)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Current lifecycle state. Server-enforced transitions only (§2.2).
    /// </summary>
    public CaseState State { get; set; }

    /// <summary>
    /// Initial routing target — the approval level this case currently
    /// belongs to. Set at submit; updated when category / severity is
    /// reclassified and routes between levels (§US-6 loop-guard).
    /// </summary>
    public ApprovalLevel? RoutedToLevel { get; set; }

    /// <summary>
    /// Initial routing target — the approver role the case currently
    /// belongs to.
    /// </summary>
    public ApproverRole? RoutedToRole { get; set; }

    /// <summary>
    /// Approver user who currently claims this case (Approver Epic 2 §US-2).
    /// Null when unclaimed.
    /// </summary>
    public Guid? ClaimedBy { get; set; }

    /// <summary>
    /// Timestamp at which the current claim was placed.
    /// </summary>
    public DateTime? ClaimedAt { get; set; }

    /// <summary>
    /// Optional idempotency key echoed back by the client to guard against
    /// duplicate mutations (e.g., double-submit). Index maintained by
    /// Infrastructure.
    /// </summary>
    public Guid? IdempotencyKey { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  SLA clocks (Monitoring & Governance §4)
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Server-authoritative submit timestamp. The Triage Clock starts here.
    /// </summary>
    public DateTime SubmittedAt { get; set; }

    /// <summary>
    /// Timestamp the case entered <see cref="CaseState.Triaged"/>.
    /// Triage Clock stops here; Assignment Clock starts here.
    /// </summary>
    public DateTime? TriagedAt { get; set; }

    /// <summary>
    /// Timestamp the case entered <see cref="CaseState.Assigned"/>.
    /// Assignment Clock stops here; Resolution Clock starts here.
    /// </summary>
    public DateTime? AssignedAt { get; set; }

    /// <summary>
    /// Timestamp of the most recent authoritative state or activity change.
    /// </summary>
    public DateTime LastUpdatedAt { get; set; }

    /// <summary>
    /// SLA deadline for the Triage Clock. Derived from the active
    /// <c>sla_matrix_version</c> and current severity.
    /// </summary>
    public DateTime? TriageSlaDueAt { get; set; }

    /// <summary>
    /// SLA deadline for the Assignment Clock.
    /// </summary>
    public DateTime? AssignmentSlaDueAt { get; set; }

    /// <summary>
    /// SLA deadline for the end-to-end Resolution Clock.
    /// </summary>
    public DateTime? ResolutionSlaDueAt { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Audit / lineage
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Facility tenant identifier. Multi-tenant partitioning key.
    /// </summary>
    public Guid TenantId { get; set; }

    /// <summary>
    /// Optimistic-concurrency rowversion for the underlying row. Mirrored
    /// alongside <see cref="Version"/> — Infrastructure wires this as the
    /// SQL Server <c>rowversion</c> / PG <c>xmin</c> column.
    /// </summary>
    public byte[]? RowVersion { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Navigation collections
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The 1:1 RMG context row attached to this case. Null until first
    /// populated (§12.1.11). Upserted on triage.
    /// </summary>
    public RmgContext? RmgContext { get; set; }

    /// <summary>
    /// The 1:1 business impact row attached to this case. Optional at
    /// submit; mandatory at first triage (§12.1.12). Refined at later stages.
    /// </summary>
    public BusinessImpact? BusinessImpact { get; set; }
}