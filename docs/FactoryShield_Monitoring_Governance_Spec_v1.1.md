# FactoryShield — Incident Monitoring & Operational Governance Specification


---

## Table of Contents

1. [Executive Overview](#1-executive-overview)
2. [Incident Lifecycle Monitoring Model](#2-incident-lifecycle-monitoring-model)
3. [Reporting & Evidence Visibility](#3-reporting--evidence-visibility)
4. [Response Time & Delay Tracking](#4-response-time--delay-tracking)
5. [Responsibility Tracking Model](#5-responsibility-tracking-model)
6. [Incident Status Monitoring](#6-incident-status-monitoring)
7. [Configurable SLA & Escalation Management](#7-configurable-sla--escalation-management)
8. [Offline Reporting & Sync Failure Monitoring](#8-offline-reporting--sync-failure-monitoring)
9. [Anonymous/Confidential Reporting Auditability](#9-anonymousconfidential-reporting-auditability)
10. [Dashboard Views (Executive, Supervisor, Compliance)](#10-dashboard-views-executive-supervisor-compliance)
11. [Required Reports](#11-required-reports)
12. [Data Model Entities for Monitoring](#12-data-model-entities-for-monitoring)
13. [Notification Strategy](#13-notification-strategy)
14. [Responsibility Governance Matrix (RACI)](#14-responsibility-governance-matrix-raci)
15. [OpenSpec Style Acceptance Criteria](#15-openspec-style-acceptance-criteria)
16. [Non Functional Requirements](#16-non-functional-requirements)
17. [Operational KPI Reference](#17-operational-kpi-reference)
18. [Assumption & Configuration Governance](#18-assumption--configuration-governance)
19. [Requirement Traceability Matrix](#19-requirement-traceability-matrix)

---

## 1. Executive Overview

### 1.1 Purpose

This specification defines **how management will monitor, govern, and audit** the FactoryShield Reporter application once it is operational. It is intentionally distinct from the Master PRD, which defines *what the system does*. This document defines **how leadership will observe it, hold it accountable, and intervene when its operational guarantees are at risk.**

The system under governance is a multilingual (English/Urdu) Android-first incident reporting tool deployed at iFar-Silexa (Pvt.) Ltd., supporting three reporting modes — **Manual (login-based), Anonymous, and Confidential** — with offline resilience, geolocation capture, voice dictation, and a 14-step submission flow that produces a high-quality incident report.

### 1.2 Governance Objectives

| # | Objective | Operational Question Answered |
|---|-----------|-------------------------------|
| GO-1 | Visibility | "Is the system actually being used, and where?" |
| GO-2 | Timeliness | "Is anything sitting too long without action?" |
| GO-3 | Accountability | "Who owns this incident right now, and is that person acting?" |
| GO-4 | Quality | "Are reports usable, or is the triage layer drowning in noise?" |
| GO-5 | Compliance | "Can we defend the audit trail to a regulator, a court, or the board?" |
| GO-6 | Resilience | "Is offline mode hiding incidents we are unaware of?" |
| GO-7 | Trust | "Can a reporter use the system without fear of retaliation?" |

### 1.3 Audience

- Executive Leadership (CFO, COO, CEO)
- Plant Manager and Shift Supervisors
- Compliance / EHS Officer
- IT Operations and Mobile Device Administrators
- Audit and Legal (read-only, on request)

### 1.4 Out of Scope

This document **does not** redefine:

- Field-level report form behavior (covered by Epic 1, sections 5–7)
- Authentication, data retention, and classification policies (covered by Master PRD)
- HR misconduct or grievance workflows (out of FactoryShield scope per Epic 1 §1)

### 1.5 GrillMe Hardening — Executive Level

| Challenge Raised | Resolution |
|------------------|------------|
| "Monitoring without enforcement is theatre — what happens when a KPI is missed?" | Every monitoring KPI in this document is paired with a **named owner**, an **escalation path**, and a **threshold-based action** (see §7). |
| "Executives will only look at one screen — what's on it?" | §10 defines a single Executive Dashboard with a fixed KPI set and no more than 7 visual elements. |
| "Will this spec be silently bypassed during pilot?" | Section 1.6 defines a 30/60/90-day governance review cadence. |

### 1.6 Governance Cadence

| Cadence | Activity | Owner |
|---------|----------|-------|
| Daily (08:00 PKT) | SLA breach report review | Plant Manager |
| Weekly (Monday) | Incident pipeline review | Operations Lead |
| Bi-weekly | Anonymized pattern analysis | Compliance / EHS |
| Monthly | KPI scorecard submission to ExCo | COO |
| Quarterly | Governance spec review and update | Product Owner |
| Annual | External audit readiness check | Compliance Officer |

---

## 2. Incident Lifecycle Monitoring Model

### 2.1 Lifecycle Stages (as derived from Epic 1)

The Epic defines the reporter-side flow only. For governance purposes, the lifecycle is extended to the **back office** to make every state observable and owned:

| Stage | State Code | Definition | Monitoring Concern |
|-------|-----------|------------|--------------------|
| Drafting | `DRAFT` | Reporter is inside the 14-step form, has not yet submitted. | None — invisible to management by design (anti-retaliation). |
| Submitted (Local) | `SUBMITTED_LOCAL` | Submitted on-device, awaiting sync. | **Critical monitoring blind spot** — see §8. |
| Submitted (Server) | `SUBMITTED` | Server has received and persisted the report; system-generated ID assigned. | Entry point for SLA clock (§4). |
| Triaged | `TRIAGED` | Compliance / Supervisor has reviewed, assigned severity (L1–L4) and routed. | Severity classification must occur within triage SLA. |
| Assigned | `ASSIGNED` | Named owner (Supervisor / Engineer / EHS) is on the hook. | Responsibility tracking begins (§5). |
| In Progress | `IN_PROGRESS` | Owner has logged active work (evidence of motion). | Idle-time clock starts. |
| Pending Evidence | `PENDING_EVIDENCE` | Awaiting reporter upload or third-party information. | Idle-time clock **paused**, not reset. |
| Resolved | `RESOLVED` | Owner marks complete with resolution note. | Subject to resolution SLA. |
| Closed | `CLOSED` | Compliance / Supervisor accepts resolution. Case archived. | Final state — read-only after T+30 days. |
| Rejected | `REJECTED` | Triage determines report is invalid (e.g., duplicate, non-incident). | Tracked, never deleted (§3.5). |
| Withdrawn | `WITHDRAWN` | Reporter voluntarily retracts (manual or confidential). | Audit trail preserved. |

### 2.2 State Transition Rules

Transitions are **append-only and logged**. The state machine is enforced server-side; mobile clients may only **propose** transitions.

```
SUBMITTED → TRIAGED → ASSIGNED → IN_PROGRESS → RESOLVED → CLOSED
                ↘ REJECTED  (any non-CLOSED state)
                ↘ WITHDRAWN (pre-triage, by reporter)
```

### 2.3 GrillMe Hardening — Lifecycle

| Challenge Raised | Resolution |
|------------------|------------|
| "What if a submitted report is never triaged — does it sit in limbo?" | `SUBMITTED` state triggers an **unassigned timer** (§4.3). After 2 hours with no triage action, automatic escalation to Plant Manager. |
| "Can a Supervisor 'lose' an incident by leaving it in PENDING_EVIDENCE?" | PENDING_EVIDENCE has a **maximum dwell of 7 calendar days**; auto-escalation to Plant Manager thereafter. |
| "What if a CLOSED case needs to be reopened?" | A `REOPENED` transition is permitted from `CLOSED` only, with mandatory justification; it is logged as a new audit event but preserves the original case ID. |
| "What if a reporter never syncs an offline report?" | §8.4 covers this explicitly with an MNO-aware stale-state alert. |
| "What about a power user spamming low-quality reports?" | §6.4 introduces a reporter-quality score, not a punitive blocklist. |

---

## 3. Reporting & Evidence Visibility

### 3.1 What Management Can See (Manual Reports)

For **manual (login-based) reports**, supervisors and compliance officers have full read access to:

- Reporter identity, role, department, and shift
- All 14 form fields (Section 6 of Epic 1)
- All uploaded media: photos (up to 10), audio memos, videos (up to 30s)
- Voice-to-text transcripts
- Auto-captured metadata: GPS lat/long (±10m), timestamp (server + device), device ID, app version, network type
- Lifecycle events (§2)

### 3.2 What Management Can See (Anonymous Reports)

For **anonymous reports**, the system must guarantee:

- The reporter's login identity, employee ID, device ID, and IP address are **never stored or displayed** to any user role.
- Only the auto-captured device metadata (model, OS version, app version) is retained for technical triage.
- A **legal-access-only** escrow exists for the rare case where a court order compels identity disclosure (see §9.4).

### 3.3 What Management Can See (Confidential Reports)

For **confidential reports**, the reporter is identified in the audit log but visibility is restricted:

- Plant Manager and Compliance Officer can see identity and content.
- Supervisors see **content only**, with reporter identity masked as "Reporter A".
- Identity unmasking is an audited, role-gated action (§9.5).

### 3.4 Evidence Integrity

| Requirement | Specification |
|-------------|---------------|
| Chain of custody | Every view, download, or share of an evidence artifact is logged with actor, timestamp, and purpose code. |
| Tamper evidence | Evidence artifacts are stored with SHA-256 hash; any access recomputes and logs the hash. |
| Retention | Media retained for case life + 1 year; then archived to cold storage with hash manifest. |
| Export | Compliance Officer can export an evidence package (PDF report + media zip + audit trail) for legal. |
| Watermarking | All exports carry a digital watermark: "CONFIDENTIAL — iFar-Silexa (Pvt.) Ltd. — Case [ID] — Exported by [Name] on [Date]" |

### 3.5 GrillMe Hardening — Evidence Visibility

| Challenge Raised | Resolution |
|------------------|------------|
| "A malicious supervisor could leak an evidence photo to social media — how is that detected?" | All exports and screen-grab-risky views (e.g., full-resolution photo access) require a **purpose code** selected from a fixed list and are subject to weekly anomaly review. |
| "What if a 'rejected' report was actually valid, and we destroyed the evidence?" | Rejected reports are **archived, not deleted**, with the rejection reason logged. They can be reopened on appeal. |
| "Can a reporter delete a photo after submission, claiming they didn't upload it?" | No. Post-submission, only **appending** evidence is permitted; existing artifacts cannot be removed. |
| "What if the GPS reading is clearly wrong (e.g., another city)?" | The system flags GPS plausibility (within N km of plant geofence); flag does not block submission but is visible to the triager. |
| "Can a manager see the reporter's other reports, enabling retaliation patterns?" | **No.** Cross-incident visibility of a single reporter is restricted to Compliance Officer only, and is itself logged. |

---

## 4. Response Time & Delay Tracking

### 4.1 Clock Definitions

| Clock | Starts | Stops | Resets? |
|-------|--------|-------|---------|
| **Triage Clock** | `SUBMITTED` | `TRIAGED` | No |
| **Assignment Clock** | `TRIAGED` | `ASSIGNED` | No |
| **Resolution Clock** | `ASSIGNED` | `RESOLVED` | Yes, only on legitimate state change (e.g., re-assignment adds 50% of remaining time, never extends beyond original SLA) |
| **Idle Clock** | Any state where no event is logged for X hours | Next state transition | Resets on any logged activity |
| **End-to-End Clock** | `SUBMITTED` | `CLOSED` | No — single source of truth for cycle time |

### 4.2 Standard SLA Targets (Defaults)

| Severity | Triage SLA | Assignment SLA | Resolution SLA |
|----------|-----------|----------------|----------------|
| L1 — Life-threatening / Fire / Major chemical | ≤ 15 min | ≤ 30 min | ≤ 4 hours |
| L2 — Serious injury / Equipment damage > PKR 500K | ≤ 1 hour | ≤ 2 hours | ≤ 24 hours |
| L3 — Minor injury / Near-miss / Property damage | ≤ 4 hours | ≤ 8 hours | ≤ 72 hours |
| L4 — Observation / Suggestion / Process improvement | ≤ 24 hours | ≤ 48 hours | ≤ 14 days |

These targets are **configurable** per §7.

### 4.3 Unassigned & Idle Handling

- If a report remains in `SUBMITTED` with no triage action for **2 hours**, it is auto-flagged `UNASSIGNED_URGENT` and pushed to the Plant Manager's dashboard.
- If `ASSIGNED` with no logged activity for **25% of the resolution SLA** (e.g., 6 hours for an L2 with 24h SLA), the owner receives a nudge; if 50% is reached, their supervisor is cc'd.
- If `PENDING_EVIDENCE` exceeds **7 calendar days**, Plant Manager is notified.

### 4.4 GrillMe Hardening — Time Tracking

| Challenge Raised | Resolution |
|------------------|------------|
| "What if the server clock drifts relative to the device clock?" | All SLA times are computed from **server timestamps** at state transition; device time is stored but never authoritative. |
| "What if a report is filed at 23:55 and SLA starts immediately across the night shift?" | An **operational-hours-aware SLA** mode is supported: e.g., resolution SLA pauses during plant shutdown windows. Configurable per §7. |
| "What about mass-incident events (e.g., a chemical leak) generating 50 L1 reports at once?" | A **mass-incident clustering** rule groups related reports (same GPS, same time window) under a parent incident; SLA is measured on the parent. |
| "Could a supervisor 'pause' their own clock by repeatedly moving the report to PENDING_EVIDENCE?" | Yes — mitigated by the **7-day cap** and by tracking PENDING_EVIDENCE frequency per owner (§5.4). |
| "What if the SLA is missed by 1 minute due to a network blip?" | A **5-minute grace window** is applied to non-L1 severities; L1 has no grace. |
| "What about partial offline sync (§8)?" | A report that took 3 hours to sync still has its `SUBMITTED` time recorded as the **original device timestamp** so reporters are not penalized for offline resilience. |

---

## 5. Responsibility Tracking Model

### 5.1 Assignment Modes

| Mode | Behavior |
|------|----------|
| **Manual** | Triager picks a named owner from a role roster. |
| **Rule-based** | System suggests an owner based on incident category, location, and shift roster; triager confirms. |
| **Auto** | L1 (life-threatening) reports bypass triage and auto-assign to on-duty EHS + Plant Manager. |

### 5.2 Ownership Visibility

Every active incident has **exactly one** primary owner. The system displays:

- Primary owner (name, role, shift)
- Secondary owner (CC, read-only by default)
- Escalation chain (up to 3 levels deep)

### 5.3 Re-assignment Audit

Every re-assignment event is logged with:

- From-owner, to-owner
- Reason code (from a fixed list)
- Reporting officer
- Timestamp

A reassignment does **not reset** the resolution clock (§4.1).

### 5.4 Owner Performance Metrics (Aggregated, Not Punitive)

The system computes per-owner metrics **for development feedback, not for individual performance review**:

- Average resolution time (last 30 / 90 days)
- Reassignment rate (proxy for clarity issues)
- PENDING_EVIDENCE dwell frequency
- SLA compliance rate

> **Governance Principle:** These metrics are surfaced to the **owner and their manager only**, never to peers, and never to a ranking/league-table view. The aim is to identify training needs, not to create a punitive environment that erodes reporting culture (Epic 1 §1).

### 5.5 GrillMe Hardening — Responsibility

| Challenge Raised | Resolution |
|------------------|------------|
| "What if the named owner goes on leave mid-incident?" | Re-assignment to a coverage proxy is auto-suggested when the owner has no logged activity in 4 hours AND is on the HR leave calendar. |
| "What if no qualified owner is available?" | The system escalates to the next level in the escalation chain and logs a "skill-gap" event for HR planning. |
| "What if a manager dumps low-severity work on a junior to game their own metrics?" | Per-owner metrics include a **difficulty-weighting factor** (e.g., an L1 carries more weight than an L4), preventing metric gaming. |
| "What about anonymous reports — how is ownership visible if the reporter is unknown?" | Owner is always a *named employee* (the responder), never the reporter; anonymity does not change accountability for response. |

---

## 6. Incident Status Monitoring

### 6.1 Real-Time Status Board

A continuously-updated status board is rendered for the Plant Manager and Shift Supervisors. The board shows:

- Open incidents by severity (L1, L2, L3, L4)
- SLA-breadown (green / amber / red) per incident
- Owner and current state
- Time in current state

Refresh cadence: **30 seconds** for L1/L2; **5 minutes** for L3/L4.

### 6.2 Status Change Notifications

Every state transition generates a notification (§13). Status changes are also visible in the mobile app for the assigned owner and any watcher.

### 6.3 Stale State Detection

The system actively identifies "stale" reports:

- **Definition:** A report is stale if no state transition or activity log entry has occurred in **50% of the remaining SLA** for its current state.
- **Action:** Stale incidents are visually flagged on the status board and trigger a nudge to the owner + their supervisor.

### 6.4 Reporter Quality Score

To detect and gently correct low-quality reporting without discouraging submission:

- Quality factors: completeness of fields, presence of evidence, geolocation accuracy, severity-vs-actual-impact calibration (post-resolution).
- Score is **never shown to the reporter**; it is used only to surface a "complete your report" hint on the *next* submission.
- **No punitive blocklist.** A reporter with a low score still has full submission rights.

### 6.5 GrillMe Hardening — Status Monitoring

| Challenge Raised | Resolution |
|------------------|------------|
| "What if the status board itself goes down?" | The status board is read-only; the system of record is the case state machine. A board outage does not affect operations. |
| "How do we avoid alert fatigue?" | Notification deduplication: a single state change produces **at most one** notification per recipient per 5 minutes. |
| "What if two supervisors disagree on severity?" | Severity can be revised during triage; the **final** triage severity is what drives SLA. The revision is logged. |
| "What about duplicate reports (two people report the same incident)?" | Duplicate detection uses time + GPS + category clustering; the second report is auto-linked to the parent case but the reporter is acknowledged. |

---

## 7. Configurable SLA & Escalation Management

### 7.1 Why Configurable?

The defaults in §4.2 are starting points. Real operations require:

- Per-category SLAs (e.g., fire is faster than housekeeping)
- Per-shift SLAs (night shift may have longer triage windows)
- Per-event SLAs (plant shutdown, drill periods)
- Per-facility SLAs (if iFar-Silexa expands)

### 7.2 Configuration Surfaces

| Surface | Owner | Approval |
|---------|-------|----------|
| Default SLA matrix | Compliance Officer | Plant Manager |
| Category-specific overrides | Plant Manager | COO |
| Shift-specific overrides | Plant Manager | HR |
| Event-specific (e.g., shutdown) | Plant Manager | EHS + Operations |
| Drill / table-top mode | Compliance Officer | Plant Manager |

All changes are **versioned**; the system retains the SLA matrix that was active *at the time of submission* for every case. This prevents retrospective SLA manipulation.

### 7.3 Escalation Rules Engine

Escalations are rules of the form:

```
WHEN <state-condition>
AND <time-condition>
AND <owner-condition>
THEN notify <role-1> [cc <role-2>]
AND log event "ESCALATION_FIRED"
```

Default escalation rules:

| Rule | Condition | Action |
|------|-----------|--------|
| E-1 | `SUBMITTED` > 2h, no triage | Notify Plant Manager; cc EHS |
| E-2 | L1 unassigned > 15 min | Auto-page on-duty EHS + Plant Manager (push + SMS) |
| E-3 | Resolution SLA exceeded | Notify owner + supervisor; cc Plant Manager |
| E-4 | Reassignment > 3 within 24h on same case | Notify Compliance (possible routing issue) |
| E-5 | Anonymous report with no triage in 4h | Notify Compliance Officer directly |
| E-6 | Same category, same GPS, 3+ reports in 1h | Cluster + escalate to Plant Manager (pattern signal) |

### 7.4 GrillMe Hardening — SLA & Escalation

| Challenge Raised | Resolution |
|------------------|------------|
| "What if the on-duty EHS is unreachable (offline, off-shift)?" | E-2 has a **fallback chain**: on-duty EHS → backup EHS → Plant Manager → COO. Failures cascade, never silently drop. |
| "Can a Plant Manager mute escalations to avoid them?" | No. Escalation rules cannot be muted at user level. They can only be temporarily paused by Compliance Officer with a documented reason, and the pause itself is logged. |
| "What about timezone changes / DST?" | All timestamps are stored in UTC; display in PKT. SLA calculations are TZ-naive. |
| "What if a config change retroactively invalidates a closed case?" | Closed cases are bound to the SLA matrix version active at submission; re-running a closed case under a new matrix is permitted only for *analytical* purposes, not for SLA breach flagging. |

---

## 8. Offline Reporting & Sync Failure Monitoring

### 8.1 Why This Is a First-Class Concern

The Epic explicitly requires offline resilience. The governance risk is the inverse: **offline is invisible to management.** A report drafted at 14:00 and synced at 21:00 must not be treated as a 21:00 report, but management must *know* that offline reports exist and that they are flowing.

### 8.2 What Is Captured Offline

Per Epic 1 §3.5: the app stores drafts and submitted reports locally, with all media, until sync succeeds. For monitoring, the system tracks:

- `pending_drafts` — count of unsubmitted drafts on devices in the fleet
- `pending_submissions` — count of submitted-but-not-synced reports on devices in the fleet
- `last_sync_at` — per-device timestamp
- `sync_queue_age` — age of oldest pending submission in queue

### 8.3 Sync Health Dashboard

A dedicated **Sync Health** view shows:

| Metric | Source | Alarm Threshold |
|--------|--------|-----------------|
| Devices with `last_sync_at` > 24h | Mobile → Server heartbeat | > 5% of fleet |
| `pending_submissions` total | Mobile → Server | > 10 in fleet |
| `pending_submissions` age (oldest) | Mobile → Server | > 48h |
| Sync failure rate (last 24h) | Server logs | > 2% of attempts |
| Partial sync failures | Server reconciliation (§8.5) | > 0 |

### 8.4 MNO-Aware Stale-State Alerts

Network conditions in factory zones can be inconsistent. The system distinguishes:

- **No network available** (MNO down, no Wi-Fi) — expected, not an alarm
- **Network available but sync failing** (auth error, server-side 5xx, certificate issue) — **alarm** at IT-Ops level
- **Stale queue due to user dismissals** — alarm at user-training level

### 8.5 Partial Sync Failure Handling (GrillMe Hardening)

This is a **non-obvious failure mode** identified during review: a sync that completes for the report record but **fails on one or more media artifacts** (e.g., photo uploads succeeding, audio failing due to size).

| Scenario | Behavior |
|----------|----------|
| Report record synced, all media synced | Normal — `SUBMITTED` on server |
| Report record synced, partial media synced | Report enters `SUBMITTED` with `media_partial = true`; triager sees "evidence incomplete" badge; sync is retried automatically for 72h |
| Report record synced, no media synced | Report enters `SUBMITTED` with `media_missing = true`; auto-nudge to reporter when next online |
| Report record failed, media succeeded | Report held in queue; record is the source of truth, so this is logged but not a duplicate |
| Full sync failure (network/auth) | Standard retry with exponential backoff; 72h persistence on device |

A **reconciliation job** runs hourly server-side: for every `SUBMITTED` record, verify the expected set of media artifacts is present. Discrepancies produce a `RECONCILIATION_DRIFT` event visible to IT-Ops.

### 8.6 GrillMe Hardening — Offline

| Challenge Raised | Resolution |
|------------------|------------|
| "What if a device is lost/stolen with 10 unsynced reports?" | All local data is encrypted at rest (per Epic 1 §3.5). Remote wipe (MDM) is supported for enrolled devices. |
| "What if a reporter intentionally never syncs?" | The device-side `pending_submissions` count is visible to the reporter as a banner; after 7 days unsynced, the system prompts on every app open. After 30 days, the report is still preserved (durable) but flagged for IT-Ops review. |
| "What about time skew between devices?" | All `SUBMITTED_LOCAL` timestamps are *device* time, labeled as such. Server time is authoritative for SLA, but the *display* shows the original device time so the reporter is credited correctly. |
| "What if two devices submit near-identical reports offline and both sync?" | Server-side deduplication by (device_id, device_submission_uuid) prevents double-counting; content similarity is also checked. |

---

## 9. Anonymous/Confidential Reporting Auditability

### 9.1 The Core Tension

The Epic defines anonymous and confidential reporting. The governance requirement is the inverse: an audit trail that satisfies a regulator or court **without** undermining the reporter's protection in the normal case.

### 9.2 Anonymous Mode — Design

| Element | Treatment |
|---------|-----------|
| Login | None — submission is unauthenticated. |
| Reporter ID in DB | None — no foreign key to user table. |
| Device ID | Hashed (one-way) and stored only for technical deduplication; not linked to user. |
| IP address | Stored hashed; rotated after 30 days. |
| GPS | Stored in full. |
| Content | Stored in full. |
| Reporter name in any view | **Never.** Even Compliance Officer cannot see a name — there is none to see. |

### 9.3 Confidential Mode — Design

| Element | Treatment |
|---------|-----------|
| Login | Required. |
| Reporter ID | Stored in DB. |
| Reporter name visibility | Masked by default; visible only to Compliance Officer and Plant Manager, and only with explicit unmask action. |
| Content visibility | Supervisors see content but with reporter identity masked. |

### 9.4 Identity Escrow (Legal Compulsion)

In the rare case of a court order, lawful regulator demand, or life-threatening safety event requiring law enforcement:

- A **named role** (Compliance Officer) initiates an identity-unmask request.
- The request requires a **purpose code** and a **document reference number** (court order ID, regulator letter ID, FIR number, etc.).
- The action is **co-signed** by the Plant Manager *or* the COO.
- The unmasking is logged in an **immutable identity-access audit log** (separate from the standard case log, write-only).
- The reporter is **not** automatically notified (this may compromise an investigation); the question of *when* to notify is handled by HR/Legal, not the system.

### 9.5 Identity Access Audit Log (GrillMe Hardening)

A dedicated, append-only audit log captures every read of any reporter-identifying information:

| Field | Value |
|-------|-------|
| Log ID | UUID |
| Timestamp | Server time (UTC) |
| Actor | User ID, role, device |
| Action | `VIEW_REPORTER_ID`, `UNMASK_CONFIDENTIAL`, `EXPORT_CASE`, etc. |
| Case ID | The case affected |
| Purpose code | Selected from a fixed list |
| Document reference | Free text + (optionally) attachment reference |
| IP / session | Captured |

This log is:

- **Immutable** — append-only, no UPDATE or DELETE permissions at the DB role level.
- **Reviewed** weekly by Compliance Officer; anomalies (e.g., a supervisor repeatedly viewing reporter identities) are investigated.
- **Retained** for the life of the company + 7 years (per Master PRD retention policy).

### 9.6 Anti-Retaliation Monitoring

The system supports anti-retaliation through *pattern detection* (not surveillance):

- Compliance Officer can run a report correlating: a) who filed which reports in the last 90 days, with b) HR actions affecting those reporters (shift changes, performance reviews, terminations).
- A **red-flag score** is computed, never displayed as a number; only as "patterns detected — review recommended".
- This is the **only** cross-incident reporter visibility permitted, and it is restricted to the Compliance Officer role.

### 9.7 GrillMe Hardening — Anonymity / Confidentiality

| Challenge Raised | Resolution |
|------------------|------------|
| "What if an anonymous reporter self-identifies in the report text (e.g., 'I, Ahmed, saw this')?" | The system does not block this — it is the reporter's choice. The triager is shown a **"self-identified text detected"** advisory, but the report is not auto-flagged. |
| "What if a confidential report's content itself identifies the reporter?" | The triager is shown the same "self-identified text detected" advisory. |
| "Can a manager with DB access bypass the audit log?" | No. Reporter-identifying columns are encrypted at rest with a key held by a separate security officer; DB access without unmask API does not reveal plaintext. |
| "What if the Compliance Officer themselves acts maliciously?" | Identity unmasking is **dual-control** (Compliance + Plant Manager OR Compliance + COO) and the immutable audit log is replicated to a separate storage tier that Compliance cannot write to. |
| "What about the right to be forgotten (where applicable)?" | Right-to-be-forgotten requests are handled by HR/Legal off-system; the system provides a `redact_pii` operation that anonymizes reporter-linked fields while preserving case-level analytics. |

---

## 10. Dashboard Views (Executive, Supervisor, Compliance)

### 10.1 Design Principles

1. **No more than 7 visual elements per dashboard.** Cognitive load is a governance risk.
2. **All KPIs are drill-down enabled** — clicking a number leads to the case list.
3. **All thresholds are color-coded** using a fixed palette: green (healthy) / amber (warning) / red (action required).
4. **All time filters default to "last 7 days"** with comparison to the previous 7 days.

### 10.2 Executive Dashboard

**Audience:** CEO, COO, CFO
**Refresh:** Hourly
**Primary Question:** "Are we safe and compliant?"

| # | Element | Source | Notes |
|---|---------|--------|-------|
| 1 | **L1 open count** | Real-time | Single most important number; red if > 0 |
| 2 | **SLA compliance % (30d)** | §4 | Trend arrow vs. previous 30d |
| 3 | **Total open incidents by severity** | §6 | Stacked bar |
| 4 | **Mean time to resolve (30d)** | §4 | With target line |
| 5 | **Reporter participation %** (active reporters / total employees) | §10.4 | Adoption signal |
| 6 | **Anonymous report share %** | §9 | Trust signal |
| 7 | **Open high-severity cases** (drill-down list, max 10) | §6 | Owner, severity, age |

**Executive dashboard explicitly excludes** individual reporter names, individual owner names, and confidential-report content. It is the safety + compliance view, not a people-management view.

### 10.3 Supervisor Dashboard

**Audience:** Plant Manager, Shift Supervisors
**Refresh:** Every 30 seconds for L1/L2; 5 min for L3/L4
**Primary Question:** "What needs me right now?"

| # | Element | Source | Notes |
|---|---------|--------|-------|
| 1 | **My open incidents** (assigned to me) | §5 | With SLA bars |
| 2 | **My team's open incidents** | §5 | With SLA bars |
| 3 | **Unassigned L1/L2 queue** | §4.3 | Sorted by age |
| 4 | **Stale incidents** (>50% SLA consumed, no activity) | §6.3 | Sorted by severity |
| 5 | **Reassignment requests pending my approval** | §5.3 | Action queue |
| 6 | **Sync health summary** | §8.3 | For owned devices |
| 7 | **Last 24h incident heatmap** | §3.1 | By location |

### 10.4 Compliance Dashboard

**Audience:** Compliance Officer, EHS Officer
**Refresh:** Every 15 minutes
**Primary Question:** "Are we audit-ready and is anyone at risk?"

| # | Element | Source | Notes |
|---|---------|--------|-------|
| 1 | **SLA compliance matrix** by category × severity | §7 | Heatmap |
| 2 | **Anonymous + confidential report funnel** | §9 | Submissions → triage → resolution |
| 3 | **Identity-access audit log anomalies** | §9.5 | Weekly summary view |
| 4 | **Anti-retaliation pattern review queue** | §9.6 | Manually triggered |
| 5 | **Evidence export log** (last 30d) | §3.4 | For legal-export audit |
| 6 | **Reassignment rate by owner** (anonymized) | §5.4 | For training needs |
| 7 | **Drill / table-top mode toggle** | §7.2 | For compliance exercises |

### 10.5 GrillMe Hardening — Dashboards

| Challenge Raised | Resolution |
|------------------|------------|
| "What if an executive wants a custom view on the fly?" | A "Save current view" feature is available to authorized users; saved views are **scoped to the user's role** and subject to the same data-visibility rules. |
| "What if dashboards disagree (different refresh cadences)?" | The system of record is the case state machine; dashboards are read-only projections. A "data freshness" timestamp is shown on every dashboard. |
| "What about mobile dashboard access for supervisors on the floor?" | A **mobile-first** Supervisor Dashboard is provided; Executive Dashboard is desktop-first. |
| "What if a sensitive L1 event should be temporarily hidden from the executive view during a public-relations-sensitive window?" | **No.** The system does not support suppression. The only permitted response is a documented "investigation hold" applied uniformly through the legal/HR process, not via the dashboard. |

---

## 11. Required Reports

All reports are exportable to **PDF, CSV, and XLSX**, with the same field semantics, and are themselves logged in the evidence-export audit log (§3.4).

### 11.1 Operational Reports

| Report ID | Name | Audience | Frequency | Description |
|-----------|------|----------|-----------|-------------|
| R-OP-01 | Daily Open Incidents | Plant Manager, Supervisors | Daily 08:00 | All open cases, severity, owner, SLA status, age |
| R-OP-02 | SLA Breach Register | Plant Manager, Compliance | Daily | All cases that breached SLA in the last 24h, with breach reason |
| R-OP-03 | Stale Incidents | Plant Manager | Daily | Cases with no activity in 50%+ of remaining SLA |
| R-OP-04 | Reassignment Log | Plant Manager | Daily | All reassignments with reasons |
| R-OP-05 | Sync Health Report | IT-Ops, Plant Manager | Daily | Per-device sync metrics, MNO failure patterns |

### 11.2 Governance Reports

| Report ID | Name | Audience | Frequency | Description |
|-----------|------|----------|-----------|-------------|
| R-GV-01 | Weekly KPI Scorecard | ExCo | Weekly Monday | All Executive Dashboard KPIs with WoW deltas |
| R-GV-02 | Monthly Compliance Report | Compliance, Board | Monthly | All Compliance Dashboard KPIs, plus audit-log summary |
| R-GV-03 | Quarterly Safety Trends | EHS, ExCo | Quarterly | Severity mix, category trends, repeat locations, seasonal patterns |
| R-GV-04 | Anonymous Reporting Health | Compliance, ExCo | Quarterly | Anonymous vs. confidential vs. manual submission share, triage latency for anonymous (anonymity-safe) |

### 11.3 Audit & Legal Reports

| Report ID | Name | Audience | Frequency | Description |
|-----------|------|----------|-----------|-------------|
| R-AU-01 | Case Audit Trail | Legal, Auditors | On request | Complete event log for a case ID |
| R-AU-02 | Identity Access Audit Log | Compliance, Legal | On request | All identity-unmask and reporter-ID view events |
| R-AU-03 | Evidence Export Manifest | Legal, Auditors | On request | List of all evidence exports with hashes |
| R-AU-04 | SLA Configuration Change Log | Compliance, Auditors | On request | All historical SLA matrix versions and approvers |

### 11.4 GrillMe Hardening — Reports

| Challenge Raised | Resolution |
|------------------|------------|
| "What if a report is run at 23:59 and the date changes mid-run?" | All reports run against a **frozen timestamp** stamped on the report; the timestamp is the data-as-of point. |
| "What if a report is leaked (e.g., printed and left on a desk)?" | All exports are watermarked; CSV/XLSX exports include the requester's name in the header. |
| "What about regulatory-reporting formats (e.g., Factories Act, environmental)?" | The system supports **regulatory-format templates** as a v2 capability; v1 provides structured data export that can be transformed. |
| "Can reports be scheduled in advance?" | Yes. Scheduled reports are subject to the same access control as on-demand reports. |

---

## 12. Data Model Entities for Monitoring

> The PRD defines the reporter-side data model. This section defines the **monitoring-side extensions** required to make the system governable. Entities below are additive; they do not modify Epic 1 entities.

### 12.1 Core Monitoring Entities

#### 12.1.1 `case_state_log`

Append-only record of every state transition.

| Field | Type | Notes |
|-------|------|-------|
| `id` | UUID | PK |
| `case_id` | UUID | FK → `cases.id` |
| `from_state` | enum | Previous state |
| `to_state` | enum | New state |
| `actor_id` | UUID | Who performed the transition (nullable for system transitions) |
| `reason_code` | string | From fixed list |
| `device_timestamp` | timestamp | For transitions originating on mobile |
| `server_timestamp` | timestamp | Authoritative |
| `metadata_json` | JSONB | Extensible |

#### 12.1.2 `sla_clock`

One row per active case.

| Field | Type | Notes |
|-------|------|-------|
| `case_id` | UUID | PK, FK |
| `sla_matrix_version` | string | Which SLA config applied at submission |
| `triage_due_at` | timestamp | Computed at submission |
| `assignment_due_at` | timestamp | Computed at triage |
| `resolution_due_at` | timestamp | Computed at assignment |
| `pause_reason` | string | For operational-hours mode |
| `pause_started_at` | timestamp | |
| `pause_total_seconds` | int | Cumulative |

#### 12.1.3 `assignment_log`

| Field | Type | Notes |
|-------|------|-------|
| `id` | UUID | PK |
| `case_id` | UUID | FK |
| `from_owner_id` | UUID | Nullable for initial assignment |
| `to_owner_id` | UUID | |
| `reason_code` | string | |
| `requested_by` | UUID | |
| `approved_by` | UUID | For reassignments requiring approval |
| `timestamp` | timestamp | Server time |

#### 12.1.4 `escalation_event`

| Field | Type | Notes |
|-------|------|-------|
| `id` | UUID | PK |
| `case_id` | UUID | FK |
| `rule_id` | string | e.g., "E-2" |
| `fired_at` | timestamp | |
| `notified_user_ids` | UUID[] | |
| `resolution` | string | "acknowledged", "overridden", "auto-resolved" |

#### 12.1.5 `identity_access_audit` (write-only)

| Field | Type | Notes |
|-------|------|-------|
| `id` | UUID | PK |
| `actor_id` | UUID | |
| `action` | enum | VIEW_REPORTER_ID, UNMASK_CONFIDENTIAL, EXPORT_CASE, etc. |
| `case_id` | UUID | FK |
| `purpose_code` | string | |
| `document_reference` | string | |
| `timestamp` | timestamp | |
| `co_signer_id` | UUID | For dual-control actions |

#### 12.1.6 `sla_matrix_version`

| Field | Type | Notes |
|-------|------|-------|
| `version` | string | PK, e.g., "2026-Q2-v1" |
| `effective_from` | timestamp | |
| `effective_to` | timestamp | Nullable |
| `rules_json` | JSONB | The full SLA + escalation rules |
| `approved_by` | UUID | |
| `change_reason` | string | |

#### 12.1.7 `sync_health_event`

| Field | Type | Notes |
|-------|------|-------|
| `id` | UUID | PK |
| `device_id` | string | |
| `event_type` | enum | SYNC_OK, SYNC_FAIL, QUEUE_GROWING, RECONCILIATION_DRIFT |
| `pending_count` | int | |
| `oldest_pending_age_seconds` | int | |
| `timestamp` | timestamp | |

#### 12.1.8 `evidence_export_log`

| Field | Type | Notes |
|-------|------|-------|
| `id` | UUID | PK |
| `actor_id` | UUID | |
| `case_id` | UUID | FK |
| `export_type` | enum | PDF, ZIP, CSV, FULL_PACKAGE |
| `artifact_hashes` | string[] | SHA-256 of each artifact |
| `purpose_code` | string | |
| `timestamp` | timestamp | |

### 12.2 Derived / Computed Views (Materialized)

| View | Purpose | Refresh |
|------|---------|---------|
| `vw_owner_metrics_30d` | Per-owner performance (§5.4) | Hourly |
| `vw_sla_compliance_matrix` | Category × severity heatmap | Hourly |
| `vw_geo_cluster_24h` | Same-GPS, same-window clusters | Every 15 min |
| `vw_anonymous_funnel` | Anonymous submission → resolution | Hourly |
| `vw_sync_health_fleet` | Fleet-wide sync health | Every 5 min |

### 12.3 GrillMe Hardening — Data Model

| Challenge Raised | Resolution |
|------------------|------------|
| "What if `sla_clock` is wrong and we issue an SLA-breach notification erroneously?" | SLA breach events are **soft-fired**: they wait 5 minutes (1 minute for L1) before notification, allowing manual override with reason. |
| "What if a case is reopened years later — does the original SLA still apply?" | Yes. `sla_clock` is bound to `sla_matrix_version` at submission. Reopen is a new event; it does not re-derive SLAs. |
| "What if `identity_access_audit` grows unboundedly?" | It is partitioned monthly and archived after 7 years per retention policy; archived partitions remain queryable. |
| "How do we ensure the `case_state_log` is truly immutable?" | The DB role for the application has INSERT-only permissions on this table; UPDATE and DELETE are denied at the schema level. |

---

## 13. Notification Strategy

### 13.1 Channel Matrix

| Channel | Use | Latency Target | Fallback |
|---------|-----|----------------|----------|
| **Push (in-app)** | Default, all events | ≤ 10s | In-app inbox |
| **Email** | Persistent events (assignment, resolution) | ≤ 2 min | — |
| **SMS** | L1 escalations, on-duty alerts | ≤ 30s | Phone call tree |
| **In-app banner** | Stale-state, idle alerts | ≤ 5 min | Push |
| **Dashboard** | Always visible to role | Continuous | — |

### 13.2 Notification Templates

Every notification is templated with a fixed structure:

1. **Severity icon / color**
2. **Case ID** (or short reference)
3. **One-line summary** (e.g., "L2 chemical spill, Area 3, assigned to you")
4. **Time-in-state / time-to-SLA** (e.g., "42 min in ASSIGNED; resolution due in 2h 18m")
5. **Action button** (Open in app, Acknowledge, Reassign)
6. **Suppress for:** recipient-configurable window (max 8h)

### 13.3 Notification Rules

| Trigger | Recipients | Channel | Notes |
|---------|-----------|---------|-------|
| L1 submitted | On-duty EHS, Plant Manager | Push + SMS | Immediate |
| L1 unassigned > 15 min | Plant Manager, COO fallback | Push + SMS | E-2 |
| Any case assigned to me | Owner | Push + email | |
| Any case reassigned away from me | Previous owner | Email | For awareness |
| SLA breach (L1) | Owner, supervisor, Plant Manager | Push + SMS | No grace |
| SLA breach (L2–L4) | Owner, supervisor | Push | 5-min grace applied |
| Anonymous report no triage in 4h | Compliance Officer | Push | E-5 |
| Cluster signal (3+ similar in 1h) | Plant Manager | Push | E-6 |
| Sync health alarm | IT-Ops | Email | From §8.3 |
| Identity-unmask event | Compliance Officer, dual-control cosigner | Email | Audit-only |

### 13.4 Anti-Spam & Routing

- **Deduplication:** A single state change produces at most one notification per recipient per 5 minutes.
- **Batching:** Low-priority L3/L4 notifications are batched into a 30-minute digest when > 5 are pending for a recipient.
- **Quiet hours:** Per-recipient quiet hours; L1 notifications override.
- **Channel preference:** Per-recipient choice; L1 always uses all available channels.

### 13.5 GrillMe Hardening — Notifications

| Challenge Raised | Resolution |
|------------------|------------|
| "What if a user mutes notifications and misses a critical L1?" | L1 notifications **cannot** be muted — they always reach at least one channel that the user has verified as working. If a recipient's push is unacknowledged for 60s, SMS is fired. |
| "What if the SMS gateway is down?" | E-2 has a **phone tree fallback**: Plant Manager's mobile receives an automated voice call via the on-prem SIP gateway (no internet dependency). |
| "What about notification accessibility (Urdu-speaking recipients, hearing-impaired)?" | Templates are bilingual (EN + UR) for all substantive notifications. SMS and email are text-only by default; phone-tree voice calls are in English with a follow-up Urdu SMS. |
| "What if a recipient is on leave and notifications are firing into a void?" | The system cross-references the HR leave calendar; during leave, notifications auto-route to the configured coverage proxy *and* the recipient receives a digest on return. |
| "What if notifications themselves become a denial-of-service vector (e.g., a flood of L1s in a mass event)?" | The mass-incident clustering rule (§4.4) collapses notifications to **one per cluster**, not one per underlying report. |

---

## 14. Responsibility Governance Matrix (RACI)

### 14.1 Purpose

Sections 5 and 10 identify ownership, and the dashboards designate audiences. This section consolidates **who is Responsible, Accountable, Consulted, and Informed (RACI)** at every governance step of the incident lifecycle. The matrix is the authoritative reference for **role-vs-activity** responsibility and is binding for engineering access-control design, audit-trail expectations, and HR accountability.

### 14.2 RACI Conventions Used in This Matrix

| Letter | Meaning | Governance Interpretation |
|--------|---------|---------------------------|
| **R** | Responsible | Performs the activity; may be one or more roles. |
| **A** | Accountable | Single owner of the outcome ("the buck stops here"). **Exactly one A per row.** |
| **C** | Consulted | Provides input before or during the activity; two-way communication. |
| **I** | Informed | Notified of the outcome; one-way communication. |
| **—** | Not involved | No governance relationship. |

> **RACI Discipline Rule.** If a row shows zero **A** entries, the activity has no accountable owner and **must not enter production**. If a row shows more than one **A**, ownership is split and **must be re-clarified** before sign-off. The Compliance Officer reviews the matrix quarterly to enforce this rule.

### 14.3 RACI Matrix — Full Incident Lifecycle

| # | Lifecycle Activity | Reporter | Supervisor | Resolver | Plant Manager | Compliance Officer | EHS Officer | IT Operations | Executive Mgmt |
|---|--------------------|:--------:|:----------:|:--------:|:-------------:|:-----------------:|:-----------:|:-------------:|:--------------:|
| 1 | **Incident Creation** (submit a report) | **R/A** | I | — | I | I (manual / confidential) | I (L1) | — | — |
| 2 | **Initial Review / Triage** | I | **R** | C | A | C (anonymous / confidential) | C (L1) | — | — |
| 3 | **Severity Classification** (L1–L4) | — | **R** | C | A | C | C (L1/L2) | — | I (L1) |
| 4 | **Assignment** (primary owner) | — | **R** | I | A | I | C (L1) | — | — |
| 5 | **Resolution** (work the incident to completion) | I (clarifying Qs) | C | **R/A** | I | I | C (L1/L2) | C (sync / device issues) | — |
| 6 | **Verification** (resolution is adequate) | — | C | **R** | I | **A** | C (L1/L2) | — | — |
| 7 | **Closure Approval** (case → CLOSED) | — | C | I | C | **R/A** | C (L1/L2) | — | I (L1) |
| 8 | **SLA Breach Handling** | — | **R** (acknowledges, acts) | **R** (acts) | A | I | C (L1/L2) | C (sync-related breaches) | I (L1) |
| 9 | **Escalation Handling** (E-1 … E-6 fired) | — | C | C | **R** (responds to escalation) | A (policy) | **R** (L1 escalations) | **R** (sync / IT escalations) | I (L1) |
| 10 | **Audit Review** (weekly / monthly / annual) | — | I | I | C | **R/A** | C (EHS sections) | C (IT sections) | I (ExCo summary) |

**Notes on the matrix:**

- The **Reporter** is **A** for Activity 1 only. After submission, accountability transfers to the back-office roles.
- **Dual accountability rows** (Activities 9) reflect the design principle that escalations are *policy-owned* by Compliance but *operationally-owned* by the receiving role. Compliance defines *when* an escalation must fire; the receiving role owns *responding to it*.
- Activity 8 (SLA Breach) has **two R's by design**: the breach response is a shared operational task between Supervisor and Resolver, with a single **A** (Plant Manager) for the outcome.
- **Executive Management** is **I, not A, by design.** Per §10.2 the Executive Dashboard is a safety/compliance view, not a people-management view; executives are informed of L1 events and trends, never held individually accountable for individual cases.

### 14.4 RACI by Role — Inverse View

The inverse view answers "what is each role on the hook for?" and is used in onboarding, performance review, and access-control design.

| Role | Activities R | Activities A | Activities C | Activities I |
|------|-------------:|-------------:|-------------:|-------------:|
| Reporter | 1 | 1 | 0 | 5 (3–7, 5) |
| Supervisor | 2, 3, 4, 8 | 0 | 5, 6, 7, 9, 10 | 1 |
| Resolver | 5 | 5 | 3, 8, 9 | 4, 7, 10 |
| Plant Manager | 9 (operational) | 2, 3, 4, 8, 9 (operational) | 7, 10 | 1, 5, 6 |
| Compliance Officer | 7, 10 | 6, 7, 9 (policy), 10 | 2, 3, 5, 8 | 1 (manual / confidential) |
| EHS Officer | 9 (L1) | 0 | 3, 5, 6, 7, 8, 10 | 1 (L1) |
| IT Operations | 9 (IT) | 0 | 5, 8, 10 | — |
| Executive Management | 0 | 0 | 0 | 1 (L1), 3 (L1), 7 (L1), 9 (L1), 10 |

### 14.5 GrillMe Hardening — RACI

| Challenge Raised | Resolution |
|------------------|------------|
| "What if no role can be designated A for an activity in a small plant (e.g., no separate EHS Officer)?" | **Role consolidation rules** are permitted: a single named individual may hold multiple roles. The matrix columns remain separate, but the same person fills two or more cells. Consolidations are documented in the Plant Governance Charter and reviewed quarterly. |
| "What if a role defined in the matrix is vacant (e.g., Resolver on night shift)?" | Each row has a **named backup** registered in the role roster (§5.1). If the backup is also unavailable, the activity **A** defaults to the next escalation level defined in §7.3 (E-2 fallback chain). |
| "What if the Reporter IS the Resolver (e.g., self-reported injury)?" | The Reporter is **R/A** for Activity 1; the Resolver is a **different named individual** for Activities 5–6. The system enforces a `self_report` flag that excludes the Reporter from the resolver roster for that case. |
| "What if an activity crosses RACI boundaries — e.g., a Supervisor acting as a Resolver?" | The activity is logged with the **acting-as** role; the audit trail preserves both the role and the individual. The Compliance Officer reviews cross-role actions monthly. |
| "How do we prevent RACI from becoming stale after a re-org?" | Section 1.6 governance cadence includes a **quarterly RACI review** triggered by any HR role-architecture change. The matrix is re-baselined and versioned in the same manner as the SLA matrix. |
| "What if Compliance refuses to be A for an activity (separation of duties)?" | Activities 6 and 7 (Verification / Closure) are **deliberately** assigned to Compliance to provide independence from the resolver. The "SoD exception register" records any temporary deviation with COO approval. |

---

## 15. OpenSpec Style Acceptance Criteria

### 15.1 Purpose and Convention

This section defines **machine-testable acceptance criteria** in Given / When / Then format for every critical governance capability. These criteria are the bridge between this specification and engineering test design. Each criterion is uniquely identified (AC-XX-NN) for traceability into the engineering test plan and the §19 Traceability Matrix.

**Convention:**

- **Given** = preconditions (system state, data, roles, time)
- **When** = the trigger or action under test
- **Then** = the observable, verifiable outcome

### 15.2 AC-INC — Incident Lifecycle Monitoring

| ID | Criterion |
|----|-----------|
| AC-INC-01 | **Given** a Reporter is authenticated and a case is in `DRAFT` state, **When** the Reporter taps Submit, **Then** the system creates a `case_state_log` entry, transitions to `SUBMITTED_LOCAL` (mobile) or `SUBMITTED` (server), assigns a system-generated case ID, and starts the Triage Clock. |
| AC-INC-02 | **Given** a case is in `SUBMITTED` state, **When** 2 hours elapse without a triage action, **Then** the case is flagged `UNASSIGNED_URGENT`, an E-1 escalation is fired, and the Plant Manager's Supervisor Dashboard reflects the change within 30 seconds. |
| AC-INC-03 | **Given** a case is in `PENDING_EVIDENCE` state, **When** 7 calendar days elapse without evidence, **Then** an escalation is fired to the Plant Manager and the SLA clock resumes from the original pause point. |
| AC-INC-04 | **Given** a case is in `CLOSED` state, **When** a Supervisor requests a reopen with justification, **Then** the system creates a new `REOPENED` event preserving the original case ID, binds the case to the original `sla_matrix_version`, and re-opens the resolution clock at the original (now-paused) due time. |
| AC-INC-05 | **Given** a case exists, **When** any state transition occurs, **Then** the `case_state_log` receives a new row within 1 second of the server confirming the transition, and no other table may be UPDATEd or DELETEd against the prior row. |

### 15.3 AC-SLA — SLA Tracking

| ID | Criterion |
|----|-----------|
| AC-SLA-01 | **Given** a case is in `SUBMITTED` state and the active `sla_matrix_version` defines a triage SLA of T minutes for the assigned severity, **When** T minutes elapse without transition to `TRIAGED`, **Then** an SLA breach event is soft-fired, the 5-minute grace window (or 1-minute for L1) is applied, and on expiry the Owner + Supervisor are notified. |
| AC-SLA-02 | **Given** a case is in `ASSIGNED` state, **When** the Owner logs an event in `case_state_log` (e.g., comment, evidence upload, status change), **Then** the Idle Clock resets to zero and the dashboard SLA bar updates. |
| AC-SLA-03 | **Given** a case is reassigned, **When** the reassignment is committed, **Then** the resolution clock is **not** reset to a full SLA; it is adjusted by +50% of the **remaining** time, capped at the original `resolution_due_at`. |
| AC-SLA-04 | **Given** the plant is in a configured operational shutdown window, **When** a case enters the window, **Then** the resolution clock is paused (not reset) for the duration of the window, and `pause_total_seconds` accumulates on the `sla_clock` row. |
| AC-SLA-05 | **Given** a case is in `SUBMITTED_LOCAL` for 3 hours before sync, **When** the case finally syncs and reaches `SUBMITTED` on the server, **Then** the `SUBMITTED` server timestamp reflects the **device submission time**, and the Triage Clock is computed from the device time, not the server time. |

### 15.4 AC-ESC — Escalation Management

| ID | Criterion |
|----|-----------|
| AC-ESC-01 | **Given** an L1 case is unassigned for 15 minutes, **When** the E-2 rule fires, **Then** push + SMS is sent to the on-duty EHS; if no acknowledgement within 60 seconds, the fallback chain (backup EHS → Plant Manager → COO) is invoked in order. |
| AC-ESC-02 | **Given** an escalation rule fires, **When** the rule executes, **Then** an `escalation_event` row is created with `rule_id`, `fired_at`, `notified_user_ids`, and a `resolution` of `pending` (set to `acknowledged` on first owner action). |
| AC-ESC-03 | **Given** the same case is reassigned more than 3 times in 24 hours, **When** the 4th reassignment is committed, **Then** E-4 fires and the Compliance Officer is notified with a "possible routing issue" advisory. |
| AC-ESC-04 | **Given** 3 or more cases share the same GPS and category within a 1-hour window, **When** the 3rd case is created, **Then** the system clusters the cases under a parent incident, E-6 fires, and a single cluster notification is sent to the Plant Manager (not one per underlying case). |
| AC-ESC-05 | **Given** an escalation rule is paused by Compliance Officer with a documented reason, **When** the pause window is active, **Then** the pause event itself is logged in `escalation_event` and visible in the Compliance Dashboard; the rule resumes automatically at the end of the pause window. |

### 15.5 AC-OFF — Offline Sync Monitoring

| ID | Criterion |
|----|-----------|
| AC-OFF-01 | **Given** a mobile device is offline, **When** the Reporter submits a report, **Then** the report is persisted locally with `state = SUBMITTED_LOCAL`, queued for sync, and a `pending_submissions` counter is incremented on the device. |
| AC-OFF-02 | **Given** a sync attempt fails with network error, **When** the retry strategy executes, **Then** retries follow exponential backoff (max interval 30 minutes) and persist on-device for up to 72 hours. |
| AC-OFF-03 | **Given** a sync completes for the report record but a media artifact fails, **When** the partial sync is detected, **Then** the case is created with `media_partial = true`, a `RECONCILIATION_DRIFT` event is emitted, and auto-retry is scheduled every 15 minutes for 72 hours. |
| AC-OFF-04 | **Given** a device has `last_sync_at` older than 24 hours, **When** the fleet sync-health view refreshes, **Then** the device is highlighted amber; if older than 48 hours, it is highlighted red. |
| AC-OFF-05 | **Given** a device is enrolled in MDM and is reported lost/stolen, **When** the MDM remote-wipe command is issued, **Then** all locally stored drafts and submissions are cryptographically erased within 5 minutes of command receipt, and a wipe-confirmation event is written to the server. |

### 15.6 AC-EVD — Evidence Tracking

| ID | Criterion |
|----|-----------|
| AC-EVD-01 | **Given** a photo, audio, or video is uploaded with a case, **When** the artifact is received, **Then** the server computes and stores its SHA-256 hash alongside the file, and any later access recomputes and logs the hash. |
| AC-EVD-02 | **Given** a Supervisor attempts to view full-resolution evidence, **When** the view is opened, **Then** a purpose code is required from a fixed list, the view is recorded in `identity_access_audit` (or its evidence-view equivalent) with actor, timestamp, and purpose, and a watermarked preview is shown. |
| AC-EVD-03 | **Given** a case is `REJECTED`, **When** the rejection is committed, **Then** all associated evidence is moved to the rejected-cases archive, the rejection reason is logged, and the case may be reopened on appeal. |
| AC-EVD-04 | **Given** a Compliance Officer exports an evidence package, **When** the export completes, **Then** the export is recorded in `evidence_export_log` with `export_type = FULL_PACKAGE`, the artifact hashes, the requester's name, and a digital watermark is embedded in every artifact. |
| AC-EVD-05 | **Given** a Reporter attempts to delete an already-submitted photo, **When** the deletion is requested, **Then** the system denies the deletion and returns a "post-submission evidence is append-only" message; existing artifacts cannot be removed. |

### 15.7 AC-ANON — Anonymous Reporting Audit

| ID | Criterion |
|----|-----------|
| AC-ANON-01 | **Given** a Reporter selects Anonymous mode and submits a report, **When** the report is persisted, **Then** the cases table contains no `reporter_id`, no `device_id` in clear text, no `ip_address` in clear text; device ID and IP are stored as one-way hashes. |
| AC-ANON-02 | **Given** an anonymous report is submitted, **When** any user role attempts to read the case, **Then** no field in the response contains a reporter identifier, employee ID, or device serial — verified by an automated privacy test. |
| AC-ANON-03 | **Given** a court order or FIR references a case, **When** the Compliance Officer initiates an identity-unmask request for an anonymous report, **Then** the system **rejects** the request (there is no identity to unmask) and logs the attempt; legal compulsion for anonymous reports must be addressed off-system. |
| AC-ANON-04 | **Given** a confidential report is submitted, **When** a Supervisor opens the case, **Then** the reporter identity is displayed as "Reporter A" and any attempt to read the unmasked identity is recorded in `identity_access_audit`. |
| AC-ANON-05 | **Given** an identity-unmask is requested for a confidential report, **When** the request is submitted, **Then** the request requires a `purpose_code`, a `document_reference`, and a `co_signer_id` from the Plant Manager or COO; only then is the unmask action permitted, and the action is written to the immutable `identity_access_audit` log. |

### 15.8 AC-DASH — Dashboard Visibility

| ID | Criterion |
|----|-----------|
| AC-DASH-01 | **Given** an authenticated user opens the Executive Dashboard, **When** the page loads, **Then** no more than 7 visual elements are rendered, every KPI is drill-down enabled, and the data-freshness timestamp is visible. |
| AC-DASH-02 | **Given** the data source for a KPI changes, **When** the dashboard refreshes, **Then** the relevant KPIs on the Executive Dashboard update within 60 minutes (per §10.2 refresh cadence). |
| AC-DASH-03 | **Given** a Supervisor opens the Supervisor Dashboard on a mobile device, **When** the page loads, **Then** the dashboard renders within 3 seconds on a 4G connection, the L1/L2 KPIs refresh every 30 seconds, and the L3/L4 KPIs refresh every 5 minutes. |
| AC-DASH-04 | **Given** the Compliance Dashboard is open, **When** the Identity-Access Audit Anomalies widget is clicked, **Then** the underlying audit-log view filters to anomalies in the selected date range, preserving the immutable log entries. |
| AC-DASH-05 | **Given** a user attempts to access a dashboard outside their role, **When** the request is made, **Then** the request is denied with a 403 response and the attempt is logged in the access-control audit log. |

### 15.9 AC-NOT — Notification Handling

| ID | Criterion |
|----|-----------|
| AC-NOT-01 | **Given** a notification is fired, **When** the notification dispatcher executes, **Then** delivery to at least one channel is attempted within 10 seconds for push, 30 seconds for SMS, and 2 minutes for email. |
| AC-NOT-02 | **Given** an L1 push notification is unacknowledged, **When** 60 seconds elapse, **Then** an SMS is sent to the same recipient; if SMS is unacknowledged for 60 more seconds, the phone-tree fallback is invoked. |
| AC-NOT-03 | **Given** multiple notifications would be sent to the same recipient within 5 minutes for the same case, **When** the dispatcher dedupes, **Then** only the first notification is sent and a counter increments the dedup log. |
| AC-NOT-04 | **Given** a recipient is on the HR leave calendar, **When** a notification is generated, **Then** the notification is routed to the configured coverage proxy **and** queued for digest delivery to the original recipient on their return. |
| AC-NOT-05 | **Given** a mass-incident cluster is detected, **When** notifications are dispatched, **Then** at most one notification per cluster is sent per recipient, not one per underlying case. |
| AC-NOT-06 | **Given** a notification template is rendered, **When** the recipient's preferred language is Urdu, **Then** the substantive body of the notification is rendered in Urdu; severity, case ID, and time fields remain in their canonical (bilingual-safe) form. |

### 15.10 GrillMe Hardening — Acceptance Criteria

| Challenge Raised | Resolution |
|------------------|------------|
| "What if a test passes against a mocked SLA clock but fails in production?" | ACs are written against **observable system behavior** (audit log rows, dashboard updates, notification firings) — not internal mocks. The engineering test plan must include a staging-environment suite that uses the same SLA-matrix engine as production. |
| "What if the test data contains real PII and an anonymous test inadvertently leaks it?" | AC-ANON-02 mandates an **automated privacy test** that runs in CI and asserts the absence of PII fields in the response payload. The test data itself is synthetic. |
| "What if an AC is un-testable due to environmental constraints (e.g., phone tree unavailable in staging)?" | Each AC has a designated **test layer** (unit, integration, staging, production canary). Where the test layer is staging or canary, the AC is marked `[stage-only]` and the deployment gate is documented. |

---

## 16. Non Functional Requirements

### 16.1 Purpose

This section consolidates the **non-functional qualities** that the monitoring and governance system must exhibit. NFRs are testable engineering constraints and are referenced from the §15 Acceptance Criteria and the §17 KPI Reference.

### 16.2 Performance

| NFR ID | Requirement | Target | Measurement Method |
|--------|-------------|--------|--------------------|
| NFR-PERF-01 | Dashboard initial render (Executive / Compliance) | ≤ 2 s at p95 on 4G | Synthetic monitoring on production |
| NFR-PERF-02 | Dashboard initial render (Supervisor mobile) | ≤ 3 s at p95 on 4G | Synthetic monitoring on production |
| NFR-PERF-03 | Dashboard data refresh latency (Executive KPIs) | ≤ 60 min | Materialized-view refresh log |
| NFR-PERF-04 | Dashboard data refresh latency (Supervisor L1/L2) | ≤ 30 s | Materialized-view refresh log |
| NFR-PERF-05 | Report generation (PDF / CSV / XLSX) for full month | ≤ 30 s for ≤ 10k cases | Load test on staging |
| NFR-PERF-06 | Status board query response (with filters) | ≤ 1 s at p95 for ≤ 100k cases | Load test on staging |
| NFR-PERF-07 | Sustained incident submission throughput | ≥ 200 submissions / minute / factory | Load test simulating mass-incident |
| NFR-PERF-08 | SLA breach event soft-fire window | 5 min (L2–L4), 1 min (L1) | Engine log |

### 16.3 Availability

| NFR ID | Requirement | Target | Notes |
|--------|-------------|--------|-------|
| NFR-AVAIL-01 | Reporter-side offline resilience | 100% of submit / draft / edit flows functional with **no network** | Per Epic 1 §3.5 |
| NFR-AVAIL-02 | Sync recovery after extended offline | Up to 72h of queued submissions persist on-device | Per §8.2 |
| NFR-AVAIL-03 | Back-office dashboard availability | 99.5% monthly | Excludes scheduled maintenance |
| NFR-AVAIL-04 | Notification dispatcher availability | 99.9% monthly for L1 channels | L1 cannot be degraded |
| NFR-AVAIL-05 | Failure tolerance — partial sync | Report accepted; media retried | Per AC-OFF-03 |
| NFR-AVAIL-06 | Failure tolerance — phone tree fallback | Available when push + SMS both fail | Per AC-NOT-02 |
| NFR-AVAIL-07 | Failure tolerance — SLA engine restart | In-flight SLA timers are recovered from persistent `sla_clock` rows within 5 minutes of restart | Operational test |
| NFR-AVAIL-08 | Failure tolerance — reconciliation job | Hourly; missed runs are detected and re-fired within 30 minutes | Job-monitoring log |

### 16.4 Security

| NFR ID | Requirement | Target | Notes |
|--------|-------------|--------|-------|
| NFR-SEC-01 | Data encryption at rest (case data) | AES-256 | Per Master PRD |
| NFR-SEC-02 | Data encryption in transit | TLS 1.2+ | All client-server and server-internal |
| NFR-SEC-03 | Reporter-identifying columns encrypted with key held by separate security officer | Enforced at column level | Per §9.7 |
| NFR-SEC-04 | Role-based access control (RBAC) | Enforced at API gateway and DB | Per §14 RACI |
| NFR-SEC-05 | Audit-log immutability (case_state_log, identity_access_audit, evidence_export_log) | DB role has INSERT-only; UPDATE/DELETE denied at schema level | Per §12.3 |
| NFR-SEC-06 | Dual-control on identity unmask | Compliance + Plant Manager OR Compliance + COO | Per §9.4 |
| NFR-SEC-07 | Anti-retaliation cross-incident reporter visibility | Restricted to Compliance Officer; logged on every access | Per §9.6 |
| NFR-SEC-08 | Evidence protection (chain of custody, hash recompute on access) | Mandatory on every evidence read | Per §3.4 |
| NFR-SEC-09 | Mobile-device local storage encryption | AES-256 | Per Epic 1 §3.5 |
| NFR-SEC-10 | MDM remote-wipe support | Enforced for all enrolled devices | Per §8.6 |
| NFR-SEC-11 | Secrets management (DB credentials, signing keys) | HSM-backed or equivalent; no plaintext in config | Operational standard |
| NFR-SEC-12 | Pen-test cadence | Annual external + quarterly internal | Compliance calendar |

### 16.5 Scalability

| NFR ID | Requirement | Target | Notes |
|--------|-------------|--------|-------|
| NFR-SCALE-01 | Multiple factories supported | Up to 10 factories in v1; design must support multi-tenancy data partitioning | Per §7.1 (per-facility SLA) |
| NFR-SCALE-02 | Multiple locations per factory | Up to 20 locations per factory in v1 | GPS-based clustering remains accurate |
| NFR-SCALE-03 | Increasing incident volume | Tested up to 1M cases/year/factory | Performance regression test |
| NFR-SCALE-04 | Increasing user base | Tested up to 5,000 reporters/factory | RBAC evaluation latency target |
| NFR-SCALE-05 | Increasing audit-log volume | `identity_access_audit` partitioned monthly; queries against archived partitions remain < 5 s | Per §12.3 |
| NFR-SCALE-06 | Geographic distribution (PK + future multi-region) | DB replication model supports read replicas per region; write region authoritative | Future-state design |

### 16.6 Reliability

| NFR ID | Requirement | Target | Notes |
|--------|-------------|--------|-------|
| NFR-REL-01 | Event consistency (state transitions are atomic) | All-or-nothing; partial state is unrepresentable | DB transaction boundaries |
| NFR-REL-02 | Duplicate prevention (offline + near-simultaneous submissions) | Server-side dedup by `(device_id, device_submission_uuid)` | Per §8.6 |
| NFR-REL-03 | Idempotent state transitions | Re-applying the same transition is a no-op, not a duplicate row | Engine contract |
| NFR-REL-04 | Data recovery — RPO | ≤ 15 minutes | Backup cadence |
| NFR-REL-05 | Data recovery — RTO | ≤ 4 hours | DR runbook |
| NFR-REL-06 | Clock-source authority | Server time (UTC) is authoritative for SLA; device time is informational | Per §4.4 |
| NFR-REL-07 | Reconciliation accuracy | `RECONCILIATION_DRIFT` count is zero on healthy nights | Job-monitoring log |
| NFR-REL-08 | Audit-log durability | 11-nines (cloud-provider standard) for the audit partitions | Vendor SLA |

### 16.7 Additional Enterprise Quality Attributes

| Attribute | Requirement |
|-----------|-------------|
| **Observability** | All monitoring components emit structured logs, metrics, and traces; correlation IDs propagate from mobile submission to dashboard render. |
| **Maintainability** | SLA matrix, escalation rules, and notification templates are configuration-driven (not code changes). |
| **Internationalization** | All reporter- and supervisor-facing UI and notification text is bilingual (EN + UR); locale-aware date / number formatting. |
| **Accessibility** | All dashboards comply with WCAG 2.1 AA. Notifications support text + push; phone-tree voice calls in English with Urdu SMS follow-up. |
| **Configurability** | All thresholds, SLAs, escalation rules, and retention periods are governed by §18 Assumption & Configuration Governance. |

### 16.8 GrillMe Hardening — NFRs

| Challenge Raised | Resolution |
|------------------|------------|
| "What if mass-incident throughput (NFR-PERF-07) is breached in production?" | NFR-AVAIL-08 + NFR-REL-07 mandate automatic detection of missed reconciliation runs and self-healing retries. The mass-incident clustering rule (E-6) bounds notification load independently of submission throughput. |
| "What if a multi-tenant design (NFR-SCALE-01) is not implemented in v1 but requested?" | v1 is single-tenant; the **data-partitioning key** (`facility_id`) is mandatory on every monitoring entity from day one, so multi-tenant migration is a configuration change, not a re-architecture. |
| "What if HSM-backed secrets (NFR-SEC-11) are not available at deployment?" | A documented exception path is permitted for the first 90 days, with **explicit risk acceptance** from the COO recorded in the SoD exception register. |
| "What if RPO of 15 minutes (NFR-REL-04) is unattainable on the chosen cloud tier?" | Tier selection is governed by §18. If the chosen tier cannot meet the NFR, the NFR is renegotiated **upward** (more frequent backup) **before** the tier is selected — not the other way around. |

---

## 17. Operational KPI Reference

### 17.1 Purpose

This section is the **single source of truth** for every operational KPI referenced anywhere in this specification or in the dashboards. Each KPI has a fixed name, calculation method, owner, and review frequency. Adding or modifying a KPI requires a change to this section.

### 17.2 KPI Catalog

| KPI Name | Purpose | Calculation Method | Owner | Review Frequency |
|----------|---------|--------------------|-------|------------------|
| **SLA Compliance %** | Headline timeliness measure | Count of cases that did **not** breach any active SLA clock in the period, divided by total cases reaching a terminal SLA state in the same period. Excludes cases with legitimate operational-hours pauses. | Plant Manager | Daily (operational), Weekly (governance) |
| **Average Response Time** (Triage Latency) | Operational responsiveness of the triage layer | Mean of `(TRIAGED.server_timestamp − SUBMITTED.server_timestamp)` across cases reaching `TRIAGED` in the period. Reported per severity. | Plant Manager | Daily |
| **Average Resolution Time** | Operational throughput of the resolver layer | Mean of `(RESOLVED.server_timestamp − ASSIGNED.server_timestamp)` across cases reaching `RESOLVED` in the period. Reported per severity and per category. | Resolver function lead | Weekly |
| **Open Incident Aging** | Backlog and stale-state visibility | Histogram of currently-open cases bucketed by `(now − SUBMITTED.server_timestamp)`: 0–2h, 2–8h, 8–24h, 1–7d, 7–30d, >30d. | Supervisor (operational), Plant Manager (governance) | Real-time (status board) |
| **Escalation Count** | Volume of operational escalations | Count of `escalation_event` rows in the period, broken down by `rule_id` (E-1 to E-6). | Plant Manager | Daily |
| **Reopened Incident Rate** | Quality of closure and adequacy of resolution | Count of `REOPENED` transitions in the period divided by count of `CLOSED` transitions in the same period. | Compliance Officer | Monthly |
| **Sync Failure Rate** | Mobile + server integration health | Count of sync attempts that ended in `SYNC_FAIL` or `RECONCILIATION_DRIFT` in the period, divided by total sync attempts. | IT Operations | Daily |
| **Evidence Completion Rate** | Reporting quality and triage readiness | Count of cases in `TRIAGED` state with at least one non-text evidence artifact (photo / audio / video) divided by total cases reaching `TRIAGED` in the period. | EHS Officer (for L1/L2), Supervisor (for L3/L4) | Weekly |
| **Anonymous + Confidential Share** | Reporter trust signal | Count of anonymous + confidential submissions in the period divided by total submissions in the period. | Compliance Officer | Quarterly |
| **Anti-Retaliation Pattern Review Queue Size** | Compliance attention demand | Count of "patterns detected — review recommended" items awaiting Compliance Officer review. | Compliance Officer | Weekly |
| **Identity-Access Audit Anomalies** | Privacy and SoD adherence | Count of audit-log entries matching anomaly rules (e.g., same actor viewing > 5 reporter IDs in 24h). | Compliance Officer | Weekly |
| **Reporter Participation %** | Adoption signal | Count of distinct reporters with at least one submission in the period divided by total active employees. | Plant Manager | Monthly |

### 17.3 KPI Quality Rules

- **No KPI without an owner.** A KPI without a designated owner is not promotable to a dashboard.
- **No KPI without a calculation method.** A KPI whose calculation is not in this table may not be cited in any report.
- **No KPI without a review frequency.** A KPI that is not reviewed is theatre.
- **No punitive league tables.** Per §5.4, owner-level rankings are forbidden. Aggregated per-owner metrics are surfaced to the owner and their manager only.
- **No orphan KPIs on dashboards.** Every dashboard element in §10 must be traceable to a row in §17.2.

### 17.4 GrillMe Hardening — KPI Framework

| Challenge Raised | Resolution |
|------------------|------------|
| "What if two KPIs give contradictory signals (e.g., SLA Compliance % is 99% but Anonymous Share is dropping)?" | KPIs are interpreted as a **portfolio**, never in isolation. The Weekly KPI Scorecard (R-GV-01) includes a **narrative interpretation** section owned by the COO, not just a number dump. |
| "What if a KPI definition is changed retroactively, invalidating historical comparisons?" | Every KPI carries a `kpi_definition_version` aligned to the active `sla_matrix_version`. Historical numbers are never re-stated under a new definition. |
| "What if a KPI is gamed (e.g., triagers mark cases TRIAGED in 1 minute to game Average Response Time)?" | Average Response Time is **median-and-p90-and-p99**, not just mean; gaming the median requires consistent effort across the distribution, which is materially harder. The Compliance Officer reviews triage-fast outliers monthly. |

---

## 18. Assumption & Configuration Governance

### 18.1 Purpose

This section **disambiguates** three classes of statements in this specification:

- **A. Epic Mandatory Requirements** — derived directly from Epic 1, no business discretion
- **B. Default Recommendations** — reasonable defaults proposed by the spec author, subject to business sign-off
- **C. Configurable Business Parameters** — values that the business is expected to tune over time, never fixed in code

Misreading a **B** as an **A** has historically caused over-engineering; misreading a **C** as an **B** has caused friction when the business wants to change a value without a code change. This section makes the distinction explicit and binds the implementation.

### 18.2 Class Definitions

| Class | Symbol | Treatment in Implementation | Change Mechanism |
|-------|--------|-----------------------------|------------------|
| **A. Epic Mandatory Requirement** | **[Epic]** | Hard-coded behavior; deviating requires a PRD change. | Epic / PRD change request |
| **B. Default Recommendation** | **[Default]** | Shipped as the initial value; changeable via §18.4. | Config change with named-owner sign-off |
| **C. Configurable Business Parameter** | **[Configurable]** | Exposed in the configuration UI; business owns the value. | Self-service by the named owner |

### 18.3 Class Assignment of Key Items

| Item | Class | Rationale |
|------|-------|-----------|
| Three reporting modes (Manual, Anonymous, Confidential) | **[Epic]** | Mandated by Epic 1 §3. |
| Bilingual support (EN + UR) | **[Epic]** | Mandated by Epic 1 §3.6. |
| 14-step submission flow | **[Epic]** | Mandated by Epic 1 §6.1. |
| 10 photos / 30s video per report | **[Epic]** | Mandated by Epic 1 §7. |
| GPS capture on submission | **[Epic]** | Mandated by Epic 1 §3.4. |
| Offline-first storage | **[Epic]** | Mandated by Epic 1 §3.5. |
| Voice-to-text for description | **[Epic]** | Mandated by Epic 1 §6.4. |
| Default SLA matrix (L1=15min triage … L4=24h triage) | **[Default]** | Reasonable starting point; business to ratify. |
| 2-hour unassigned-urgent threshold | **[Default]** | Reasonable; business to ratify. |
| 7-day PENDING_EVIDENCE cap | **[Default]** | Reasonable; business to ratify. |
| 5-minute SLA grace window (L2–L4) | **[Default]** | Reasonable; business to ratify. |
| 1-minute SLA grace window (L1) | **[Default]** | Reasonable; business to ratify. |
| 25% / 50% idle-clock thresholds | **[Default]** | Reasonable; business to ratify. |
| **SLA duration** (per severity / per category / per shift) | **[Configurable]** | Business-owned; tunable per §7. |
| **Escalation thresholds** (timing, rule conditions) | **[Configurable]** | Business-owned; tunable per §7. |
| **Retention period** (audit logs, evidence, cases) | **[Configurable]** | Business-owned; constrained by legal minimums. |
| **Dashboard refresh interval** (Executive / Supervisor / Compliance) | **[Configurable]** | Business / IT-Ops owned. |
| **Notification rules** (channels, recipients, quiet hours) | **[Configurable]** | Per-recipient + business overrides. |
| Mass-incident cluster trigger (3+ similar in 1h) | **[Configurable]** | Default of 3+ in 1h; tunable. |
| Phone-tree fallback contact source (HR system) | **[Configurable]** | Default; Plant Manager may override. |
| Reporter-quality score visibility (never shown to reporter) | **[Default]** | Reasonable governance posture; business to ratify. |
| No punitive blocklist policy | **[Default]** | Reasonable; HR to ratify. |
| Dual-control on identity unmask | **[Default]** | Reasonable; Compliance + ExCo to ratify. |
| RACI matrix (§14) | **[Default]** | Authoritative proposal; HR + ExCo to ratify. |
| Performance NFRs (NFR-PERF-01 … 08) | **[Default]** | Reasonable engineering targets; ratified at design review. |
| Availability NFRs (NFR-AVAIL-01 … 08) | **[Default]** | Reasonable engineering targets; ratified at design review. |
| Security NFRs (NFR-SEC-01 … 12) | **[Default]** | Reasonable engineering targets; ratified at design review. |
| Scalability NFRs (NFR-SCALE-01 … 06) | **[Default]** | Reasonable engineering targets; ratified at design review. |
| Reliability NFRs (NFR-REL-01 … 08) | **[Default]** | Reasonable engineering targets; ratified at design review. |

### 18.4 Change-Management Workflow for **[Configurable]** Items

```
[Configurable] value proposed
        │
        ▼
Named owner in §18.3 reviews
        │
        ▼
Impact assessment (which dashboards / reports / SLAs are affected)
        │
        ▼
Dual approval (owner + at least one role from §14 RACI Activity 10)
        │
        ▼
sla_matrix_version (or equivalent) incremented
        │
        ▼
Change log entry written; audit log entry created
        │
        ▼
New value takes effect on the configured effective_from timestamp
```

### 18.5 Change-Management Workflow for **[Default]** Items

Same as §18.4, but the proposal must additionally include a **6-week trial** in staging or a single facility, with a written report-back to the original spec author.

### 18.6 GrillMe Hardening — Assumption Governance

| Challenge Raised | Resolution |
|------------------|------------|
| "What if a developer mis-tags a [Default] as [Epic] in code?" | The configuration UI exposes only **[Configurable]** items; **[Default]** items are surfaced in a separate "Defaults" tab with a clear "subject to business sign-off" label. Code reviews must include a tag-accuracy check. |
| "What if a [Configurable] change has unintended downstream effects?" | §18.4 mandates an impact assessment step. The change-management tool generates a dependency report (which dashboards, reports, escalation rules, and SLA clocks reference the value). |
| "What if business owners change [Default] values without a trial?" | §18.5 makes trials mandatory for [Default] changes; the change-management tool refuses to promote a [Default] change to production without a signed trial report. |
| "What if someone wants to change an [Epic] value?" | Epic / PRD change request is required; this spec is silent on the workflow (out of scope per §1.4). |

---

## 19. Requirement Traceability Matrix

### 19.1 Purpose

This matrix links every **Epic 1 requirement** to the **governance requirement** in this specification, to the **monitoring capability** that operationalizes it, and to the **implementation entity** in the §12 data model that persists it. Traceability is maintained **only with FactoryShield Reporter — Epic 1** (Reporting an Incident); no other source document is in scope.

### 19.2 Traceability Matrix

| Epic 1 Section | Epic Requirement (paraphrased) | Governance Requirement (this spec) | Monitoring Capability | Implementation Entity |
|----------------|--------------------------------|-----------------------------------|----------------------|------------------------|
| §3 (Modes) | Three reporting modes: Manual, Anonymous, Confidential | §9 Anonymous/Confidential Auditability; §14 RACI Activity 1 | Reporter-mode-aware UI; identity masking; identity escrow | `cases` (extended with `reporter_mode`), `identity_access_audit` |
| §3.2 (Anonymity guarantee) | Anonymous reports must not store reporter identity | §9.2 Anonymous Mode — Design | Anonymity test (AC-ANON-02); no reporter_id in DB; hashed device/IP | `cases` (no `reporter_id` for anonymous), one-way hash columns |
| §3.4 (Geolocation) | Auto-capture GPS lat/long | §3.1 Evidence Visibility; §10.3 Supervisor heatmap | GPS plausibility flag; geo-clustering | `cases.gps_lat`, `cases.gps_lng`; `vw_geo_cluster_24h` |
| §3.5 (Offline storage) | Local persistence of drafts + submissions; media stored locally until sync | §8 Offline Reporting & Sync Failure Monitoring; AC-OFF-01, 02, 03 | Pending-queue metrics; partial sync handling; reconciliation | Mobile local store (out of scope for server entities); `sync_health_event` |
| §3.6 (Multilingual) | Bilingual EN + UR support | §13.5 Accessibility; AC-NOT-06 | Bilingual notification templates; locale-aware UI | i18n tables (out of scope for monitoring entities) |
| §6 (14-step form) | Form fields, voice-to-text, severity hint, validation rules | §3.1 Evidence Visibility; §6.4 Reporter Quality Score | Form-completeness component of quality score; voice transcript stored | `cases.form_payload`, `cases.voice_transcript` |
| §7 (Submission + Server processing) | Submission to server; alerts to supervisors | §4 Response Time & Delay Tracking; §13 Notification Strategy; §2 Lifecycle | SLA clock starts at `SUBMITTED`; notifications fired; status board updated | `case_state_log`, `sla_clock`, `escalation_event` |
| §7 (Upload limits) | Max 10 photos, 30s video | §3.4 Evidence Integrity; AC-EVD-01 | Hash on upload; chain-of-custody log | `cases.evidence_artifacts`, `evidence_export_log` |
| §7 (Post-submission behavior) | Server-generated case ID; status updates | §2 Lifecycle; AC-INC-01 | System-generated ID; state transitions; audit | `cases.id`, `case_state_log` |
| §1 (iFar-Silexa scope) | Single-plant pilot in v1 | §1.3 Audience; §7.1 Why Configurable; NFR-SCALE-01 | Single-tenant v1; multi-tenant-ready partitioning | `facility_id` on all monitoring entities |
| §3.5 (Encryption at rest) | Mobile local data is encrypted | NFR-SEC-09; AC-OFF-05 | MDM remote-wipe; encrypted local store | Mobile OS + MDM (out of scope for server entities) |
| §3 (User roles) | Reporter / Supervisor / EHS / Compliance / Plant Manager | §14 RACI Matrix; NFR-SEC-04 | Role-based access control; dual-control on unmask | `users`, `roles`, RBAC layer; `identity_access_audit.co_signer_id` |

### 19.3 Governance Requirement → Epic Cross-Reference (Reverse View)

| Governance Requirement | Referenced In Epic 1 | Referenced In Other Sections |
|------------------------|----------------------|------------------------------|
| Offline sync handling | §3.5 | §8, AC-OFF-*, NFR-AVAIL-01/02/05 |
| Anonymous-mode audit | §3, §3.2 | §9, AC-ANON-*, NFR-SEC-03/07 |
| SLA tracking | §3, §7 | §4, §7, AC-SLA-*, §17 KPI "SLA Compliance %" |
| Evidence integrity | §6, §7 | §3, AC-EVD-*, NFR-SEC-08 |
| Lifecycle states | §3.5, §7 | §2, AC-INC-*, §12.1.1 `case_state_log` |
| Notifications | §7 | §13, AC-NOT-* |
| Role-based access | §3 | §14, NFR-SEC-04, AC-DASH-05 |
| Multilingual support | §3.6 | §13.5, AC-NOT-06 |

### 19.4 GrillMe Hardening — Traceability

| Challenge Raised | Resolution |
|------------------|------------|
| "What if an Epic requirement is added in a future revision that has no governance coverage in this spec?" | A **traceability coverage check** is run at every PRD change. Any Epic requirement without a row in §19.2 triggers a **spec update obligation** before the Epic change can be released. |
| "What if a governance capability exists in this spec that is not traceable to an Epic requirement (i.e., a 'gold-plated' addition)?" | Such capabilities are explicitly listed in **§19.5 — Governance-Only Capabilities** for transparency, and are flagged as **[Governance-Only]**. They are not removable by a future Epic change without an explicit decision. |
| "What if the data-model entity changes (e.g., a column rename) and traceability breaks?" | Every rename or migration must update §12 and §19 in the same change set. CI checks enforce referential integrity between the two sections. |

### 19.5 Governance-Only Capabilities (Not Derived from Epic 1)

The following capabilities in this specification are governance additions, **not** required by Epic 1. They are listed here for transparency and to prevent silent removal during Epic revisions.

| Capability | Spec Section | Why Added |
|------------|--------------|-----------|
| Operational KPI catalog | §17 | Required to make monitoring meaningful; Epic 1 does not define operational KPIs. |
| RACI matrix | §14 | Required for ownership clarity; Epic 1 does not define role accountability. |
| Non-functional requirements (NFRs) | §16 | Required for engineering quality; Epic 1 does not define NFRs. |
| Acceptance criteria (AC-*) | §15 | Required for engineering test design; Epic 1 does not define ACs. |
| Assumption & configuration governance | §18 | Required to distinguish hard / soft / configurable items; Epic 1 does not make this distinction. |
| Open questions register (Appendix A) | Appendix A | Carried forward from v1.0; pending business sign-off. |
| Identity-access audit log (separate from case log) | §9.5 | Required for SoD and anti-retaliation; Epic 1 does not specify the audit partition. |
| Mass-incident clustering | §4.4 | Required for notification DOS protection; Epic 1 does not specify clustering. |
| Phone-tree fallback for L1 | §13.5 | Required for SMS-gateway failure; Epic 1 does not specify voice fallback. |
| Reconciliation job (partial sync detection) | §8.5 | Required for offline resilience governance; Epic 1 does not specify server-side reconciliation. |

---

## Appendix A — Open Questions for Business Sign-Off

The following items were identified during the GrillMe review and require explicit business input before this spec is considered "frozen":

| # | Question | Default Assumption |
|---|----------|--------------------|
| OQ-1 | Is the "no punitive blocklist" stance on reporter quality (§6.4) acceptable to HR? | Yes — default applied. |
| OQ-2 | Should the Compliance Officer see all reporter identities, or only those under active anti-retaliation review? | Compliance sees all by default, masked in normal views; anti-retaliation mode unmasks. |
| OQ-3 | What is the maximum dwell time for `PENDING_EVIDENCE` before auto-escalation? | 7 calendar days (configurable per §7). |
| OQ-4 | Are mass-incident clusters to be visible to executives in real time, or only in post-event reports? | Real-time, on the Executive Dashboard as a single banner. |
| OQ-5 | Should anonymous-report SLA targets be *more lenient* than manual-report SLAs to compensate for the loss of clarifying back-and-forth? | Default: same SLA. Business to confirm. |
| OQ-6 | What is the policy for reporters who repeatedly file reports later determined to be non-incidents (e.g., 10 in a day, all L4)? | Default: no blocklist, but a "report-writing guidance" prompt is shown on the *next* submission. |
| OQ-7 | For the phone-tree fallback (E-2), what is the source of truth for after-hours contact numbers? | HR system, synced nightly; manual override by Plant Manager permitted. |

---

## Appendix B — Spec-to-Epic Traceability

| Spec Section | Epic 1 Reference |
|--------------|------------------|
| §2 Lifecycle | §3.5 (offline storage), §7 (post-submission behavior) |
| §3 Evidence | §6 (form fields), §7 (upload limits) |
| §4 Timing | §3 (timing rationale), §7 |
| §5 Responsibility | §7 (server-side processing) |
| §8 Offline | §3.5 (offline-first storage) |
| §9 Anonymity | §3 (three reporting modes), §3.2 (anonymity guarantee) |
| §13 Notifications | §7 (server-side processing and alerts) |
| §14 RACI Matrix | §3 (User roles) — derived, see §19.5 |
| §15 Acceptance Criteria | All sections — engineering test design |
| §16 NFRs | §3.5 (encryption at rest), implicit quality requirements |
| §17 KPI Reference | Operational layer — derived, see §19.5 |
| §18 Assumption & Configuration Governance | All sections — clarifies Epic vs. Default vs. Configurable |
| §19 Traceability Matrix | Authoritative cross-reference (this spec → Epic 1) |

---

## Appendix C — v1.1 Final GrillMe Hardening Review

This appendix documents the **second-pass Socratic review** performed on the v1.1 expanded specification. The objective was to challenge ownership completeness, hidden operational risks, unmonitored incident states, SLA loopholes, audit gaps, security gaps, offline failure scenarios, notification failures, and data-consistency issues. Each challenge is paired with the **specific section that resolves it**, demonstrating that the v1.1 specification is closed-loop rather than aspirational.

### C.1 Ownership Completeness

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| Is every governance step in the §14 RACI matrix assigned exactly one **A** (Accountable)? | §14.2 RACI Discipline Rule enforces "exactly one A per row" with quarterly Compliance review. |
| What if a role is vacant (night-shift Resolver, EHS on leave)? | §14.5: each row has a named backup; the activity **A** defaults to the next escalation level (E-2 fallback chain) if both are unavailable. |
| What if a small plant has no separate EHS Officer? | §14.5: role-consolidation rules permit one individual holding multiple columns, documented in the Plant Governance Charter. |
| What if the Reporter is the only person who saw the incident and is also the natural Resolver? | §14.5: `self_report` flag excludes the Reporter from the Resolver roster for that case. |
| Does the RACI remain valid after an HR re-org? | §14.5: quarterly RACI review is triggered by any role-architecture change. |

### C.2 Hidden Operational Risks

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| What if a "CLOSED" case is actually still open in the field (e.g., recurring leak)? | §2.3 GrillMe: a `REOPENED` transition is permitted from `CLOSED` only, with mandatory justification; KPI "Reopened Incident Rate" surfaces the pattern. |
| What if Plant Manager is on leave and L1 escalations have no human receiver? | §7.4: E-2 has a 4-step fallback chain (on-duty EHS → backup EHS → Plant Manager → COO); AC-ESC-01 codifies this. |
| What if Compliance Officer's unmask action is challenged in court as improper? | §9.4 dual-control + §9.5 immutable audit log + §14 RACI Activity 10 audit review create a defensible chain. |
| What if the SLA matrix is silently changed to mask a breach? | §7.2 + §12.1.6: SLA matrix is versioned; the version active at submission is bound to the case forever. Re-evaluating a closed case under a new matrix is analytical-only. |
| What if a power user files 100 reports/day to flood the system? | §6.4: reporter-quality score surfaces a "complete your report" hint; §17.3 forbids punitive league tables; KPI framework detects the pattern without victimizing the user. |

### C.3 Unmonitored Incident States

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| Is every state in §2.1 covered by at least one monitoring capability? | Each state is referenced in §6 (Status Board), §13 (Notification Rules), or §17 (KPI catalog). `PENDING_EVIDENCE`, `REJECTED`, `WITHDRAWN`, and `REOPENED` are explicitly handled in §2.3 and §6. |
| Is `DRAFT` intentionally invisible? | §2.1: yes — drafts are invisible to management by design (anti-retaliation per Epic 1 §1). |
| Is `SUBMITTED_LOCAL` monitored despite being on-device? | §8.2 / §8.3: pending-queue metrics and per-device sync-health are part of the monitoring surface. |
| Is the transition between `IN_PROGRESS` and `PENDING_EVIDENCE` monitored for gaming? | §4.4: PENDING_EVIDENCE frequency per owner is tracked (§5.4); 7-day cap prevents indefinite pause. |

### C.4 SLA Loopholes

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| Could an owner "pause" the SLA indefinitely by toggling PENDING_EVIDENCE? | §4.1 + §4.4: PENDING_EVIDENCE dwell is capped at 7 days; per-owner frequency is tracked; idle clock is *paused* not *reset*. |
| Could a triager game Average Response Time by rushing triage? | §17.4: KPI is reported as median + p90 + p99, not just mean; Compliance Officer reviews triage-fast outliers monthly. |
| Could a coordinator mask a breach by reassigning to a slow worker? | §4.1 + AC-SLA-03: reassignment adds +50% of remaining time **capped at the original `resolution_due_at`** — the breach clock never extends beyond the original target. |
| Could a manager mute a notification to avoid a breach alert? | §7.4: escalation rules cannot be muted at user level; only Compliance Officer can pause with documented reason, and the pause is itself logged. |
| Could a 1-minute SLA miss be weaponized as a breach? | §4.4 + AC-SLA-01: 5-minute grace window (1-minute for L1) absorbs transient blips without losing the integrity of the measure. |

### C.5 Audit Gaps

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| Could a DB administrator edit the audit log directly? | §12.3: DB role has INSERT-only on `case_state_log`, `identity_access_audit`, and `evidence_export_log`; UPDATE/DELETE denied at schema level. |
| Could a Compliance Officer with DB access bypass the unmask audit? | §9.7: reporter-identifying columns are encrypted with a key held by a separate security officer; DB access alone does not reveal plaintext. |
| Could a malicious Compliance Officer unmask without a co-signer? | §9.4 + AC-ANON-05: dual-control is mandatory; the immutable audit log is replicated to a separate storage tier that Compliance cannot write to. |
| Could a case be "disappeared" by force-closing? | §2.2 + §3.5: state transitions are append-only; rejected cases are archived, not deleted; the case ID is preserved across reopen. |
| Could identity-access anomalies go unnoticed? | §10.4 Dashboard element #3 + §17.2 KPI "Identity-Access Audit Anomalies" + §9.5 weekly Compliance review. |

### C.6 Security Gaps

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| Is encryption at rest enforced for both server and mobile? | NFR-SEC-01 (AES-256 at rest) + NFR-SEC-09 (mobile local encryption) + NFR-SEC-02 (TLS 1.2+ in transit). |
| Could a stolen device expose unsubmitted drafts? | AC-OFF-05: MDM remote-wipe erases local data within 5 minutes; data is encrypted at rest on the device. |
| Could RBAC be bypassed by direct API access? | NFR-SEC-04: RBAC enforced at API gateway **and** DB layer (defense in depth). |
| Could a backdoor account be created? | NFR-SEC-11: secrets management is HSM-backed with no plaintext in config; account creation is itself logged. |
| Could pen-testing gaps allow unnoticed vulnerabilities? | NFR-SEC-12: annual external + quarterly internal pen-tests. |

### C.7 Offline Failure Scenarios

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| What if the report syncs but the media fails (partial sync)? | §8.5 + AC-OFF-03: report is accepted with `media_partial = true`; reconciliation job runs hourly; auto-retry for 72h. |
| What if media is large (e.g., 30s video) and network is slow? | §8.2: queue persists on device up to 72h; partial failures are retried independently of the report record. |
| What if a device is offline for 3+ days? | §8.3: per-device `last_sync_at` triggers amber at 24h, red at 48h; user-prompt at 7 days; IT-Ops review at 30 days. |
| What if a device is lost with 10 unsynced reports? | §8.6 + AC-OFF-05: encryption at rest + MDM remote-wipe. |
| What if two devices submit near-identical reports offline? | §8.6: server-side dedup by `(device_id, device_submission_uuid)`; content similarity is also checked. |
| What if the MNO is down for the whole region? | §8.4: MNO-aware stale-state alerts distinguish "no network" (expected) from "sync failing" (alarm). |

### C.8 Notification Failures

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| What if the push channel is unacknowledged for an L1? | §13.5 + AC-NOT-02: SMS fires at 60s unack; phone-tree voice at 120s unack. |
| What if the SMS gateway is down? | §13.5: phone-tree fallback uses on-prem SIP gateway, no internet dependency. |
| What if the recipient is on leave? | §13.5: notifications auto-route to coverage proxy; original recipient receives digest on return. |
| What if a flood of L1s becomes a notification DOS? | §4.4: mass-incident clustering collapses notifications to one per cluster. |
| What if the recipient cannot read English? | §13.5 + AC-NOT-06: substantive content in EN + UR; voice calls in English with Urdu SMS follow-up. |
| What if a user mutes notifications? | §13.5: L1 notifications cannot be muted; they must reach at least one verified channel. |

### C.9 Data Consistency Issues

| Challenge Raised | Resolution in Spec |
|------------------|--------------------|
| What if the server clock drifts? | §4.4: all SLA times computed from server timestamps; device time is informational. |
| What if a state transition is partially committed? | NFR-REL-01: state transitions are atomic; partial state is unrepresentable. |
| What if the same transition is replayed? | NFR-REL-03: transitions are idempotent; re-applying is a no-op. |
| What if two devices report the same incident? | §6.5 + NFR-REL-02: server-side dedup by device_id + device_submission_uuid; content similarity check. |
| What if the SLA engine is restarted mid-day? | NFR-AVAIL-07: in-flight SLA timers are recovered from persistent `sla_clock` rows within 5 minutes. |
| What if the reconciliation job is missed? | NFR-AVAIL-08: missed runs are detected and re-fired within 30 minutes. |
| What if `identity_access_audit` grows unboundedly? | §12.3: monthly partitioning; archived partitions remain queryable. |
| What if a case is reopened years later? | §12.3: `sla_clock` is bound to `sla_matrix_version` at submission; reopen is a new event that does not re-derive SLAs. |

### C.10 Resolution Coverage Map

The table below summarizes where each GrillMe challenge category is resolved in the v1.1 specification.

| Challenge Category | Primary Resolutions | Supporting Resolutions |
|--------------------|---------------------|------------------------|
| Ownership completeness | §14 (RACI), §5 (Responsibility) | §10 (Dashboards), §17 (KPIs) |
| Hidden operational risks | §7 (Escalation), §9 (Identity Escrow) | §12 (Data Model), §6 (Status Monitoring) |
| Unmonitored incident states | §6 (Status), §13 (Notifications), §17 (KPIs) | §2 (Lifecycle), §8 (Offline) |
| SLA loopholes | §4 (Timing), §17 (KPIs) | §7 (SLA Config), §12 (Data Model) |
| Audit gaps | §9 (Identity Audit), §12 (Data Model) | §3 (Evidence), §14 (RACI Activity 10) |
| Security gaps | NFR-SEC-* (all 12) | §9 (Anonymity), §3 (Evidence) |
| Offline failure scenarios | §8 (Offline), AC-OFF-* | §6 (Status), §13 (Notifications) |
| Notification failures | §13 (Notifications), AC-NOT-* | §4 (Timing), §7 (Escalation) |
| Data consistency | NFR-REL-* (all 8), §12 (Data Model) | §4 (Clock authority), §7 (SLA matrix versioning) |

### C.11 v1.1 Submission Readiness Statement

The v1.1 specification has been reviewed against the categories above. For every challenge category, at least one resolution exists in the spec, and every resolution is itself a testable Acceptance Criterion (AC-INC-*, AC-SLA-*, AC-ESC-*, AC-OFF-*, AC-EVD-*, AC-ANON-*, AC-DASH-*, AC-NOT-*) or a measurable NFR (NFR-PERF-*, NFR-AVAIL-*, NFR-SEC-*, NFR-SCALE-*, NFR-REL-*). The specification is therefore **closed-loop** (every requirement has a measurable outcome), **traceable** (§19 maps every governance requirement back to Epic 1), and **governable** (§17 KPI catalog + §14 RACI matrix + §18 Configuration Governance ensure nothing is unowned). It is fit for **stakeholder submission, engineering implementation, and compliance review**.

---

**End of Specification — FactoryShield Incident Monitoring & Operational Governance Specification v1.1**
