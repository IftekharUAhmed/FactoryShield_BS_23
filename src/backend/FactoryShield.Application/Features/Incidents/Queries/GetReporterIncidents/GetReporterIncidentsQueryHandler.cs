using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using MediatR;

namespace FactoryShield.Application.Features.Incidents.Queries.GetReporterIncidents;

/// <summary>
/// Handles <see cref="GetReporterIncidentsQuery"/> by delegating to
/// the caller-scoped read method on <see cref="ICaseRepository"/>
/// and projecting the repository rows to the wire-shape
/// <see cref="ReporterIncidentsDto"/>.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Read-only path.</strong> Uses
/// <see cref="ICaseRepository.GetListByReporterIdAsync"/>, which is
/// implemented with <c>AsNoTracking()</c> — safe for projection to a
/// DTO without polluting the change tracker.
/// </para>
/// <para>
/// <strong>Strict caller scoping.</strong> The handler accepts the
/// reporter id only from the query record (which the controller
/// populates from the JWT <c>sub</c> claim). There is no
/// query-parameter override and no IHttpContextAccessor indirection —
/// the Application layer never reads the HTTP request directly.
/// </para>
/// <para>
/// <strong>Page clamp.</strong> The handler clamps
/// <c>pageSize</c> to the spec ceiling (200) before delegating, so a
/// malicious client cannot pull an unbounded page even if the
/// controller binding layer is bypassed.
/// </para>
/// </remarks>
public sealed class GetReporterIncidentsQueryHandler
    : IRequestHandler<GetReporterIncidentsQuery, ReporterIncidentsDto>
{
    private const int MaxPageSize = 200;

    private readonly ICaseRepository _caseRepository;

    /// <summary>
    /// Creates a new <see cref="GetReporterIncidentsQueryHandler"/>
    /// bound to the supplied case repository.
    /// </summary>
    public GetReporterIncidentsQueryHandler(ICaseRepository caseRepository)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
    }

    /// <inheritdoc />
    public async Task<ReporterIncidentsDto> Handle(
        GetReporterIncidentsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Clamp pageSize defensively — even though the controller
        // also clamps, defence in depth at the Application boundary
        // protects against misuse from a future caller (e.g.,
        // background workers invoking the handler directly).
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);

        var filter = new ReporterIncidentListFilter
        {
            ReporterId = request.ReporterId,
            States = request.States,
            Page = page,
            PageSize = pageSize,
        };

        var pageResult = await _caseRepository
            .GetListByReporterIdAsync(filter, cancellationToken)
            .ConfigureAwait(false);

        // Project the repository rows to the wire-shape DTOs.
        // RMG context is preserved as-is (null when the case has not
        // been triaged with an RMG context yet — universal-factory).
        var items = pageResult.Items
            .Select(row => new ReporterIncidentItemDto(
                Id: row.Id,
                Version: row.Version,
                State: row.State,
                Category: row.Category,
                Severity: row.Severity,
                ShortDescription: row.ShortDescription,
                FacilityId: row.FacilityId,
                Department: row.Department,
                SubmittedAt: row.SubmittedAt,
                LastUpdatedAt: row.LastUpdatedAt,
                RoutedToLevel: row.RoutedToLevel,
                RoutedToRole: row.RoutedToRole,
                ClaimedBy: row.ClaimedBy,
                ClaimedAt: row.ClaimedAt,
                TriageSlaDueAt: row.TriageSlaDueAt,
                AssignmentSlaDueAt: row.AssignmentSlaDueAt,
                ResolutionSlaDueAt: row.ResolutionSlaDueAt,
                TenantId: row.TenantId,
                RmgContext: row.RmgContext is null ? null : new RmgContextSummaryDto(
                    BuyerName: row.RmgContext.BuyerName,
                    StyleNumber: row.RmgContext.StyleNumber,
                    SubCategory: row.RmgContext.SubCategory,
                    Department: row.RmgContext.Department)))
            .ToList();

        return new ReporterIncidentsDto(
            Page: pageResult.Page,
            PageSize: pageResult.PageSize,
            TotalCount: pageResult.TotalCount,
            Items: items);
    }
}
