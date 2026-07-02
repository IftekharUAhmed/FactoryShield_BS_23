import { useCallback, useEffect, useMemo, useState } from 'react';
import { useLocation } from 'react-router-dom';
import {
  ArrowRight,
  ChevronRight,
  ClipboardList,
  Plus,
  RefreshCw,
  Sparkles,
} from 'lucide-react';
import { cx } from '../../lib/utils';
import { KpiCard } from './KpiCard';
import { LiveBadge } from './Badges';
import {
  PendingApprovalItem,
  RecentIncidentItem,
  type PendingApprovalItemData,
  type RecentIncidentItemData,
} from './ListItems';
import {
  fetchApproverQueue,
  fetchComplianceDashboard,
  fetchDashboardAnalytics,
  severityFromWire,
  statusFromWire,
  type ComplianceDashboard,
  type DashboardAnalytics,
  type DashboardDepartmentCount,
  type DashboardIncidentTrendPoint,
  type DashboardRecentIncident,
  type SeveritySlice,
} from '../../lib/dashboardService';
import { getAuthToken } from '../../lib/api';

/**
 * DashboardWidgets — main content area for the /dashboard route.
 *
 * Four sections, matching the design blueprint for the Executive /
 * Supervisor landing surface:
 *
 *   §1  Top KPI Grid         (4 cols × 2 rows = 8 tiles)
 *   §2  Trend Charts         (Severity Mix donut + AI Insight)
 *   §3  Middle Analytics     (Incidents by Department chart +
 *                             AI Insight + Quick Actions)
 *   §4  Bottom Lists         (Recent Incidents + Pending Approvals)
 *
 * Universal Factory standard is preserved — every string and copy point
 * in this file is intentionally generic ("Sewing", "Finishing", etc.)
 * so any factory tenant can override without re-skinning. KPI titles
 * and chart labels are domain-neutral so a non-RMG factory can consume
 * the same payload verbatim.
 *
 * All numeric data is fetched from the backend
 * (`GET /v1/monitoring/dashboard-analytics` +
 * `GET /v1/monitoring/compliance-dashboard` +
 * `GET /v1/approvers/me/queue`). When the database is empty (0
 * incidents), the cards show "0" and the charts render empty-state
 * rows. There are NO hardcoded placeholders backing the live tiles.
 */

// ---------------------------------------------------------------------------
// Live-data hook — fetches analytics + compliance + approver queue
// from the API in parallel.
// ---------------------------------------------------------------------------

interface DashboardLiveData {
  /** Aggregated KPI counts + severity mix + department + recent. */
  analytics: DashboardAnalytics | null;
  /** Compliance KPIs from /v1/monitoring/compliance-dashboard. */
  compliance: ComplianceDashboard | null;
  /** Pending approvals list from /v1/approvers/me/queue. */
  pendingApprovals: PendingApprovalItemData[];
  /** True only while the initial fetch is in flight. */
  loading: boolean;
  /** True if the latest fetch failed (separate from "no token"). */
  error: boolean;
  /** Human-readable reason — surfaced as a small badge in the UI. */
  errorMessage: string | null;
  /** True if there is no auth token, so the UI is in static-fallback mode. */
  unauthenticated: boolean;
  /** Bump to force an immediate refetch (e.g., from a manual Refresh button). */
  refresh: () => void;
}

/**
 * Fetch and hold the dashboard's live data. The hook owns its own
 * AbortController so a fast-unmounting component never calls
 * setState after teardown.
 *
 * Cache-busting contract: the effect depends on BOTH the current
 * `pathname` AND a `reloadKey` so the dashboard aggressively
 * re-fetches when the user navigates to `/dashboard` from another
 * route (e.g. after submitting a new incident from /incidents/new
 * → /incidents → /dashboard). Without the pathname dependency, a
 * React-Router-driven re-entry into the dashboard would render
 * stale KPI tiles because the component instance would NOT be
 * remounted — React Router's keep-alive pattern would happily
 * serve the cached state.
 *
 * The `refresh` callback exposed on the hook state lets the parent
 * render a manual "Refresh" affordance that increments the
 * `reloadKey` and forces a refetch even when the user is sitting
 * on the dashboard page.
 */
