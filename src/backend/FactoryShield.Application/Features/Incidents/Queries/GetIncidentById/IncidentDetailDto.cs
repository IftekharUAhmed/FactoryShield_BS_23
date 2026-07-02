using FactoryShield.Domain.Enums;

namespace FactoryShield.Application.Features.Incidents.Queries.GetIncidentById;

/// <summary>
/// Read-only projection of a <c>Case</c> aggregate. Surfaces every
/// field the GET endpoint needs to render the supervisor / reporter
/// detail page without forcing the API layer to expose EF Core
/// entity types.
/// </summary>
/// <remarks>
/// <para>
/// <strong>What this DTO does NOT include.</strong>
/// </para>
/// <list type="bullet">
///   <item>Internal lineage / RowVersion / xmin shadow columns.</item>
///   <item>Identity-access or audit-trail rows (those live behind
///         dedicated queries).</item>
///   <item>Confidentiality masking — applied at the handler boundary
///         in a later phase; Phase 1 returns the full projection
///         (the <c>[Authorize]</c> + tenant filter is the only
///         gate).</item>
/// </list>
/// </remarks>
public sealed record IncidentDetailDto(
    Guid Id,
    long Version,
    CaseState State,
    Guid TenantId,

    // Reporter-submitted basics
    IncidentCategory Category,
    Severity Severity,
    string ShortDescription,
    string? LongDescription,

    // Location
    Guid FacilityId,
    RmgDepartment Department,
    Guid? SectionId,
    Guid? LineId,
    Guid? MachineId,
    string? LocationText,

    // Lifecycle / routing / claim
    DateTime SubmittedAt,
    DateTime? TriagedAt,
    DateTime? AssignedAt,
    DateTime LastUpdatedAt,
    ApprovalLevel? RoutedToLevel,
    ApproverRole? RoutedToRole,
    Guid? ClaimedBy,
    DateTime? ClaimedAt,

    // SLA clocks
    DateTime? TriageSlaDueAt,
    DateTime? AssignmentSlaDueAt,
    DateTime? ResolutionSlaDueAt,

    // Reporter context
    ReporterMode ReporterMode,
    ReportingMode ReportingMode,
    ReporterVisibility ReporterVisibility,
    bool FollowUpAllowed,
    string PreferredLanguage,

    // 1:1 children (null when not yet populated)
    RmgContextDto? RmgContext,
    BusinessImpactDto? BusinessImpact);

/// <summary>
/// Projection of the 1:1 <c>rmg_context</c> row. Null on the parent
/// DTO when no RMG context has been populated yet (RMG is optional
/// context only — universal-factory posture).
/// </summary>
public sealed record RmgContextDto(
    Guid Id,
    string BuyerName,
    string StyleNumber,
    string? ProductionOrderId,
    RmgSubCategory? SubCategory,
    RmgDepartment? Department,
    Guid? LineId,
    DateTime PopulatedAt,
    Guid? PopulatedBy,
    RmgContextSource Source,
    decimal? ConfidenceScore);

/// <summary>
/// Projection of the 1:1 <c>business_impact</c> row. Null on the
/// parent DTO when no impact estimate has been recorded yet.
/// </summary>
public sealed record BusinessImpactDto(
    Guid Id,
    int? AffectedQuantity,
    UnitOfMeasure? UnitOfMeasure,
    decimal? EstimatedLossUsd,
    string? CurrencyNative,
    decimal? LossNativeAmount,
    decimal? FxRateSnapshot,
    DateTime? FxRateSnapshotAt,
    EstimationStage? EstimationStage,
    Guid? EstimatedBy,
    DateTime? EstimatedAt,
    ConfidenceLevel? Confidence,
    string? Notes);