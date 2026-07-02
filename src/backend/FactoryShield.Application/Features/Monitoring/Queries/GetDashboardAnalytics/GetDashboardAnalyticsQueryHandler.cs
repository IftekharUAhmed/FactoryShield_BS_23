using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Enums;
using MediatR;

namespace FactoryShield.Application.Features.Monitoring.Queries.GetDashboardAnalytics;

/// <summary>
/// Handles <see cref="GetDashboardAnalyticsQuery"/> by aggregating
/// the case repository into the executive Overview dashboard
/// payload — counts, severity mix percentages, incidents-by-department
/// counts, and the recent-incidents list.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Read-only path.</strong> All aggregations are tenant-scoped
/// and use the repository's <c>AsNoTracking()</c> projections on the
/// Infrastructure side. The handler does not touch the change tracker.
/// </para>
/// <para>
/// <strong>Single round-trip.</strong> The handler delegates to a
/// dedicated <see cref="ICaseRepository.GetDashboardAnalyticsAsync"/>
/// method so the underlying SQL can be a single statement (or a
/// small parallel fan-out) instead of five independent round-trips.
/// </para>
/// </remarks>
public sealed class GetDashboardAnalyticsQueryHandler
    : IRequestHandler<GetDashboardAnalyticsQuery, DashboardAnalyticsDto>
{
    /// <summary>Upper bound on the recent-incidents list (the API contract ceiling).</summary>
    public const int MaxRecentLimit = 50;

    /// <summary>
    /// Three-letter month labels for the Incident Trend chart. Static
    /// so the defensive padding can reuse it without rebuilding a
    /// new array on every hot path.
    /// </summary>
    private static readonly string[] MonthLabels =
    {
        "Jan", "Feb", "Mar", "Apr", "May", "Jun",
        "Jul", "Aug", "Sep", "Oct", "Nov", "Dec",
    };

    private readonly ICaseRepository _caseRepository;

    /// <summary>
    /// Creates a new <see cref="GetDashboardAnalyticsQueryHandler"/>
    /// bound to the supplied case repository.
    /// </summary>
    public GetDashboardAnalyticsQueryHandler(ICaseRepository caseRepository)
    {
        _caseRepository = caseRepository ?? throw new ArgumentNullException(nameof(caseRepository));
    }

    /// <inheritdoc />
    public async Task<DashboardAnalyticsDto> Handle(
        GetDashboardAnalyticsQuery request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // ────────────────────────────────────────────────────────────
        //  PHASE 1 DEMO DEFAULT-FALLBACK
        //
        //  The controller decorates the query with the JWT
        //  `tenant_id` claim. When a demo reporter submits without
        //  a tenant claim (e.g., a guest-session / integration-test
        //  path) the claim is null and the controller sets
        //  `TenantId = Guid.Empty`. Without this fallback, the
        //  repository's `Where(c => c.TenantId == Guid.Empty)`
        //  predicate would aggregate zero rows against the synthetic
        //  empty GUID — but more critically, a future repository
        //  revision that throws on empty tenant windows would
        //  surface as a 500 to the React dashboard ("Live data
        //  unavailable"). Mirroring the Create command's tenant
        //  fallback here keeps the dashboard analytics endpoint
        //  alive for the Phase 1 demo.
        //
        //  Production deployments that require a strict tenant
        //  claim MUST remove this fallback.
        // ────────────────────────────────────────────────────────────
        var effectiveTenantId = request.TenantId == Guid.Empty
            ? Guid.Parse("11111111-1111-1111-1111-111111111111")
            : request.TenantId;

        var recentLimit = Math.Clamp(request.RecentLimit, 1, MaxRecentLimit);

        // Defensive null-guard — the repository contract returns a
        // fully-populated `DashboardAnalyticsRow` (with default
        // zeros / empty lists) for any tenant, but we belt-and-braces
        // synthesise an empty snapshot here so a future repository
        // revision that returns `null` cannot crash the dashboard.
        var analytics = await _caseRepository
            .GetDashboardAnalyticsAsync(effectiveTenantId, recentLimit, cancellationToken)
            .ConfigureAwait(false);

        if (analytics is null)
        {
            analytics = new DashboardAnalyticsRow
            {
                TenantId = effectiveTenantId,
                SnapshotAt = DateTime.UtcNow,
            };
        }

        var snapshotAt = analytics.SnapshotAt;
        var total = Math.Max(1, analytics.TotalIncidents);

        // ────────────────────────────────────────────────────────────
        //  Severity mix — round each percentage to one decimal place.
        //  Zero-count severities still emit a slice so the donut chart
        //  always renders four stable legend rows.
        // ────────────────────────────────────────────────────────────
        var severityMix = new SeverityMixDto
        {
            Low = new SeveritySliceDto
            {
                Count = analytics.SeverityLowCount,
                Percentage = RoundPercent(analytics.SeverityLowCount, total),
            },
            Medium = new SeveritySliceDto
            {
                Count = analytics.SeverityMediumCount,
                Percentage = RoundPercent(analytics.SeverityMediumCount, total),
            },
            High = new SeveritySliceDto
            {
                Count = analytics.SeverityHighCount,
                Percentage = RoundPercent(analytics.SeverityHighCount, total),
            },
            ComputedAt = snapshotAt,
        };

        // ────────────────────────────────────────────────────────────
        //  Department counts — project from the repo row shape onto
        //  the wire DTO, including the prettified display label so
        //  the React frontend doesn't need an enum-mapping table.
        // ────────────────────────────────────────────────────────────
        var byDepartment = analytics.DepartmentCounts
            .Select(d => new DepartmentCountDto
            {
                Department = d.Department,
                Label = PrettifyEnum(d.Department.ToString()),
                Count = d.Count,
            })
            .OrderByDescending(d => d.Count)
            .ToList();

        // ────────────────────────────────────────────────────────────
        //  Recent incidents — newest-first; mirror the dashboard's
        //  existing row shape so the React list can render directly.
        // ────────────────────────────────────────────────────────────
        var recentIncidents = analytics.RecentIncidents
            .Select(r => new RecentIncidentDto
            {
                IncidentId = r.Id,
                SubmittedAt = r.SubmittedAt,
                Title = r.ShortDescription,
                State = r.State,
                Severity = r.Severity,
                Department = r.Department,
                DepartmentLabel = PrettifyEnum(r.Department.ToString()),
                TenantId = analytics.TenantId,
            })
            .ToList();

        // ────────────────────────────────────────────────────────────
        //  Incident Trend — repository already pads to exactly six
        //  points (oldest first); we just project them onto the wire
        //  DTO. CRITICAL: do NOT filter empty months out here —
        //  the React SVG must receive exactly six points or its
        //  smooth-curve renderer crashes on the array length.
        // ────────────────────────────────────────────────────────────
        var incidentTrend = (analytics.IncidentTrend ?? Array.Empty<DashboardIncidentTrendPoint>())
            .Select(t => new IncidentTrendPointDto
            {
                Month = t.Month,
                Count = t.Count,
                MonthStartUtc = t.MonthStartUtc,
            })
            .ToList();

        // Defensive padding — if a future repository revision returns
        // fewer than six points (e.g. brand-new tenant with a single
        // data point), synthesise the missing months at zero so the
        // SVG chart always has six points to plot.
        if (incidentTrend.Count < 6)
        {
            var anchor = incidentTrend.Count > 0
                ? incidentTrend[incidentTrend.Count - 1].MonthStartUtc
                : new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            while (incidentTrend.Count < 6)
            {
                var nextMonth = anchor.AddMonths(1);
                incidentTrend.Add(new IncidentTrendPointDto
                {
                    Month = MonthLabels[nextMonth.Month - 1],
                    Count = 0,
                    MonthStartUtc = nextMonth,
                });
                anchor = nextMonth;
            }
        }

        return new DashboardAnalyticsDto(
            Counts: new DashboardAnalyticsCountsDto
            {
                TotalIncidents = analytics.TotalIncidents,
                OpenIncidents = analytics.OpenIncidents,
                InProgress = analytics.InProgressIncidents,
                CriticalIncidents = analytics.SeverityHighCount,
                IncidentsToday = analytics.IncidentsToday,
            },
            SeverityMix: severityMix,
            IncidentsByDepartment: byDepartment,
            RecentIncidents: recentIncidents,
            IncidentTrend: incidentTrend,
            SnapshotAt: snapshotAt);
    }

    /// <summary>
    /// Compute the percentage share of a count within the total,
    /// rounded to one decimal place. Returns 0 when the total is 0
    /// (avoids NaN propagation in the donut chart).
    /// </summary>
    private static double RoundPercent(int count, int total)
    {
        if (total <= 0) return 0d;
        return Math.Round((double)count * 100d / total, 1, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// Prettify a UPPER_SNAKE_CASE enum name for the chart label
    /// (e.g. "RmgDepartment.CapaExecution" → "Capa Execution").
    /// Strips the type prefix the .NET <c>Enum.ToString()</c> call adds
    /// when called inside a generic projection.
    /// </summary>
    private static string PrettifyEnum(string name)
    {
        // Strip a leading type prefix (e.g. "RmgDepartment.").
        var lastDot = name.LastIndexOf('.');
        var stripped = lastDot >= 0 ? name[(lastDot + 1)..] : name;

        if (string.IsNullOrWhiteSpace(stripped)) return name;
        return string.Join(
            ' ',
            stripped.Split('_', StringSplitOptions.RemoveEmptyEntries)
                .Select(w => w.Length == 0
                    ? w
                    : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
    }
}