function useDashboardData(): DashboardLiveData {
  const location = useLocation();
  const [reloadKey, setReloadKey] = useState(0);

  const [state, setState] = useState<DashboardLiveData>(() => ({
    analytics: null,
    compliance: null,
    pendingApprovals: [],
    loading: false,
    error: false,
    errorMessage: null,
    unauthenticated: !getAuthToken(),
    refresh: () => setReloadKey((k) => k + 1),
  }));

  // Keep `refresh` stable across renders — exposing a fresh closure
  // each render would invalidate any `useEffect(..., [refresh])`
  // dep array downstream, and would also leak the latest reloadKey
  // value into the effect's closure.
  const refresh = useCallback(() => setReloadKey((k) => k + 1), []);

  useEffect(() => {
    const token = getAuthToken();
    if (!token) {
      // No token → stay on fallback data, no fetch attempted.
      setState((prev) => ({
        ...prev,
        loading: false,
        error: false,
        errorMessage: null,
        unauthenticated: true,
      }));
      return;
    }

    const controller = new AbortController();

    setState((prev) => ({
      ...prev,
      loading: true,
      error: false,
      errorMessage: null,
      unauthenticated: false,
    }));

    (async () => {
      const [analyticsResult, complianceResult, queueResult] = await Promise.allSettled([
        fetchDashboardAnalytics(controller.signal),
        fetchComplianceDashboard(controller.signal),
        fetchApproverQueue(controller.signal),
      ]);

      if (controller.signal.aborted) return;

      const analytics =
        analyticsResult.status === 'fulfilled' ? analyticsResult.value : null;

      const compliance =
        complianceResult.status === 'fulfilled'
          ? complianceResult.value
          : null;

      const pendingApprovals =
        queueResult.status === 'fulfilled' ? queueResult.value : [];

      const analyticsError =
        analyticsResult.status === 'rejected'
          ? analyticsResult.reason
          : null;
      const complianceError =
        complianceResult.status === 'rejected'
          ? complianceResult.reason
          : null;
      const queueError =
        queueResult.status === 'rejected' ? queueResult.reason : null;

      const failed =
        analyticsResult.status === 'rejected' ||
        complianceResult.status === 'rejected' ||
        queueResult.status === 'rejected';

      const errorMessage =
        analyticsError?.message ??
        complianceError?.message ??
        queueError?.message ??
        (failed ? 'Live data unavailable' : null);

      setState({
        analytics,
        compliance,
        pendingApprovals,
        loading: false,
        error: failed,
        errorMessage,
        unauthenticated: false,
        refresh,
      });
    })();

    return () => controller.abort();
  }, [location.pathname, reloadKey, refresh]);

  // Ensure `refresh` is always present on the returned state so the
  // initial render (before the effect runs) can hand the consumer a
  // callable no-op instead of `undefined`.
  return { ...state, refresh };
}

// ---------------------------------------------------------------------------
// Section 1 — Top KPI Grid
// ---------------------------------------------------------------------------

interface KpiTile {
  title: string;
  value: string;
  delta?: string | null;
  tone: 'positive' | 'negative' | 'neutral';
}

/**
 * Build the eight KPI tiles from the live analytics payload. Each
 * tile pulls its value from the corresponding field on
 * <see cref="DashboardAnalytics.counts"/>. When the database has 0
 * incidents every tile shows "0" — no hardcoded placeholders.
 *
 * The `Overdue CAPA` tile is sourced from the compliance-dashboard
 * endpoint because that count is owned by a separate repository
 * aggregation (CAPA SLA breaches); the analytics endpoint focuses on
 * incident-level metrics.
 */
function buildKpiTiles(
  analytics: DashboardAnalytics | null,
  compliance: ComplianceDashboard | null,
): KpiTile[] {
  const counts = analytics?.counts;

  // Fallback values — used only when analytics hasn't loaded yet.
  const total = counts?.totalIncidents ?? 0;
  const open = counts?.openIncidents ?? 0;
  const inProgress = counts?.inProgress ?? 0;
  const critical = counts?.criticalIncidents ?? 0;
  const incidentsToday = counts?.incidentsToday ?? 0;
  const overdueCapa = compliance?.overdueCapaCount ?? 0;

  return [
    {
      title: 'Total Incidents',
      value: String(total),
      delta: null,
      tone: 'neutral',
    },
    {
      title: 'Open Incidents',
      value: String(open),
      delta: null,
      tone: open > 0 ? 'negative' : 'positive',
    },
    {
      title: 'In Progress',
      value: String(inProgress),
      delta: null,
      tone: 'neutral',
    },
    {
      title: 'Critical',
      value: String(critical),
      delta: null,
      tone: critical > 0 ? 'negative' : 'positive',
    },
    {
      title: 'Overdue CAPA',
      value: String(overdueCapa),
      delta: null,
      tone: overdueCapa > 0 ? 'negative' : 'positive',
    },
    {
      title: 'Avg Resolution',
      // Phase 1 does not compute a true average-resolution-hours
      // metric; surface the API value when available, else "—".
      value: compliance?.averageResolutionHours != null
        ? `${compliance.averageResolutionHours.toFixed(1)}h`
        : '—',
      delta: null,
      tone: 'neutral',
    },
    {
      title: 'Closure Rate',
      value: compliance?.closureRatePercent != null
        ? `${compliance.closureRatePercent.toFixed(1)}%`
        : '—',
      delta: null,
      tone: 'neutral',
    },
    {
      title: 'Incidents Today',
      value: String(incidentsToday),
      delta: null,
      tone: 'neutral',
    },
  ];
}

