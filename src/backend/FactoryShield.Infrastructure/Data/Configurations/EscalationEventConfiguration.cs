using FactoryShield.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FactoryShield.Infrastructure.Data.Configurations;

/// <summary>
/// Fluent-API mapping for <see cref="EscalationEvent"/>. Targets
/// PostgreSQL via the Npgsql provider; enums stored as <c>text</c>
/// columns matching the UPPER_SNAKE_CASE wire values.
/// </summary>
/// <remarks>
/// <para>
/// Maps to the <c>escalation_event</c> table (Monitoring §12.1.4).
/// INSERT-only at the DB role level; same pattern as the other
/// audit-trail entities. <c>notified_user_ids</c> is stored as a
/// PostgreSQL <c>uuid[]</c> via Npgsql's <c>HasColumnType</c>
/// hint — the entity property is a <see cref="Guid"/>[]; the
/// provider handles round-tripping natively.
/// </para>
/// <para>
/// The wire-form <c>rule_id</c> column is a <c>varchar(8)</c>; the
/// longest possible value is "E-?" for future rules plus a sentinel
/// padding. The application-side enum
/// <see cref="FactoryShield.Domain.Enums.EscalationRuleId"/> is NOT
/// stored — the value persists verbatim from
/// <see cref="FactoryShield.Domain.Enums.EscalationRuleWireNames"/>.
/// </para>
/// </remarks>
public class EscalationEventConfiguration : IEntityTypeConfiguration<EscalationEvent>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<EscalationEvent> builder)
    {
        if (builder is null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        // ── Table / schema ───────────────────────────────────────────────
        builder.ToTable("escalation_event", schema: "factoryshield");

        // ── Primary key ──────────────────────────────────────────────────
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever();

        // ── Foreign key ──────────────────────────────────────────────────
        builder.Property(e => e.CaseId)
            .HasColumnName("case_id")
            .HasColumnType("uuid")
            .IsRequired();

        // ── Rule identifier (text, NOT enum-as-int) ──────────────────────
        // Wire values are "E-1" through "E-9"; bound at varchar(8) to
        // permit a future sentinel like "E-10" without a migration.
        builder.Property(e => e.RuleId)
            .HasColumnName("rule_id")
            .HasMaxLength(8)
            .IsUnicode(false)
            .IsRequired();

        // ── Fired-at timestamp ──────────────────────────────────────────
        builder.Property(e => e.FiredAt)
            .HasColumnName("fired_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        // ── Notified user ids (PostgreSQL uuid[]) ───────────────────────
        // Round-trips natively via Npgsql; the .NET value is Guid[].
        builder.Property(e => e.NotifiedUserIds)
            .HasColumnName("notified_user_ids")
            .HasColumnType("uuid[]")
            .IsRequired();

        // ── Resolution enum ─────────────────────────────────────────────
        builder.Property(e => e.Resolution)
            .HasColumnName("resolution")
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        // ── Defense-in-depth concurrency token (Postgres xmin) ───────────
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // ── Inverse navigation ───────────────────────────────────────────
        builder.HasOne(e => e.Case)
            .WithMany()
            .HasForeignKey(e => e.CaseId)
            .OnDelete(DeleteBehavior.Restrict); // append-only; forbid cascade

        // ── Indexes ──────────────────────────────────────────────────────
        // Primary timeline query: every escalation seen for a case,
        // ordered by fired_at desc. Poweres the dashboard widget.
        builder.HasIndex(e => new { e.CaseId, e.FiredAt })
            .HasDatabaseName("ix_escalation_event_case_id_fired_at");

        // Daily KPI: count of escalation_event rows grouped by
        // rule_id (Monitoring §17.2 — Escalation Count KPI).
        builder.HasIndex(e => e.RuleId)
            .HasDatabaseName("ix_escalation_event_rule_id");

        builder.HasIndex(e => e.FiredAt)
            .HasDatabaseName("ix_escalation_event_fired_at");

        builder.HasIndex(e => e.Resolution)
            .HasDatabaseName("ix_escalation_event_resolution");
    }
}
