/**
 * Domain constants mapped from
 * openspec/specs/FactoryShield_Monitoring_Governance_Spec_v1.2.md
 *
 * Section 4 (SLAs), Section 11 (Reports) and related monitoring entities
 * supply the operational vocabulary used throughout the FactoryShield UI.
 */

export const APP_NAME = 'FactoryShield';
export const APP_TAGLINE = 'Protect Your Factory. Prevent Every Incident.';
export const APP_SUBTITLE = 'Universal Factory Incident Management';

/**
 * Login-page stat row.
 * Values are illustrative placeholders that map to spec-defined metrics.
 *  - Closure Rate                → §4 / §10 Executive Dashboard "SLA compliance % (30d)"
 *  - Avg Response Time           → §4.1 Clocks / §10.2 Element #4 MTTR
 *  - Incidents Resolved          → §10 KPI Reference (§17) "Incidents Resolved (period)"
 */
export const LOGIN_STATS = [
  {
    label: 'Closure Rate',
    value: '94.2%',
    hint: '30-day SLA compliance',
  },
  {
    label: 'Avg Response Time',
    value: '11 min',
    hint: 'Triage → Assignment',
  },
  {
    label: 'Incidents Resolved',
    value: '1,284',
    hint: 'Last 90 days',
  },
] as const;

/**
 * Demo / mock credentials shown in the yellow "Demo Access" alert on
 * the login page. These are placeholder values only; the .NET backend
 * is not wired up yet.
 */
export const DEMO_CREDENTIALS = {
  email: 'demo@factoryshield.io',
  password: 'FactoryShield!2026',
};

/**
 * Sidebar navigation. Maps to spec personas (Executive / Supervisor /
 * Compliance) defined in §1.3 and §10.
 */
export interface NavLeaf {
  kind: 'leaf';
  label: string;
  path: string;
  icon: string; // lucide-react icon name
  badgeKey?: 'correctiveActions' | 'approvals';
  /**
   * Optional sub-navigation rendered when the leaf is expanded in the
   * sidebar. Used to expose the three canonical Reporter flows under
   * the "Incidents" host: All Incidents / Report Incident / Incident
   * Detail.
   */
  children?: NavSubLeaf[];
}

export interface NavSubLeaf {
  label: string;
  href: string;
}

export interface NavSection {
  kind: 'group';
  label: string;
  items: NavLeaf[];
}

export const SIDEBAR_NAV: NavSection[] = [
  {
    kind: 'group',
    label: 'OVERVIEW',
    items: [
      { kind: 'leaf', label: 'Dashboard', path: '/dashboard', icon: 'LayoutDashboard' },
    ],
  },
  {
    kind: 'group',
    label: 'INCIDENT MANAGEMENT',
    items: [
      // §2.1 lifecycle backbone — collapsible parent for the three Reporter
      // flows (All Incidents / Report Incident / Incident Detail). The
      // older Manual / Anonymous / Confidential reporting-mode entries
      // were retired in favor of a single, unified submission form.
      {
        kind: 'leaf',
        label: 'Incidents',
        path: '/incidents',
        icon: 'AlertTriangle',
        children: [
          { label: 'All Incidents',   href: '/incidents' },
          { label: 'Report Incident', href: '/incidents/new' },
          { label: 'Incident Detail', href: '/incidents/detail' },
        ],
      },
      // §2.4 Post-Triage Operational Stages → §4.5 Investigation SLA
      { kind: 'leaf', label: 'Investigation', path: '/investigation', icon: 'Search' },
      // §2.4 RCA_REVIEW, §2.5 Approval Governance (RCA_SIGNOFF)
      { kind: 'leaf', label: 'Root Cause Analysis', path: '/rca', icon: 'GitMerge' },
      // §2.4 CAPA_EXECUTION, §4.5 CAPA SLA, §7 rule E-9
      {
        kind: 'leaf',
        label: 'Corrective Actions',
        path: '/corrective-actions',
        icon: 'Wrench',
        badgeKey: 'correctiveActions',
      },
      // §7 Configurable SLA & Escalation Management
      { kind: 'leaf', label: 'Escalation', path: '/escalation', icon: 'ChevronUp' },
      // §2.5 Approval Governance — RCA_SIGNOFF / CAPA_VERIFICATION / CASE_CLOSURE
      {
        kind: 'leaf',
        label: 'Approvals',
        path: '/approvals',
        icon: 'CheckCircle2',
        badgeKey: 'approvals',
      },
    ],
  },
  {
    kind: 'group',
    label: 'REPORTING',
    items: [
      // §11 Reports — analytics dashboards for executive/compliance personas
      { kind: 'leaf', label: 'Analytics', path: '/reporting/analytics', icon: 'BarChart3' },
      // §9.5 Audit & §10.3 Notification Center — system event feed
      { kind: 'leaf', label: 'Notifications', path: '/reporting/notifications', icon: 'Bell' },
    ],
  },
  {
    kind: 'group',
    label: 'SYSTEM',
    items: [
      // §12 Administration — tenant/site configuration
      { kind: 'leaf', label: 'Administration', path: '/system/administration', icon: 'Building2' },
      // §12.1 User & Role management — persona assignment
      { kind: 'leaf', label: 'User Roles', path: '/system/user-roles', icon: 'Users' },
      // §12.4 Workflow Config — stage/SLA/edit rules
      { kind: 'leaf', label: 'Workflow Config', path: '/system/workflow-config', icon: 'GitBranch' },
      // §12.5 Settings — generic app preferences
      { kind: 'leaf', label: 'Settings', path: '/system/settings', icon: 'Settings' },
    ],
  },
];

export const NOTIFICATION_BADGES = {
  correctiveActions: 5,
  approvals: 3,
};

/** Mock user shown in the header (Phase 1 UI shell only). */
export const MOCK_USER = {
  name: 'Ayesha Khan',
  role: 'Plant Manager',
  initials: 'AK',
};
