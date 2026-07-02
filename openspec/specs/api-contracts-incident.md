# FactoryShield — API Contracts: Incident Creation & Initial Triage

## Document Scope

This specification defines the **REST API contracts** for two core flows of the FactoryShield `.NET 10` Web API built on **Clean Architecture**:

1. **Incident Creation** — Reporter submits a new case (online or offline sync).
2. **Initial Triage** — Supervisor reviews and assigns severity / category.

This document is derived from, and must remain consistent with:

- `FactoryShield_Reporter_Epic_1.md` — Reporter user journeys, US-1 through US-8 (access modes, quick report, evidence, offline sync, anonymous/confidential, QR context, status view, on-behalf).
- `FactoryShield_Monitoring_Governance_Spec_v1.2.md` — Lifecycle model (§2), `cases` / `rmg_context` / `business_impact` data model (§12), offline sync & governance (§8), anonymous / confidential rules (§9), audit posture (§3.4, §12.3), and RMG business-impact governance (§25).

Endpoints outside this scope (claim, approve/reject, escalation, merge, request-info, CAPA, investigation) are documented separately.

---

## 1. Architectural Conventions

### 1.1 Clean Architecture Layout

The API follows Clean Architecture. The HTTP layer (this contract) lives in `Api` (Presentation); use cases in `Application` orchestrate domain rules; domain entities live in `Domain`; persistence lives in `Infrastructure`. **The API never exposes Infrastructure types directly.**

```
src/backend/
├── FactoryShield.Api              # Controllers, Middleware, Filters
├── FactoryShield.Application      # Use Cases, DTOs, Validators
├── FactoryShield.Domain           # Entities, Value Objects, Domain Events
└── FactoryShield.Infrastructure   # EF Core, Repositories, External Services
```

### 1.2 Base URL, Versioning, Content-Type

- **Base URL**: `https://api.factoryshield.internal/{tenant}/v1`
- **Versioning**: URI segment (`v1`); breaking changes increment the segment.
- **Content-Type**: `application/json; charset=utf-8` for all request and response bodies.
- **Date/Time format**: ISO-8601 with timezone offset, UTC normalized on the server (e.g., `2026-07-01T08:14:23Z`).
- **ID format**: UUID v4 strings unless otherwise noted.
- **Pagination**: `?page=1&pageSize=50` (default `pageSize=50`, max `200`).

### 1.3 Authentication & Authorization

| Channel | Mechanism |
|---------|-----------|
| Authenticated Reporter (mobile/kiosk) | Bearer JWT (`Authorization: Bearer <token>`) — claims: `sub`, `tenant_id`, `roles[]`, `facility_id`. |
| Guest / Anonymous Reporter | `X-Guest-Session-Id` header (opaque, issued by `POST /v1/access/guest-session`). |
| QR-Anonymous Reporter | `X-Qr-Code-Id` header (validated against the active QR registry). |
| Supervisor / Approver | Bearer JWT with role claim `SUPERVISOR` or higher (per §14 RACI). |
| Plant Manager / Compliance | Bearer JWT with elevated role claims. |

All endpoints require TLS 1.2+ and pass through the centralized `CorrelationIdMiddleware` (`X-Correlation-Id` request/response header).

### 1.4 Common Error Envelope

All non-2xx responses use a uniform RFC 7807-inspired envelope:

```json
{
  "type": "https://errors.factoryshield/validation",
  "title": "Validation failed",
  "status": 422,
  "detail": "One or more fields failed validation.",
  "instance": "/v1/incidents",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "field": "severity", "code": "REQUIRED", "message": "Severity is required." },
    { "field": "rmg_context.style_number", "code": "INVALID_FORMAT", "message": "Style number must match ^SS[0-9]{2}-[A-Z]-[0-9]{4}$." }
  ]
}
```

### 1.5 Idempotency

All mutating endpoints accept an `Idempotency-Key` request header (UUID). The server caches the response keyed by `(route, identity, idempotency-key)` for **24 hours** to prevent duplicate processing (per Epic 1 US-2 duplicate-prevention rule and §8 offline-sync retry rule).

### 1.6 Audit & Logging

Every mutation emits an `audit_event` (§3.4 / §12.3) with `actor_id`, `action`, `before`, `after`, `correlation_id`, and `server_timestamp`. The audit table is INSERT-only at the DB role level.

---

## 2. Data Contracts — Shared Enumerations

These enum values are referenced throughout the contracts. Exact string values are normative.

```jsonc
// ReporterMode
"LOGIN" | "GUEST" | "QR_ANONYMOUS" | "ON_BEHALF"

// ReportingMode (privacy classification)
"NORMAL" | "CONFIDENTIAL" | "ANONYMOUS_GUEST" | "ANONYMOUS_QR"

// Severity (initial; refined at triage)
"LOW" | "MEDIUM" | "HIGH"

// IncidentCategory (master list, factory-configurable subset)
"SAFETY" | "QUALITY" | "MAINTENANCE" | "ENVIRONMENT" | "SECURITY" | "GRIEVANCE" | "SUGGESTION" | "OTHER"

// RmgSubCategory (drives category-specific SLAs)
"WOVEN_TOP" | "KNIT_BOTTOM" | "OUTERWEAR" | "ACCESSORIES" | "OTHER"

// RmgDepartment (drives rule-based owner suggestion)
"CUTTING" | "SEWING" | "FINISHING" | "PACKING" | "WAREHOUSE" | "SUPPORT"

// ConfidenceLevel (RMG auto-population)
"LOW" | "MEDIUM" | "HIGH"

// SyncStatus (offline draft lifecycle)
"DRAFT" | "QUEUED" | "SYNCING" | "SYNCED" | "SYNC_FAILED"

// CaseState (lifecycle, from §2.1)
"DRAFT" | "SUBMITTED_LOCAL" | "SUBMITTED" | "TRIAGED" | "ASSIGNED" |
"IN_PROGRESS" | "PENDING_EVIDENCE" | "INVESTIGATION" | "RCA_REVIEW" |
"CAPA_EXECUTION" | "VERIFICATION" | "RESOLVED" | "CLOSED" |
"REJECTED" | "WITHDRAWN"
```

---

## 3. Endpoint Catalog

| # | Method | Route | Purpose |
|---|--------|-------|---------|
| 1 | `POST` | `/v1/access/guest-session` | Issue a guest session ID for guest-mode reporting. |
| 2 | `POST` | `/v1/incidents` | Submit a new incident (online). |
| 3 | `POST` | `/v1/incidents/sync` | Bulk-sync offline-drafted incidents when connectivity returns. |
| 4 | `GET`  | `/v1/incidents/{incidentId}` | Retrieve a single incident (used by reporter for confirmation, by supervisor for triage). |
| 5 | `GET`  | `/v1/incidents` | List incidents (Supervisor review queue foundation). |
| 6 | `POST` | `/v1/incidents/{incidentId}/triage` | Initial triage: supervisor assigns severity / category / RMG context. |
| 7 | `POST` | `/v1/incidents/{incidentId}/attachments` | Upload evidence (photo/voice/document). |
| 8 | `GET`  | `/v1/incidents/{incidentId}/timeline` | Read the case timeline (audit-grade). |

