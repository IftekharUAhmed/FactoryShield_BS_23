using FactoryShield.Domain.Enums;

namespace FactoryShield.Domain.Entities;

/// <summary>
/// Immutable, append-only record of an approval action in the
/// multi-stage approval flow (Monitoring &amp; Governance Spec §2.5 /
/// §12.1.10). Patterned after <c>identity_access_audit</c>:
/// INSERT-only at the DB role level.
/// </summary>
/// <remarks>
/// <para>
/// Three approval stages produce <see cref="ApprovalEvent"/> rows:
///
/// </para>
/// <list type="bullet">
///   <item><see cref="ApprovalStage.RcaSignOff"/> — end of <see cref="CaseState.RcaReview"/>.</item>
///   <item><see cref="ApprovalStage.CapaVerification"/> — end of <see cref="CaseState.Verification"/>.</item>
///   <item><see cref="ApprovalStage.CaseClosure"/> — end of <see cref="CaseState.Resolved"/>.</item>
/// </list>
/// <para>
/// The application layer enforces the §2.5.1 mandatory rules — dual
/// control, comment on <see cref="ApprovalAction.Reject"/> /
/// <see cref="ApprovalAction.RequestChanges"/>, and AI-validation
/// traceability via <see cref="ValidatedByUserId"/>. The DB layer
/// enforces the comment floor via a CHECK constraint added in the
/// migration:
/// <c>char_length(trim(comment)) &gt;= 10 WHEN action IN ('REJECT','REQUEST_CHANGES')</c>.
/// </para>
/// <para>
/// Audit-trail integrity (NFR-SEC-05) is enforced by an INSERT-only
/// DB role; the Infrastructure layer installs the trigger, and EF
/// Core maps <c>xmin</c> as a defense-in-depth shadow row-version
/// property to detect any bypass attempt.
/// </para>
/// <para>
/// Pure POCO with no EF Core data annotations; mapping lives in the
/// Infrastructure layer.
/// </para>
/// </remarks>
public class ApprovalEvent
{
    /// <summary>Surrogate primary key (UUID v4).</summary>
    public Guid Id { get; set; }

    /// <summary>Foreign key to the owning <see cref="Case"/>.</summary>
    public Guid CaseId { get; set; }

    /// <summary>
    /// Which approval stage produced this row
    /// (Monitoring §2.5 RACI table).
    /// </summary>
    public ApprovalStage ApprovalStage { get; set; }

    /// <summary>
    /// The discrete action taken. <see cref="ApprovalAction.Reject"/>
    /// and <see cref="ApprovalAction.RequestChanges"/> require a
    /// non-empty <see cref="Comment"/>.
    /// </summary>
    public ApprovalAction Action { get; set; }

    /// <summary>
    /// The approver who performed the action. Always populated —
    /// system transitions do not produce approval events.
    /// </summary>
    public Guid ActorId { get; set; }

    /// <summary>
    /// Required for <see cref="ApprovalStage.CapaVerification"/> and
    /// <see cref="ApprovalStage.CaseClosure"/> when dual-control
    /// applies (§2.5.1 Rule 1). Null on <see cref="ApprovalStage.RcaSignOff"/>
    /// rows in single-actor mode.
    /// </summary>
    public Guid? CosignerId { get; set; }

    /// <summary>
    /// Mandatory free-text justification when
    /// <see cref="Action"/> is <see cref="ApprovalAction.Reject"/> or
    /// <see cref="ApprovalAction.RequestChanges"/>. Length floor &gt;= 10
    /// characters after trim is enforced at both the API (HTTP 422)
    /// and the DB layer (CHECK constraint).
    /// </summary>
    public string? Comment { get; set; }

    /// <summary>
    /// FK or URL to the artifact being approved (RCA draft, CAPA
    /// record, closure report). Opaque to the application — stored
    /// verbatim and surfaced in the audit-trail exporter (R-AU-01).
    /// </summary>
    public string? SourceArtifactRef { get; set; }

    /// <summary>
    /// When the action was informed by an AI summary (Monitoring
    /// §9.8), the user who validated the AI output before this
    /// approval. Required (HTTP 422 otherwise) when the consuming
    /// action referenced an AI summary; AC-AI-02.
    /// </summary>
    public Guid? ValidatedByUserId { get; set; }

    /// <summary>
    /// Actor's device clock at the time of the approval. Informational.
    /// </summary>
    public DateTime? DeviceTimestamp { get; set; }

    /// <summary>
    /// Authoritative server-side timestamp (UTC). Drives audit-trail
    /// ordering and the <c>vw_approval_trail_case(case_id)</c>
    /// materialized view (Monitoring §2.5.3).
    /// </summary>
    public DateTime ServerTimestamp { get; set; }

    /// <summary>
    /// One-way hash of (ip_address, session_id). Tamper-evidence only —
    /// NOT used for authentication or rate-limiting. Stored as a
    /// hex-encoded string per the §12.1.10 column type.
    /// </summary>
    public string? IpSessionHash { get; set; }

    /// <summary>
    /// Defense-in-depth row version (Postgres xmin). Append-only tables
    /// technically do not need a concurrency token; the xmin shadow
    /// surfaces any out-of-band UPDATE that bypasses the trigger.
    /// </summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>Navigation back to the owning <see cref="Case"/>.</summary>
    public Case? Case { get; set; }
}
