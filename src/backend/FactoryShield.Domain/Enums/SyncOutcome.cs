namespace FactoryShield.Domain.Enums;

/// <summary>
/// Per-payload outcome returned to the device after a bulk sync call
/// (<c>POST /v1/incidents/sync</c>, contract §4.3.2). Drives the device-side
/// transition for the corresponding draft (replace <c>localDraftId</c> with
/// the server <c>incidentId</c>, or surface <c>errors[]</c> to the reporter).
/// Maps to the API contract field <c>results[].outcome</c> / <c>duplicates[].outcome</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum SyncOutcome
{
    /// <summary>New incident created on the server.</summary>
    Synced = 1,

    /// <summary>
    /// <c>offlinePayloadHash</c> matches an existing case. The device should
    /// replace its local draft ID with <c>existingIncidentId</c> and treat the
    /// draft as synced.
    /// </summary>
    Duplicate = 2,

    /// <summary>One or more fields invalid; reporter-visible <c>errors[]</c> returned.</summary>
    FailedValidation = 3,

    /// <summary>Submission rejected by quota / category-policy.</summary>
    FailedQuota = 4,

    /// <summary>Transient server error; client retries with backoff (max 5 within 24h).</summary>
    FailedServer = 5
}