---

## 4. Incident Creation

### 4.1 `POST /v1/access/guest-session`

**Purpose**: Establish a `guest_session_id` for anonymous / guest reporters before they can submit an incident. Required when `reporter_mode = GUEST` or `ANONYMOUS_GUEST` per Epic 1 US-1.

- **Auth**: None (public endpoint).
- **Rate-limit**: 5 / minute / IP.

**Request body**:

```json
{
  "facilityId": "9b1deb4d-3b7d-4bad-9bdd-2b0d7b3dcb6d",
  "preferredLanguage": "en",
  "deviceType": "MOBILE",
  "deviceFingerprintHash": "sha256:9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
  "consent": {
    "guestModeAccepted": true,
    "locationCaptureAccepted": true
  }
}
```

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `facilityId` | UUID | Yes | Facility the guest is reporting against. |
| `preferredLanguage` | string(5) | Yes | BCP-47, e.g., `en`, `ur`, `bn`. |
| `deviceType` | enum `MOBILE` \| `KIOSK` \| `TABLET` | Yes | |
| `deviceFingerprintHash` | string | Yes | SHA-256 of device fingerprint; never the raw fingerprint. |
| `consent.guestModeAccepted` | bool | Yes | Must be `true` or request fails (HTTP 422). |
| `consent.locationCaptureAccepted` | bool | Yes | If `false`, `gps_lat` / `gps_lng` may be omitted from the subsequent incident submission. |

**Response — 201 Created**:

```json
{
  "guestSessionId": "g_01J8ZQ7K8X3F4GQ6V2R7Y5P9NB",
  "expiresAt": "2026-07-01T20:14:23Z",
  "facilityId": "9b1deb4d-3b7d-4bad-9bdd-2b0d7b3dcb6d",
  "allowedReportingModes": ["ANONYMOUS_GUEST"],
  "allowedCategories": ["SAFETY", "GRIEVANCE", "OTHER"],
  "serverReceivedAt": "2026-07-01T08:14:23Z"
}
```

---

### 4.2 `POST /v1/incidents` — Reporter Submits an Incident (Online)

**Purpose**: The Reporter's primary submit path. Accepts a fully-formed incident with optional RMG context and governance metadata. The endpoint accepts both freshly-submitted online incidents and "convert-from-offline" submissions by setting `offline_sync_payload` (see §4.3 for bulk sync; this endpoint handles one incident at a time online OR replayed single-offline).

- **Auth**: Bearer JWT (Login), `X-Guest-Session-Id` (Guest), or `X-Qr-Code-Id` (QR-Anonymous).
- **Idempotency-Key**: required; prevents double-submit (Epic 1 US-2).
- **Side effects**:
  - Creates `cases` row in `SUBMITTED` state.
  - Inserts `rmg_context` row when `rmg_context` is provided (1:1; §12.1.11).
  - Inserts `business_impact` row when `business_impact` is provided (optional at submit; mandatory at first triage).
  - Fires `case_state_log` event with `metadata_json.event_subtype = "INCIDENT_SUBMITTED"`.
  - Notifies configured review queue (per §13 notification strategy).
  - Starts the **Triage Clock** (§4.1).

**Request body**:

```json
{
  "category": "QUALITY",
  "severity": "MEDIUM",
  "shortDescription": "Stitching defect on line 3 — broken needle chain at sleeve hem.",
  "longDescription": "Approximately 40 pcs on PO-2026-00041 (style SS26-W-1042) show broken stitching on the left sleeve hem. Operator flagged the issue after 2 hours of production.",
  "location": {
    "facilityId": "9b1deb4d-3b7d-4bad-9bdd-2b0d7b3dcb6d",
    "department": "SEWING",
    "sectionId": "sec-sewing-01",
    "lineId": "line-03",
    "machineId": null,
    "locationText": "Sewing line 3, station 12"
  },
  "rmgContext": {
    "buyerName": "H&M",
    "styleNumber": "SS26-W-1042",
    "productionOrderId": "PO-2026-00041",
    "subCategory": "WOVEN_TOP",
    "department": "SEWING",
    "lineId": "line-03",
    "source": "POM_AUTO",
    "confidenceScore": 0.92
  },
  "governance": {
    "reporterMode": "LOGIN",
    "gpsLat": 31.5204,
    "gpsLng": 74.3587,
    "gpsAccuracyMeters": 8.5,
    "deviceTimestamp": "2026-07-01T07:58:11Z",
    "localEventTime": "2026-07-01T12:58:11+05:00",
    "preferredLanguage": "en",
    "qrCodeId": null
  },
  "confidentiality": {
    "reportingMode": "NORMAL",
    "reporterVisibility": "VISIBLE",
    "followUpAllowed": true
  },
  "onBehalfOf": null,
  "attachments": [
    {
      "attachmentType": "photo",
      "fileName": "sleeve-hem-defect.jpg",
      "mimeType": "image/jpeg",
      "sizeBytes": 482113,
      "sha256": "9b1deb4d3b7d4bad9bdd2b0d7b3dcb6d9b1deb4d3b7d4bad9bdd2b0d7b3dcb6d",
      "capturedAt": "2026-07-01T07:55:30Z"
    }
  ]
}
```

