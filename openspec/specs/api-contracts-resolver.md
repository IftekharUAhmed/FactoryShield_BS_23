# FactoryShield — API Contracts: Resolver Workflow

## Document Scope

This specification defines the **REST API contracts** for the **Resolver Workflow (Post-Triage Operations)** of the FactoryShield `.NET 10` Web API built on **Clean Architecture**:

1. **Record Investigation & Root Cause** — Resolver documents investigation findings and selects a root cause.
2. **Create CAPA / Corrective Actions** — Resolver creates one or more corrective and preventive actions attached to the incident.
3. **Update CAPA Status** — Resolver (or override role) updates the progress and status of an existing CAPA, including the closure paths governed by CAPA Verification rejection-loops and Rule E-9.

The system is a **Universal Factory Incident Management System**. CAPA, Investigation, and Root-Cause semantics are intentionally **industry-agnostic**: the controlled vocabularies for root-cause codes and investigation methodologies cover cross-industry categories (equipment, procedure, human, design, external) and universal analytical lenses (fishbone, 5-Whys, fault tree, timeline, change analysis, Pareto, other). No industry-specific (e.g., garment/RMG) taxonomy is required at any endpoint.

This document is derived from, and must remain consistent with:

- `FactoryShield_Resolver_Epic_2.md` — Resolver user journeys, US-2 (Record Investigation & Root Cause), US-3 (Create Corrective Actions), US-6 (Track Assigned Actions), US-5 (Resolve or Escalate — referenced for handoff to Manager approval).
- `FactoryShield_Monitoring_Governance_Spec_v1.2.md` — Lifecycle model (§2.1, §2.4, §2.5), Investigation & CAPA SLAs (§4.5), Escalation Rule **E-9** for Overdue CAPA (§7.3), data model `investigation_checklist_progress` (§12.1.9), `approval_event` (§12.1.10), and `case_state_log` (§12.1.1), audit posture (§3.4, §12.3), anonymous / confidential handling (§9), RACI (§14.3 Activities 5, 13, 15, 16).
- `api-contracts-incident.md` — Architectural conventions (Clean Architecture, error envelope, idempotency, optimistic concurrency) and the data shape that produces the `incidentId` referenced here.
- `api-contracts-approver.md` — Decision outcomes (Approve, Soft/Hard Reject) that feed the post-triage operational pipeline.

Endpoints outside this scope (initial triage, claim/decide/escalate, merge, request-info, identity unmask, attachment binary upload, regulator exports, manager approval of resolution) are documented separately.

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

Resolver use cases (`RecordInvestigation`, `CreateCapa`, `UpdateCapaStatus`) live in `Application`. State-machine rules (lifecycle guards, E-9 escalation, CAPA rejection-loop counter, fresh-RCA requirement after two rejections) live in `Domain`. Controllers expose only the contracts below.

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
| Resolver (assigned engineer / named investigation lead) | Bearer JWT (`Authorization: Bearer <token>`) — claims: `sub`, `tenant_id`, `roles[]`, `facility_id`. Role gates per §1.3.1. |
| Override | `PLANT_MANAGER` or `COMPLIANCE_OFFICER` may override CAPA status updates; every override is audit-logged. |

#### 1.3.1 Resolver Role Matrix

Roles authorized for these endpoints, derived from `FactoryShield_Resolver_Epic_2.md` US-1 / US-2 / US-3 / US-6 and Monitoring Spec §14 RACI (Activities 5, 13, 15, 16).

| Activity | `RESOLVER` | `INVESTIGATION_LEAD` | `COMPLIANCE_OFFICER` | `PLANT_MANAGER` | `SUPERVISOR` | `REPORTER` |
|----------|:----------:|:--------------------:|:--------------------:|:---------------:|:------------:|:----------:|
| Record Investigation & Root Cause (`/investigation`) | R (case assignee) | R (case assignee) | R (oversight) | R (override) | — | — |
| Create CAPA (`/capa`) | R (case assignee) | R (case assignee) | — | — | — | — |
| Update CAPA Status (own CAPA, `PATCH /capa/{id}/status`) | R (named `assigned_owner` or case-of-record) | R | — | — | — | — |
| Update CAPA Status (override) | — | — | R (verification override) | R (operational override) | — | — |

**Authorization rules:**

- **Case-of-record Resolver.** The Resolver recorded as `cases.assigned_resolver_id` (or who holds `cases.department_match_resolver`) is the primary actor. A case may have **exactly one** active investigation lead at a time (Monitoring §14 RACI Activity 13).
- **CAPA `assigned_owner`.** A CAPA's `assigned_owner` may be a different named user; only the named owner (or case-of-record Resolver, or override roles) may change the CAPA status.
- **Cross-cutting access.** Every endpoint enforces case visibility (`CallerHasCaseVisibility`); otherwise returns **HTTP 404** (information-hiding per Monitoring §3.1–§3.3).
- **State-machine pre-conditions.** The server enforces the engine-level guards defined in Monitoring §2.4.1 and §2.5.1:
  - `POST /investigation` is permitted only when the case is in `IN_PROGRESS` or `INVESTIGATION` (with auto-transition into `INVESTIGATION` when the entry criteria in §2.4 are met).
  - `POST /capa` is permitted only when an approved RCA exists (i.e., the engine has at least one `approval_event` row with `approval_stage = "RCA_SIGNOFF"` and `action = "APPROVE"`), and the case is in `CAPA_EXECUTION` (auto-transitioning from `RCA_REVIEW` on approval).
  - `PATCH /capa/{id}/status` is permitted only while the case is in `CAPA_EXECUTION` or `VERIFICATION`. Setting `action_status = "COMPLETED"` while in `CAPA_EXECUTION` is permitted; setting `action_status = "VERIFIED"` is **only** permitted from `VERIFICATION` and only after an `approval_event` with `approval_stage = "CAPA_VERIFICATION"` and `action = "APPROVE"` exists for this CAPA. The `VERIFIED` transition itself is governed by the verification approval (Monitoring §2.5), not by this PATCH.

### 1.4 Common Error Envelope

All non-2xx responses use the same RFC 7807-inspired envelope as `api-contracts-incident.md`:

```json
{
  "type": "https://errors.factoryshield/validation",
  "title": "Validation failed",
  "status": 422,
  "detail": "One or more fields failed validation.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/capa",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "field": "rootCauseCode", "code": "REQUIRED", "message": "A root cause must be selected before creating a CAPA." }
  ]
}
```

### 1.5 Idempotency

All mutating endpoints (`POST /investigation`, `POST /capa`, `PATCH /capa/{id}/status`) **require** an `Idempotency-Key` UUID header. The server caches the response keyed by `(route, identity, idempotency-key)` for **24 hours**. Re-using the same key with a different payload returns **HTTP 409**.

### 1.6 Optimistic Concurrency

Every mutation accepts `expectedVersion` in the body (or `If-Match` for PATCH), matching `cases.version`. Mismatch returns **HTTP 409 Conflict** with the current state echoed in the response so the client may refetch via `GET /v1/incidents/{id}` and retry.

### 1.7 Audit & Logging

Every mutation emits one or more immutable rows in `case_state_log` (Monitoring §12.1.1) and, where applicable, into `investigation_checklist_progress` (§12.1.9) or `approval_event` (§12.1.10). Audit tables are INSERT-only at the DB role level. Each row carries `actor_id`, `actor_role_at_time_of_change`, `server_timestamp` (authoritative), and a JSON `metadata_json` payload.

### 1.8 Confidentiality Inheritance

| `reportingMode` (set at submit) | Behavior on these endpoints |
|---------------------------------|------------------------------|
| `NORMAL` | All Resolvers with case visibility see full reporter details. |
| `CONFIDENTIAL` | `RESOLVER` sees content with reporter masked as `"Reporter A"`. `COMPLIANCE_OFFICER` and `PLANT_MANAGER` see unmasked identity; any unmasked read is logged in `identity_access_audit`. |
| `ANONYMOUS_GUEST` / `ANONYMOUS_QR` | No reporter identity exists; all endpoints render the incident without reporter-linked fields. |

