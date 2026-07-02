import { useMemo, useState } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import {
  AlertCircle,
  Calendar,
  CheckCircle2,
  ChevronLeft,
  ChevronRight,
  FileText,
  Image as ImageIcon,
  Info,
  ListChecks,
  Loader2,
  Lock,
  MapPin,
  Paperclip,
  Sparkles,
  Upload,
  User,
} from 'lucide-react';
import { cx } from '../../lib/utils';
import {
  createIncident,
  mapCategoryToWire,
  mapDepartmentToWire,
  type CreateIncidentPayload,
  type IncidentCategoryWire,
  type SeverityWire,
} from '../../lib/incidentsService';
import { ApiError, getAuthToken } from '../../lib/api';

/**
 * ReportIncidentPage
 *
 * Phase 2 — full 8-step Reporter submission flow:
 *
 *   1. General Info       — Incident Type / Category / Sub-Category /
 *                           Factory / Line
 *   2. Reporter           — Employee + Anonymous toggle
 *   3. Details            — Title (shortDescription) / Description /
 *                           Impact
 *   4. Location           — Notes + Floor Map placeholder
 *   5. Severity           — Low / Medium / High / Critical (wire enum:
 *                           LOW / MEDIUM / HIGH) + Priority (UI-only)
 *   6. Attachments        — Drag-and-drop placeholder (no upload yet)
 *   7. AI Summary         — Placeholder generate + mock output
 *   8. Review             — Summary of steps 1-5 + Submit
 *
 * Universal Factory posture: the UI copy uses tenant-neutral terms
 * ("Assembly", "Sewing") and a small mapping layer translates each
 * value onto the canonical Universal Factory wire vocabulary before
 * the POST /v1/incidents call (api-contracts-incident.md §4.2).
 */

interface StepDef {
  key: string;
  label: string;
  icon: React.ComponentType<{ className?: string }>;
}

const STEPS: StepDef[] = [
  { key: 'general',     label: 'General Info',  icon: Info },
  { key: 'reporter',    label: 'Reporter',      icon: User },
  { key: 'details',     label: 'Details',       icon: FileText },
  { key: 'location',    label: 'Location',      icon: MapPin },
  { key: 'severity',    label: 'Severity',      icon: AlertCircle },
  { key: 'attachments', label: 'Attachments',   icon: Paperclip },
  { key: 'ai-summary',  label: 'AI Summary',    icon: Sparkles },
  { key: 'review',      label: 'Review',        icon: ListChecks },
];

// ---------------------------------------------------------------------------
// Option lists — UI uses tenant-neutral labels; the mapper in
// `incidentsService.ts` translates them to the canonical enums.
// ---------------------------------------------------------------------------

const INCIDENT_TYPES = [
  'Injury',
  'Near Miss',
  'Property Damage',
  'Environmental',
  'Fire / Smoke',
  'Chemical / Odor',
  'Vehicle / Forklift',
  'PPE Violation',
  'Equipment Malfunction',
  'Slip / Trip / Fall',
  'Other',
];

const CATEGORY_OPTIONS: { ui: string; wire: IncidentCategoryWire }[] = [
  { ui: 'Safety',           wire: 'SAFETY' },
  { ui: 'Quality',          wire: 'QUALITY' },
  { ui: 'Maintenance',      wire: 'MAINTENANCE' },
  { ui: 'Environmental',    wire: 'ENVIRONMENT' },
  { ui: 'Security',         wire: 'SECURITY' },
  { ui: 'Grievance',        wire: 'GRIEVANCE' },
  { ui: 'Suggestion',       wire: 'SUGGESTION' },
  { ui: 'Other',            wire: 'OTHER' },
];

const SUB_CATEGORY_OPTIONS = [
  'Personal Injury',
  'Machine Guarding',
  'Lockout / Tagout',
  'Confined Space',
  'Working at Height',
  'Hot Work',
  'Chemical Exposure',
  'Manual Handling',
];

const FACTORY_OPTIONS = ['Site A', 'Site B', 'Site C'];
const LINE_OPTIONS = [
  'Assembly Line 1',
  'Assembly Line 2',
  'Production Line 3',
  'Production Line 4',
  'Machine ID — CNC-01',
  'Machine ID — Press-04',
];

/**
 * Default facility UUID used by the demo submission. The test-token
 * mints a synthetic `tenant_id` of 11111111-1111-1111-1111-111111111111;
 * we mirror that as the placeholder facility id so the wire shape is
 * non-empty. Operators are encouraged to swap this for the real
 * facility id once the facilities lookup endpoint is available.
 */
const DEFAULT_FACILITY_ID = '11111111-1111-1111-1111-111111111111';

const SEVERITY_LEVELS: { ui: 'Low' | 'Medium' | 'High' | 'Critical'; wire: SeverityWire | null }[] = [
  { ui: 'Low',      wire: 'LOW' },
  { ui: 'Medium',   wire: 'MEDIUM' },
  { ui: 'High',     wire: 'HIGH' },
  // The wire Severity enum only supports LOW/MEDIUM/HIGH; the UI's
  // "Critical" tier collapses onto HIGH on submit per the spec cheat
  // sheet. The mapper sets wire='HIGH' so the triager can re-categorise.
  { ui: 'Critical', wire: 'HIGH' },
];

type Priority = 'urgent' | 'high' | 'normal' | 'low';
const PRIORITY_LEVELS: Priority[] = ['urgent', 'high', 'normal', 'low'];

// ---------------------------------------------------------------------------
// Component state shape — single bag so the Next/Previous navigation
// can read & write without prop-drilling.
// ---------------------------------------------------------------------------

interface DraftState {
  // Step 1 — General Info
  incidentType: string;
  categoryUi: string;          // e.g. "Safety"
  subCategory: string;
  factory: string;
  line: string;
  // Step 2 — Reporter
  employeeName: string;
  employeeId: string;
  department: string;
  anonymous: boolean;
  // Step 3 — Details
  title: string;
  description: string;
  impact: string;
  // Step 4 — Location
  locationNotes: string;
  // Step 5 — Severity
  severityUi: 'Low' | 'Medium' | 'High' | 'Critical' | '';
  priority: Priority;
  // Step 6 — Attachments (placeholder only)
  attachmentNames: string[];
  // Step 7 — AI Summary (placeholder only)
  aiSummary: string | null;
}

