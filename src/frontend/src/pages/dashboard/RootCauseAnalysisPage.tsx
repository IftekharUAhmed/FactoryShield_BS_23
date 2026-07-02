import { PlaceholderPage } from '../../components/layout/PlaceholderPage';

export function RootCauseAnalysisPage() {
  return (
    <PlaceholderPage
      title="Root Cause Analysis"
      description="RCA document drafting and multi-stage approval. RCA_SIGNOFF requires dual control — Plant Manager (operational A) + Compliance Officer (review A). A REJECT or REQUEST_CHANGES comment must be ≥ 10 characters (§2.5)."
      specRef="Spec §2.4 RCA_REVIEW · §2.5 Approval Governance · §4.5.1 RCA SLA"
    />
  );
}
