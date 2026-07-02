# FactoryShield — API Contracts: Approver Workflow

## Document Scope

This specification defines the **REST API contracts** for the **Approver Workflow** of the FactoryShield `.NET 10` Web API built on **Clean Architecture**:

1. **Claim Incident** — Approver explicitly claims an incident before acting on it.
2. **Make Decision** — Approver issues one of three outcomes: **Approve**, **Soft Reject**, or **Hard Reject (Confirmed False / Malicious)**.
3. **Manual Escalation** — Approver escalates a case to the next configured level/role.

The system is a **Universal Factory Incident Management System**. Optional industry-specific context (e.g., the `rmg_context` block in `api-contracts-incident.md` for garments) may be carried through these endpoints as a non-mandatory payload, but **must never be required** for the Approver workflow to succeed. Fields that originate from the Reporter side (category, severity, reporter visibility) are honored here as configured at submit / triage time and are not re-validated against any industry taxonomy.

This document is derived from, and must remain consistent with:

- `FactoryShield_Approver_Epic_2.md` — Approver user journeys, US-2 (Claim), US-4 (Approve), US-5 (Reject Soft / Hard), US-7 (Manual Escalate), US-11 (Audit Trail).
- `FactoryShield_Monitoring_Governance_Spec_v1.2.md` — Lifecycle model (§2.1, §2.4, §2.5), audit posture (§3.4, §12.3), anonymous / confidential handling (§9), and `cases` data model (§12.1).
- `api-contracts-incident.md` — Architectural conventions (Clean Architecture, error envelope, idempotency, optimistic concurrency), and the data shape that produces the `incidentId` referenced here.

Endpoints outside this scope (initial triage, merge, request-info, investigation, CAPA, identity unmask, reporter follow-up, attachment binary upload, regulator exports) are documented separately.

---

## 1. Architectural Conventions

### 1.1 Clean Architecture Layout (Reaffirmed)

```
src/backend/
├── FactoryShield.Api              # Controllers, Middleware, Filters
├── FactoryShield.Application      # Use Cases, DTOs, Validators
├── FactoryShield.Domain           # Entities, Value Objects, Domain Events
└── FactoryShield.Infrastructure   # EF Core, Repositories, External Services
```

The Approver use cases (`ClaimIncident`, `DecideIncident`, `EscalateIncident`) live in `Application`. State-machine rules, optimistic-concurrency tokens (`cases.version`), and audit invariants live in `Domain`. Controllers expose only the contracts below.

### 1.2 Base URL, Versioning, Content-Type

- **Base URL**: `https://api.factoryshield.internal/{tenant}/v1`
- **Versioning**: URI segment (`v1`); breaking changes increment the segment.
- **Content-Type**: `application/json; charset=utf-8` for all request and response bodies.
- **Date/Time format**: ISO-8601 with timezone offset; UTC normalized on the server (e.g., `2026-07-01T08:14:23Z`).
- **ID format**: UUID v4 strings unless otherwise noted.

### 1.3 Authentication & Authorization

All endpoints require TLS 1.2+ and pass through the centralized `CorrelationIdMiddleware` (`X-Correlation-Id` request/response header).

| Channel | Mechanism |
|---------|-----------|
| Approver (Supervisor, Safety Officer, Compliance Officer, Plant Manager) | Bearer JWT (`Authorization: Bearer <token>`) — claims: `sub`, `tenant_id`, `roles[]`, `facility_id`, `approval_level`. Role gates per §1.3.1. |
| Cross-level override | A higher-`approval_level` Approver may act at a lower-level case; doing so auto-escalates the case to the caller's level. |

#### 1.3.1 Approver Role Matrix

Roles authorized for these endpoints, with the activities each is permitted to perform, derived from `FactoryShield_Approver_Epic_2.md` US-2 / US-4 / US-5 / US-7 and the Monitoring Spec §14 RACI (Activities 2, 3, 14).

| Activity | `SUPERVISOR` | `SAFETY_OFFICER` | `COMPLIANCE_OFFICER` | `PLANT_MANAGER` | `RESOLVER` | `REPORTER` |
|----------|:------------:|:----------------:|:--------------------:|:---------------:|:----------:|:----------:|
| Claim Incident (`POST /claim`) | R (L1 default) | R (cases routed to safety) | R (cases routed to compliance) | R (override / tiebreak) | — | — |
| Decide: Approve (`/decide`) | R | R (safety-routed) | R (compliance-routed) | R (override) | — | — |
| Decide: Soft Reject (`/decide`) | R | R | R | R | — | — |
| Decide: Hard Reject — Confirmed False / Malicious (`/decide`) | R | R (safety-routed) | R (compliance-routed) | R (override) | — | — |
| Manual Escalate (`/escalate`) | R | R | R | R | — | — |

**Authorization rules:**

- Every Approver endpoint checks `caller.approval_level ≥ case.routed_to_level`. A higher-level caller auto-escalates the case to that level (per Approver US-7 AC-3) and the response carries `autoEscalated: true`.
- **Hard Reject (`HARD_REJECT_CONFIRMED_FALSE`)** additionally requires `caller.roles[]` to contain a `CONFIRM_FALSE_REJECT` permission. By default this permission is granted to all Approver roles listed above; facilities may restrict it to `COMPLIANCE_OFFICER` and `PLANT_MANAGER` only.
- **Cross-cutting access:** every endpoint also enforces case visibility (`CallerHasCaseVisibility`); otherwise returns **HTTP 404** (information-hiding per Monitoring §3.1–§3.3).
- **Confidentiality inheritance:** reporter identity / contact remains masked per the case's `reportingMode` for callers lacking unmask permission (see §1.8).

### 1.4 Common Error Envelope

All non-2xx responses use the same RFC 7807-inspired envelope as `api-contracts-incident.md`:

