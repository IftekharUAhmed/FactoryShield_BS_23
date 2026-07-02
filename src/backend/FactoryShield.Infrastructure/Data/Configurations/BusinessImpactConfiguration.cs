using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FactoryShield.Infrastructure.Data.Configurations;

/// <summary>
/// Fluent-API mapping for <see cref="BusinessImpact"/>. Targets PostgreSQL via
/// the Npgsql provider and stores enum values as <c>text</c> columns to match
/// the API contract's UPPER_SNAKE_CASE wire format.
/// </summary>
/// <remarks>
/// <para>
/// Maps to the <c>business_impact</c> table (§12.1.12). The row is 1:1 with the
/// owning case via a unique <c>case_id</c> foreign key; the dependent keeps
/// its own surrogate primary key for audit-trail linkage.
/// </para>
/// <para>
/// <strong>Financial Escalation Threshold (Rule E-8).</strong>
/// <see cref="BusinessImpact.EstimatedLossUsd"/> is the trigger column for
/// rule E-8 (§7.3, NFR-PI-04). The §12.3 GrillMe row "What if estimated_loss
/// is inflated?" requires every write to record
/// <c>estimated_by / estimated_at / estimation_stage / fx_rate_snapshot</c>
/// — these are all mapped as required columns below so the contract is
/// enforced at the schema level, not just in code.
/// </para>
/// <para>
/// <strong>FX immutability.</strong> Per NFR-PI-06, the
/// <see cref="BusinessImpact.FxRateSnapshot"/> value is set at write time and
/// never recomputed retroactively. The Infrastructure layer enforces this via
/// an <c>INSTEAD OF UPDATE</c> trigger on the FX columns; this configuration
/// only declares column types.
/// </para>
/// </remarks>
public class BusinessImpactConfiguration : IEntityTypeConfiguration<BusinessImpact>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<BusinessImpact> builder)
    {
        if (builder is null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        // ── Table / schema ───────────────────────────────────────────────
        builder.ToTable("business_impact", schema: "factoryshield");

        // ── Primary key ──────────────────────────────────────────────────
        builder.HasKey(b => b.Id);
        builder.Property(b => b.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever();

        // ── Foreign key (unique 1:1 with cases) ──────────────────────────
        builder.Property(b => b.CaseId)
            .HasColumnName("case_id")
            .HasColumnType("uuid")
            .IsRequired();

        // ── Affected quantity / unit ─────────────────────────────────────
        builder.Property(b => b.AffectedQuantity)
            .HasColumnName("affected_quantity")
            .HasColumnType("integer");

        builder.Property(b => b.UnitOfMeasure)
            .HasColumnName("unit_of_measure")
            .HasConversion<string>()
            .HasMaxLength(16);

        // ── Loss columns ─────────────────────────────────────────────────
        // Estimated_loss_usd: decimal(15,2) per §12.1.12. Nullable — the row
        // may exist with quantity only and no monetary estimate.
        builder.Property(b => b.EstimatedLossUsd)
            .HasColumnName("estimated_loss_usd")
            .HasColumnType("numeric(15,2)");

        // ISO-4217 currency code: always exactly 3 characters when present.
        builder.Property(b => b.CurrencyNative)
            .HasColumnName("currency_native")
            .HasMaxLength(3)
            .IsUnicode(false)
            .IsFixedLength();

        builder.Property(b => b.LossNativeAmount)
            .HasColumnName("loss_native_amount")
            .HasColumnType("numeric(18,2)");

        // ── FX snapshot (immutable per NFR-PI-06) ────────────────────────
        builder.Property(b => b.FxRateSnapshot)
            .HasColumnName("fx_rate_snapshot")
            .HasColumnType("numeric(10,6)");

        builder.Property(b => b.FxRateSnapshotAt)
            .HasColumnName("fx_rate_snapshot_at")
            .HasColumnType("timestamptz");

        // ── Estimation context (audit-required per §12.3 GrillMe row) ───
        builder.Property(b => b.EstimationStage)
            .HasColumnName("estimation_stage")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(b => b.EstimatedBy)
            .HasColumnName("estimated_by")
            .HasColumnType("uuid");

        builder.Property(b => b.EstimatedAt)
            .HasColumnName("estimated_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(b => b.Confidence)
            .HasColumnName("confidence")
            .HasConversion<string>()
            .HasMaxLength(16);

        builder.Property(b => b.Notes)
            .HasColumnName("notes")
            .HasMaxLength(1000);

        // ── Defense-in-depth concurrency token (Postgres xmin) ───────────
        // Npgsql 10 / EF Core 10 map a shadow uint property named "xmin"
        // to the PostgreSQL system column and treat it as a row version.
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // ── Inverse navigation ───────────────────────────────────────────
        builder.HasOne(b => b.Case)
            .WithOne(c => c.BusinessImpact)
            .HasForeignKey<BusinessImpact>(b => b.CaseId)
            .OnDelete(DeleteBehavior.Cascade);

        // ── Indexes ──────────────────────────────────────────────────────
        builder.HasIndex(b => b.CaseId)
            .IsUnique()
            .HasDatabaseName("ux_business_impact_case_id");

        // Hot-path index for the E-8 threshold scan (§7.3, NFR-PI-04).
        // Partial — only rows that have crossed the threshold are searchable
        // without scanning the full table.
        builder.HasIndex(b => b.EstimatedLossUsd)
            .HasDatabaseName("ix_business_impact_estimated_loss_usd")
            .HasFilter("\"estimated_loss_usd\" IS NOT NULL");

        builder.HasIndex(b => b.EstimationStage)
            .HasDatabaseName("ix_business_impact_estimation_stage");

        builder.HasIndex(b => b.EstimatedBy)
            .HasDatabaseName("ix_business_impact_estimated_by")
            .HasFilter("\"estimated_by\" IS NOT NULL");
    }
}