const INITIAL_DRAFT: DraftState = {
  incidentType: '',
  categoryUi: '',
  subCategory: '',
  factory: '',
  line: '',
  employeeName: '',
  employeeId: '',
  department: '',
  anonymous: false,
  title: '',
  description: '',
  impact: '',
  locationNotes: '',
  severityUi: '',
  priority: 'normal',
  attachmentNames: [],
  aiSummary: null,
};

// ---------------------------------------------------------------------------
// Mock AI summary text — replaced when the real /ai-summary endpoint
// lands (per spec §9.8.4).
// ---------------------------------------------------------------------------

function generateMockAiSummary(draft: DraftState): string {
  const sev = draft.severityUi || 'Unrated';
  const cat = draft.categoryUi || 'Uncategorised';
  const where = [draft.factory, draft.line].filter(Boolean).join(' / ') || 'unspecified location';
  return (
    `Incident of type "${draft.incidentType || 'Unknown'}" (category ${cat}) ` +
    `reported at ${where}. Severity is rated ${sev}. ` +
    `${draft.description ? 'Reporter noted: ' + draft.description.slice(0, 240) : 'No description was provided.'} ` +
    `${draft.impact ? 'Business impact: ' + draft.impact : 'Business impact was not quantified.'} ` +
    'Recommended next step: route to SUPERVISOR for triage within the SLA window.'
  );
}

// ---------------------------------------------------------------------------
// Page component
// ---------------------------------------------------------------------------