```json
{
  "type": "https://errors.factoryshield/validation",
  "title": "Validation failed",
  "status": 422,
  "detail": "One or more fields failed validation.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/decide",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "field": "severity.previousValue", "code": "MISMATCH", "message": "previousValue 'LOW' does not match the on-record value 'MEDIUM'." }
  ]
}
```

### 1.5 Idempotency

All mutating endpoints **require** an `Idempotency-Key` UUID header. The server caches the response keyed by `(route, identity, idempotency-key)` for **24 hours**. Re-using the same key with a different payload returns **HTTP 409**.

### 1.6 Optimistic Concurrency

Every mutation accepts `expectedVersion` in the body, matching `cases.version`. Mismatch returns **HTTP 409 Conflict** with the current state echoed in the response so the client may refetch via `GET /v1/incidents/{id}` and retry.

### 1.7 Audit & Logging

Every mutation emits an immutable `case_state_log` row (Monitoring §12.1.1) plus, where applicable, an `escalation_event` (§12.1.4) or `identity_access_audit` (§9.5) row. Audit tables are INSERT-only at the DB role level. Each row carries `actor_id`, `actor_role_at_time_of_change`, `server_timestamp` (authoritative), and a JSON `metadata_json` payload.

### 1.8 Confidentiality Inheritance

| `reportingMode` (set at submit) | Behavior on these endpoints |
|---------------------------------|------------------------------|
| `NORMAL` | All Approvers with case visibility see full reporter details. |
| `CONFIDENTIAL` | `SUPERVISOR` and `SAFETY_OFFICER` see content with reporter masked as `"Reporter A"`. `COMPLIANCE_OFFICER` and `PLANT_MANAGER` see unmasked identity; any unmasked read is logged in `identity_access_audit`. |
| `ANONYMOUS_GUEST` / `ANONYMOUS_QR` | No reporter identity exists; all endpoints render the incident without reporter-linked fields. |

---

## 2. Data Contracts — Shared Enumerations

These enum values are normative. Where a value already exists in `api-contracts-incident.md`, the values are unchanged.

```jsonc
// Case state (Monitoring §2.1)
"DRAFT" | "SUBMITTED" | "SUBMITTED_LOCAL" | "TRIAGED" | "ASSIGNED"
| "IN_PROGRESS" | "PENDING_EVIDENCE" | "INVESTIGATION" | "RCA_REVIEW"
| "CAPA_EXECUTION" | "VERIFICATION" | "RESOLVED" | "CLOSED"
| "REJECTED" | "WITHDRAWN" | "REOPENED"

// Severity (universal; not L1–L4 — keep factory-agnostic naming)
"LOW" | "MEDIUM" | "HIGH" | "CRITICAL"

// Incident category (factory-configurable subset; defaults below)
"SAFETY" | "QUALITY" | "MAINTENANCE" | "ENVIRONMENT" | "SECURITY"
| "GRIEVANCE" | "SUGGESTION" | "OTHER"

// Approver decision (Approver US-4 / US-5)
"APPROVE" | "SOFT_REJECT" | "HARD_REJECT_CONFIRMED_FALSE"

// Rejection category (Approver US-5)
"INSUFFICIENT_DETAIL" | "MISCATEGORIZED" | "NOT_AN_INCIDENT"
| "DUPLICATE_OF_OTHER" | "CONFIRMED_FALSE_REPORT" | "MALICIOUS_REPORT" | "OTHER"

// Claim release reason (Approver US-2)
"MANUAL_RELEASE_BY_OWNER" | "CLAIM_TIMEOUT_AUTO" | "DECISION_COMPLETED"
| "SLA_AUTO_ESCALATION" | "REASSIGNED" | "MERGED_INTO_PRIMARY"

// Escalation source (Approver US-7)
"MANUAL_OVERRIDE" | "SLA_AUTO"

// SLA stage (universal)
"HEALTHY" | "WARNING" | "CRITICAL" | "BREACHED"

// Assignment mode (universal)
"MANUAL" | "AUTO_ROUTED"

// ReportingMode (inherited from Reporter Epic; controls visibility)
"NORMAL" | "CONFIDENTIAL" | "ANONYMOUS_GUEST" | "ANONYMOUS_QR"
```

**Universal-factory note.** The previously referenced `RmgSubCategory` / `RmgDepartment` enums are **optional** secondary dimensions for garments / RMG deployments. They may be carried through as nullable fields where industry templates are configured, but are **never required** by the Approver contracts.

---

## 3. Endpoint Catalog

| # | Method | Route | Persona | Purpose |
|---|--------|-------|---------|---------|
| 1 | `POST` | `/v1/incidents/{incidentId}/claim` | Approver | Claim an incident before deciding on it (Approver US-2). |
| 2 | `POST` | `/v1/incidents/{incidentId}/decide` | Approver | Make a decision: Approve, Soft Reject, or Hard Reject (Approver US-4 / US-5). |
| 3 | `POST` | `/v1/incidents/{incidentId}/escalate` | Approver | Manual escalation (Approver US-7). |

---

## 4. Approver Workflow

### 4.1 `POST /v1/incidents/{incidentId}/claim`

**Purpose**: Explicitly claim an incident before any decision action can be taken (Approver Epic 2 US-2). Prevents two same-level Approvers from working the same case blind (US-2 AC-2). The endpoint is **idempotent for the same caller** — re-claiming by the current claim owner returns the existing claim unchanged.

- **Authorized Roles**: `SUPERVISOR`, `SAFETY_OFFICER`, `COMPLIANCE_OFFICER`, `PLANT_MANAGER` (see §1.3.1). The caller's `approval_level` must be `≥ case.routed_to_level`; a higher-level caller auto-escalates the case as a side effect.
- **Idempotency-Key**: required.
- **Pre-conditions**:
  - Incident is **not** in a terminal state (`CLOSED`, `REJECTED`, `MERGED_CLOSED`, `WITHDRAWN`).
  - Incident is **not** already claimed by another Approver at the same level. Higher-level claims are permitted and auto-escalate (US-7 AC-3).
