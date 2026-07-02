namespace FactoryShield.Domain.Enums;

/// <summary>
/// Stable identifier for an escalation rule (Monitoring §7.3).
/// Stored as a string in <c>escalation_event.rule_id</c> (e.g. "E-1")
/// rather than as the int value of this enum, because the wire /
/// governance taxonomy is the public contract — rule lettering is
/// referenced verbatim in the §7.3 GrillMe rows and in NFR-AUD-CFG-04.
/// </summary>
/// <remarks>
/// This enum provides compile-time exhaustiveness checking in the
/// Application layer without restricting the wire taxonomy to a
/// contiguous integer range. Persisted string values are produced by
/// <c>HasConversion&lt;string&gt;()</c> with the
/// <see cref="EscalationRuleWireNames"/> constants below.
/// </remarks>
public enum EscalationRuleId
{
    /// <summary>
    /// E-1 — SUBMITTED timer breach (unassigned urgent 2h default,
    /// §4.3). Push to Plant Manager.
    /// </summary>
    UnassignedUrgent = 1,

    /// <summary>
    /// E-2 — L1 unassigned 15 min (AC-ESC-01). EHS + Plant Manager
    /// with phone-tree fallback.
    /// </summary>
    L1Unassigned = 2,

    /// <summary>
    /// E-3 — PENDING_EVIDENCE 7-day cap (§4.3). Plant Manager
    /// notification.
    /// </summary>
    PendingEvidenceCap = 3,

    /// <summary>
    /// E-4 — repeated reassignment (3+ in 24h, AC-ESC-03). Compliance
    /// Officer notification.
    /// </summary>
    ReassignmentLoop = 4,

    /// <summary>
    /// E-5 — anonymous case no-triage 4h (§7.3). Compliance Officer
    /// notification.
    /// </summary>
    AnonymousNoTriage = 5,

    /// <summary>
    /// E-6 — mass-incident cluster (3+ similar in 1h, AC-ESC-04).
    /// Plant Manager single-cluster notification.
    /// </summary>
    MassIncidentCluster = 6,

    /// <summary>
    /// E-7 — investigation checklist stale (25%/50%/100% of the
    /// Investigation SLA, §4.3 + AC-INV-03).
    /// </summary>
    InvestigationStale = 7,

    /// <summary>
    /// E-8 — financial escalation threshold breached (§7.3, NFR-PI-04).
    /// Fires within 60s of <c>business_impact.estimated_loss_usd</c>
    /// crossing the threshold.
    /// </summary>
    FinancialEscalation = 8,

    /// <summary>
    /// E-9 — overdue CAPA (AC-CAPA-02 + AC-CAPA-04 repeat-failure).
    /// Compliance Officer + Plant Manager notification; case flagged as
    /// <c>Repeat-Failure CAPA</c> after the rejection-loop threshold.
    /// </summary>
    CapaOverdue = 9
}

/// <summary>
/// Wire / DB string constants for
/// <see cref="EscalationRuleId"/>. The values mirror the spec
/// lettering verbatim and are what is persisted on
/// <c>escalation_event.rule_id</c>.
/// </summary>
public static class EscalationRuleWireNames
{
    /// <summary>Wire value for <see cref="EscalationRuleId.UnassignedUrgent"/>.</summary>
    public const string E1 = "E-1";

    /// <summary>Wire value for <see cref="EscalationRuleId.L1Unassigned"/>.</summary>
    public const string E2 = "E-2";

    /// <summary>Wire value for <see cref="EscalationRuleId.PendingEvidenceCap"/>.</summary>
    public const string E3 = "E-3";

    /// <summary>Wire value for <see cref="EscalationRuleId.ReassignmentLoop"/>.</summary>
    public const string E4 = "E-4";

    /// <summary>Wire value for <see cref="EscalationRuleId.AnonymousNoTriage"/>.</summary>
    public const string E5 = "E-5";

    /// <summary>Wire value for <see cref="EscalationRuleId.MassIncidentCluster"/>.</summary>
    public const string E6 = "E-6";

    /// <summary>Wire value for <see cref="EscalationRuleId.InvestigationStale"/>.</summary>
    public const string E7 = "E-7";

    /// <summary>Wire value for <see cref="EscalationRuleId.FinancialEscalation"/>.</summary>
    public const string E8 = "E-8";

    /// <summary>Wire value for <see cref="EscalationRuleId.CapaOverdue"/>.</summary>
    public const string E9 = "E-9";

    /// <summary>
    /// Maps an <see cref="EscalationRuleId"/> to its canonical wire
    /// string. Returns a synthesized "E-?" fallback for unknown
    /// values so the audit row never blocks the case-level
    /// transaction.
    /// </summary>
    public static string ToWireName(EscalationRuleId rule) => rule switch
    {
        EscalationRuleId.UnassignedUrgent => E1,
        EscalationRuleId.L1Unassigned => E2,
        EscalationRuleId.PendingEvidenceCap => E3,
        EscalationRuleId.ReassignmentLoop => E4,
        EscalationRuleId.AnonymousNoTriage => E5,
        EscalationRuleId.MassIncidentCluster => E6,
        EscalationRuleId.InvestigationStale => E7,
        EscalationRuleId.FinancialEscalation => E8,
        EscalationRuleId.CapaOverdue => E9,
        _ => $"E-{(int)rule}"
    };
}
