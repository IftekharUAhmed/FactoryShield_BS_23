using FactoryShield.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FactoryShield.Infrastructure.Data.Configurations;

/// <summary>
/// Fluent-API mapping for <see cref="InvestigationChecklistProgress"/>.
/// Targets PostgreSQL via the Npgsql provider; enums stored as
/// <c>text</c> columns matching the UPPER_SNAKE_CASE wire values.
/// </summary>
/// <remarks>
/// <para>
/// Maps to the <c>investigation_checklist_progress</c> table
/// (Monitoring §12.1.9). INSERT-only at the DB role level (same
/// pattern as <see cref="CaseStateLog"/> and
/// <see cref="ApprovalEvent"/>). Un-ticks write a new row with
/// <c>completed = false</c> — no <c>UPDATE</c> path exists.
/// </para>
/// <para>
/// The DB CHECK constraint enforcing the §2.4.3 binding clause
/// (<c>char_length(trim(methodology_rationale)) &gt;= 50 WHEN investigation_methodology_used = 'OTHER'</c>)
/// is added via raw SQL in the migration; it cannot be expressed in
/// pure Fluent API on top of an enum-as-text column.
/// </para>
/// <para>
/// A separate <c>AFTER INSERT</c> trigger fans the row out to
/// <see cref="CaseStateLog"/> with the §2.4.2 audit-loggable
/// activity rule metadata (<c>metadata_json.event_subtype =
/// "CHECKLIST_PROGRESS"</c> + <c>checklist_progress</c> snapshot).
/// </para>
/// </remarks>
public class InvestigationChecklistProgressConfiguration
    : IEntityTypeConfiguration<InvestigationChecklistProgress>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<InvestigationChecklistProgress> builder)
    {
        if (builder is null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        // ── Table / schema ───────────────────────────────────────────────
        builder.ToTable("investigation_checklist_progress", schema: "factoryshield");

        // ── Primary key ──────────────────────────────────────────────────
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever();

        // ── Foreign keys ─────────────────────────────────────────────────
        builder.Property(p => p.CaseId)
            .HasColumnName("case_id")
            .HasColumnType("uuid")
            .IsRequired();

        builder.Property(p => p.ChecklistId)
            .HasColumnName("checklist_id")
            .HasColumnType("uuid")
            .IsRequired();

        // ── Item coordinates ────────────────────────────────────────────
        builder.Property(p => p.ItemIndex)
            .HasColumnName("item_index")
            .HasColumnType("integer")
            .IsRequired();

        builder.Property(p => p.ItemLabel)
            .HasColumnName("item_label")
            .HasMaxLength(255)
            .IsRequired();

        builder.Property(p => p.Completed)
            .HasColumnName("completed")
            .HasColumnType("boolean")
            .IsRequired();

        // ── Actor / timestamps / comment ────────────────────────────────
        builder.Property(p => p.ActorId)
            .HasColumnName("actor_id")
            .HasColumnType("uuid");

        builder.Property(p => p.DeviceTimestamp)
            .HasColumnName("device_timestamp")
            .HasColumnType("timestamptz");

        builder.Property(p => p.ServerTimestamp)
            .HasColumnName("server_timestamp")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(p => p.Comment)
            .HasColumnName("comment");

        // ── Methodology capture (§2.4.3 / NFR-AUD-METH-01/02) ───────────
        builder.Property(p => p.InvestigationMethodologyUsed)
            .HasColumnName("investigation_methodology_used")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(p => p.MethodologyRationale)
            .HasColumnName("methodology_rationale");

        // ── Defense-in-depth concurrency token (Postgres xmin) ───────────
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // ── Inverse navigation ───────────────────────────────────────────
        builder.HasOne(p => p.Case)
            .WithMany()
            .HasForeignKey(p => p.CaseId)
            .OnDelete(DeleteBehavior.Restrict); // append-only; forbid cascade

        // ── Indexes ──────────────────────────────────────────────────────
        // The hot path for the "Investigation Aging" KPI: list all tick
        // events for a case ordered by server time desc.
        builder.HasIndex(p => new { p.CaseId, p.ServerTimestamp })
            .HasDatabaseName("ix_investigation_checklist_progress_case_id_server_timestamp");

        // The §4.5.2 audit-loggable mirroring fan-out relies on this
        // index: "current 3/8" snapshot per case is computable in one
        // query (filter by completed, group by item_index).
        builder.HasIndex(p => new { p.CaseId, p.ItemIndex })
            .HasDatabaseName("ix_investigation_checklist_progress_case_id_item_index");

        builder.HasIndex(p => p.ChecklistId)
            .HasDatabaseName("ix_investigation_checklist_progress_checklist_id");

        builder.HasIndex(p => p.ActorId)
            .HasDatabaseName("ix_investigation_checklist_progress_actor_id")
            .HasFilter("\"actor_id\" IS NOT NULL");

        builder.HasIndex(p => p.InvestigationMethodologyUsed)
            .HasDatabaseName(
                "ix_investigation_checklist_progress_methodology")
            .HasFilter("\"investigation_methodology_used\" IS NOT NULL");
    }
}