- **Side effects**:
  - Inserts `case_state_log` row with `metadata_json.event_subtype = "INCIDENT_CLAIMED"`, `actor_id = caller`, `new_value = { claim_id, claim_timeout_minutes }`.
  - Sets `cases.claimed_by`, `cases.claimed_at`, `cases.claim_timeout_minutes`, and bumps `cases.version`.
  - If the caller is at a **higher** `approval_level` than `case.routed_to_level`, also writes a synthetic `ESCALATED` row (`escalation_source = MANUAL_OVERRIDE`, `escalation_level_delta = +1`) and updates `case.routed_to_level`.
  - Does **not** alter SLA clocks. The Triage / Assignment / Resolution clocks continue to run; the auto-release worker fires `claim_auto_released = true` after `claim_timeout_minutes` of inactivity (US-2 AC-3).
  - Fires notification per Monitoring §13.3: `trigger_event = STATUS_CHANGED` to **other** Approvers at the same level (so they see the case is no longer claimable); **not** to the Reporter.

**Request body**:

```json
{
  "expectedVersion": 5,
  "claimTimeoutMinutes": 60,
  "handoffHint": "Looking into QA findings before EOD.",
  "forceClaim": false
}
```

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `expectedVersion` | int | Yes | Optimistic concurrency; matches `cases.version`. Mismatch → **409 Conflict**. |
| `claimTimeoutMinutes` | int | No | Default **60** per Monitoring §18.3 `[Default]`. Allowed range: `5 ≤ x ≤ 240`. When the request exceeds the ceiling the server clamps to the closer bound and returns the effective value in the response. |
| `handoffHint` | string(500) | No | Free-text note visible only inside the case timeline (`case_state_log.metadata_json.handoff_hint`). Distinct from the post-decision `routing.handoffNote` (§4.2). |
| `forceClaim` | bool | No | **Admin / Compliance-only.** When `true`, the caller force-releases an existing claim from another Approver. Requires `FORCE_CLAIM_OVERRIDE` permission; otherwise returns **HTTP 403**. The forced release is logged with `claim_release_reason = "MANUAL_RELEASE_BY_OWNER"`, `metadata_json.actor_id_override = caller`, and an `identity_access_audit` row. |

**Response — 200 OK** (claim succeeded):

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "claimId": "cl_01J8ZQ9C0MX7K2N5V4T8W6RCLM1",
  "previousState": "TRIAGED",
  "currentState": "TRIAGED",
  "claimedBy": {
    "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI",
    "displayName": "Hamza Iqbal",
    "role": "SUPERVISOR",
    "approvalLevel": "L1"
  },
  "claimedAt": "2026-07-01T08:21:04Z",
  "claimExpiresAt": "2026-07-01T09:21:04Z",
  "claimTimeoutMinutes": 60,
  "autoEscalated": false,
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "triagedAt": "2026-07-01T08:23:11Z",
    "assignedAt": "2026-07-01T08:23:11Z",
    "routedTo": { "approvalLevel": "L1", "approverRole": "SUPERVISOR" },
    "claimedBy": { "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal", "claimedAt": "2026-07-01T08:21:04Z" },
    "slaStage": "HEALTHY",
    "slaRemainingSeconds": 13420
  },
  "auditEventIds": ["ae_01J8ZQ9C0MX7K2N5V4T8W6RAUD4"],
  "errors": []
}
```

| Response field | Type | Notes |
|----------------|------|-------|
| `claimId` | UUID | Server-generated. |
| `autoEscalated` | bool | `true` when the caller was at a higher `approval_level` than the case's current `routed_to_level`; the response's `lifecycle.routedTo` reflects the new level. |
| `claimExpiresAt` | timestamp | `claimedAt + claimTimeoutMinutes`. |
| `lifecycle.slaStage` | enum | One of `HEALTHY \| WARNING \| CRITICAL \| BREACHED`. |

**Response — 200 OK (idempotent re-claim by same owner)**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "claimId": "cl_01J8ZQ9C0MX7K2N5V4T8W6RCLM1",
  "claimedBy": { "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal", "role": "SUPERVISOR" },
  "claimedAt": "2026-07-01T08:21:04Z",
  "claimExpiresAt": "2026-07-01T09:21:04Z",
  "alreadyClaimedByCaller": true,
  "errors": []
}
```

**Failure modes**:

| Status | When |
|--------|------|
| **400** | Malformed JSON or missing `Idempotency-Key`. |
| **401 / 403** | Missing JWT, role not in §1.3.1, or `forceClaim = true` without `FORCE_CLAIM_OVERRIDE`. |
| **404** | Caller has no case visibility for this `incidentId` (information-hiding). |
| **409** | `expectedVersion` mismatch **OR** `Idempotency-Key` reused with a different payload hash **OR** the case is **already claimed by another same-level Approver** (response carries `code = "ALREADY_CLAIMED"` and the current owner). |
| **422** | `claimTimeoutMinutes` outside `[5, 240]`, or the case is in a terminal state. |
| **429** | Rate-limited (claim attempts per identity / minute). |

**Example 409 — already claimed**:

```json
{
  "type": "https://errors.factoryshield/claim-conflict",
  "title": "Already claimed",
  "status": 409,
  "detail": "This incident is currently claimed by another Approver at the same level.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/claim",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "code": "ALREADY_CLAIMED", "message": "Claimed by Asma Tariq (SAFETY_OFFICER) at 2026-07-01T08:18:55Z; expires at 2026-07-01T09:18:55Z." }
  ]
}
```

