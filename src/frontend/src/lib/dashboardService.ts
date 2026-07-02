/**
 * Dashboard data services.
 *
 * Each function is a thin typed wrapper around `apiFetch` for one of the
 * endpoints the DashboardWidgets component consumes. Keeping them in a
 * dedicated module makes them trivial to mock in tests and lets us
 * evolve the contract in one place when the backend changes.
 *
 * If the backend field names drift from what the UI expects, prefer
 * adapting them here (e.g. with a mapper function) rather than pushing
 * backend-specific quirks into the React components.
 */

import { apiFetch } from './api';
import type {
  PendingApprovalItemData,
} from '../components/dashboard/ListItems';
import type {
  Priority,
  Severity,
  IncidentStatus,
} from '../components/dashboard/Badges';

// ---------------------------------------------------------------------------
// Compliance dashboard
// ---------------------------------------------------------------------------

/**
 * Compliance dashboard payload from
 *   GET /v1/monitoring/compliance-dashboard
 *
 * Field names mirror the .NET response shape. The exact contract is
 * intentionally loose (`Record<string, number | string | null>` for
 * optional fields) so a slightly different backend response does not
 * break the UI.
 */
export interface ComplianceDashboard {
  overdueCapaCount: number;
  repeatFailureCount: number;
  // Future fields surfaced by the same endpoint — read defensively
  // when the UI starts consuming them.
  openIncidents?: number;
  criticalIncidents?: number;
  averageResolutionHours?: number;
  closureRatePercent?: number;
  incidentsToday?: number;
  [key: string]: number | string | null | undefined;
}

// ---------------------------------------------------------------------------
// Dashboard analytics — powers the executive Overview dashboard
// (GET /v1/monitoring/dashboard-analytics).
// ---------------------------------------------------------------------------

/**
 * Top-of-dashboard KPI counts (eight tiles). Field names mirror the
 * .NET PascalCase response; the mapper below normalises both
 * PascalCase and camelCase so a slightly different backend shape does
 * not break the UI.
 */
export interface DashboardAnalyticsCounts {
  totalIncidents: number;
  openIncidents: number;
  inProgress: number;
  criticalIncidents: number;
  incidentsToday: number;
}

/**
 * Severity mix — one slice per severity bucket. The wire payload uses
 * nested slices (low / medium / high); the mapper below also accepts
 * a flat percentage object in case a future backend revision changes
 * the shape.
 */
export interface SeveritySlice {
  count: number;
  percentage: number;
}

export interface DashboardAnalyticsSeverityMix {
  low: SeveritySlice;
  medium: SeveritySlice;
  high: SeveritySlice;
  computedAt?: string;
}

/**
 * Incidents by department — one row per department that has any
 * cases. Departments without cases are omitted (the chart bar list
 * is allowed to be sparse when the tenant is small).
 */
export interface DashboardDepartmentCount {
  /** Wire department enum (UPPER_SNAKE_CASE), e.g. "SEWING". */
  department: string;
  /** Prettified display label, e.g. "Sewing". */
  label: string;
  count: number;
}

/**
 * Incident Trend chart point — one bucket per calendar month on the
 * SVG line chart. The backend pads the response to exactly six
 * points (current month + 5 prior) so the React SVG never has to
 * defend against a sparse array.
 */
export interface DashboardIncidentTrendPoint {
  /** Three-letter month label rendered on the X axis ("Jan", "Feb" …). */
  month: string;
  /** Submissions count in this calendar month, tenant-scoped. */
  count: number;
  /** First instant of the month (UTC, midnight) — opaque to the chart. */
  monthStartUtc: string;
}

/**
 * Recent incidents — one row per most-recent case. Mirrors the
 * dashboard's "Recent Incidents" list shape so the React component
 * can render the list directly.
 */
export interface DashboardRecentIncident {
  incidentId: string;
  submittedAt: string;
  title: string;
  /** Wire CaseState (UPPER_SNAKE_CASE), e.g. "SUBMITTED". */
  state: string;
  /** Wire Severity (LOW | MEDIUM | HIGH). */
  severity: 'LOW' | 'MEDIUM' | 'HIGH' | string;
  /** Wire department enum (UPPER_SNAKE_CASE). */
  department: string;
  /** Prettified display label. */
  departmentLabel: string;
  tenantId?: string;
}

