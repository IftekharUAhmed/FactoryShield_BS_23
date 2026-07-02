using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Approvals.Queries.GetReviewQueue;

/// <summary>
/// Handles <see cref="GetReviewQueueQuery"/> by delegating to the
/// caller-scoped read method on <see cref="ICaseRepository"/> and
/// projecting the rows to the wire-shape <see cref="ReviewQueueDto"/>.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Read-only path.</strong> Uses
/// <see cref="ICaseRepository.GetReviewQueueAsync"/>, which is
/// implemented with <c>AsNoTracking()</c> and a tenant +
/// routing-level scope that the caller cannot widen.
/// </para>
/// <para>
/// <strong>Default state filter (§4.5).</strong> When the caller
/// does not supply a <c>States</c> filter, the handler applies the
/// canonical Approver Review Queue default of
/// <c>SUBMITTED, TRIAGED</c> so an unfiltered <c>GET</c> lands on the
/// "needs triage" subset, not the entire lifecycle history.
/// </para>
/// <para>
/// <strong>Page clamp.</strong> The handler clamps
/// <c>pageSize</c> to the spec ceiling (200) before delegating so a
/// malicious client cannot pull an unbounded page even if the
/// controller binding layer is bypassed.
/// </para>
/// </remarks>
public sealed class GetReviewQueueQueryHandler
    : IRequestHandler<GetReviewQueueQuery, ReviewQueueDto>
{
    private const int MaxPageSize = 200;

    /// <summary>
    /// Canonical default state filter for the Approver Review Queue
    /// (<c>api-contracts-incident.md §4.5</c>). Cases currently in
    /// <c>SUBMITTED</c> or <c>TRIAGED</c> are the natural
    /// "needs-triage" subset. Terminal states (<c>CLOSED</c>,
    /// <c>REJECTED</c>, <c>WITHDRAWN</c>) and post-decision states
    /// (<c>ASSIGNED</c> onward) are excluded by default.
    /// </summary>
    private static readonly IReadOnlyList<CaseState> DefaultQueueStates = new[]
    {
        CaseState.Submitted,
        CaseState.Triaged,
    };

    private readonly ICaseRepository _caseRepository;

    /// <summary>
    /// Creates a new <see cref="GetReviewQueueQueryHandler"/> bound
    /// to the supplied case repository.
    /// </summary>
    public GetReviewQueueQueryHandler(ICaseRepository caseRepository)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
    }

    /// <inheritdoc />
    public async Task<ReviewQueueDto> Handle(
        GetReviewQueueQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Clamp pageSize defensively — even though the controller also
        // clamps, defence in depth at the Application boundary
        // protects against misuse from a future caller.
        var page = Math.Max(1, request.Page);
        var pageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);

        // Apply the §4.5 default state filter when the caller did
        // not pass an explicit list.
        var states = request.States is { Count: > 0 }
            ? request.States
            : DefaultQueueStates;

        var filter = new ReviewQueueFilter
        {
            TenantId = request.TenantId,
            RoutedToLevel = request.RoutedToLevel,
            States = states,
            Severities = request.Severities,
            Sort = request.Sort,
            Page = page,
            PageSize = pageSize,
        };

        var pageResult = await _caseRepository
            .GetReviewQueueAsync(filter, cancellationToken)
            .ConfigureAwait(false);

        // Project the repository rows to the wire-shape DTOs.
        // RMG context is preserved as-is (null when the case has
        // not been triaged with an RMG context yet — universal
        // factory).
        var items = pageResult.Items
            .Where(row => row.RoutedToLevel.HasValue)
            .Select(row => new ReviewQueueItemDto(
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
                RoutedToLevel: row.RoutedToLevel!.Value,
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

        return new ReviewQueueDto(
            Page: pageResult.Page,
            PageSize: pageResult.PageSize,
            TotalCount: pageResult.TotalCount,
            Items: items);
    }
}