#### 4.2.1 Field Specification

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `category` | enum `IncidentCategory` | Yes | Reporter-chosen initial category; triager may refine (§5). |
| `severity` | enum `Severity` | Yes | Defaults to `LOW` per Epic 1 US-2. |
| `shortDescription` | string(160) | Yes | Worker-facing headline. |
| `longDescription` | string(2000) | No | Optional detail; supports voice-to-text transcript. |
| `location.facilityId` | UUID | Yes | |
| `location.department` | enum `RmgDepartment` | Yes | |
| `location.sectionId` | UUID | No | Prefilled from QR (§20) or manual selection. |
| `location.lineId` | UUID | No | |
| `location.machineId` | UUID | No | |
| `location.locationText` | string(255) | No | Free-text fallback per Epic 1 US-6. |
| **`rmgContext.buyerName`** | string(120) | **Yes (recommended)** | RMG context field — buyer (e.g., `"H&M"`). Sourced from POM at submit or first triage (§12.1.11). |
| **`rmgContext.styleNumber`** | string(40) | **Yes (recommended)** | RMG context field — style code (e.g., `"SS26-W-1042"`). |
| `rmgContext.productionOrderId` | string(40) | No | PO identifier (e.g., `"PO-2026-00041"`). |
| `rmgContext.subCategory` | enum `RmgSubCategory` | No | Drives category-specific SLAs. |
| `rmgContext.department` | enum `RmgDepartment` | No | When omitted, derived from `location.department`. |
| `rmgContext.lineId` | UUID | No | |
| `rmgContext.source` | enum `POM_AUTO` \| `TRIAGER_MANUAL` \| `QR_PREFILL` \| `REPORTER_INPUT` | Yes | Provenance for the RMG context row. |
| `rmgContext.confidenceScore` | decimal(0,1) | No | < 0.85 triggers triager confirmation prompt (§25 / AC-PI-03). |
| **`governance.reporterMode`** | enum `ReporterMode` | **Yes** | Governance field — Reporter's access mode at submission time. |
| **`governance.gpsLat`** | decimal(9,6) | **Conditional** | **Yes** when `consent.locationCaptureAccepted = true` and device captured it. Auto-captured per Epic 1; geofence-plausibility flag is computed, not stored. |
| **`governance.gpsLng`** | decimal(9,6) | **Conditional** | Same as `gpsLat`. |
| `governance.gpsAccuracyMeters` | decimal(6,2) | No | Reported by device. |
| `governance.deviceTimestamp` | timestamp | Yes | Device clock — informational, not authoritative. |
| `governance.localEventTime` | timestamp | Yes | The moment the event actually occurred in the reporter's local TZ. |
| `governance.preferredLanguage` | string(5) | Yes | BCP-47. |
| `governance.qrCodeId` | UUID | No | When entry was via QR. |
| `confidentiality.reportingMode` | enum `ReportingMode` | Yes | `ANONYMOUS_GUEST` and `ANONYMOUS_QR` hide identity (§9.2); `CONFIDENTIAL` masks identity for non-authorized viewers (§9.3). |
| `confidentiality.reporterVisibility` | enum `VISIBLE` \| `MASKED` \| `HIDDEN` | Yes | Driven by `reportingMode`. |
| `confidentiality.followUpAllowed` | bool | Yes | Required to receive the `reference_token` (§9.2). |
| `onBehalfOf` | object \| null | No | See §4.2.2. |
| `attachments[]` | array | No | Inline attachment metadata; binary upload handled by §4.6. |

#### 4.2.2 `onBehalfOf` (Epic 1 US-8 — Report on Behalf of Another Worker)

```json
"onBehalfOf": {
  "reportOnBehalf": true,
  "affectedWorkerId": "8c4f3a2e-1d4b-4f8a-9e3a-5b6c7d8e9f0a",
  "reportedByLabel": "Line Leader — Asma Bibi",
  "verbalReportReceivedAt": "2026-07-01T07:45:00Z",
  "sourceVisibility": "CONFIDENTIAL"
}
```

`reportOnBehalf = true` requires the caller to have the `report_on_behalf` permission; otherwise the server returns **HTTP 403**.

