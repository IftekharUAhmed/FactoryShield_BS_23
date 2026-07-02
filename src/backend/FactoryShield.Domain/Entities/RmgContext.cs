using FactoryShield.Domain.Enums;

namespace FactoryShield.Domain.Entities;

/// <summary>
/// Ready-Made Garment contextual fields attached to a case at submission or at
/// first triage (Monitoring &amp; Governance Spec §12.1.11). Sourced from the
/// production order master (POM) and the style master, and may also be
/// auto-populated from a QR prefill when the QR encodes a style/PO reference.
///
/// RmgContext is <strong>business-identifying</strong>, not reporter-identifying
/// (§12.1.11 privacy interaction): it is visible to all back-office roles with
/// case visibility and is <em>not</em> subject to anonymous-mode masking.
/// </summary>
/// <remarks>
/// This entity is a pure POCO with no EF Core data annotations — mapping
/// configuration lives in the Infrastructure layer (Fluent API or
/// <c>IEntityTypeConfiguration&lt;RmgContext&gt;</c>).
/// </remarks>
public class RmgContext
{
    /// <summary>
    /// Surrogate primary key (UUID v4).
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Foreign key to the owning <see cref="Case"/>. Unique 1:1 with the case
    /// (the row is upserted on triage, never duplicated).
    /// </summary>
    public Guid CaseId { get; set; }

    /// <summary>
    /// Buyer name (e.g., "H&amp;M", "Inditex", "C&amp;A"). Sourced from POM.
    /// Max 120 characters.
    /// </summary>
    public string BuyerName { get; set; } = string.Empty;

    /// <summary>
    /// Style code (e.g., "SS26-W-1042"). Sourced from the style master.
    /// Max 40 characters.
    /// </summary>
    public string StyleNumber { get; set; } = string.Empty;

    /// <summary>
    /// Production order identifier (e.g., "PO-2026-00041"). Max 40 characters.
    /// Optional — the row is valid without it.
    /// </summary>
    public string? ProductionOrderId { get; set; }

    /// <summary>
    /// RMG sub-category. Drives category-specific SLAs (§7.1).
    /// </summary>
    public RmgSubCategory? SubCategory { get; set; }

    /// <summary>
    /// Production department. Drives rule-based owner suggestion (§5.1).
    /// When omitted on the wire, the server derives it from
    /// <see cref="Case.Location"/>.
    /// </summary>
    public RmgDepartment? Department { get; set; }

    /// <summary>
    /// Production line identifier (FK to <c>production_lines.id</c>). Used for
    /// <c>SELF_LINE_REPORT</c> detection (§21.2).
    /// </summary>
    public Guid? LineId { get; set; }

    /// <summary>
    /// Server time at which this row was last populated. Authoritative; never
    /// taken from the device clock.
    /// </summary>
    public DateTime PopulatedAt { get; set; }

    /// <summary>
    /// Actor that populated or last refined this row. May be the system
    /// (auto-population), the triager, or the reporter. Null only in the
    /// fleeting moment before the row is persisted.
    /// </summary>
    public Guid? PopulatedBy { get; set; }

    /// <summary>
    /// Provenance of this row. Triagers below confidence 0.85 from
    /// <see cref="RmgContextSource.PomAuto"/> or <see cref="RmgContextSource.QrPrefill"/>
    /// are prompted to confirm or correct (AC-PI-03).
    /// </summary>
    public RmgContextSource Source { get; set; }

    /// <summary>
    /// Confidence in the auto-population, on a [0..1] scale. UI may prompt
    /// the triager for confirmation when this drops below the configured
    /// threshold (default 0.85). Null when the value was supplied by a human
    /// and is not a model estimate.
    /// </summary>
    public decimal? ConfidenceScore { get; set; }

    /// <summary>
    /// Optimistic concurrency token. Mirrors <c>cases.version</c> semantics —
    /// the Infrastructure layer wires this as a SQL Server <c>rowversion</c>
    /// or PostgreSQL <c>xmin</c> / <c>uint8</c>.
    /// </summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>
    /// Navigation back to the owning <see cref="Case"/>. Populated by EF Core;
    /// not required for domain behavior.
    /// </summary>
    public Case? Case { get; set; }
}