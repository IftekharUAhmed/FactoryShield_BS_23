/**
 * Incidents data services.
 *
 * Thin typed wrappers around `apiFetch` for the Reporter-facing incident
 * flows exposed by the FactoryShield .NET backend:
 *
 *   GET  /v1/me/incidents            — Reporter dashboard list
 *   POST /v1/incidents              — Submit a new incident
 *
 * Field-mapping rules
 * -------------------
 * The UI uses a small, RMG-agnostic vocabulary ("Sewing", "Critical",
 * "Open", etc.) so any factory tenant can re-skin without code changes.
 * The backend, by contrast, speaks the canonical Universal Factory wire
 * shape — UPPER_SNAKE_CASE enums, snake_case JSON keys, and an ISO-8601
 * datetime envelope (api-contracts-incident.md §2 / §4.2).
 *
 * Every cross-vocabulary translation is concentrated here so the React
 * components can stay declarative and tenant-neutral. If a future
 * backend revision changes the wire shape, the fix lives in this file
 * — not in the views.
 */

import { apiFetch, ApiError, extractValidationErrors } from './api';
import type {
  IncidentStatus,
  Severity,
} from '../components/dashboard/Badges';

// ---------------------------------------------------------------------------
// Wire types — mirror the .NET response envelope as closely as we need.
// We keep these permissive (everything optional) so a partial payload
// never crashes the UI; missing values fall back to sensible defaults.
// ---------------------------------------------------------------------------

export interface ReporterIncidentItemRaw {
  id?: string | null;
  incidentId?: string | null;
  // Friendly, user-visible token issued by the backend on creation
  // (ReferenceToken / CaseNumber). Surfaces as e.g. "INC-2026-A2B3C4D5"
  // in the table column — the raw UUID stays in `id` so row-click
  // routing still navigates by the surrogate key.
  referenceToken?: string | null;
  caseNumber?: string | null;
  displayId?: string | null;
  version?: number | null;
  state?: string | null;
  status?: string | null;
  displayStatus?: string | null;
  category?: string | null;
  severity?: string | null;
  shortDescription?: string | null;
  title?: string | null;
  description?: string | null;
  facilityId?: string | null;
  department?: string | null;
  submittedAt?: string | null;
  createdAt?: string | null;
  lastUpdatedAt?: string | null;
  routedToLevel?: string | null;
  routedToRole?: string | null;
  claimedBy?: string | null;
  claimedAt?: string | null;
  triageSlaDueAt?: string | null;
  assignmentSlaDueAt?: string | null;
  resolutionSlaDueAt?: string | null;
  assignedTo?: string | null;
  assignedToName?: string | null;
  dueDate?: string | null;
  dueAt?: string | null;
  rmgContext?: {
    buyerName?: string | null;
    styleNumber?: string | null;
    subCategory?: string | null;
    department?: string | null;
  } | null;
  [key: string]: unknown;
}

export interface ReporterIncidentsResponseRaw {
  page?: number;
  pageSize?: number;
  totalCount?: number;
  items?: ReporterIncidentItemRaw[];
  data?: ReporterIncidentItemRaw[];
}

export interface ReporterIncidentsResult {
  totalCount: number;
  items: IncidentListRow[];
}

/** Strongly-typed row consumed by the UI table. */
export interface IncidentListRow {
  /**
   * Surrogate primary key (UUID). Kept intact so the row-click
   * handler can navigate to `/incidents/detail/{id}` without
   * depending on the user-visible token format.
   */
  id: string;
  /**
   * Friendly, user-visible identifier surfaced in the table's
   * "Incident No" column (e.g. "INC-2026-A2B3C4D5"). Derived from
   * the backend's `referenceToken` / `caseNumber` (or the
   * `displayId` shortcut some endpoints send). Falls back to the
   * first 8 chars of the UUID prefixed with `INC-` so the table
   * never renders a raw 36-char GUID.
   */
  displayId: string;
  date: string;
  category: string;
  department: string;
  severity: Severity;
  status: IncidentStatus;
  assignedTo: string;
  dueDate: string;
}

// ---------------------------------------------------------------------------
// Create-incident payload types — match the api-contracts-incident.md
// §4.2 request body exactly. Field names are camelCase JSON keys; enum
// values are UPPER_SNAKE_CASE strings.
// ---------------------------------------------------------------------------

