import { useState, type FormEvent } from 'react';
import { useNavigate } from 'react-router-dom';
import { Eye, EyeOff, Info, Loader2, ShieldCheck } from 'lucide-react';
import { DEMO_CREDENTIALS } from '../../lib/constants';
import { ApiError, TOKEN_STORAGE_KEY, apiFetch } from '../../lib/api';

interface LoginFormProps {
  onSubmit?: (email: string, password: string, remember: boolean) => Promise<void> | void;
}

/**
 * LoginForm
 *
 * Right (light) half of the /login split-screen.
 * Spec-mandated elements:
 *  - "Welcome back" heading
 *  - Yellow "Demo Access" alert showing mock credentials
 *  - Email Address + Password inputs
 *  - "Remember me" checkbox
 *  - Primary red "Sign In to Portal" button
 *
 * Phase 3 wiring: on submit the form POSTs the typed email +
 * password to /v1/auth/login on the .NET backend. The endpoint
 * (AuthController.cs) accepts a single Phase-1 hard-coded user
 * (demo@factoryshield.io / FactoryShield!2026) and returns the same
 * JWT envelope shape as TestAuthController. On success the raw token
 * is persisted under the `token` key and the user is routed to
 * /dashboard. On failure (401, network error, …) the failure
 * message is surfaced inline in the same red banner that the rest
 * of the app uses for 4xx/5xx errors.
 */