function TopKpiGrid({
  analytics,
  compliance,
  loading,
  error,
}: {
  analytics: DashboardAnalytics | null;
  compliance: ComplianceDashboard | null;
  loading: boolean;
  error: boolean;
}) {
  const tiles = useMemo(
    () => buildKpiTiles(analytics, compliance),
    [analytics, compliance],
  );

  return (
    <section
      aria-label="Key performance indicators"
      className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4"
    >
      {tiles.map((tile) => (
        <KpiCard
          key={tile.title}
          title={tile.title}
          value={tile.value}
          delta={tile.delta}
          tone={tile.tone}
        />
      ))}
      {/* Subtle status row so reviewers can tell the data is live. */}
      <div className="col-span-full -mt-2 flex items-center justify-end gap-2 text-[11px] text-slate-400">
        {loading ? (
          <span>Loading dashboard analytics…</span>
        ) : error ? (
          <span className="text-amber-600">Live data unavailable — please retry</span>
        ) : analytics ? (
          <span>Live data synced</span>
        ) : null}
      </div>
    </section>
  );
}

// ---------------------------------------------------------------------------
// Section 2 — Charts (Severity Mix donut + Trend placeholder)
// ---------------------------------------------------------------------------

/**
 * Severity slice rendered by the donut chart. Colors are aligned
 * with the brand palette: emerald (low) → amber (medium) →
 * orange-red (high/critical).
 */
interface SeveritySliceView {
  severity: 'low' | 'medium' | 'high';
  label: string;
  percentage: number;
  count: number;
  color: string;
}

const SEVERITY_COLORS: Record<SeveritySliceView['severity'], string> = {
  low: '#10b981',
  medium: '#f59e0b',
  high: '#dc2626',
};

const SEVERITY_LABELS: Record<SeveritySliceView['severity'], string> = {
  low: 'Low',
  medium: 'Medium',
  high: 'Critical',
};

function buildSeveritySlices(
  mix: { low: SeveritySlice; medium: SeveritySlice; high: SeveritySlice } | null,
): SeveritySliceView[] {
  const low = mix?.low ?? { count: 0, percentage: 0 };
  const medium = mix?.medium ?? { count: 0, percentage: 0 };
  const high = mix?.high ?? { count: 0, percentage: 0 };

  return [
    {
      severity: 'low',
      label: SEVERITY_LABELS.low,
      percentage: low.percentage,
      count: low.count,
      color: SEVERITY_COLORS.low,
    },
    {
      severity: 'medium',
      label: SEVERITY_LABELS.medium,
      percentage: medium.percentage,
      count: medium.count,
      color: SEVERITY_COLORS.medium,
    },
    {
      severity: 'high',
      label: SEVERITY_LABELS.high,
      percentage: high.percentage,
      count: high.count,
      color: SEVERITY_COLORS.high,
    },
  ];
}

/**
 * SeverityMixDonut — SVG donut chart for the "Severity Mix" tile.
 * Renders a stacked ring with a center total. When the dataset is
 * empty (all zero) it renders an empty ring + "No data" label so
 * the chart is always present on the page.
 */
function SeverityMixDonut({ slices }: { slices: SeveritySliceView[] }) {
  const total = slices.reduce((acc, d) => acc + d.count, 0);
  const size = 140;
  const stroke = 22;
  const radius = (size - stroke) / 2;
  const cx = size / 2;
  const cy = size / 2;
  const circumference = 2 * Math.PI * radius;

  type SeveritySegment = SeveritySliceView & {
    dashArray: string;
    dashOffset: number;
  };

  // Build dash segments. Each segment is one of the three rings.
  // Use reduce so the running offset never mutates a binding.
  const segments: SeveritySegment[] =
    total === 0
      ? []
      : slices.reduce<SeveritySegment[]>((acc, d) => {
          const length = (d.percentage / 100) * circumference;
          const runningOffset = acc.reduce(
            (sum, prev) => sum + (parseFloat(prev.dashArray) || 0),
            0,
          );
          acc.push({
            ...d,
            dashArray: `${length} ${circumference - length}`,
            dashOffset: -runningOffset,
          });
          return acc;
        }, []);

  return (
    <div className="flex items-center gap-5">
      <div className="relative h-32 w-32">
        <svg
          viewBox={`0 0 ${size} ${size}`}
          className="h-32 w-32 -rotate-90"
          role="img"
          aria-label="Incident severity mix"
        >
          {/* Background ring */}
          <circle
            cx={cx}
            cy={cy}
            r={radius}
            fill="none"
            stroke="#f1f5f9"
            strokeWidth={stroke}
          />
          {segments.map((seg) => (
            <circle
              key={seg.severity}
              cx={cx}
              cy={cy}
              r={radius}
              fill="none"
              stroke={seg.color}
              strokeWidth={stroke}
              strokeDasharray={seg.dashArray}
              strokeDashoffset={seg.dashOffset}
            />
          ))}
        </svg>
        <div className="pointer-events-none absolute inset-0 flex flex-col items-center justify-center">
          <span className="text-2xl font-semibold tracking-tight text-slate-900">
            {total}
          </span>
          <span className="text-[10px] font-medium uppercase tracking-wide text-slate-400">
            Total
          </span>
        </div>
      </div>
      <ul className="flex-1 space-y-1.5">
        {slices.map((seg) => (
          <li
            key={seg.severity}
            className="flex items-center justify-between text-xs"
          >
            <span className="flex items-center gap-2">
              <span
                className="inline-block h-2.5 w-2.5 rounded-sm"
                style={{ backgroundColor: seg.color }}
                aria-hidden="true"
              />
              <span className="font-medium text-slate-700">{seg.label}</span>
            </span>
            <span className="font-semibold text-slate-900">
              {seg.percentage.toFixed(1)}%
              <span className="ml-1 text-[11px] font-normal text-slate-400">
                ({seg.count})
              </span>
            </span>
          </li>
        ))}
        {total === 0 && (
          <li className="text-xs italic text-slate-400">No incidents recorded yet</li>
        )}
      </ul>
    </div>
  );
}

