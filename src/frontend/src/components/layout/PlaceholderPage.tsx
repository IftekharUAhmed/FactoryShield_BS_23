import type { ReactNode } from 'react';
import { Construction } from 'lucide-react';

interface PlaceholderPageProps {
  title: string;
  description: string;
  specRef: string;
  children?: ReactNode;
}

/**
 * PlaceholderPage
 *
 * Reusable route placeholder. Used for every nav item that isn't yet
 * implemented in Phase 1. Each page cites the spec section it will fulfil
 * so it's clear which part of the spec drives the future implementation.
 */
export function PlaceholderPage({ title, description, specRef, children }: PlaceholderPageProps) {
  return (
    <div className="mx-auto max-w-5xl px-6 py-10">
      <div className="rounded-2xl border border-dashed border-slate-300 bg-white p-8">
        <div className="mb-4 flex items-center gap-3">
          <span className="inline-flex h-10 w-10 items-center justify-center rounded-lg bg-amber-50 text-amber-600">
            <Construction className="h-5 w-5" />
          </span>
          <div>
            <h1 className="text-xl font-semibold text-slate-900">{title}</h1>
            <p className="text-xs font-medium uppercase tracking-wide text-slate-400">
              {specRef}
            </p>
          </div>
        </div>
        <p className="max-w-2xl text-sm leading-relaxed text-slate-600">{description}</p>
        {children && <div className="mt-6">{children}</div>}
      </div>
    </div>
  );
}
