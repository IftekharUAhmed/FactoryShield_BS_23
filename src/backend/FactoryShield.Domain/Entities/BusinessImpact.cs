using FactoryShield.Domain.Enums;

namespace FactoryShield.Domain.Entities;

/// <summary>
/// Quantitative and qualitative impact assessment attached to a case
/// (Monitoring &amp; Governance Spec §12.1.12). Populated at triage as the
/// initial estimate and refined during investigation, RCA sign-off, and
/// post-CAPA closure. The <see cref="EstimatedLossUsd"/> field is the primary
/// trigger for rule <strong>E-8</strong> (§7.3) — Financial Escalation.
/// </summary>
/// <remarks>
/// <para>
/// Every write to this entity is logged in <c>audit_event</c> with
/// <c>estimated_by</c>, <c>estimated_at</c>, <c>estimation_stage</c>, and
/// <c>fx_rate_snapshot</c>. The <see cref="FxRateSnapshot"/> is
/// <strong>immutable</strong> once written (NFR-PI-06); the Infrastructure
/// layer enforces INSERT-only on the FX snapshot columns via DB role.
/// </para>
/// <para>
/// This entity is a pure POCO with no EF Core data annotations — mapping
/// configuration lives in the Infrastructure layer.
/// </para>
/// </remarks>
public class BusinessImpact
{
    /// <summary>
    /// Surrogate primary key (UUID v4).
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Foreign key to the owning <see cref="Case"/>. Unique 1:1 with the case.
    /// </summary>
    public Guid CaseId { get; set; }

    /// <summary>
    /// Number of pieces / units impacted (e.g., damaged, on-hold, reworked).
    /// </summary>
    public int? AffectedQuantity { get; set; }

    /// <summary>
    /// Unit of measure applied to <see cref="AffectedQuantity"/>.
    /// </summary>
    public UnitOfMeasure? UnitOfMeasure { get; set; }

    /// <summary>
    /// USD-equivalent estimated financial loss (fixed-reference rate).
    /// When this value crosses the Financial Escalation Threshold
    /// (default USD 3,572), rule <strong>E-8</strong> fires automatically
    /// within 60 seconds (NFR-PI-04) and emits a <c>case_state_log</c> row
    /// with <c>metadata_json.event_subtype = "FINANCIAL_ESCALATION_FIRED"</c>.
    /// </summary>
    public decimal? EstimatedLossUsd { get; set; }

    /// <summary>
    /// ISO-4217 code of the currency in which the loss was first estimated
    /// (e.g., "PKR"). Required when <see cref="LossNativeAmount"/> is provided.
    /// </summary>
    public string? CurrencyNative { get; set; }

    /// <summary>
    /// Native-currency amount. Converted to <see cref="EstimatedLossUsd"/>
    /// at the snapshotted rate.
    /// </summary>
    public decimal? LossNativeAmount { get; set; }

    /// <summary>
    /// FX rate used for the conversion at <see cref="FxRateSnapshotAt"/>.
    /// Required when <see cref="EstimatedLossUsd"/> is provided. Once
    /// persisted it is <strong>never</strong> recomputed retroactively
    /// (NFR-PI-06).
    /// </summary>
    public decimal? FxRateSnapshot { get; set; }

    /// <summary>
    /// Timestamp at which <see cref="FxRateSnapshot"/> was captured.
    /// </summary>
    public DateTime? FxRateSnapshotAt { get; set; }

    /// <summary>
    /// At which lifecycle stage this estimate was produced.
    /// First write is always <see cref="EstimationStage.TriageInitial"/> when
    /// produced via the Initial Triage endpoint.
    /// </summary>
    public EstimationStage? EstimationStage { get; set; }

    /// <summary>
    /// Triager / investigator who provided the estimate.
    /// </summary>
    public Guid? EstimatedBy { get; set; }

    /// <summary>
    /// Server time of the write. Authoritative for the audit trail.
    /// </summary>
    public DateTime EstimatedAt { get; set; }

    /// <summary>
    /// Triager-stated confidence in this estimate.
    /// </summary>
    public ConfidenceLevel? Confidence { get; set; }

    /// <summary>
    /// Optional free-text justification (e.g., working-paper derivation,
    /// assumptions, sources cited). Max 1000 characters per the API contract.
    /// </summary>
    public string? Notes { get; set; }

    /// <summary>
    /// Optimistic concurrency token. Mirrors <c>cases.version</c> semantics.
    /// </summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>
    /// Navigation back to the owning <see cref="Case"/>.
    /// </summary>
    public Case? Case { get; set; }
}