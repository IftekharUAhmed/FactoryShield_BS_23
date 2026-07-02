import { Outlet } from 'react-router-dom';
import { Sidebar } from './Sidebar';
import { TopNav } from './TopNav';

/**
 * DashboardLayout
 *
 * Persistent shell wrapping every authenticated page. Composed of:
 *   - <Sidebar />       (left, persona-driven navigation)
 *   - <TopNav />        (search, notifications, profile)
 *   - <Outlet />        (route placeholder content)
 */
export function DashboardLayout() {
  return (
    <div className="flex h-screen w-full overflow-hidden bg-slate-50">
      <Sidebar />
      <div className="flex flex-1 flex-col overflow-hidden">
        <TopNav />
        <main className="flex-1 overflow-y-auto">
          <Outlet />
        </main>
      </div>
    </div>
  );
}