---

## 2. Data Contracts — Shared Enumerations

These enum values are normative. Where a value already exists in `api-contracts-incident.md` or `api-contracts-approver.md`, the values are unchanged.

```jsonc
// Case state (Monitoring §2.1)
"IN_PROGRESS" | "INVESTIGATION" | "RCA_REVIEW" | "CAPA_EXECUTION"
| "VERIFICATION" | "RESOLVED" | "CLOSED"

// Investigation status (Resolver US-2; single source of truth)
"NOT_STARTED" | "IN_PROGRESS" | "ROOT_CAUSE_IDENTIFIED" | "BLOCKED"

// Root-cause code (Resolver US-2; universal-factory, industry-agnostic)
"EQUIPMENT_FAILURE"
| "PROCEDURE_GAP"
| "HUMAN_ERROR"
| "DESIGN_DEFECT"
| "EXTERNAL_FACTOR"
| "UNKNOWN_UNDER_INVESTIGATION"

// Investigation methodology (Monitoring §2.4.3 / §12.1.9; universal)
"FISHBONE" | "FIVE_WHYS" | "FAULT_TREE" | "TIMELINE"
| "CHANGE_ANALYSIS" | "PARETO" | "OTHER"

// CAPA action status (Resolver US-3)
"OPEN" | "IN_PROGRESS" | "COMPLETED" | "CANCELLED" | "VERIFIED" | "OVERDUE"

// CAPA type (universal; corrective vs preventive)
"CORRECTIVE" | "PREVENTIVE"

// CAPA priority
"LOW" | "MEDIUM" | "HIGH" | "CRITICAL"

// CAPA closure reason (when status = COMPLETED or CANCELLED)
"WORK_PERFORMED"
| "EQUIPMENT_REPLACED"
| "PROCEDURE_UPDATED"
| "TRAINING_DELIVERED"
| "DESIGN_CHANGE_IMPLEMENTED"
| "DUPLICATE_OF_OTHER_CAPA"
| "NO_LONGER_APPLICABLE"
| "OTHER"

// CAPA override reason (PLANT_MANAGER / COMPLIANCE_OFFICER override path)
"OPERATIONAL_OVERRIDE" | "VERIFICATION_OVERRIDE" | "E9_REMEDIATION"

// SLA status (Monitoring §4.5 / §6)
"ON_TRACK" | "AT_RISK" | "BREACHED"

// Approval type (Monitoring §2.5)
"CLOSE_INVESTIGATION" | "CAPA_VERIFICATION" | "ROOT_CAUSE_SIGN_OFF" | "RESOLUTION_FINAL"

// Approval stage (Monitoring §12.1.10)
"RCA_SIGNOFF" | "CAPA_VERIFICATION" | "CASE_CLOSURE"

// Approval action (Monitoring §12.1.10)
"APPROVE" | "REJECT" | "REQUEST_CHANGES" | "DELEGATE"

// ReportingMode (inherited from Reporter Epic; controls visibility)
"NORMAL" | "CONFIDENTIAL" | "ANONYMOUS_GUEST" | "ANONYMOUS_QR"
```

**Universal-factory note.** The previously referenced `RmgSubCategory` / `RmgDepartment` / `style_number` / `buyer_name` fields are **optional** secondary dimensions for garment / RMG deployments and are **never required** by any endpoint in this contract. They may be carried through as nullable `metadata_json` for industry templates, but they never block a Resolver action.

---

## 3. Endpoint Catalog

| # | Method | Route | Persona | Purpose |
|---|--------|-------|---------|---------|
| 1 | `POST` | `/v1/incidents/{incidentId}/investigation` | Resolver | Record / update investigation findings and select a root cause (Resolver US-2). |
| 2 | `POST` | `/v1/incidents/{incidentId}/capa` | Resolver | Create a CAPA / corrective action attached to the incident (Resolver US-3). |
| 3 | `PATCH` | `/v1/incidents/{incidentId}/capa/{capaId}/status` | Resolver | Update the progress and status of an existing CAPA (Resolver US-6). |

---

## 4. Resolver Workflow

### 4.1 `POST /v1/incidents/{incidentId}/investigation`

**Purpose**: Record (or update) investigation findings and select a root cause for the incident. This is the entry point into the `INVESTIGATION` stage per Monitoring §2.4. The endpoint is **idempotent for upsert semantics**: repeated calls by the same Investigation Lead update the existing `investigation` record rather than creating a new one; the `case_state_log` mirror records every change.

- **Authorized Roles**: `RESOLVER` (case-of-record or named Investigation Lead), `COMPLIANCE_OFFICER`, `PLANT_MANAGER`. See §1.3.1.
- **Idempotency-Key**: required.
- **Pre-conditions** (Monitoring §2.4.1, AC-INV-01):
  - Case is in `IN_PROGRESS` or `INVESTIGATION`. When the case is `IN_PROGRESS` and meets the §2.4 entry criteria (severity ≥ L2 OR `business_impact.estimated_loss_usd` > Financial Escalation Threshold OR severity hint + reporter mode suggest formal investigation), the first call auto-transitions the case to `INVESTIGATION` and writes `metadata_json.event_subtype = "INVESTIGATION_STARTED"`.
  - When `business_impact.estimated_loss_usd` has not yet been recorded, the investigation may still proceed; financial loss may be added during investigation refinement (§5.1.12 of Monitoring spec; see also `api-contracts-incident.md` §5.1).
- **Side effects**:
  - Inserts / upserts `investigation_checklist_progress` (§12.1.9) rows reflecting the investigation methodology selection (mandatory on the first checklist tick) and checklist-item progress.
  - Mirrors every change into `case_state_log` as `metadata_json.event_subtype ∈ {"INVESTIGATION_STARTED", "INVESTIGATION_SAVED", "ROOT_CAUSE_SET", "INVESTIGATION_METHODOLOGY_SET", "INVESTIGATION_METHODOLOGY_CHANGED", "INVESTIGATION_PAUSED", "INVESTIGATION_RESUMED", "INVESTIGATION_BLOCKED"}`.
  - When `rootCauseCode` is provided, transitions `investigation_status` from `IN_PROGRESS` to `ROOT_CAUSE_IDENTIFIED`. Selecting `UNKNOWN_UNDER_INVESTIGATION` is permitted (per Resolver US-2 AC-3) but flagged for Compliance review.
  - Does **not** transition the case out of `INVESTIGATION`; that occurs automatically when the checklist reaches 100% (Monitoring §2.4.1) and the engine routes the case to `RCA_REVIEW` for sign-off.
  - Does **not** write an `approval_event`; RCA sign-off is performed via the Manager Approval endpoints (out of scope here).
  - Fires notification per Monitoring §13.3: `STATUS_CHANGED` (push to Resolver + supervisor); `trigger_event = SLA_EXCEEDED` only fires when the SLA arming threshold is crossed.

**Request body**:

