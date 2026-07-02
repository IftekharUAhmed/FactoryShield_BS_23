import { Navigate, Route, Routes } from 'react-router-dom';
import { DashboardLayout } from '../components/layout/DashboardLayout';
import { LoginPage } from '../pages/auth/LoginPage';
import { DashboardHome } from '../pages/dashboard/DashboardHome';
import { AllIncidentsPage } from '../pages/incidents/AllIncidentsPage';
import { ReportIncidentPage } from '../pages/incidents/ReportIncidentPage';
import { IncidentDetailPage } from '../pages/incidents/IncidentDetailPage';
import { InvestigationPage } from '../pages/dashboard/InvestigationPage';
import { RootCauseAnalysisPage } from '../pages/dashboard/RootCauseAnalysisPage';
import { CorrectiveActionsPage } from '../pages/dashboard/CorrectiveActionsPage';
import { EscalationPage } from '../pages/dashboard/EscalationPage';
import { ApprovalsPage } from '../pages/dashboard/ApprovalsPage';
import { AdminPage } from '../pages/dashboard/AdminPage';
import { PlaceholderPage } from '../components/layout/PlaceholderPage';

/**
 * AppRouter
 *
 * Phase 1 routing:
 *   /login                  → split-screen login page (public)
 *   /dashboard              → Executive/Supervisor overview widget grid
 *   /incidents              → All Incidents table (today's submission)
 *   /incidents/new          → 8-step Report Incident form
 *   /incidents/detail       → single-incident detail view
 *   /investigation          → investigation workbench
 *   /rca                    → root cause analysis
 *   /corrective-actions     → CAPA execution
 *   /escalation             → escalation rules workbench
 *   /approvals              → multi-stage approval inbox
 *   /reporting/analytics    → reporting analytics placeholder
 *   /reporting/notifications→ reporting notifications placeholder
 *   /system/administration  → system administration placeholder
 *   /system/user-roles      → system user roles placeholder
 *   /system/workflow-config → system workflow config placeholder
 *   /system/settings        → system settings placeholder
 *   /admin                  → legacy admin route (kept for back-compat)
 *
 * All authenticated routes are wrapped in <DashboardLayout /> so the
 * Sidebar + TopNav persist across navigation.
 */
export function AppRouter() {
  return (
    <Routes>
      <Route path="/login" element={<LoginPage />} />

      <Route element={<DashboardLayout />}>
        <Route path="/dashboard" element={<DashboardHome />} />
        <Route path="/incidents" element={<AllIncidentsPage />} />
        <Route path="/incidents/new" element={<ReportIncidentPage />} />
        <Route path="/incidents/detail/:id" element={<IncidentDetailPage />} />
        <Route path="/incidents/detail" element={<IncidentDetailPage />} />
        <Route path="/investigation" element={<InvestigationPage />} />
        <Route path="/rca" element={<RootCauseAnalysisPage />} />
        <Route path="/corrective-actions" element={<CorrectiveActionsPage />} />
        <Route path="/escalation" element={<EscalationPage />} />
        <Route path="/approvals" element={<ApprovalsPage />} />

        {/* REPORTING — placeholder routes */}
        <Route
          path="/reporting/analytics"
          element={
            <PlaceholderPage
              title="Analytics"
              description="Cross-tenant analytics dashboards. Aggregate KPIs, trend reports, and exportable summaries (Spec §11)."
              specRef="Spec §11 Reports · §10 Dashboard Views"
            />
          }
        />
        <Route
          path="/reporting/notifications"
          element={
            <PlaceholderPage
              title="Notifications"
              description="System event feed — assignments, escalations, approvals, SLA breaches. Subscribe per channel."
              specRef="Spec §9.5 Audit · §10.3 Notification Center"
            />
          }
        />

        {/* SYSTEM — placeholder routes */}
        <Route
          path="/system/administration"
          element={
            <PlaceholderPage
              title="Administration"
              description="Tenant / site configuration, integrations, and data residency controls."
              specRef="Spec §12 Administration"
            />
          }
        />
        <Route
          path="/system/user-roles"
          element={
            <PlaceholderPage
              title="User Roles"
              description="Persona assignment and role-based access control. Maps to spec §1.3 personas."
              specRef="Spec §1.3 Personas · §12.1 User & Role management"
            />
          }
        />
        <Route
          path="/system/workflow-config"
          element={
            <PlaceholderPage
              title="Workflow Config"
              description="Configure lifecycle stages, SLAs, escalation rules, and approval gates."
              specRef="Spec §7 Configurable SLA · §2.1 Lifecycle"
            />
          }
        />
        <Route
          path="/system/settings"
          element={
            <PlaceholderPage
              title="Settings"
              description="App preferences — language, theme, defaults, and integration tokens."
              specRef="Spec §12.5 Settings"
            />
          }
        />

        <Route path="/admin" element={<AdminPage />} />
      </Route>

      <Route path="/" element={<Navigate to="/dashboard" replace />} />
      <Route path="*" element={<Navigate to="/dashboard" replace />} />
    </Routes>
  );
}
