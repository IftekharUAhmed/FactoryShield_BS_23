namespace FactoryShield.Domain.Enums;

/// <summary>
/// CAPA type. A CAPA may be both Corrective and Preventive; in that
/// case two separate CAPAs are created (api-contracts-resolver §4.2.1).
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum CapaType
{
    /// <summary>
    /// Reactive — addresses the immediate cause of the incident (e.g.,
    /// equipment repair, procedure patch).
    /// </summary>
    Corrective = 1,

    /// <summary>
    /// Proactive — addresses systemic / contributing factors to
    /// prevent recurrence.
    /// </summary>
    Preventive = 2
}
