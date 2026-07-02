namespace FactoryShield.Domain.Enums;

/// <summary>
/// What kind of evidence artifact is attached (Epic 1 US-3).
/// Maps to the API contract value <c>attachmentType</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum AttachmentType
{
    /// <summary>Photographic evidence (JPEG / PNG / HEIC).</summary>
    Photo = 1,

    /// <summary>Voice note (audio / voice-to-text transcript).</summary>
    VoiceNote = 2,

    /// <summary>Supporting document (PDF, spreadsheet, log extract).</summary>
    Document = 3
}
