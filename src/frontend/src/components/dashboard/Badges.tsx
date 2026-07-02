import { cx } from '../../lib/utils';

/**
 * Reusable badge micro-components for the dashboard widgets.
 *
 * Universal Factory standard: the badge family is intentionally generic
 * (severity / status / priority / live) so the same primitives can be
 * reused by any factory tenant. Industry-specific terms (Sewing,
 * Assembly, etc.) are injected via data — never baked into styling.
 */

// ---------------------------------------------------------------------------
// SeverityBadge — High / Critical / Medium (and the inverse "Low" for safety)
// ---------------------------------------------------------------------------

export type Severity = 'critical' | 'high' | 'medium' | 'low';

const SEVERITY_CLASSES: Record<Severity, string> = {
  critical: 'bg-red-50 text-red-700 ring-1 ring-red-200',
  high: 'bg-orange-50 text-orange-700 ring-1 ring-orange-200',
  medium: 'bg-amber-50 text-amber-700 ring-1 ring-amber-200',
  low: 'bg-emerald-50 text-emerald-700 ring-1 ring-emerald-200',
};

const SEVERITY_LABEL: Record<Severity, string> = {
  critical: 'Critical',
  high: 'High',
  medium: 'Medium',
  low: 'Low',
};

export function SeverityBadge({
  severity,
  className,
}: {
  severity: Severity;
  className?: string;
}) {
  return (
    <span
      className={cx(
        'inline-flex items-center rounded-md px-2 py-0.5 text-[11px] font-semibold capitalize',
        SEVERITY_CLASSES[severity],
        className
      )}
    >
      {SEVERITY_LABEL[severity]}
    </span>
  );
}

// ---------------------------------------------------------------------------
// StatusBadge — Open / In Progress / Investigation (and a few more)
// ---------------------------------------------------------------------------

export type IncidentStatus =
  | 'open'
  | 'in_progress'
  | 'investigation'
  | 'closed'
  | 'resolved';

const STATUS_CLASSES: Record<IncidentStatus, string> = {
  open: 'bg-blue-50 text-blue-700 ring-1 ring-blue-200',
  in_progress: 'bg-violet-50 text-violet-700 ring-1 ring-violet-200',
  investigation: 'bg-indigo-50 text-indigo-700 ring-1 ring-indigo-200',
  closed: 'bg-slate-100 text-slate-600 ring-1 ring-slate-200',
  resolved: 'bg-emerald-50 text-emerald-700 ring-1 ring-emerald-200',
};

const STATUS_LABEL: Record<IncidentStatus, string> = {
  open: 'Open',
  in_progress: 'In Progress',
  investigation: 'Investigation',
  closed: 'Closed',
  resolved: 'Resolved',
};

export function StatusBadge({
  status,
  className,
}: {
  status: IncidentStatus;
  className?: string;
}) {
  return (
    <span
      className={cx(
        'inline-flex items-center rounded-md px-2 py-0.5 text-[11px] font-semibold',
        STATUS_CLASSES[status],
        className
      )}
    >
      {STATUS_LABEL[status]}
    </span>
  );
}

// ---------------------------------------------------------------------------
// PriorityBadge — Urgent / High / Normal / Low
// ---------------------------------------------------------------------------

export type Priority = 'urgent' | 'high' | 'normal' | 'low';

const PRIORITY_CLASSES: Record<Priority, string> = {
  urgent: 'bg-red-600 text-white',
  high: 'bg-orange-500 text-white',
  normal: 'bg-slate-500 text-white',
  low: 'bg-slate-300 text-slate-700',
};

const PRIORITY_LABEL: Record<Priority, string> = {
  urgent: 'Urgent',
  high: 'High',
  normal: 'Normal',
  low: 'Low',
};

export function PriorityBadge({
  priority,
  className,
}: {
  priority: Priority;
  className?: string;
}) {
  return (
    <span
      className={cx(
        'inline-flex items-center rounded-md px-2 py-0.5 text-[11px] font-semibold uppercase tracking-wide',
        PRIORITY_CLASSES[priority],
        className
      )}
    >
      {PRIORITY_LABEL[priority]}
    </span>
  );
}

// ---------------------------------------------------------------------------
// LiveBadge — animated pulse dot + label, used for "live" data signals
// ---------------------------------------------------------------------------

export function LiveBadge({ className }: { className?: string }) {
  return (
    <span
      className={cx(
        'inline-flex items-center gap-1.5 rounded-full bg-emerald-50 px-2 py-0.5 text-[11px] font-semibold text-emerald-700 ring-1 ring-emerald-200',
        className
      )}
    >
      <span className="relative flex h-2 w-2">
        <span className="absolute inline-flex h-full w-full animate-ping rounded-full bg-emerald-400 opacity-75" />
        <span className="relative inline-flex h-2 w-2 rounded-full bg-emerald-500" />
      </span>
      Live
    </span>
  );
}