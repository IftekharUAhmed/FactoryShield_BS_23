import { PlaceholderPage } from '../../components/layout/PlaceholderPage';

export function InvestigationPage() {
  return (
    <PlaceholderPage
      title="Investigation"
      description="Investigation workbench. Renders the Investigation Checklist (8 items: 5-Whys, Fishbone, Interviews, Evidence capture, Photographic documentation, Physical inspection, Data pull, Peer review). Progress is mirrored into case_state_log and obeys the 24h Investigation SLA (§4.5). The Investigation Methodology Used (FISHBONE / FIVE_WHYS / FAULT_TREE / TIMELINE / CHANGE_ANALYSIS / PARETO / OTHER) is a first-class auditable field (§2.4.3)."
      specRef="Spec §2.4 INVESTIGATION · §4.5 Investigation SLA · §12.1.9 investigation_checklist_progress"
    />
  );
}
