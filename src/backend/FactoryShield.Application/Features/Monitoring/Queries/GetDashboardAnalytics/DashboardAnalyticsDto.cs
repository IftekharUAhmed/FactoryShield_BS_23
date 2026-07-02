using FactoryShield.Domain.Enums;

namespace FactoryShield.Application.Features.Monitoring.Queries.GetDashboardAnalytics;

/// <summary>
/// Aggregated dashboard payload for the executive Overview dashboard
/// (<c>GET /v1/monitoring/dashboard-analytics</c>).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Purpose.</strong> A single endpoint that powers the 8 KPI
/// tiles, the Severity Mix donut, the Incidents by Department bar
/// chart, and the Recent Incidents list — the five "live data"
/// sections of the Dashboard that previously fell back to static
/// mock arrays. By aggregating here in one round-trip the UI never
/// fans out into N parallel calls.
/// </para>
/// <para>
/// <strong>Universal-Factory posture.</strong> Field names are
/// generic ("TotalIncidents", "OpenIncidents", …) so any factory
/// tenant can consume the payload without code changes. Department
/// rows use the canonical <see cref="RmgDepartment"/> enum names
/// (UPPER_SNAKE_CASE on the wire).
/// </para>
/// </remarks>
public sealed record DashboardAnalyticsDto(
    DashboardAnalyticsCountsDto Counts,
    SeverityMixDto SeverityMix,
    IReadOnlyList<DepartmentCountDto> IncidentsByDepartment,
    IReadOnlyList<RecentIncidentDto> RecentIncidents,
    IReadOnlyList<IncidentTrendPointDto> IncidentTrend,
    DateTime SnapshotAt);

/// <summary>
/// Top-of-dashboard KPI counts. Mirrors the eight tiles in the UI.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Open vs InProgress.</strong> "Open" aggregates the pre-work
/// lifecycle states (Submitted / Triaged), while "InProgress"
/// captures the active-work states (Assigned / InProgress /
/// PendingEvidence / Investigation / RcaReview / CapaExecution /
/// Verification). The split keeps the executive dashboard readable
/// without burying the open queue under in-flight counts.
/// </para>
/// <para>
/// <strong>Critical.</strong> <see cref="Severity.High"/> is treated
/// as the wire "critical" tier per the API contract — the wire
/// severity enum is <c>LOW/MEDIUM/HIGH</c>; the dashboard's "Critical"
/// tile collapses <c>HIGH</c> into the critical band so the tile
/// maps 1:1 to operational urgency.
/// </para>
/// </remarks>
public sealed record DashboardAnalyticsCountsDto
{
    /// <summary>All cases in the tenant (any lifecycle state).</summary>
    public int TotalIncidents { get; init; }

    /// <summary>Cases in the pre-work queue (Submitted + Triaged).</summary>
    public int OpenIncidents { get; init; }

    /// <summary>Cases currently being worked (Assigned through Verification).</summary>
    public int InProgress { get; init; }

    /// <summary>Cases at severity HIGH — the wire "critical" band.</summary>
    public int CriticalIncidents { get; init; }

    /// <summary>Cases submitted today (UTC calendar day).</summary>
    public int IncidentsToday { get; init; }
}

/// <summary>
/// Severity mix breakdown as percentages — drives the Severity Mix
/// donut chart on the dashboard. Percentages are rounded to one
/// decimal place and sum to 100 within the handler; zero-count
/// severities are still emitted with a 0 percentage so the donut
/// always renders four stable slices (consistent with the UI's
/// legend expectations).
/// </summary>
public sealed record SeverityMixDto
{
    /// <summary>Severity slice for LOW cases.</summary>
    public SeveritySliceDto Low { get; init; } = new();

    /// <summary>Severity slice for MEDIUM cases.</summary>
    public SeveritySliceDto Medium { get; init; } = new();

    /// <summary>Severity slice for HIGH cases (UI "critical").</summary>
    public SeveritySliceDto High { get; init; } = new();

    /// <summary>Server-side timestamp the percentages were computed (UTC).</summary>
    public DateTime ComputedAt { get; init; }
}

/// <summary>
/// Single slice in the severity mix donut. <see cref="Count"/> is
/// the raw row count and <see cref="Percentage"/> is the rounded
/// percentage of the total (0–100).
/// </summary>
public sealed record SeveritySliceDto
{
    /// <summary>Number of cases at this severity.</summary>
    public int Count { get; init; }

    /// <summary>Percentage of total cases at this severity (0–100).</summary>
    public double Percentage { get; init; }
}

/// <summary>
/// One row in the Incidents by Department chart. Each
/// <see cref="Department"/> carries the canonical wire enum name
/// (UPPER_SNAKE_CASE) and the total case count.
/// </summary>
public sealed record DepartmentCountDto
{
    /// <summary>Department enum value (UPPER_SNAKE_CASE on the wire).</summary>
    public RmgDepartment Department { get; init; }

    /// <summary>Display label for the chart bar (prettified enum).</summary>
    public string Label { get; init; } = string.Empty;

    /// <summary>Number of cases opened in this department.</summary>
    public int Count { get; init; }
}

/// <summary>
/// One bucket on the Incident Trend SVG line chart. Each call to
/// <c>GET /v1/monitoring/dashboard-analytics</c> returns exactly six
/// of these — the current calendar month plus the prior five —
/// oldest first. Months with no submissions come back as
/// <c>Count = 0</c> so the React chart always renders six points
/// (a flat line at zero on a brand-new tenant, the smooth curve
/// once incidents land).
/// </summary>
public sealed record IncidentTrendPointDto
{
    /// <summary>
    /// Three-letter month label rendered on the X axis
    /// (e.g. "Jan", "Feb" …). Computed server-side from the bucket's
    /// UTC <see cref="MonthStartUtc"/>.
    /// </summary>
    public string Month { get; init; } = string.Empty;

    /// <summary>
    /// Case count submitted in this calendar month, scoped to the
    /// calling tenant.
    /// </summary>
    public int Count { get; init; }

    /// <summary>
    /// First instant of the bucket (UTC, midnight). The frontend
    /// uses this for tooltip / precise formatting, not for the
    /// X-axis label.
    /// </summary>
    public DateTime MonthStartUtc { get; init; }
}

/// <summary>
/// One row in the Recent Incidents list — the most recent N cases
/// across all departments. Captures the headline context the
/// dashboard renders without a follow-up detail fetch.
/// </summary>
public sealed record RecentIncidentDto
{
    /// <summary>Surrogate primary key of the case.</summary>
    public Guid IncidentId { get; init; }

    /// <summary>Server-side submit timestamp (UTC).</summary>
    public DateTime SubmittedAt { get; init; }

    /// <summary>Worker-facing headline.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Current lifecycle state.</summary>
    public CaseState State { get; init; }

    /// <summary>Authoritative severity (post-triage).</summary>
    public Severity Severity { get; init; }

    /// <summary>Production department (UPPER_SNAKE_CASE on the wire).</summary>
    public RmgDepartment Department { get; init; }

    /// <summary>Department display label (prettified enum).</summary>
    public string DepartmentLabel { get; init; } = string.Empty;

    /// <summary>Tenant (facility) partitioning key.</summary>
    public Guid TenantId { get; init; }
}