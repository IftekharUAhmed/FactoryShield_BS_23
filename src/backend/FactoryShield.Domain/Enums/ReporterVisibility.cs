namespace FactoryShield.Domain.Enums;

/// <summary>
/// Drives whether the reporter identity fields render for a particular viewer.
/// Combines <see cref="Enums.ReportingMode"/> + the caller's role.
/// Maps to the API contract value <c>confidentiality.reporterVisibility</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum ReporterVisibility
{
    /// <summary>Full identity visible (Normal reporting).</summary>
    Visible = 1,

    /// <summary>Identity masked as "Reporter A" (Confidential reporting; non-authorized viewers).</summary>
    Masked = 2,

    /// <summary>Identity completely suppressed (Anonymous Guest / Anonymous QR).</summary>
    Hidden = 3
}