#### 4.2.3 Response — 201 Created

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "referenceToken": "RFG-7K4P-2MZX-9LQ3",
  "state": "SUBMITTED",
  "serverReceivedAt": "2026-07-01T08:00:42Z",
  "triageClockStartedAt": "2026-07-01T08:00:42Z",
  "triageSlaDueAt": "2026-07-01T12:00:42Z",
  "triageSlaMinutes": 240,
  "routedTo": {
    "approvalLevel": "SUPERVISOR",
    "approverRole": "SUPERVISOR",
    "queueDepthHint": 7
  },
  "attachments": [
    {
      "attachmentId": "att_01J8ZQ7Q3MX7K2N5V4T8W6RABCD",
      "uploadUrl": "https://uploads.factoryshield.internal/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/attachments/att_01J8ZQ7Q3MX7K2N5V4T8W6RABCD?signature=...",
      "uploadExpiresAt": "2026-07-01T09:00:42Z"
    }
  ],
  "displayStatus": "Submitted",
  "errors": []
}
```

| Response field | Type | Notes |
|----------------|------|-------|
| `incidentId` | UUID | Server-generated `cases.id`. |
| `referenceToken` | string | 16-char opaque token (returned only when `confidentiality.followUpAllowed = true`); reporter-visible handle for status lookups (§9.2). |
| `state` | enum `CaseState` | Always `SUBMITTED` on success. |
| `triageClockStartedAt` | timestamp | Server-authoritative start of the Triage Clock (§4.1). |
| `triageSlaDueAt` | timestamp | Computed from `severity` and `sla_matrix_version`. |
| `triageSlaMinutes` | int | Convenience field for client UI. |
| `routedTo.approvalLevel` / `approverRole` | string | Initial routing target. |
| `attachments[].uploadUrl` | string | Pre-signed URL; valid for 60 min. Binary upload is a separate PUT (out of scope here; §4.6). |
| `displayStatus` | string | Reporter-facing label per Epic 1 US-7 (`"Submitted"` / `"Under Review"` / etc.). |

#### 4.2.4 Failure Modes

| Status | When |
|--------|------|
| **400** | Malformed JSON, missing required header (`Authorization` or `X-Guest-Session-Id`). |
| **401** | Token expired / guest session expired. |
| **403** | Caller lacks permission for the chosen `confidentiality.reportingMode` for this category (Epic 1 US-5: anonymous disabled for category). |
| **409** | `Idempotency-Key` reused with a different payload hash. |
| **422** | Validation errors (see common error envelope §1.4). |
| **429** | Rate-limited. |

---

### 4.3 `POST /v1/incidents/sync` — Offline Sync (Bulk)

**Purpose**: When a Reporter drafts incidents offline (Epic 1 US-4) and connectivity returns, the mobile client posts a **batch of offline payloads** to this endpoint. Each payload is wrapped in an `offline_sync_payload` envelope. The endpoint is idempotent per `localDraftId` and dedupes against `offlinePayloadHash`.

- **Auth**: Bearer JWT or `X-Guest-Session-Id`.
- **Rate-limit**: 10 / minute / identity.
- **Maximum batch size**: 50 incidents per call.

**Request body**:

```json
{
  "deviceId": "dev_01J8ZQ7K8X3F4GQ6V2R7Y5P9NB",
  "syncedAt": "2026-07-01T12:14:23+05:00",
  "payloads": [
    {
      "localDraftId": "ld_01HZX9K2Q3MX7K2N5V4T8W6RAAA",
      "offlinePayloadHash": "sha256:4b9a...",
      "localEventTime": "2026-07-01T07:42:11Z",
      "syncAttemptCount": 1,
      "lastSyncError": null,
      "incident": {
        "category": "SAFETY",
        "severity": "HIGH",
        "shortDescription": "Loose guard on cutting machine MC-204",
        "longDescription": "Saw the blade guard swinging loose during changeover.",
        "location": {
          "facilityId": "9b1deb4d-3b7d-4bad-9bdd-2b0d7b3dcb6d",
          "department": "CUTTING",
          "sectionId": "sec-cutting-02",
          "lineId": null,
          "machineId": "mc-204",
          "locationText": "Cutting section 2, MC-204"
        },
        "rmgContext": {
          "buyerName": "Inditex",
          "styleNumber": "SS26-O-2007",
          "productionOrderId": "PO-2026-00087",
          "subCategory": "OUTERWEAR",
          "department": "CUTTING",
          "source": "REPORTER_INPUT",
          "confidenceScore": 0.65
        },
        "governance": {
          "reporterMode": "LOGIN",
          "gpsLat": 31.5210,
          "gpsLng": 74.3592,
          "gpsAccuracyMeters": 6.0,
          "deviceTimestamp": "2026-07-01T07:42:11Z",
          "localEventTime": "2026-07-01T12:42:11+05:00",
          "preferredLanguage": "en",
          "qrCodeId": null
        },
        "confidentiality": {
          "reportingMode": "NORMAL",
          "reporterVisibility": "VISIBLE",
          "followUpAllowed": true
        },
        "attachments": [
          {
            "attachmentType": "photo",
            "fileName": "guard-loose.jpg",
            "mimeType": "image/jpeg",
            "sizeBytes": 612004,
            "sha256": "ab12...",
            "capturedAt": "2026-07-01T07:41:50Z"
          }
        ]
      }
    }
  ]
}
```

#### 4.3.1 Sync Envelope Fields

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `deviceId` | UUID | Yes | Stable per device; supports dedupe across retries. |
| `syncedAt` | timestamp | Yes | Device-reported wall-clock at sync time. |
| `payloads[].localDraftId` | string | Yes | Client-generated; opaque to server; unique per device. |
| `payloads[].offlinePayloadHash` | string | Yes | SHA-256 of the canonicalized `incident` JSON; used for dedupe. |
| `payloads[].syncAttemptCount` | int | Yes | Client-side counter. |
| `payloads[].lastSyncError` | string \| null | No | Last known error message. |
| `payloads[].localEventTime` | timestamp | Yes | The event's actual occurrence time (preserved so reporters aren't penalized for offline dwell; §4.4 GrillMe). |
| `payloads[].incident` | object | Yes | Same shape as the `POST /v1/incidents` body (§4.2). |

#### 4.3.2 Response — 200 OK

The endpoint returns a **per-payload outcome** so the client can mark each draft as `SYNCED` or `SYNC_FAILED` and retain the rest locally.

```json
{
  "batchId": "b_01J8ZQ8B5MX7K2N5V4T8W6R9PD",
  "serverProcessedAt": "2026-07-01T08:14:48Z",
  "results": [
    {
      "localDraftId": "ld_01HZX9K2Q3MX7K2N5V4T8W6RAAA",
      "outcome": "SYNCED",
      "incidentId": "c_01J8ZQ8B5MX7K2N5V4T8W6R9PE",
      "referenceToken": "RFG-7K4Q-3NYY-0MR4",
      "state": "SUBMITTED",
      "triageClockStartedAt": "2026-07-01T08:14:48Z",
      "triageSlaDueAt": "2026-07-01T08:29:48Z",
      "triageSlaMinutes": 15,
      "attachments": [
        {
          "attachmentId": "att_01J8ZQ8B5MX7K2N5V4T8W6RATT1",
          "uploadUrl": "https://uploads.factoryshield.internal/...",
          "uploadExpiresAt": "2026-07-01T09:14:48Z"
        }
      ]
    }
  ],
  "duplicates": [
    {
      "localDraftId": "ld_01HZX9K2Q3MX7K2N5V4T8W6RAAB",
      "outcome": "DUPLICATE",
      "existingIncidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
      "matchedBy": "offlinePayloadHash"
    }
  ],
  "failures": []
}
```

| Outcome value | Meaning | Client action |
|---------------|---------|---------------|
| `SYNCED` | New incident created on the server. | Replace `localDraftId` with `incidentId`; mark draft `SYNCED`. |
| `DUPLICATE` | `offlinePayloadHash` matches an existing case. | Replace `localDraftId` with `existingIncidentId`; mark `SYNCED`. |
| `FAILED_VALIDATION` | One or more fields invalid. | Mark draft `SYNC_FAILED`; surface `errors[]` to reporter for correction; do **not** auto-delete. |
| `FAILED_QUOTA` | Submission rejected by quota / category-policy. | Mark `SYNC_FAILED`; show reporter-friendly explanation. |
| `FAILED_SERVER` | Transient error. | Increment `syncAttemptCount`; retry with backoff (max 5 within 24h). |

**Dedupe rule**: server returns `DUPLICATE` if a `cases` row with the same `(tenant_id, offline_payload_hash)` or `(tenant_id, reporter_id, local_draft_id)` already exists (Epic 1 US-4: "Given sync retries multiple times, then duplicate incidents are not created.").

---

### 4.4 `GET /v1/incidents/{incidentId}`

Used by the Reporter (post-submit confirmation; Epic 1 US-7) and the Supervisor (triage detail view). Visibility rules per §3.1–§3.3.

- **Auth**: Bearer JWT (any role with case visibility) OR `referenceToken` query parameter for anonymous reporters.

**Response — 200 OK**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "referenceToken": "RFG-7K4P-2MZX-9LQ3",
  "state": "TRIAGED",
  "displayStatus": "Under Review",
  "category": "QUALITY",
  "severity": "MEDIUM",
  "shortDescription": "Stitching defect on line 3 — broken needle chain at sleeve hem.",
  "longDescription": "Approximately 40 pcs on PO-2026-00041 (style SS26-W-1042) show broken stitching on the left sleeve hem. Operator flagged the issue after 2 hours of production.",
  "location": {
    "facilityId": "9b1deb4d-3b7d-4bad-9bdd-2b0d7b3dcb6d",
    "department": "SEWING",
    "sectionId": "sec-sewing-01",
    "lineId": "line-03",
    "machineId": null,
    "locationText": "Sewing line 3, station 12"
  },
  "rmgContext": {
    "buyerName": "H&M",
    "styleNumber": "SS26-W-1042",
    "productionOrderId": "PO-2026-00041",
    "subCategory": "WOVEN_TOP",
    "department": "SEWING",
    "lineId": "line-03",
    "source": "POM_AUTO",
    "confidenceScore": 0.92
  },
  "businessImpact": null,
  "governance": {
    "reporterMode": "LOGIN",
    "gpsLat": 31.5204,
    "gpsLng": 74.3587,
    "gpsAccuracyMeters": 8.5,
    "deviceTimestamp": "2026-07-01T07:58:11Z",
    "localEventTime": "2026-07-01T12:58:11+05:00",
    "preferredLanguage": "en",
    "qrCodeId": null,
    "gpsPlausibility": "WITHIN_GEOFENCE"
  },
  "confidentiality": {
    "reportingMode": "NORMAL",
    "reporterVisibility": "VISIBLE",
    "followUpAllowed": true
  },
  "reporter": {
    "reporterId": "u_01J8ZQ0K3MX7K2N5V4T8W6RABC",
    "displayName": "Asma Bibi",
    "role": "SEWING_OPERATOR",
    "facilityId": "9b1deb4d-3b7d-4bad-9bdd-2b0d7b3dcb6d"
  },
  "attachments": [
    {
      "attachmentId": "att_01J8ZQ7Q3MX7K2N5V4T8W6RABCD",
      "attachmentType": "photo",
      "fileName": "sleeve-hem-defect.jpg",
      "mimeType": "image/jpeg",
      "sizeBytes": 482113,
      "sha256": "9b1deb4d3b7d4bad9bdd2b0d7b3dcb6d9b1deb4d3b7d4bad9bdd2b0d7b3dcb6d",
      "uploadStatus": "UPLOADED",
      "previewUrl": "https://cdn.factoryshield.internal/preview/att_01J8ZQ7Q3MX7K2N5V4T8W6RABCD.jpg?signature=...",
      "uploadedAt": "2026-07-01T08:00:55Z",
      "isInitialEvidence": true
    }
  ],
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "localEventTime": "2026-07-01T12:58:11+05:00",
    "lastUpdatedAt": "2026-07-01T08:23:11Z",
    "triageStartedAt": "2026-07-01T08:21:04Z",
    "triageCompletedAt": "2026-07-01T08:23:11Z",
    "triageSlaDueAt": "2026-07-01T12:00:42Z",
    "triageSlaState": "HEALTHY",
    "routedTo": { "approvalLevel": "SUPERVISOR", "approverRole": "SUPERVISOR" },
    "claimedBy": null
  },
  "errors": []
}
```

