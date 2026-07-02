namespace FactoryShield.Domain.Enums;

/// <summary>
/// Unit of measurement applied to <c>businessImpact.affectedQuantity</c>.
/// Drives downstream analytics and the "Total Production Impact" KPI (§17.2).
/// Maps to the API contract value <c>businessImpact.unitOfMeasure</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum UnitOfMeasure
{
    /// <summary>Pieces / individual garments.</summary>
    Pcs = 1,

    /// <summary>Kilograms of material affected.</summary>
    Kg = 2,

    /// <summary>Full or partial production lots.</summary>
    Lots = 3,

    /// <summary>Whole or fractional shipment / production days delayed.</summary>
    DaysDelay = 4
}