---

### 4.2 `POST /v1/incidents/{incidentId}/decide`

**Purpose**: Make an authoritative decision on a claimed (or auto-claimable, see below) incident: **Approve**, **Soft Reject**, or **Hard Reject (Confirmed False / Malicious)**. Consolidates Approver US-4 (Approve) and Approver US-5 (Reject Soft / Hard) into a single endpoint to remove ambiguity between decision types.

- **Authorized Roles**: `SUPERVISOR`, `SAFETY_OFFICER`, `COMPLIANCE_OFFICER`, `PLANT_MANAGER` (see §1.3.1). The caller's `approval_level` must be `≥ case.routed_to_level`.
  - For `decision = "HARD_REJECT_CONFIRMED_FALSE"`, the caller must additionally hold the `CONFIRM_FALSE_REJECT` permission (default-granted to the four roles above; configurable).
- **Idempotency-Key**: required.
- **Pre-conditions**:
  - Incident is **not** in a terminal state (`CLOSED`, `REJECTED`, `MERGED_CLOSED`, `WITHDRAWN`).
  - Incident is **claimed by the calling user**, **or** factory policy has `claim_on_decide = true` (the default per Monitoring §18.3 `[Default]`), in which case the decision auto-claims as a side effect and the response shows `autoClaimed: true`.
  - For `decision = "APPROVE"` with `nextApprovalLevelRequired = true`, the response returns **HTTP 422** with `code = "ROUTING_BLOCKED"` and a `blockReason` string; the case must be escalated instead.
- **Side effects** (per decision type):

| `decision` | State transition | Audit events | Notifications (`trigger_event`) | Additional side effects |
|------------|------------------|--------------|----------------------------------|-------------------------|
| `APPROVE` | `current_state → ASSIGNED` (Resolver auto-routed or manual) | `INCIDENT_APPROVED`, `CASE_ASSIGNED`; category/severity reclassification if any. | `APPROVED`, `ASSIGNED` (push + email to Resolver); `STATUS_CHANGED` to Reporter via `reference_token` channel per Reporter Epic US-7. | When `routing.assignmentMode = "MANUAL"`, inserts `assignment_log` row; when `AUTO_ROUTED`, inserts routing-rule audit. The claim is released (`claim_release_reason = "DECISION_COMPLETED"`). |
| `SOFT_REJECT` | `current_state → REJECTED` (Soft) | `INCIDENT_REJECTED_SOFT`, `DISPUTE_WINDOW_OPENED`. | `REJECTED` (push + email to Reporter); `STATUS_CHANGED` to Reporter. | `dispute_window_until = now + dispute_window_minutes` (configurable per category; default 7 calendar days). Flagged `soft_rejected_pending_dispute`. The claim is released. |
| `HARD_REJECT_CONFIRMED_FALSE` | `current_state → REJECTED` (Hard / Final) | `INCIDENT_REJECTED_HARD`, `COMPLIANCE_FLAGGED`. | `REJECTED` (push + email to Compliance Officer and Plant Manager only — **not** to the Reporter); `STATUS_CHANGED` to Reporter with `display_status = "Closed (no further action)"`. | `dispute_status = "NOT_APPLICABLE"`. `compliance_flagged = true`. `repeat_offender_flag` = derived count of prior hard-rejected reports by the same reporter in 90 days. Case is locked from reopen except by Compliance dual-control. The claim is released. |

- **Concurrency**: Optimistic on `cases.version`. Stale writes return **409**.

**Request body — Approve**:

```json
{
  "expectedVersion": 6,
  "decision": "APPROVE",
  "decisionNotes": "Confirmed findings; assign to maintenance.",
  "category": {
    "value": "MAINTENANCE",
    "previousValue": "QUALITY",
    "changeReason": "Maintenance owns the needle-replacement sequence; QA retains quality signoff downstream."
  },
  "severity": {
    "value": "HIGH",
    "previousValue": "MEDIUM",
    "changeReason": "40 pcs affected; PO due in 48h."
  },
  "routing": {
    "assignmentMode": "MANUAL",
    "assignedResolverId": "u_01J8ZQ1K3MX7K2N5V4T8W6RDEF",
    "assignmentModeOverrideReason": "Specific engineer familiar with this machine.",
    "handoffNote": "Replace needles on stations 11 & 12; rerun the 40 affected pcs."
  },
  "nextApprovalLevelRequired": false,
  "claimIncident": true
}
```

**Request body — Soft Reject**:

```json
{
  "expectedVersion": 6,
  "decision": "SOFT_REJECT",
  "rejection": {
    "reasonCategory": "INSUFFICIENT_DETAIL",
    "reasonText": "Description lacks time-of-occurrence and number of pieces affected. Please update and resubmit via your supervisor."
  },
  "decisionNotes": "Send Reporter clarification; do not block the queue.",
  "claimIncident": false
}
```

**Request body — Hard Reject (Confirmed False / Malicious)**:

```json
{
  "expectedVersion": 6,
  "decision": "HARD_REJECT_CONFIRMED_FALSE",
  "rejection": {
    "reasonCategory": "MALICIOUS_REPORT",
    "reasonText": "Reporter admitted fault; supervisor witness corroborates confirmed false report; no incident occurred."
  },
  "complianceEscalation": {
    "complianceFlagged": true,
    "repeatOffenderReview": true,
    "lawfulDemand": null
  },
  "decisionNotes": "Hard reject; logged for Compliance + HR review per §9.6 Retaliation rules.",
  "claimIncident": false
}
```

