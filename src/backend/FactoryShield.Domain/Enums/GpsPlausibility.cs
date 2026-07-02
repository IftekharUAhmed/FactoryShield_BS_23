namespace FactoryShield.Domain.Enums;

/// <summary>
/// Server-computed GPS plausibility against the plant geofence (Governance Spec
/// §3.5 GrillMe row). Computed, not stored — included in the read response for
/// triager visibility; the flag does not block submission.
/// Maps to the API contract value <c>governance.gpsPlausibility</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum GpsPlausibility
{
    /// <summary>Coordinates fall within the facility's geofence.</summary>
    WithinGeofence = 1,

    /// <summary>Coordinates fall outside the geofence; triager should review.</summary>
    OutsideGeofence = 2,

    /// <summary>GPS not captured (device had no fix, consent denied, or feature not available).</summary>
    Unavailable = 3
}
