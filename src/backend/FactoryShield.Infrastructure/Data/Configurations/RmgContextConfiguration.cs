using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FactoryShield.Infrastructure.Data.Configurations;

/// <summary>
/// Fluent-API mapping for <see cref="RmgContext"/>. Targets PostgreSQL via
/// the Npgsql provider and stores enum values as <c>text</c> columns to
/// match the API contract's UPPER_SNAKE_CASE wire format.
/// </summary>
/// <remarks>
/// <para>
/// Maps to the <c>rmg_context</c> table (§12.1.11). The row is 1:1 with the
/// owning case via the unique <c>case_id</c> foreign key; the dependent
/// keeps its own surrogate primary key for audit-trail linkage.
/// </para>
/// <para>
/// Per AC-PI-03 / NFR-PI-05, <c>confidence_score</c> is a <c>numeric(3,2)</c>
/// bounded on [0..1]; values outside that range are rejected at the DB
/// layer by a CHECK constraint added via raw SQL in the migration.
/// </para>
/// </remarks>
public class RmgContextConfiguration : IEntityTypeConfiguration<RmgContext>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<RmgContext> builder)
    {
        if (builder is null)
        {
            throw new ArgumentNullException(nameof(builder));
        }

        // ── Table / schema ───────────────────────────────────────────────
        builder.ToTable("rmg_context", schema: "factoryshield");

        // ── Primary key ──────────────────────────────────────────────────
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id)
            .HasColumnName("id")
            .HasColumnType("uuid")
            .ValueGeneratedNever();

        // ── Foreign key (unique 1:1 with cases) ──────────────────────────
        builder.Property(r => r.CaseId)
            .HasColumnName("case_id")
            .HasColumnType("uuid")
            .IsRequired();

        // ── RMG fields ───────────────────────────────────────────────────
        builder.Property(r => r.BuyerName)
            .HasColumnName("buyer_name")
            .HasMaxLength(120)
            .IsRequired();

        builder.Property(r => r.StyleNumber)
            .HasColumnName("style_number")
            .HasMaxLength(40)
            .IsRequired();

        builder.Property(r => r.ProductionOrderId)
            .HasColumnName("production_order_id")
            .HasMaxLength(40);

        builder.Property(r => r.SubCategory)
            .HasColumnName("sub_category")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(r => r.Department)
            .HasColumnName("department")
            .HasConversion<string>()
            .HasMaxLength(32);

        builder.Property(r => r.LineId)
            .HasColumnName("line_id")
            .HasColumnType("uuid");

        // ── Populated-at / populated-by ───────────────────────────────────
        builder.Property(r => r.PopulatedAt)
            .HasColumnName("populated_at")
            .HasColumnType("timestamptz")
            .IsRequired();

        builder.Property(r => r.PopulatedBy)
            .HasColumnName("populated_by")
            .HasColumnType("uuid");

        // ── Provenance ───────────────────────────────────────────────────
        builder.Property(r => r.Source)
            .HasColumnName("source")
            .HasConversion<string>()
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(r => r.ConfidenceScore)
            .HasColumnName("confidence_score")
            .HasColumnType("numeric(3,2)");

        // ── Defense-in-depth concurrency token (Postgres xmin) ───────────
        // Npgsql 10 / EF Core 10 map a shadow uint property named "xmin"
        // to the PostgreSQL system column and treat it as a row version.
        builder.Property<uint>("xmin")
            .HasColumnName("xmin")
            .IsRowVersion();

        // ── Inverse navigation ───────────────────────────────────────────
        builder.HasOne(r => r.Case)
            .WithOne(c => c.RmgContext)
            .HasForeignKey<RmgContext>(r => r.CaseId)
            .OnDelete(DeleteBehavior.Cascade);

        // ── Indexes ──────────────────────────────────────────────────────
        builder.HasIndex(r => r.CaseId)
            .IsUnique()
            .HasDatabaseName("ux_rmg_context_case_id");

        // Hot-path filters for the "Total Production Impact" KPI (§17.2)
        // and the vw_total_production_impact materialized view (§12.2).
        builder.HasIndex(r => r.BuyerName)
            .HasDatabaseName("ix_rmg_context_buyer_name");

        builder.HasIndex(r => r.StyleNumber)
            .HasDatabaseName("ix_rmg_context_style_number");

        builder.HasIndex(r => r.ProductionOrderId)
            .HasDatabaseName("ix_rmg_context_production_order_id")
            .HasFilter("\"production_order_id\" IS NOT NULL");
    }
}