#### 4.2.1 Field Specification

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `expectedVersion` | int | Yes | Optimistic concurrency; matches `cases.version`. |
| `decision` | enum `APPROVE \| SOFT_REJECT \| HARD_REJECT_CONFIRMED_FALSE` | Yes | Drives every other validation and side effect. |
| `decisionNotes` | string(2000) | No | Stored on `case_state_log.metadata_json.decision_notes`. |
| **`category`** | object | **Yes** | Shape `{ value, previousValue, changeReason }` (same convention as triage in `api-contracts-incident.md` §5.1). **Required** even when unchanged (`previousValue == value`) — enforces audit before/after capture. |
| `category.value` | enum `IncidentCategory` | Yes | |
| `category.previousValue` | enum `IncidentCategory` | Yes | Server validates against `cases.category`; mismatch → **422**. |
| `category.changeReason` | string(500) | Conditional | Required when `value != previousValue`. |
| **`severity`** | object | **Yes** | Same shape and rules as `category`. Severity change at decision time **recomputes SLAs**; the response `lifecycle` block carries the revised deadlines. |
| **`routing`** | object | **Required** when `decision = "APPROVE"`; ignored for Reject variants. | Same shape as `api-contracts-incident.md` §5.1 `routing`. |
| `routing.assignmentMode` | enum `MANUAL \| AUTO_ROUTED` | Conditional | Default `AUTO_ROUTED` when `decision = "APPROVE"` and `routing` is omitted. |
| `routing.assignedResolverId` | UUID | Conditional | Required when `assignmentMode = "MANUAL"` and `decision = "APPROVE"`. |
| `routing.assignmentModeOverrideReason` | string(500) | Conditional | Required when the Approver overrides an auto-routing rule. Logged as `assignment_log.requested_by = caller`. |
| `routing.handoffNote` | string(2000) | No | Travels with the case to the Resolver (Approver US-4 AC-3). |
| `nextApprovalLevelRequired` | bool | No | When `true`, the case is held at the current approval level (does not auto-assign to a Resolver). Server returns `code = "ROUTING_BLOCKED"` if the Approver also tried to assign a Resolver directly. |
| `claimIncident` | bool | No | Default `true`. When `false` and the case is unclaimed, the decision is rejected unless the factory policy has `claim_on_decide = true`. |
| **`rejection`** | object | **Required** when `decision ∈ {SOFT_REJECT, HARD_REJECT_CONFIRMED_FALSE}`; ignored otherwise. | |
| `rejection.reasonCategory` | enum `RejectReasonCategory` | Yes | |
| `rejection.reasonText` | string(1000) | Yes | Free-text justification; surfaced to the Reporter for Soft Reject. For Hard Reject, surfaced to Compliance Officer + Plant Manager only. |
| **`complianceEscalation`** | object | Conditional | Required when `decision = "HARD_REJECT_CONFIRMED_FALSE"`; ignored otherwise. |
| `complianceEscalation.complianceFlagged` | bool | Yes | When `true`, the case becomes visible on the Compliance Dashboard and is mirrored into `identity_access_audit` for §9.6 Anti-Retaliation monitoring. |
| `complianceEscalation.repeatOffenderReview` | bool | Yes | When `true`, increments the reporter's rolling 90-day hard-reject count; surface as `repeat_offender_flag = true` once threshold ≥ 3. |
| `complianceEscalation.lawfulDemand` | object \| null | No | When present, triggers an identity-access unmask path under §9.4 dual-control (Compliance + Plant Manager OR Compliance + COO). The unmask action itself is recorded in `identity_access_audit`. |

**Response — 200 OK (Approve)**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "decision": "APPROVE",
  "decisionId": "dec_01J8ZQ9D0MX7K2N5V4T8W6RDE1",
  "previousState": "TRIAGED",
  "currentState": "ASSIGNED",
  "decidedBy": {
    "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI",
    "displayName": "Hamza Iqbal",
    "role": "SUPERVISOR",
    "approvalLevel": "L1"
  },
  "decidedAt": "2026-07-01T08:42:11Z",
  "autoClaimed": false,
  "claimReleased": true,
  "appliedChanges": {
    "category": { "from": "QUALITY", "to": "MAINTENANCE", "changed": true, "reason": "Maintenance owns the needle-replacement sequence." },
    "severity": { "from": "MEDIUM", "to": "HIGH", "changed": true, "reason": "40 pcs affected; PO due in 48h." }
  },
  "assignment": {
    "assignmentMode": "MANUAL",
    "assignedResolverId": "u_01J8ZQ1K3MX7K2N5V4T8W6RDEF",
    "assignmentLogId": "asg_01J8ZQ9D0MX7K2N5V4T8W6RAS1"
  },
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "triagedAt": "2026-07-01T08:23:11Z",
    "approvedAt": "2026-07-01T08:42:11Z",
    "assignedAt": "2026-07-01T08:42:11Z",
    "resolutionSlaDueAt": "2026-07-01T12:42:11Z",
    "routedTo": { "approvalLevel": "L1", "approverRole": "SUPERVISOR" },
    "claimedBy": null
  },
  "auditEventIds": [
    "ae_01J8ZQ9D0MX7K2N5V4T8W6RAUD5",
    "ae_01J8ZQ9D0MX7K2N5V4T8W6RAUD6",
    "ae_01J8ZQ9D0MX7K2N5V4T8W6RAUD7"
  ],
  "errors": []
}
```

**Response — 200 OK (Soft Reject)**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "decision": "SOFT_REJECT",
  "decisionId": "dec_01J8ZQ9D0MX7K2N5V4T8W6RDE2",
  "previousState": "TRIAGED",
  "currentState": "REJECTED",
  "decidedBy": { "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal", "role": "SUPERVISOR" },
  "decidedAt": "2026-07-01T08:42:11Z",
  "autoClaimed": true,
  "claimReleased": true,
  "rejection": {
    "reasonCategory": "INSUFFICIENT_DETAIL",
    "reasonText": "Description lacks time-of-occurrence and number of pieces affected. Please update and resubmit via your supervisor."
  },
  "dispute": {
    "disputeStatus": "OPEN",
    "disputeWindowUntil": "2026-07-08T08:42:11Z",
    "disputeWindowMinutes": 10080
  },
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "triagedAt": "2026-07-01T08:23:11Z",
    "rejectedAt": "2026-07-01T08:42:11Z",
    "claimedBy": null
  },
  "auditEventIds": ["ae_01J8ZQ9D0MX7K2N5V4T8W6RAUD8"],
  "errors": []
}
```

