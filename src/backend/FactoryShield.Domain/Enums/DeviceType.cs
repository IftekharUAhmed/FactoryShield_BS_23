namespace FactoryShield.Domain.Enums;

/// <summary>
/// Reporter's physical entry point. Drives layout adaptation only (Approver Epic 2
/// §US-1 AC-2) and analytics segmentation; it never hides functionality.
/// Maps to the API contract value <c>deviceType</c> on the guest-session request.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum DeviceType
{
    /// <summary>Personal phone with the FactoryShield app installed.</summary>
    Mobile = 1,

    /// <summary>Shared floor kiosk.</summary>
    Kiosk = 2,

    /// <summary>Shared tablet (e.g., supervisor-area tablet).</summary>
    Tablet = 3,

    /// <summary>Desktop / browser-based entry.</summary>
    Desktop = 4
}
