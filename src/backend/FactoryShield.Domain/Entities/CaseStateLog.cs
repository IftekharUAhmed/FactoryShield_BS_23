using FactoryShield.Domain.Enums;

namespace FactoryShield.Domain.Entities;

/// <summary>
/// Append-only audit row recording a single server-confirmed state
/// transition or audit-loggable activity on a <see cref="Case"/>
/// (Monitoring &amp; Governance Spec §12.1.1).
/// </summary>
/// <remarks>
/// <para>
/// Every transition of <see cref="Case.State"/> emits one row.
/// Methodology change events, checklist-progress mirror events, and
/// escalation mirror events (e.g.,
/// <c>metadata_json.event_subtype = "INVESTIGATION_STARTED"</c>,
/// <c>"CHECKLIST_PROGRESS"</c>, <c>"FINANCIAL_ESCALATION_FIRED"</c>)
/// are also written to this table — making it the
/// single canonical case-timeline source for both the dashboard and
/// the regulator export (R-AU-01).
/// </para>
/// <para>
/// The table is INSERT-only at the DB role level (NFR-SEC-05). The
/// Infrastructure layer enforces an <c>AFTER INSERT</c> trigger that
/// prevents <c>UPDATE</c> / <c>DELETE</c> from the application DB
/// role. There is no application code path that mutates or removes
/// an existing row — corrections are written as new rows referencing
/// the prior <see cref="Id"/> in <see cref="MetadataJson"/>
/// (<c>supersedes_event_id</c>).
/// </para>
/// <para>
/// This entity is a pure POCO with no EF Core data annotations. All
/// mapping (column types, indexes, xmin shadow, JSONB cast) lives
/// in the Infrastructure layer via Fluent API.
/// </para>
/// </remarks>
public class CaseStateLog
{
    /// <summary>Surrogate primary key (UUID v4).</summary>
    public Guid Id { get; set; }

    /// <summary>Foreign key to the owning <see cref="Case"/>.</summary>
    public Guid CaseId { get; set; }

    /// <summary>
    /// Previous lifecycle state. Null on the very first event for a
    /// case (e.g., the engine-emitted <c>SUBMITTED</c> transition
    /// from <c>null</c>).
    /// </summary>
    public CaseState? FromState { get; set; }

    /// <summary>
    /// New lifecycle state. Always populated — even for
    /// activity-mirror events, <c>to_state</c> matches the state's
    /// value at the moment of the activity.
    /// </summary>
    public CaseState ToState { get; set; }

    /// <summary>
    /// Who performed the transition. <c>null</c> for system-emitted
    /// transitions (e.g., SLA worker firing rule E-9).
    /// </summary>
    public Guid? ActorId { get; set; }

    /// <summary>
    /// Stable reason-code from a fixed vocabulary
    /// (e.g., <c>"TRIAGE_COMPLETED"</c>, <c>"INVESTIGATION_STARTED"</c>,
    /// <c>"CHECKLIST_PROGRESS"</c>, <c>"FINANCIAL_ESCALATION_FIRED"</c>).
    /// Free-text is captured via <see cref="MetadataJson"/>.
    /// </summary>
    public string ReasonCode { get; set; } = string.Empty;

    /// <summary>
    /// Reporter's / actor's device clock at the time of the action.
    /// Informational only; the server clock is authoritative
    /// (NFR-REL-06).
    /// </summary>
    public DateTime? DeviceTimestamp { get; set; }

    /// <summary>
    /// Authoritative server-side timestamp (UTC, <c>timestamptz</c>).
    /// Drives the SLA + dashboard ordering.
    /// </summary>
    public DateTime ServerTimestamp { get; set; }

    /// <summary>
    /// Extensible JSONB blob for event-specific metadata. Captures
    /// <c>event_subtype</c>, <c>checklist_progress</c>,
    /// <c>methodology_used</c>, <c>prior_methodology_used</c>, and
    /// any free-text beyond <see cref="ReasonCode"/>.
    /// </summary>
    public string? MetadataJson { get; set; }

    /// <summary>
    /// Defense-in-depth optimistic-concurrency token (Postgres xmin
    /// system column). Append-only tables do not need explicit
    /// concurrency tokens, but the xmin shadow is wired to detect
    /// any out-of-band UPDATE that manages to bypass the trigger.
    /// </summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>Navigation back to the owning <see cref="Case"/>.</summary>
    public Case? Case { get; set; }
}