/**
 * Aggregate payload returned by
 * `GET /v1/monitoring/dashboard-analytics`. The shape is the
 * canonical one-stop payload the Overview dashboard consumes — no
 * parallel fetches needed.
 */
export interface DashboardAnalytics {
  counts: DashboardAnalyticsCounts;
  severityMix: DashboardAnalyticsSeverityMix;
  incidentsByDepartment: DashboardDepartmentCount[];
  recentIncidents: DashboardRecentIncident[];
  incidentTrend: DashboardIncidentTrendPoint[];
  snapshotAt: string;
}

/**
 * Fetch the aggregated Overview-dashboard snapshot from the backend.
 *
 * Throws `ApiError` on non-2xx so callers can render an error state.
 * Returns `null` only when the network/parse path fails AND the caller
 * opted into graceful fallback — by default we re-throw so the UI
 * shows the error.
 */
export async function fetchDashboardAnalytics(
  signal?: AbortSignal,
): Promise<DashboardAnalytics> {
  const raw = await apiFetch<Record<string, unknown>>(
    '/v1/monitoring/dashboard-analytics',
    { signal },
  );

  return mapDashboardAnalytics(raw);
}

// ---------------------------------------------------------------------------
// Compliance dashboard — fetchComplianceDashboard
// ---------------------------------------------------------------------------

/**
 * Fetch the compliance dashboard KPIs.
 * Throws `ApiError` on non-2xx so callers can render an error state.
 */
export async function fetchComplianceDashboard(
  signal?: AbortSignal,
): Promise<ComplianceDashboard> {
  const data = await apiFetch<Record<string, unknown>>(
    '/v1/monitoring/compliance-dashboard',
    { signal },
  );

  return {
    overdueCapaCount: toInt(data?.OverdueCapaCount ?? data?.overdueCapaCount),
    repeatFailureCount: toInt(
      data?.RepeatFailureCount ?? data?.repeatFailureCount,
    ),
    openIncidents: toInt(data?.OpenIncidents ?? data?.openIncidents),
    criticalIncidents: toInt(
      data?.CriticalIncidents ?? data?.criticalIncidents,
    ),
    averageResolutionHours: toNumber(
      data?.AverageResolutionHours ?? data?.averageResolutionHours,
    ),
    closureRatePercent: toNumber(
      data?.ClosureRatePercent ?? data?.closureRatePercent,
    ),
    incidentsToday: toInt(data?.IncidentsToday ?? data?.incidentsToday),
  };
}

// ---------------------------------------------------------------------------
// Approver queue
// ---------------------------------------------------------------------------

/**
 * Approver queue payload from
 *   GET /v1/approvers/me/queue
 *
 * The .NET API returns the items with whatever casing/property names
 * it uses. We define a permissive raw type and a mapper that turns it
 * into the strongly-typed `PendingApprovalItemData` the UI already
 * understands.
 */
export interface ApproverQueueItemRaw {
  id?: string | number | null;
  approvalId?: string | number | null;
  incidentId?: string | number | null;
  title?: string | null;
  description?: string | null;
  severity?: string | null;
  priority?: string | null;
  requestedBy?: string | null;
  requester?: string | null;
  requestedAt?: string | null;
  createdAt?: string | null;
  dueAt?: string | null;
  [key: string]: unknown;
}

export type ApproverQueueResponse =
  | ApproverQueueItemRaw[]
  | { items?: ApproverQueueItemRaw[]; data?: ApproverQueueItemRaw[] }
  | null
  | undefined;

/**
 * Fetch the current approver's pending queue.
 */
export async function fetchApproverQueue(
  signal?: AbortSignal,
): Promise<PendingApprovalItemData[]> {
  const raw = await apiFetch<ApproverQueueResponse>('/v1/approvers/me/queue', {
    signal,
  });

  const list = unwrapQueue(raw);
  return list.map(mapApprovalItem);
}

/**
 * The .NET endpoint may return either a bare array, or an envelope
 * object like `{ items: [...] }` / `{ data: [...] }`. Normalize both
 * shapes into a plain array of raw items.
 */
function unwrapQueue(raw: ApproverQueueResponse): ApproverQueueItemRaw[] {
  if (Array.isArray(raw)) return raw;
  if (raw && typeof raw === 'object') {
    if (Array.isArray(raw.items)) return raw.items;
    if (Array.isArray(raw.data)) return raw.data;
  }
  return [];
}

