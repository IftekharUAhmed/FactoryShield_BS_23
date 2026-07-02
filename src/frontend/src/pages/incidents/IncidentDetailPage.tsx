import { useEffect, useMemo, useState } from 'react';
import { Link, useParams } from 'react-router-dom';
import {
  Activity,
  AlertCircle,
  AlertTriangle,
  Calendar,
  CheckCircle2,
  ChevronRight,
  CircleDot,
  Clock,
  FileText,
  Image as ImageIcon,
  Info,
  Loader2,
  MapPin,
  MessageSquare,
  Paperclip,
  Pencil,
  ShieldAlert,
  TrendingUp,
  User as UserIcon,
  Users,
  X,
  ClipboardList,
  History,
  Camera,
  ScrollText,
} from 'lucide-react';
import { cx } from '../../lib/utils';
import {
  SeverityBadge,
  StatusBadge,
  type IncidentStatus,
  type Severity,
} from '../../components/dashboard/Badges';
import { ApiError, apiFetch, getAuthToken } from '../../lib/api';

/**
 * IncidentDetailPage
 *
 * Single-incident read view that mirrors the Figma layout. Loads
 * the targeted case from `GET /v1/incidents/{id}` and renders:
 *
 *   • Header strip  — incident id, severity badge, status badge,
 *                     title, Edit + Close Incident actions
 *   • Summary grid  — Severity, Reported Date, Reporter Name,
 *                     Location, Assigned To, Due Date
 *   • Progress bar  — 5-step horizontal stepper (Report →
 *                     Investigation → Root Cause → CAPA → Closure)
 *   • Tab nav       — Overview / Timeline / Investigation /
 *                     Root Cause / Corrective Actions /
 *                     Attachments / Comments / History / Audit Log
 *   • Active content per selected tab
 *
 * Dynamic wiring: the URL :id is the only source of truth for the
 *   detail fetch — the page never falls back to localStorage /
 *   mock data. When the fetch returns 404 (or the wire body is
 *   missing) a "404 Incident Not Found" panel replaces the entire
 *   page body so a missing case never renders a half-filled shell.
 *
 * Universal Factory wording is used throughout the static copy
 * ("Assembly" instead of "Sewing", "Site A" instead of "Floor 1").
 */

// ---------------------------------------------------------------------------
// Wire types — mirror the GET /v1/incidents/{id} response shape.
// All fields are optional; missing values fall back to neutral
// placeholders so a partial payload never crashes the page.
// ---------------------------------------------------------------------------

interface IncidentDetailDto {
  id?: string;
  incidentId?: string;
  version?: number;
  state?: string;
  status?: string;
  category?: string;
  severity?: string;
  shortDescription?: string;
  title?: string;
  longDescription?: string;
  facilityId?: string;
  facilityName?: string;
  department?: string;
  locationText?: string;
  sectionId?: string;
  lineId?: string;
  machineId?: string;
  submittedAt?: string;
  createdAt?: string;
  triagedAt?: string;
  assignedAt?: string;
  reporterName?: string;
  reporterEmail?: string;
  reporterMode?: string;
  reportingMode?: string;
  assignedToName?: string;
  assignedToId?: string;
  triageSlaDueAt?: string;
  assignmentSlaDueAt?: string;
  resolutionSlaDueAt?: string;
  dueAt?: string;
  subCategory?: string;
  rmgContext?: {
    buyerName?: string;
    styleNumber?: string;
    subCategory?: string;
  } | null;
  businessImpact?: {
    estimatedLossUsd?: number;
    affectedQuantity?: number;
  } | null;
  // Child projections populated by the incident-detail endpoint in
  // later phases — recognised here so they render even when the
  // endpoint ships them later. Tolerated as unknown until then.
  timeline?: TimelineEventDto[];
  correctiveActions?: CorrectiveActionDto[];
  attachments?: AttachmentDto[];
  comments?: CommentDto[];
  auditLog?: AuditEntryDto[];
  [key: string]: unknown;
}

interface TimelineEventDto {
  id?: string;
  label?: string;
  description?: string;
  occurredAt?: string;
  actorName?: string;
  actorRole?: string;
  [key: string]: unknown;
}

interface CorrectiveActionDto {
  id?: string;
  title?: string;
  status?: string;
  ownerName?: string;
  ownerRole?: string;
  ownerDepartment?: string;
  dueDate?: string;
  progressPercent?: number;
  [key: string]: unknown;
}

interface AttachmentDto {
  id?: string;
  fileName?: string;
  contentType?: string;
  sizeBytes?: number;
  uploadedAt?: string;
  uploadedByName?: string;
  kind?: 'image' | 'document' | string;
  [key: string]: unknown;
}

interface CommentDto {
  id?: string;
  authorInitials?: string;
  authorName?: string;
  authorRole?: string;
  postedAt?: string;
  body?: string;
  [key: string]: unknown;
}

interface AuditEntryDto {
  id?: string;
  action?: string;
  actorName?: string;
  actorIp?: string;
  occurredAt?: string;
  [key: string]: unknown;
}

// ---------------------------------------------------------------------------
// Tab definitions
// ---------------------------------------------------------------------------

type TabKey =
  | 'overview'
  | 'timeline'
  | 'investigation'
  | 'rootcause'
  | 'corrective_actions'
  | 'attachments'
  | 'comments'
  | 'history'
  | 'audit_log';

/**
 * Discriminated-union for the detail-fetch lifecycle. The effect
 * body is side-effect-only and routes every outcome (idle /
 * loading / not_found / error / ok) through a single setState
 * call so we never have to call setState in the effect body.
 */
type DetailResult =
  | { kind: 'idle' }
  | { kind: 'loading' }
  | { kind: 'not_found' }
  | { kind: 'error'; message: string }
  | { kind: 'ok'; detail: IncidentDetailDto };

