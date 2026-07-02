import { LoginBrandingPanel } from '../../components/auth/LoginBrandingPanel';
import { LoginForm } from '../../components/auth/LoginForm';

/**
 * /login — Split-screen entry page.
 *  - Left  : LoginBrandingPanel (dark, brand + SLA-driven stats)
 *  - Right : LoginForm (light, demo alert + form)
 *
 * Spec reference: §10 dashboard tone + §4 SLA KPIs as branding metrics.
 */
export function LoginPage() {
  return (
    <main className="flex min-h-screen w-full bg-white">
      <LoginBrandingPanel />
      <section className="flex w-full items-center justify-center px-6 py-12 lg:w-1/2">
        <LoginForm />
      </section>
    </main>
  );
}

export default LoginPage;