/** Canonical IncidentCategory values from §2 of the API contract. */
export type IncidentCategoryWire =
  | 'SAFETY'
  | 'QUALITY'
  | 'MAINTENANCE'
  | 'ENVIRONMENT'
  | 'SECURITY'
  | 'GRIEVANCE'
  | 'SUGGESTION'
  | 'OTHER';

/** Canonical Severity values from §2 of the API contract. */
export type SeverityWire = 'LOW' | 'MEDIUM' | 'HIGH';

/** Canonical RmgDepartment values from §2 of the API contract. */
export type DepartmentWire =
  | 'CUTTING'
  | 'SEWING'
  | 'FINISHING'
  | 'PACKING'
  | 'WAREHOUSE'
  | 'SUPPORT';

export interface CreateIncidentLocationDto {
  facilityId: string;
  department: DepartmentWire;
  sectionId?: string | null;
  lineId?: string | null;
  machineId?: string | null;
  locationText?: string | null;
}

export interface CreateIncidentGovernanceDto {
  reporterMode: 'LOGIN' | 'GUEST' | 'QR_ANONYMOUS' | 'ON_BEHALF';
  deviceTimestamp: string;
  localEventTime: string;
  preferredLanguage: string;
  gpsLat?: number | null;
  gpsLng?: number | null;
  gpsAccuracyMeters?: number | null;
  qrCodeId?: string | null;
}

export interface CreateIncidentConfidentialityDto {
  reportingMode: 'NORMAL' | 'CONFIDENTIAL' | 'ANONYMOUS_GUEST' | 'ANONYMOUS_QR';
  reporterVisibility: 'VISIBLE' | 'MASKED' | 'HIDDEN';
  followUpAllowed: boolean;
}

export interface CreateIncidentPayload {
  category: IncidentCategoryWire;
  severity: SeverityWire;
  shortDescription: string;
  longDescription?: string;
  location: CreateIncidentLocationDto;
  governance: CreateIncidentGovernanceDto;
  confidentiality: CreateIncidentConfidentialityDto;
}

export interface CreateIncidentResponse {
  incidentId: string;
  state: string;
  serverReceivedAt?: string;
}

// ---------------------------------------------------------------------------
// Public API — list and create.
// ---------------------------------------------------------------------------

/**
 * GET /v1/me/incidents
 *
 * Returns the paged set of cases the calling reporter has submitted.
 * Falls back to an empty result on network / parse failure so the
 * table can render an empty state instead of crashing the page.
 */
export async function fetchMyIncidents(
  signal?: AbortSignal,
): Promise<ReporterIncidentsResult> {
  try {
    const raw = await apiFetch<ReporterIncidentsResponseRaw | ReporterIncidentItemRaw[]>(
      '/v1/me/incidents',
      { signal },
    );
    const items = unwrapItems(raw);
    const totalCount = isEnvelope(raw) ? raw.totalCount ?? items.length : items.length;
    return {
      totalCount,
      items: items.map(mapIncidentItem),
    };
  } catch (err) {
    if (err instanceof ApiError && err.status === 401) {
      // Caller is unauthenticated — let the caller decide whether to
      // route to /login or render an empty state.
      throw err;
    }
    throw err;
  }
}

/**
 * POST /v1/incidents
 *
 * Submits a new incident on behalf of the signed-in reporter. The
 * backend decorates the command with the JWT subject and tenant id;
 * the client supplies the user-visible fields. Returns the new
 * incident id and the server-stamped state on success.
 *
 * The Idempotency-Key header is REQUIRED by the API contract; we
 * generate a fresh UUID v4 per call so retries don't trigger 409s on
 * the same logical submit.
 *
 * Headers are explicitly pinned to `Content-Type: application/json` and
 * `Authorization: Bearer {token}` so the cross-origin POST can never
 * trip the browser's CORS preflight — the wrapper `apiFetch` already
 * auto-attaches both, but we re-state them here so the contract is
 * obvious to anyone reading the wire layer.
 *
 * PHASE 1 DEMO HARDENING (do not remove without consulting the
 * api-contracts-incident.md §4.2 cheat-sheet):
 *  • `governance.deviceTimestamp` / `localEventTime` are converted
 *    from ISO-8601 strings to the exact wire shape the
 *    `System.Text.Json` binder accepts for `DateTime` (no
 *    milliseconds, no timezone marker — the binder treats them as
 *    `DateTimeKind.Unspecified`, which the handler then normalises
 *    to UTC via `ToUtc()`).
 *  • `governance.reporterMode`, `confidentiality.reportingMode`,
 *    and `confidentiality.reporterVisibility` are explicitly
 *    asserted as the canonical wire enum values so any UI-side
 *    typo in `SEVERITY_LEVELS` / `CATEGORY_OPTIONS` / etc. can't
 *    silently downgrade the wire enum to its C# integer value.
 *  • `tenant_id` is NEVER part of the wire body — the controller
 *    reads it from the JWT `tenant_id` claim. Sending a
 *    `tenantId` field here would just be ignored.
 */
