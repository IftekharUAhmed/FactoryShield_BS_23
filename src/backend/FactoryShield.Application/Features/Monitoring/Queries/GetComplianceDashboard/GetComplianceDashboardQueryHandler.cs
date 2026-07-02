using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using MediatR;

namespace FactoryShield.Application.Features.Monitoring.Queries.GetComplianceDashboard;

/// <summary>
/// Handles <see cref="GetComplianceDashboardQuery"/> by issuing
/// three parallel paged reads against the
/// <see cref="ICaseRepository"/> + one count read, and assembling
/// the §10.4 widget envelope.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Read-only path.</strong> All four repository calls use
/// <c>AsNoTracking()</c> on the Infrastructure side; the handler
/// does not pollute the change tracker.
/// </para>
/// <para>
/// <strong>Parallel fan-out.</strong> The three widget paged reads
/// and the count read are awaited in parallel via
/// <c>Task.WhenAll</c> — the dashboard is a one-shot snapshot, so
/// the four queries can race without introducing inconsistency.
/// </para>
/// <para>
/// <strong>Page clamp.</strong> <c>pageSize</c> is clamped to the
/// API contract ceiling (200) before delegating so a malicious
/// caller cannot pull an unbounded page even if the controller
/// binding layer is bypassed.
/// </para>
/// <para>
/// <strong>Tenant scoping.</strong> The query record's
/// <see cref="GetComplianceDashboardQuery.TenantId"/> is the hard
/// partition; the handler stamps it into every filter set.
/// </para>
/// </remarks>
public sealed class GetComplianceDashboardQueryHandler
    : IRequestHandler<GetComplianceDashboardQuery, ComplianceDashboardDto>
{
    private const int MaxPageSize = 200;

    private readonly ICaseRepository _caseRepository;

    /// <summary>
    /// Creates a new <see cref="GetComplianceDashboardQueryHandler"/>
    /// bound to the supplied case repository.
    /// </summary>
    public GetComplianceDashboardQueryHandler(ICaseRepository caseRepository)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
    }

    /// <inheritdoc />
    public async Task<ComplianceDashboardDto> Handle(
        GetComplianceDashboardQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);

        var filter = new MonitoringListFilter
        {
            TenantId = request.TenantId,
            Page = page,
            PageSize = pageSize,
        };

        // Parallel fan-out — three paged widget reads + one counts read.
        var overdueTask = _caseRepository.GetOverdueCapasAsync(filter, cancellationToken);
        var repeatFailureTask = _caseRepository.GetRepeatFailureCapasAsync(filter, cancellationToken);
        var financialTask = _caseRepository.GetFinancialEscalationsAsync(filter, cancellationToken);
        var countsTask = _caseRepository.GetComplianceCountsAsync(request.TenantId, cancellationToken);

        await Task.WhenAll(overdueTask, repeatFailureTask, financialTask, countsTask)
            .ConfigureAwait(false);

        var overdueResult = await overdueTask.ConfigureAwait(false);
        var repeatFailureResult = await repeatFailureTask.ConfigureAwait(false);
        var financialResult = await financialTask.ConfigureAwait(false);
        var counts = await countsTask.ConfigureAwait(false);

        // Project the repository rows to the wire-shape DTOs.
        var overdueItems = overdueResult.Items
            .Select(row => new OverdueCapaItemDto(
                CapaId: row.CapaId,
                CaseId: row.CaseId,
                CaseShortDescription: row.CaseShortDescription,
                CaseSeverity: row.CaseSeverity,
                CaseState: row.CaseState,
                CapaActionTitle: row.CapaActionTitle,
                CapaPriority: row.CapaPriority,
                ActionStatus: row.ActionStatus,
                AssignedOwnerUserId: row.AssignedOwnerUserId,
                AssignedOwnerDisplayName: row.AssignedOwnerDisplayName,
                CapaSlaDueAt: row.CapaSlaDueAt,
                OverdueHours: row.OverdueHours,
                TenantId: row.TenantId))
            .ToList();

        var repeatFailureItems = repeatFailureResult.Items
            .Select(row => new RepeatFailureCapaItemDto(
                CaseId: row.CaseId,
                CaseShortDescription: row.CaseShortDescription,
                CaseSeverity: row.CaseSeverity,
                CaseState: row.CaseState,
                LatestCapaId: row.LatestCapaId,
                LatestCapaActionTitle: row.LatestCapaActionTitle,
                RejectionCount: row.RejectionCount,
                LastRejectionAt: row.LastRejectionAt,
                TenantId: row.TenantId))
            .ToList();

        var financialItems = financialResult.Items
            .Select(row => new FinancialEscalationItemDto(
                CaseId: row.CaseId,
                CaseShortDescription: row.CaseShortDescription,
                CaseSeverity: row.CaseSeverity,
                CaseState: row.CaseState,
                EscalationEventId: row.EscalationEventId,
                FiredAt: row.FiredAt,
                EstimatedLossUsd: row.EstimatedLossUsd,
                NotifiedUserIds: row.NotifiedUserIds,
                TenantId: row.TenantId))
            .ToList();

        return new ComplianceDashboardDto(
            Counts: new ComplianceDashboardCountsDto(
                OverdueCapaCount: counts.OverdueCapaCount,
                RepeatFailureCapaCount: counts.RepeatFailureCapaCount,
                FinancialEscalationCount: counts.FinancialEscalationCount,
                TenantId: counts.TenantId,
                SnapshotAt: counts.SnapshotAt),
            OverdueCapas: new PagedWidget<OverdueCapaItemDto>(
                Page: overdueResult.Page,
                PageSize: overdueResult.PageSize,
                TotalCount: overdueResult.TotalCount,
                Items: overdueItems),
            RepeatFailureCapas: new PagedWidget<RepeatFailureCapaItemDto>(
                Page: repeatFailureResult.Page,
                PageSize: repeatFailureResult.PageSize,
                TotalCount: repeatFailureResult.TotalCount,
                Items: repeatFailureItems),
            FinancialEscalations: new PagedWidget<FinancialEscalationItemDto>(
                Page: financialResult.Page,
                PageSize: financialResult.PageSize,
                TotalCount: financialResult.TotalCount,
                Items: financialItems));
    }
}