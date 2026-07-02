using FactoryShield.Domain.Enums;

namespace FactoryShield.Domain.Entities;

/// <summary>
/// Append-only audit row recording a single checklist-item tick
/// during <see cref="CaseState.Investigation"/>
/// (Monitoring &amp; Governance Spec §12.1.9). Each row is one
/// progress event (e.g., "item 3/8 completed").
/// </summary>
/// <remarks>
/// <para>
/// Progress totals (e.g., 3/8) are derived from the raw events via a
/// <c>SELECT count(*) ... WHERE completed = true</c> materialized
/// view, never by mutating the prior row — un-ticks write a new row
/// with <see cref="Completed"/> = <c>false</c>, never an
/// <c>UPDATE</c> (Monitoring §12.3 GrillMe row "un-tick gaming").
/// </para>
/// <para>
/// The <see cref="InvestigationMethodology"/> value is **locked** on
/// the first checklist tick (<see cref="ItemIndex"/> = 1) and on
/// any subsequent change; each row therefore carries the methodology
/// *snapshot at the time of the tick*. The DB enforces the §2.4.3
/// binding clause that <see cref="MethodologyRationale"/> is
/// &gt;= 50 characters after trim when
/// <see cref="InvestigationMethodology"/> = <see cref="InvestigationMethodology.Other"/>
/// (NFR-AUD-METH-02).
/// </para>
/// <para>
/// Audit-loggable activity rule (§4.5): every row is mirrored into
/// <see cref="CaseStateLog"/> with
/// <c>metadata_json.event_subtype = "CHECKLIST_PROGRESS"</c>. This
/// makes checklist progress visible in the standard case timeline
/// without compromising immutability.
/// </para>
/// <para>
/// Pure POCO with no EF Core data annotations; mapping lives in the
/// Infrastructure layer.
/// </para>
/// </remarks>
public class InvestigationChecklistProgress
{
    /// <summary>Surrogate primary key (UUID v4).</summary>
    public Guid Id { get; set; }

    /// <summary>Foreign key to the owning <see cref="Case"/>.</summary>
    public Guid CaseId { get; set; }

    /// <summary>
    /// Foreign key to <c>investigation_checklist_template.id</c> —
    /// the template that defined the checklist (per-category default
    /// per Monitoring §18.3).
    /// </summary>
    public Guid ChecklistId { get; set; }

    /// <summary>
    /// 1-based item index within the checklist. <c>1</c> is the
    /// first item and the methodology-selection trigger (§2.4.3).
    /// </summary>
    public int ItemIndex { get; set; }

    /// <summary>
    /// Snapshot of the template label at the time of the tick —
    /// captured even if the template label is later updated, so
    /// historical rows always render their original wording.
    /// </summary>
    public string ItemLabel { get; set; } = string.Empty;

    /// <summary>
    /// <c>true</c> on tick; a subsequent un-tick writes a new row
    /// with <c>completed = false</c> (no UPDATE).
    /// </summary>
    public bool Completed { get; set; }

    /// <summary>
    /// Who ticked / un-ticked; nullable for system ticks (e.g.,
    /// auto-tick of a route-stop item on stage entry).
    /// </summary>
    public Guid? ActorId { get; set; }

    /// <summary>
    /// Actor's device clock at the time of the tick. Informational.
    /// </summary>
    public DateTime? DeviceTimestamp { get; set; }

    /// <summary>Authoritative server-side timestamp (UTC).</summary>
    public DateTime ServerTimestamp { get; set; }

    /// <summary>
    /// Optional free-text note for non-trivial ticks
    /// (e.g., the witness's verbatim statement, or a link to an
    /// evidence artifact).
    /// </summary>
    public string? Comment { get; set; }

    /// <summary>
    /// Snapshot of the methodology at the time of this tick. **Required**
    /// (HTTP 422 + DB CHECK) on rows where <see cref="ItemIndex"/> = 1.
    /// Subsequent changes are encoded by writing a new row with the
    /// new methodology value (mirrored to <see cref="CaseStateLog"/>
    /// with <c>event_subtype = "INVESTIGATION_METHODOLOGY_CHANGED"</c>).
    /// </summary>
    public InvestigationMethodology? InvestigationMethodologyUsed { get; set; }

    /// <summary>
    /// Companion free-text justification. Mandatory &gt;= 50
    /// characters after trim when
    /// <see cref="InvestigationMethodologyUsed"/> ==
    /// <see cref="InvestigationMethodology.Other"/> (NFR-AUD-METH-02);
    /// optional otherwise.
    /// </summary>
    public string? MethodologyRationale { get; set; }

    /// <summary>Defense-in-depth row version (Postgres xmin).</summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>Navigation back to the owning <see cref="Case"/>.</summary>
    public Case? Case { get; set; }
}
