namespace FactoryShield.Domain.Enums;

/// <summary>
/// Lifecycle of an offline-drafted incident on the reporter device, per
/// Epic 1 US-4 / Governance Spec §8. Surfaced to the reporter in the
/// "Not Synced" UI state. <see cref="Synced"/> and <see cref="SyncFailed"/>
/// are terminal from the device's perspective; <see cref="Draft"/>,
/// <see cref="Queued"/>, and <see cref="Syncing"/> are intermediate.
/// Maps to the API contract field <c>syncStatus</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum SyncStatus
{
    /// <summary>Reporter is still editing the draft.</summary>
    Draft = 1,

    /// <summary>Queued for sync on the device; not yet transmitted.</summary>
    Queued = 2,

    /// <summary>Sync request is in flight.</summary>
    Syncing = 3,

    /// <summary>Server has acknowledged and assigned a server incident ID.</summary>
    Synced = 4,

    /// <summary>Sync attempt failed; retry remains available.</summary>
    SyncFailed = 5
}