```json
{
  "expectedVersion": 8,
  "investigationNotes": "Reviewed evidence: 40 pcs broken stitching on sleeve hem; needle thread tension was off; no machine fault observed.",
  "investigationStatus": "ROOT_CAUSE_IDENTIFIED",
  "rootCause": {
    "code": "PROCEDURE_GAP",
    "description": "Operator skipped the needle re-thread step after the changeover; SOP-CS-014 not enforced.",
    "previousRootCause": null,
    "changeReason": null
  },
  "methodology": {
    "value": "FIVE_WHYS",
    "rationale": null
  },
  "checklistProgress": [
    { "itemIndex": 1, "itemLabel": "5-Whys — define problem", "completed": true,  "comment": "Stitching defect on sleeve hem of SS26-W-1042." },
    { "itemIndex": 2, "itemLabel": "5-Whys — Why 1",          "completed": true,  "comment": "Why did stitches break? Tension was off." },
    { "itemIndex": 3, "itemLabel": "5-Whys — Why 2",          "completed": true,  "comment": "Why was tension off? Needle not re-threaded." },
    { "itemIndex": 4, "itemLabel": "5-Whys — Why 3",          "completed": true,  "comment": "Why not re-threaded? SOP skipped." },
    { "itemIndex": 5, "itemLabel": "5-Whys — Why 4",          "completed": true,  "comment": "Why skipped? Line leader was on break." },
    { "itemIndex": 6, "itemLabel": "5-Whys — Why 5",          "completed": true,  "comment": "Why was line leader on break during changeover? Understaffed." },
    { "itemIndex": 7, "itemLabel": "Evidence reviewed",         "completed": true,  "comment": "Photo, line log, changeover ticket." },
    { "itemIndex": 8, "itemLabel": "Root cause identified",     "completed": true,  "comment": "PROCEDURE_GAP: understaffed changeover window." }
  ],
  "reporterFollowup": {
    "requested": false,
    "note": null
  },
  "blockedReason": null,
  "expectedChecklistProgressPercent": 100
}
```

**Universal-factory note.** The `checklistProgress[].itemLabel` values shown above are the *default* 8-item 5-Whys template; the actual template is `investigation_checklist_template` (configurable per Monitoring §2.4 / §12.1.9). The Resolver's payload reflects the labels of the template they are working against; `itemIndex` is 1-based and 1:1 with the template.

#### 4.1.1 Field Specification

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `expectedVersion` | int | Yes | Optimistic concurrency; matches `cases.version`. |
| `investigationNotes` | string(10000) | No | Free-text investigation notes. Persisted on `investigation.investigation_notes`. |
| `investigationStatus` | enum `InvestigationStatus` | Yes | One of `NOT_STARTED`, `IN_PROGRESS`, `ROOT_CAUSE_IDENTIFIED`, `BLOCKED`. |
| **`rootCause`** | object | Conditional | **Required** when `investigationStatus = "ROOT_CAUSE_IDENTIFIED"`. The Resolver MUST select a `rootCause.code` from the controlled vocabulary (Resolver US-2 AC-3) before transitioning to `ROOT_CAUSE_IDENTIFIED`. |
| `rootCause.code` | enum `RootCauseCode` | Yes | One of the six universal-factory codes. |
| `rootCause.description` | string(500) | No | Free-text elaboration. |
| `rootCause.previousRootCause` | enum `RootCauseCode \| null` | No | The prior value, when this is a re-selection (for audit before/after capture). |
| `rootCause.changeReason` | string(500) | Conditional | Required when `code != previousRootCause`; mirrors `metadata_json.root_cause_change_reason`. |
| **`methodology`** | object | **Required** on the first call that includes `checklistProgress` with `itemIndex = 1` and `completed = true`. | Locked once the case transitions out of `INVESTIGATION`; subsequent changes write a new `case_state_log` row with `event_subtype = "INVESTIGATION_METHODOLOGY_CHANGED"`. |
| `methodology.value` | enum `InvestigationMethodology` | Yes | Universal-factory; one of `FISHBONE`, `FIVE_WHYS`, `FAULT_TREE`, `TIMELINE`, `CHANGE_ANALYSIS`, `PARETO`, `OTHER`. |
| `methodology.rationale` | string | Conditional | **Mandatory** when `methodology.value = "OTHER"`. Must contain at least **50 characters** of substantive justification after trimming (no boilerplate, no whitespace padding, no "see above" cross-references). Enforced at the API layer (HTTP 422 `METHODOLOGY_RATIONALE_TOO_SHORT` when length < 50) and at the DB layer (CHECK constraint `char_length(trim(methodology_rationale)) >= 50` when `investigation_methodology_used = 'OTHER'`, per Monitoring NFR-AUD-METH-02). |
| `checklistProgress` | array of objects | No | Each row mirrors `investigation_checklist_progress` (§12.1.9). The first tick (where `itemIndex = 1` and `completed = true`) MUST include `methodology.value`. Un-ticking writes a new row with `completed = false` (no UPDATE, per §12.3 GrillMe). |
| `checklistProgress[].itemIndex` | int | Yes | 1-based; must match the active template. |
| `checklistProgress[].itemLabel` | string | Yes | Snapshot of the template label at the time of tick (preserves immutability across template updates). |
| `checklistProgress[].completed` | bool | Yes | |
| `checklistProgress[].comment` | string(1000) | No | Optional free-text note for non-trivial ticks. |
| `reporterFollowup.requested` | bool | No | When `true`, the system schedules a follow-up request through the Reporter's contact channel (per Resolver US-2 AC-2; confidential / anonymous reports route through `reference_token`). |
| `reporterFollowup.note` | string(500) | Conditional | Required when `requested = true`. |
| `blockedReason` | string(1000) | Conditional | Required when `investigationStatus = "BLOCKED"` (e.g., missing access, external dependency). When the case is `BLOCKED`, the engine pauses the Investigation SLA clock (Monitoring §4.5.3, cap 48h per item). |
| `expectedChecklistProgressPercent` | int | No | Client-declared percentage (0–100) for advisory idempotency checks; the server recomputes the authoritative value from the `checklistProgress` array. |

