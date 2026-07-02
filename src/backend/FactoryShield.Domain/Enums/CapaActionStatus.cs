namespace FactoryShield.Domain.Enums;

/// <summary>
/// CAPA action status. The full status-transition matrix is enforced
/// by the application layer on the
/// <c>PATCH /v1/incidents/{id}/capa/{capaId}/status</c> endpoint
/// (api-contracts-resolver §4.3.2); this enum is the canonical
/// vocabulary for <see cref="FactoryShield.Domain.Entities.CorrectiveAction.ActionStatus"/>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum CapaActionStatus
{
    /// <summary>Just-created CAPA; not yet picked up by the owner.</summary>
    Open = 1,

    /// <summary>Owner has logged active work (evidence of motion).</summary>
    InProgress = 2,

    /// <summary>Work performed; pending verification.</summary>
    Completed = 3,

    /// <summary>Closure without execution (e.g., duplicate / no-longer-applicable).</summary>
    Cancelled = 4,

    /// <summary>
    /// Approved via <c>CAPA_VERIFICATION = APPROVE</c> approval flow.
    /// Reserved to the engine / verification approval event (not set
    /// directly via Resolver PATCH).
    /// </summary>
    Verified = 5,

    /// <summary>
    /// CAPA SLA breach arming fired by the SLA worker when
    /// <c>capa_sla_due_at &lt; now</c>. Engine-only — the Resolver cannot
    /// set this value directly via the PATCH endpoint.
    /// </summary>
    Overdue = 6,

    /// <summary>
    /// Owner has reported a blocker requiring external input or
    /// dependency resolution. SLA clock PAUSES, not resets.
    /// </summary>
    Blocked = 7
}
