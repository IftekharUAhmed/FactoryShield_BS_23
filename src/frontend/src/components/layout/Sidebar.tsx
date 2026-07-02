import { useState } from 'react';
import { NavLink, useLocation } from 'react-router-dom';
import {
  AlertTriangle,
  BarChart3,
  Bell,
  Building2,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  ChevronsUpDown,
  GitBranch,
  GitMerge,
  LayoutDashboard,
  Search,
  Settings,
  ShieldCheck,
  Users,
  Wrench,
  LogOut,
} from 'lucide-react';
import { MOCK_USER, NOTIFICATION_BADGES, SIDEBAR_NAV, type NavLeaf, type NavSubLeaf } from '../../lib/constants';
import { cx } from '../../lib/utils';

const ICONS: Record<string, React.ComponentType<{ className?: string }>> = {
  LayoutDashboard,
  AlertTriangle,
  Search,
  GitMerge,
  Wrench,
  ChevronUp,
  CheckCircle2,
  BarChart3,
  Bell,
  Building2,
  Users,
  GitBranch,
  Settings,
};

/**
 * Sidebar — persistent left navigation for the FactoryShell portal.
 *
 * Structure (spec §1.3 personas + §10 dashboard views):
 *   OVERVIEW              → Dashboard
 *   INCIDENT MANAGEMENT   → Incidents (collapsible host), Investigation,
 *                           Root Cause Analysis, Corrective Actions (badge),
 *                           Escalation, Approvals (badge)
 *   REPORTING             → Analytics, Notifications
 *   SYSTEM                → Administration, User Roles, Workflow Config,
 *                           Settings
 *   BOTTOM                → User profile block
 */
export function Sidebar() {
  return (
    <aside className="flex h-screen w-64 flex-shrink-0 flex-col border-r border-white/5 bg-brand-sidebar text-slate-200">
      {/* Logo */}
      <div className="flex items-center gap-3 px-5 py-5 border-b border-white/5">
        <div className="flex h-9 w-9 items-center justify-center rounded-lg bg-brand-red shadow-md shadow-brand-red/30">
          <ShieldCheck className="h-5 w-5 text-white" strokeWidth={2.4} />
        </div>
        <div className="leading-tight">
          <p className="text-sm font-semibold text-white tracking-wide">FactoryShield</p>
          <p className="text-[10px] uppercase tracking-[0.18em] text-slate-400">
            Governance Portal
          </p>
        </div>
      </div>

      {/* Nav */}
      <nav className="flex-1 overflow-y-auto px-3 py-4">
        {SIDEBAR_NAV.map((section) => (
          <NavGroup key={section.label} section={section} />
        ))}
      </nav>

      {/* Bottom: User profile only (SYSTEM nav already contains Admin) */}
      <div className="border-t border-white/5 px-3 py-3">
        <UserProfile />
      </div>
    </aside>
  );
}

function NavGroup({ section }: { section: (typeof SIDEBAR_NAV)[number] }) {
  return (
    <div className="mb-5">
      <p className="px-3 pb-2 text-[10px] font-semibold uppercase tracking-[0.18em] text-slate-500">
        {section.label}
      </p>
      <ul className="space-y-1">
        {section.items.map((item) => (
          <NavItemRow key={item.path} item={item} />
        ))}
      </ul>
    </div>
  );
}

function badgeFor(item: NavLeaf): number | undefined {
  if (item.badgeKey === 'correctiveActions') return NOTIFICATION_BADGES.correctiveActions;
  if (item.badgeKey === 'approvals') return NOTIFICATION_BADGES.approvals;
  return undefined;
}

/**
 * NavItemRow
 *
 * The first item of the INCIDENT MANAGEMENT section — "Incidents" — is a
 * collapsible host whose children are sourced from the navigation
 * config (see `NavLeaf.children` in constants.ts). The sidebar reads
 * the child list rather than hard-coding the labels so the source of
 * truth stays in constants.ts. Other items render straight `<NavLink>`
 * rows.
 */
