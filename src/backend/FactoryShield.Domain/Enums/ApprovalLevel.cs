namespace FactoryShield.Domain.Enums;

/// <summary>
/// Multi-level approval workflow configuration. Supervisor is the default
/// Level 1; higher levels depend on severity, category, and factory policy
/// (Approver Epic 2 §14 RACI).
/// Maps to the API contract value <c>routedTo.approvalLevel</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum ApprovalLevel
{
    /// <summary>Level 1: factory-configurable line / shift supervisor.</summary>
    Supervisor = 1,

    /// <summary>Level 2: safety officer (Env, Health, Safety).</summary>
    Safety = 2,

    /// <summary>Level 3: compliance officer.</summary>
    Compliance = 3,

    /// <summary>Plant manager — emergency and Administrative tiebreak.</summary>
    PlantManager = 4,

    /// <summary>Compliance / Admin resolution of disputed reclassification (loop-guard tiebreak).</summary>
    AdminTiebreak = 5
}
