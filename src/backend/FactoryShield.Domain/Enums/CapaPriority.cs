namespace FactoryShield.Domain.Enums;

/// <summary>
/// CAPA priority. Drives sub-clock weighting and notification priority.
/// Independent of <see cref="Severity"/> (case-level severity); a
/// <see cref="Severity.Low"/> case may still carry a
/// <see cref="CapaPriority.Critical"/> CAPA.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum CapaPriority
{
    /// <summary>Routine work; no escalation weight.</summary>
    Low = 1,

    /// <summary>Standard CAPA; default for most cases.</summary>
    Medium = 2,

    /// <summary>Visible in supervisor dashboards; nudges at 50% SLA burn.</summary>
    High = 3,

    /// <summary>
    /// Executive visibility; E-9 arming leads to immediate push + SMS
    /// to Compliance Officer and Plant Manager on breach.
    /// </summary>
    Critical = 4
}