/**
 * ChartsRow — two side-by-side tiles. The Severity Mix donut is
 * driven by the live analytics payload. The companion tile hosts
 * the AI Insight so the row stays balanced.
 */
function ChartsRow({
  slices,
  trend,
}: {
  slices: SeveritySliceView[];
  trend: DashboardIncidentTrendPoint[];
}) {
  return (
    <section className="mt-6 grid grid-cols-1 gap-4 lg:grid-cols-2">
      <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <div className="mb-3 flex items-center justify-between">
          <div>
            <h2 className="text-sm font-semibold text-slate-900">
              Severity Mix
            </h2>
            <p className="mt-0.5 text-[12px] text-slate-500">
              Distribution by severity bucket
            </p>
          </div>
          <span className="text-[11px] font-medium text-slate-400">
            Live data
          </span>
        </div>
        <SeverityMixDonut slices={slices} />
      </div>

      <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
        <div className="mb-3 flex items-center justify-between">
          <div>
            <h2 className="text-sm font-semibold text-slate-900">
              Incident Trend
            </h2>
            <p className="mt-0.5 text-[12px] text-slate-500">
              Submissions over the last 6 months
            </p>
          </div>
          <span className="text-[11px] font-medium text-slate-400">
            Live data
          </span>
        </div>
        <IncidentTrendChart points={trend} />
      </div>
    </section>
  );
}

// ---------------------------------------------------------------------------
// Section 2b — Incident Trend SVG line chart
// ---------------------------------------------------------------------------

/**
 * Render the 6-month submission trend as an SVG line chart with a
 * smooth (cardinal-spline-ish) curve and a filled gradient area
 * under the curve.
 *
 * The chart ALWAYS renders, even when every datapoint is 0 — the
 * SVG path collapses to a flat line at the baseline so the row
 * stays visually consistent across brand-new tenants (the bug we
 * hit during the demo: the chart vanished because the endpoint
 * returned an empty array, leaving the React component to render
 * <svg/> with no children).
 */