/**
 * Map a raw API item into the strongly-typed shape the UI consumes.
 * Falls back gracefully when fields are missing so the list never
 * crashes on a partial response.
 */
function mapApprovalItem(raw: ApproverQueueItemRaw): PendingApprovalItemData {
  const id =
    stringOr(raw.id, null) ??
    stringOr(raw.approvalId, null) ??
    stringOr(raw.incidentId, null) ??
    'N/A';

  const title =
    stringOr(raw.title, null) ??
    stringOr(raw.description, null) ??
    'Untitled approval request';

  const requestedByName =
    stringOr(raw.requestedBy, null) ?? stringOr(raw.requester, null);

  const when =
    stringOr(raw.requestedAt, null) ??
    stringOr(raw.createdAt, null) ??
    null;

  return {
    id,
    title,
    priority: toPriority(raw.priority ?? raw.severity),
    requestedBy: formatRequestedBy(requestedByName, when),
  };
}

function formatRequestedBy(name: string | null, when: string | null): string {
  if (name && when) return `Requested by ${name} · ${formatRelative(when)}`;
  if (name) return `Requested by ${name}`;
  if (when) return `Requested ${formatRelative(when)}`;
  return 'Awaiting review';
}

/**
 * Convert an ISO timestamp into a coarse relative string
 * (e.g. "2h ago", "1d ago"). Falls back to a short date if the input
 * can't be parsed — we never want to crash the dashboard over a
 * formatting helper.
 */
function formatRelative(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return iso;
  const diffMs = Date.now() - date.getTime();
  const minutes = Math.round(diffMs / 60000);
  if (minutes < 1) return 'just now';
  if (minutes < 60) return `${minutes}m ago`;
  const hours = Math.round(minutes / 60);
  if (hours < 24) return `${hours}h ago`;
  const days = Math.round(hours / 24);
  if (days < 30) return `${days}d ago`;
  return date.toLocaleDateString();
}

function toPriority(input: unknown): Priority {
  const value = stringOr(input, '')?.toLowerCase();
  switch (value) {
    case 'urgent':
    case 'critical':
      return 'urgent';
    case 'high':
      return 'high';
    case 'low':
      return 'low';
    default:
      return 'normal';
  }
}

// ---------------------------------------------------------------------------
// Dashboard analytics mapper — wire → UI.
// ---------------------------------------------------------------------------

/**
 * Map the .NET dashboard-analytics response envelope into the
 * strongly-typed shape the React components consume. The mapper is
 * defensive about field casing (PascalCase + camelCase both work)
 * so a slight backend revision never breaks the dashboard.
 */
