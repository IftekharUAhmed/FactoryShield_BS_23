namespace FactoryShield.Domain.Enums;

/// <summary>
/// At which lifecycle stage the <see cref="Entities.BusinessImpact"/>
/// estimate was produced (§12.1.12). The first write lands at
/// <see cref="TriageInitial"/>; later refinements occur during
/// Investigation, RCA sign-off, and post-CAPA closure.
/// Maps to the API contract value <c>businessImpact.estimationStage</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum EstimationStage
{
    /// <summary>First estimate produced during the Supervisor's Initial Triage.</summary>
    TriageInitial = 1,

    /// <summary>Refined estimate while the case is in <see cref="CaseState.Investigation"/>.</summary>
    InvestigationRefined = 2,

    /// <summary>Estimate locked in at RCA sign-off.</summary>
    RcaFinal = 3,

    /// <summary>Estimate refreshed after CAPA closure.</summary>
    PostCapa = 4
}