**Notes**:
- When the caller is an anonymous reporter using the `referenceToken`, the response is **scoped**: `reporter`, `confidentiality.reporterVisibility`, and any identity-touching fields are replaced with `null` or omitted per §3.2.
- When `confidentiality.reportingMode = "CONFIDENTIAL"` and the caller is not authorized to unmask, `reporter.displayName` is masked as `"Reporter A"`.
- `governance.gpsPlausibility` is a derived field (`WITHIN_GEOFENCE` | `OUTSIDE_GEOFENCE` | `UNAVAILABLE`) — see §3.5 GrillMe row.

---

### 4.5 `GET /v1/incidents` — Supervisor Review Queue (Foundation)

This is the **read-side** that supports the Initial Triage flow. Detailed queue semantics (filtering, SLA sorting, claim/lock) live in the Approver epic; this endpoint exposes the minimum required for triage.

- **Auth**: Bearer JWT with role `SUPERVISOR` or higher.

**Query parameters**:

| Param | Type | Notes |
|-------|------|-------|
| `state` | enum `CaseState` (repeatable) | Default: `SUBMITTED,TRIAGED`. |
| `severity` | enum `Severity` (repeatable) | |
| `category` | enum `IncidentCategory` (repeatable) | |
| `routedToLevel` | string | e.g., `SUPERVISOR`. |
| `slaStage` | enum `HEALTHY` \| `WARNING` \| `CRITICAL` \| `BREACHED` | |
| `claimed` | bool | Default: `false`. |
| `page` / `pageSize` | int | |
| `sort` | string | `slaDueAt:asc` (default), `severity:desc`, `age:desc`. |

**Response — 200 OK**:

```json
{
  "page": 1,
  "pageSize": 50,
  "totalCount": 7,
  "items": [
    {
      "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
      "referenceToken": "RFG-7K4P-2MZX-9LQ3",
      "category": "QUALITY",
      "severity": "MEDIUM",
      "shortDescription": "Stitching defect on line 3 — broken needle chain at sleeve hem.",
      "rmgContext": {
        "buyerName": "H&M",
        "styleNumber": "SS26-W-1042",
        "subCategory": "WOVEN_TOP",
        "department": "SEWING"
      },
      "lifecycle": {
        "state": "SUBMITTED",
        "submittedAt": "2026-07-01T08:00:42Z",
        "triageSlaDueAt": "2026-07-01T12:00:42Z",
        "triageSlaState": "HEALTHY",
        "slaRemainingSeconds": 13420,
        "routedTo": { "approvalLevel": "SUPERVISOR", "approverRole": "SUPERVISOR" },
        "claimedBy": null
      },
      "governance": {
        "reporterMode": "LOGIN",
        "gpsLat": 31.5204,
        "gpsLng": 74.3587,
        "gpsPlausibility": "WITHIN_GEOFENCE"
      },
      "errors": []
    }
  ]
}
```

---

### 4.6 `POST /v1/incidents/{incidentId}/attachments`

Out of detailed scope here; included for completeness. The submit response (§4.2.3) returns pre-signed upload URLs; the client `PUT`s the binary to that URL and the server then transitions `attachment.upload_status` from `PENDING` to `UPLOADED` via an internal callback. Failures here do **not** invalidate the incident (Epic 1 US-3: "upload fails after the incident is created, then the incident is not lost").

---

## 5. Initial Triage

### 5.1 `POST /v1/incidents/{incidentId}/triage`

**Purpose**: A Supervisor at the first approval level (`SUPERVISOR`, per Approver Epic 2 §US-4) reviews a `SUBMITTED` incident, validates its classification, sets the authoritative **severity** and **category**, attaches/refines the **RMG context** (when missing or low-confidence), optionally records the initial **business impact** estimate, and transitions the case to `TRIAGED` (and then onward per routing rules — auto-assign to Resolver or escalate).

This is **the** endpoint that operationalizes §2.1 (`SUBMITTED → TRIAGED`), §12.1.11 (`rmg_context` confidence/triager confirmation), §12.1.12 (initial `business_impact` write at `TRIAGE_INITIAL`), §4.1 (Triage Clock stops on entry to `TRIAGED`), and §7.1 (configurable SLA matrix).

