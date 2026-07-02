namespace FactoryShield.Domain.Enums;

/// <summary>
/// CAPA override reason. Required when
/// <c>override.isOverride = true</c> on the
/// <c>PATCH /v1/incidents/{id}/capa/{capaId}/status</c> endpoint
/// (api-contracts-resolver §4.3).
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum CapaOverrideReason
{
    /// <summary>
    /// Plant Manager performs an operational override (e.g., extends a
    /// CAPA due to genuine in-flight work). Does NOT bypass the fresh
    /// RCA requirement after the rejection-loop threshold (AC-CAPA-05).
    /// </summary>
    OperationalOverride = 1,

    /// <summary>
    /// Compliance Officer overrides a verification rejection and signs
    /// the CAPA off without a fresh CAPA owner redo.
    /// </summary>
    VerificationOverride = 2,

    /// <summary>
    /// Acknowledgment of an E-9 SLA breach under
    /// <see cref="CapaOverrideReason"/> control. Must be paired with
    /// <c>acknowledgeE9Breach = true</c> and a free-text reason of
    /// length &gt;= 20 chars.
    /// </summary>
    E9Remediation = 3
}
