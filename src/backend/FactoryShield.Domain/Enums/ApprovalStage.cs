namespace FactoryShield.Domain.Enums;

/// <summary>
/// Stage of the multi-stage approval flow (Monitoring &amp; Governance
/// Spec §2.5). Every <see cref="FactoryShield.Domain.Entities.ApprovalEvent"/>
/// row is tagged with exactly one stage; the engine stages gate the
/// lifecycle state machine (e.g., <c>CAPA_EXECUTION</c> cannot begin
/// without an <c>RCA_SIGNOFF = APPROVE</c> approval event).
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum ApprovalStage
{
    /// <summary>
    /// Sign-off on the RCA document drafted at the end of
    /// <see cref="CaseState.RcaReview"/>. Required to enter
    /// <see cref="CaseState.CapaExecution"/>.
    /// </summary>
    RcaSignOff = 1,

    /// <summary>
    /// Independent verification of CAPA effectiveness at the end of
    /// <see cref="CaseState.Verification"/>. Required to enter
    /// <see cref="CaseState.Resolved"/>.
    /// </summary>
    CapaVerification = 2,

    /// <summary>
    /// Final closure approval at the end of <see cref="CaseState.Resolved"/>.
    /// Required to enter <see cref="CaseState.Closed"/>.
    /// </summary>
    CaseClosure = 3
}
