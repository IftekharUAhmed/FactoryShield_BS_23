namespace FactoryShield.Domain.Enums;

/// <summary>
/// CAPA closure reason. Required when the target status of a CAPA is
/// <see cref="CapaActionStatus.Completed"/> or
/// <see cref="CapaActionStatus.Cancelled"/>; surfaced in the
/// <c>corrective_action.closure_reason</c> column and in the audit
/// trail. Mirrors api-contracts-resolver.md §2 enum values.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum CapaClosureReason
{
    /// <summary>Implementation tasks were performed as scoped.</summary>
    WorkPerformed = 1,

    /// <summary>Underlying equipment was replaced rather than repaired.</summary>
    EquipmentReplaced = 2,

    /// <summary>Affected procedure document was updated.</summary>
    ProcedureUpdated = 3,

    /// <summary>Targeted training was delivered.</summary>
    TrainingDelivered = 4,

    /// <summary>Engineering design change was implemented.</summary>
    DesignChangeImplemented = 5,

    /// <summary>
    /// Closure via merge into another open CAPA on the same case
    /// (de-duplication path).
    /// </summary>
    DuplicateOfOtherCapa = 6,

    /// <summary>
    /// The CAPA is no longer applicable (e.g., circumstances changed).
    /// Requires Plant Manager or Compliance Officer review per §2.5.
    /// </summary>
    NoLongerApplicable = 7,

    /// <summary>
    /// Free-text justification; surfaces to Compliance review queue.
    /// </summary>
    Other = 8
}