**Response — 200 OK**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "investigationId": "inv_01J8ZQ9F0MX7K2N5V4T8W6RINV1",
  "investigationStatus": "ROOT_CAUSE_IDENTIFIED",
  "rootCause": {
    "code": "PROCEDURE_GAP",
    "description": "Operator skipped the needle re-thread step after the changeover; SOP-CS-014 not enforced.",
    "selectedBy": {
      "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RINV",
      "displayName": "Sara Khan",
      "role": "RESOLVER"
    },
    "selectedAt": "2026-07-01T10:14:23Z"
  },
  "methodology": {
    "value": "FIVE_WHYS",
    "rationale": null,
    "lockedAt": null
  },
  "checklistProgress": {
    "completedCount": 8,
    "totalCount": 8,
    "percent": 100,
    "lastTickAt": "2026-07-01T10:14:23Z"
  },
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "triagedAt": "2026-07-01T08:23:11Z",
    "approvedAt": "2026-07-01T08:42:11Z",
    "investigationStartedAt": "2026-07-01T09:01:11Z",
    "investigationCompletedAt": null,
    "routedTo": { "approvalLevel": "L1", "approverRole": "SUPERVISOR" },
    "claimedBy": null,
    "state": "INVESTIGATION",
    "slaStage": "HEALTHY",
    "investigationSlaDueAt": "2026-07-02T09:01:11Z",
    "investigationSlaRemainingSeconds": 79200,
    "slaStatus": "ON_TRACK"
  },
  "stageExitEligibility": {
    "canTransitionToRcaReview": true,
    "blockReason": null
  },
  "auditEventIds": [
    "ae_01J8ZQ9F0MX7K2N5V4T8W6RAUD12",
    "ae_01J8ZQ9F0MX7K2N5V4T8W6RAUD13",
    "ae_01J8ZQ9F0MX7K2N5V4T8W6RAUD14"
  ],
  "errors": []
}
```

| Response field | Type | Notes |
|----------------|------|-------|
| `investigationId` | UUID | Server-generated; stable across re-saves (upsert key is `(case_id, investigation_lead)`). |
| `methodology.lockedAt` | timestamp \| null | Non-null once the case transitions out of `INVESTIGATION`. Subsequent changes write `INVESTIGATION_METHODOLOGY_CHANGED` audit rows. |
| `checklistProgress.percent` | int | Authoritative recompute from `investigation_checklist_progress` history (Monitoring §12.3 GrillMe — derived; never mutated). |
| `lifecycle.investigationSlaDueAt` | timestamp | Resolver SLA clock (`[Default] 24h`, configurable per §18.3). |
| `lifecycle.slaStatus` | enum `ON_TRACK \| AT_RISK \| BREACHED` | At-risk threshold: within 25% of the SLA remaining. |
| `stageExitEligibility.canTransitionToRcaReview` | bool | `true` when the checklist is at 100% **and** `investigationStatus = "ROOT_CAUSE_IDENTIFIED"`. The actual transition is fired by the engine when an `approval_event` row with `approval_stage = "RCA_SIGNOFF"` and `action = "REQUEST_REVIEW"` exists (per Monitoring §2.5 and AC-INV-04). |
| `stageExitEligibility.blockReason` | string \| null | When `canTransitionToRcaReview = false`, carries the reason (e.g., `"ROOT_CAUSE_REQUIRED"`, `"CHECKLIST_INCOMPLETE"`). |

**Failure modes**:

| Status | When |
|--------|------|
| **400** | Malformed JSON or missing `Idempotency-Key`. |
| **401 / 403** | Missing JWT, role not in §1.3.1, or no case visibility. |
| **404** | Case not visible to caller. |
| **409** | `expectedVersion` mismatch **OR** `Idempotency-Key` reused with a different payload hash. |
| **422** | `investigationStatus = "ROOT_CAUSE_IDENTIFIED"` without `rootCause.code`; `methodology.value = "OTHER"` with `rationale` < 50 chars (`METHODOLOGY_RATIONALE_TOO_SHORT`); `blockedReason` missing when `investigationStatus = "BLOCKED"`; `checklistProgress[].itemIndex` not in the active template; selecting a `rootCause.code` outside the controlled vocabulary. |
| **429** | Rate-limited. |

**Example 422 — methodology rationale too short**:

```json
{
  "type": "https://errors.factoryshield/validation",
  "title": "Validation failed",
  "status": 422,
  "detail": "methodology.rationale must be at least 50 characters when methodology.value = 'OTHER'.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/investigation",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "field": "methodology.rationale", "code": "METHODOLOGY_RATIONALE_TOO_SHORT", "message": "length 12 < minimum 50." }
  ]
}
```

---### 4.2 `POST /v1/incidents/{incidentId}/capa`

**Purpose**: Create a CAPA (Corrective and Preventive Action) attached to the incident. The endpoint is **multi-call**: the Resolver may create one CAPA per call, but the API supports creating multiple CAPAs for the same case via repeated calls (per Resolver US-3 AC-3). The endpoint is **not idempotent** in the upsert sense — distinct calls create distinct CAPAs; the `Idempotency-Key` guards against duplicate submits on the same key.

- **Authorized Roles**: `RESOLVER` (case-of-record or named Investigation Lead). See §1.3.1. `COMPLIANCE_OFFICER` and `PLANT_MANAGER` are **not** permitted to create CAPAs (they sit on the verification / co-sign side per §2.5).
- **Idempotency-Key**: required.
- **Pre-conditions** (engine-level guard; AC-INV-04 / AC-CAPA-01):
  - An approved RCA exists: at least one `approval_event` row with `approval_stage = "RCA_SIGNOFF"` and `action = "APPROVE"` is on the case. The server rejects CAPA creation otherwise with **HTTP 422** and `code = "RCA_SIGNOFF_MISSING"`.
  - Case is in `CAPA_EXECUTION` (the engine auto-transitions from `RCA_REVIEW` on RCA approval; explicit auto-transition is not the Resolver's responsibility here).
  - If the case has undergone **two or more** `CAPA_VERIFICATION = REJECT` events (the rejection-loop count threshold, default 2 per Monitoring §2.5.2 / §18.3 `[Configurable]`), then the engine requires a **fresh** `RCA_SIGNOFF = APPROVE` row written **after** the most recent rejection before any new CAPA can be created. Otherwise the server returns **HTTP 422** with `code = "FRESH_RCA_REQUIRED"`. This is the AC-CAPA-05 invariant.
  - A `rootCauseCode` is already selected on the case (`investigations.root_cause_code IS NOT NULL`); the case-level root cause is reused as the CAPA's contextual anchor (no re-selection required).
- **Side effects**:
  - Inserts a `corrective_action` row (universal-factory, no industry-specific fields) linked to the case.
  - Inserts `case_state_log` row with `metadata_json.event_subtype = "CAPA_CREATED"` (Monitoring §12.1.1).
  - Updates `cases.capa_count` and bumps `cases.version`.
  - Starts the CAPA SLA sub-clock for **this CAPA**, with `capa_sla_due_at = min(dueDate, now + CAPA_SLA)` (default 72h per §4.5; configurable per §18.3 `[Configurable]`).
  - Does **not** transition case state — the case is already in `CAPA_EXECUTION`.
  - Fires notification per Monitoring §13.3: `ASSIGNED` (push + email to `assigned_owner`); `STATUS_CHANGED` to the case-of-record Resolver.

**Request body**:

```json
{
  "expectedVersion": 12,
  "actionTitle": "Re-thread needle stations 11 & 12 after every changeover",
  "actionDescription": "Operators on line 3 stations 11 and 12 must re-thread the needle per SOP-CS-014 after each changeover. Line Leader verifies and signs off.",
  "capaType": "CORRECTIVE",
  "priority": "HIGH",
  "assignedOwner": {
    "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RPLT",
    "displayName": "Bilal Ahmed"
  },
  "delegatedApprover": null,
  "dueDate": "2026-07-03T08:00:00Z",
  "completionPercentage": 0,
  "initialStatus": "OPEN",
  "linkedCapaIds": [],
  "evidenceNote": "First implementation; rollout to lines 1–8 begins with line 3.",
  "expectedClosureWindowHours": 72,
  "notify": ["PLANT_MANAGER"]
}
```

#### 4.2.1 Field Specification

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `expectedVersion` | int | Yes | Optimistic concurrency; matches `cases.version`. |
| `actionTitle` | string(160) | Yes | Worker-facing title. |
| `actionDescription` | string(2000) | No | Free-text detail. |
| `capaType` | enum `CORRECTIVE \| PREVENTIVE` | Yes | Universal-factory distinction (no industry-specific sub-types). A CAPA may be both; create two separate CAPAs in that case. |
| `priority` | enum `LOW \| MEDIUM \| HIGH \| CRITICAL` | Yes | Drives sub-clock weighting and notification priority. |
| **`assignedOwner`** | object | **Yes** | The named user responsible for executing the CAPA. The server validates that the user holds a role with department / facility match for the case. |
| `assignedOwner.userId` | UUID | Yes | |
| `assignedOwner.displayName` | string | Yes | Server-echoed; the system of record is `userId`. |
| `delegatedApprover` | object \| null | No | A second named user (often a department head) who co-signs completion. When present, a `CAPA_VERIFICATION` approval event requires this user's signature in addition to the Compliance Officer's (per §2.5 RACI Activity 16). |
| `dueDate` | timestamp | Yes | **Mandatory**, per Resolver US-3 AC-2. The server validates `dueDate ≤ now + maxCapaHorizonDays` (configurable; default 30 days) and warns (HTTP 422 `DUE_DATE_OUT_OF_HORIZON`) if exceeded. The server **also** computes `capa_sla_due_at = min(dueDate, now + CAPA_SLA default 72h)` and uses the closer bound for E-9 arming. |
| `completionPercentage` | int | No | Default `0`. Allowed range `0 ≤ x ≤ 100`. When the value would imply a state transition (e.g., `100` without `COMPLETED`), the server treats it as a hint and re-derives `actionStatus` from the PATCH endpoint. |
| `initialStatus` | enum `OPEN \| IN_PROGRESS` | No | Default `OPEN`. Setting `IN_PROGRESS` on create is permitted (the CAPA is implicitly "in flight" when the assigned_owner has already begun). `COMPLETED`, `CANCELLED`, `VERIFIED`, and `OVERDUE` are rejected as `initialStatus` (HTTP 422 `INVALID_INITIAL_STATUS`). |
| `linkedCapaIds` | array of UUID | No | Cross-references to other CAPAs (e.g., this corrective CAPA executes a prior preventive CAPA's defined action). When provided, the server validates that every referenced CAPA exists on the same case and that the caller has visibility. |
| `evidenceNote` | string(1000) | No | Free-text note attached to the creation audit row. |
| `expectedClosureWindowHours` | int | No | The Resolver's planning estimate. Defaults to the configured CAPA SLA (`[Default] 72h`). Stored for the Resolver dashboard; **does not** alter the SLA clock — that uses `capa_sla_due_at` derived from `dueDate`. |
| `notify` | array of role enums | No | Additional roles to copy (default empty). Honored subject to anti-spam dedupe (Monitoring §13.4). |

**Response — 201 Created**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "capaId": "capa_01J8ZQ9G0MX7K2N5V4T8W6RCAP1",
  "previousState": "CAPA_EXECUTION",
  "currentState": "CAPA_EXECUTION",
  "capa": {
    "capaId": "capa_01J8ZQ9G0MX7K2N5V4T8W6RCAP1",
    "actionTitle": "Re-thread needle stations 11 & 12 after every changeover",
    "actionDescription": "Operators on line 3 stations 11 and 12 must re-thread the needle per SOP-CS-014 after each changeover. Line Leader verifies and signs off.",
    "capaType": "CORRECTIVE",
    "priority": "HIGH",
    "completionPercentage": 0,
    "actionStatus": "OPEN",
    "assignedOwner": {
      "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RPLT",
      "displayName": "Bilal Ahmed",
      "role": "MAINTENANCE_ENGINEER"
    },
    "delegatedApprover": null,
    "dueDate": "2026-07-03T08:00:00Z",
    "createdBy": {
      "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RINV",
      "displayName": "Sara Khan",
      "role": "RESOLVER"
    },
    "createdAt": "2026-07-01T10:42:11Z"
  },
  "sla": {
    "capaSlaDueAt": "2026-07-03T08:00:00Z",
    "capaSlaMinutes": 4440,
    "slaStatus": "ON_TRACK"
  },
  "loopContext": {
    "capaRejectionLoopCount": 0,
    "freshRcaRequired": false,
    "freshRcaApprovedAt": "2026-07-01T10:01:11Z"
  },
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "triagedAt": "2026-07-01T08:23:11Z",
    "approvedAt": "2026-07-01T08:42:11Z",
    "rcaSignedOffAt": "2026-07-01T10:01:11Z",
    "capaStartedAt": "2026-07-01T10:42:11Z",
    "state": "CAPA_EXECUTION",
    "routedTo": { "approvalLevel": "L1", "approverRole": "SUPERVISOR" }
  },
  "auditEventIds": ["ae_01J8ZQ9G0MX7K2N5V4T8W6RAUD15"],
  "errors": []
}
```