function IncidentTrendChart({
  points,
}: {
  points: DashboardIncidentTrendPoint[];
}) {
  // Belt-and-braces: if the array is missing or shorter than 6, pad
  // it with zero-count buckets so the path builder always sees 6.
  const safePoints = useMemo(() => {
    if (points.length >= 6) return points;
    const padded: DashboardIncidentTrendPoint[] = [];
    for (let i = 0; i < 6; i++) {
      padded.push(points[i] ?? { month: '—', count: 0, monthStartUtc: '' });
    }
    return padded;
  }, [points]);

  const size = 160;
  const padX = 16;
  const padY = 16;
  const innerW = size - padX * 2;
  const innerH = size - padY * 2;

  const maxCount = Math.max(1, ...safePoints.map((p) => p.count));
  const total = safePoints.reduce((acc, p) => acc + p.count, 0);
  const allZero = total === 0;

  // X coordinate for each datapoint — evenly spaced across the
  // chart width. Y is inverted so the higher count sits higher.
  const coords = safePoints.map((p, i) => {
    const x = padX + (innerW * i) / Math.max(1, safePoints.length - 1);
    const y = padY + innerH - (p.count / maxCount) * innerH;
    return { x, y, point: p };
  });

  // Smooth curve — use a cubic Bezier through each pair with
  // control points pulled horizontally by 1/3 of the gap. Falls back
  // to a perfectly horizontal line when every count is zero.
  const pathD = useMemo(() => {
    if (coords.length === 0) return '';
    if (allZero) {
      // Flat baseline — single straight segment so the chart is
      // never empty / invisible.
      const y = padY + innerH;
      return `M ${coords[0].x} ${y} L ${coords[coords.length - 1].x} ${y}`;
    }
    let d = `M ${coords[0].x} ${coords[0].y}`;
    for (let i = 0; i < coords.length - 1; i++) {
      const a = coords[i];
      const b = coords[i + 1];
      const dx = (b.x - a.x) / 3;
      d += ` C ${a.x + dx} ${a.y}, ${b.x - dx} ${b.y}, ${b.x} ${b.y}`;
    }
    return d;
  }, [coords, allZero]);

  // Filled area — close the path down to the baseline so the area
  // chart is well-defined.
  const areaD = useMemo(() => {
    if (coords.length === 0) return '';
    const baseY = padY + innerH;
    return `${pathD} L ${coords[coords.length - 1].x} ${baseY} L ${coords[0].x} ${baseY} Z`;
    // padY + innerH are module-level constants; only `pathD` /
    // `coords` matter as memo deps.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [pathD, coords]);

  return (
    <div>
      <svg
        viewBox={`0 0 ${size} ${size}`}
        className="h-40 w-full"
        role="img"
        aria-label="Incident trend over the last 6 months"
      >
        <defs>
          <linearGradient id="incidentTrendFill" x1="0" y1="0" x2="0" y2="1">
            <stop offset="0%" stopColor="#dc2626" stopOpacity="0.25" />
            <stop offset="100%" stopColor="#dc2626" stopOpacity="0" />
          </linearGradient>
        </defs>

        {/* Baseline grid — three reference lines. */}
        <line
          x1={padX}
          y1={padY + innerH}
          x2={padX + innerW}
          y2={padY + innerH}
          stroke="#e2e8f0"
          strokeWidth={1}
        />
        <line
          x1={padX}
          y1={padY + innerH / 2}
          x2={padX + innerW}
          y2={padY + innerH / 2}
          stroke="#f1f5f9"
          strokeWidth={1}
          strokeDasharray="2 3"
        />
        <line
          x1={padX}
          y1={padY}
          x2={padX + innerW}
          y2={padY}
          stroke="#f1f5f9"
          strokeWidth={1}
          strokeDasharray="2 3"
        />

        {/* Filled area under the curve. */}
        {!allZero && (
          <path
            d={areaD}
            fill="url(#incidentTrendFill)"
            stroke="none"
          />
        )}

        {/* Smooth curve itself. */}
        <path
          d={pathD}
          fill="none"
          stroke={allZero ? '#cbd5e1' : '#dc2626'}
          strokeWidth={2}
          strokeLinecap="round"
          strokeLinejoin="round"
        />

        {/* Per-month dots + count labels. */}
        {coords.map((c) => (
          <g key={c.point.monthStartUtc || c.point.month}>
            <circle
              cx={c.x}
              cy={c.y}
              r={3}
              fill={allZero ? '#cbd5e1' : '#dc2626'}
              stroke="#fff"
              strokeWidth={1.5}
            />
          </g>
        ))}

        {/* X-axis month labels. */}
        {coords.map((c) => (
          <text
            key={`label-${c.point.month}`}
            x={c.x}
            y={size - 2}
            textAnchor="middle"
            fontSize="9"
            fill="#94a3b8"
          >
            {c.point.month}
          </text>
        ))}
      </svg>

      <div className="mt-1 flex items-center justify-between text-[11px] text-slate-500">
        <span>
          {total} submission{total === 1 ? '' : 's'} · 6 months
        </span>
        {allZero && (
          <span className="italic text-slate-400">
            No incidents recorded yet
          </span>
        )}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Section 3 — Middle Analytics (Incidents by Department chart +
// AI Insight + Quick Actions)
// ---------------------------------------------------------------------------

function DepartmentBarChart({
  rows,
}: {
  rows: DashboardDepartmentCount[];
}) {
  const max = Math.max(1, ...rows.map((r) => r.count));

  if (rows.length === 0) {
    return (
      <div className="flex flex-col items-center justify-center rounded-lg border border-dashed border-slate-200 py-10 text-center">
        <p className="text-sm font-medium text-slate-900">
          No incidents recorded yet
        </p>
        <p className="mt-1 text-[12px] text-slate-500">
          Once reports are submitted, the per-department breakdown will appear here.
        </p>
      </div>
    );
  }

  return (
    <div className="space-y-4">
      {rows.map((row) => {
        const pct = Math.min(100, Math.round((row.count / max) * 100));
        return (
          <div key={row.department}>
            <div className="mb-1.5 flex items-center justify-between text-xs">
              <span className="font-medium text-slate-700">{row.label}</span>
              <span className="font-semibold text-slate-900">{row.count}</span>
            </div>
            <div className="h-2.5 w-full overflow-hidden rounded-full bg-slate-100">
              <div
                className="h-full rounded-full bg-brand-red transition-all"
                style={{ width: `${pct}%` }}
                role="progressbar"
                aria-valuenow={pct}
                aria-valuemin={0}
                aria-valuemax={100}
                aria-label={`${row.label} incidents`}
              />
            </div>
          </div>
        );
      })}
    </div>
  );
}

/**
 * AI Insight tile — picks the highest-volume department from the
 * live analytics payload and surfaces it as the operational focus.
 * When the dataset is empty it falls back to a neutral "All clear"
 * message so the tile never renders fabricated numbers.
 */
function AiSafetyInsight({ slices }: { slices: SeveritySliceView[] }) {
  const highCount = slices.find((s) => s.severity === 'high')?.count ?? 0;
  const criticalShare =
    slices.find((s) => s.severity === 'high')?.percentage ?? 0;

  let body: React.ReactNode;
  if (highCount === 0) {
    body = (
      <p className="text-[13px] leading-relaxed text-violet-900/90">
        <span className="font-semibold">All clear.</span> No critical
        incidents in the current snapshot. Continue routine safety
        briefings.
      </p>
    );
  } else {
    body = (
      <p className="text-[13px] leading-relaxed text-violet-900/90">
        <span className="font-semibold">
          {criticalShare.toFixed(0)}%
        </span>{' '}
        of incidents are at the <span className="font-semibold">Critical</span>{' '}
        tier. Recommend immediate safety briefing.
      </p>
    );
  }

  return (
    <div className="relative overflow-hidden rounded-xl bg-violet-50 p-5 ring-1 ring-violet-100">
      <div className="mb-3 flex items-center justify-between">
        <div className="flex items-center gap-2">
          <span className="inline-flex h-7 w-7 items-center justify-center rounded-lg bg-violet-100 text-violet-700">
            <Sparkles className="h-4 w-4" />
          </span>
          <h3 className="text-sm font-semibold text-violet-900">
            AI Safety Insight
          </h3>
        </div>
        <LiveBadge />
      </div>
      {body}
      <button
        type="button"
        className="mt-4 inline-flex items-center gap-1 text-xs font-semibold text-violet-700 transition-colors hover:text-violet-900 focus:outline-none focus:ring-2 focus:ring-violet-300/60 rounded"
      >
        View Full Analysis
        <ArrowRight className="h-3.5 w-3.5" />
      </button>
    </div>
  );
}

function QuickActions() {
  return (
    <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
      <h3 className="mb-4 text-sm font-semibold text-slate-900">
        Quick Actions
      </h3>
      <div className="grid grid-cols-2 gap-3">
        <button
          type="button"
          className={cx(
            'col-span-2 inline-flex items-center justify-center gap-2 rounded-md',
            'bg-brand-red px-4 py-2.5 text-sm font-semibold text-white shadow-sm',
            'transition-colors hover:bg-brand-red-hover focus:outline-none focus:ring-2 focus:ring-brand-red/40'
          )}
        >
          <Plus className="h-4 w-4" />
          Report Incident
        </button>
        <button
          type="button"
          className={cx(
            'col-span-2 inline-flex items-center justify-center gap-2 rounded-md',
            'bg-brand-dark px-4 py-2.5 text-sm font-semibold text-white shadow-sm',
            'transition-colors hover:bg-brand-dark-soft focus:outline-none focus:ring-2 focus:ring-brand-dark/40'
          )}
        >
          <ClipboardList className="h-4 w-4" />
          View Open
        </button>
        <button
          type="button"
          className={cx(
            'inline-flex items-center justify-center gap-2 rounded-md',
            'border border-slate-300 bg-white px-3 py-2 text-xs font-semibold text-slate-700',
            'transition-colors hover:bg-slate-50 focus:outline-none focus:ring-2 focus:ring-slate-300/60'
          )}
        >
          Assign Investigation
        </button>
        <button
          type="button"
          className={cx(
            'inline-flex items-center justify-center gap-2 rounded-md',
            'border border-slate-300 bg-white px-3 py-2 text-xs font-semibold text-slate-700',
            'transition-colors hover:bg-slate-50 focus:outline-none focus:ring-2 focus:ring-slate-300/60'
          )}
        >
          Pending Approvals
        </button>
      </div>
    </div>
  );
}

function MiddleAnalytics({
  departmentRows,
  slices,
}: {
  departmentRows: DashboardDepartmentCount[];
  slices: SeveritySliceView[];
}) {
  return (
    <section className="mt-6 grid grid-cols-1 gap-4 lg:grid-cols-3">
      {/* Left — Incidents by Department (col-span-2) */}
      <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm lg:col-span-2">
        <div className="mb-5 flex items-center justify-between">
          <div>
            <h2 className="text-sm font-semibold text-slate-900">
              Incidents by Department
            </h2>
            <p className="mt-0.5 text-[12px] text-slate-500">
              All-time · live aggregation
            </p>
          </div>
          <button
            type="button"
            className="inline-flex items-center gap-1 text-xs font-semibold text-brand-red transition-colors hover:text-brand-red-hover focus:outline-none"
          >
            View report
            <ChevronRight className="h-3.5 w-3.5" />
          </button>
        </div>
        <DepartmentBarChart rows={departmentRows} />
      </div>

      {/* Right column — AI Insight + Quick Actions stacked */}
      <div className="flex flex-col gap-4">
        <AiSafetyInsight slices={slices} />
        <QuickActions />
      </div>
    </section>
  );
}

// ---------------------------------------------------------------------------
// Section 4 — Bottom Lists (Recent & Approvals)
// ---------------------------------------------------------------------------

/**
 * Convert a dashboard-analytics recent incident row into the shape
 * the existing <see cref="RecentIncidentItem"/> component consumes.
 * Centralised here so the list always renders the same canonical
 * row format regardless of where the data was sourced.
 */
function recentToListItem(raw: DashboardRecentIncident): RecentIncidentItemData {
  const submittedAt = raw.submittedAt;
  let dateLabel = '—';
  if (submittedAt) {
    const d = new Date(submittedAt);
    if (!Number.isNaN(d.getTime())) {
      const today = new Date();
      const isToday = d.toDateString() === today.toDateString();
      if (isToday) {
        const hh = String(d.getHours()).padStart(2, '0');
        const mm = String(d.getMinutes()).padStart(2, '0');
        dateLabel = `Today, ${hh}:${mm}`;
      } else {
        const dayDiff = Math.floor(
          (today.getTime() - d.getTime()) / (1000 * 60 * 60 * 24),
        );
        if (dayDiff < 2) dateLabel = 'Yesterday';
        else if (dayDiff < 7) dateLabel = `${dayDiff} days ago`;
        else dateLabel = d.toLocaleDateString();
      }
    }
  }

  // Display id — the wire payload carries a GUID; surface a short
  // 8-character prefix so the row is visually scannable without
  // exposing the full UUID.
  const idShort = (raw.incidentId || '').slice(0, 8).toUpperCase();

  return {
    id: idShort ? `INC-${idShort}` : 'INC-—',
    severity: severityFromWire(raw.severity),
    title: raw.title,
    department: raw.departmentLabel || raw.department,
    date: dateLabel,
    // The dashboard-analytics payload does not yet carry the reporter
    // name (Phase 1 limitation); render a neutral label so the row
    // is never blank.
    reporter: 'Reporter',
    status: statusFromWire(raw.state),
  };
}

function RecentIncidentsCard({
  items,
  loading,
}: {
  items: DashboardRecentIncident[];
  loading: boolean;
}) {
  return (
    <div className="rounded-xl border border-slate-200 bg-white shadow-sm lg:col-span-2">
      <div className="flex items-center justify-between border-b border-slate-100 px-5 py-4">
        <div>
          <h2 className="text-sm font-semibold text-slate-900">
            Recent Incidents
          </h2>
          <p className="mt-0.5 text-[12px] text-slate-500">
            Latest reported across all departments
          </p>
        </div>
        <button
          type="button"
          className="inline-flex items-center gap-1 text-xs font-semibold text-brand-red transition-colors hover:text-brand-red-hover focus:outline-none"
        >
          View all
          <ChevronRight className="h-3.5 w-3.5" />
        </button>
      </div>

      {loading ? (
        <div className="px-5 py-8 text-center text-sm text-slate-400">
          Loading recent incidents…
        </div>
      ) : items.length === 0 ? (
        <div className="flex flex-col items-center justify-center px-5 py-10 text-center">
          <div className="mb-2 inline-flex h-10 w-10 items-center justify-center rounded-full bg-emerald-50 text-emerald-600">
            <Sparkles className="h-5 w-5" />
          </div>
          <p className="text-sm font-medium text-slate-900">
            No incidents reported yet
          </p>
          <p className="mt-1 text-[12px] text-slate-500">
            Once reporters submit cases, the latest five will appear here.
          </p>
        </div>
      ) : (
        <ul>
          {items.map((raw) => (
            <RecentIncidentItem key={raw.incidentId} item={recentToListItem(raw)} />
          ))}
        </ul>
      )}
    </div>
  );
}

function PendingApprovalsCard({
  approvals,
  loading,
  error,
  unauthenticated,
}: {
  approvals: PendingApprovalItemData[];
  loading: boolean;
  error: boolean;
  unauthenticated: boolean;
}) {
  // Decide which list to show:
  //   - If the API returned items → live list.
  //   - If the API succeeded but returned empty → friendly empty state.
  //   - If the call failed or we're unauthenticated → render an empty
  //     placeholder so the UI stays clean (no fabricated data).
  const usingFallback = error || unauthenticated;
  const items = usingFallback ? [] : approvals;
  const count = items.length;

  let statusBadge: React.ReactNode = null;
  if (loading) {
    statusBadge = (
      <span className="text-[11px] font-medium text-slate-400">Loading…</span>
    );
  } else if (error) {
    statusBadge = (
      <span className="inline-flex items-center rounded-md bg-amber-50 px-2 py-0.5 text-[11px] font-semibold text-amber-700 ring-1 ring-amber-200">
        Live Data Failed
      </span>
    );
  } else if (unauthenticated) {
    statusBadge = (
      <span className="text-[11px] font-medium text-slate-400">
        Sign in to sync
      </span>
    );
  } else {
    statusBadge = <LiveBadge />;
  }

  return (
    <div className="rounded-xl border border-slate-200 bg-white shadow-sm">
      <div className="flex items-center justify-between border-b border-slate-100 px-5 py-4">
        <div className="flex items-center gap-2">
          <h2 className="text-sm font-semibold text-slate-900">
            Pending Approvals
          </h2>
          {count > 0 && (
            <span className="inline-flex h-5 min-w-5 items-center justify-center rounded-full bg-brand-red px-1.5 text-[11px] font-semibold text-white">
              {count}
            </span>
          )}
          {statusBadge}
        </div>
        <button
          type="button"
          className="inline-flex items-center gap-1 text-xs font-semibold text-brand-red transition-colors hover:text-brand-red-hover focus:outline-none"
        >
          View all
          <ChevronRight className="h-3.5 w-3.5" />
        </button>
      </div>

      {/*
        Empty state — only shown when we successfully called the API
        and it returned nothing. Static fallback lists are never
        "empty" by definition.
      */}
      {!loading && !usingFallback && count === 0 ? (
        <div className="flex flex-col items-center justify-center px-5 py-10 text-center">
          <div className="mb-2 inline-flex h-10 w-10 items-center justify-center rounded-full bg-emerald-50 text-emerald-600">
            <Sparkles className="h-5 w-5" />
          </div>
          <p className="text-sm font-medium text-slate-900">
            No pending approvals
          </p>
          <p className="mt-1 text-[12px] text-slate-500">
            You're all caught up. New requests will appear here.
          </p>
        </div>
      ) : (
        <ul>
          {items.map((item) => (
            <PendingApprovalItem key={item.id} item={item} />
          ))}
        </ul>
      )}
    </div>
  );
}

function BottomLists({
  recent,
  approvals,
  loading,
  error,
  unauthenticated,
}: {
  recent: DashboardRecentIncident[];
  approvals: PendingApprovalItemData[];
  loading: boolean;
  error: boolean;
  unauthenticated: boolean;
}) {
  return (
    <section className="mt-6 grid grid-cols-1 gap-4 lg:grid-cols-3">
      <RecentIncidentsCard items={recent} loading={loading} />
      <PendingApprovalsCard
        approvals={approvals}
        loading={loading}
        error={error}
        unauthenticated={unauthenticated}
      />
    </section>
  );
}

// ---------------------------------------------------------------------------
// Public component
// ---------------------------------------------------------------------------

export function DashboardWidgets() {
  const {
    analytics,
    compliance,
    pendingApprovals,
    loading,
    error,
    unauthenticated,
    refresh,
  } = useDashboardData();

  const slices = useMemo(
    () => buildSeveritySlices(analytics?.severityMix ?? null),
    [analytics?.severityMix],
  );

  const departmentRows = useMemo(
    () => analytics?.incidentsByDepartment ?? [],
    [analytics?.incidentsByDepartment],
  );

  const recent = useMemo(
    () => analytics?.recentIncidents ?? [],
    [analytics?.recentIncidents],
  );

  const trend = useMemo(
    () => analytics?.incidentTrend ?? [],
    [analytics?.incidentTrend],
  );

  return (
    <div className="mx-auto max-w-7xl px-6 py-6">
      <header className="mb-6 flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold tracking-tight text-slate-900">
            Overview Dashboard
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            Real-time KPI snapshot for the current production shift. Drill any
            tile to open the underlying case list.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <button
            type="button"
            onClick={refresh}
            disabled={loading || unauthenticated}
            className={cx(
              'inline-flex items-center justify-center gap-1.5 rounded-md',
              'border border-slate-300 bg-white px-3 py-1.5 text-[12px] font-semibold text-slate-700',
              'transition-colors hover:bg-slate-50 focus:outline-none focus:ring-2 focus:ring-slate-300/60',
              'disabled:cursor-not-allowed disabled:opacity-60',
            )}
            aria-label="Refresh dashboard data"
          >
            <RefreshCw className={cx('h-3.5 w-3.5', loading && 'animate-spin')} />
            Refresh
          </button>
          {unauthenticated && (
            <div
              role="status"
              className="rounded-md border border-amber-200 bg-amber-50 px-3 py-1.5 text-[12px] font-medium text-amber-800"
            >
              Sign in to view live data.
            </div>
          )}
          {error && !unauthenticated && (
            <div
              role="status"
              className="rounded-md border border-amber-200 bg-amber-50 px-3 py-1.5 text-[12px] font-medium text-amber-800"
            >
              Live data unavailable. Please retry shortly.
            </div>
          )}
        </div>
      </header>

      <TopKpiGrid
        analytics={analytics}
        compliance={compliance}
        loading={loading}
        error={error}
      />
      <ChartsRow slices={slices} trend={trend} />
      <MiddleAnalytics departmentRows={departmentRows} slices={slices} />
      <BottomLists
        recent={recent}
        approvals={pendingApprovals}
        loading={loading}
        error={error}
        unauthenticated={unauthenticated}
      />
    </div>
  );
}