- **Auth**: Bearer JWT with role `SUPERVISOR` or higher.
- **Pre-condition**: The incident must currently be in state `SUBMITTED`. The caller must either have already claimed it (Approver Epic 2 §US-2) or the factory policy must allow claim-on-triage (default: claim-on-triage is allowed and auto-claims as a side effect).
- **Concurrency**: Server uses optimistic concurrency on `cases.version`; stale writes return HTTP 409.
- **Side effects**:
  - Stops the **Triage Clock**, starts the **Assignment Clock** (§4.1).
  - Upserts `rmg_context` (1:1) when present — populates `source = TRIAGER_MANUAL` and `populated_by` if the triager overrode it.
  - Inserts `business_impact` (initial estimate, `estimation_stage = TRIAGE_INITIAL`) when present — every write is logged with `estimated_by`, `estimated_at`, `fx_rate_snapshot` (§12.1.12 / NFR-PI-03).
  - If `business_impact.estimated_loss_usd` ≥ the **Financial Escalation Threshold** (default USD 3,572), fires rule **E-8** (§7.3) and creates a `case_state_log` event `metadata_json.event_subtype = "FINANCIAL_ESCALATION_FIRED"`.
  - Transitions state to `TRIAGED`, then per routing rules to `ASSIGNED` or `RCA_REVIEW`/higher.
  - Emits `audit_event` rows for category change, severity change, RMG context change, business-impact write, state transitions (all INSERT-only; §3.4 / §12.3).

**Request body**:

```json
{
  "expectedVersion": 0,
  "category": {
    "value": "QUALITY",
    "previousValue": "QUALITY",
    "changeReason": "Confirmed — stitching defect per photo evidence."
  },
  "severity": {
    "value": "HIGH",
    "previousValue": "MEDIUM",
    "changeReason": "Escalated to HIGH: 40 pcs affected on active PO; potential shipment delay risk."
  },
  "rmgContext": {
    "buyerName": "H&M",
    "styleNumber": "SS26-W-1042",
    "productionOrderId": "PO-2026-00041",
    "subCategory": "WOVEN_TOP",
    "department": "SEWING",
    "lineId": "line-03",
    "source": "TRIAGER_MANUAL",
    "confidenceScore": 0.97
  },
  "businessImpact": {
    "affectedQuantity": 40,
    "unitOfMeasure": "PCS",
    "estimatedLossUsd": 1280.00,
    "currencyNative": "PKR",
    "lossNativeAmount": 358400.00,
    "fxRateSnapshot": 280.000000,
    "fxRateSnapshotAt": "2026-07-01T08:23:00Z",
    "estimationStage": "TRIAGE_INITIAL",
    "confidence": "MEDIUM",
    "notes": "40 pcs damaged; rework cost approx PKR 358,400 at standard line rate."
  },
  "routing": {
    "nextApprovalLevelRequired": false,
    "assignDirectly": true,
    "assignedResolverId": "u_01J8ZQ1K3MX7K2N5V4T8W6RDEF",
    "handoffNote": "Confirmed stitching defect. Line 3 paused for needle re-thread; please re-inspect the 40 affected pcs and decide on rework vs. reject."
  },
  "triageNotes": "Confirmed by photo and operator interview. RMG context confirmed against POM (H&M / SS26-W-1042 / PO-2026-00041). Severity raised to HIGH given buyer shipment window.",
  "claimIncident": true
}
```

#### 5.1.1 Field Specification

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `expectedVersion` | int | Yes | Optimistic concurrency; matches `cases.version`. Mismatch → **409 Conflict**. |
| **`category`** | object | **Yes** | Triager's authoritative category. The shape of every classification object is `{ value, previousValue, changeReason }` to enforce audit before/after capture (Approver Epic 2 §US-6). |
| `category.value` | enum `IncidentCategory` | Yes | |
| `category.previousValue` | enum `IncidentCategory` | Yes | Reported from the original `SUBMITTED` value. Server validates and rejects mismatches with **422**. |
| `category.changeReason` | string(500) | Conditional | Required when `value != previousValue`; logged in `case_state_log.metadata_json.reclassification_reason` and mirrored to `audit_event.action_reason`. |
| **`severity`** | object | **Yes** | Same shape as `category`. Drives SLA recalculation. |
| `severity.value` | enum `Severity` | Yes | `LOW` / `MEDIUM` / `HIGH`. |
| `severity.previousValue` | enum `Severity` | Yes | |
| `severity.changeReason` | string(500) | Conditional | Required when changed. |
| **`rmgContext`** | object | **Yes (recommended)** | When provided, **upserts** the `rmg_context` row. The triager is expected to confirm/refine any auto-populated values; when `confidenceScore < 0.85` (e.g., low-confidence QR prefill), the UI must prompt for explicit confirmation — this endpoint's request itself constitutes that confirmation. |
| `rmgContext.buyerName` | string(120) | Yes | e.g., `"H&M"`. |
| `rmgContext.styleNumber` | string(40) | Yes | e.g., `"SS26-W-1042"`. |
| `rmgContext.productionOrderId` | string(40) | No | |
| `rmgContext.subCategory` | enum `RmgSubCategory` | No | |
| `rmgContext.department` | enum `RmgDepartment` | No | When omitted, derived from `location.department`. |
| `rmgContext.lineId` | UUID | No | |
| `rmgContext.source` | enum | Yes | When triager overrides auto-populated context, set to `TRIAGER_MANUAL`. |
| `rmgContext.confidenceScore` | decimal(0,1) | No | |
| **`businessImpact`** | object | No | Initial estimate at `estimation_stage = TRIAGE_INITIAL`. If omitted, the case proceeds without business impact (RCA / Investigation stages can add it later as `INVESTIGATION_REFINED`). |
| `businessImpact.affectedQuantity` | int | No | |
| `businessImpact.unitOfMeasure` | enum `PCS` \| `KG` \| `LOTS` \| `DAYS_DELAY` | No | |
| `businessImpact.estimatedLossUsd` | decimal(15,2) | No | **Triggers rule E-8** when ≥ Financial Escalation Threshold (§7.3). |
| `businessImpact.currencyNative` | string(3) | Conditional | ISO-4217; required when `lossNativeAmount` is provided. |
| `businessImpact.lossNativeAmount` | decimal(18,2) | Conditional | Native-currency amount. |
| `businessImpact.fxRateSnapshot` | decimal(10,6) | Conditional | Required when `estimatedLossUsd` is provided; **immutable** once written (NFR-PI-06). |
| `businessImpact.fxRateSnapshotAt` | timestamp | Conditional | When the FX rate was snapshotted. |
| `businessImpact.estimationStage` | enum `TRIAGE_INITIAL` \| `INVESTIGATION_REFINED` \| `RCA_FINAL` \| `POST_CAPA` | No | Defaults to `TRIAGE_INITIAL` server-side when this endpoint is used. |
| `businessImpact.confidence` | enum `LOW` \| `MEDIUM` \| `HIGH` | No | |
| `businessImpact.notes` | string(1000) | No | |
| `routing` | object | No | When present, drives the post-triage state transition. |
| `routing.nextApprovalLevelRequired` | bool | No | When `true` and the configuration requires a higher level for this category/severity, the case routes to that level instead of to a Resolver (Approver Epic 2 §US-4 AC-4). |
| `routing.assignDirectly` | bool | No | When `true` (and allowed by configuration), the triager selects a Resolver directly. |
| `routing.assignedResolverId` | UUID | Conditional | Required when `assignDirectly = true` and `nextApprovalLevelRequired = false`. |
| `routing.handoffNote` | string(2000) | No | Travels with the case to the Resolver (Approver Epic 2 §US-4 AC-3). |
| `triageNotes` | string(2000) | No | Free-text rationale; mirrored into `case_comment_log` (`comment_kind = "REVIEWER_COMMENT"`). |
| `claimIncident` | bool | No | Default `true`. When `true`, the case is auto-claimed by the calling supervisor (Approver Epic 2 §US-2). |