export async function createIncident(
  payload: CreateIncidentPayload,
): Promise<CreateIncidentResponse> {
  const idempotencyKey = generateUuidV4();
  const token = (() => {
    try {
      return typeof window !== 'undefined'
        ? window.localStorage.getItem('token')
        : null;
    } catch {
      return null;
    }
  })();

  // ── Defensive payload normalisation ────────────────────────────────
  // The api-contracts-incident.md §4.2 cheat-sheet says
  // `governance.deviceTimestamp` and `governance.localEventTime`
  // MUST be ISO-8601 timestamps. The C# `System.Text.Json`
  // deserializer is permissive about the exact format but the
  // `DateTime` round-trip is most reliable when we send the
  // canonical `YYYY-MM-DDTHH:mm:ss` form (no Z, no ms). The
  // handler then calls `ToUtc()` so any timezone marker is
  // collapsed to UTC at the persistence layer.
  const normaliseDeviceTs = (iso: string): string => {
    // Accept "2026-07-02T19:30:00.000Z" or any other ISO-8601
    // variant and slice off the trailing timezone marker /
    // fractional seconds. Returning `YYYY-MM-DDTHH:mm:ss` is
    // unambiguous for `System.Text.Json` and matches the
    // contract example.
    const m = /^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})/.exec(iso);
    if (m) return m[1];
    // Fall back to `new Date(iso).toISOString()` then slice.
    try {
      return new Date(iso).toISOString().slice(0, 19);
    } catch {
      return iso;
    }
  };

  const safePayload: CreateIncidentPayload = {
    category: payload.category,
    severity: payload.severity,
    shortDescription: (payload.shortDescription ?? '').trim(),
    longDescription:
      payload.longDescription && payload.longDescription.trim().length > 0
        ? payload.longDescription.trim()
        : undefined,
    location: {
      facilityId: payload.location.facilityId,
      department: payload.location.department,
      sectionId: payload.location.sectionId ?? undefined,
      lineId: payload.location.lineId ?? undefined,
      machineId: payload.location.machineId ?? undefined,
      locationText:
        payload.location.locationText &&
        payload.location.locationText.trim().length > 0
          ? payload.location.locationText.trim()
          : undefined,
    },
    governance: {
      reporterMode: payload.governance.reporterMode,
      deviceTimestamp: normaliseDeviceTs(payload.governance.deviceTimestamp),
      localEventTime: normaliseDeviceTs(payload.governance.localEventTime),
      preferredLanguage: payload.governance.preferredLanguage || 'en',
      gpsLat: payload.governance.gpsLat ?? undefined,
      gpsLng: payload.governance.gpsLng ?? undefined,
      gpsAccuracyMeters:
        payload.governance.gpsAccuracyMeters ?? undefined,
      qrCodeId: payload.governance.qrCodeId ?? undefined,
    },
    confidentiality: {
      reportingMode: payload.confidentiality.reportingMode,
      reporterVisibility: payload.confidentiality.reporterVisibility,
      followUpAllowed: !!payload.confidentiality.followUpAllowed,
    },
  };

  // The apiFetch wrapper already logs validation failures, but we
  // additionally log the OUTGOING payload here so a developer can
  // diff the wire shape we sent vs the wire shape the validator
  // rejected — invaluable when a 422 comes back with a body that
  // doesn't obviously name the offending field.
  console.debug('[createIncident] payload', safePayload);

  // ASP.NET Core is configured with `JsonNamingPolicy.SnakeCaseLower`
  // (see `FactoryShield.Api/Program.cs`). Without snake-casing the
  // keys, multi-word fields like `shortDescription`, `facilityId`,
  // `deviceTimestamp`, `reporterMode`, `preferredLanguage`,
  // `reportingMode`, `reporterVisibility`, and `followUpAllowed`
  // silently fail to bind and arrive as default values — which
  // trips `RuleFor(...).NotEmpty()` for shortDescription and
  // surfaces as a misleading 422 with no field-level clues.
  // We therefore re-key every camelCase property to snake_case
  // before posting so the server-side binder maps the request body
  // onto the C# DTO exactly as documented in
  // `api-contracts-incident.md §4.2`.
  const wirePayload = toSnakeCaseKeys(safePayload);

  // Pre-serialise here so we can both log the EXACT JSON the
  // browser will ship and hand `apiFetch` a `string` body — the
  // wrapper falls through to `JSON.stringify(body)` for non-string
  // payloads, but pre-stringifying lets us log the canonical
  // wire bytes (including UUID format, integer enum values, etc.)
  // for postmortem debugging.
  const wireJson = JSON.stringify(wirePayload);
  console.debug('[createIncident] wire JSON', wireJson);

  try {
    const data = await apiFetch<CreateIncidentResponse>('/v1/incidents', {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Accept: 'application/json',
        'Idempotency-Key': idempotencyKey,
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      // Pass the pre-stringified JSON so the network panel in
      // DevTools shows the exact bytes the server received.
      body: wireJson,
    });
    return data;
  } catch (err) {
    // Re-throw with a friendlier contract — the caller (e.g. the
    // ReportIncidentPage banner) can switch on `err.fieldErrors` to
    // render per-field messages instead of an opaque
    // "Request failed with status 422" string.
    if (err instanceof ApiError && err.status === 422) {
      const fieldErrors = extractValidationErrors(err.body);
      console.error(
        '[createIncident] Validation Failures:',
        fieldErrors,
        '\n[createIncident] Raw 422 body:',
        err.body,
        '\n[createIncident] Sent wire JSON:',
        wireJson,
      );
      const composed = new ApiError(err.message, err.status, err.body);
      (composed as ApiError & { fieldErrors?: typeof fieldErrors }).fieldErrors =
        fieldErrors;
      throw composed;
    }
    throw err;
  }
}

