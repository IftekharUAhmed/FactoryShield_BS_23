using FactoryShield.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FactoryShield.Infrastructure.Data.Configurations;

/// <summary>
/// Fluent-API mapping for <see cref="CaseStateLog"/>. Targets
/// PostgreSQL via the Npgsql provider and stores enum values as
/// <c>text</c> columns to match the API contract's
/// UPPER_SNAKE_CASE wire format.
/// </summary>
/// <remarks>
/// <para>
/// Maps to the <c>case_state_log</c> table (Monitoring §12.1.1). The
/// table is INSERT-only at the DB role level (NFR-SEC-05): the
/// Infrastructure migration installs an <c>AFTER INSERT</c> trigger
/// that rejects <c>UPDATE</c> / <c>DELETE</c> from the application
/// DB role. There is no application path to mutate an existing
/// row — corrections are written as new rows referencing the prior
/// row id in <c>metadata_json.supersedes_event_id</c>.
/// </para>
/// <para>
/// The xmin shadow property remains wired as a defense-in-depth
/// row-version token: it surfaces any out-of-band mutation that
/// manages to bypass the trigger and would otherwise be silent.
/// </para>
/// </remarks>
public class CaseStateLogConfiguration : IEntityTypeConfiguration<CaseStateLog>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<CaseStateLog> builder)
    {
        if (builder is null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        // ── Table / schema ───────────────────────────────────────────────
        builder.ToTable("case_state_log", schema: "factoryshield");

        // ── Primary key ──────────────────────────────────────────────────
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever();

        // ── Foreign key ──────────────────────────────────────────────────
        builder.Property(c => c.CaseId)
            .HasColumnName("case_id")
            .HasColumnType("uuid")
            .IsRequired();

        // ── State columns ───────────────────────────────────────────────
        builder.Property(c => c.FromState)
            .HasColumnName("from_state")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(c => c.ToState)
            .HasColumnName("to_state")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        // ── Actor / reason ───────────────────────────────────────────────
        builder.Property(c => c.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid");

        builder.Property(c => c.ReasonCode)
            .HasColumnName("reason_code")
            .HasMaxLength(64)
            .IsRequired();

        // ── Timestamps ──────────────────────────────────────────────────
        builder.Property(c => c.DeviceTimestamp)
            .HasColumnName("device_timestamp")
            .HasColumnType("timestamptz");

        builder.Property(c => c.ServerTimestamp)
            .HasColumnName("server_timestamp")
            .HasColumnType("timestamptz")
            .IsRequired();

        // ── Extensible metadata (JSONB) ─────────────────────────────────
        // Stored as text in C# (string?) and cast at the Npgsql layer
        // to PostgreSQL JSONB. The CHECK constraint that
        // metadata_json validates as well-formed JSON is added via raw
        // SQL in the migration.
        builder.Property(c => c.MetadataJson)
            .HasColumnName("metadata_json")
            .HasColumnType("jsonb");

        // ── Defense-in-depth concurrency token (Postgres xmin) ───────────
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // ── Inverse navigation ───────────────────────────────────────────
        builder.HasOne(c => c.Case)
            .WithMany()
            .HasForeignKey(c => c.CaseId)
            .OnDelete(DeleteBehavior.Restrict); // append-only; forbid cascade

        // ── Indexes ──────────────────────────────────────────────────────
        // Primary timeline query — every case-detail page orders by
        // server_timestamp desc filtered by case_id.
        builder.HasIndex(c => new { c.CaseId, c.ServerTimestamp })
            .HasDatabaseName("ix_case_state_log_case_id_server_timestamp");

        builder.HasIndex(c => c.ReasonCode)
            .HasDatabaseName("ix_case_state_log_reason_code")
            .HasFilter("\"reason_code\" IS NOT NULL");

        builder.HasIndex(c => c.ActorId)
            .HasDatabaseName("ix_case_state_log_actor_id")
            .HasFilter("\"actor_id\" IS NOT NULL");

        builder.HasIndex(c => c.ToState)
            .HasDatabaseName("ix_case_state_log_to_state");

        builder.HasIndex(c => c.ServerTimestamp)
            .HasDatabaseName("ix_case_state_log_server_timestamp");
    }
}
