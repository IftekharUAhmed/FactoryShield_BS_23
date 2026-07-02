using FactoryShield.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FactoryShield.Infrastructure.Data.Configurations;

/// <summary>
/// Fluent-API mapping for <see cref="CorrectiveAction"/>. Targets
/// PostgreSQL via the Npgsql provider; enums stored as <c>text</c>
/// columns matching the UPPER_SNAKE_CASE wire values.
/// </summary>
/// <remarks>
/// <para>
/// Maps to the <c>corrective_action</c> table. Unlike the audit-trail
/// entities (<see cref="CaseStateLog"/>,
/// <see cref="ApprovalEvent"/>,
/// <see cref="InvestigationChecklistProgress"/>, and the forthcoming
/// <see cref="EscalationEvent"/>), this table IS mutable: status
/// PATCH writes the new <c>action_status</c>, <c>completion_percentage</c>,
/// and <c>last_updated_at</c> on the row, and emits a
/// <see cref="CaseStateLog"/> mirror row to keep the
/// audit-trail completeness contract (§4.3 GrillMe).
/// </para>
/// <para>
/// <strong>Dual optimistic concurrency.</strong> Two tokens:
/// <see cref="CorrectiveAction.Version"/> (the <c>bigint</c>
/// application token surfaced as <c>expectedCapaVersion</c> on the
/// PATCH endpoint) AND the Postgres <c>xmin</c> shadow row-version
/// used as a defense-in-depth concurrency token. A stale
/// <c>expectedCapaVersion</c> surfaces as HTTP 409 with the current
/// version in the response (§5.4).
/// </para>
/// </remarks>
public class CorrectiveActionConfiguration : IEntityTypeConfiguration<CorrectiveAction>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<CorrectiveAction> builder)
    {
        if (builder is null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        // ── Table / schema ───────────────────────────────────────────────
        builder.ToTable("corrective_action", schema: "factoryshield");

        // ── Primary key ──────────────────────────────────────────────────
        builder.HasKey(ca => ca.Id);
        builder.Property(ca => ca.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever();

        // ── Concurrency tokens ───────────────────────────────────────────
        // Application-level optimistic concurrency. The API contract's
        // expectedCapaVersion maps directly to this integer; the DB
        // never increments it implicitly — the PATCH handler does so
        // explicitly inside the same transaction.
        builder.Property(ca => ca.Version)
            .HasColumnName("version")
            .HasColumnType("bigint")
            .IsConcurrencyToken()
            .HasDefaultValue(0L);

        // Defense-in-depth: Postgres xmin.
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // ── Foreign key ──────────────────────────────────────────────────
        builder.Property(ca => ca.CaseId)
            .HasColumnName("case_id")
            .HasColumnType("uuid")
            .IsRequired();

        // ── CAPA content ─────────────────────────────────────────────────
        builder.Property(ca => ca.ActionTitle)
            .HasColumnName("action_title")
            .HasMaxLength(160)
            .IsRequired();

        builder.Property(ca => ca.ActionDescription)
            .HasColumnName("action_description")
            .HasMaxLength(2000);

        builder.Property(ca => ca.CapaType)
            .HasColumnName("capa_type")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(ca => ca.Priority)
            .HasColumnName("priority")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        // ── Owner + delegated approver ──────────────────────────────────
        builder.Property(ca => ca.AssignedOwnerUserId)
            .HasColumnName("assigned_owner_user_id")
            .HasColumnType("uuid")
            .IsRequired();

        builder.Property(ca => ca.AssignedOwnerDisplayName)
            .HasColumnName("assigned_owner_display_name")
            .HasMaxLength(160)
            .IsRequired();

        builder.Property(ca => ca.DelegatedApproverUserId)
            .HasColumnName("delegated_approver_user_id")
            .HasColumnType("uuid");

        builder.Property(ca => ca.DelegatedApproverDisplayName)
            .HasColumnName("delegated_approver_display_name")
            .HasMaxLength(160);

        // ── Timing ───────────────────────────────────────────────────────
        builder.Property(ca => ca.DueDate)
            .HasColumnName("due_date")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(ca => ca.CompletionPercentage)
            .HasColumnName("completion_percentage")
            .HasColumnType("integer")
            .HasDefaultValue(0)
            .IsRequired();

        builder.Property(ca => ca.ActionStatus)
            .HasColumnName("action_status")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        builder.Property(ca => ca.CompletionDate)
            .HasColumnName("completion_date")
            .HasColumnType("timestamptz");

        builder.Property(ca => ca.CapaSlaDueAt)
            .HasColumnName("capa_sla_due_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        // ── Provenance ──────────────────────────────────────────────────
        builder.Property(ca => ca.CreatedByUserId)
            .HasColumnName("created_by_user_id")
            .HasColumnType("uuid")
            .IsRequired();

        builder.Property(ca => ca.CreatedByRole)
            .HasColumnName("created_by_role")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(ca => ca.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(ca => ca.ClosureReason)
            .HasColumnName("closure_reason")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(ca => ca.LastUpdatedAt)
            .HasColumnName("last_updated_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        // ── Inverse navigation ───────────────────────────────────────────
        builder.HasOne(ca => ca.Case)
            .WithMany()
            .HasForeignKey(ca => ca.CaseId)
            .OnDelete(DeleteBehavior.Restrict);

        // ── Indexes ──────────────────────────────────────────────────────
        // Case + status composite for the Compliance Dashboard
        // "Repeat-Failure CAPA" widget and the
        // vw_capa_completion_30d materialized view (Monitoring §12.2).
        builder.HasIndex(ca => new { ca.CaseId, ca.ActionStatus })
            .HasDatabaseName("ix_corrective_action_case_id_action_status");

        // Owner query — every owner dashboard reads CAPAs assigned to
        // the current user filtered by active statuses.
        builder.HasIndex(ca => new { ca.AssignedOwnerUserId, ca.ActionStatus })
            .HasDatabaseName("ix_corrective_action_owner_action_status");

        // SLA hot path: rule E-9 fires when capa_sla_due_at < now AND
        // action_status IS NOT IN (terminal set). The status filter is
        // applied in the query via WHERE.
        builder.HasIndex(ca => ca.CapaSlaDueAt)
            .HasDatabaseName("ix_corrective_action_capa_sla_due_at");

        builder.HasIndex(ca => ca.AssignedOwnerUserId)
            .HasDatabaseName("ix_corrective_action_assigned_owner_user_id");

        builder.HasIndex(ca => ca.CreatedByUserId)
            .HasDatabaseName("ix_corrective_action_created_by_user_id");

        builder.HasIndex(ca => new { ca.CaseId, ca.CreatedAt })
            .HasDatabaseName("ix_corrective_action_case_id_created_at");

        builder.HasIndex(ca => ca.ClosureReason)
            .HasDatabaseName("ix_corrective_action_closure_reason")
            .HasFilter("\"closure_reason\" IS NOT NULL");
    }
}