**Response — 200 OK (Hard Reject)**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "decision": "HARD_REJECT_CONFIRMED_FALSE",
  "decisionId": "dec_01J8ZQ9D0MX7K2N5V4T8W6RDE3",
  "previousState": "TRIAGED",
  "currentState": "REJECTED",
  "decidedBy": { "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal", "role": "SUPERVISOR" },
  "decidedAt": "2026-07-01T08:42:11Z",
  "autoClaimed": true,
  "claimReleased": true,
  "rejection": {
    "reasonCategory": "MALICIOUS_REPORT",
    "reasonText": "Reporter admitted fault; supervisor witness corroborates confirmed false report; no incident occurred."
  },
  "compliance": {
    "complianceFlagged": true,
    "repeatOffenderFlag": false,
    "repeatOffenderCount90d": 1
  },
  "dispute": {
    "disputeStatus": "NOT_APPLICABLE",
    "disputeWindowUntil": null,
    "disputeWindowMinutes": null
  },
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "triagedAt": "2026-07-01T08:23:11Z",
    "rejectedAt": "2026-07-01T08:42:11Z",
    "claimedBy": null
  },
  "auditEventIds": ["ae_01J8ZQ9D0MX7K2N5V4T8W6RAUD9"],
  "errors": []
}
```

**Failure modes**:

| Status | When |
|--------|------|
| **400** | Malformed JSON or missing `Idempotency-Key`. |
| **401 / 403** | Missing JWT, role not in §1.3.1, missing `CONFIRM_FALSE_REJECT` permission for Hard Reject, or no case visibility. |
| **404** | Case not visible to caller. |
| **409** | `expectedVersion` mismatch **OR** `Idempotency-Key` reused with a different payload hash **OR** the case is in a terminal state. |
| **422** | Validation errors (`previousValue` mismatch, `category.value` not allowed for facility, `routing.assignedResolverId` missing for `MANUAL` Approve, Hard Reject without `complianceEscalation`, `ROUTING_BLOCKED` when `nextApprovalLevelRequired = true` and Resolver was also selected). |
| **429** | Rate-limited. |

**Example 422 — Routing blocked**:

```json
{
  "type": "https://errors.factoryshield/routing-blocked",
  "title": "Routing blocked",
  "status": 422,
  "detail": "This incident requires a higher approval level; direct Resolver assignment is not permitted.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/decide",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "code": "ROUTING_BLOCKED", "field": "routing.assignedResolverId", "message": "Category SAFETY with severity CRITICAL requires Plant Manager sign-off; escalate instead." }
  ]
}
```

---

### 4.3 `POST /v1/incidents/{incidentId}/escalate`

**Purpose**: Manually escalate an incident to the next configured approval level/role (Approver Epic 2 US-7). Useful for urgent cases irrespective of remaining SLA time. The endpoint is distinct from `SLA_AUTO` escalation, which is fired by the engine when a configured SLA elapses without action.

- **Authorized Roles**: `SUPERVISOR`, `SAFETY_OFFICER`, `COMPLIANCE_OFFICER`, `PLANT_MANAGER` (see §1.3.1). The caller's `approval_level` must be `≥ case.routed_to_level` (i.e., the caller can only escalate a case from a level they currently own or higher; the operation then routes the case to `level + 1` per Approver US-7 AC-3).
- **Idempotency-Key**: required.
- **Pre-conditions**:
  - Incident is **not** in a terminal state (`CLOSED`, `REJECTED`, `MERGED_CLOSED`, `WITHDRAWN`).
  - At least one further configured level exists **OR** the factory policy defines a `fallbackNotifiedRole` (e.g., Plant Manager override, COO). When no further level is configured and no fallback exists, the endpoint returns **HTTP 422** with `code = "ESCALATION_EXHAUSTED"` (Approver US-7 AC-5).
  - Loop-guard (Approver US-6 AC-4): if the case has previously been routed to the target level and rejected back, the server blocks the escalation and returns **HTTP 422** with `code = "LOOP_GUARD_TRIGGERED"` + `tiebreakPending = true`. Both the sending and receiving Approvers are notified that the case is paused pending a tiebreak.
- **Side effects**:
  - Inserts `case_state_log` row with `metadata_json.event_subtype = "ESCALATED"`, `actor_id = caller`, `previous_value = { routed_to_level: old, routed_to_role: old }`, `new_value = { routed_to_level: new, routed_to_role: new }`.
  - Inserts `escalation_event` row (§12.1.4) with `rule_id = "MANUAL_ESCALATION"`, `escalation_source = MANUAL_OVERRIDE`, `notified_user_ids = [escalated_to]`.
  - Increments `cases.reroute_count` and bumps `cases.version`.
  - Clears the current claim (`cases.claimed_by = null`, `claim_release_reason = "SLA_AUTO_ESCALATION"` or `"REASSIGNED"` per the configured escalation reason), so the next-level Approver receives a fresh, unclaimed incident (Approver US-7 AC-6).
  - Fires notifications per Monitoring §13.3: `ESCALATED` (push + email to receiving Approver(s)); `STATUS_CHANGED` to the Reporter via `reference_token` channel.

**Request body**:

```json
{
  "expectedVersion": 6,
  "escalationReason": "Urgent: incident involves chemical exposure; beyond L1 authority.",
  "escalationType": "MANUAL_OVERRIDE",
  "targetLevelHint": "L2",
  "notifyAlso": ["PLANT_MANAGER"],
  "acknowledgeSlaRisk": true,
  "claimReleaseReason": "SLA_AUTO_ESCALATION"
}
```

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `expectedVersion` | int | Yes | Optimistic concurrency; matches `cases.version`. |
| `escalationReason` | string(2000) | Yes | Free-text rationale; mandatory per Approver US-7 AC-4. Logged on `escalation_event.escalation_reason` and mirrored into `case_state_log.metadata_json.escalation_reason`. |
| `escalationType` | enum `MANUAL_OVERRIDE \| SLA_AUTO` | Yes | For this endpoint, `MANUAL_OVERRIDE` is the expected value; `SLA_AUTO` is reserved for engine-initiated escalations and is rejected here with **HTTP 422**. |
| `targetLevelHint` | enum `L1 \| L2 \| L3 \| L4` | No | When omitted, the server resolves the next level from the factory's escalation chain configuration (`routing.escalation_chain`). When provided, the server validates that `targetLevelHint` equals the resolved level; mismatch → **422**. |
| `notifyAlso` | array of role enums | No | Additional roles to copy (e.g., `PLANT_MANAGER`, `COMPLIANCE_OFFICER`). Default: empty. Honored subject to anti-spam dedupe per Monitoring §13.4. |
| `acknowledgeSlaRisk` | bool | Yes | The Approver must affirm that they understand SLA stage may transition to `CRITICAL` or `BREACHED` after escalation; the server records this acknowledgement on `case_state_log.metadata_json.acknowledged_sla_risk = true`. |
| `claimReleaseReason` | enum `ClaimReleaseReason` | No | Default `SLA_AUTO_ESCALATION` for manual escalation. Set to `REASSIGNED` when escalating because the current Approver cannot proceed. |

**Response — 200 OK**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "escalationId": "esc_01J8ZQ9E0MX7K2N5V4T8W6RES1",
  "previousState": "TRIAGED",
  "currentState": "TRIAGED",
  "previousRouting": { "approvalLevel": "L1", "approverRole": "SUPERVISOR" },
  "newRouting": { "approvalLevel": "L2", "approverRole": "SAFETY_OFFICER" },
  "escalatedBy": {
    "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI",
    "displayName": "Hamza Iqbal",
    "role": "SUPERVISOR",
    "approvalLevel": "L1"
  },
  "escalatedAt": "2026-07-01T08:51:22Z",
  "escalationSource": "MANUAL_OVERRIDE",
  "claimReleased": true,
  "claimReleaseReason": "SLA_AUTO_ESCALATION",
  "rerouteCount": 1,
  "loopGuardTriggered": false,
  "escalationExhausted": false,
  "fallbackNotifiedRole": null,
  "notifiedUserIds": [
    "u_01J8ZQ1K3MX7K2N5V4T8W6RJLK",
    "u_01J8ZQ1K3MX7K2N5V4T8W6RPLT"
  ],
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "triagedAt": "2026-07-01T08:23:11Z",
    "escalatedAt": "2026-07-01T08:51:22Z",
    "routedTo": { "approvalLevel": "L2", "approverRole": "SAFETY_OFFICER" },
    "claimedBy": null,
    "slaStage": "WARNING",
    "slaRemainingSeconds": 9220
  },
  "auditEventIds": [
    "ae_01J8ZQ9E0MX7K2N5V4T8W6RAUD10",
    "ae_01J8ZQ9E0MX7K2N5V4T8W6RAUD11"
  ],
  "errors": []
}
```

