import { useEffect, useMemo, useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import {
  AlertCircle,
  Download,
  Filter,
  Plus,
  RefreshCw,
  Search,
} from 'lucide-react';
import { cx } from '../../lib/utils';
import {
  SeverityBadge,
  StatusBadge,
} from '../../components/dashboard/Badges';
import {
  fetchMyIncidents,
  type IncidentListRow,
} from '../../lib/incidentsService';
import { ApiError } from '../../lib/api';

/**
 * AllIncidentsPage
 *
 * Phase 2 wiring: data table for the Incidents module, sourced
 * directly from GET /v1/me/incidents on the FactoryShield backend.
 *
 *   •  Loading state: shimmering row placeholders.
 *   •  Error state:   inline alert + retry.
 *   •  Empty state:   friendly message, no rows.
 *
 * Field-mapping rules from the wire response (UPPER_SNAKE_CASE enums,
 * PascalCase JSON keys) onto the UI's tenant-neutral vocabulary
 * (Sewing, Critical, Open…) live in `incidentsService.ts`.
 */

// ---------------------------------------------------------------------------
// Filter definitions (for the Filters dropdown placeholder)
// ---------------------------------------------------------------------------

const FILTER_GROUPS = [
  {
    title: 'Severity',
    options: ['Critical', 'High', 'Medium', 'Low'],
  },
  {
    title: 'Status',
    options: ['Open', 'In Progress', 'Investigation', 'Closed', 'Resolved'],
  },
  {
    title: 'Department',
    options: ['Assembly Line', 'Production Line', 'Quality Control', 'Warehouse', 'Maintenance', 'Packaging'],
  },
] as const;

// ---------------------------------------------------------------------------
// Page component
// ---------------------------------------------------------------------------

export function AllIncidentsPage() {
  const navigate = useNavigate();
  // `location.pathname` is included in the effect dependency list so
  // the GET refires every time the user navigates BACK to /incidents
  // (the typical post-submit flow is /incidents/new → /incidents).
  // Without this, a React Router-driven remount with the same
  // `reloadKey=0` would still re-fire the effect — but the moment a
  // future refactor introduces a cache layer (react-query, a
  // route-level keep-alive wrapper, or memoized state at a higher
  // level), the page would silently render a stale empty array on
  // re-entry. We rely on the explicit pathname signal so the cache
  // contract is local and obvious.
  const location = useLocation();
  const [rows, setRows] = useState<IncidentListRow[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);
  const [search, setSearch] = useState('');
  const [showFilters, setShowFilters] = useState(false);

  useEffect(() => {
    // Bust any cached empty array BEFORE the in-flight request kicks
    // off so the table can't display stale "0 incidents found" while
    // the new GET is still resolving. We zero both `rows` and any
    // previous error — the placeholder text will be replaced by the
    // new payload as soon as fetchMyIncidents resolves.
    setRows([]);
    setError(null);
    setLoading(true);
    const controller = new AbortController();
    fetchMyIncidents(controller.signal)
      .then((result) => {
        setRows(result.items);
        setError(null);
      })
      .catch((err) => {
        if (err instanceof ApiError && err.status === 401) {
          setError('Your session has expired. Please sign in again.');
        } else if (err instanceof ApiError) {
          setError(`Failed to load incidents (HTTP ${err.status}).`);
        } else if (err?.name === 'AbortError') {
          // Component unmounted or aborted — leave the previous state
          // intact so a quick remount doesn't flash an error.
          return;
        } else {
          setError(
            err instanceof Error
              ? err.message
              : 'Failed to load incidents.',
          );
        }
      })
      .finally(() => {
        if (!controller.signal.aborted) {
          setLoading(false);
        }
      });
    return () => controller.abort();
  }, [reloadKey, location.pathname]);

  const filtered = useMemo(() => {
    const q = search.trim().toLowerCase();
    if (!q) return rows;
    return rows.filter((row) =>
      [row.id, row.displayId, row.category, row.department, row.assignedTo]
        .join(' ')
        .toLowerCase()
        .includes(q),
    );
  }, [rows, search]);

  return (
    <div className="mx-auto max-w-7xl px-6 py-6">
      {/* Page header */}
      <header className="mb-6 flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold tracking-tight text-slate-900">
            All Incidents
          </h1>
          <p className="mt-1 text-sm text-slate-500">
            Every reported case across all departments and reporting modes.
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          <Link
            to="/incidents/new"
            className={cx(
              'inline-flex items-center justify-center gap-2 rounded-md',
              'bg-brand-red px-4 py-2.5 text-sm font-semibold text-white shadow-sm',
              'transition-colors hover:bg-brand-red-hover focus:outline-none focus:ring-2 focus:ring-brand-red/40'
            )}
          >
            <Plus className="h-4 w-4" />
            Report Incident
          </Link>
          <button
            type="button"
            onClick={() => setShowFilters((v) => !v)}
            className={cx(
              'inline-flex items-center justify-center gap-2 rounded-md',
              'border border-slate-300 bg-white px-3.5 py-2.5 text-sm font-semibold text-slate-700',
              'transition-colors hover:bg-slate-50 focus:outline-none focus:ring-2 focus:ring-slate-300/60'
            )}
          >
            <Filter className="h-4 w-4" />
            Filters
          </button>
          <button
            type="button"
            className={cx(
              'inline-flex items-center justify-center gap-2 rounded-md',
              'border border-slate-300 bg-white px-3.5 py-2.5 text-sm font-semibold text-slate-700',
              'transition-colors hover:bg-slate-50 focus:outline-none focus:ring-2 focus:ring-slate-300/60'
            )}
          >
            <Download className="h-4 w-4" />
            Export
          </button>
        </div>
      </header>

      {/* Filters drawer (placeholder) */}
      {showFilters && (
        <div className="mb-4 rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
            {FILTER_GROUPS.map((group) => (
              <div key={group.title}>
                <p className="mb-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
                  {group.title}
                </p>
                <div className="flex flex-wrap gap-1.5">
                  {group.options.map((opt) => (
                    <button
                      key={opt}
                      type="button"
                      className="rounded-full border border-slate-200 bg-slate-50 px-2.5 py-0.5 text-[11px] font-medium text-slate-600 transition-colors hover:border-slate-300 hover:bg-white"
                    >
                      {opt}
                    </button>
                  ))}
                </div>
              </div>
            ))}
          </div>
          <p className="mt-3 text-[11px] text-slate-400">
            Filter UI placeholder — wire to the search API in Phase 2.
          </p>
        </div>
      )}

      {/* Error banner */}
      {error && (
        <div
          role="alert"
          className="mb-4 flex items-start gap-3 rounded-xl border border-red-200 bg-red-50 p-4 text-sm text-red-700"
        >
          <AlertCircle className="mt-0.5 h-5 w-5 flex-shrink-0" />
          <div className="flex-1">
            <p className="font-semibold">Could not load incidents</p>
            <p className="mt-0.5 text-red-600">{error}</p>
          </div>
          <button
            type="button"
            onClick={() => setReloadKey((k) => k + 1)}
            className="inline-flex items-center gap-1.5 rounded-md border border-red-200 bg-white px-2.5 py-1 text-xs font-semibold text-red-700 hover:bg-red-100"
          >
            <RefreshCw className="h-3.5 w-3.5" />
            Retry
          </button>
        </div>
      )}

      {/* Data table card */}
      <div className="overflow-hidden rounded-xl border border-slate-200 bg-white shadow-sm">
        {/* Table toolbar */}
        <div className="flex flex-wrap items-center justify-between gap-3 border-b border-slate-100 px-5 py-3">
          <p className="text-sm font-semibold text-slate-900">
            {loading ? 'Loading…' : `${rows.length} incidents found`}
          </p>
          <div className="flex items-center gap-3">
            <button
              type="button"
              onClick={() => setReloadKey((k) => k + 1)}
              disabled={loading}
              className="inline-flex items-center gap-1.5 rounded-md border border-slate-200 bg-white px-2.5 py-1.5 text-[11px] font-medium text-slate-600 transition-colors hover:bg-slate-50 disabled:opacity-50"
            >
              <RefreshCw className={cx('h-3.5 w-3.5', loading && 'animate-spin')} />
              Refresh
            </button>
            <div className="relative">
              <Search className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-slate-400" />
              <input
                type="search"
                value={search}
                onChange={(e) => setSearch(e.target.value)}
                placeholder="Search incidents…"
                disabled={loading}
                className={cx(
                  'w-64 rounded-md border border-slate-200 bg-slate-50 pl-8 pr-3 py-1.5',
                  'text-xs text-slate-700 placeholder:text-slate-400',
                  'focus:bg-white focus:border-slate-300 focus:outline-none focus:ring-2 focus:ring-slate-200',
                  'disabled:opacity-60',
                )}
              />
            </div>
          </div>
        </div>

        {/* Table */}
        <div className="overflow-x-auto">
          <table className="min-w-full divide-y divide-slate-100 text-left text-sm">
            <thead className="bg-slate-50 text-[11px] uppercase tracking-wide text-slate-500">
              <tr>
                <Th>Incident No</Th>
                <Th>Date</Th>
                <Th>Category</Th>
                <Th>Department</Th>
                <Th>Severity</Th>
                <Th>Status</Th>
                <Th>Assigned To</Th>
                <Th>Due Date</Th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100 bg-white">
              {loading ? (
                Array.from({ length: 5 }).map((_, i) => (
                  <tr key={`skeleton-${i}`} className="animate-pulse">
                    <Td><span className="block h-3 w-24 rounded bg-slate-200" /></Td>
                    <Td><span className="block h-3 w-32 rounded bg-slate-200" /></Td>
                    <Td><span className="block h-3 w-28 rounded bg-slate-200" /></Td>
                    <Td><span className="block h-3 w-24 rounded bg-slate-200" /></Td>
                    <Td><span className="block h-5 w-16 rounded bg-slate-200" /></Td>
                    <Td><span className="block h-5 w-20 rounded bg-slate-200" /></Td>
                    <Td><span className="block h-3 w-24 rounded bg-slate-200" /></Td>
                    <Td><span className="block h-3 w-24 rounded bg-slate-200" /></Td>
                  </tr>
                ))
              ) : filtered.length === 0 ? (
                <tr>
                  <td
                    colSpan={8}
                    className="px-5 py-8 text-center text-sm text-slate-500"
                  >
                    {error
                      ? 'Fix the error above and retry.'
                      : rows.length === 0
                        ? 'No incidents reported yet — submit one from the Report Incident page.'
                        : 'No incidents match your search.'}
                  </td>
                </tr>
              ) : (
                filtered.map((row) => (
                  <tr
                    key={row.id}
                    className="cursor-pointer transition-colors hover:bg-slate-50/60"
                    onClick={() => navigate(`/incidents/detail/${encodeURIComponent(row.id)}`)}
                    role="link"
                    tabIndex={0}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter' || e.key === ' ') {
                        e.preventDefault();
                        navigate(`/incidents/detail/${encodeURIComponent(row.id)}`);
                      }
                    }}
                  >
                    <Td>
                      <span className="font-mono text-[12px] font-semibold text-brand-red">
                        {row.displayId}
                      </span>
                    </Td>
                    <Td>
                      <span className="text-slate-700">{row.date}</span>
                    </Td>
                    <Td>
                      <span className="text-slate-700">{row.category}</span>
                    </Td>
                    <Td>
                      <span className="text-slate-700">{row.department}</span>
                    </Td>
                    <Td>
                      <SeverityBadge severity={row.severity} />
                    </Td>
                    <Td>
                      <StatusBadge status={row.status} />
                    </Td>
                    <Td>
                      <span className="text-slate-700">{row.assignedTo}</span>
                    </Td>
                    <Td>
                      <span className="text-slate-700">{row.dueDate}</span>
                    </Td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>

        {/* Table footer */}
        <div className="flex items-center justify-between border-t border-slate-100 px-5 py-3 text-[12px] text-slate-500">
          <p>
            Showing <span className="font-semibold text-slate-700">{filtered.length}</span> of{' '}
            <span className="font-semibold text-slate-700">{rows.length}</span> incidents
          </p>
          <p>Live data · GET /v1/me/incidents</p>
        </div>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Small table primitives
// ---------------------------------------------------------------------------

function Th({ children }: { children: React.ReactNode }) {
  return (
    <th className="px-5 py-2.5 font-semibold">
      <span>{children}</span>
    </th>
  );
}

function Td({ children }: { children: React.ReactNode }) {
  return <td className="whitespace-nowrap px-5 py-3 text-sm">{children}</td>;
}

export default AllIncidentsPage;