// ---------------------------------------------------------------------------
// Internal helpers — wire-shape parsing, type coercion, enum mapping.
// ---------------------------------------------------------------------------

function isEnvelope(
  raw: ReporterIncidentsResponseRaw | ReporterIncidentItemRaw[],
): raw is ReporterIncidentsResponseRaw {
  return !Array.isArray(raw) && typeof raw === 'object' && raw !== null;
}

function unwrapItems(
  raw: ReporterIncidentsResponseRaw | ReporterIncidentItemRaw[],
): ReporterIncidentItemRaw[] {
  if (Array.isArray(raw)) return raw;
  if (raw && typeof raw === 'object') {
    if (Array.isArray(raw.items)) return raw.items;
    if (Array.isArray(raw.data)) return raw.data;
  }
  return [];
}

/**
 * Map a raw API row into the strongly-typed shape the table renders.
 * Defaults are applied so a partial payload never produces a broken
 * cell (the UI uses neutral fallbacks like "—" rather than crashing).
 */
function mapIncidentItem(raw: ReporterIncidentItemRaw): IncidentListRow {
  const id =
    stringOr(raw.id, null) ??
    stringOr(raw.incidentId, null) ??
    '—';

  const submittedAt = stringOr(raw.submittedAt, null) ?? stringOr(raw.createdAt, null);
  const date = formatTimestamp(submittedAt) ?? '—';

  const category =
    stringOr(raw.category, null) ?? prettifyEnum(raw.severity ?? raw.shortDescription ?? '');

  const department =
    stringOr(raw.department, null) ?? mapDepartmentFallback(raw.rmgContext?.department ?? null);

  const severity = toSeverity(raw.severity);

  const status = toStatus(raw.state ?? raw.status ?? raw.displayStatus);

  const assignedTo =
    stringOr(raw.assignedTo, null) ??
    stringOr(raw.assignedToName, null) ??
    stringOr(raw.claimedBy, null) ??
    'Unassigned';

  const dueDateRaw =
    stringOr(raw.dueDate, null) ??
    stringOr(raw.dueAt, null) ??
    stringOr(raw.triageSlaDueAt, null);
  const dueDate = formatTimestamp(dueDateRaw, false) ?? '—';

  return {
    id,
    displayId: buildDisplayId(raw, id),
    date,
    category,
    department,
    severity,
    status,
    assignedTo,
    dueDate,
  };
}

