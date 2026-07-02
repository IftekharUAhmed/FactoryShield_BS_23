using FactoryShield.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FactoryShield.Infrastructure.Data.Configurations;

/// <summary>
/// Fluent-API mapping for <see cref="ApprovalEvent"/>. Targets
/// PostgreSQL via the Npgsql provider; enums stored as <c>text</c>
/// columns matching the API contract's UPPER_SNAKE_CASE wire values.
/// </summary>
/// <remarks>
/// <para>
/// Maps to the <c>approval_event</c> table (Monitoring §12.1.10).
/// INSERT-only at the DB role level (NFR-SEC-05): the Infrastructure
/// migration installs a deny-<c>UPDATE</c>-<c>DELETE</c> RLS policy and
/// an <c>AFTER INSERT</c> trigger. There is no application path to
/// mutate an existing row — the audit history is immutable.
/// </para>
/// <para>
/// The DB CHECK constraint enforcing the §2.5.1 mandatory rejection
/// comment ("REJECT" / "REQUEST_CHANGES" → <c>char_length(trim(comment)) &gt;= 10</c>)
/// is added by raw SQL in the migration (a <c>CHECK</c> bound on a
/// <c>text</c>-stored enum cannot be expressed in pure Fluent API).
/// </para>
/// </remarks>
public class ApprovalEventConfiguration : IEntityTypeConfiguration<ApprovalEvent>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ApprovalEvent> builder)
    {
        if (builder is null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        // ── Table / schema ───────────────────────────────────────────────
        builder.ToTable("approval_event", schema: "factoryshield");

        // ── Primary key ──────────────────────────────────────────────────
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever();

        // ── Foreign key ──────────────────────────────────────────────────
        builder.Property(a => a.CaseId)
            .HasColumnName("case_id")
            .HasColumnType("uuid")
            .IsRequired();

        // ── Enum columns (stored as text) ────────────────────────────────
        builder.Property(a => a.ApprovalStage)
            .HasColumnName("approval_stage")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(a => a.Action)
            .HasColumnName("action")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        // ── Actor / co-signer ────────────────────────────────────────────
        builder.Property(a => a.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid")
            .IsRequired();

        builder.Property(a => a.CosignerId)
            .HasColumnName("cosigner_id")
            .HasColumnType("uuid");

        // ── Comment / artifact / AI-validation ───────────────────────────
        builder.Property(a => a.Comment)
            .HasColumnName("comment");

        builder.Property(a => a.SourceArtifactRef)
            .HasColumnName("source_artifact_ref")
            .HasMaxLength(2048);

        builder.Property(a => a.ValidatedByUserId)
            .HasColumnName("validated_by_user_id")
            .HasColumnType("uuid");

        // ── Timestamps ──────────────────────────────────────────────────
        builder.Property(a => a.DeviceTimestamp)
            .HasColumnName("device_timestamp")
            .HasColumnType("timestamptz");

        builder.Property(a => a.ServerTimestamp)
            .HasColumnName("server_timestamp")
            .HasColumnType("timestamptz")
            .IsRequired();

        // ── Tamper-evidence hash ────────────────────────────────────────
        // Hex-encoded SHA-256 of (ip || session_id); the application
        // never persists the raw values. Bound to 64 chars.
        builder.Property(a => a.IpSessionHash)
            .HasColumnName("ip_session_hash")
            .HasMaxLength(64)
            .IsUnicode(false);

        // ── Defense-in-depth concurrency token (Postgres xmin) ───────────
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // ── Inverse navigation ───────────────────────────────────────────
        builder.HasOne(a => a.Case)
            .WithMany()
            .HasForeignKey(a => a.CaseId)
            .OnDelete(DeleteBehavior.Restrict); // append-only; forbid cascade

        // ── Indexes ──────────────────────────────────────────────────────
        // The hot path: build the audit trail for a case (e.g., the
        // vw_approval_trail_case materialized view + the regulator
        // export R-AU-01).
        builder.HasIndex(a => new { a.CaseId, a.ServerTimestamp })
            .HasDatabaseName("ix_approval_event_case_id_server_timestamp");

        builder.HasIndex(a => new { a.CaseId, a.ApprovalStage })
            .HasDatabaseName("ix_approval_event_case_id_approval_stage");

        builder.HasIndex(a => a.ActorId)
            .HasDatabaseName("ix_approval_event_actor_id");

        builder.HasIndex(a => a.CosignerId)
            .HasDatabaseName("ix_approval_event_cosigner_id")
            .HasFilter("\"cosigner_id\" IS NOT NULL");

        builder.HasIndex(a => a.ValidatedByUserId)
            .HasDatabaseName("ix_approval_event_validated_by_user_id")
            .HasFilter("\"validated_by_user_id\" IS NOT NULL");

        builder.HasIndex(a => new { a.ApprovalStage, a.Action })
            .HasDatabaseName("ix_approval_event_stage_action");
    }
}
