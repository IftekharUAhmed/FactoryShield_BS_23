import { cx } from '../../lib/utils';
import {
  SeverityBadge,
  type Severity,
} from './Badges';
import {
  StatusBadge,
  type IncidentStatus,
} from './Badges';
import {
  PriorityBadge,
  type Priority,
} from './Badges';

/**
 * Reusable List Item micro-components for the dashboard widget lists.
 *
 * Universal Factory standard: every prop is intentionally generic so any
 * tenant can plug in industry-specific IDs / department names / titles
 * without touching this file.
 */

// ---------------------------------------------------------------------------
// RecentIncidentItem — used by the "Recent Incidents" list
// ---------------------------------------------------------------------------

export interface RecentIncidentItemData {
  id: string;            // e.g. INC-2026-0892
  severity: Severity;
  title: string;
  department: string;    // generic term e.g. "Assembly" — caller provides
  date: string;          // pre-formatted display string
  reporter: string;
  status: IncidentStatus;
}

export function RecentIncidentItem({ item }: { item: RecentIncidentItemData }) {
  return (
    <li className="group flex items-start gap-4 border-b border-slate-100 px-5 py-4 transition-colors last:border-b-0 hover:bg-slate-50">
      <div className="min-w-0 flex-1">
        <div className="mb-1.5 flex flex-wrap items-center gap-2">
          <span className="text-xs font-semibold tracking-wide text-slate-500">
            {item.id}
          </span>
          <SeverityBadge severity={item.severity} />
        </div>
        <p className="truncate text-sm font-medium text-slate-900">
          {item.title}
        </p>
        <p className="mt-0.5 truncate text-[12px] text-slate-500">
          {item.department} · {item.date} · Reported by {item.reporter}
        </p>
      </div>
      <div className="flex-shrink-0 pt-0.5">
        <StatusBadge status={item.status} />
      </div>
    </li>
  );
}

// ---------------------------------------------------------------------------
// PendingApprovalItem — used by the "Pending Approvals" list
// ---------------------------------------------------------------------------

export interface PendingApprovalItemData {
  id: string;            // e.g. INC-2026-0891
  priority: Priority;
  title: string;         // e.g. "Close Investigation", "CAPA Verification"
  requestedBy: string;   // pre-formatted "Requested by X"
  onApprove?: () => void;
  onReview?: () => void;
}

export function PendingApprovalItem({
  item,
  onApprove,
  onReview,
}: {
  item: PendingApprovalItemData;
  onApprove?: () => void;
  onReview?: () => void;
}) {
  return (
    <li className="border-b border-slate-100 px-5 py-4 last:border-b-0">
      <div className="mb-1.5 flex flex-wrap items-center gap-2">
        <span className="text-xs font-semibold tracking-wide text-slate-500">
          {item.id}
        </span>
        <PriorityBadge priority={item.priority} />
      </div>
      <p className="text-sm font-medium text-slate-900">{item.title}</p>
      <p className="mt-0.5 text-[12px] text-slate-500">{item.requestedBy}</p>
      <div className="mt-3 flex items-center gap-2">
        <button
          type="button"
          onClick={onApprove}
          className={cx(
            'inline-flex items-center justify-center rounded-md px-3 py-1.5 text-xs font-semibold',
            'bg-emerald-600 text-white shadow-sm transition-colors',
            'hover:bg-emerald-700 focus:outline-none focus:ring-2 focus:ring-emerald-500/40'
          )}
        >
          Approve
        </button>
        <button
          type="button"
          onClick={onReview}
          className={cx(
            'inline-flex items-center justify-center rounded-md px-3 py-1.5 text-xs font-semibold',
            'border border-slate-300 bg-white text-slate-700 transition-colors',
            'hover:bg-slate-50 focus:outline-none focus:ring-2 focus:ring-slate-300/60'
          )}
        >
          Review
        </button>
      </div>
    </li>
  );
}