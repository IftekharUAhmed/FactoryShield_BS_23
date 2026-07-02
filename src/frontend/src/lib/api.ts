/**
 * Lightweight fetch wrapper for the FactoryShield .NET backend.
 *
 * Responsibilities:
 *   - Prefix every request with the API base URL (http://localhost:5056).
 *   - Auto-attach the JWT Bearer token from `localStorage.getItem('token')`.
 *   - Surface typed errors (`ApiError`) so callers can handle 4xx/5xx
 *     responses consistently.
 *   - Return parsed JSON for successful responses.
 *
 * Notes:
 *   - This intentionally avoids pulling in axios / react-query to keep
 *     the dependency footprint small. Callers are expected to use
 *     `useEffect` (or wrap this with their own cache layer later).
 *   - If no token is present in localStorage, requests are still sent
 *     (the backend will return 401). The wrapper never throws at
 *     construction time — consumers can decide how to react.
 */

export const API_BASE_URL = 'http://localhost:5056';

export const TOKEN_STORAGE_KEY = 'token';

/**
 * Custom error class so callers can do `instanceof ApiError` and read
 * `.status` / `.body` for branching on specific HTTP codes (e.g. 401
 * to redirect to login, 403 to surface a permission message).
 */
export class ApiError extends Error {
  readonly status: number;
  readonly body: unknown;

  constructor(message: string, status: number, body: unknown) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.body = body;
  }
}

/**
 * Read the current auth token from localStorage. Returns `null` when
 * the user is not authenticated — callers should fall back to static
 * data in that case rather than crashing the UI.
 */
export function getAuthToken(): string | null {
  try {
    return localStorage.getItem(TOKEN_STORAGE_KEY);
  } catch {
    // localStorage can throw in SSR / private-mode edge cases; treat
    // as "no token" rather than letting it bubble.
    return null;
  }
}

export type HttpMethod = 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';

export interface ApiRequestOptions {
  method?: HttpMethod;
  /** Extra headers to merge on top of the defaults. */
  headers?: Record<string, string>;
  /** Request body — will be JSON.stringified unless already a string. */
  body?: unknown;
  /** Query string params appended to the path. */
  query?: Record<string, string | number | boolean | undefined | null>;
  /** Abort signal forwarded to fetch. */
  signal?: AbortSignal;
  /**
   * Skip attaching the Authorization header. Useful for the login
   * endpoint itself, or any public endpoint.
   */
  skipAuth?: boolean;
}

/**
 * Build a fully-qualified URL with optional query string.
 * Exported so service files can use it for testing/preview links.
 */
export function buildUrl(
  path: string,
  query?: ApiRequestOptions['query'],
): string {
  const base = API_BASE_URL.replace(/\/+$/, '');
  const normalized = path.startsWith('/') ? path : `/${path}`;
  const url = `${base}${normalized}`;

  if (!query) return url;

  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(query)) {
    if (value === undefined || value === null) continue;
    params.append(key, String(value));
  }
  const qs = params.toString();
  return qs ? `${url}?${qs}` : url;
}

/**
 * Core fetch wrapper. Throws `ApiError` on non-2xx responses.
 */
