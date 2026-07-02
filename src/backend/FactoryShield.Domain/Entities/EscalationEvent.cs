using FactoryShield.Domain.Enums;

namespace FactoryShield.Domain.Entities;

/// <summary>
/// Append-only record of an escalation rule firing
/// (Monitoring &amp; Governance Spec §12.1.4). One row per
/// rule-fire; the engine writes the row in the same DB transaction
/// that emits the alert, ensuring the audit trail never lags the
/// observable notification (NFR-AUD-X-01).
/// </summary>
/// <remarks>
/// <para>
/// Rules E-1 through E-9 are enumerated in §7.3 of the spec. The
/// <see cref="RuleId"/> property is mapped to a <c>text</c> column
/// carrying the canonical wire name (e.g. "E-2") via
/// <see cref="EscalationRuleWireNames"/>. The companion enum
/// <see cref="EscalationRuleId"/> exists for compile-time
/// exhaustiveness in the Application layer but is NOT stored —
/// integer-enum storage would tie the row to the spec's evolution.
/// </para>
/// <para>
/// <strong>Append-only posture.</strong> Same pattern as
/// <see cref="CaseStateLog"/> / <see cref="ApprovalEvent"/>:
/// INSERT-only at the DB role level. <see cref="Resolution"/>
/// transitions (e.g., from <see cref="EscalationResolution.Pending"/>
/// to <see cref="EscalationResolution.Acknowledged"/>) are NOT
/// modeled as UPDATE on the original row — they are encoded as a
/// new <see cref="CaseStateLog"/> mirror row with
/// <c>metadata_json.event_subtype = "ESCALATION_RESOLVED"</c>.
/// </para>
/// <para>
/// Pure POCO with no EF Core data annotations; mapping lives in the
/// Infrastructure layer.
/// </para>
/// </remarks>
public class EscalationEvent
{
    /// <summary>Surrogate primary key (UUID v4).</summary>
    public Guid Id { get; set; }

    /// <summary>Foreign key to the case the rule fired on.</summary>
    public Guid CaseId { get; set; }

    /// <summary>
    /// Wire-form rule identifier (e.g. "E-2"). The DB stores the
    /// <see cref="EscalationRuleWireNames"/> constant verbatim so the
    /// audit trail remains readable in <c>psql</c> output and matches
    /// the spec lettering referenced in regulator exports.
    /// </summary>
    public string RuleId { get; set; } = string.Empty;

    /// <summary>Server-side timestamp at which the rule fired.</summary>
    public DateTime FiredAt { get; set; }

    /// <summary>
    /// Array of user ids that received the alert (push / SMS / email).
    /// Stored as PostgreSQL <c>uuid[]</c>. Order in the array follows
    /// the recipient-list ordering at fire time.
    /// </summary>
    public Guid[] NotifiedUserIds { get; set; } = Array.Empty<Guid>();

    /// <summary>
    /// Resolution state at write time. Always
    /// <see cref="EscalationResolution.Pending"/> on first write;
    /// subsequent transitions are encoded by emitting a sibling
    /// <see cref="CaseStateLog"/> row rather than an UPDATE.
    /// </summary>
    public EscalationResolution Resolution { get; set; } = EscalationResolution.Pending;

    /// <summary>
    /// Defense-in-depth row version (Postgres xmin). Append-only tables
    /// do not need a concurrency token; the xmin shadow surfaces any
    /// out-of-band UPDATE that bypasses the trigger.
    /// </summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>Navigation back to the owning <see cref="Case"/>.</summary>
    public Case? Case { get; set; }
}