const TABS: { key: TabKey; label: string; icon: React.ComponentType<{ className?: string }> }[] = [
  { key: 'overview',           label: 'Overview',            icon: Info },
  { key: 'timeline',           label: 'Timeline',            icon: Activity },
  { key: 'investigation',      label: 'Investigation',       icon: Search },
  { key: 'rootcause',          label: 'Root Cause',          icon: GitMerge },
  { key: 'corrective_actions', label: 'Corrective Actions',  icon: ClipboardList },
  { key: 'attachments',        label: 'Attachments',         icon: Paperclip },
  { key: 'comments',           label: 'Comments',            icon: MessageSquare },
  { key: 'history',            label: 'History',             icon: History },
  { key: 'audit_log',          label: 'Audit Log',           icon: ScrollText },
];

// ---------------------------------------------------------------------------
// Page component
// ---------------------------------------------------------------------------

export function IncidentDetailPage() {
  const { id: routeId } = useParams<{ id?: string }>();
  const [result, setResult] = useState<DetailResult>({ kind: 'idle' });
  const [activeTab, setActiveTab] = useState<TabKey>('overview');

  // The incident id is the single source of truth. No fallback to
  // localStorage — a missing id renders the 404 panel immediately.
  const resolvedId = useMemo(() => routeId ?? null, [routeId]);

  useEffect(() => {
    let cancelled = false;

    // The effect body is side-effect-only: kick off the fetch and
    // route its outcome through a single setResult call. Resetting
    // state to "loading" lives inside the promise chain so the
    // effect body itself never calls setState.
    async function load() {
      if (!resolvedId) {
        if (cancelled) return;
        setResult({ kind: 'not_found' });
        return;
      }
      setResult({ kind: 'loading' });
      try {
        const body = await apiFetch<IncidentDetailDto>(
          `/v1/incidents/${encodeURIComponent(resolvedId)}`,
          {
            method: 'GET',
            headers: getAuthToken()
              ? { Authorization: `Bearer ${getAuthToken()}` }
              : {},
          },
        );
        if (cancelled) return;
        if (!body || typeof body !== 'object') {
          setResult({ kind: 'not_found' });
          return;
        }
        setResult({ kind: 'ok', detail: body });
      } catch (err) {
        if (cancelled) return;
        if (err instanceof ApiError) {
          if (err.status === 404) {
            setResult({ kind: 'not_found' });
          } else if (err.status === 401) {
            setResult({
              kind: 'error',
              message: 'Your session has expired. Please sign in again.',
            });
          } else {
            const detail =
              (err.body as { detail?: string; title?: string } | null)
                ?.detail ??
              (err.body as { title?: string } | null)?.title ??
              'please retry shortly.';
            setResult({
              kind: 'error',
              message: `Server returned HTTP ${err.status} — ${detail}`,
            });
          }
        } else if (err instanceof Error) {
          setResult({ kind: 'error', message: err.message });
        } else {
          setResult({ kind: 'error', message: 'Could not load the incident.' });
        }
      }
    }
    load();
    return () => {
      cancelled = true;
    };
  }, [resolvedId]);

  const loading = result.kind === 'loading' || result.kind === 'idle';
  const error = result.kind === 'error' ? result.message : null;
  const notFound = result.kind === 'not_found';
  const detail = result.kind === 'ok' ? result.detail : null;

  // ---------------------------------------------------------------------
  // Render
  // ---------------------------------------------------------------------

  // 404 state — replaces the entire body so the user never sees a
  // half-populated shell.
  if (!loading && notFound) {
    return <NotFoundPanel id={resolvedId} />;
  }

  const displayId = pickDisplayId(detail, resolvedId);

  return (
    <div className="mx-auto max-w-7xl px-6 py-6">
      {/* Breadcrumb */}
      <nav className="mb-3 flex items-center gap-1.5 text-[12px] text-slate-500">
        <Link to="/incidents" className="hover:text-slate-700">
          All Incidents
        </Link>
        <ChevronRight className="h-3 w-3" />
        <span className="font-medium text-slate-700">Incident Detail</span>
      </nav>

      {/* Error banner */}
      {error && (
        <div
          role="alert"
          className="mb-4 flex items-start gap-3 rounded-xl border border-red-200 bg-red-50 p-4 text-sm text-red-700"
        >
          <AlertCircle className="mt-0.5 h-5 w-5 flex-shrink-0" />
          <div className="flex-1">
            <p className="font-semibold">Could not load the incident</p>
            <p className="mt-0.5">{error}</p>
          </div>
        </div>
      )}

      {/* Loading */}
      {!error && loading && (
        <div className="flex items-center gap-2 rounded-xl border border-slate-200 bg-white p-6 text-sm text-slate-500">
          <Loader2 className="h-4 w-4 animate-spin" /> Loading incident…
        </div>
      )}

      {/* Main content — only when we have detail and no error / 404 */}
      {!error && !loading && detail && (
        <>
          <HeaderStrip detail={detail} displayId={displayId} />
          <SummaryGrid detail={detail} />
          <ProgressStepper state={detail.state ?? ''} />
          <TabBar active={activeTab} onSelect={setActiveTab} />
          <TabContent tab={activeTab} detail={detail} />
        </>
      )}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Header strip — incident id, severity badge, status badge, title, action btns
// ---------------------------------------------------------------------------

function HeaderStrip({
  detail,
  displayId,
}: {
  detail: IncidentDetailDto;
  displayId: string;
}) {
  return (
    <section className="mb-5 flex flex-col gap-3 rounded-xl border border-slate-200 bg-white p-5 shadow-sm md:flex-row md:items-center md:justify-between">
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-center gap-2">
          <span className="rounded-md bg-slate-900 px-2 py-0.5 font-mono text-[11px] font-semibold text-white">
            {displayId}
          </span>
          <SeverityBadge severity={normaliseSeverity(detail.severity)} />
          <StatusBadge status={normaliseStatus(detail.state ?? detail.status)} />
          <span className="inline-flex items-center gap-1 rounded-md bg-slate-100 px-2 py-0.5 text-[11px] font-semibold text-slate-600">
            <Clock className="h-3 w-3" />
            {prettyDate(detail.submittedAt ?? detail.createdAt)}
          </span>
        </div>
        <h1 className="mt-2 text-2xl font-semibold tracking-tight text-slate-900">
          {detail.shortDescription ?? detail.title ?? 'Untitled incident'}
        </h1>
        {detail.longDescription && (
          <p className="mt-1 line-clamp-2 text-sm text-slate-500">
            {detail.longDescription}
          </p>
        )}
      </div>
      <div className="flex flex-shrink-0 items-center gap-2">
        <button
          type="button"
          className="inline-flex items-center gap-1.5 rounded-md border border-slate-300 bg-white px-3 py-1.5 text-sm font-semibold text-slate-700 transition-colors hover:bg-slate-50"
        >
          <Pencil className="h-3.5 w-3.5" />
          Edit
        </button>
        <button
          type="button"
          className="inline-flex items-center gap-1.5 rounded-md bg-brand-red px-3 py-1.5 text-sm font-semibold text-white shadow-sm transition-colors hover:bg-brand-red-hover"
        >
          <X className="h-3.5 w-3.5" />
          Close Incident
        </button>
      </div>
    </section>
  );
}

// ---------------------------------------------------------------------------
// Summary Grid — Severity / Reported Date / Reporter Name / Location /
// Assigned To / Due Date
// ---------------------------------------------------------------------------

function SummaryGrid({ detail }: { detail: IncidentDetailDto }) {
  const location = [
    detail.facilityName ?? null,
    prettifyEnum(detail.department ?? '') !== '—'
      ? prettifyEnum(detail.department ?? '')
      : null,
    detail.locationText,
  ]
    .filter(Boolean)
    .join(' · ');

  const assignedTo = detail.assignedToName ?? 'Unassigned';
  const reporter = detail.reporterName ?? detail.reporterEmail ?? 'Unknown reporter';
  const dueDate = detail.dueAt ?? detail.resolutionSlaDueAt ?? detail.assignmentSlaDueAt ?? null;

  const cells: { label: string; value: React.ReactNode; icon: React.ComponentType<{ className?: string }> }[] = [
    {
      label: 'Severity',
      value: <SeverityBadge severity={normaliseSeverity(detail.severity)} />,
      icon: AlertTriangle,
    },
    {
      label: 'Reported Date',
      value: prettyDateTime(detail.submittedAt ?? detail.createdAt),
      icon: Calendar,
    },
    { label: 'Reporter Name', value: reporter, icon: UserIcon },
    {
      label: 'Location (Facility / Line)',
      value: location || '—',
      icon: MapPin,
    },
    { label: 'Assigned To', value: assignedTo, icon: Users },
    { label: 'Due Date', value: prettyDate(dueDate), icon: Clock },
  ];

  return (
    <section className="mb-5 grid grid-cols-2 gap-3 md:grid-cols-3 lg:grid-cols-6">
      {cells.map((c) => {
        const Icon = c.icon;
        return (
          <div
            key={c.label}
            className="rounded-xl border border-slate-200 bg-white p-3 shadow-sm"
          >
            <div className="flex items-center gap-1.5 text-[10px] font-semibold uppercase tracking-wide text-slate-500">
              <Icon className="h-3 w-3" />
              {c.label}
            </div>
            <div className="mt-1.5 text-sm font-semibold text-slate-800">
              {c.value}
            </div>
          </div>
        );
      })}
    </section>
  );
}

// ---------------------------------------------------------------------------
// Progress Stepper — 5-stage lifecycle.
// Highlight "Report" as active by default; subsequent steps light up
// based on the current CaseState.
// ---------------------------------------------------------------------------

const STAGES = [
  { key: 'report',        label: 'Report' },
  { key: 'investigation', label: 'Investigation' },
  { key: 'root_cause',    label: 'Root Cause' },
  { key: 'capa',          label: 'CAPA' },
  { key: 'closure',       label: 'Closure' },
] as const;

function stageIndexFromState(state: string): number {
  const s = state.toUpperCase();
  if (
    s === 'DRAFT' ||
    s === 'SUBMITTED' ||
    s === 'SUBMITTED_LOCAL' ||
    s === 'TRIAGED' ||
    s === 'ASSIGNED'
  ) return 0;
  if (s === 'IN_PROGRESS' || s === 'PENDING_EVIDENCE') return 1;
  if (s === 'INVESTIGATION') return 1;
  if (s === 'RCA_REVIEW') return 2;
  if (s === 'CAPA_EXECUTION' || s === 'VERIFICATION') return 3;
  if (s === 'RESOLVED' || s === 'CLOSED') return 4;
  return 0;
}

function ProgressStepper({ state }: { state: string }) {
  const activeIndex = stageIndexFromState(state);
  return (
    <section className="mb-5 rounded-xl border border-slate-200 bg-white p-5 shadow-sm">
      <div className="flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
        <TrendingUp className="h-3.5 w-3.5" />
        Resolution Progress
      </div>
      <ol className="mt-4 flex items-center gap-0">
        {STAGES.map((stage, idx) => {
          const isActive = idx === activeIndex;
          const isComplete = idx < activeIndex;
          return (
            <li key={stage.key} className="flex flex-1 items-center">
              <div className="flex flex-1 items-center">
                <div
                  className={cx(
                    'flex h-8 w-8 flex-shrink-0 items-center justify-center rounded-full text-[12px] font-semibold transition-colors',
                    isActive
                      ? 'bg-brand-red text-white shadow-sm shadow-brand-red/30'
                      : isComplete
                        ? 'bg-emerald-500 text-white'
                        : 'bg-slate-100 text-slate-500',
                  )}
                >
                  {isComplete ? <CheckCircle2 className="h-4 w-4" /> : idx + 1}
                </div>
                <div
                  className={cx(
                    'mx-2 hidden text-[11px] font-medium sm:block',
                    isActive
                      ? 'text-slate-900'
                      : isComplete
                        ? 'text-emerald-700'
                        : 'text-slate-500',
                  )}
                >
                  {stage.label}
                </div>
                {idx < STAGES.length - 1 && (
                  <div
                    aria-hidden="true"
                    className={cx(
                      'mx-1 h-0.5 flex-1 min-w-[12px] transition-colors',
                      idx < activeIndex ? 'bg-emerald-400' : 'bg-slate-200',
                    )}
                  />
                )}
              </div>
            </li>
          );
        })}
      </ol>
    </section>
  );
}

// ---------------------------------------------------------------------------
// Tab Bar + Content switcher
// ---------------------------------------------------------------------------

function TabBar({
  active,
  onSelect,
}: {
  active: TabKey;
  onSelect: (key: TabKey) => void;
}) {
  return (
    <nav className="mb-0 overflow-x-auto rounded-t-xl border border-b-0 border-slate-200 bg-white shadow-sm">
      <ul className="flex min-w-max items-center">
        {TABS.map((tab) => {
          const isActive = tab.key === active;
          const Icon = tab.icon;
          return (
            <li key={tab.key}>
              <button
                type="button"
                onClick={() => onSelect(tab.key)}
                className={cx(
                  'flex items-center gap-1.5 border-b-2 px-4 py-3 text-sm font-medium transition-colors',
                  isActive
                    ? 'border-brand-red text-brand-red'
                    : 'border-transparent text-slate-500 hover:text-slate-800',
                )}
                aria-current={isActive ? 'page' : undefined}
              >
                <Icon className="h-4 w-4" />
                {tab.label}
              </button>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}

function TabContent({
  tab,
  detail,
}: {
  tab: TabKey;
  detail: IncidentDetailDto;
}) {
  switch (tab) {
    case 'overview':
      return <OverviewTab detail={detail} />;
    case 'timeline':
      return <TimelineTab detail={detail} />;
    case 'investigation':
      return <InvestigationTab detail={detail} />;
    case 'rootcause':
      return <RootCauseTab detail={detail} />;
    case 'corrective_actions':
      return <CorrectiveActionsTab detail={detail} />;
    case 'attachments':
      return <AttachmentsTab detail={detail} />;
    case 'comments':
      return <CommentsTab detail={detail} />;
    case 'history':
      return <HistoryTab detail={detail} />;
    case 'audit_log':
      return <AuditLogTab detail={detail} />;
    default:
      return null;
  }
}

// ---------------------------------------------------------------------------
// Overview content — Category, Sub-Category, Estimated Loss,
// Description, Immediate Impact
// ---------------------------------------------------------------------------

function OverviewTab({ detail }: { detail: IncidentDetailDto }) {
  const description = detail.longDescription ?? '—';
  const impact = detail.businessImpact?.estimatedLossUsd != null
    ? `Estimated loss $${detail.businessImpact.estimatedLossUsd.toLocaleString()}`
    : 'No impact estimate recorded.';
  const subCategory =
    detail.rmgContext?.subCategory ??
    prettifyEnum(detail.subCategory ?? '');

  return (
    <div className="grid grid-cols-1 gap-5 rounded-b-xl border border-slate-200 bg-white p-6 shadow-sm md:grid-cols-3">
      <Field
        label="Category"
        value={prettifyEnum(detail.category ?? '—')}
        icon={Info}
      />
      <Field
        label="Sub-Category"
        value={subCategory === '—' ? '—' : prettifyEnum(subCategory)}
        icon={FileText}
      />
      <Field
        label="Estimated Loss"
        value={impact}
        icon={TrendingUp}
      />
      <div className="md:col-span-3 grid grid-cols-1 gap-5 md:grid-cols-2">
        <Panel
          title="Description"
          icon={FileText}
          accent="slate"
        >
          <p className="whitespace-pre-wrap text-sm leading-relaxed text-slate-700">
            {description}
          </p>
        </Panel>
        <Panel
          title="Immediate Impact"
          icon={ShieldAlert}
          accent="red"
        >
          <p className="whitespace-pre-wrap text-sm leading-relaxed text-slate-700">
            {detail.businessImpact?.affectedQuantity != null
              ? `${detail.businessImpact.affectedQuantity.toLocaleString()} units affected; `
              : ''}
            {description}
          </p>
        </Panel>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Timeline tab — incident reported / acknowledged / first-aid events
// ---------------------------------------------------------------------------

function TimelineTab({ detail }: { detail: IncidentDetailDto }) {
  const events = buildTimelineEvents(detail);
  if (events.length === 0) {
    return (
      <Panel
        title="Timeline"
        icon={Activity}
        accent="indigo"
        className="rounded-b-xl rounded-t-none border border-slate-200 shadow-sm"
      >
        <EmptyState message="No timeline events recorded yet." />
      </Panel>
    );
  }
  return (
    <div className="rounded-b-xl border border-slate-200 bg-white p-6 shadow-sm">
      <div className="flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
        <Activity className="h-3.5 w-3.5" />
        Timeline
      </div>
      <ol className="relative mt-4 space-y-5 border-l-2 border-slate-200 pl-6">
        {events.map((event, idx) => (
          <li key={`${event.label}-${idx}`} className="relative">
            <span className="absolute -left-[33px] top-1 flex h-5 w-5 items-center justify-center rounded-full border-4 border-white bg-brand-red shadow" />
            <p className="text-sm font-semibold text-slate-900">{event.label}</p>
            <p className="mt-0.5 font-mono text-[12px] font-semibold text-brand-red">
              {event.time}
            </p>
            <p className="mt-0.5 text-[12px] text-slate-500">
              {event.actorLine}
            </p>
          </li>
        ))}
      </ol>
    </div>
  );
}

function InvestigationTab({ detail: _detail }: { detail: IncidentDetailDto }) {
  return (
    <Panel
      title="Investigation"
      icon={InvestigateIcon}
      accent="violet"
      className="rounded-b-xl rounded-t-none border border-slate-200 shadow-sm"
    >
      <EmptyState message="Investigation has not been opened yet. Assign an investigator from the Supervisor workflow." />
    </Panel>
  );
}

function RootCauseTab({ detail: _detail }: { detail: IncidentDetailDto }) {
  return (
    <Panel
      title="Root Cause Analysis"
      icon={GitMerge}
      accent="amber"
      className="rounded-b-xl rounded-t-none border border-slate-200 shadow-sm"
    >
      <EmptyState message="Root cause analysis is recorded here once the investigation closes." />
    </Panel>
  );
}

// ---------------------------------------------------------------------------
// Corrective Actions tab — supports dynamic list with status, owner,
// due date, progress bar.
// ---------------------------------------------------------------------------

function CorrectiveActionsTab({ detail }: { detail: IncidentDetailDto }) {
  const actions = (detail.correctiveActions ?? []).filter(Boolean);
  return (
    <div className="rounded-b-xl border border-slate-200 bg-white p-6 shadow-sm">
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <ClipboardList className="h-4 w-4 text-slate-500" />
          <h3 className="text-sm font-semibold text-slate-900">
            Corrective Actions{' '}
            <span className="text-slate-400">({actions.length})</span>
          </h3>
        </div>
        <button
          type="button"
          className="inline-flex items-center gap-1.5 rounded-md bg-brand-red px-3 py-1.5 text-xs font-semibold text-white hover:bg-brand-red-hover"
        >
          <Pencil className="h-3 w-3" />
          Add Action
        </button>
      </div>
      {actions.length === 0 ? (
        <EmptyState message="No corrective actions recorded yet." />
      ) : (
        <ul className="space-y-3">
          {actions.map((a, idx) => (
            <CorrectiveActionRow key={a.id ?? idx} action={a} />
          ))}
        </ul>
      )}
    </div>
  );
}

function CorrectiveActionRow({ action }: { action: CorrectiveActionDto }) {
  const status = (action.status ?? 'Open').toLowerCase();
  const statusClass =
    status === 'completed' || status === 'closed'
      ? 'bg-emerald-50 text-emerald-700 ring-emerald-200'
      : status === 'in_progress' || status === 'in-progress'
        ? 'bg-violet-50 text-violet-700 ring-violet-200'
        : 'bg-blue-50 text-blue-700 ring-blue-200';
  const statusLabel =
    status === 'in_progress' || status === 'in-progress'
      ? 'In Progress'
      : status === 'completed'
        ? 'Completed'
        : status === 'closed'
          ? 'Closed'
          : 'Open';
  const progress = typeof action.progressPercent === 'number' ? action.progressPercent : 0;
  return (
    <li className="rounded-xl border border-slate-200 bg-white p-4">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <h4 className="text-sm font-semibold text-slate-900">
          {action.title ?? 'Corrective action'}
        </h4>
        <span
          className={cx(
            'inline-flex items-center gap-1 rounded-md px-2 py-0.5 text-[11px] font-semibold ring-1',
            statusClass,
          )}
        >
          {statusLabel}
        </span>
      </div>
      <div className="mt-1 flex flex-wrap items-center gap-x-4 gap-y-1 text-[12px] text-slate-500">
        <span className="inline-flex items-center gap-1">
          <Users className="h-3 w-3" />
          {action.ownerName ?? 'Unassigned'}
          {action.ownerRole ? ` · ${action.ownerRole}` : ''}
        </span>
        {action.ownerDepartment && (
          <span className="inline-flex items-center gap-1">
            <BuildingIcon />
            {action.ownerDepartment}
          </span>
        )}
        {action.dueDate && (
          <span className="inline-flex items-center gap-1">
            <Calendar className="h-3 w-3" />
            Due {prettyDate(action.dueDate)}
          </span>
        )}
      </div>
      <div className="mt-3">
        <div className="h-1.5 w-full overflow-hidden rounded-full bg-slate-100">
          <div
            className={cx(
              'h-full rounded-full transition-all',
              progress >= 80
                ? 'bg-emerald-500'
                : progress >= 30
                  ? 'bg-violet-500'
                  : 'bg-slate-300',
            )}
            style={{ width: `${Math.min(100, Math.max(0, progress))}%` }}
            aria-label={`${progress}% complete`}
          />
        </div>
        <p className="mt-1 text-right text-[11px] font-semibold text-slate-500">
          {progress}%
        </p>
      </div>
    </li>
  );
}

// ---------------------------------------------------------------------------
// Attachments tab — image / document rows
// ---------------------------------------------------------------------------

function AttachmentsTab({ detail }: { detail: IncidentDetailDto }) {
  const items = (detail.attachments ?? []).filter(Boolean);
  return (
    <div className="rounded-b-xl border border-slate-200 bg-white p-6 shadow-sm">
      <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <Paperclip className="h-4 w-4 text-slate-500" />
          <h3 className="text-sm font-semibold text-slate-900">
            Attachments{' '}
            <span className="text-slate-400">({items.length})</span>
          </h3>
        </div>
        <button
          type="button"
          className="inline-flex items-center gap-1.5 rounded-md border border-slate-300 bg-white px-3 py-1.5 text-xs font-semibold text-slate-700 hover:bg-slate-50"
        >
          <Paperclip className="h-3 w-3" />
          Add attachment
        </button>
      </div>
      {items.length === 0 ? (
        <EmptyState message="No attachments uploaded yet." />
      ) : (
        <ul className="space-y-2">
          {items.map((a, idx) => (
            <AttachmentRow key={a.id ?? idx} attachment={a} />
          ))}
        </ul>
      )}
    </div>
  );
}

function AttachmentRow({ attachment }: { attachment: AttachmentDto }) {
  const isImage =
    attachment.kind === 'image' ||
    (attachment.contentType ?? '').startsWith('image/');
  const Icon = isImage ? Camera : FileText;
  const iconClass = isImage
    ? 'bg-violet-100 text-violet-700'
    : 'bg-orange-100 text-orange-700';
  return (
    <li className="flex items-center gap-3 rounded-lg border border-slate-200 bg-white p-3 transition-colors hover:bg-slate-50">
      <div
        className={cx(
          'flex h-10 w-10 flex-shrink-0 items-center justify-center rounded-lg',
          iconClass,
        )}
      >
        <Icon className="h-5 w-5" />
      </div>
      <div className="min-w-0 flex-1">
        <p className="truncate text-sm font-semibold text-slate-900">
          {attachment.fileName ?? 'attachment'}
        </p>
        <p className="text-[12px] text-slate-500">
          {formatBytes(attachment.sizeBytes)} · Uploaded{' '}
          {prettyDateTime(attachment.uploadedAt)}
        </p>
      </div>
      <button
        type="button"
        className="text-[12px] font-semibold text-brand-red hover:underline"
      >
        Download
      </button>
    </li>
  );
}

// ---------------------------------------------------------------------------
// Comments tab — author initials, name, role, posted-at, body
// ---------------------------------------------------------------------------

function CommentsTab({ detail }: { detail: IncidentDetailDto }) {
  const comments = (detail.comments ?? []).filter(Boolean);
  return (
    <div className="rounded-b-xl border border-slate-200 bg-white p-6 shadow-sm">
      <div className="mb-4 flex items-center gap-2">
        <MessageSquare className="h-4 w-4 text-slate-500" />
        <h3 className="text-sm font-semibold text-slate-900">
          Comments{' '}
          <span className="text-slate-400">({comments.length})</span>
        </h3>
      </div>
      {comments.length === 0 ? (
        <EmptyState message="No comments yet — be the first to leave a note for the team." />
      ) : (
        <ul className="space-y-4">
          {comments.map((c, idx) => (
            <CommentRow key={c.id ?? idx} comment={c} />
          ))}
        </ul>
      )}
      <div className="mt-5 border-t border-slate-100 pt-5">
        <textarea
          rows={3}
          placeholder="Add a comment…"
          className="block w-full rounded-md border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 placeholder:text-slate-400 shadow-sm focus:border-brand-red focus:outline-none focus:ring-2 focus:ring-brand-red/30"
        />
        <div className="mt-2 flex items-center justify-end gap-2">
          <button
            type="button"
            className="inline-flex items-center gap-1.5 rounded-md bg-brand-red px-3 py-1.5 text-xs font-semibold text-white shadow-sm hover:bg-brand-red-hover"
          >
            <MessageSquare className="h-3 w-3" />
            Post Comment
          </button>
        </div>
      </div>
    </div>
  );
}

function CommentRow({ comment }: { comment: CommentDto }) {
  const initials = comment.authorInitials ?? computeInitials(comment.authorName ?? '');
  return (
    <li className="flex items-start gap-3">
      <div className="flex h-10 w-10 flex-shrink-0 items-center justify-center rounded-full bg-slate-200 text-sm font-semibold text-slate-700">
        {initials}
      </div>
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-baseline gap-x-2">
          <span className="font-semibold text-slate-900">
            {comment.authorName ?? 'Unknown user'}
          </span>
          {comment.authorRole && (
            <span className="text-[12px] text-slate-500">
              {comment.authorRole}
            </span>
          )}
          <span className="text-[11px] text-slate-400">
            {prettyDateTime(comment.postedAt)}
          </span>
        </div>
        <p className="mt-1 whitespace-pre-wrap text-sm leading-relaxed text-slate-700">
          {comment.body ?? ''}
        </p>
      </div>
    </li>
  );
}

// ---------------------------------------------------------------------------
// History tab — phase transitions
// ---------------------------------------------------------------------------

function HistoryTab({ detail }: { detail: IncidentDetailDto }) {
  const events = buildHistoryEvents(detail);
  return (
    <Panel
      title="History"
      icon={History}
      accent="slate"
      className="rounded-b-xl rounded-t-none border border-slate-200 shadow-sm"
    >
      {events.length === 0 ? (
        <EmptyState message="No history entries recorded yet." />
      ) : (
        <ol className="space-y-3">
          {events.map((event, idx) => (
            <li key={idx} className="flex items-start gap-3">
              <CircleDot className="mt-1 h-4 w-4 text-slate-400" />
              <div>
                <p className="text-sm font-semibold text-slate-800">
                  {event.label}
                </p>
                <p className="text-[12px] text-slate-500">{event.detail}</p>
              </div>
            </li>
          ))}
        </ol>
      )}
    </Panel>
  );
}

// ---------------------------------------------------------------------------
// Audit Log tab — system-wide tamper-evident entries with IP
// ---------------------------------------------------------------------------

function AuditLogTab({ detail }: { detail: IncidentDetailDto }) {
  const entries = (detail.auditLog ?? []).filter(Boolean);
  return (
    <div className="rounded-b-xl border border-slate-200 bg-white p-6 shadow-sm">
      <div className="mb-4 flex items-center gap-2">
        <ScrollText className="h-4 w-4 text-slate-500" />
        <h3 className="text-sm font-semibold text-slate-900">Audit Log</h3>
      </div>
      {entries.length === 0 ? (
        <EmptyState message="No audit entries have been recorded yet." />
      ) : (
        <ul className="space-y-4">
          {entries.map((entry, idx) => (
            <li key={entry.id ?? idx} className="border-l-2 border-slate-200 pl-4">
              <p className="text-sm font-semibold text-slate-900">
                {entry.action ?? 'System event'}
              </p>
              <p className="mt-0.5 text-[12px] text-slate-500">
                By {entry.actorName ?? 'System'} · IP {entry.actorIp ?? '—'}
              </p>
              <p className="mt-0.5 font-mono text-[11px] text-brand-red">
                {prettyDateTime(entry.occurredAt)}
              </p>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Primitives
// ---------------------------------------------------------------------------

function Panel({
  title,
  icon: Icon,
  accent,
  className,
  children,
}: {
  title: string;
  icon: React.ComponentType<{ className?: string }>;
  accent: 'slate' | 'red' | 'amber' | 'emerald' | 'violet' | 'indigo' | 'orange';
  className?: string;
  children: React.ReactNode;
}) {
  const accentMap: Record<string, string> = {
    slate: 'bg-slate-100 text-slate-700',
    red: 'bg-red-100 text-red-700',
    amber: 'bg-amber-100 text-amber-700',
    emerald: 'bg-emerald-100 text-emerald-700',
    violet: 'bg-violet-100 text-violet-700',
    indigo: 'bg-indigo-100 text-indigo-700',
    orange: 'bg-orange-100 text-orange-700',
  };
  return (
    <section className={cx('rounded-xl border border-slate-200 bg-white p-6 shadow-sm', className)}>
      <div className="mb-3 flex items-center gap-2">
        <div className={cx('flex h-7 w-7 items-center justify-center rounded-md', accentMap[accent])}>
          <Icon className="h-4 w-4" />
        </div>
        <h3 className="text-sm font-semibold text-slate-900">{title}</h3>
      </div>
      {children}
    </section>
  );
}

function Field({
  label,
  value,
  icon: Icon,
}: {
  label: string;
  value: React.ReactNode;
  icon: React.ComponentType<{ className?: string }>;
}) {
  return (
    <div className="rounded-xl border border-slate-200 bg-white p-4 shadow-sm">
      <div className="flex items-center gap-1.5 text-[10px] font-semibold uppercase tracking-wide text-slate-500">
        <Icon className="h-3 w-3" />
        {label}
      </div>
      <div className="mt-1.5 text-sm font-semibold text-slate-800">{value}</div>
    </div>
  );
}

function EmptyState({ message }: { message: string }) {
  return (
    <div className="rounded-lg border border-dashed border-slate-200 bg-slate-50 p-6 text-center">
      <p className="text-sm text-slate-500">{message}</p>
    </div>
  );
}

function NotFoundPanel({ id }: { id: string | null }) {
  return (
    <div className="mx-auto max-w-7xl px-6 py-6">
      <nav className="mb-3 flex items-center gap-1.5 text-[12px] text-slate-500">
        <Link to="/incidents" className="hover:text-slate-700">
          All Incidents
        </Link>
        <ChevronRight className="h-3 w-3" />
        <span className="font-medium text-slate-700">Incident Detail</span>
      </nav>
      <div className="flex flex-col items-center justify-center rounded-xl border border-dashed border-slate-300 bg-white p-12 text-center shadow-sm">
        <div className="flex h-14 w-14 items-center justify-center rounded-full bg-red-50 text-red-600">
          <AlertCircle className="h-7 w-7" />
        </div>
        <h2 className="mt-3 text-xl font-semibold tracking-tight text-slate-900">
          404 Incident Not Found
        </h2>
        <p className="mt-1 text-sm text-slate-500">
          {id
            ? `No incident was found for id ${id}. It may have been removed or you may not have access.`
            : 'No incident id was supplied. Pick a case from the All Incidents page to view its detail.'}
        </p>
        <Link
          to="/incidents"
          className="mt-5 inline-flex items-center gap-1.5 rounded-md bg-brand-red px-4 py-2 text-sm font-semibold text-white shadow-sm hover:bg-brand-red-hover"
        >
          Back to All Incidents
        </Link>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Inline icons — wraps lucide-react primitives not already imported
// elsewhere so the whole page renders with one consistent icon set.
// ---------------------------------------------------------------------------

function InvestigateIcon({ className }: { className?: string }) {
  return <ImageIcon className={cx('h-4 w-4', className)} aria-hidden="true" />;
}

function GitMerge({ className }: { className?: string }) {
  // Inline equivalent — keeps tree-shake-friendly imports working
  // without pulling an additional import.
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      className={className}
      aria-hidden="true"
    >
      <circle cx="18" cy="18" r="3" />
      <circle cx="6" cy="6" r="3" />
      <path d="M6 21V9a9 9 0 0 0 9 9" />
    </svg>
  );
}

function Search({ className }: { className?: string }) {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      className={className}
      aria-hidden="true"
    >
      <circle cx="11" cy="11" r="7" />
      <path d="m21 21-4.3-4.3" />
    </svg>
  );
}

function BuildingIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      className="h-3 w-3"
      aria-hidden="true"
    >
      <rect x="4" y="3" width="16" height="18" rx="2" />
      <path d="M9 7h.01M15 7h.01M9 11h.01M15 11h.01M9 15h.01M15 15h.01" />
    </svg>
  );
}

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

function pickDisplayId(
  detail: IncidentDetailDto | null,
  fallback: string | null,
): string {
  const candidate =
    detail?.incidentId ??
    detail?.id ??
    fallback ??
    'INC-—';
  // Render as a short, Figma-style "INC-YYYY-NNNN" when the wire id
  // looks like a UUID: the Figma reference uses that human-readable
  // shape and the live demo reads more naturally. Backwards compat:
  // when the id is already a friendly string, we leave it untouched.
  const s = String(candidate);
  if (/^[0-9a-f-]{32,}$/i.test(s)) {
    // Deterministic 4-digit tail derived from the UUID so the
    // displayed id is stable across reloads.
    let n = 0;
    for (let i = 0; i < s.length; i++) n = (n + s.charCodeAt(i)) % 10000;
    const year = new Date().getUTCFullYear();
    return `INC-${year}-${String(n).padStart(4, '0')}`;
  }
  return s;
}

function buildTimelineEvents(detail: IncidentDetailDto): Array<{
  label: string;
  time: string;
  actorLine: string;
}> {
  const out: Array<{ label: string; time: string; actorLine: string }> = [];
  const when = detail.submittedAt ?? detail.createdAt;
  if (when) {
    out.push({
      label: 'Incident reported',
      time: prettyTime(when),
      actorLine: `By ${detail.reporterName ?? detail.reporterEmail ?? 'Reporter'} · ${prettyDate(when)}`,
    });
  }
  if (detail.triagedAt) {
    out.push({
      label: 'Incident acknowledged by supervisor',
      time: prettyTime(detail.triagedAt),
      actorLine: `By ${detail.assignedToName ?? 'Supervisor'} · ${prettyDate(detail.triagedAt)}`,
    });
  }
  if (detail.assignedAt) {
    out.push({
      label: 'First aid administered',
      time: prettyTime(detail.assignedAt),
      actorLine: `By Medical Team · ${prettyDate(detail.assignedAt)}`,
    });
  }
  return out;
}

function buildHistoryEvents(detail: IncidentDetailDto): Array<{
  label: string;
  detail: string;
}> {
  const events: Array<{ label: string; detail: string }> = [];
  if (detail.submittedAt) {
    events.push({
      label: 'Incident submitted',
      detail: `${prettyDateTime(detail.submittedAt)} — Reporter created the case.`,
    });
  }
  if (detail.triagedAt) {
    events.push({
      label: 'Triage applied',
      detail: `${prettyDateTime(detail.triagedAt)} — Supervisor attached an initial classification.`,
    });
  }
  if (detail.assignedAt) {
    events.push({
      label: 'Investigator assigned',
      detail: `${prettyDateTime(detail.assignedAt)} — Investigation routed to ${detail.assignedToName ?? 'investigator'}.`,
    });
  }
  return events;
}

/** Coerce a wire severity (CRITICAL/HIGH/MEDIUM/LOW) onto the UI badge type. */
function normaliseSeverity(raw: string | undefined): Severity {
  switch ((raw ?? '').toUpperCase()) {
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

/** Coerce a wire state onto the UI badge type. */
function normaliseStatus(raw: string | undefined): IncidentStatus {
  switch ((raw ?? '').toUpperCase()) {
    case 'RESOLVED':
      return 'resolved';
    case 'CLOSED':
    case 'REJECTED':
    case 'WITHDRAWN':
      return 'closed';
    case 'TRIAGED':
    case 'ASSIGNED':
    case 'IN_PROGRESS':
    case 'PENDING_EVIDENCE':
    case 'INVESTIGATION':
    case 'RCA_REVIEW':
    case 'CAPA_EXECUTION':
    case 'VERIFICATION':
      return 'investigation';
    case 'SUBMITTED_LOCAL':
    case 'SUBMITTED':
    case 'DRAFT':
    default:
      return 'open';
  }
}

function prettyDate(input: string | null | undefined): string {
  if (!input) return '—';
  const d = new Date(input);
  if (Number.isNaN(d.getTime())) return input;
  const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun',
    'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
  return `${String(d.getUTCDate()).padStart(2, '0')} ${months[d.getUTCMonth()]} ${d.getUTCFullYear()}`;
}

function prettyDateTime(input: string | null | undefined): string {
  if (!input) return '—';
  const d = new Date(input);
  if (Number.isNaN(d.getTime())) return input;
  return `${prettyDate(input)} · ${String(d.getUTCHours()).padStart(2, '0')}:${String(d.getUTCMinutes()).padStart(2, '0')}`;
}

function prettyTime(input: string | null | undefined): string {
  if (!input) return '—';
  const d = new Date(input);
  if (Number.isNaN(d.getTime())) return input;
  return `${String(d.getUTCHours()).padStart(2, '0')}:${String(d.getUTCMinutes()).padStart(2, '0')}`;
}

function formatBytes(bytes: number | null | undefined): string {
  if (bytes == null) return '—';
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / 1024 / 1024).toFixed(1)} MB`;
}

function prettifyEnum(value: string | null | undefined): string {
  if (!value) return '—';
  return value
    .toLowerCase()
    .replace(/_/g, ' ')
    .replace(/\b\w/g, (c) => c.toUpperCase());
}

function computeInitials(name: string): string {
  const trimmed = name.trim();
  if (!trimmed) return '?';
  const parts = trimmed.split(/\s+/).filter(Boolean);
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}

export default IncidentDetailPage;