export async function apiFetch<T = unknown>(
  path: string,
  options: ApiRequestOptions = {},
): Promise<T> {
  const {
    method = 'GET',
    headers,
    body,
    query,
    signal,
    skipAuth = false,
  } = options;

  const url = buildUrl(path, query);

  const finalHeaders: Record<string, string> = {
    Accept: 'application/json',
    ...(headers ?? {}),
  };

  // Attach Authorization header unless explicitly skipped.
  if (!skipAuth) {
    const token = getAuthToken();
    if (token) {
      finalHeaders.Authorization = `Bearer ${token}`;
    }
  }

  let payload: BodyInit | undefined;
  if (body !== undefined && body !== null) {
    if (typeof body === 'string' || body instanceof FormData) {
      payload = body;
    } else {
      finalHeaders['Content-Type'] =
        finalHeaders['Content-Type'] ?? 'application/json';
      payload = JSON.stringify(body);
    }
  }

  let response: Response;
  try {
    response = await fetch(url, {
      method,
      headers: finalHeaders,
      body: payload,
      signal,
    });
  } catch (err) {
    // Network-level failure (DNS, offline, CORS preflight rejection, ...).
    const message =
      err instanceof Error ? err.message : 'Network request failed';
    throw new ApiError(message, 0, null);
  }

  // 204 No Content — nothing to parse.
  if (response.status === 204) {
    return undefined as T;
  }

  const contentType = response.headers.get('content-type') ?? '';
  const isJson = contentType.includes('application/json');

  // Read the body EXACTLY once as text so we always have a raw
  // fallback — even if `JSON.parse` fails on a malformed payload
  // (which is exactly the failure mode that surfaces during a
  // 422-with-binding-error where the server returns a problem-
  // details envelope plus a stack fragment). Callers can switch on
  // `err.body` to render either a parsed object OR a raw string.
  let rawText = '';
  let parsed: unknown = null;
  try {
    rawText = await response.text();
  } catch {
    rawText = '';
  }
  if (rawText && isJson) {
    try {
      parsed = JSON.parse(rawText);
    } catch {
      // Body is JSON-content-type but unparseable. Preserve the raw
      // text so the caller (and the console.error below) can still
      // see exactly what the server returned.
      parsed = null;
    }
  } else if (rawText && !isJson) {
    parsed = rawText;
  }

  if (!response.ok) {
    // ────────────────────────────────────────────────────────────
    //  Surface the validation envelope to the browser console so a
    //  422 (or any 4xx) NEVER fails silently. ASP.NET Core returns
    //  two distinct shapes for 422s — both are normalised here so
    //  the caller can render the field-level details:
    //
    //   1. ValidationProblemDetails (model-binding 400 envelope that
    //      the framework ALSO re-emits as 422 via
    //      InvalidModelStateResponseFactory in Program.cs):
    //        { errors: { "Location.FacilityId": ["..."] }, ... }
    //
    //   2. GlobalExceptionMiddleware envelope (FluentValidation's
    //      ValidationException caught by the pipeline behavior):
    //        { errors: [{ field, code, message }, ...], ... }
    //
    //  We log both shapes so a developer inspecting the console sees
    //  the raw payload AS-IS, plus a flattened human-readable list,
    //  plus the raw text body so a JSON-parse failure still shows
    //  up clearly in DevTools.
    // ────────────────────────────────────────────────────────────
    if (response.status === 422 && isJson && parsed) {
      const validationErrors = extractValidationErrors(parsed);
      console.error(
        '[apiFetch] Validation Failures:',
        validationErrors,
        '\n[apiFetch] Raw 422 body (parsed):',
        parsed,
        '\n[apiFetch] Raw 422 body (text):',
        rawText,
      );
    } else {
      // 4xx/5xx that wasn't a JSON 422 — log the raw text so the
      // operator can see the actual server response. This is the
      // path that catches "InvalidModelStateResponseFactory"
      // misconfiguration, Kestrel 500 stack-trace responses, etc.
      console.error(
        `[apiFetch] Non-OK response ${response.status} ` +
          `(content-type=${contentType || 'unknown'})`,
        '\n[apiFetch] Raw body (text):',
        rawText,
        '\n[apiFetch] Raw body (parsed):',
        parsed,
      );
    }

    const body: unknown = parsed ?? rawText;
    const objBody = parsed && typeof parsed === 'object'
      ? (parsed as { message?: string; title?: string; detail?: string })
      : null;
    const message =
      objBody?.message ||
      objBody?.title ||
      objBody?.detail ||
      (rawText && rawText.length < 1024 ? rawText : null) ||
      `Request failed with status ${response.status}`;
    throw new ApiError(message, response.status, body);
  }

  return parsed as T;
}

/**
 * Normalise the two distinct ASP.NET Core 422 error shapes into a single
 * flat list of `{ field, message }` records. Exported so call-sites that
 * build user-facing banners can reuse the same parsing logic instead of
 * re-implementing it.
 *
 * @see https://learn.microsoft.com/aspnet/core/web-api/handle-errors#problem-details
 */
export interface FlattenedValidationError {
  field: string;
  message: string;
}

export function extractValidationErrors(
  body: unknown,
): FlattenedValidationError[] {
  if (!body || typeof body !== 'object') return [];

  const errors = (body as { errors?: unknown }).errors;

  // Shape #1 — ValidationProblemDetails dictionary:
  //   errors: { "Location.FacilityId": ["..."], "Severity": ["..."] }
  if (errors && typeof errors === 'object' && !Array.isArray(errors)) {
    const out: FlattenedValidationError[] = [];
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
    return out;
  }

  // Shape #2 — GlobalExceptionMiddleware array (FluentValidation):
  //   errors: [{ field: "Location.FacilityId", code: "NotEqual(...)", message: "..." }]
  if (Array.isArray(errors)) {
    const out: FlattenedValidationError[] = [];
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
    return out;
  }

  return [];
}