export function ReportIncidentPage() {
  const navigate = useNavigate();
  const [activeStepIndex, setActiveStepIndex] = useState(0);
  const [draft, setDraft] = useState<DraftState>(INITIAL_DRAFT);
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [submitSuccessId, setSubmitSuccessId] = useState<string | null>(null);
  // Per-step "attempted to advance" flag — used to surface red error
  // text under required fields only AFTER the user has tried to move
  // forward. Without this gate, fields would flash red on first
  // render and the page would look hostile on load.
  const [attemptedAdvance, setAttemptedAdvance] = useState(false);

  const activeStep = STEPS[activeStepIndex];
  const isFirst = activeStepIndex === 0;
  const isLast = activeStepIndex === STEPS.length - 1;

  // ────────────────────────────────────────────────────────────────
  //  STRICT per-step readiness.
  // ────────────────────────────────────────────────────────────────
  //
  //  The contract:
  //    Step 1 (General Info)  — Incident Type, Category, AND Factory
  //                             MUST be selected. Sub-Category and
  //                             Line are optional.
  //    Step 3 (Details)       — Title AND Description MUST not be
  //                             empty. Impact is optional.
  //    Step 5 (Severity)      — Severity MUST be selected. Priority
  //                             is local-only and optional.
  //
  //  Any other step has no blocking requirements — optional
  //  content (location notes, attachments) is allowed to advance
  //  with empty values. Required-but-missing fields produce an
  //  entry in `stepErrors` so the UI can show red helper text
  //  underneath the offending control.
  // ────────────────────────────────────────────────────────────────
  const stepErrors = useMemo<string[]>(() => {
    switch (activeStep.key) {
      case 'general':
        if (!draft.incidentType) return ['Incident Type is required.'];
        if (!draft.categoryUi) return ['Category is required.'];
        if (!draft.factory) return ['Factory / Site is required.'];
        return [];
      case 'reporter':
        if (
          !draft.anonymous &&
          (draft.employeeName.trim() === '' || draft.employeeId.trim() === '')
        ) {
          return ['Provide employee name + ID, or enable anonymous reporting.'];
        }
        return [];
      case 'details':
        if (!draft.title.trim()) return ['Title is required.'];
        if (!draft.description.trim()) return ['Description is required.'];
        return [];
      case 'severity':
        if (!draft.severityUi) return ['Severity is required.'];
        return [];
      default:
        return [];
    }
  }, [activeStep.key, draft]);

  const canAdvance = stepErrors.length === 0;

  // ---------------------------------------------------------------------
  // Navigation
  // ---------------------------------------------------------------------

  const goToStep = (index: number) => {
    if (index < 0 || index >= STEPS.length) return;
    setActiveStepIndex(index);
    // Reset the per-step "attempted to advance" flag so the user
    // doesn't see lingering red errors on a freshly-entered step.
    setAttemptedAdvance(false);
  };

  const handleNext = () => {
    // Mark that the user has TRIED to advance — this flips the
    // visible error text on for any required field they left empty.
    if (!attemptedAdvance) setAttemptedAdvance(true);
    if (stepErrors.length > 0) return;
    setActiveStepIndex((i) => Math.min(STEPS.length - 1, i + 1));
    setAttemptedAdvance(false);
  };

  const handlePrev = () => {
    setActiveStepIndex((i) => Math.max(0, i - 1));
    setAttemptedAdvance(false);
  };

  // ---------------------------------------------------------------------
  // Submission — wires Step 1-5 payload to POST /v1/incidents.
  // ---------------------------------------------------------------------

  /**
   * Read the validation-error map from a 4xx problem-details body.
   * The backend returns RFC 7807 with an `errors` field in one of
   * two shapes — both are now flattened into the same per-field
   * list so the red banner can surface them directly:
   *
   *   1. ValidationProblemDetails dictionary (model-binding 422):
   *        { fieldName: ["error1", "error2"] }
   *
   *   2. GlobalExceptionMiddleware array (FluentValidation 422):
   *        [{ field, code, message }, ...]
   *
   * Returns `null` when the body has no validation payload so the
   * banner can fall back to `detail` / `title` / generic message.
   */
  const flattenValidationErrors = (
    body: unknown,
  ): { field: string; message: string }[] | null => {
    if (!body || typeof body !== 'object') return null;
    const errors = (body as { errors?: unknown }).errors;
    const out: { field: string; message: string }[] = [];

    if (errors && typeof errors === 'object' && !Array.isArray(errors)) {
      // Shape #1: dictionary.
      for (const [field, messages] of Object.entries(
        errors as Record<string, unknown>,
      )) {
        if (Array.isArray(messages)) {
          for (const m of messages) {
            if (typeof m === 'string' && m.length > 0) {
              out.push({ field, message: m });
            }
          }
        } else if (typeof messages === 'string' && messages.length > 0) {
          out.push({ field, message: messages });
        }
      }
    } else if (Array.isArray(errors)) {
      // Shape #2: array of { field, code, message }.
      for (const e of errors) {
        if (e && typeof e === 'object') {
          const item = e as { field?: unknown; message?: unknown };
          const field =
            typeof item.field === 'string' && item.field.length > 0
              ? item.field
              : '(unknown field)';
          const message =
            typeof item.message === 'string' && item.message.length > 0
              ? item.message
              : 'Validation failed.';
          out.push({ field, message });
        }
      }
    }

    return out.length > 0 ? out : null;
  };

  const handleSubmit = async () => {
    if (submitting) return;
    setSubmitting(true);
    setSubmitError(null);

    const categoryWire =
      mapCategoryToWire(draft.categoryUi) as IncidentCategoryWire;

    const severityLevel =
      SEVERITY_LEVELS.find((s) => s.ui === draft.severityUi) ?? null;
    const severityWire: SeverityWire = severityLevel?.wire ?? 'MEDIUM';

    const nowIso = new Date().toISOString();

    const payload: CreateIncidentPayload = {
      category: categoryWire,
      severity: severityWire,
      shortDescription: draft.title.trim(),
      longDescription: [draft.description, draft.impact && `Impact: ${draft.impact}`]
        .filter(Boolean)
        .join('\n\n') || undefined,
      location: {
        facilityId: DEFAULT_FACILITY_ID,
        department: mapDepartmentToWire(draft.department || draft.line),
        locationText:
          [draft.factory, draft.line, draft.locationNotes]
            .filter(Boolean)
            .join(' · ') || undefined,
      },
      governance: {
        reporterMode: 'LOGIN',
        deviceTimestamp: nowIso,
        localEventTime: nowIso,
        preferredLanguage: 'en',
      },
      confidentiality: {
        reportingMode: draft.anonymous ? 'ANONYMOUS_GUEST' : 'NORMAL',
        reporterVisibility: draft.anonymous ? 'HIDDEN' : 'VISIBLE',
        followUpAllowed: !draft.anonymous,
      },
    };

    try {
      const response = await createIncident(payload);
      try {
        localStorage.setItem('lastIncidentId', response.incidentId);
      } catch {
        // localStorage is best-effort; ignore quota / private-mode errors.
      }
      setSubmitSuccessId(response.incidentId);
      // Brief celebration then redirect to the list page.
      setTimeout(() => {
        navigate('/incidents');
      }, 800);
    } catch (err) {
      if (err instanceof ApiError && err.status === 401) {
        setSubmitError('Your session has expired. Please sign in again.');
      } else if (err instanceof ApiError) {
        const fieldErrors = flattenValidationErrors(err.body);
        const problemBody = err.body as
          | {
              title?: string;
              detail?: string;
            }
          | null;
        if (fieldErrors) {
          // Render every failing field as its own row so the user
          // sees the exact mapping the backend rejected. We keep
          // the body message as the banner lead-in for context.
          const lead =
            problemBody?.detail ??
            problemBody?.title ??
            (typeof err.message === 'string' && err.message
              ? err.message
              : 'please review the form and retry.');
          const formatted =
            `Server returned HTTP ${err.status} — ${lead}\n\n` +
            fieldErrors
              .map((fe) => `• ${fe.field}: ${fe.message}`)
              .join('\n');
          setSubmitError(formatted);
        } else {
          const detail =
            problemBody?.detail ??
            problemBody?.title ??
            (typeof err.message === 'string' && err.message
              ? err.message
              : 'please review the form and retry.');
          setSubmitError(`Server returned HTTP ${err.status} — ${detail}`);
        }
      } else if (err instanceof Error) {
        setSubmitError(err.message);
      } else {
        setSubmitError('Submission failed for an unknown reason.');
      }
    } finally {
      setSubmitting(false);
    }
  };

  // ---------------------------------------------------------------------
  // Render
  // ---------------------------------------------------------------------

  const isAuthenticated = getAuthToken() !== null;

  return (
    <div className="mx-auto max-w-7xl px-6 py-6">
      {/* Page header */}
      <header className="mb-6">
        <div className="flex items-center gap-2 text-[12px] text-slate-500">
          <Link to="/incidents" className="hover:text-slate-700">
            All Incidents
          </Link>
          <ChevronRight className="h-3 w-3" />
          <span className="font-medium text-slate-700">Report Incident</span>
        </div>
        <div className="mt-2 flex flex-wrap items-end justify-between gap-3">
          <div>
            <h1 className="text-2xl font-semibold tracking-tight text-slate-900">
              Report Incident
            </h1>
            <p className="mt-1 text-sm text-slate-500">
              Capture the case details across 8 structured steps. Submit
              from Step 8 to send to the backend.
            </p>
          </div>
          <span className="inline-flex items-center gap-2 rounded-md bg-slate-100 px-2.5 py-1 text-[11px] font-semibold text-slate-600">
            <span className="font-mono text-brand-red">{activeStepIndex + 1}</span> of {STEPS.length}
          </span>
        </div>
      </header>

      {/* Auth guard */}
      {!isAuthenticated && (
        <div
          role="alert"
          className="mb-4 flex items-start gap-3 rounded-xl border border-amber-200 bg-amber-50 p-4 text-sm text-amber-800"
        >
          <Lock className="mt-0.5 h-5 w-5 flex-shrink-0" />
          <div className="flex-1">
            <p className="font-semibold">Sign in required</p>
            <p className="mt-0.5">
              You need a Reporter session to submit incidents.{' '}
              <Link to="/login" className="font-semibold underline">
                Sign in
              </Link>
              .
            </p>
          </div>
        </div>
      )}

      {/* Submission error banner — surface server errors live so
          a 4xx/5xx never fails silently. Visible from any step. */}
      {submitError && (
        <div
          role="alert"
          className="mb-4 flex items-start gap-3 rounded-xl border-2 border-red-300 bg-red-50 p-4 text-sm text-red-800 shadow-sm"
        >
          <AlertCircle className="mt-0.5 h-5 w-5 flex-shrink-0 text-red-600" />
          <div className="flex-1">
            <p className="font-semibold text-red-900">Submission failed</p>
            <pre className="mt-1 whitespace-pre-wrap break-words font-sans text-[13px] leading-relaxed text-red-800">
              {submitError}
            </pre>
            <p className="mt-2 text-[11px] text-red-700">
              The form data has been preserved — fix the listed fields and click
              <span className="mx-1 font-semibold">Submit Incident</span>
              again from Step 8.
            </p>
          </div>
          <button
            type="button"
            onClick={() => setSubmitError(null)}
            className="rounded p-1 text-red-500 hover:bg-red-100 hover:text-red-700"
            aria-label="Dismiss error"
            title="Dismiss"
          >
            ✕
          </button>
        </div>
      )}

      {/* Top horizontal stepper — replaces the previous left-side vertical
          step list. The stepper is rendered in its own band directly above
          the main form content, matching standard wizard form patterns. */}
      <HorizontalStepper
        steps={STEPS}
        activeIndex={activeStepIndex}
        onSelect={goToStep}
      />

      {/* Per-step validation banner. Only rendered AFTER the user has
          clicked Next once — gates the red error UI so the page doesn't
          flash red on first render. Lists every required field the user
          has left empty for the current step. */}
      {attemptedAdvance && stepErrors.length > 0 && (
        <div
          role="alert"
          aria-live="polite"
          className="mt-4 flex items-start gap-3 rounded-xl border-2 border-red-300 bg-red-50 p-4 text-sm text-red-800 shadow-sm"
        >
          <AlertCircle className="mt-0.5 h-5 w-5 flex-shrink-0 text-red-600" />
          <div className="flex-1">
            <p className="font-semibold text-red-900">
              Please fix the following before continuing:
            </p>
            <ul className="mt-1 list-disc space-y-0.5 pl-5 text-[13px] leading-relaxed text-red-800">
              {stepErrors.map((msg) => (
                <li key={msg}>{msg}</li>
              ))}
            </ul>
          </div>
        </div>
      )}

      {/* Main form area */}
      <section className="mt-6 rounded-xl border border-slate-200 bg-white shadow-sm">
        {/* Form section header */}
        <div className="flex items-center justify-between border-b border-slate-100 px-6 py-4">
          <div>
            <h2 className="text-base font-semibold text-slate-900">
              {activeStep.label}
            </h2>
            <p className="mt-0.5 text-[12px] text-slate-500">
              {STEP_DESCRIPTIONS[activeStep.key]}
            </p>
          </div>
          <div className="hidden items-center gap-2 text-[11px] text-slate-400 sm:flex">
            <CheckCircle2 className="h-3.5 w-3.5 text-emerald-500" />
            <span>Auto-saves to draft</span>
          </div>
        </div>

        <form
          className="space-y-6 px-6 py-6"
          onSubmit={(e) => e.preventDefault()}
        >
          {/* Step content */}
          {activeStep.key === 'general' && (
            <GeneralStep
              draft={draft}
              setDraft={setDraft}
              attemptedAdvance={attemptedAdvance}
            />
          )}
          {activeStep.key === 'reporter' && (
            <ReporterStep
              draft={draft}
              setDraft={setDraft}
              attemptedAdvance={attemptedAdvance}
            />
          )}
          {activeStep.key === 'details' && (
            <DetailsStep
              draft={draft}
              setDraft={setDraft}
              attemptedAdvance={attemptedAdvance}
            />
          )}
          {activeStep.key === 'location' && (
            <LocationStep draft={draft} setDraft={setDraft} />
          )}
          {activeStep.key === 'severity' && (
            <SeverityStep
              draft={draft}
              setDraft={setDraft}
              attemptedAdvance={attemptedAdvance}
            />
          )}
          {activeStep.key === 'attachments' && (
            <AttachmentsStep draft={draft} setDraft={setDraft} />
          )}
          {activeStep.key === 'ai-summary' && (
            <AiSummaryStep draft={draft} setDraft={setDraft} />
          )}
          {activeStep.key === 'review' && (
            <ReviewStep draft={draft} submitError={submitError} successId={submitSuccessId} />
          )}

          {/* Footer navigation — Previous / Next drive the horizontal
              stepper, matching the standard wizard form pattern. */}
          <div className="flex items-center justify-between border-t border-slate-100 pt-5">
            <button
              type="button"
              onClick={handlePrev}
              disabled={isFirst}
              className="inline-flex items-center gap-1 text-sm font-semibold text-slate-600 transition-colors hover:text-slate-900 disabled:cursor-not-allowed disabled:opacity-40"
            >
              <ChevronLeft className="h-4 w-4" />
              Previous
            </button>
            <div className="flex items-center gap-2">
              <Link
                to="/incidents"
                className="inline-flex items-center gap-1 text-sm font-semibold text-slate-500 hover:text-slate-700"
              >
                Cancel
              </Link>
              {isLast ? (
                <button
                  type="button"
                  onClick={handleSubmit}
                  disabled={submitting || !isAuthenticated || submitSuccessId !== null}
                  className="inline-flex items-center gap-2 rounded-md bg-brand-red px-4 py-2 text-sm font-semibold text-white shadow-sm transition-colors hover:bg-brand-red-hover focus:outline-none focus:ring-2 focus:ring-brand-red/40 disabled:cursor-not-allowed disabled:opacity-70"
                >
                  {submitting ? (
                    <>
                      <Loader2 className="h-4 w-4 animate-spin" />
                      Submitting…
                    </>
                  ) : submitSuccessId ? (
                    <>
                      <CheckCircle2 className="h-4 w-4" />
                      Submitted
                    </>
                  ) : (
                    <>
                      <CheckCircle2 className="h-4 w-4" />
                      Submit Incident
                    </>
                  )}
                </button>
              ) : (
                <button
                  type="button"
                  onClick={handleNext}
                  disabled={!canAdvance}
                  className="inline-flex items-center gap-2 rounded-md bg-brand-red px-4 py-2 text-sm font-semibold text-white shadow-sm transition-colors hover:bg-brand-red-hover focus:outline-none focus:ring-2 focus:ring-brand-red/40 disabled:cursor-not-allowed disabled:opacity-60"
                >
                  Save &amp; Continue
                  <ChevronRight className="h-4 w-4" />
                </button>
              )}
            </div>
          </div>
        </form>
      </section>
    </div>
  );
}

