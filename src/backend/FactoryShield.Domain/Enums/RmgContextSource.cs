namespace FactoryShield.Domain.Enums;

/// <summary>
/// Provenance of an <see cref="Entities.RmgContext"/> row (§12.1.11, AC-PI-03).
/// Triagers below confidence 0.85 from <see cref="PomAuto"/> or <see cref="QrPrefill"/>
/// are prompted to confirm or correct before the row becomes authoritative.
/// Maps to the API contract value <c>rmgContext.source</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum RmgContextSource
{
    /// <summary>Auto-populated from the Production Order Master system.</summary>
    PomAuto = 1,

    /// <summary>Triager overrode or confirmed the auto-populated values during triage.</summary>
    TriagerManual = 2,

    /// <summary>Auto-populated from a scanned QR code (<see cref="QrCodeId"/>).</summary>
    QrPrefill = 3,

    /// <summary>Reporter entered the values directly.</summary>
    ReporterInput = 4
}
