namespace FactoryShield.Domain.Enums;

/// <summary>
/// Computed SLA stage for a clock (Triage, Assignment, Resolution, Investigation,
/// CAPA Execution, etc.). Drives default queue sort order and visual flagging
/// (Approver Epic 2 §US-1, §US-7). The stage transitions at the configured
/// warning / critical thresholds; breach transitions are auto-fired.
/// Maps to the API contract value <c>slaStage</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum SlaStage
{
    /// <summary>Below warning threshold; no immediate action required.</summary>
    Healthy = 1,

    /// <summary>Default 50% of SLA elapsed — single non-urgent nudge (Approver Epic 2 §US-7).</summary>
    Warning = 2,

    /// <summary>Default 80% of SLA elapsed — urgent notification, visual flag, rule armed.</summary>
    Critical = 3,

    /// <summary>SLA fully elapsed without claim or decision — auto-escalation fired.</summary>
    Breached = 4
}