// ---------------------------------------------------------------------------
// HorizontalStepper — top horizontal step indicator for the 8-step wizard.
//
// Replaces the older left-side vertical step list. The previous/next
// buttons in the footer drive this same `activeIndex` so the visual and
// the navigation stay in lockstep.
// ---------------------------------------------------------------------------

function HorizontalStepper({
  steps,
  activeIndex,
  onSelect,
}: {
  steps: StepDef[];
  activeIndex: number;
  onSelect: (index: number) => void;
}) {
  return (
    <nav
      aria-label="Form progress"
      className="overflow-x-auto rounded-xl border border-slate-200 bg-white p-4 shadow-sm"
    >
      <ol className="flex min-w-max items-center justify-between gap-2">
        {steps.map((step, index) => {
          const isActive = index === activeIndex;
          const isComplete = index < activeIndex;
          const Icon = step.icon;
          return (
            <li key={step.key} className="flex flex-1 items-center">
              <button
                type="button"
                onClick={() => onSelect(index)}
                className={cx(
                  'group flex w-full flex-col items-center gap-1.5 rounded-md px-2 py-1.5 text-center transition-colors',
                  'hover:bg-slate-50 focus:outline-none focus:ring-2 focus:ring-brand-red/30',
                )}
                aria-current={isActive ? 'step' : undefined}
              >
                <span
                  className={cx(
                    'inline-flex h-8 w-8 items-center justify-center rounded-full text-[12px] font-semibold transition-colors',
                    isActive
                      ? 'bg-brand-red text-white shadow-sm shadow-brand-red/30'
                      : isComplete
                        ? 'bg-emerald-500 text-white'
                        : 'bg-slate-100 text-slate-500',
                  )}
                >
                  {isComplete ? (
                    <CheckCircle2 className="h-4 w-4" />
                  ) : (
                    <Icon className="h-4 w-4" />
                  )}
                </span>
                <span
                  className={cx(
                    'whitespace-nowrap text-[11px] font-medium transition-colors',
                    isActive
                      ? 'text-slate-900'
                      : isComplete
                        ? 'text-emerald-700'
                        : 'text-slate-500',
                  )}
                >
                  <span className="font-mono text-[10px]">{index + 1}.</span>{' '}
                  {step.label}
                </span>
              </button>
              {index < steps.length - 1 && (
                <span
                  aria-hidden="true"
                  className={cx(
                    'mx-1 h-px flex-1 min-w-[16px] transition-colors',
                    index < activeIndex ? 'bg-emerald-400' : 'bg-slate-200',
                  )}
                />
              )}
            </li>
          );
        })}
      </ol>
    </nav>
  );
}