| Response field | Type | Notes |
|----------------|------|-------|
| `capaId` | UUID | Server-generated. |
| `sla.capaSlaMinutes` | int | `capaSlaDueAt − createdAt` rounded to minutes. The server uses **`min(dueDate, now + CAPA_SLA)`** for the E-9 arming boundary. |
| `loopContext.capaRejectionLoopCount` | int | The number of `CAPA_VERIFICATION = REJECT` events already on the case (per Monitoring §2.5.2). Once this number reaches the configured threshold (default 2), the server will not accept new CAPAs without a fresh RCA sign-off, and the existing CAPAs on the case must be re-verified. |
| `loopContext.freshRcaRequired` | bool | `true` when the rejection-loop count has crossed the threshold and no fresh RCA sign-off exists. Surfaced to the Resolver for transparency. |
| `loopContext.freshRcaApprovedAt` | timestamp \| null | When a fresh RCA was signed off after the most recent rejection, this carries its `server_timestamp`. |

**Failure modes**:

| Status | When |
|--------|------|
| **400** | Malformed JSON or missing `Idempotency-Key`. |
| **401 / 403** | Missing JWT, role not in §1.3.1, or no case visibility. |
| **404** | Case not visible to caller. |
| **409** | `expectedVersion` mismatch **OR** `Idempotency-Key` reused with a different payload hash. |
| **422** | `RCA_SIGNOFF_MISSING` (no approval event for RCA); `FRESH_RCA_REQUIRED` (rejection-loop count ≥ threshold and no fresh RCA); `INVALID_INITIAL_STATUS`; `DUE_DATE_OUT_OF_HORIZON`; `assignedOwner` lacks case visibility; any `linkedCapaIds` not on this case. |
| **429** | Rate-limited. |

**Example 422 — fresh RCA required (AC-CAPA-05)**:

```json
{
  "type": "https://errors.factoryshield/loop-blocked",
  "title": "Fresh RCA required",
  "status": 422,
  "detail": "CAPA verification has been rejected more than twice; a fresh RCA sign-off is required before new CAPAs can be created.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/capa",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    {
      "code": "FRESH_RCA_REQUIRED",
      "message": "Case has 2 CAPA_VERIFICATION = REJECT events; a fresh ROOT_CAUSE_SIGN_OFF = APPROVE is required.",
      "capaRejectionLoopCount": 2,
      "freshRcaApprovedAt": null
    }
  ]
}
```

---### 4.3 `PATCH /v1/incidents/{incidentId}/capa/{capaId}/status`

**Purpose**: Update the progress and status of an existing CAPA. The endpoint is the Resolver's primary progress-tracking surface (Resolver US-6 AC-1, AC-2, AC-3). It supports `OPEN → IN_PROGRESS → COMPLETED → VERIFIED` transitions, plus `CANCELLED` (closure-by-cancellation, e.g., when the CAPA is no longer applicable) and the engine-managed `OVERDUE` transition (which the server applies automatically when the CAPA breaches its SLA — see Monitoring §4.5 / E-9 in §7.3; the Resolver cannot *set* `OVERDUE` from this endpoint, but a PATCH that crosses the SLA breach boundary may be **rejected**).

- **Authorized Roles**:
  - **Owner update**: the CAPA's `assigned_owner` **or** the case-of-record Resolver / Investigation Lead.
  - **Override update**: `PLANT_MANAGER` (`OPERATIONAL_OVERRIDE`) or `COMPLIANCE_OFFICER` (`VERIFICATION_OVERRIDE` / `E9_REMEDIATION`).
  - See §1.3.1.
- **Idempotency-Key**: required.
- **Pre-conditions** (engine-level guards; AC-CAPA-03):
  - The CAPA exists, belongs to the case, and is not in a terminal locked state (`COMPLETED`, `VERIFIED`, `CANCELLED` are terminal for owner updates; only override paths may reopen, and only under documented conditions).
  - When the caller attempts to set `actionStatus = "VERIFIED"`, the engine requires a prior `approval_event` row with `approval_stage = "CAPA_VERIFICATION"` and `action = "APPROVE"` for this CAPA. Otherwise the server returns **HTTP 422** and `code = "VERIFICATION_APPROVAL_MISSING"`.
  - When the case is in `CAPA_EXECUTION` and the CAPA's `capa_sla_due_at` is breached, the server may **reject** an attempt to set `actionStatus = "IN_PROGRESS"` or `"COMPLETED"` if the override reason is missing (HTTP 422 `E9_BREACH_ACKNOWLEDGMENT_REQUIRED`). Acknowledging the breach with `overrideReason.acknowledgeE9Breach = true` and a reason of length ≥ 20 chars permits the update; the audit row carries `metadata_json.e9_acknowledged = true`.
  - When the case is in `VERIFICATION` and the CAPA is being set to `COMPLETED` after a `CAPA_VERIFICATION = REJECT` event, the engine arms the **rejection-loop counter** and surfaces `loopContext` (see Response). The PATCH does **not** itself fire the loop; that is fired by the verification approval flow.
