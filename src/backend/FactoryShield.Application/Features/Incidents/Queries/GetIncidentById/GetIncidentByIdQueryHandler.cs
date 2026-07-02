using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Entities;
using MediatR;

namespace FactoryShield.Application.Features.Incidents.Queries.GetIncidentById;

/// <summary>
/// Handles <see cref="GetIncidentByIdQuery"/> by loading the
/// <see cref="Case"/> aggregate (with 1:1 <c>rmg_context</c> and
/// <c>business_impact</c> children eager-loaded by the repository)
/// and projecting it to the read-side
/// <see cref="IncidentDetailDto"/>.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Read-only path.</strong> Uses
/// <see cref="ICaseRepository.GetByIdAsync"/>, which is implemented
/// with <c>AsNoTracking()</c> — safe for projection to a DTO.
/// </para>
/// <para>
/// <strong>Visibility gate.</strong> Phase 1 enforces visibility via
/// the tenant filter embedded in <c>GetByIdAsync</c> (the
/// <c>c.TenantId == tenantId</c> predicate). Cases that exist in a
/// different tenant OR do not exist at all both produce a
/// <c>null</c> result here; the controller maps that to 404. The
/// finer-grained role / reporting-mode masking rules from
/// api-contracts-incident.md §9.2 / §9.3 are deferred to Phase 2
/// (the audit identifies this as a follow-up gap).
/// </para>
/// </remarks>
public sealed class GetIncidentByIdQueryHandler
    : IRequestHandler<GetIncidentByIdQuery, IncidentDetailDto?>
{
    private readonly ICaseRepository _caseRepository;

    /// <summary>
    /// Creates a new <see cref="GetIncidentByIdQueryHandler"/>
    /// bound to the supplied case repository.
    /// </summary>
    public GetIncidentByIdQueryHandler(ICaseRepository caseRepository)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
    }

    /// <inheritdoc />
    public async Task<IncidentDetailDto?> Handle(
        GetIncidentByIdQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var caseEntity = await _caseRepository
            .GetByIdAsync(request.TenantId, request.IncidentId, cancellationToken)
            .ConfigureAwait(false);

        if (caseEntity is null)
        {
            return null; // not visible → controller renders 404
        }

        return Project(caseEntity);
    }

    /// <summary>
    /// Projects the loaded <see cref="Case"/> aggregate to the
    /// transport-layer <see cref="IncidentDetailDto"/>. 1:1 children
    /// are included when present; null when the case has not yet
    /// been triaged with the corresponding optional block.
    /// </summary>
    private static IncidentDetailDto Project(Case c) => new(
        Id: c.Id,
        Version: c.Version,
        State: c.State,
        TenantId: c.TenantId,

        Category: c.Category,
        Severity: c.Severity,
        ShortDescription: c.ShortDescription,
        LongDescription: c.LongDescription,

        FacilityId: c.FacilityId,
        Department: c.Department,
        SectionId: c.SectionId,
        LineId: c.LineId,
        MachineId: c.MachineId,
        LocationText: c.LocationText,

        SubmittedAt: c.SubmittedAt,
        TriagedAt: c.TriagedAt,
        AssignedAt: c.AssignedAt,
        LastUpdatedAt: c.LastUpdatedAt,
        RoutedToLevel: c.RoutedToLevel,
        RoutedToRole: c.RoutedToRole,
        ClaimedBy: c.ClaimedBy,
        ClaimedAt: c.ClaimedAt,

        TriageSlaDueAt: c.TriageSlaDueAt,
        AssignmentSlaDueAt: c.AssignmentSlaDueAt,
        ResolutionSlaDueAt: c.ResolutionSlaDueAt,

        ReporterMode: c.ReporterMode,
        ReportingMode: c.ReportingMode,
        ReporterVisibility: c.ReporterVisibility,
        FollowUpAllowed: c.FollowUpAllowed,
        PreferredLanguage: c.PreferredLanguage,

        RmgContext: c.RmgContext is null ? null : new RmgContextDto(
            Id: c.RmgContext.Id,
            BuyerName: c.RmgContext.BuyerName,
            StyleNumber: c.RmgContext.StyleNumber,
            ProductionOrderId: c.RmgContext.ProductionOrderId,
            SubCategory: c.RmgContext.SubCategory,
            Department: c.RmgContext.Department,
            LineId: c.RmgContext.LineId,
            PopulatedAt: c.RmgContext.PopulatedAt,
            PopulatedBy: c.RmgContext.PopulatedBy,
            Source: c.RmgContext.Source,
            ConfidenceScore: c.RmgContext.ConfidenceScore),

        BusinessImpact: c.BusinessImpact is null ? null : new BusinessImpactDto(
            Id: c.BusinessImpact.Id,
            AffectedQuantity: c.BusinessImpact.AffectedQuantity,
            UnitOfMeasure: c.BusinessImpact.UnitOfMeasure,
            EstimatedLossUsd: c.BusinessImpact.EstimatedLossUsd,
            CurrencyNative: c.BusinessImpact.CurrencyNative,
            LossNativeAmount: c.BusinessImpact.LossNativeAmount,
            FxRateSnapshot: c.BusinessImpact.FxRateSnapshot,
            FxRateSnapshotAt: c.BusinessImpact.FxRateSnapshotAt,
            EstimationStage: c.BusinessImpact.EstimationStage,
            EstimatedBy: c.BusinessImpact.EstimatedBy,
            EstimatedAt: c.BusinessImpact.EstimatedAt,
            Confidence: c.BusinessImpact.Confidence,
            Notes: c.BusinessImpact.Notes));
}