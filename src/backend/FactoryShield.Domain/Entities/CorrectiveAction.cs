using FactoryShield.Domain.Enums;

namespace FactoryShield.Domain.Entities;

/// <summary>
/// Aggregate root for a CAPA (Corrective and Preventive Action)
/// attached to an incident (api-contracts-resolver §4.2 / §4.3;
/// Monitoring &amp; Governance §2.4 / §4.5). A CAPA belongs to
/// exactly one <see cref="Case"/>; the case must be in
/// <see cref="CaseState.CapaExecution"/> and must carry an approved
/// <c>RCA_SIGNOFF</c> approval event before CAPA creation
/// (AC-INV-04 / AC-CAPA-01).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Optimistic concurrency.</strong> The CAPA row carries its
/// own <see cref="Version"/> concurrency token, mapped to the
/// PostgreSQL <c>corrective_action.version</c> <c>bigint</c> column.
/// Mismatch with the API request body's
/// <c>expectedCapaVersion</c> returns HTTP 409 (api-contracts §5.4)
/// and surfaces the current version in the response for retry.
/// </para>
/// <para>
/// <strong>Append-only audit immutability.</strong> Unlike the
/// audit-trail entities (<see cref="CaseStateLog"/>,
/// <see cref="ApprovalEvent"/>), the CAPA row itself IS mutated by
/// the status-PATCH endpoint. Audit completeness is preserved by
/// emitting a <see cref="CaseStateLog"/> row on every status
/// transition (§4.3 GrillMe); the row itself remains the
/// system-of-record for the CAPA's current state.
/// </para>
/// <para>
/// <strong>SLA.</strong> <see cref="CapaSlaDueAt"/> is set to
/// <c>min(dueDate, now + CAPA_SLA)</c> at creation (§4.5.1). The
/// narrower bound drives rule E-9 arming; the wider
/// <see cref="DueDate"/> remains the planner-visible target. After
/// a breach, rule E-9 fires once (NFR §4.5 GrillMe); substantive
/// CAPA progress within 4 hours auto-resolves the alert.
/// </para>
/// <para>
/// Pure POCO with no EF Core data annotations; mapping lives in the
/// Infrastructure layer.
/// </para>
/// </remarks>
public class CorrectiveAction
{
    // ──────────────────────────────────────────────────────────────
    //  Identity & concurrency
    // ──────────────────────────────────────────────────────────────

    /// <summary>Surrogate primary key (UUID v4).</summary>
    public Guid Id { get; set; }

    /// <summary>Foreign key to the owning <see cref="Case"/>.</summary>
    public Guid CaseId { get; set; }

    /// <summary>
    /// Application-level optimistic-concurrency token. Surfaced as
    /// <c>expectedCapaVersion</c> on the PATCH endpoint; mismatch
    /// returns HTTP 409 with the current value for retry (§4.3).
    /// </summary>
    public long Version { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  CAPA content
    // ──────────────────────────────────────────────────────────────

    /// <summary>Worker-facing title. Max 160 characters per the API contract.</summary>
    public string ActionTitle { get; set; } = string.Empty;

    /// <summary>Free-text detail. Max 2,000 characters per the API contract.</summary>
    public string? ActionDescription { get; set; }

    /// <summary>CAPA type (corrective vs preventive). See §4.2.1.</summary>
    public CapaType CapaType { get; set; }

    /// <summary>Drives sub-clock weighting and notification priority.</summary>
    public CapaPriority Priority { get; set; }

    /// <summary>
    /// User id of the named CAPA owner. The server validates that
    /// the user holds a role with department / facility match for the
    /// case (§4.2.1).
    /// </summary>
    public Guid AssignedOwnerUserId { get; set; }

    /// <summary>
    /// Server-echoed display name of the assigned owner. Denormalized
    /// for audit-export readability; the canonical identity lives on
    /// <see cref="AssignedOwnerUserId"/>.
    /// </summary>
    public string AssignedOwnerDisplayName { get; set; } = string.Empty;

    /// <summary>
    /// Optional second named user (often a department head) who
    /// co-signs CAPA completion. When present, a
    /// <c>CAPA_VERIFICATION</c> approval event requires this user's
    /// signature in addition to the Compliance Officer's
    /// (§2.5 RACI Activity 16).
    /// </summary>
    public Guid? DelegatedApproverUserId { get; set; }

    /// <summary>
    /// Server-echoed display name of the delegated approver. Null when
    /// <see cref="DelegatedApproverUserId"/> is null.
    /// </summary>
    public string? DelegatedApproverDisplayName { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Timing / SLA / status
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The Resolver's planning target. Validated to be &lt;= now +
    /// maxCapaHorizonDays (default 30). The visible target for the
    /// planner; the E-9 SLA boundary uses the closer of <see cref="DueDate"/>
    /// and <see cref="CapaSlaDueAt"/>.
    /// </summary>
    public DateTime DueDate { get; set; }

    /// <summary>
    /// Current completion percentage (0–100). Must equal 100 when
    /// <see cref="ActionStatus"/> transitions to
    /// <see cref="CapaActionStatus.Completed"/>.
    /// </summary>
    public int CompletionPercentage { get; set; }

    /// <summary>
    /// Current CAPA action status. The full §4.3.2 transition matrix
    /// is enforced in the application layer.
    /// </summary>
    public CapaActionStatus ActionStatus { get; set; }

    /// <summary>
    /// Closure timestamp. Populated when
    /// <see cref="ActionStatus"/> transitions to
    /// <see cref="CapaActionStatus.Completed"/>; null otherwise.
    /// </summary>
    public DateTime? CompletionDate { get; set; }

    /// <summary>
    /// Effective SLA due timestamp, clamped to
    /// <c>min(dueDate, now + CAPA_SLA)</c> at creation. Drives the
    /// E-9 arming boundary; immutable to the Resolver.
    /// </summary>
    public DateTime CapaSlaDueAt { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Provenance
    // ──────────────────────────────────────────────────────────────

    /// <summary>User id of the original CAPA author (typically the Resolver).</summary>
    public Guid CreatedByUserId { get; set; }

    /// <summary>
    /// Role snapshot of the CAPA author at the moment of creation
    /// (preserved even if the user's role changes later — same
    /// pattern as §12.1.13 <c>actor_role_at_time_of_post</c>).
    /// </summary>
    public ApproverRole CreatedByRole { get; set; }

    /// <summary>Server-side creation timestamp (UTC, <c>timestamptz</c>).</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>
    /// Closure reason. Populated when
    /// <see cref="ActionStatus"/> is
    /// <see cref="CapaActionStatus.Completed"/> or
    /// <see cref="CapaActionStatus.Cancelled"/>; null otherwise.
    /// </summary>
    public CapaClosureReason? ClosureReason { get; set; }

    /// <summary>
    /// Server-side last-modified timestamp (UTC). Updated on every
    /// status change.
    /// </summary>
    public DateTime LastUpdatedAt { get; set; }

    /// <summary>
    /// Defense-in-depth row version (Postgres xmin). Append-only audit
    /// tables do not need this; the CAPA row IS mutable, so xmin
    /// complements the explicit <see cref="Version"/> token.
    /// </summary>
    public byte[]? RowVersion { get; set; }

    // ──────────────────────────────────────────────────────────────
    //  Navigation
    // ──────────────────────────────────────────────────────────────

    /// <summary>Navigation back to the owning <see cref="Case"/>.</summary>
    public Case? Case { get; set; }
}