#### 5.1.2 Response — 200 OK

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "previousState": "SUBMITTED",
  "currentState": "ASSIGNED",
  "appliedChanges": {
    "category": { "from": "QUALITY", "to": "QUALITY", "changed": false },
    "severity": { "from": "MEDIUM", "to": "HIGH", "changed": true, "reason": "Escalated to HIGH: 40 pcs affected on active PO; potential shipment delay risk." },
    "rmgContext": {
      "action": "UPDATED",
      "confidenceBefore": 0.92,
      "confidenceAfter": 0.97,
      "source": "TRIAGER_MANUAL"
    },
    "businessImpact": {
      "action": "CREATED",
      "estimatedLossUsd": 1280.00,
      "e8Triggered": false
    }
  },
  "lifecycle": {
    "submittedAt": "2026-07-01T08:00:42Z",
    "triageStartedAt": "2026-07-01T08:21:04Z",
    "triagedAt": "2026-07-01T08:23:11Z",
    "assignedAt": "2026-07-01T08:23:11Z",
    "assignmentSlaDueAt": "2026-07-01T09:23:11Z",
    "resolutionSlaDueAt": "2026-07-01T12:23:11Z",
    "routedTo": { "approvalLevel": "SUPERVISOR", "approverRole": "SUPERVISOR" },
    "claimedBy": { "userId": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal", "claimedAt": "2026-07-01T08:21:04Z" }
  },
  "auditEventIds": [
    "ae_01J8ZQ9C0MX7K2N5V4T8W6RAUD1",
    "ae_01J8ZQ9C0MX7K2N5V4T8W6RAUD2",
    "ae_01J8ZQ9C0MX7K2N5V4T8W6RAUD3"
  ],
  "errors": []
}
```

#### 5.1.3 Response When Rule E-8 Fires

When `businessImpact.estimatedLossUsd` crosses the Financial Escalation Threshold, the response includes:

```json
{
  "appliedChanges": {
    "businessImpact": {
      "action": "CREATED",
      "estimatedLossUsd": 5200.00,
      "e8Triggered": true,
      "e8TriggeredAt": "2026-07-01T08:23:11Z",
      "notifications": [
        { "role": "CFO",          "channel": "push+email", "queuedAt": "2026-07-01T08:23:11Z" },
        { "role": "COO",          "channel": "push+email", "queuedAt": "2026-07-01T08:23:11Z" },
        { "role": "PLANT_MANAGER","channel": "push+email", "queuedAt": "2026-07-01T08:23:11Z" }
      ]
    }
  }
}
```

#### 5.1.4 Failure Modes

| Status | When |
|--------|------|
| **400** | Malformed JSON, missing required fields. |
| **401 / 403** | Caller not authenticated or lacks `SUPERVISOR`+ role. |
| **404** | Incident not found / not visible. |
| **409** | `expectedVersion` mismatch (someone else triaged or claimed it concurrently). |
| **422** | Validation errors (e.g., `previousValue` mismatch, `category.value` not allowed for facility). |
| **429** | Rate-limited. |

**Example 422 body**:

```json
{
  "type": "https://errors.factoryshield/validation",
  "title": "Validation failed",
  "status": 422,
  "detail": "One or more fields failed validation.",
  "instance": "/v1/incidents/c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC/triage",
  "correlationId": "8e9c0f6e-3a4f-4d2a-b6c7-1a2b3c4d5e6f",
  "errors": [
    { "field": "severity.previousValue", "code": "MISMATCH", "message": "previousValue 'LOW' does not match the on-record value 'MEDIUM'." },
    { "field": "businessImpact.fxRateSnapshot", "code": "REQUIRED", "message": "fxRateSnapshot is required when estimatedLossUsd is provided." }
  ]
}
```

---

### 5.2 `GET /v1/incidents/{incidentId}/timeline`

Returns the case timeline (state transitions, classification changes, RMG context changes, business-impact writes, attachments, audit events). Used by the triager to understand prior context and (in dispute windows) by the reporter for a simplified view per Epic 1 US-7.

- **Auth**: Bearer JWT or `referenceToken` query parameter.

**Response — 200 OK**:

```json
{
  "incidentId": "c_01J8ZQ7Q3MX7K2N5V4T8W6R9PC",
  "events": [
    {
      "eventId": "ev_01J8ZQ9C0MX7K2N5V4T8W6RE01",
      "serverTimestamp": "2026-07-01T08:00:42Z",
      "actor": { "type": "REPORTER", "id": "u_01J8ZQ0K3MX7K2N5V4T8W6RABC", "displayName": "Asma Bibi" },
      "action": "INCIDENT_SUBMITTED",
      "metadata": {
        "event_subtype": "INCIDENT_SUBMITTED",
        "reporter_mode": "LOGIN",
        "rmg_context": { "buyer_name": "H&M", "style_number": "SS26-W-1042" }
      }
    },
    {
      "eventId": "ev_01J8ZQ9C0MX7K2N5V4T8W6RE02",
      "serverTimestamp": "2026-07-01T08:21:04Z",
      "actor": { "type": "SUPERVISOR", "id": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal" },
      "action": "INCIDENT_CLAIMED"
    },
    {
      "eventId": "ev_01J8ZQ9C0MX7K2N5V4T8W6RE03",
      "serverTimestamp": "2026-07-01T08:23:11Z",
      "actor": { "type": "SUPERVISOR", "id": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal" },
      "action": "INCIDENT_TRIAGED",
      "metadata": {
        "event_subtype": "SEVERITY_RECLASSIFIED",
        "previous_value": "MEDIUM",
        "new_value": "HIGH",
        "reason": "Escalated to HIGH: 40 pcs affected on active PO; potential shipment delay risk."
      }
    },
    {
      "eventId": "ev_01J8ZQ9C0MX7K2N5V4T8W6RE04",
      "serverTimestamp": "2026-07-01T08:23:11Z",
      "actor": { "type": "SUPERVISOR", "id": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal" },
      "action": "RMG_CONTEXT_UPSERTED",
      "metadata": {
        "event_subtype": "RMG_CONTEXT_UPSERTED",
        "buyer_name": "H&M",
        "style_number": "SS26-W-1042",
        "source": "TRIAGER_MANUAL",
        "confidence_score": 0.97
      }
    },
    {
      "eventId": "ev_01J8ZQ9C0MX7K2N5V4T8W6RE05",
      "serverTimestamp": "2026-07-01T08:23:11Z",
      "actor": { "type": "SUPERVISOR", "id": "u_01J8ZQ1K3MX7K2N5V4T8W6RGHI", "displayName": "Hamza Iqbal" },
      "action": "BUSINESS_IMPACT_RECORDED",
      "metadata": {
        "event_subtype": "BUSINESS_IMPACT_RECORDED",
        "estimated_loss_usd": 1280.00,
        "estimation_stage": "TRIAGE_INITIAL",
        "e8_triggered": false
      }
    }
  ],
  "errors": []
}
```

---

## 6. Cross-Cutting Rules

### 6.1 Field Rules — RMG Context

`rmg_context.buyer_name` and `rmg_context.style_number` are **business-identifying**, not reporter-identifying (§12.1.11 privacy interaction). They:

- Are **always** present after first triage, regardless of `confidentiality.reportingMode`.
- Are **visible to all back-office roles** with case visibility.
- Drive the `vw_total_production_impact` materialized view (§12.2) and the "Total Production Impact" KPI (§17.2).
- When auto-populated by POM with `confidence_score < 0.85`, the triager UI must prompt for confirmation (AC-PI-03). The `POST /v1/incidents/{id}/triage` endpoint is the formal API for that confirmation.

### 6.2 Field Rules — Governance

The `governance` block on every submit/sync carries the **operational metadata** required by the governance spec:

| Field | Required by | Purpose |
|-------|-------------|---------|
| `reporter_mode` | §9 / Epic 1 US-5 | Drives identity visibility; routed to `cases.reporter_mode`. |
| `gps_lat`, `gps_lng` | §3.1 / Epic 1 §3.4 | Auto-captured on device; `gps_plausibility` computed server-side against the plant geofence; not surfaced to non-supervisors when report is anonymous. |
| `device_timestamp` | §4.4 GrillMe row | Device clock — informational only; server clock is authoritative for SLA. |
| `local_event_time` | §4.4 GrillMe row | The event's actual occurrence time; preserved through offline sync so reporters aren't penalized for offline dwell. |
| `preferred_language` | §13.5 | Drives notification and UI locale. |
| `qr_code_id` | §20 | When present, links the incident to QR source metadata. |

### 6.3 Optimistic Concurrency

Every `POST /v1/incidents/{id}/triage` MUST include `expectedVersion`. The server compares it to `cases.version` and returns **409 Conflict** with the current state if mismatched. The client refetches via `GET /v1/incidents/{id}` and retries.

### 6.4 Audit Trail Guarantees

All endpoints in this contract write to the audit trail as INSERT-only rows (§3.4 / §12.3). For the triage endpoint, the following audit rows are produced in a single transaction:

1. `category` change (if any) → `case_state_log.metadata_json.event_subtype = "CATEGORY_RECLASSIFIED"` (previous_value, new_value, reason).
2. `severity` change (if any) → `case_state_log.metadata_json.event_subtype = "SEVERITY_RECLASSIFIED"`.
3. `rmg_context` upsert (if any) → `case_state_log.metadata_json.event_subtype = "RMG_CONTEXT_UPSERTED"`.
4. `business_impact` insert (if any) → `case_state_log.metadata_json.event_subtype = "BUSINESS_IMPACT_RECORDED"`, plus a check-and-fire for rule E-8 if the threshold is crossed.
5. State transition `SUBMITTED → TRIAGED` → `ASSIGNED` (or higher) → `case_state_log.metadata_json.event_subtype = "STATE_TRANSITION"`.

Atomicity is enforced at the API layer (NFR-REL-01) — a failed audit insert fails the whole triage operation.

### 6.5 SLA Recalculation on Severity Change

When `severity.value != severity.previousValue` at triage, the server recomputes `triageSlaDueAt`, `assignmentSlaDueAt`, and `resolutionSlaDueAt` from the new severity and the active `sla_matrix_version`. The recalculated values are returned in the `lifecycle` block of the response.

---

## 7. Validation Summary (Cheat-Sheet)

| Endpoint | Key Required Fields |
|----------|---------------------|
| `POST /v1/access/guest-session` | `facilityId`, `preferredLanguage`, `deviceType`, `deviceFingerprintHash`, `consent.guestModeAccepted = true` |
| `POST /v1/incidents` | `category`, `severity`, `shortDescription`, `location.facilityId`, `location.department`, `governance.reporterMode`, `governance.deviceTimestamp`, `governance.localEventTime`, `governance.preferredLanguage`, `confidentiality.reportingMode`, `confidentiality.reporterVisibility`, `confidentiality.followUpAllowed` |
| `POST /v1/incidents/sync` | `deviceId`, `syncedAt`, `payloads[].localDraftId`, `payloads[].offlinePayloadHash`, `payloads[].incident.*` (same as above) |
| `GET /v1/incidents/{id}` | `incidentId` (path) or `referenceToken` (query, for anonymous reporters) |
| `GET /v1/incidents` | Role `SUPERVISOR`+; pagination params recommended |
| `POST /v1/incidents/{id}/triage` | `expectedVersion`, `category` (value + previousValue), `severity` (value + previousValue), `routing.assignedResolverId` (when `assignDirectly = true`) |
| `GET /v1/incidents/{id}/timeline` | `incidentId` (path) or `referenceToken` (query) |

---

## 8. Out of Scope (For Future Contracts)

- **Claim / Acknowledge** semantics beyond the implicit `claimIncident` flag — see Approver Epic 2 §US-2.
- **Approve / Reject / Reassign / Escalate / Merge / Request Info** — Approver Epic 2 §US-4 through §US-9.
- **Investigation Checklist, RCA sign-off, CAPA execution, CAPA verification** — Approver Epic 2 §US-7 / v1.2 §2.4–§2.5.
- **Identity unmask** — §9.4 (Compliance dual-control).
- **Regulator exports (R-AU-01 … R-AU-06)** — §11.3 (read-only batch endpoints).
- **Webhook fan-out for notifications** — §13 (notification strategy).
- **Attachment binary upload via pre-signed URL** — §4.6 stub; full contract forthcoming.
- **AI output validation fields (`validated_by_user_id`)** — §9.8.

---

## 9. Versioning Notes

- This contract is **`api-contracts-incident.md` v1.0**, aligned with **Reporter Epic 1** (offline sync, anonymous/confidential, RMG-context-bearing submit) and **Monitoring & Governance Spec v1.2** (`rmg_context`, `business_impact`, lifecycle states, E-8 trigger).
- Breaking changes (route, method, required-field, or enum-value changes) require incrementing the URI version segment and producing a v1.x addendum to this file.
- Additive changes (new optional fields, new enum values with backward-compatible handling) may ship under the same `v1` URI segment.