- **Side effects**:
  - Inserts `case_state_log` row with `metadata_json.event_subtype = "ACTION_STATUS_CHANGED"` (Monitoring §12.1.1).
  - Updates `corrective_action.completion_percentage`, `action_status`, `completion_date` (when applicable), `verified_at` (when applicable — only via the verification approval flow, not via this PATCH), and bumps the row's optimistic-concurrency token.
  - When the new status is `COMPLETED`, inserts a `CAPA_COMPLETED` row in `case_state_log` with the closure reason.
  - When the CAPA breaches SLA and the engine transitions to `OVERDUE`, rule **E-9** fires (§7.3) — see also §5.1 below. The PATCH endpoint itself does **not** transition to `OVERDUE`; the engine's SLA worker does.
  - When the case's rejection-loop count has reached the threshold (default 2; Monitoring §2.5.2), the response surfaces `loopContext.escalated = true` so the Resolver UI can warn the user that further verification rejections will require a fresh RCA.
  - Fires notification per Monitoring §13.3: `STATUS_CHANGED` (push + email to owner + Resolver + Plant Manager when status transitions to `COMPLETED` or `CANCELLED`).

**Request body**:

```json
{
  "expectedVersion": 13,
  "expectedCapaVersion": 2,
  "actionStatus": "IN_PROGRESS",
  "completionPercentage": 40,
  "progressNote": "SOP-CS-014 update drafted; line-3 line leader briefed.",
  "evidenceNote": "SOP revision v3 attached to attachments endpoint.",
  "closureReason": null,
  "override": {
    "isOverride": false,
    "overrideRole": null,
    "overrideReason": null,
    "acknowledgeE9Breach": false
  },
  "linkedCapaIds": [],
  "blockedReason": null
}
```

When transitioning to `COMPLETED`:

```json
{
  "expectedVersion": 13,
  "expectedCapaVersion": 4,
  "actionStatus": "COMPLETED",
  "completionPercentage": 100,
  "progressNote": "All changeover teams re-trained; stations 11 & 12 verified at 100% over 24h.",
  "evidenceNote": "Training log + station verification photos uploaded via /attachments endpoint.",
  "closureReason": "PROCEDURE_UPDATED",
  "override": {
    "isOverride": false,
    "overrideRole": null,
    "overrideReason": null,
    "acknowledgeE9Breach": false
  },
  "linkedCapaIds": []
}
```

When an `E-9` breach has occurred and the caller is acknowledging it:

```json
{
  "expectedVersion": 13,
  "expectedCapaVersion": 5,
  "actionStatus": "IN_PROGRESS",
  "completionPercentage": 65,
  "progressNote": "Late but in flight; station retrofit scheduled for tonight.",
  "override": {
    "isOverride": true,
    "overrideRole": "PLANT_MANAGER",
    "overrideReason": "Operational override: genuine in-flight progress; E-9 breach acknowledged and verified.",
    "acknowledgeE9Breach": true
  }
}
```

#### 4.3.1 Field Specification

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `expectedVersion` | int | Yes | Optimistic concurrency on `cases.version`. |
| `expectedCapaVersion` | int | Yes | Optimistic concurrency on `corrective_action.version`. Mismatch → **HTTP 409** carrying `currentCapaVersion`. |
| `actionStatus` | enum `CapaActionStatus` | Yes | Target status. Allowed target values depend on the current status; see §4.3.2 transition matrix. |
| `completionPercentage` | int | No | `0 ≤ x ≤ 100`. Server enforces `actionStatus = "COMPLETED"` only when `completionPercentage = 100`. |
| `progressNote` | string(2000) | No | Free-text note attached to the status-change audit row. |
| `evidenceNote` | string(1000) | No | Free-text note linking the CAPA's evidence artifacts (binary upload handled out-of-band via `api-contracts-incident.md` §4.6). |
| `closureReason` | enum `CapaClosureReason` | Conditional | **Required** when `actionStatus ∈ {COMPLETED, CANCELLED}`. The server uses this for KPI denominators (Monitoring §17.2 — CAPA Completion Rate excludes `CANCELLED`). |
| `override` | object | Yes | See nested field spec below. |
| `override.isOverride` | bool | Yes | When `false`, the caller must hold owner-level authority (§1.3.1). When `true`, the caller must hold `PLANT_MANAGER` or `COMPLIANCE_OFFICER` role and provide `overrideRole` + `overrideReason`. |
| `override.overrideRole` | enum `PLANT_MANAGER \| COMPLIANCE_OFFICER` | Conditional | Required when `isOverride = true`. |
| `override.overrideReason` | enum `OPERATIONAL_OVERRIDE \| VERIFICATION_OVERRIDE \| E9_REMEDIATION` | Conditional | Required when `isOverride = true`. |
| `override.acknowledgeE9Breach` | bool | Conditional | Required `true` when an E-9 SLA breach is active on the CAPA and the caller wants the update to be accepted. The server writes `metadata_json.e9_acknowledged = true` and a separate `e9_acknowledgment` audit row. |
| `linkedCapaIds` | array of UUID | No | Optional cross-references added during this update. |
| `blockedReason` | string(1000) | Conditional | Required when `actionStatus = "BLOCKED"` (universal extension of the Resolver US-6 AC-3 "blocked" concept). The engine pauses the CAPA SLA clock and surfaces the case on the Compliance Dashboard. |

#### 4.3.2 Allowed Status Transitions

| From | To | Allowed? | Conditions |
|------|----|---------|------------|
| `OPEN` | `IN_PROGRESS` | Yes | Standard progression. |
| `OPEN` | `CANCELLED` | Yes (owner or override) | `closureReason` required. |
| `OPEN` | `BLOCKED` | Yes (owner) | `blockedReason` required. |
| `IN_PROGRESS` | `COMPLETED` | Yes (owner or override) | `closureReason` required; `completionPercentage = 100`. |
| `IN_PROGRESS` | `CANCELLED` | Yes (owner or override) | `closureReason` required. |
| `IN_PROGRESS` | `BLOCKED` | Yes (owner) | `blockedReason` required. |
| `IN_PROGRESS` | `OVERDUE` | **Engine-only** | Server rejects Resolver-set `OVERDUE` with HTTP 422 `INVALID_TRANSITION`. |
| `COMPLETED` | `VERIFIED` | **Verification approval flow only** | Engine requires a prior `CAPA_VERIFICATION = APPROVE` `approval_event` for this CAPA. This PATCH will not transition to `VERIFIED`; the verification flow does. |
| `COMPLETED` | (any other) | **No** | Terminal for owner updates; override can reopen via `overrideReason = VERIFICATION_OVERRIDE` and `closureReason` review. |
| `VERIFIED` | (any) | **No** | Fully locked, immutable (per Monitoring §12.1.10 — approval_event rows are INSERT-only). Reopen requires Compliance dual-control through the identity-unmask pathway. |
| `CANCELLED` | (any) | **No** | Terminal. |
| `OVERDUE` | `IN_PROGRESS` | Yes (owner or override) | After Resolver logs substantive progress (Resolver US-6 AC-3 / Monitoring §4.5 GrillMe row: rule E-9 is auto-resolved by progress logged within 4h of breach). |
| `OVERDUE` | `COMPLETED` | Yes (owner or override) | `closureReason` required; rule E-9 auto-resolves. |
| `BLOCKED` | `IN_PROGRESS` | Yes (owner) | When the block is resolved. |
| `BLOCKED` | `CANCELLED` | Yes (owner or override) | `closureReason` required. |

