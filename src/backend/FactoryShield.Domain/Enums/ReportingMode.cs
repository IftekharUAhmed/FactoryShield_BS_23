namespace FactoryShield.Domain.Enums;

/// <summary>
/// Privacy classification of an incident. Drives identity visibility (§9) for both
/// the Reporter-facing status view and the back-office review experience.
/// Maps to the API contract value <c>confidentiality.reportingMode</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum ReportingMode
{
    /// <summary>Standard reporter with full identity visible to authorized reviewers.</summary>
    Normal = 1,

    /// <summary>Identity stored in the audit log but masked as "Reporter A" for non-authorized viewers (§9.3).</summary>
    Confidential = 2,

    /// <summary>Reporter identity, device ID, and IP are never stored (§9.2).</summary>
    AnonymousGuest = 3,

    /// <summary>Anonymous QR entry; identity suppressed; a reference token is issued for follow-up.</summary>
    AnonymousQr = 4
}
