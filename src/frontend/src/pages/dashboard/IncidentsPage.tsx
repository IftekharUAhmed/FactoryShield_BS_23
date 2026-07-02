import { PlaceholderPage } from '../../components/layout/PlaceholderPage';

export function IncidentsPage() {
  return (
    <PlaceholderPage
      title="Incidents"
      description="The incidents workbench (Manual, Anonymous, Confidential) — list view, filters by lifecycle stage (§2.1), severity (L1–L4), owner, SLA status, and reporting mode. Drill-down to the case detail page."
      specRef="Spec §1.1 Reporting modes · §2 Incident Lifecycle · §10 Dashboard Views"
    />
  );
}

export function IncidentsManualPage() {
  return (
    <PlaceholderPage
      title="Incidents — Manual"
      description="Manual (login-based) reports. Reporter identity, all 14 form fields, and uploaded media are fully visible to supervisors and compliance (§3.1)."
      specRef="Spec §3.1 What Management Can See (Manual Reports)"
    />
  );
}

export function IncidentsAnonymousPage() {
  return (
    <PlaceholderPage
      title="Incidents — Anonymous"
      description="Anonymous reports. Reporter identity, employee ID, device ID, and IP are never stored. Only auto-captured device metadata is retained for technical triage (§3.2)."
      specRef="Spec §3.2 Anonymous Reporting · §9 Anti-Retaliation"
    />
  );
}

export function IncidentsConfidentialPage() {
  return (
    <PlaceholderPage
      title="Incidents — Confidential"
      description="Confidential reports. Identity is recorded in the audit log (§9.5) but masked from supervisors as 'Reporter A'. Unmasking requires a Compliance Officer with a purpose code."
      specRef="Spec §3.3 Confidential Reporting · §9.5 Identity Access Audit"
    />
  );
}
