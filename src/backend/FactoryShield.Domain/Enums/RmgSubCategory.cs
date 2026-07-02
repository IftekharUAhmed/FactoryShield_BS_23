namespace FactoryShield.Domain.Enums;

/// <summary>
/// Ready-Made Garment sub-category. Drives category-specific SLAs (§7.1) and the
/// <c>vw_total_production_impact</c> materialized view (§12.2).
/// Maps to the API contract value <c>rmgContext.subCategory</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum RmgSubCategory
{
    /// <summary>Woven tops (shirts, blouses, light jackets).</summary>
    WovenTop = 1,

    /// <summary>Knit bottoms (trousers, leggings).</summary>
    KnitBottom = 2,

    /// <summary>Outerwear (coats, jackets, heavy garments).</summary>
    Outerwear = 3,

    /// <summary>Belts, bags, caps, scarves, etc.</summary>
    Accessories = 4,

    /// <summary>Sub-category not in the canonical list.</summary>
    Other = 99
}