#### 4.3.3 Response — 200 OK

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "capaId": "capa_01J8ZQ9G0MX7K2N5V4T8W6RCAP1",
  "capaVersion": 3,
  "previousStatus": "OPEN",
  "currentStatus": "IN_PROGRESS",
  "completionPercentage": 40,
  "completionDate": null,
  "closureReason": null,
  "sla": {
    "capaSlaDueAt": "2026-07-03T08:00:00Z",
    "capaSlaRemainingSeconds": 170000,
    "slaStatus": "ON_TRACK",
    "e9Armed": false,
    "e9FiredAt": null,
    "e9AcknowledgedAt": null
  },
  "loopContext": {
    "capaRejectionLoopCount": 0,
    "freshRcaRequired": false,
    "escalated": false,
    "threshold": 2
  },
  "lifecycle": {
    "state": "CAPA_EXECUTION",
    "routedTo": { "approvalLevel": "L1", "approverRole": "SUPERVISOR" }
  },
  "auditEventIds": [
    "ae_01J8ZQ9H0MX7K2N5V4T8W6RAUD16",
    "ae_01J8ZQ9H0MX7K2N5V4T8W6RAUD17"
  ],
  "errors": []
}
```

**Response — 200 OK (transition to `COMPLETED`)**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "capaId": "capa_01J8ZQ9G0MX7K2N5V4T8W6RCAP1",
  "capaVersion": 5,
  "previousStatus": "IN_PROGRESS",
  "currentStatus": "COMPLETED",
  "completionPercentage": 100,
  "completionDate": "2026-07-02T19:42:11Z",
  "closureReason": "PROCEDURE_UPDATED",
  "sla": {
    "capaSlaDueAt": "2026-07-03T08:00:00Z",
    "capaSlaRemainingSeconds": 44271,
    "slaStatus": "ON_TRACK",
    "e9Armed": false,
    "e9FiredAt": null,
    "e9AcknowledgedAt": null
  },
  "loopContext": {
    "capaRejectionLoopCount": 0,
    "freshRcaRequired": false,
    "escalated": false,
    "threshold": 2
  },
  "stageExitEligibility": {
    "canTransitionToVerification": true,
    "blockReason": null
  },
  "lifecycle": {
    "state": "CAPA_EXECUTION",
    "allCapasCompletedCount": 1,
    "allCapasTotalCount": 2
  },
  "auditEventIds": ["ae_01J8ZQ9H0MX7K2N5V4T8W6RAUD18"],
  "errors": []
}
```

| Response field | Type | Notes |
|----------------|------|-------|
| `capaVersion` | int | New optimistic-concurrency token. |
| `previousStatus` / `currentStatus` | enum | Mirror of the transition. |
| `sla.e9Armed` | bool | `true` when the CAPA's clock has crossed the E-9 arming threshold (Monitoring §7.3). The breach notification (`CAPA_Overdue`, §13.3) fires once, at the breach boundary. |
| `sla.e9FiredAt` | timestamp \| null | When `e9Armed = true`, the server timestamp at which E-9 fired. |
| `sla.e9AcknowledgedAt` | timestamp \| null | When the override path was used to acknowledge the breach (`override.acknowledgeE9Breach = true`). |
| `loopContext.capaRejectionLoopCount` | int | The number of `CAPA_VERIFICATION = REJECT` events already on the case. |
| `loopContext.escalated` | bool | `true` when the rejection-loop count has reached the threshold; surfaced as a warning in the Resolver UI. |
| `loopContext.threshold` | int | The configured threshold (default 2; Monitoring §18.3 `[Configurable]`). |
| `stageExitEligibility.canTransitionToVerification` | bool | `true` when **all** CAPAs on the case are in `COMPLETED` (or `CANCELLED`). The actual transition is fired by the engine when an `approval_event` with `approval_stage = "CAPA_VERIFICATION"` and `action = "REQUEST_REVIEW"` exists (Monitoring §2.5 / AC-CAPA-03). |
| `lifecycle.allCapasCompletedCount` | int | Number of CAPAs on the case in `COMPLETED` or `CANCELLED`. |
| `lifecycle.allCapasTotalCount` | int | Total CAPAs on the case. |

**Failure modes**:

| Status | When |
|--------|------|
| **400** | Malformed JSON or missing `Idempotency-Key`. |
| **401 / 403** | Missing JWT; caller is not the CAPA owner / case-of-record Resolver / override role; or no case visibility. |
| **404** | Case or CAPA not visible to caller. |
| **409** | `expectedVersion` mismatch, `expectedCapaVersion` mismatch, or `Idempotency-Key` reused with a different payload hash. |
| **422** | `INVALID_TRANSITION` (e.g., attempting to set `VERIFIED`, `OVERDUE`, or an out-of-matrix transition); `VERIFICATION_APPROVAL_MISSING` (attempting `VERIFIED` without `CAPA_VERIFICATION = APPROVE`); `E9_BREACH_ACKNOWLEDGMENT_REQUIRED` (CAPA is past `capa_sla_due_at` and `override.acknowledgeE9Breach` is missing or `overrideReason` is shorter than 20 chars); `closureReason` missing when transitioning to `COMPLETED` or `CANCELLED`; `blockedReason` missing when transitioning to `BLOCKED`; `completionPercentage != 100` when transitioning to `COMPLETED`; `OVERRIDE_FORBIDDEN` (non-override caller set `override.isOverride = true`); `OVERRIDE_REQUIRED` (terminal status reset attempted without override). |
| **429** | Rate-limited. |

**Example 422 — E-9 breach acknowledgment required**:

```json
{
  "type": "https://errors.factoryshield/sla-breach",
  "title": "E-9 breach acknowledgment required",
  "status": 422,
  "detail": "This CAPA has breached its SLA; an override with acknowledgeE9Breach = true and a reason of length ≥ 20 is required.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/capa/capa_01J8ZQ9G0MX7K2N5V4T8W6RCAP1/status",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    {
      "code": "E9_BREACH_ACKNOWLEDGMENT_REQUIRED",
      "message": "capa_sla_due_at = 2026-07-01T10:00:00Z; now = 2026-07-01T12:42:11Z.",
      "e9FiredAt": "2026-07-01T10:00:00Z",
      "minOverrideReasonLength": 20
    }
  ]
}
```

**Example 422 — VERIFIED requires prior approval**:

```json
{
  "type": "https://errors.factoryshield/verification-missing",
  "title": "Verification approval required",
  "status": 422,
  "detail": "Setting actionStatus = VERIFIED is reserved for the verification approval flow.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/capa/capa_01J8ZQ9G0MX7K2N5V4T8W6RCAP1/status",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    {
      "code": "VERIFICATION_APPROVAL_MISSING",
      "message": "No approval_event row exists with approval_stage = 'CAPA_VERIFICATION' and action = 'APPROVE' for this CAPA."
    }
  ]
}
```

---

## 5. Cross-Cutting Rules

### 5.1 CAPA SLA & E-9 Behavior

The CAPA SLA is bound to **each individual CAPA**, not to the case as a whole (per Resolver US-3 AC-2 and Monitoring §4.5.1):

- **Default CAPA SLA**: **72 hours**, configurable per §18.3 `[Configurable]`. The Resolver's `dueDate` is **clamped** to `min(dueDate, now + CAPA_SLA)` for the E-9 arming boundary, even though the visible `dueDate` may exceed this. This ensures the breach detection runs against the SLA clock, not the planner's intent.
- **E-9 firing** (Monitoring §7.3): when `capa_sla_due_at < now` for any CAPA on the case, the engine fires rule **E-9** and emits:
  - `case_state_log` row with `metadata_json.event_subtype = "CAPA_OVERDUE"`.
  - `escalation_event` row with `rule_id = "E-9"`.
  - Notifications per Monitoring §13.3: `CAPA_Overdue` (push + email to CAPA owner, Compliance Officer, Plant Manager).
  - The Compliance Dashboard surfaces the case as **Overdue CAPA**.
