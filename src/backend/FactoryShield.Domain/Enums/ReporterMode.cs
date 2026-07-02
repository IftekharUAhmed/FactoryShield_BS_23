namespace FactoryShield.Domain.Enums;

/// <summary>
/// Defines how the Reporter reached FactoryShield at submission time.
/// Maps to the API contract value <c>governance.reporterMode</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum ReporterMode
{
    /// <summary>Authenticated, logged-in user (Bearer JWT).</summary>
    Login = 1,

    /// <summary>Unauthenticated guest session (<c>X-Guest-Session-Id</c>).</summary>
    Guest = 2,

    /// <summary>Anonymous reporter that entered via a QR code (<c>X-Qr-Code-Id</c>).</summary>
    QrAnonymous = 3,

    /// <summary>Authorized reporter creating a case on behalf of another worker (Epic 1 US-8).</summary>
    OnBehalf = 4
}