// ---------------------------------------------------------------------------
// Step descriptions — short helper text shown in the section header.
// ---------------------------------------------------------------------------

const STEP_DESCRIPTIONS: Record<string, string> = {
  general: 'Pick the incident classification and locate where it happened.',
  reporter: 'Identify the affected employee or mark as anonymous.',
  details: 'Capture the headline, description, and rough impact.',
  location: 'Pin the spot on the floor plan and add any freeform notes.',
  severity: 'Rate how serious the event is and set response priority.',
  attachments: 'Drop any photos, videos, or documents (UI placeholder).',
  'ai-summary': 'Generate an AI-assisted case brief before submission.',
  review: 'Sanity-check the captured fields and submit the case.',
};

// ---------------------------------------------------------------------------
// Step components — one small block per panel, all controlled.
// ---------------------------------------------------------------------------

function GeneralStep({
  draft,
  setDraft,
  attemptedAdvance,
}: {
  draft: DraftState;
  setDraft: React.Dispatch<React.SetStateAction<DraftState>>;
  attemptedAdvance: boolean;
}) {
  // Surface per-field red text only after the user has tried to
  // advance — pre-emptive flashing red on first render is hostile.
  const showErrors = attemptedAdvance;
  const incidentTypeError =
    showErrors && !draft.incidentType ? 'Required — pick an incident type.' : null;
  const categoryError =
    showErrors && !draft.categoryUi ? 'Required — pick a category.' : null;
  const factoryError =
    showErrors && !draft.factory ? 'Required — pick a factory / site.' : null;

  return (
    <>
      <fieldset>
        <legend className="mb-4 flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
          <Info className="h-3.5 w-3.5" />
          Incident Classification
        </legend>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
          <Field label="Incident Type" required error={incidentTypeError}>
            <select
              value={draft.incidentType}
              onChange={(e) => setDraft((d) => ({ ...d, incidentType: e.target.value }))}
              className={cx(selectCls, incidentTypeError && 'border-red-400 focus:border-red-500 focus:ring-red-200')}
            >
              <option value="">Select type…</option>
              {INCIDENT_TYPES.map((opt) => (
                <option key={opt} value={opt}>
                  {opt}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Category" required error={categoryError}>
            <select
              value={draft.categoryUi}
              onChange={(e) => setDraft((d) => ({ ...d, categoryUi: e.target.value }))}
              className={cx(selectCls, categoryError && 'border-red-400 focus:border-red-500 focus:ring-red-200')}
            >
              <option value="">Select category…</option>
              {CATEGORY_OPTIONS.map((opt) => (
                <option key={opt.ui} value={opt.ui}>
                  {opt.ui}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Sub-Category">
            <select
              value={draft.subCategory}
              onChange={(e) => setDraft((d) => ({ ...d, subCategory: e.target.value }))}
              className={selectCls}
            >
              <option value="">Select sub-category…</option>
              {SUB_CATEGORY_OPTIONS.map((opt) => (
                <option key={opt} value={opt}>
                  {opt}
                </option>
              ))}
            </select>
          </Field>
        </div>
      </fieldset>

      <fieldset>
        <legend className="mb-4 flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
          <MapPin className="h-3.5 w-3.5" />
          Facility &amp; Line
        </legend>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
          <Field label="Factory / Site" required error={factoryError}>
            <select
              value={draft.factory}
              onChange={(e) => setDraft((d) => ({ ...d, factory: e.target.value }))}
              className={cx(selectCls, factoryError && 'border-red-400 focus:border-red-500 focus:ring-red-200')}
            >
              <option value="">Select factory…</option>
              {FACTORY_OPTIONS.map((opt) => (
                <option key={opt} value={opt}>
                  {opt}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Line / Section / Machine">
            <select
              value={draft.line}
              onChange={(e) => setDraft((d) => ({ ...d, line: e.target.value }))}
              className={selectCls}
            >
              <option value="">Select line / machine…</option>
              {LINE_OPTIONS.map((opt) => (
                <option key={opt} value={opt}>
                  {opt}
                </option>
              ))}
            </select>
          </Field>
        </div>
      </fieldset>
    </>
  );
}

function ReporterStep({
  draft,
  setDraft,
  attemptedAdvance,
}: {
  draft: DraftState;
  setDraft: React.Dispatch<React.SetStateAction<DraftState>>;
  attemptedAdvance: boolean;
}) {
  const showErrors = attemptedAdvance;
  const nameError =
    showErrors && !draft.anonymous && !draft.employeeName.trim()
      ? 'Required when reporting on behalf of a known employee.'
      : null;
  const idError =
    showErrors && !draft.anonymous && !draft.employeeId.trim()
      ? 'Required when reporting on behalf of a known employee.'
      : null;

  return (
    <>
      <fieldset>
        <legend className="mb-4 flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
          <User className="h-3.5 w-3.5" />
          Employee Information
        </legend>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
          <Field label="Employee Name" error={nameError}>
            <input
              type="text"
              value={draft.employeeName}
              onChange={(e) => setDraft((d) => ({ ...d, employeeName: e.target.value }))}
              disabled={draft.anonymous}
              placeholder="Asma Bibi"
              className={cx(
                inputCls,
                draft.anonymous && 'cursor-not-allowed bg-slate-50',
                nameError && 'border-red-400 focus:border-red-500 focus:ring-red-200',
              )}
            />
          </Field>
          <Field label="Employee ID" error={idError}>
            <input
              type="text"
              value={draft.employeeId}
              onChange={(e) => setDraft((d) => ({ ...d, employeeId: e.target.value }))}
              disabled={draft.anonymous}
              placeholder="EMP-2042"
              className={cx(
                inputCls,
                draft.anonymous && 'cursor-not-allowed bg-slate-50',
                idError && 'border-red-400 focus:border-red-500 focus:ring-red-200',
              )}
            />
          </Field>
          <Field label="Department">
            <input
              type="text"
              value={draft.department}
              onChange={(e) => setDraft((d) => ({ ...d, department: e.target.value }))}
              placeholder="e.g. Assembly"
              className={inputCls}
            />
          </Field>
        </div>
      </fieldset>

      <label className="flex cursor-pointer select-none items-start gap-3 rounded-lg border border-slate-200 bg-slate-50 p-4">
        <input
          type="checkbox"
          checked={draft.anonymous}
          onChange={(e) => setDraft((d) => ({ ...d, anonymous: e.target.checked }))}
          className="mt-1 h-4 w-4 rounded border-slate-300 text-brand-red focus:ring-brand-red/30"
        />
        <div className="text-sm">
          <p className="font-semibold text-slate-800">Report anonymously</p>
          <p className="mt-0.5 text-slate-600">
            Hides your identity from back-office viewers. The case is still
            tracked end-to-end for governance but no name is attached (§9.2).
          </p>
        </div>
      </label>
    </>
  );
}

function DetailsStep({
  draft,
  setDraft,
  attemptedAdvance,
}: {
  draft: DraftState;
  setDraft: React.Dispatch<React.SetStateAction<DraftState>>;
  attemptedAdvance: boolean;
}) {
  const showErrors = attemptedAdvance;
  const titleError =
    showErrors && !draft.title.trim() ? 'Title is required.' : null;
  const descriptionError =
    showErrors && !draft.description.trim() ? 'Description is required.' : null;

  return (
    <>
      <Field
        label="Title"
        hint="Worker-facing headline (max 160 characters)"
        required
        error={titleError}
      >
        <input
          type="text"
          value={draft.title}
          maxLength={160}
          onChange={(e) => setDraft((d) => ({ ...d, title: e.target.value }))}
          placeholder="Short, clear summary of the event"
          className={cx(
            inputCls,
            titleError && 'border-red-400 focus:border-red-500 focus:ring-red-200',
          )}
        />
        <span className="mt-1 block text-right text-[11px] text-slate-400">
          {draft.title.length}/160
        </span>
      </Field>

      <Field
        label="Description"
        hint="What happened, in chronological order"
        required
        error={descriptionError}
      >
        <textarea
          rows={5}
          value={draft.description}
          onChange={(e) => setDraft((d) => ({ ...d, description: e.target.value }))}
          placeholder="Describe the sequence of events, who was involved, and any immediate actions taken…"
          className={cx(
            inputCls,
            'resize-y',
            descriptionError && 'border-red-400 focus:border-red-500 focus:ring-red-200',
          )}
        />
      </Field>

      <Field label="Business Impact" hint="Quantify loss / downtime where possible">
        <textarea
          rows={3}
          value={draft.impact}
          onChange={(e) => setDraft((d) => ({ ...d, impact: e.target.value }))}
          placeholder="e.g. 40 pcs at risk on PO-2026-00041; line 3 paused for 30 min…"
          className={cx(inputCls, 'resize-y')}
        />
      </Field>
    </>
  );
}

function LocationStep({
  draft,
  setDraft,
}: {
  draft: DraftState;
  setDraft: React.Dispatch<React.SetStateAction<DraftState>>;
}) {
  return (
    <>
      <Field label="Location Notes" hint="Free-form description of the spot on the floor">
        <textarea
          rows={4}
          value={draft.locationNotes}
          onChange={(e) => setDraft((d) => ({ ...d, locationNotes: e.target.value }))}
          placeholder="e.g. Station 12 of Assembly Line 1, near the CNC bay, ~5m east of the emergency exit…"
          className={cx(inputCls, 'resize-y')}
        />
      </Field>

      <div>
        <p className="mb-2 flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
          <MapPin className="h-3.5 w-3.5" />
          Floor Map
        </p>
        <div className="relative flex h-72 items-center justify-center overflow-hidden rounded-lg border-2 border-dashed border-slate-300 bg-gradient-to-br from-slate-50 to-slate-100">
          {/* Decorative SVG floor plan — purely visual placeholder. */}
          <svg
            viewBox="0 0 400 200"
            className="absolute inset-0 h-full w-full opacity-50"
            aria-hidden="true"
          >
            <rect x="20" y="20" width="360" height="160" fill="none" stroke="#94a3b8" strokeDasharray="4 4" />
            <line x1="140" y1="20" x2="140" y2="180" stroke="#94a3b8" strokeDasharray="4 4" />
            <line x1="260" y1="20" x2="260" y2="180" stroke="#94a3b8" strokeDasharray="4 4" />
            <line x1="20" y1="100" x2="380" y2="100" stroke="#94a3b8" strokeDasharray="4 4" />
            <circle cx="200" cy="100" r="6" fill="#dc2626" />
          </svg>
          <div className="relative text-center">
            <MapPin className="mx-auto h-6 w-6 text-brand-red" />
            <p className="mt-2 text-sm font-semibold text-slate-700">
              Floor map (placeholder)
            </p>
            <p className="mt-0.5 text-[12px] text-slate-500">
              Click anywhere on the plan to drop a pin — wiring this to a
              real facility map is in the next milestone.
            </p>
          </div>
        </div>
      </div>
    </>
  );
}

function SeverityStep({
  draft,
  setDraft,
  attemptedAdvance,
}: {
  draft: DraftState;
  setDraft: React.Dispatch<React.SetStateAction<DraftState>>;
  attemptedAdvance: boolean;
}) {
  const showErrors = attemptedAdvance;
  const severityError =
    showErrors && !draft.severityUi ? 'Severity is required.' : null;

  return (
    <>
      <fieldset>
        <legend
          className={cx(
            'mb-4 flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide',
            severityError ? 'text-red-700' : 'text-slate-500',
          )}
        >
          <AlertCircle className="h-3.5 w-3.5" />
          Severity
          <span className="text-brand-red">*</span>
        </legend>
        <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
          {SEVERITY_LEVELS.map((level) => {
            const selected = draft.severityUi === level.ui;
            return (
              <button
                key={level.ui}
                type="button"
                onClick={() => setDraft((d) => ({ ...d, severityUi: level.ui }))}
                className={cx(
                  'flex flex-col items-center gap-1 rounded-lg border px-3 py-3 text-sm font-semibold transition-colors',
                  selected
                    ? severitySelectedClass(level.ui)
                    : 'border-slate-200 bg-white text-slate-700 hover:bg-slate-50',
                )}
              >
                <span>{level.ui}</span>
                <span className="text-[10px] font-medium text-slate-500">
                  {level.wire ? `Wire: ${level.wire}` : 'Unsorted'}
                </span>
              </button>
            );
          })}
        </div>
        {severityError ? (
          <p
            role="alert"
            className="mt-3 flex items-center gap-1 text-[11px] font-medium text-red-600"
          >
            <AlertCircle className="h-3 w-3 flex-shrink-0" />
            {severityError}
          </p>
        ) : (
          <p className="mt-3 text-[11px] text-slate-500">
            The backend severity enum is <code>LOW / MEDIUM / HIGH</code>. UI's
            <code> Critical</code> tier maps to <code>HIGH</code> on the wire —
            the triager can re-evaluate at first triage (§5.1).
          </p>
        )}
      </fieldset>

      <fieldset>
        <legend className="mb-4 mt-6 flex items-center gap-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
          <ListChecks className="h-3.5 w-3.5" />
          Priority
        </legend>
        <div className="grid grid-cols-4 gap-2">
          {PRIORITY_LEVELS.map((p) => {
            const selected = draft.priority === p;
            return (
              <button
                key={p}
                type="button"
                onClick={() => setDraft((d) => ({ ...d, priority: p }))}
                className={cx(
                  'rounded-md border px-3 py-2 text-sm font-medium capitalize transition-colors',
                  selected
                    ? 'border-brand-red bg-brand-red/5 text-brand-red'
                    : 'border-slate-200 bg-white text-slate-700 hover:bg-slate-50',
                )}
              >
                {p}
              </button>
            );
          })}
        </div>
        <p className="mt-3 text-[11px] text-slate-500">
          Priority is recorded locally for workflow triage; it does not
          currently ship on the POST /v1/incidents payload (§4.2.1).
        </p>
      </fieldset>

      <div className="flex items-center gap-2 rounded-lg border border-slate-200 bg-white p-4">
        <Calendar className="h-4 w-4 text-slate-400" />
        <input
          type="datetime-local"
          onChange={() => {
            /* future date-of-event capture — informational only */
          }}
          className="flex-1 rounded-md border border-slate-200 px-2 py-1 text-sm"
        />
      </div>
    </>
  );
}

function severitySelectedClass(level: string): string {
  switch (level) {
    case 'Critical':
      return 'border-red-300 bg-red-50 text-red-700';
    case 'High':
      return 'border-orange-300 bg-orange-50 text-orange-700';
    case 'Medium':
      return 'border-amber-300 bg-amber-50 text-amber-700';
    case 'Low':
      return 'border-emerald-300 bg-emerald-50 text-emerald-700';
    default:
      return 'border-slate-300';
  }
}

function AttachmentsStep({
  draft,
  setDraft,
}: {
  draft: DraftState;
  setDraft: React.Dispatch<React.SetStateAction<DraftState>>;
}) {
  const onDrop = (e: React.DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    const names = Array.from(e.dataTransfer.files).map((f) => f.name);
    setDraft((d) => ({ ...d, attachmentNames: [...d.attachmentNames, ...names] }));
  };

  return (
    <>
      <div
        onDragOver={(e) => e.preventDefault()}
        onDrop={onDrop}
        className="flex flex-col items-center justify-center rounded-lg border-2 border-dashed border-slate-300 bg-slate-50 p-10 text-center"
      >
        <Upload className="h-8 w-8 text-slate-400" />
        <p className="mt-3 text-sm font-semibold text-slate-700">
          Drag and drop files here
        </p>
        <p className="mt-1 text-[12px] text-slate-500">
          Images, videos, PDFs, or voice memos (placeholder — no upload yet)
        </p>
        <button
          type="button"
          className="mt-4 inline-flex items-center gap-2 rounded-md border border-slate-300 bg-white px-3 py-1.5 text-xs font-semibold text-slate-700 hover:bg-slate-50"
          onClick={() => {
            // simulate adding a placeholder file
            const sample = `attachment-${Date.now()}.jpg`;
            setDraft((d) => ({ ...d, attachmentNames: [...d.attachmentNames, sample] }));
          }}
        >
          <ImageIcon className="h-3.5 w-3.5" />
          Add sample file
        </button>
      </div>

      {draft.attachmentNames.length > 0 && (
        <ul className="mt-4 space-y-1.5 rounded-lg border border-slate-200 bg-white p-3 text-sm">
          {draft.attachmentNames.map((name) => (
            <li
              key={name}
              className="flex items-center gap-2 rounded-md bg-slate-50 px-2.5 py-1.5 text-slate-700"
            >
              <Paperclip className="h-3.5 w-3.5 text-slate-400" />
              <span className="truncate">{name}</span>
            </li>
          ))}
        </ul>
      )}
    </>
  );
}

function AiSummaryStep({
  draft,
  setDraft,
}: {
  draft: DraftState;
  setDraft: React.Dispatch<React.SetStateAction<DraftState>>;
}) {
  return (
    <div className="space-y-4">
      <div className="rounded-lg border border-violet-200 bg-violet-50 p-4">
        <div className="flex items-start gap-3">
          <Sparkles className="mt-0.5 h-5 w-5 flex-shrink-0 text-violet-600" />
          <div className="min-w-0 flex-1">
            <p className="font-semibold text-violet-900">AI-assisted case brief</p>
            <p className="mt-1 text-sm text-violet-800">
              Generate a structured summary to attach to the case before
              submission. The backend will own this in production
              (Monitoring &amp; Governance §9.8.4); the button below
              produces a deterministic mock.
            </p>
            <button
              type="button"
              onClick={() =>
                setDraft((d) => ({ ...d, aiSummary: generateMockAiSummary(d) }))
              }
              className="mt-3 inline-flex items-center gap-2 rounded-md bg-violet-600 px-3 py-1.5 text-xs font-semibold text-white hover:bg-violet-700"
            >
              <Sparkles className="h-3.5 w-3.5" />
              Generate AI Summary
            </button>
          </div>
        </div>
      </div>

      {draft.aiSummary && (
        <div className="rounded-lg border border-slate-200 bg-white p-4 text-sm">
          <p className="mb-2 text-[11px] font-semibold uppercase tracking-wide text-slate-500">
            Mock Summary
          </p>
          <p className="leading-relaxed text-slate-800">{draft.aiSummary}</p>
        </div>
      )}
    </div>
  );
}

function ReviewStep({
  draft,
  submitError,
  successId,
}: {
  draft: DraftState;
  submitError: string | null;
  successId: string | null;
}) {
  const rows: { label: string; value: string }[] = [
    { label: 'Incident Type', value: draft.incidentType || '—' },
    { label: 'Category', value: draft.categoryUi || '—' },
    { label: 'Sub-Category', value: draft.subCategory || '—' },
    { label: 'Factory', value: draft.factory || '—' },
    { label: 'Line / Machine', value: draft.line || '—' },
    {
      label: 'Reporter',
      value: draft.anonymous
        ? 'Anonymous'
        : draft.employeeName
          ? `${draft.employeeName} (${draft.employeeId})`
          : '—',
    },
    { label: 'Department', value: draft.department || '—' },
    { label: 'Title', value: draft.title || '—' },
    {
      label: 'Description',
      value: draft.description ? draft.description.slice(0, 280) + (draft.description.length > 280 ? '…' : '') : '—',
    },
    {
      label: 'Business Impact',
      value: draft.impact || '—',
    },
    { label: 'Location Notes', value: draft.locationNotes || '—' },
    { label: 'Severity', value: draft.severityUi || '—' },
    { label: 'Priority', value: draft.priority },
    { label: 'Attachments', value: `${draft.attachmentNames.length} placeholder file(s)` },
    { label: 'AI Summary', value: draft.aiSummary ? 'Generated' : 'Not generated' },
  ];

  return (
    <div className="space-y-4">
      {submitError && (
        <div
          role="alert"
          className="flex items-start gap-3 rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-700"
        >
          <AlertCircle className="mt-0.5 h-5 w-5 flex-shrink-0" />
          <div>
            <p className="font-semibold">Submission failed</p>
            <p className="mt-0.5">{submitError}</p>
          </div>
        </div>
      )}

      {successId && (
        <div
          role="status"
          className="flex items-start gap-3 rounded-lg border border-emerald-200 bg-emerald-50 p-3 text-sm text-emerald-700"
        >
          <CheckCircle2 className="mt-0.5 h-5 w-5 flex-shrink-0" />
          <div>
            <p className="font-semibold">Incident submitted</p>
            <p className="mt-0.5">
              Server-assigned id: <span className="font-mono">{successId}</span>.
              Redirecting to All Incidents…
            </p>
          </div>
        </div>
      )}

      <dl className="divide-y divide-slate-100 rounded-lg border border-slate-200 bg-white">
        {rows.map((row) => (
          <div
            key={row.label}
            className="grid grid-cols-1 gap-1 px-4 py-3 text-sm sm:grid-cols-[200px_1fr]"
          >
            <dt className="font-medium text-slate-500">{row.label}</dt>
            <dd className="whitespace-pre-wrap text-slate-800">{row.value}</dd>
          </div>
        ))}
      </dl>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Small form primitives
// ---------------------------------------------------------------------------

const inputCls =
  'block w-full rounded-md border border-slate-300 bg-white px-3 py-2 text-sm text-slate-900 placeholder:text-slate-400 shadow-sm transition-colors focus:border-brand-red focus:outline-none focus:ring-2 focus:ring-brand-red/30';

const selectCls = cx(
  inputCls,
  'appearance-none bg-no-repeat pr-9',
  "bg-[url('data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='16' height='16' fill='none' viewBox='0 0 24 24' stroke='%2364748b' stroke-width='2' stroke-linecap='round' stroke-linejoin='round'><polyline points='6 9 12 15 18 9'/></svg>')] bg-[right_0.6rem_center]",
);

function Field({
  label,
  hint,
  required,
  error,
  children,
}: {
  label: string;
  hint?: string;
  required?: boolean;
  /** Visible red helper text under the field. When non-null the
   *  input border + label are restyled to communicate the error
   *  even before the user submits. */
  error?: string | null;
  children: React.ReactNode;
}) {
  return (
    <label className="block">
      <span
        className={cx(
          'mb-1 block text-xs font-semibold',
          error ? 'text-red-700' : 'text-slate-700',
        )}
      >
        {label}
        {required && <span className="ml-0.5 text-brand-red">*</span>}
      </span>
      {children}
      {hint && !error && (
        <span className="mt-1 block text-[11px] text-slate-400">{hint}</span>
      )}
      {error && (
        <span
          role="alert"
          className="mt-1 flex items-center gap-1 text-[11px] font-medium text-red-600"
        >
          <AlertCircle className="h-3 w-3 flex-shrink-0" />
          {error}
        </span>
      )}
    </label>
  );
}

export default ReportIncidentPage;