- **E-9 self-resolution** (Monitoring §4.5 GrillMe row): if the CAPA Owner logs **substantive progress** within 4 hours of the breach (e.g., a status transition to `IN_PROGRESS` or `COMPLETED` with `completionPercentage ≥ 25`), the alert is auto-resolved. The CAPA still completes within the original SLA window unless a formal pause is granted.
- **Loop-driven E-9 escalation** (Monitoring §7.3): when `CAPA_VERIFICATION = REJECT` has been re-opened to `CAPA_EXECUTION` **more than twice** without closure, E-9 also fires and the case is flagged **Repeat-Failure CAPA**. Closure is forbidden until a fresh `RCA_SIGNOFF = APPROVE` is obtained (AC-CAPA-05).
- **E-9 acknowledgment** (this contract §4.3): when the SLA is already breached and the Resolver wishes to update status, the `override` block must carry `acknowledgeE9Breach = true` and `overrideReason` of length ≥ 20. The audit row carries `metadata_json.e9_acknowledged = true` and a separate `e9_acknowledgment` audit row is written (per Monitoring §4.5.2 audit-loggable-activity rule).

### 5.2 Rejection-Loop Governance

The CAPA verification rejection loop is governed by Monitoring §2.5.2 and AC-CAPA-04 / AC-CAPA-05:

1. **`CAPA_VERIFICATION = REJECT`** transitions the case from `VERIFICATION` back to `CAPA_EXECUTION`.
2. **`capaRejectionLoopCount`** is incremented by 1 for each such event.
3. **First rejection**: the existing CAPA may be reopened (PATCH `/status` to `IN_PROGRESS`); the `RCA_SIGNOFF` is unchanged.
4. **Second rejection**: rule E-9 fires; the case is flagged **Overdue CAPA** on the Compliance Dashboard.
5. **Threshold (default 2) crossed**: a fresh `RCA_SIGNOFF = APPROVE` `approval_event` row is required before any new CAPA can be created (`POST /capa` returns HTTP 422 `FRESH_RCA_REQUIRED`) and the engine requires the **same** to exist before allowing the case to exit `CAPA_EXECUTION` (AC-CAPA-05).
6. **Threshold is configurable** per Monitoring §18.3 `[Configurable]`; the current value is echoed in `loopContext.threshold` in every CAPA-related response.

The response payload for both `/capa` (§4.2) and `/capa/{id}/status` (§4.3) carries the `loopContext` block so the Resolver UI can warn the user proactively.

### 5.3 Audit Trail Guarantees

All endpoints in this contract write to the audit trail as INSERT-only rows (Monitoring §3.4 / §12.3). For each mutation, the following rows are produced in a single DB transaction:

1. `case_state_log` row carrying `metadata_json.event_subtype` matching the operation:
   - `INVESTIGATION_STARTED`, `INVESTIGATION_SAVED`, `ROOT_CAUSE_SET`, `INVESTIGATION_METHODOLOGY_SET`, `INVESTIGATION_METHODOLOGY_CHANGED` (§4.1).
   - `CAPA_CREATED` (§4.2).
   - `ACTION_STATUS_CHANGED`, `CAPA_COMPLETED`, `CAPA_CANCELLED` (§4.3).
2. `investigation_checklist_progress` rows (§12.1.9) for every checklist tick in §4.1.
3. `e9_acknowledgment` row when `override.acknowledgeE9Breach = true` (§4.3).
4. `identity_access_audit` row (§1.8) when an unmasked confidential identity is read.

Atomicity is enforced at the API layer (Monitoring NFR-REL-01): a failed audit insert fails the whole operation.

### 5.4 Optimistic Concurrency Recap

Every mutation in this contract uses **two** concurrency tokens:

- `expectedVersion` (int) — matches `cases.version`.
- `expectedCapaVersion` (int, PATCH only) — matches `corrective_action.version`.

Mismatch on either returns **HTTP 409 Conflict** with the current state echoed in the response so the client may refetch and retry.

### 5.5 Idempotency Recap

Every mutation MUST include an `Idempotency-Key` UUID header. Re-using a key with a different payload returns **HTTP 409**. The cache lifetime is **24 hours**.

### 5.6 Universal-Factory Posture

This contract makes **no assumption** about the industry in which the system is deployed. The CAPA model is intentionally generic: `CORRECTIVE` vs `PREVENTIVE`, universal root-cause codes (equipment, procedure, human, design, external), universal investigation methodologies, and universal closure reasons. Where an industry template adds optional contextual fields (e.g., garment-specific `style_number`), they are passed through unchanged as opaque `metadata_json` and never block a Resolver action.

### 5.7 Confidentiality Recap

All endpoints honor the case's `reportingMode` per §1.8. `RESOLVER` sees masked identity on confidential cases; `COMPLIANCE_OFFICER` and `PLANT_MANAGER` may unmask with an audit-logged action. Anonymous cases contain no reporter identity at any endpoint.

---

## 6. Validation Summary (Cheat-Sheet)

| Endpoint | Key Required Fields | Authorized Roles |
|----------|---------------------|------------------|
| `POST /v1/incidents/{id}/investigation` | `expectedVersion`; `investigationStatus`; `rootCause.code` (when `ROOT_CAUSE_IDENTIFIED`); `methodology.value` (mandatory on first checklist tick; `methodology.rationale ≥ 50 chars` when `OTHER`); `checklistProgress[]` with `itemIndex`, `itemLabel`, `completed`. | `RESOLVER`, `INVESTIGATION_LEAD`, `COMPLIANCE_OFFICER`, `PLANT_MANAGER` |
| `POST /v1/incidents/{id}/capa` | `expectedVersion`; `actionTitle`; `capaType`; `priority`; `assignedOwner.userId`; `dueDate`; `closureReason` (when initial `COMPLETED` — not permitted here); RCA must already be approved. | `RESOLVER`, `INVESTIGATION_LEAD` |
| `PATCH /v1/incidents/{id}/capa/{capaId}/status` | `expectedVersion`; `expectedCapaVersion`; `actionStatus` (within §4.3.2 transition matrix); `completionPercentage = 100` when `COMPLETED`; `closureReason` when `COMPLETED`/`CANCELLED`; `override` (with `acknowledgeE9Breach` and `overrideReason ≥ 20 chars` when SLA is breached). | CAPA `assigned_owner`, case-of-record Resolver/Investigation Lead, `PLANT_MANAGER` (operational override), `COMPLIANCE_OFFICER` (verification override / E-9 remediation) |

---

## 7. Out of Scope (For Future Contracts)

- **RCA sign-off / multi-stage approval** — Monitoring §2.5 (separate contract on `approval_event`).
- **CAPA verification approval flow** — the `POST .../capa/{id}/verify` endpoint that writes `CAPA_VERIFICATION = APPROVE / REJECT` `approval_event` rows. The verification approval is what transitions a CAPA to `VERIFIED`; this PATCH does not write `VERIFIED` directly.
- **Case closure approval** — Monitoring §2.5 `CASE_CLOSURE` (separate contract).
- **Attachment binary upload via pre-signed URL** — `api-contracts-incident.md` §4.6.
- **Identity unmask** — Monitoring §9.4 (Compliance dual-control).
- **Approver claim / decide / escalate** — `api-contracts-approver.md`.
- **Reporter follow-up** — Reporter Epic US-7.
- **Regulator exports (R-AU-01 … R-AU-06)** — Monitoring §11.3.

---

## 8. Versioning Notes

- This contract is `api-contracts-resolver.md` v1.0, aligned with **Resolver Epic 2** (US-2 / US-3 / US-6) and **Monitoring & Governance Spec v1.2** (§2.4, §2.5, §4.5, §7.3 E-9, §12.1.9, §12.1.10, AC-CAPA-01 through AC-CAPA-05).
- Breaking changes (route, method, required-field, or enum-value changes) require incrementing the URI version segment and producing a v1.x addendum to this file.
- Additive changes (new optional fields, new enum values with backward-compatible handling) may ship under the same `v1` URI segment.