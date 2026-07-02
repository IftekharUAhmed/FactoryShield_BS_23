import { PlaceholderPage } from '../../components/layout/PlaceholderPage';

export function ApprovalsPage() {
  return (
    <PlaceholderPage
      title="Approvals"
      description="Inbox for multi-stage approval gates. RCA_SIGNOFF, CAPA_VERIFICATION, and CASE_CLOSURE each require dual control with distinct individuals, ≥ 10-character rejection comments, and a validated_by_user_id when the decision was AI-assisted (§2.5, §9.8)."
      specRef="Spec §2.5 Approval Governance · §9.8 AI Output Governance · §12.1.10 approval_event"
    />
  );
}