| Response field | Type | Notes |
|----------------|------|-------|
| `escalationId` | UUID | Server-generated. Mirrors `escalation_event.id`. |
| `previousRouting` / `newRouting` | objects | Capture the level + role change. |
| `escalationSource` | enum | Always `MANUAL_OVERRIDE` on this endpoint. |
| `loopGuardTriggered` | bool | `true` if the route would bounce back; in that case `escalationExhausted` is also `true` and `fallbackNotifiedRole` carries the configured fallback. |
| `escalationExhausted` | bool | `true` when no further configured level exists (Approver US-7 AC-5). |
| `fallbackNotifiedRole` | enum | Set when `escalationExhausted = true`; carries the role that received the `ESCALATED` notification (e.g., `PLANT_MANAGER` override). |

**Failure modes**:

| Status | When |
|--------|------|
| **400** | Malformed JSON or missing `Idempotency-Key`. |
| **401 / 403** | Missing JWT, role not in §1.3.1, or no case visibility. |
| **404** | Case not visible to caller. |
| **409** | `expectedVersion` mismatch **OR** `Idempotency-Key` reused with a different payload hash. |
| **422** | `escalationType = "SLA_AUTO"` (engine-only); `escalationReason` empty; loop guard triggered (`code = "LOOP_GUARD_TRIGGERED"`); escalation exhausted without fallback (`code = "ESCALATION_EXHAUSTED"`); `targetLevelHint` mismatch with the resolved level. |
| **429** | Rate-limited. |

**Example 422 — Loop guard**:

```json
{
  "type": "https://errors.factoryshield/loop-guard",
  "title": "Escalation loop guard",
  "status": 422,
  "detail": "This incident has already been routed to L2 once; re-routing is blocked pending a tiebreak.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/escalate",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "code": "LOOP_GUARD_TRIGGERED", "message": "Incident has bounced between L1 and L2 once; paused pending Admin/Compliance tiebreak.", "tiebreakPending": true, "rerouteCount": 2 }
  ]
}
```

**Example 422 — Escalation exhausted**:

```json
{
  "type": "https://errors.factoryshield/escalation-exhausted",
  "title": "Escalation exhausted",
  "status": 422,
  "detail": "No further configured approval level exists; the fallback role has been notified instead.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/escalate",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "code": "ESCALATION_EXHAUSTED", "message": "Highest configured level is L3 (Plant Manager); PLANT_MANAGER notified.", "fallbackNotifiedRole": "PLANT_MANAGER" }
  ]
}
```

---

## 5. Cross-Cutting Rules

### 5.1 Audit Trail Guarantees

All endpoints in this contract write to the audit trail as INSERT-only rows (Monitoring §3.4 / §12.3). For each mutation, the following rows are produced in a single DB transaction:

1. `case_state_log` row carrying `metadata_json.event_subtype` matching the operation:
   - `INCIDENT_CLAIMED` (§4.1)
   - `INCIDENT_APPROVED` / `INCIDENT_REJECTED_SOFT` / `INCIDENT_REJECTED_HARD` (§4.2)
   - `ESCALATED` (§4.3)
2. Reclassification rows when `category` or `severity` changes at decision time (§4.2), with `previous_value`, `new_value`, and `reason`.
3. `escalation_event` row (§4.3) when escalation fires.
4. `identity_access_audit` row (§1.8) when an Approver unmasks confidential identity.

Atomicity is enforced at the API layer (Monitoring NFR-REL-01): a failed audit insert fails the whole operation.

### 5.2 SLA Stage Computation

`lifecycle.slaStage` returned by each endpoint is computed from the active `sla_matrix_version` and the case's current state clock. The mapping is universal-factory:

- `HEALTHY` — ≤ 50% of stage SLA consumed.
- `WARNING` — > 50% and ≤ 80%.
- `CRITICAL` — > 80% and ≤ 100% (also surfaced by the Approver Epic 2 US-7 80% threshold).
- `BREACHED` — > 100% (after the configured grace window).

The SLA stage is read-only and recomputed server-side; clients must not infer stage from wall-clock arithmetic.

### 5.3 Universal-Factory Posture

This contract makes **no assumption** about the industry in which the system is deployed. All fields whose semantics are RMG-specific (e.g., the `rmg_context` block from `api-contracts-incident.md` §4.2) are out of scope here and are not required at any endpoint. The Approver endpoints operate exclusively on the **case-level state machine**, **decision lifecycle**, and **escalation chain** — all of which are universal. When an industry template adds optional contextual fields (e.g., garment `style_number`), they are passed through unchanged as opaque `metadata_json` for the duration of this contract and never block an Approver action.

### 5.4 Optimistic Concurrency Recap

Every `POST` in this contract MUST include `expectedVersion`. The server compares it to `cases.version` and returns **HTTP 409 Conflict** with the current state if mismatched. The client refetches via `GET /v1/incidents/{id}` and retries.

### 5.5 Idempotency Recap

Every `POST` in this contract MUST include an `Idempotency-Key` UUID header. Re-using a key with a different payload returns **HTTP 409**. The cache lifetime is **24 hours**.

### 5.6 Confidentiality Recap

All endpoints honor the case's `reportingMode` per §1.8. `SUPERVISOR` and `SAFETY_OFFICER` see masked identity on confidential cases; `COMPLIANCE_OFFICER` and `PLANT_MANAGER` may unmask with an audit-logged action. Anonymous cases contain no reporter identity at any endpoint.

---

## 6. Validation Summary (Cheat-Sheet)

| Endpoint | Key Required Fields | Authorized Roles |
|----------|---------------------|------------------|
| `POST /v1/incidents/{id}/claim` | `expectedVersion`; optional `claimTimeoutMinutes` (5–240), `handoffHint` (≤500), `forceClaim` (requires `FORCE_CLAIM_OVERRIDE`). | `SUPERVISOR`, `SAFETY_OFFICER`, `COMPLIANCE_OFFICER`, `PLANT_MANAGER` |
| `POST /v1/incidents/{id}/decide` | `expectedVersion`; `decision` ∈ {`APPROVE`, `SOFT_REJECT`, `HARD_REJECT_CONFIRMED_FALSE`}; `category` (value + previousValue); `severity` (value + previousValue); `routing` (when Approve); `rejection` (when Reject); `complianceEscalation` (when Hard Reject). | Same as above; `HARD_REJECT_CONFIRMED_FALSE` requires `CONFIRM_FALSE_REJECT` permission. |
| `POST /v1/incidents/{id}/escalate` | `expectedVersion`; `escalationReason` (mandatory); `escalationType = MANUAL_OVERRIDE`; `acknowledgeSlaRisk = true`. | Same as above; the caller's `approval_level ≥ case.routed_to_level`. |

---

## 7. Out of Scope (For Future Contracts)

- **Merge Duplicate** (Approver US-8).
- **Request More Information** (Approver US-9) — reporter follow-up channel.
- **Reclassify-without-decide** (Approver US-6) — category/severity change without a decision outcome.
- **Identity unmask** — Monitoring §9.4 (Compliance dual-control).
- **Investigation & CAPA** — Resolver Epic 2 US-2 / US-3 / US-6 (separate contract).
- **Attachment binary upload via pre-signed URL** — `api-contracts-incident.md` §4.6.
- **Webhook fan-out for notifications** — Monitoring §13 (notification strategy).
- **Regulator exports (R-AU-01 … R-AU-06)** — Monitoring §11.3.

---

## 8. Versioning Notes

- This contract is **`api-contracts-approver.md` v1.0**, aligned with **Approver Epic 2** (US-2 / US-4 / US-5 / US-7 / US-11) and **Monitoring & Governance Spec v1.2** (`cases` data model, audit posture, lifecycle states).
- Breaking changes (route, method, required-field, or enum-value changes) require incrementing the URI version segment and producing a v1.x addendum to this file.
- Additive changes (new optional fields, new enum values with backward-compatible handling) may ship under the same `v1` URI segment.

---