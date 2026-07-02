using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using MediatR;

namespace FactoryShield.Application.Features.Resolutions.Queries.GetAssignedIncidents;

/// <summary>
/// Handles <see cref="GetAssignedIncidentsQuery"/> by delegating to
/// the caller-scoped read method on <see cref="ICaseRepository"/>
/// and projecting the rows to the wire-shape
/// <see cref="AssignedIncidentsDto"/>.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Read-only path.</strong> Uses
/// <see cref="ICaseRepository.GetAssignedListAsync"/>, which is
/// implemented with <c>AsNoTracking()</c> and joins through the
/// CAPA table to find cases where the calling user is the named
/// owner of at least one CAPA (Monitoring &amp; Governance §2.4 /
/// §4.5).
/// </para>
/// <para>
/// <strong>Tenant gate.</strong> The handler passes the JWT-derived
/// <c>TenantId</c> through to the repository, which enforces a
/// tenant filter at the SQL level. A caller from tenant A cannot
/// see cases from tenant B even if a CAPA owner id happens to
/// collide across tenants.
/// </para>
/// <para>
/// <strong>Page clamp.</strong> The handler clamps
/// <c>pageSize</c> to the spec ceiling (200) before delegating so a
/// malicious client cannot pull an unbounded page even if the
/// controller binding layer is bypassed.
/// </para>
/// </remarks>
public sealed class GetAssignedIncidentsQueryHandler
    : IRequestHandler<GetAssignedIncidentsQuery, AssignedIncidentsDto>
{
    private const int MaxPageSize = 200;

    private readonly ICaseRepository _caseRepository;

    /// <summary>
    /// Creates a new <see cref="GetAssignedIncidentsQueryHandler"/>
    /// bound to the supplied case repository.
    /// </summary>
    public GetAssignedIncidentsQueryHandler(ICaseRepository caseRepository)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
    }

    /// <inheritdoc />
    public async Task<AssignedIncidentsDto> Handle(
        GetAssignedIncidentsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Clamp pageSize defensively — even though the controller
        // also clamps, defence in depth at the Application boundary
        // protects against misuse from a future caller.
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);

        var filter = new AssignedIncidentListFilter
        {
            TenantId = request.TenantId,
            ResolverId = request.ResolverId,
            States = request.States,
            Page = page,
            PageSize = pageSize,
        };

        var pageResult = await _caseRepository
            .GetAssignedListAsync(filter, cancellationToken)
            .ConfigureAwait(false);

        // Project the repository rows to the wire-shape DTOs.
        // RMG context is preserved as-is (null when the case has not
        // been triaged with an RMG context yet — universal-factory).
        var items = pageResult.Items
            .Select(row => new AssignedIncidentItemDto(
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

        return new AssignedIncidentsDto(
            Page: pageResult.Page,
            PageSize: pageResult.PageSize,
            TotalCount: pageResult.TotalCount,
            Items: items);
    }
}