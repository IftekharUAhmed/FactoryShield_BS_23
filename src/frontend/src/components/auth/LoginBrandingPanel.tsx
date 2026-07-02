import { ShieldCheck } from 'lucide-react';
import { APP_NAME, LOGIN_STATS } from '../../lib/constants';

/**
 * LoginBrandingPanel
 *
 * Left (dark) half of the /login split-screen. Per spec §10 visual tone
 * (enterprise / governance) — uses the brand dark surface and a 3-item
 * stat row derived from §4 SLAs / §10 KPI Reference.
 */
export function LoginBrandingPanel() {
  return (
    <aside className="relative hidden h-full flex-col justify-between overflow-hidden bg-brand-dark p-12 text-white lg:flex lg:w-1/2">
      {/* decorative gradients */}
      <div className="pointer-events-none absolute -top-32 -right-32 h-96 w-96 rounded-full bg-red-600/20 blur-3xl" />
      <div className="pointer-events-none absolute bottom-0 -left-24 h-96 w-96 rounded-full bg-blue-600/10 blur-3xl" />

      {/* Brand */}
      <div className="relative z-10 flex items-center gap-3">
        <div className="flex h-10 w-10 items-center justify-center rounded-xl bg-brand-red shadow-lg shadow-brand-red/30">
          <ShieldCheck className="h-5 w-5" strokeWidth={2.4} />
        </div>
        <div className="leading-tight">
          <p className="text-base font-semibold tracking-wide">{APP_NAME}</p>
          <p className="text-xs text-slate-400">Universal Factory Incident Management</p>
        </div>
      </div>

      {/* Headline */}
      <div className="relative z-10 max-w-md">
        <p className="mb-3 text-xs font-semibold uppercase tracking-[0.2em] text-red-400">
          Operational Governance, Auditable
        </p>
        <h1 className="text-4xl font-semibold leading-tight text-white sm:text-5xl">
          Protect Your Factory.
          <br />
          <span className="text-red-400">Prevent Every Incident.</span>
        </h1>
        <p className="mt-5 max-w-sm text-sm leading-relaxed text-slate-300">
          Monitor SLAs, root-cause analyses, corrective actions, and approvals
          across every line, plant, and audit-ready evidence trail.
        </p>
      </div>

      {/* Stat row — maps to §4 SLAs / §10 KPIs */}
      <div className="relative z-10 grid grid-cols-3 gap-4 border-t border-white/10 pt-6">
        {LOGIN_STATS.map((stat) => (
          <div key={stat.label}>
            <p className="text-2xl font-semibold text-white">{stat.value}</p>
            <p className="mt-1 text-xs font-medium text-slate-200">{stat.label}</p>
            <p className="mt-0.5 text-[11px] text-slate-400">{stat.hint}</p>
          </div>
        ))}
      </div>
    </aside>
  );
}