export function LoginForm({ onSubmit }: LoginFormProps) {
  const navigate = useNavigate();
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [showPassword, setShowPassword] = useState(false);
  const [remember, setRemember] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleSubmit = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    if (submitting) return;
    if (!email.trim() || !password) {
      setError('Please enter both your email and password to continue.');
      return;
    }
    setSubmitting(true);
    setError(null);
    try {
      if (onSubmit) {
        await onSubmit(email, password, remember);
        navigate('/dashboard');
        return;
      }

      // Phase 3: POST the typed credentials to /v1/auth/login.
      // The endpoint returns the same `TestTokenResponse`-shaped
      // envelope (token / role / sub / tenantId / displayName / ...);
      // we extract the raw JWT string and persist it for the
      // apiFetch wrapper.
      //
      // The login endpoint is public, so we explicitly skip auth
      // header attachment via the `skipAuth` flag on apiFetch.
      let parsed: LoginApiResponse;
      try {
        parsed = await apiFetch<LoginApiResponse>('/v1/auth/login', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: { email: email.trim(), password },
          skipAuth: true,
        });
      } catch (networkErr) {
        if (networkErr instanceof ApiError && networkErr.status === 401) {
          // Surface the backend's RFC 7807 detail when present;
          // fall back to a generic message so the error banner is
          // never empty. The 401 is the canonical "bad credentials"
          // envelope from AuthController.cs.
          const body = networkErr.body as
            | { detail?: string; title?: string }
            | null;
          const message =
            body?.detail ??
            body?.title ??
            'Invalid email or password. Please try again.';
          throw new Error(message);
        }
        if (networkErr instanceof ApiError && networkErr.status === 0) {
          throw new Error(
            'Cannot reach the authentication server. Please confirm the API is running and try again.',
          );
        }
        throw networkErr;
      }

      const token = (parsed?.token ?? '').trim();
      if (!token) {
        throw new Error('Authentication server did not return a token.');
      }

      try {
        localStorage.setItem(TOKEN_STORAGE_KEY, token);
        if (remember && parsed?.display_name) {
          localStorage.setItem('user.displayName', parsed.display_name);
        }
      } catch {
        // localStorage can throw in private-mode; ignore — the
        // token didn't make it to disk but the user is still
        // authenticated for this tab.
      }
      navigate('/dashboard');
    } catch (err) {
      setError(
        err instanceof Error
          ? err.message
          : 'Sign-in failed. Please try again.',
      );
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <form
      onSubmit={handleSubmit}
      className="flex w-full max-w-md flex-col gap-6"
      noValidate
    >
      <header>
        <h2 className="text-3xl font-semibold tracking-tight text-slate-900">
          Welcome back
        </h2>
        <p className="mt-2 text-sm text-slate-500">
          Sign in with your FactoryShield credentials to access the operational
          governance portal.
        </p>
      </header>

      {/* Yellow Demo Access alert */}
      <div
        role="note"
        className="rounded-lg border border-brand-yellow-border bg-brand-yellow-bg p-4"
      >
        <div className="flex items-start gap-3">
          <Info className="mt-0.5 h-5 w-5 flex-shrink-0 text-amber-600" />
          <div className="min-w-0 flex-1 text-sm">
            <p className="font-semibold text-amber-900">Demo Access</p>
            <p className="mt-1 text-amber-800">
              Use these mock credentials to explore the portal:
            </p>
            <dl className="mt-2 grid grid-cols-[max-content,1fr] gap-x-3 gap-y-1 font-mono text-xs text-amber-900">
              <dt className="font-semibold">email</dt>
              <dd className="break-all">{DEMO_CREDENTIALS.email}</dd>
              <dt className="font-semibold">password</dt>
              <dd>{DEMO_CREDENTIALS.password}</dd>
            </dl>
          </div>
        </div>
      </div>

      {/* Email */}
      <div className="flex flex-col gap-1.5">
        <label htmlFor="email" className="text-sm font-medium text-slate-700">
          Email Address
        </label>
        <input
          id="email"
          name="email"
          type="email"
          autoComplete="email"
          required
          value={email}
          onChange={(e) => setEmail(e.target.value)}
          placeholder="you@factoryshield.io"
          className="w-full rounded-lg border border-slate-300 bg-white px-3.5 py-2.5 text-sm text-slate-900 placeholder:text-slate-400 transition-colors focus:border-brand-red focus:outline-none focus:ring-2 focus:ring-brand-red/20"
        />
      </div>

      {/* Password */}
      <div className="flex flex-col gap-1.5">
        <div className="flex items-center justify-between">
          <label htmlFor="password" className="text-sm font-medium text-slate-700">
            Password
          </label>
          <button
            type="button"
            className="text-xs font-medium text-brand-red hover:underline"
          >
            Forgot password?
          </button>
        </div>
        <div className="relative">
          <input
            id="password"
            name="password"
            type={showPassword ? 'text' : 'password'}
            autoComplete="current-password"
            required
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            placeholder="••••••••"
            className="w-full rounded-lg border border-slate-300 bg-white px-3.5 py-2.5 pr-10 text-sm text-slate-900 placeholder:text-slate-400 transition-colors focus:border-brand-red focus:outline-none focus:ring-2 focus:ring-brand-red/20"
          />
          <button
            type="button"
            onClick={() => setShowPassword((s) => !s)}
            aria-label={showPassword ? 'Hide password' : 'Show password'}
            className="absolute right-2.5 top-1/2 -translate-y-1/2 rounded p-1 text-slate-400 hover:text-slate-600"
          >
            {showPassword ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
          </button>
        </div>
      </div>

      {/* Remember me */}
      <label className="flex cursor-pointer select-none items-center gap-2 text-sm text-slate-700">
        <input
          type="checkbox"
          checked={remember}
          onChange={(e) => setRemember(e.target.checked)}
          className="h-4 w-4 rounded border-slate-300 text-brand-red focus:ring-brand-red/30"
        />
        <span>Remember me on this device</span>
      </label>

      {/* Error banner */}
      {error && (
        <div
          role="alert"
          className="rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-700"
        >
          {error}
        </div>
      )}

      {/* Submit */}
      <button
        type="submit"
        disabled={submitting}
        className="flex w-full items-center justify-center gap-2 rounded-lg bg-brand-red px-4 py-2.5 text-sm font-semibold text-white shadow-sm transition-colors hover:bg-brand-red-hover focus:outline-none focus:ring-2 focus:ring-brand-red/40 focus:ring-offset-2 disabled:cursor-not-allowed disabled:opacity-70"
      >
        {submitting ? (
          <>
            <Loader2 className="h-4 w-4 animate-spin" />
            Signing in…
          </>
        ) : (
          <>
            <ShieldCheck className="h-4 w-4" />
            Sign In to Portal
          </>
        )}
      </button>

      <p className="text-center text-xs text-slate-400">
        By signing in you agree to FactoryShield&apos;s{' '}
        <a href="#" className="underline hover:text-slate-600">
          Acceptable Use Policy
        </a>{' '}
        and the audit-trail obligations of §3 / §9 of the spec.
      </p>
    </form>
  );
}

/**
 * Wire shape returned by `POST /v1/auth/login` — mirrors the
 * `LoginResponse` record on AuthController.cs.
 */
interface LoginApiResponse {
  token?: string;
  token_type?: string;
  role?: string;
  sub?: string;
  tenant_id?: string;
  display_name?: string;
  email?: string;
  approval_level?: string;
}

export default LoginForm;