function mapDashboardAnalytics(raw: Record<string, unknown> | null | undefined): DashboardAnalytics {
  // ────────────────────────────────────────────────────────────
  //  Counts — accept both PascalCase (.NET default) and camelCase
  //  (defensive) field names.
  // ────────────────────────────────────────────────────────────
  const countsRaw = (raw?.Counts ?? raw?.counts ?? {}) as Record<string, unknown>;
  const counts: DashboardAnalyticsCounts = {
    totalIncidents: toInt(
      countsRaw.TotalIncidents ?? countsRaw.totalIncidents,
    ),
    openIncidents: toInt(
      countsRaw.OpenIncidents ?? countsRaw.openIncidents,
    ),
    inProgress: toInt(
      countsRaw.InProgress ?? countsRaw.inProgress,
    ),
    criticalIncidents: toInt(
      countsRaw.CriticalIncidents ?? countsRaw.criticalIncidents,
    ),
    incidentsToday: toInt(
      countsRaw.IncidentsToday ?? countsRaw.incidentsToday,
    ),
  };

  // ────────────────────────────────────────────────────────────
  //  Severity mix — read the nested slice objects, fall back to a
  //  flat shape if a future backend revision changes the envelope.
  // ────────────────────────────────────────────────────────────
  const mixRaw = (raw?.SeverityMix ?? raw?.severityMix ?? {}) as Record<string, unknown>;
  const severityMix: DashboardAnalyticsSeverityMix = {
    low: readSlice(mixRaw.Low ?? mixRaw.low),
    medium: readSlice(mixRaw.Medium ?? mixRaw.medium),
    high: readSlice(mixRaw.High ?? mixRaw.high),
    computedAt:
      stringOr(mixRaw.ComputedAt ?? mixRaw.computedAt, null) ?? undefined,
  };

  // ────────────────────────────────────────────────────────────
  //  Department counts — accept both wire shapes (array of {Department,
  //  Label, Count} and a flat {items: [...] } envelope).
  // ────────────────────────────────────────────────────────────
  const deptRaw = (raw?.IncidentsByDepartment ??
    raw?.incidentsByDepartment ??
    []) as unknown;
  const incidentsByDepartment: DashboardDepartmentCount[] = unwrapArray(deptRaw).map(
    (item) => {
      const r = (item ?? {}) as Record<string, unknown>;
      const department = stringOr(
        r.Department ?? r.department,
        'SUPPORT',
      ) ?? 'SUPPORT';
      const label = stringOr(r.Label ?? r.label, null) ?? prettifyDepartment(department);
      return {
        department,
        label,
        count: toInt(r.Count ?? r.count),
      };
    },
  );

  // ────────────────────────────────────────────────────────────
  //  Recent incidents — same envelope-unwrapping pattern as the
  //  approver queue above.
  // ────────────────────────────────────────────────────────────
  const recentRaw = (raw?.RecentIncidents ?? raw?.recentIncidents ?? []) as unknown;
  const recentIncidents: DashboardRecentIncident[] = unwrapArray(recentRaw).map(
    (item) => mapRecentIncident(item as Record<string, unknown>),
  );

  // ────────────────────────────────────────────────────────────
  //  Incident Trend — backend pads to exactly 6 points; we still
  //  synthesise a flat-line fallback here in case a buggy future
  //  revision returns fewer than 6 points. Empty server returns an
  //  empty array, which is normalised below.
  // ────────────────────────────────────────────────────────────
  const trendRaw = (raw?.IncidentTrend ?? raw?.incidentTrend ?? []) as unknown;
  const incidentTrend: DashboardIncidentTrendPoint[] =
    unwrapArray(trendRaw).length > 0
      ? unwrapArray(trendRaw).map((item) =>
          mapTrendPoint(item as Record<string, unknown>),
        )
      : buildEmptyTrend();

  return {
    counts,
    severityMix,
    incidentsByDepartment,
    recentIncidents,
    incidentTrend,
    snapshotAt:
      stringOr(raw?.SnapshotAt ?? raw?.snapshotAt, null) ??
      new Date().toISOString(),
  };
}

/**
 * One bucket on the Incident Trend chart, mapped from the wire
 * payload. All fields are defensive — a partial payload still
 * produces a renderable point.
 */
function mapTrendPoint(raw: Record<string, unknown>): DashboardIncidentTrendPoint {
  const month = stringOr(raw.Month ?? raw.month, '') ?? '—';
  const count = toInt(raw.Count ?? raw.count);
  const monthStartUtc =
    stringOr(raw.MonthStartUtc ?? raw.monthStartUtc, null) ??
    new Date().toISOString();
  return { month, count, monthStartUtc };
}

/**
 * Synthesise a six-month, all-zero trend. Used when the backend
 * either reports no data yet, or returns a payload missing the
 * IncidentTrend field entirely. Always six entries so the SVG
 * path-builder receives a stable array length.
 */
function buildEmptyTrend(): DashboardIncidentTrendPoint[] {
  const labels = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun',
                  'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  const now = new Date();
  const points: DashboardIncidentTrendPoint[] = [];
  for (let i = 5; i >= 0; i--) {
    const d = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - i, 1));
    points.push({
      month: labels[d.getUTCMonth()],
      count: 0,
      monthStartUtc: d.toISOString(),
    });
  }
  return points;
}

function readSlice(input: unknown): SeveritySlice {
  if (!input || typeof input !== 'object') return { count: 0, percentage: 0 };
  const r = input as Record<string, unknown>;
  return {
    count: toInt(r.Count ?? r.count),
    percentage: toNumber(r.Percentage ?? r.percentage) ?? 0,
  };
}

