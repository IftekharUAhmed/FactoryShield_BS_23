import { Bell, Search } from 'lucide-react';
import { MOCK_USER } from '../../lib/constants';

/**
 * TopNav — persistent header for the dashboard shell.
 *  - Global search (case ID, reporter, SKU, etc.)
 *  - Notification icon with badge
 *  - User profile (Name + Role)
 *
 * Spec context:
 *  - Notifications map to §13 Notification Strategy + §10.3 Supervisor
 *    Dashboard ("Reassignment requests pending my approval", etc.).
 */
export function TopNav() {
  return (
    <header className="sticky top-0 z-20 flex h-16 flex-shrink-0 items-center gap-4 border-b border-slate-200 bg-white px-6">
      {/* Search */}
      <div className="relative max-w-xl flex-1">
        <Search className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-slate-400" />
        <input
          type="search"
          placeholder="Search cases, reporters, RCA docs, CAPA tasks…"
          className="w-full rounded-lg border border-slate-200 bg-slate-50 py-2 pl-9 pr-3 text-sm text-slate-700 placeholder:text-slate-400 transition-colors focus:border-brand-red focus:bg-white focus:outline-none focus:ring-2 focus:ring-brand-red/15"
        />
      </div>

      <div className="flex flex-1 items-center justify-end gap-3">
        {/* Notifications */}
        <button
          type="button"
          aria-label="Notifications"
          className="relative rounded-lg p-2 text-slate-500 transition-colors hover:bg-slate-100 hover:text-slate-700"
        >
          <Bell className="h-5 w-5" />
          <span className="absolute right-1.5 top-1.5 inline-flex h-4 min-w-4 items-center justify-center rounded-full bg-brand-red px-1 text-[10px] font-semibold text-white">
            8
          </span>
        </button>

        {/* User Profile */}
        <div className="flex items-center gap-3 border-l border-slate-200 pl-3">
          <div className="text-right leading-tight">
            <p className="text-sm font-semibold text-slate-900">{MOCK_USER.name}</p>
            <p className="text-[11px] text-slate-500">{MOCK_USER.role}</p>
          </div>
          <div className="flex h-9 w-9 items-center justify-center rounded-full bg-brand-red text-sm font-semibold text-white">
            {MOCK_USER.initials}
          </div>
        </div>
      </div>
    </header>
  );
}
