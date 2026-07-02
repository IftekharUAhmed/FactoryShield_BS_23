import { ArrowDownRight, ArrowUpRight, Minus } from 'lucide-react';
import { cx } from '../../lib/utils';

/**
 * KpiCard — micro-component used in the 8-card top KPI grid.
 *
 * Universal Factory standard: the card is purely a numeric tile with a
 * delta indicator. All domain-specific copy (e.g. "Sewing", "Assembly")
 * is supplied by the caller through the `title` prop.
 */

export type KpiDeltaTone = 'positive' | 'negative' | 'neutral';

export interface KpiCardProps {
  title: string;
  value: string;
  /**
   * The numeric delta string to display under the value, e.g.
   * "+12%", "-0.8h", "+2", "-1". Pass an empty string or `null` to
   * hide the delta entirely (used by "Incidents Today").
   */
  delta?: string | null;
  /**
   * Tone of the delta:
   *   - 'positive' → green (good news, e.g. fewer incidents)
   *   - 'negative' → red   (bad news, e.g. more incidents)
   *   - 'neutral'  → slate (no judgement, e.g. baseline counter)
   */
  tone?: KpiDeltaTone;
}

const TONE_CLASSES: Record<KpiDeltaTone, { text: string; bg: string }> = {
  positive: { text: 'text-emerald-700', bg: 'bg-emerald-50' },
  negative: { text: 'text-red-700', bg: 'bg-red-50' },
  neutral: { text: 'text-slate-600', bg: 'bg-slate-100' },
};

function DeltaIcon({ tone }: { tone: KpiDeltaTone }) {
  if (tone === 'positive') return <ArrowDownRight className="h-3.5 w-3.5" />;
  if (tone === 'negative') return <ArrowUpRight className="h-3.5 w-3.5" />;
  return <Minus className="h-3.5 w-3.5" />;
}

export function KpiCard({
  title,
  value,
  delta,
  tone = 'neutral',
}: KpiCardProps) {
  const showDelta = delta !== undefined && delta !== null && delta !== '';
  const palette = TONE_CLASSES[tone];

  return (
    <div className="rounded-xl border border-slate-200 bg-white p-5 shadow-sm transition-shadow hover:shadow-md">
      <p className="mb-2 text-xs font-medium uppercase tracking-wide text-slate-500">
        {title}
      </p>
      <p className="text-3xl font-semibold tracking-tight text-slate-900">
        {value}
      </p>
      {showDelta ? (
        <div className="mt-2 flex items-center gap-1.5">
          <span
            className={cx(
              'inline-flex items-center gap-1 rounded-md px-1.5 py-0.5 text-[11px] font-semibold',
              palette.bg,
              palette.text
            )}
          >
            <DeltaIcon tone={tone} />
            {delta}
          </span>
          <span className="text-[11px] text-slate-400">vs. last week</span>
        </div>
      ) : (
        <p className="mt-2 text-[11px] text-slate-400">Updated just now</p>
      )}
    </div>
  );
}