function NavItemRow({ item }: { item: NavLeaf }) {
  // Any leaf that declares `children` is collapsible in the sidebar.
  if (item.children && item.children.length > 0) {
    return <CollapsibleNav item={item} />;
  }

  const Icon = ICONS[item.icon] ?? AlertTriangle;
  const badge = badgeFor(item);

  return (
    <li>
      <NavLink
        to={item.path}
        className={({ isActive }) =>
          cx(
            'flex items-center gap-3 rounded-lg px-3 py-2 text-sm transition-colors',
            isActive
              ? 'bg-brand-sidebar-active text-white'
              : 'text-slate-300 hover:bg-brand-sidebar-active hover:text-white'
          )
        }
      >
        <Icon className="h-4 w-4 flex-shrink-0" />
        <span className="flex-1 truncate">{item.label}</span>
        {badge !== undefined && (
          <span className="inline-flex h-5 min-w-5 items-center justify-center rounded-full bg-brand-red px-1.5 text-[10px] font-semibold text-white">
            {badge}
          </span>
        )}
      </NavLink>
    </li>
  );
}

function CollapsibleNav({ item }: { item: NavLeaf }) {
  // Open by default when the current path lives under the host or any
  // of the declared children, so the active page is always visible.
  const hostActive = useActiveHost(item);
  const [open, setOpen] = useState<boolean>(hostActive);
  const Icon = ICONS[item.icon] ?? AlertTriangle;

  return (
    <li>
      <button
        type="button"
        onClick={() => setOpen((o) => !o)}
        className={cx(
          'flex w-full items-center gap-3 rounded-lg px-3 py-2 text-sm transition-colors',
          hostActive
            ? 'bg-brand-sidebar-active text-white'
            : 'text-slate-300 hover:bg-brand-sidebar-active hover:text-white',
          open && !hostActive && 'text-white'
        )}
      >
        <Icon className="h-4 w-4 flex-shrink-0" />
        <span className="flex-1 truncate text-left">{item.label}</span>
        {open ? (
          <ChevronUp className="h-4 w-4 text-slate-400" />
        ) : (
          <ChevronDown className="h-4 w-4 text-slate-400" />
        )}
      </button>
      {open && (
        <ul className="mt-1 space-y-0.5 pl-9">
          {item.children?.map((sub: NavSubLeaf, idx: number) => (
            <li key={sub.href}>
              <NavLink
                to={sub.href}
                end={idx === 0}
                className={({ isActive }) =>
                  cx(
                    'flex items-center gap-2 rounded-md px-2 py-1.5 text-xs transition-colors',
                    isActive
                      ? 'bg-brand-sidebar-active text-white'
                      : 'text-slate-400 hover:text-white'
                  )
                }
              >
                {idx === 0 ? (
                  <ChevronsUpDown className="h-3 w-3" />
                ) : (
                  <span className="h-1 w-1 rounded-full bg-slate-500" />
                )}
                <span>{sub.label}</span>
              </NavLink>
            </li>
          ))}
        </ul>
      )}
    </li>
  );
}

/**
 * useActiveHost — true when the current pathname lives under the
 * collapsible host's path or any of its declared children. Used to
 * auto-expand the host so a Reporter visiting /incidents/new still sees
 * the active "Report Incident" leaf highlighted.
 */
function useActiveHost(item: NavLeaf): boolean {
  const { pathname } = useLocation();
  if (pathname === item.path) return true;
  if (pathname.startsWith(`${item.path}/`)) return true;
  if (item.children?.some((c) => pathname === c.href || pathname.startsWith(`${c.href}/`))) {
    return true;
  }
  return false;
}

function UserProfile() {
  return (
    <div className="mt-3 flex items-center gap-3 rounded-lg bg-brand-sidebar-active px-3 py-2.5">
      <div className="flex h-9 w-9 items-center justify-center rounded-full bg-brand-red text-sm font-semibold text-white">
        {MOCK_USER.initials}
      </div>
      <div className="min-w-0 flex-1 leading-tight">
        <p className="truncate text-sm font-medium text-white">{MOCK_USER.name}</p>
        <p className="truncate text-[11px] text-slate-400">{MOCK_USER.role}</p>
      </div>
      <button
        type="button"
        title="Sign out"
        className="rounded p-1.5 text-slate-400 transition-colors hover:bg-white/5 hover:text-white"
      >
        <LogOut className="h-4 w-4" />
      </button>
    </div>
  );
}