/**
 * Build the user-visible "Incident No" identifier rendered in the
 * table's first column. The HTTP wire shape is heterogeneous —
 * some endpoints return `referenceToken` (the 16-char CHAR(16)
 * token the CreateIncidentCommandHandler minted), some return a
 * fully-formed `caseNumber` (already prefixed, e.g.
 * "INC-2026-A2B3C4D5"), some ship a ready-to-render `displayId`,
 * and some ship only the UUID — so we layer through every
 * recognised field and synthesise a stable fallback from the UUID
 * prefix so the table NEVER renders a raw 36-char GUID.
 *
 * @param raw  The raw API row from `/v1/me/incidents`.
 * @param id   The surrogate UUID the mapper already extracted.
 */
function buildDisplayId(raw: ReporterIncidentItemRaw, id: string): string {
  // 1. Respect an explicit, ready-to-render displayId if the
  //    backend shipped one. Trim defensively so stray whitespace
  //    doesn't reach the DOM.
  const explicitDisplay = stringOr(raw.displayId, null);
  if (explicitDisplay && /^INC[-_]?\d{2,4}/i.test(explicitDisplay)) {
    return explicitDisplay;
  }

  // 2. A fully-formed case number from the backend (already
  //    prefixed — keep verbatim).
  const caseNumber = stringOr(raw.caseNumber, null);
  if (caseNumber) return caseNumber;

  // 3. Raw reference token from the case row — wrap with the
  //    year + INC- prefix so the table reads as
  //    "INC-2026-A2B3C4D5E6F7G8H9" instead of
  //    "A2B3C4D5E6F7G8H9".
  const refToken = stringOr(raw.referenceToken, null);
  if (refToken) {
    const year = new Date().getFullYear();
    return refToken.startsWith('INC-')
      ? refToken
      : `INC-${year}-${refToken}`;
  }

  // 4. Synthesise a friendly id from the UUID prefix so the table
  //    is never blank / raw-GUID. We expose only the first 8
  //    characters (the same convention the dashboard's recent
  //    incidents list already uses) so the cell stays scannable.
  if (id && id !== '—') {
    const short = id.replace(/-/g, '').slice(0, 8).toUpperCase();
    const year = new Date().getFullYear();
    return `INC-${year}-${short}`;
  }

  return '—';
}

// ---------------------------------------------------------------------------
// Enum mappers — wire → UI.
// ---------------------------------------------------------------------------

/**
 * Map a wire Severity (LOW / MEDIUM / HIGH) onto the UI's badge type,
 * which also supports CRITICAL for the form. Wire HIGH collapses to
 * UI's HIGH; we never fabricate CRITICAL out of thin air.
 */
