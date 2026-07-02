namespace FactoryShield.Domain.Enums;

/// <summary>
/// Discrete action recorded on an
/// <see cref="FactoryShield.Domain.Entities.ApprovalEvent"/>.
/// </summary>
/// <remarks>
/// <para>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </para>
/// <para>
/// <c>Reject</c> and <c>RequestChanges</c> require a free-text
/// <c>comment</c> of length &gt;= 10 (Monitoring §2.5.1, NFR-AI-02);
/// both rules are enforced at the API layer (HTTP 422) and the DB
/// CHECK constraint on <c>approval_event.comment</c>.
/// </para>
/// </remarks>
public enum ApprovalAction
{
    /// <summary>The approver accepts the artifact (RCA / CAPA verification / closure).</summary>
    Approve = 1,

    /// <summary>
    /// The approver rejects the artifact and the case routes back to a
    /// prior stage (Monitoring §2.5.2). Rejection carries a mandatory
    /// free-text comment.
    /// </summary>
    Reject = 2,

    /// <summary>
    /// The approver requests specific changes before approving.
    /// Behaves like <see cref="Reject"/> for downstream routing and
    /// comment enforcement.
    /// </summary>
    RequestChanges = 3,

    /// <summary>
    /// The approver delegates the decision to another named user.
    /// Captures <c>approval_event.cosigner_id</c>.
    /// </summary>
    Delegate = 4
}
