using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FactoryShield.Infrastructure.Data.Configurations;

/// <summary>
/// Fluent-API mapping for the <see cref="Case"/> aggregate root. Targets
/// PostgreSQL via the Npgsql provider.
/// </summary>
/// <remarks>
/// <para>
/// Stores all enum properties as <c>text</c> columns via
/// <see cref="PropertyBuilder.HasConversion{T}"/> +
/// <see cref="ValueConverter"/>; this matches the API contract's
/// UPPER_SNAKE_CASE wire values so the database is human-readable in
/// <c>psql</c> output and case-format audits (§2, §12.3).
/// </para>
/// <para>
/// DateTime columns map to <c>timestamp with time zone</c> (Postgres
/// <c>timestamptz</c>). UTC normalization happens in
/// <see cref="FactoryShieldDbContext.SaveChangesAsync"/>; this configuration
/// only declares the column type.
/// </para>
/// <para>
/// The 1:1 relationships to <see cref="RmgContext"/> and
/// <see cref="BusinessImpact"/> use the dependent side's
/// <c>CaseId</c> as a unique foreign key; the dependent PKs remain their
/// own surrogate <c>Id</c>. The dependent rows are deleted on cascade —
/// the case lifecycle always treats them as parts of the same aggregate.
/// </para>
/// <para>
/// Optimistic concurrency for the explicit <c>expectedVersion</c> token
/// uses the C# <see cref="Case.Version"/> property mapped to a Postgres
/// <c>bigint</c>; the underlying PostgreSQL <c>xmin</c> system column is
/// also wired via <see cref="PropertyBuilder.IsConcurrencyToken"/> as a
/// defense-in-depth token to detect raw SQL writes that bypass EF
/// tracking.
/// </para>
/// </remarks>
public class CaseConfiguration : IEntityTypeConfiguration<Case>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Case> builder)
    {
        if (builder is null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        // ── Table / schema ───────────────────────────────────────────────
        builder.ToTable("cases", schema: "factoryshield");

        // ── Primary key ──────────────────────────────────────────────────
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever(); // server generates via application code

        // ── Concurrency tokens ───────────────────────────────────────────
        // Application-level optimistic concurrency. The API contract's
        // expectedVersion maps directly to this integer; the DB never
        // increments it implicitly.
        builder.Property(c => c.Version)
            .HasColumnName("version")
            .HasColumnType("bigint")
            .IsConcurrencyToken()
            .HasDefaultValue(0L);

        // Defense-in-depth: tie EF's tracked concurrency to Postgres's
        // xmin system column so out-of-band SQL writes are also detected.
        // Npgsql 10 / EF Core 10 map a shadow uint property named "xmin"
        // to the PostgreSQL system column and treat it as a row version.
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // ── Identity / opaque tokens ──────────────────────────────────────
        builder.Property(c => c.ReferenceToken)
            .HasColumnName("reference_token")
            .HasMaxLength(16)
            .IsUnicode(false)
            .IsFixedLength();

        builder.Property(c => c.IdempotencyKey)
            .HasColumnName("idempotency_key")
            .HasColumnType("uuid");

        // ── Reporter-submitted basics ────────────────────────────────────
        builder.Property(c => c.Category)
            .HasColumnName("category")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(c => c.Severity)
            .HasColumnName("severity")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(c => c.ShortDescription)
            .HasColumnName("short_description")
            .HasMaxLength(160)
            .IsRequired();

        builder.Property(c => c.LongDescription)
            .HasColumnName("long_description")
            .HasMaxLength(2000);

        // ── Location ──────────────────────────────────────────────────────
        builder.Property(c => c.FacilityId)
            .HasColumnName("facility_id")
            .HasColumnType("uuid")
            .IsRequired();

        builder.Property(c => c.Department)
            .HasColumnName("department")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(c => c.SectionId)
            .HasColumnName("section_id")
            .HasColumnType("uuid");

        builder.Property(c => c.LineId)
            .HasColumnName("line_id")
            .HasColumnType("uuid");

        builder.Property(c => c.MachineId)
            .HasColumnName("machine_id")
            .HasColumnType("uuid");

        builder.Property(c => c.LocationText)
            .HasColumnName("location_text")
            .HasMaxLength(255);

        // ── Offline-sync fields ───────────────────────────────────────────
        builder.Property(c => c.LocalDraftId)
            .HasColumnName("local_draft_id")
            .HasMaxLength(64);

        builder.Property(c => c.DeviceId)
            .HasColumnName("device_id")
            .HasColumnType("uuid");

        builder.Property(c => c.OfflinePayloadHash)
            .HasColumnName("offline_payload_hash")
            .HasMaxLength(128);

        builder.Property(c => c.LocalEventTime)
            .HasColumnName("local_event_time")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(c => c.DeviceTimestamp)
            .HasColumnName("device_timestamp")
            .HasColumnType("timestamptz");

        builder.Property(c => c.SyncAttemptCount)
            .HasColumnName("sync_attempt_count")
            .HasColumnType("integer");

        builder.Property(c => c.LastSyncError)
            .HasColumnName("last_sync_error")
            .HasMaxLength(1000);

        // ── Governance & reporter identity ────────────────────────────────
        builder.Property(c => c.ReporterMode)
            .HasColumnName("reporter_mode")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(c => c.ReportingMode)
            .HasColumnName("reporting_mode")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(c => c.ReporterVisibility)
            .HasColumnName("reporter_visibility")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(c => c.FollowUpAllowed)
            .HasColumnName("follow_up_allowed")
            .HasColumnType("boolean")
            .IsRequired();

        builder.Property(c => c.GpsLat)
            .HasColumnName("gps_lat")
            .HasColumnType("numeric(9,6)");

        builder.Property(c => c.GpsLng)
            .HasColumnName("gps_lng")
            .HasColumnType("numeric(9,6)");

        builder.Property(c => c.GpsAccuracyMeters)
            .HasColumnName("gps_accuracy_meters")
            .HasColumnType("numeric(6,2)");

        builder.Property(c => c.PreferredLanguage)
            .HasColumnName("preferred_language")
            .HasMaxLength(5)
            .IsUnicode(false)
            .IsRequired();

        builder.Property(c => c.QrCodeId)
            .HasColumnName("qr_code_id")
            .HasColumnType("uuid");

        builder.Property(c => c.ReporterId)
            .HasColumnName("reporter_id")
            .HasColumnType("uuid");

        builder.Property(c => c.DeviceFingerprintHash)
            .HasColumnName("device_fingerprint_hash")
            .HasMaxLength(128);

        // ── On-behalf-of block (Epic 1 US-8) ─────────────────────────────
        builder.Property(c => c.AffectedWorkerId)
            .HasColumnName("affected_worker_id")
            .HasColumnType("uuid");

        builder.Property(c => c.ReportedByLabel)
            .HasColumnName("reported_by_label")
            .HasMaxLength(255);

        builder.Property(c => c.ReportOnBehalf)
            .HasColumnName("report_on_behalf")
            .HasColumnType("boolean")
            .IsRequired();

        builder.Property(c => c.VerbalReportReceivedAt)
            .HasColumnName("verbal_report_received_at")
            .HasColumnType("timestamptz");

        builder.Property(c => c.SourceVisibility)
            .HasColumnName("source_visibility")
            .HasConversion<string>()
            .HasMaxLength(16);

        // ── Lifecycle / routing / claim ───────────────────────────────────
        builder.Property(c => c.State)
            .HasColumnName("state")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(c => c.RoutedToLevel)
            .HasColumnName("routed_to_level")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(c => c.RoutedToRole)
            .HasColumnName("routed_to_role")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(c => c.ClaimedBy)
            .HasColumnName("claimed_by")
            .HasColumnType("uuid");

        builder.Property(c => c.ClaimedAt)
            .HasColumnName("claimed_at")
            .HasColumnType("timestamptz");

        // ── SLA clocks ───────────────────────────────────────────────────
        builder.Property(c => c.SubmittedAt)
            .HasColumnName("submitted_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(c => c.TriagedAt)
            .HasColumnName("triaged_at")
            .HasColumnType("timestamptz");

        builder.Property(c => c.AssignedAt)
            .HasColumnName("assigned_at")
            .HasColumnType("timestamptz");

        builder.Property(c => c.LastUpdatedAt)
            .HasColumnName("last_updated_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(c => c.TriageSlaDueAt)
            .HasColumnName("triage_sla_due_at")
            .HasColumnType("timestamptz");

        builder.Property(c => c.AssignmentSlaDueAt)
            .HasColumnName("assignment_sla_due_at")
            .HasColumnType("timestamptz");

        builder.Property(c => c.ResolutionSlaDueAt)
            .HasColumnName("resolution_sla_due_at")
            .HasColumnType("timestamptz");

        // ── Audit / lineage ──────────────────────────────────────────────
        builder.Property(c => c.TenantId)
            .HasColumnName("tenant_id")
            .HasColumnType("uuid")
            .IsRequired();

        // ── 1:1 navigations ─────────────────────────────────────────────
        // RmgContext: optional on Case, unique 1:1 on CaseId.
        builder.HasOne(c => c.RmgContext)
            .WithOne(r => r.Case)
            .HasForeignKey<RmgContext>(r => r.CaseId)
            .OnDelete(DeleteBehavior.Cascade);

        // BusinessImpact: optional on Case, unique 1:1 on CaseId.
        builder.HasOne(c => c.BusinessImpact)
            .WithOne(b => b.Case)
            .HasForeignKey<BusinessImpact>(b => b.CaseId)
            .OnDelete(DeleteBehavior.Cascade);

        // ── Indexes ──────────────────────────────────────────────────────
        builder.HasIndex(c => c.TenantId)
            .HasDatabaseName("ix_cases_tenant_id");

        builder.HasIndex(c => c.State)
            .HasDatabaseName("ix_cases_state");

        builder.HasIndex(c => c.Severity)
            .HasDatabaseName("ix_cases_severity");

        builder.HasIndex(c => c.RoutedToLevel)
            .HasDatabaseName("ix_cases_routed_to_level");

        builder.HasIndex(c => c.ClaimedBy)
            .HasDatabaseName("ix_cases_claimed_by");

        builder.HasIndex(c => c.FacilityId)
            .HasDatabaseName("ix_cases_facility_id");

        builder.HasIndex(c => c.SubmittedAt)
            .HasDatabaseName("ix_cases_submitted_at");

        builder.HasIndex(c => c.TriageSlaDueAt)
            .HasDatabaseName("ix_cases_triage_sla_due_at");

        builder.HasIndex(c => c.ReferenceToken)
            .IsUnique()
            .HasDatabaseName("ux_cases_reference_token")
            .HasFilter("\"reference_token\" IS NOT NULL");

        // Offline-sync dedupe (§4.3.2):
        //   same (tenant_id, offline_payload_hash) → DUPLICATE
        builder.HasIndex(c => new { c.TenantId, c.OfflinePayloadHash })
            .IsUnique()
            .HasDatabaseName("ux_cases_tenant_offline_payload_hash")
            .HasFilter("\"offline_payload_hash\" IS NOT NULL");

        // Offline-sync dedupe (alternate path):
        //   same (tenant_id, reporter_id, local_draft_id) → DUPLICATE
        builder.HasIndex(c => new { c.TenantId, c.ReporterId, c.LocalDraftId })
            .IsUnique()
            .HasDatabaseName("ux_cases_tenant_reporter_draft")
            .HasFilter("\"local_draft_id\" IS NOT NULL AND \"reporter_id\" IS NOT NULL");

        // Idempotency-Key dedupe (contract §1.5).
        builder.HasIndex(c => c.IdempotencyKey)
            .IsUnique()
            .HasDatabaseName("ux_cases_idempotency_key")
            .HasFilter("\"idempotency_key\" IS NOT NULL");
    }
}