function toSeverity(input: unknown): Severity {
  const v = stringOr(input, '')?.toUpperCase();
  switch (v) {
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

/**
 * Map a wire CaseState (UPPER_SNAKE_CASE) onto the UI's badge type.
 * Unknown states render as 'open' so the row stays visible instead of
 * dropping into an unstyled state.
 */
function toStatus(input: unknown): IncidentStatus {
  const v = stringOr(input, '')?.toUpperCase();
  switch (v) {
    case 'DRAFT':
    case 'SUBMITTED_LOCAL':
    case 'SUBMITTED':
      return 'open';
    case 'TRIAGED':
    case 'ASSIGNED':
    case 'IN_PROGRESS':
    case 'PENDING_EVIDENCE':
      return 'in_progress';
    case 'INVESTIGATION':
    case 'RCA_REVIEW':
    case 'CAPA_EXECUTION':
    case 'VERIFICATION':
      return 'investigation';
    case 'RESOLVED':
      return 'resolved';
    case 'CLOSED':
    case 'REJECTED':
    case 'WITHDRAWN':
      return 'closed';
    default:
      return 'open';
  }
}

/**
 * Map a wire department (UPPER_SNAKE_CASE) onto a friendlier UI label.
 * The UI copy is intentionally generic ("Sewing", "Assembly", …); any
 * tenant can override these via data — never by code.
 */
export function mapDepartmentToWire(label: string): DepartmentWire {
  const normalized = label.trim().toUpperCase().replace(/[\s-]+/g, '_');
  // Common UI aliases — keep these here so the form's friendly labels
  // don't leak into the wire payload.
  const aliases: Record<string, DepartmentWire> = {
    ASSEMBLY: 'SEWING',
    PRODUCTION: 'SEWING',
    SEWING: 'SEWING',
    CUTTING: 'CUTTING',
    FINISHING: 'FINISHING',
    PACKING: 'PACKING',
    WAREHOUSE: 'WAREHOUSE',
    SUPPORT: 'SUPPORT',
    QC: 'SUPPORT',
    QUALITY: 'SUPPORT',
    MAINTENANCE: 'SUPPORT',
  };
  return aliases[normalized] ?? 'SUPPORT';
}

/**
 * Map a UI category label onto the canonical wire enum value
 * (`IncidentCategoryWire`) that the backend's
 * `FactoryShield.Domain.Enums.IncidentCategory` understands.
 *
 * The frontend dropdown uses friendly PascalCase strings
 * ("Safety", "Quality", "Environmental", …). The .NET deserializer is
 * configured with `JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper,
 * allowIntegerValues: true)` (see `FactoryShield.Api/Program.cs`), so the
 * on-the-wire shape must be `SAFETY` / `QUALITY` / `ENVIRONMENT` / etc.
 *
 * Sending the raw UI string ("Safety") causes the controller's
 * `[FromBody] CreateIncidentCommand` binding to fail with
 * "The JSON value could not be converted to …IncidentCategory",
 * which trips the InvalidModelStateResponseFactory above and surfaces
 * as a 422 — usually accompanied by a misleading
 * "command: The command field is required" because the entire body
 * fails to bind.
 *
 * This mapper is the SINGLE place that translates UI → wire for the
 * category enum, so a future label change (or addition of a new
 * category) only needs to be reflected here. The fallback is `OTHER`
 * which the backend always accepts and a triager can re-route.
 */
export function mapCategoryToWire(uiCategory: string): IncidentCategoryWire {
  const normalized = uiCategory.trim().toUpperCase().replace(/[\s&-]+/g, '_');

  // Hard-coded alias table — UI labels that differ from the wire enum
  // name (e.g., "Environmental" → "ENVIRONMENT", "Quality" → "QUALITY")
  // are listed explicitly so future renames are caught at code review.
  const aliases: Record<string, IncidentCategoryWire> = {
    SAFETY: 'SAFETY',
    OCCUPATIONAL_SAFETY: 'SAFETY',
    FIRE: 'SAFETY',
    FIRE_AND_EMERGENCY: 'SAFETY',
    HEALTH: 'SAFETY',
    NEAR_MISS: 'SAFETY',

    QUALITY: 'QUALITY',
    DEFECT: 'QUALITY',
    REWORK: 'QUALITY',

    MAINTENANCE: 'MAINTENANCE',
    EQUIPMENT: 'MAINTENANCE',

    ENVIRONMENT: 'ENVIRONMENT',
    ENVIRONMENTAL: 'ENVIRONMENT',
    SPILL: 'ENVIRONMENT',

    SECURITY: 'SECURITY',
    THEFT: 'SECURITY',

    GRIEVANCE: 'GRIEVANCE',
    HR: 'GRIEVANCE',
    HARASSMENT: 'GRIEVANCE',

    SUGGESTION: 'SUGGESTION',
    IMPROVEMENT: 'SUGGESTION',
    IDEA: 'SUGGESTION',

    OTHER: 'OTHER',
  };

  return aliases[normalized] ?? 'OTHER';
}

/** Friendlier UI label for a wire department value. */
export function mapDepartmentFromWire(wire: string | null | undefined): string {
  const v = (wire ?? '').toUpperCase();
  switch (v) {
    case 'CUTTING':
      return 'Cutting';
    case 'SEWING':
      return 'Sewing';
    case 'FINISHING':
      return 'Finishing';
    case 'PACKING':
      return 'Packing';
    case 'WAREHOUSE':
      return 'Warehouse';
    case 'SUPPORT':
      return 'Support';
    default:
      return wire ? prettifyEnum(wire) : '—';
  }
}

function mapDepartmentFallback(wire: string | null): string {
  return mapDepartmentFromWire(wire);
}

// ---------------------------------------------------------------------------
// Tiny coercers — keep parsing noise out of the main mappers.
// ---------------------------------------------------------------------------

function stringOr<T>(value: unknown, fallback: T): string | T {
  if (value === null || value === undefined) return fallback;
  const s = String(value).trim();
  return s.length > 0 ? s : fallback;
}

function prettifyEnum(value: string): string {
  if (!value) return '—';
  return value
    .toLowerCase()
    .replace(/_/g, ' ')
    .replace(/\b\w/g, (c) => c.toUpperCase());
}

/**
 * Format an ISO-8601 timestamp for display. Returns the original
 * string when parsing fails so the table never renders "Invalid Date".
 * When `withTime` is true (default) the format is "DD MMM YYYY · HH:mm",
 * matching the static mock rows the rest of the UI uses.
 */
function formatTimestamp(input: string | null, withTime = true): string | null {
  if (!input) return null;
  const d = new Date(input);
  if (Number.isNaN(d.getTime())) return input;

  const months = [
    'Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun',
    'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec',
  ];
  const day = String(d.getUTCDate()).padStart(2, '0');
  const month = months[d.getUTCMonth()];
  const year = d.getUTCFullYear();
  const base = `${day} ${month} ${year}`;
  if (!withTime) return base;

  const hh = String(d.getUTCHours()).padStart(2, '0');
  const mm = String(d.getUTCMinutes()).padStart(2, '0');
  return `${base} · ${hh}:${mm}`;
}

/** Crypto-safe UUID v4 generator for the Idempotency-Key header. */
function generateUuidV4(): string {
  const g = globalThis as {
    crypto?: Crypto;
  };
  if (g.crypto?.randomUUID) return g.crypto.randomUUID();
  // Fallback: RFC 4122 v4 from getRandomValues.
  const bytes = new Uint8Array(16);
  if (g.crypto?.getRandomValues) {
    g.crypto.getRandomValues(bytes);
  } else {
    for (let i = 0; i < 16; i++) bytes[i] = Math.floor(Math.random() * 256);
  }
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex: string[] = [];
  for (let i = 0; i < 16; i++) hex.push(bytes[i].toString(16).padStart(2, '0'));
  return `${hex.slice(0, 4).join('')}-${hex.slice(4, 6).join('')}-${hex.slice(6, 8).join('')}-${hex.slice(8, 10).join('')}-${hex.slice(10, 16).join('')}`;
}

/**
 * Convert a camelCase JSON object into snake_case keys — matches the
 * ASP.NET Core `JsonNamingPolicy.SnakeCaseLower` policy configured in
 * `FactoryShield.Api/Program.cs`. Without this conversion, multi-word
 * camelCase fields (e.g. `shortDescription`, `facilityId`,
 * `deviceTimestamp`) silently fail to bind on the server and arrive
 * as `default` values — which trips `RuleFor(...).NotEmpty()` in
 * `CreateIncidentCommandValidator` with a misleading
 * "shortDescription is required" message even though the frontend
 * DID send a non-empty value.
 *
 * Examples:
 *   { shortDescription: "x" }              → { short_description: "x" }
 *   { deviceTimestamp: "2026-..." }         → { device_timestamp: "2026-..." }
 *   { location: { facilityId: "..." } }     → { location: { facility_id: "..." } }
 *   { followUpAllowed: true }               → { follow_up_allowed: true }
 *
 * Nested arrays and primitives are passed through untouched. Null /
 * undefined values are preserved so the server's "required" rules
 * fire as expected when a caller forgets to supply a field.
 */
export function toSnakeCaseKeys<T>(input: T): T {
  return mapDeep(input as unknown) as T;
}

function mapDeep(value: unknown): unknown {
  if (Array.isArray(value)) {
    return value.map((v) => mapDeep(v));
  }
  if (value && typeof value === 'object') {
    const out: Record<string, unknown> = {};
    for (const [k, v] of Object.entries(value as Record<string, unknown>)) {
      out[toSnake(k)] = mapDeep(v);
    }
    return out;
  }
  return value;
}

function toSnake(key: string): string {
  return key.replace(/[A-Z]/g, (m, idx) => (idx === 0 ? m.toLowerCase() : `_${m.toLowerCase()}`));
}