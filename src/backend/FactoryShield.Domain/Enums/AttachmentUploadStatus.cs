namespace FactoryShield.Domain.Enums;

/// <summary>
/// Server-side upload state for an attachment. Tracks pre-signed URL lifecycle
/// and binary upload completion (Epic 1 US-3: upload failures do not invalidate
/// the incident — attachments remain retryable in <see cref="Pending"/>).
/// Maps to the API contract value <c>uploadStatus</c>.
/// </summary>
/// <remarks>
/// JSON wire values (UPPER_SNAKE_CASE) are produced by the API layer's
/// <c>JsonStringEnumConverter</c> + <c>JsonNamingPolicy.SnakeCaseUpper</c>.
/// </remarks>
public enum AttachmentUploadStatus
{
    /// <summary>Metadata accepted; binary not yet uploaded (pre-signed URL still valid).</summary>
    Pending = 1,

    /// <summary>Binary upload in flight.</summary>
    Uploading = 2,

    /// <summary>Binary upload completed; artifact is reachable.</summary>
    Uploaded = 3,

    /// <summary>Upload failed; reporter can retry. The parent incident is unaffected.</summary>
    Failed = 4
}