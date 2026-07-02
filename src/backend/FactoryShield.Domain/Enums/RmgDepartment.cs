namespace FactoryShield.Domain.Enums;

/// <summary>
/// Production department. Drives rule-based owner suggestion (§5.1) and
/// <c>vw_investigation_methodology_30d</c> / <c>vw_capa_completion_30d</c>
/// aggregations (§12.2).
/// Maps to the API contract values <c>location.department</c> and <c>rmgContext.department</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum RmgDepartment
{
    /// <summary>Spreading, cutting, fusing, panel preparation.</summary>
    Cutting = 1,

    /// <summary>Stitching lines, machine and manual sewing.</summary>
    Sewing = 2,

    /// <summary>Thread trimming, ironing, pressing, washing, QC inspection.</summary>
    Finishing = 3,

    /// <summary>Folding, poly-bagging, carton packing, labelling.</summary>
    Packing = 4,

    /// <summary>Raw material and finished-goods storage areas.</summary>
    Warehouse = 5,

    /// <summary>Quality assurance, compliance, sample room, R&amp;D, admin.</summary>
    Support = 6
}