function mapRecentIncident(raw: Record<string, unknown>): DashboardRecentIncident {
  const incidentId =
    stringOr(raw.IncidentId ?? raw.incidentId ?? raw.Id ?? raw.id, null) ??
    '—';
  const submittedAt =
    stringOr(raw.SubmittedAt ?? raw.submittedAt, null) ??
    new Date().toISOString();
  const title =
    stringOr(raw.Title ?? raw.title, null) ??
    stringOr(raw.ShortDescription ?? raw.shortDescription, null) ??
    'Untitled incident';
  const state =
    stringOr(raw.State ?? raw.state, null) ?? 'SUBMITTED';
  const severity =
    stringOr(raw.Severity ?? raw.severity, null) ?? 'MEDIUM';
  const department =
    stringOr(raw.Department ?? raw.department, null) ?? 'SUPPORT';
  const departmentLabel =
    stringOr(raw.DepartmentLabel ?? raw.departmentLabel, null) ??
    prettifyDepartment(department);
  const tenantId = stringOr(raw.TenantId ?? raw.tenantId, null);

  return {
    incidentId,
    submittedAt,
    title,
    state,
    severity,
    department,
    departmentLabel,
    tenantId: tenantId ?? undefined,
  };
}

function unwrapArray(raw: unknown): unknown[] {
  if (Array.isArray(raw)) return raw;
  if (raw && typeof raw === 'object') {
    const r = raw as Record<string, unknown>;
    if (Array.isArray(r.items)) return r.items;
    if (Array.isArray(r.data)) return r.data;
  }
  return [];
}

/**
 * Convert a UPPER_SNAKE_CASE department enum value into a
 * title-cased display label (e.g. "SEWING" → "Sewing"). Falls back
 * to the raw value when it doesn't match a known department so
 * future tenant overrides still render readably.
 */
function prettifyDepartment(input: string): string {
  const v = input.trim().toUpperCase();
  switch (v) {
    case 'CUTTING':
      return 'Cutting';
    case 'SEWING':
      return 'Sewing';
    case 'FINISHING':
      return 'Finishing';
    case 'PACKING':
      return 'Packing';
    case 'WAREHOUSE':
      return 'Warehouse';
    case 'SUPPORT':
      return 'Support';
    default:
      return v
        .toLowerCase()
        .split('_')
        .map((w) => (w.length === 0 ? w : w[0].toUpperCase() + w.slice(1)))
        .join(' ');
  }
}

// ---------------------------------------------------------------------------
// Re-exported helpers — wire → UI mappings for severity and status,
// exposed so DashboardWidgets can render the recent-incidents list
// using the same canonical enum mapping the other components use.
// ---------------------------------------------------------------------------

/**
 * Map a wire Severity (LOW / MEDIUM / HIGH) onto the UI's badge type,
 * which also supports CRITICAL for the form. Wire HIGH collapses to
 * UI's HIGH; we never fabricate CRITICAL out of thin air.
 */
export function severityFromWire(input: unknown): Severity {
  const v = stringOr(input, '')?.toUpperCase();
  switch (v) {
    case 'CRITICAL':
      return 'critical';
    case 'HIGH':
      return 'high';
    case 'LOW':
      return 'low';
    case 'MEDIUM':
    default:
      return 'medium';
  }
}

/**
 * Map a wire CaseState (UPPER_SNAKE_CASE) onto the UI's badge type.
 * Unknown states render as 'open' so the row stays visible instead
 * of dropping into an unstyled state.
 */
export function statusFromWire(input: unknown): IncidentStatus {
  const v = stringOr(input, '')?.toUpperCase();
  switch (v) {
    case 'DRAFT':
    case 'SUBMITTED_LOCAL':
    case 'SUBMITTED':
      return 'open';
    case 'TRIAGED':
    case 'ASSIGNED':
    case 'IN_PROGRESS':
    case 'PENDING_EVIDENCE':
      return 'in_progress';
    case 'INVESTIGATION':
    case 'RCA_REVIEW':
    case 'CAPA_EXECUTION':
    case 'VERIFICATION':
      return 'investigation';
    case 'RESOLVED':
      return 'resolved';
    case 'CLOSED':
    case 'REJECTED':
    case 'WITHDRAWN':
      return 'closed';
    default:
      return 'open';
  }
}

// ---------------------------------------------------------------------------
// Tiny coercers — keep the parsing noise out of the main functions.
// ---------------------------------------------------------------------------

function toInt(value: unknown): number {
  const n = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(n) ? Math.trunc(n) : 0;
}

function toNumber(value: unknown): number | undefined {
  if (value === null || value === undefined || value === '') return undefined;
  const n = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(n) ? n : undefined;
}

function stringOr<T>(value: unknown, fallback: T): string | T {
  if (value === null || value === undefined) return fallback;
  const s = String(value).trim();
  return s.length > 0 ? s : fallback;
}