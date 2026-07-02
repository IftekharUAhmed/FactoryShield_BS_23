# FactoryShield Backend Architecture Audit

| Field | Value |
|-------|-------|
| Document | `FactoryShield_Backend_Architecture_Audit.md` |
| Audit scope | `src/backend/` solution — `FactoryShield.slnx` |
| Target framework | `net10.0` |
| Architectural style | Clean Architecture (Domain ← Application ← Infrastructure ← Api) with CQRS via MediatR + FluentValidation |
| Business truth source | `openspec/specs/FactoryShield_Monitoring_Governance_Spec_v1.2.md`, `api-contracts-incident.md`, `api-contracts-approver.md`, `api-contracts-resolver.md`, `FactoryShield_Reporter_Epic_2.md`, `FactoryShield_Approver_Epic_2.md`, `FactoryShield_Resolver_Epic_2.md` |
| Posture | Universal factory. RMG context is *optional context only* and never a precondition for any flow. |
| Output type | Read-only audit. **No code generation.** **No file modifications.** |
| Audit date | 2026-07-01 |

---

## Executive Summary

FactoryShield has a **sound foundation** that strictly follows Clean Architecture: the Domain layer is pure POCO entities with no EF or framework dependencies; the Application layer is MediatR-based CQRS with FluentValidation; the Infrastructure layer wires EF Core against PostgreSQL with Fluent API entity configurations; the Api layer is ASP.NET Core MVC with a small custom claim-binding primitive and a global exception → RFC 7807 mapper.

However, the implementation is **write-side complete but read-side incomplete**, which is the single largest gap relative to the OpenSpec. The Monitoring Spec mandates append-only audit trails, multi-stage approvals, SLA engines, escalations, identity unmask, comments, AI feedback, admin config audit, evidence export, dispute, on-behalf, and funnel telemetry — all of which require **read endpoints with rich projections** (dashboards, queues, timelines, filters, detail views). The codebase currently exposes **zero MediatR Query / QueryHandler classes**, and the only `GET /v1/incidents/{id}` endpoint in the API is a `404` placeholder.

The audit therefore ranks the gaps in three tiers:

| Tier | Severity | Examples |
|------|----------|----------|
| **T1 — Universal factory differentiator** | Critical | No GET endpoints; no queries; Resolver dashboard cannot be built; Approver queue cannot be built; Reporter status view cannot be built |
| **T2 — Compliance spine** | High | Identity unmask, audit immutability, dual-control enforcement, idempotency middleware, optimistic concurrency on every endpoint, JWT validation completeness |
| **T3 — Long-tail completeness** | Medium | Comments, AI feedback, admin config, funnel, on-behalf, evidence export, dispute workflow, notifications as data |

The detailed analysis follows.

---

## 1. Architecture Review

### 1.1 Layer Boundaries

| Layer | Project | Cross-layer deps | Verdict |
|-------|---------|------------------|---------|
| Domain | `FactoryShield.Domain` | None (pure POCO) | ✅ Healthy |
| Application | `FactoryShield.Application` | → Domain | ✅ Healthy |
| Infrastructure | `FactoryShield.Infrastructure` | → Application + Domain | ⚠️ Minor: double reference (Application already brings Domain transitively) — harmless |
| Api | `FactoryShield.Api` | → Application + Infrastructure | ✅ Boundary held (Domain not referenced directly) |

The classic Clean Architecture rule — *Domain has no outward dependencies, Application has only Domain, Infrastructure has Application+Domain, Api composes them all* — is respected. There is no EF type leaking into Application, no ASP.NET type leaking into Domain, and no DbContext directly referenced from controllers.

### 1.2 CQRS via MediatR

The Application layer uses MediatR 12.4.1 with handler resolution scoped to the Application assembly. Pipeline validation is wired through FluentValidation's `AddValidatorsFromAssembly`. The pattern is consistent: every Command folder contains `*Command.cs` (record + DTOs), `*CommandHandler.cs`, and (for 7 of 8 commands) `*CommandValidator.cs`.

| Component | Status |
|-----------|--------|
| MediatR `IRequest<T>` / `IRequestHandler<TRequest, TResponse>` convention | ✅ Enforced |
| FluentValidation wired into MediatR pipeline | ✅ Wired in `Program.cs` |
| Naming: `<Verb><Noun>Command` | ✅ Consistent (`CreateIncident`, `RecordInvestigation`, `UpdateCapaStatus`) |
| Result types colocated in Command file | ⚠️ Documented as temporary; promotion to `Common/Dtos/` is pending |
| **Query / QueryHandler classes** | ❌ **None exist.** No `Features/**/Queries/` folders anywhere. |

### 1.3 Repository Pattern

| Layer | Concrete type | Status |
|-------|---------------|--------|
| `Application/Common/Abstractions/Persistence/Repositories/ICaseRepository.cs` | Defines `AddAsync(Case)`, `GetByIdAsync(tenantId, incidentId)`, `GetCapaByIdAsync(...)` | ⚠️ Minimal surface; many read shapes are not yet abstracted |
| `Infrastructure/Persistence/Repositories/CaseRepository.cs` | Implements above, plus `GetByReferenceTokenAsync` and `GetByIdForUpdateAsync` | ✅ Eager-loaded with `RmgContext` + `BusinessImpact` |
| `IUnitOfWork` → `UnitOfWork` | Delegates `SaveChangesAsync` to `FactoryShieldDbContext`; offers `BeginTransactionAsync` | ✅ |

**Findings:**
- `CapaRow` projection lives in the Application abstractions layer as a sealed record. The doc-comment notes a full `CorrectiveAction` aggregate will replace it post–v1.2 migration. This is acceptable as a transitional design.
- Missing repository abstractions for: `Investigation`, `EscalationEvent`, `ApprovalEvent`, `CaseStateLog`, `RmgContext`, `BusinessImpact`. Today they're only reachable through the `Case` aggregate root navigation. Future queries (SLA queue, escalation list, timeline) will likely need dedicated repositories or a `ReadModelContext` (see §3).
- **No `IReadOnlyCaseRepository` / projection-oriented query interface.** CQRS, taken seriously, implies a separate read model that bypasses the aggregate root and is tuned for dashboard queries. The current ICaseRepository returns tracked entities and uses `Include(...)` for navigation — workable for the v1 writes, but the dashboards will not scale with this approach (see §3 and §5).

### 1.4 Cross-Cutting Concerns

| Concern | Where | Status |
|---------|-------|--------|
| Optimistic concurrency (`expectedVersion`/`cases.version`) | Carried on every Command body; mapped to `[ConcurrencyCheck]` / `xmin` shadow in `Data/Configurations/` | ⚠️ Visible in commands; EF mapping present; transport-level only on the three Approver+three Resolver endpoints, not yet on Triage (`TriageIncidentCommand` is a stub) |
| Idempotency-Key header | Controllers accept `[FromHeader(Name = "Idempotency-Key")] Guid?` | ❌ **No middleware implemented.** Controllers reference an `IdempotencyMiddleware` in doc-comments but `Program.cs` registers no such component. |
| RFC 7807 problem-details | `GlobalExceptionMiddleware` maps `ValidationException`→422, `NotFoundException`→404, `ArgumentException`→400, `UnauthorizedAccessException`→401, default→500 | ✅ Good coverage; caveat below |
| JWT bearer | `AddAuthentication("Bearer").AddJwtBearer(...)` registered with **empty configuration callback** | ❌ **Placeholder only.** No `Authority`/`Audience`/`TokenValidationParameters` wired. |
| Authorization roles | Controllers use `[Authorize(Roles = "SUPERVISOR,EHS,SAFETY_OFFICER,COMPLIANCE_OFFICER,PLANT_MANAGER")]` | ⚠️ String-literal role names; no central `Roles` constants (drift risk) |
| Custom `[FromClaim]` model binder | `Filters/FromClaimModelBinder.cs` with `FromClaimModelBinderProvider` registered `Insert(0, ...)` so claim-bound parameters resolve before MVC's default binder chain | ✅ Clean |
| UTC normalization | `FactoryShieldDbContext.SaveChanges` overrides call `NormalizeDateTimesToUtc()` to coerce `Unspecified`/`Local` → `UTC` | ✅ |

### 1.5 Migrations

| File | Status |
|------|--------|
| `Migrations/20260701054720_InitialIncidentSchema.cs` | Original schema for `cases`, `rmg_context`, `business_impact`, `case_state_log` |
| `Migrations/20260701135336_AddWorkflowEntities.cs` | Added workflow tables: `approval_events`, `escalation_events`, `investigation_checklist_progresses`, `corrective_actions` |

A DesignTime factory now exists (`Data/FactoryShieldDbContextDesignTimeFactory.cs`) so `dotnet ef` works without booting the API host.

---

## 2. Domain Model Review

### 2.1 Entity Inventory

| Entity | Aggregate root? | Persisted table | Notes |
|--------|-----------------|-----------------|-------|
| `Case` | ✅ (aggregate root) | `cases` | Composite location, RMG nav, BI nav, offline-sync fields, SLA clocks, optimistic-concurrency `Version` |
| `RmgContext` | 1:1 child | `rmg_context` | Optional; never required by RMG is universal-factory hard rule |
| `BusinessImpact` | 1:1 child | `business_impact` | Drives E-8 Financial Escalation (Monitoring §7.3) |
| `CaseStateLog` | Audit-only | `case_state_log` | INSERT-only at DB role (enforced at trigger level, *not yet implemented in migrations*) |
| `ApprovalEvent` | Audit-only | `approval_events` | Multi-stage approval flow (RCA_SIGNOFF, CAPA_VERIFICATION, CASE_CLOSURE) |
| `CorrectiveAction` | Aggregate root | `corrective_actions` | 1:N with Case; has `Version` for optimistic concurrency |
| `EscalationEvent` | Audit-only | `escalation_events` | Rule-firing record (E-1…E-9, E-GUEST-QR-1, MANUAL_ESCALATION) |
| `InvestigationChecklistProgress` | Audit-only | `investigation_checklist_progresses` | Append-only row per checklist tick |

**Missing entities** (called out in Monitoring Spec §12.1):

| Required by spec | Status |
|-------------------|--------|
| `sla_clock` (§12.1.2) | ⚠️ SLA timestamps live as columns on `Case` (`TriageSlaDueAt`, `AssignmentSlaDueAt`, `ResolutionSlaDueAt`, `CapaSlaDueAt`). The dedicated 1:1 `sla_clock` table with `pause_reason`, `pause_total_seconds`, `sla_matrix_version` is **not modeled** as a separate entity. Acceptable as denormalization if documented; the pause/operational-hours semantics require either richer Case columns or the new entity. |
| `assignment_log` (§12.1.3) | ❌ Not modeled |
| `evidence_export_log` (§12.1.7) | ❌ Not modeled |
| `sync_health_event` (§12.1.8) | ❌ Not modeled |
| `case_comment_log` (§12.1.13) | ❌ Not modeled. Required for `@mentions`, threaded replies, redaction, AI-feedback auto-pinning. |
| `configuration_audit_log` (§12.1.14) | ❌ Not modeled |
| `on_behalf_log` (§21.6) | ❌ Not modeled |
| `qr_health_event` (§20.3.1) | ❌ Not modeled |
| `guest_session_log` (§20.3.2) | ❌ Not modeled |
| `funnel_event` (§23.3) | ❌ Not modeled |
| `ai_output` (§9.8.4) | ❌ Not modeled |
| `dispute` / `dispute_review` (§22.1) | ❌ Not modeled |
| `notification` / `notification_dispatch_log` (cross-US) | ❌ Not modeled |
| `attachment` / `attachment_blob` (§2.5 / Photo + voice notes) | ❌ Not modeled |
| `user` / `role` / `tenant` (referenced by every entity but absent) | ❌ Not modeled — identity is currently passed via `[FromClaim]` JWT, with no backing table for off-line assertions, claim lookup, escalation routing, etc. |

### 2.2 Enum Consistency

38 enums in `FactoryShield.Domain/Enums/`:

| Required by spec | Where modeled | Notes |
|------------------|---------------|-------|
| `CaseState` (lifecycle) | ✅ `CaseState.cs` | Coverage good |
| `Severity` (L1–L4) | ✅ `Severity.cs` | — |
| `IncidentCategory` | ✅ `IncidentCategory.cs` | — |
| `ReporterMode` / `ReportingMode` / `ReporterVisibility` | ✅ | — |
| `ApprovalLevel` / `ApprovalStage` / `ApproverRole` / `ApprovalAction` | ✅ | — |
| `InvestigationStatus` / `InvestigationMethodology` | ✅ | — |
| `RootCauseCode` | ✅ | — |
| `CapaActionStatus` / `CapaType` / `CapaPriority` / `CapaOverrideReason` / `CapaClosureReason` | ✅ | — |
| `EscalationRuleId` (+ companion `EscalationRuleWireNames` constant) | ✅ | — |
| `EscalationResolution` | ✅ | — |
| `SlaStage` | ✅ | — |
| `BusinessImpactAction` / `EstimationStage` / `UnitOfMeasure` / `ConfidenceLevel` | ✅ | — |
| `RmgContextAction` / `RmgContextSource` / `RmgSubCategory` / `RmgDepartment` | ✅ | **Optional context only** — confirmed never-blockers for RMG. |
| `AttachmentStage` / `AttachmentType` / `AttachmentUploadStatus` | ✅ (enums exist) | But no Attachment entity (see 2.1) |
| `SyncStatus` / `SyncOutcome` / `ReportingMode` / `ReporterMode` / `GpsPlausibility` / `DeviceType` / `ActorType` / `LifecycleAction` | ✅ | — |

**Findings:**
- All wire-format enums use UPPER_SNAKE_CASE strings (verified in `Data/Configurations/` — every enum column is `text` mapped to wire name).
- Spec-mandated `escalation_source` enum (`MANUAL_OVERRIDE`, `SLA_AUTO`) is partially covered. The current `EscalationEvent.Resolution` enum captures outcome, not source. A `EscalationSource` enum needs adding.
- Resolver Epic 2 introduces enums (`ROOT_CAUSE_SIGN_OFF`, `CAPA_VERIFICATION`, `RESOLUTION_FINAL`) — these are mapped to `ApprovalStage` already. Good.
- A **centralized `Roles` constants class is missing**; controllers hardcode role strings. Drift risk across builds.

### 2.3 Domain Invariants Currently Enforced

| Invariant | Where | Status |
|-----------|-------|--------|
| Optimistic concurrency (`case_version`) | `cases.version` column + `[ConcurrencyCheck]` | ✅ Mapped; transport field `expectedVersion`/`ExpectedCapaVersion` on every write |
| UTC timestamps | DbContext `NormalizeDateTimesToUtc` on SaveChanges | ✅ |
| Insert-only audit | Entity-level POCO purity + Data annotations **deliberately omitted** (Fluent API wires triggers) | ⚠️ **No DB trigger implemented yet.** The current migration does not define an `AFTER INSERT` block preventing UPDATE/DELETE on audit tables. This is a Compliance gap (NFR-AUD-*). |
| Backward-compatible status changes (no destructive delete) | Append-only by entity shape | ⚠️ App-side convention; not DB-enforced |
| Two-decimal `version` semantics on `corrective_actions` | `long Version` + `[ConcurrencyCheck]` | ✅ |
| `tenant_id` scoping | Every repository query receives `tenantId` parameter | ✅ Pattern present |

---

## 3. Application Layer Review — **Critical Gap: No Queries**

This section is the most material finding of the audit.

### 3.1 Inventory of Commands (write-side)

All 8 implemented commands:

| # | Command | Handler | Validator | Purpose |
|---|---------|---------|-----------|---------|
| 1 | `CreateIncidentCommand` | ✅ | ✅ | Reporter US-2 Quick Report / US-4 Offline / US-5 Anon / US-6 QR / US-8 On-Behalf (all folded into one envelope) |
| 2 | `TriageIncidentCommand` | ❌ **stub** | ❌ | Supervisor initial triage; controller dispatches but no handler exists |
| 3 | `ClaimIncidentCommand` | ✅ | ✅ | Approver US-2 |
| 4 | `DecideIncidentCommand` | ✅ | ✅ | Approver US-4 Approve / US-5 Reject / US-6 Reassign |
| 5 | `EscalateIncidentCommand` | ✅ | ✅ | Approver US-3 higher-level + manual escalation |
| 6 | `RecordInvestigationCommand` | ✅ | ✅ | Resolver US-2 record investigation + root cause + checklist + methodology |
| 7 | `CreateCapaCommand` | ✅ | ✅ | Resolver US-3 create corrective actions |
| 8 | `UpdateCapaStatusCommand` | ✅ | ✅ | Resolver US-5/6 update CAPA status + overdue escalation |

The `TriageIncidentCommand` stub is an explicit, known gap — the `IncidentsController.TriageIncident` action is wired but its handler is missing. The controller doc-comment acknowledges this.

### 3.2 Inventory of Queries (read-side) — **None**

A `Grep` for `IRequest<>` excluding `Unit` returns zero hits for `*Query*` types. There is no `Features/<Feature>/Queries/` folder anywhere in the Application tree.

This means **none of the personas can do their work today**:

| Persona | Required by OpenSpec | Backend has today |
|---------|---------------------|-------------------|
| Reporter US-7 | "View my incidents / status / rejection reason / clarification window" | ❌ No query |
| Approver US-1 | "Review Queue, filter by severity/category/location/age/claim_state, SLA stage sort" | ❌ No query |
| Approver US-3 | "Open claimed incident — full details, evidence, timeline" | ❌ Only `GetIncident` placeholder (returns 404) |
| Resolver US-1 | "Assigned incident dashboard with badge counts" | ❌ No query |
| Resolver US-5 | "Resolve or escalate; approval flow" | ❌ No read of available approval-pending CAPAs (write side exists, but the UI list isn't served) |
| Resolver US-7 | "Complete audit timeline" | ❌ No timeline projection |
| Monitorer / Compliance | "Compliance Dashboard: Overdue CAPA, Repeat-Failure CAPA, FINANCIAL_ESCALATION fired, compliance_flagged cases" | ❌ No query |
| Plant Manager | "Executive Dashboard: Financial Escalation — open" | ❌ No query |

This is the single largest missing capability in the system.

### 3.3 Recommended Application-Layer Additions (no code — design only)

| Feature folder | Queries to add (the minimum to satisfy the personas) |
|----------------|------------------------------------------------------|
| `Features/Incidents/Queries/` | `GetIncidentByIdQuery` (full detail for an authorized viewer with confidentiality masking + `CallerHasCaseVisibility`), `GetReporterIncidentsQuery`, `GetIncidentByReferenceTokenQuery` (scoped projection), `GetIncidentTimelineQuery` (typed event union) |
| `Features/Approvals/Queries/` | `GetReviewQueueQuery` (paged, filtered, SLA-stage-sorted), `GetClaimedIncidentsQuery`, `GetEscalationsForCaseQuery` |
| `Features/Resolutions/Queries/` | `GetAssignedIncidentsQuery`, `GetIncidentCapasQuery`, `GetInvestigationStatusQuery`, `GetOverdueCapasQuery`, `GetCapaHistoryQuery` |
| `Features/Monitoring/Queries/` | `GetExecutiveDashboardQuery`, `GetComplianceDashboardQuery`, `GetSlaBoardQuery`, `GetFinancialEscalationsQuery` |
| `Features/Triage/Queries/` | `GetTriageQueueQuery` (Supervisor queue view, distinct from Approver queue) |

Each Query should follow the same CQRS contract: sealed record `*Query : IRequest<*Result>`, a `*QueryHandler`, optionally a `*QueryValidator` (FluentValidation applies to reads as well, for early failure on paging/filter misuse).

### 3.4 Read-Model Decision

Two architectural options:

| Option | Pros | Cons |
|--------|------|------|
| **A. Use existing `Cases` aggregate + EF projections** | Faster to ship; reuses migrations; same `tenantId` scoping | N+1 risk on dashboard lists; can't pre-aggregate SLA counts; scaling penalty under fan-out |
| **B. Add a `FactoryShieldReadDbContext` with denormalized read views** | Tuned for dashboards; supports page+filter at scale | Materialized-view maintenance; second migration discipline; outbox/inbox for event-driven writes |

For v1 the pragmatic recommendation is **A with explicit projection DTOs in the queries**. Move to B once SLAs start firing E-9 in production.

### 3.5 Existing Application Patterns That Are Healthy

- **Tightly coupled input validation** via `FluentValidation` with field-level error reporting → 422 via `GlobalExceptionMiddleware`. Confirmed across all 7 implemented validators.
- **Idempotency-Key threading** in handlers is acknowledged (every Command carries an `IdempotencyKey` field) but the actual middleware/replay store is not yet implemented.
- **Optimistic concurrency token threading**: handlers read `expectedVersion`/`ExpectedCapaVersion` from the request DTO and write it as part of the same transaction. Pattern is ready.
- **Result-as-DTO co-location**: result records live in the same file as the request. Safe for now; promote once a DTO is reused.
- **Cross-namespace re-exports** were needed during the recent build fix-up, indicating the type organization is brittle. Recommend consolidating Feature DTOs into `Features/<Persona>/Dtos/`.

---

## 4. Infrastructure Review

### 4.1 DbContext

`FactoryShield.Infrastructure/Data/FactoryShieldDbContext.cs`:

| Aspect | Status |
|--------|--------|
| `DbContextOptions<FactoryShieldDbContext>` constructor | ✅ |
| `DbSet<>` properties (8) | ✅ Match entity inventory |
| `OnModelCreating` calls `ApplyConfigurationsFromAssembly` | ✅ Convention-driven; auto-picks up new `IEntityTypeConfiguration<T>` |
| `SaveChanges*` overrides → `NormalizeDateTimesToUtc` | ✅ |
| Bulk-extend / tenant filter (`HasQueryFilter`) | ❌ No global query filter for `tenant_id` — relying on repository `Where(c => c.TenantId == tenantId)` |
| Postgres extensions (uuid-ossp, pgcrypto, citext for case-insensitive severity lookup) | ❌ Not enabled in migrations |
| JSONB columns cast (Monitoring §12.1.x) | ⚠️ `MetadataJson` columns are mapped; need explicit `jsonb` type in migration |
| DB triggers (INSERT-only audit enforcement, NFR-AUD-*) | ❌ **Not yet implemented** in either migration |

### 4.2 Entity Configurations

Eight Fluent API configurations match the eight entities:

| Mapping | Status | Notes |
|---------|--------|-------|
| Column types aligned with Postgres | ✅ | uuid, timestamptz, text, numeric, bigint, bytea |
| Enum → text (UPPER_SNAKE_CASE) | ✅ | |
| Indexes for hot paths (case_id, tenant_id, state, etc.) | ⚠️ Need a sweep against the OpenSpec's read paths; the cases index is implied but dashboard projections will need composite indexes (e.g., `(tenant_id, state, severity) WHERE routed_to_level = X`) |
| xmin / `[ConcurrencyCheck]` for `Case` + `CorrectiveAction` | ✅ | |
| Append-only markers (no column-level `IsReadOnlyAfterInsert`) | ⚠️ Convention only — DB trigger still required |

### 4.3 Repositories

| Method | Status | Notes |
|--------|--------|-------|
| `AddAsync(Case)` | ✅ | Triggers cascade insert of 1:1 children via EF change-tracker |
| `GetByIdAsync(tenantId, incidentId)` | ✅ | `.AsNoTracking().Include(RmgContext).Include(BusinessImpact)` — eager-loads the read shape used by detail view |
| `GetByIdForUpdateAsync(caseId)` | ⚠️ Currently takes only `caseId` — should also accept `tenantId` to align with `GetByIdAsync` |
| `GetByReferenceTokenAsync` | ✅ | Eager-loaded; unused yet (queries not built) |
| `GetCapaByIdAsync(tenantId, incidentId, capaId)` | ✅ | Projection into `CapaRow`; recently added |

### 4.4 Migrations

Two migration pairs:

- `20260701054720_InitialIncidentSchema`
- `20260701135336_AddWorkflowEntities`

These produce a working schema for what's been written. The OpenSpec still requires additional tables (see §2.1) and DB triggers (NFR-AUD-*). Expected next migrations:

- `AddAuditImmutabilityTriggers` (DB functions + AFTER INSERT/UPDATE/DELETE triggers on case_state_log, approval_events, escalation_events, investigation_checklist_progresses, configuration_audit_log, case_comment_log, identity_access_audit)
- `AddSlaClockPauseSupport` (adds pause columns or separates `sla_clock` table)
- `AddCaseCommentLog` (case_comment_log table)
- `AddConfigurationAuditLog` (configuration_audit_log table)
- `AddAssignmentLog` (assignment_log table)
- `AddEvidenceExportLog` (evidence_export_log table)
- `AddOnBehalfLog` (on_behalf_log table)
- `AddQrHealthEvent` (qr_health_event table)
- `AddGuestSessionLog` (guest_session_log table)
- `AddFunnelEvent` (funnel_event table, with monitoring §23.1 privacy rule enforcement)
- `AddAiOutput` (ai_output table, NFR-AI-02 immutability-after-validation)
- `AddAttachments` (attachments / attachment_blob with stage and chunking for upload)
- `AddDisputes` (dispute + dispute_review tables for Soft-Reject flow)
- `AddNotifications` (notification + notification_dispatch_log)

These come from the spec, not from speculation. Each one maps to a specific Monitoring §12.1.x paragraph.

---

## 5. API Layer Review — **Critical Gap: Missing GET Endpoints**

### 5.1 Implemented Routes (today)

| Route | Method | Controller | Role | Spec source |
|-------|--------|------------|------|-------------|
| `/v1/incidents` | `POST` | Incidents | `[AllowAnonymous]` | api-contracts-incident §4 |
| `/v1/incidents/{id}` | `GET` | Incidents | `[Authorize]` | **Returns 404 placeholder** |
| `/v1/incidents/{id}/triage` | `POST` | Incidents | Supervisor/EHS/Safety/Compliance/Plant Manager | api-contracts-incident §5 |
| `/v1/incidents/{id}/claim` | `POST` | Approvals | same role set | api-contracts-approver §4.1 |
| `/v1/incidents/{id}/decide` | `POST` | Approvals | same role set | api-contracts-approver §4.2 |
| `/v1/incidents/{id}/escalate` | `POST` | Approvals | same role set | api-contracts-approver §4.3 |
| `/v1/incidents/{id}/investigation` | `POST` | Resolutions | Resolver/Lead/Compliance/Plant Manager | api-contracts-resolver §4.1 |
| `/v1/incidents/{id}/capa` | `POST` | Resolutions | Resolver/Lead | api-contracts-resolver §4.2 |
| `/v1/incidents/{id}/capa/{capaId}/status` | `PATCH` | Resolutions | Resolver/Lead/Compliance/Plant Manager | api-contracts-resolver §4.3 |

All controllers use snake_case JSON via `JsonNamingPolicy.SnakeCaseLower`. Idempotency-Key is read from header but not enforced. The `[FromClaim]` binder is registered first in the model binder chain.

### 5.2 Missing GET Endpoints — Required by Personas

Each row below is a *business-essential* read endpoint that the OpenSpec mandates but is not in the codebase.

#### 5.2.1 Reporter (Epic 1 US-1, US-7, US-6)

| Endpoint | Purpose | Auth | Source |
|----------|---------|------|--------|
| `GET /v1/me/incidents` | Reporter's own submitted incidents, latest status | `[Authorize]` | Reporter US-7 |
| `GET /v1/me/incidents/{id}` | Reporter's incident detail, scoped via identity | `[Authorize]` | Reporter US-7 |
| `GET /v1/incidents/by-reference/{referenceToken}` | Anonymous/QR reporter status lookup | `[AllowAnonymous]` | Reporter US-7 |
| `GET /v1/incidents/by-reference/{referenceToken}/timeline` | Reporter-scoped timeline (no internals) | `[AllowAnonymous]` | Reporter US-7 |
| `GET /v1/incidents/{id}/follow-up-options` | What the Reporter may add now (evidence, clarification, dispute) | scoped | Reporter US-7 |

#### 5.2.2 Approver (Epic 2 US-1, US-3)

| Endpoint | Purpose | Auth | Source |
|----------|---------|------|--------|
| `GET /v1/approvers/me/queue` | Review queue, paged, filtered, sorted by SLA stage | `[Authorize]` | Approver US-1 |
| `GET /v1/approvers/me/queue/filters` | Filter taxonomy (severity, category, location, age, status, claim_state) | `[Authorize]` | Approver US-1 |
| `GET /v1/approvers/me/claimed` | Currently-claimed incidents | `[Authorize]` | Approver US-2 |
| `GET /v1/incidents/{id}` (real impl) | Full Approver detail with evidence and SLA countdown | `[Authorize]` + `CallerHasCaseVisibility` | Approver US-3 |
| `GET /v1/incidents/{id}/timeline` | Typed timeline | `[Authorize]` + `CallerHasCaseVisibility` | Approver US-3 |
| `GET /v1/incidents/{id}/reclassification-rules` | Available reclassifications (drives US-6 loop guard) | `[Authorize]` | Approver US-6 |
| `GET /v1/approvers/me/escalations/outstanding` | Approver's pending escalations to act on | `[Authorize]` | Approver US-3 |

#### 5.2.3 Resolver (Epic 2 US-1, US-6, US-7)

| Endpoint | Purpose | Auth | Source |
|----------|---------|------|--------|
| `GET /v1/resolvers/me/incidents` | Assigned incidents with badge counts (CAPAs needing attention, approvals to submit) | `[Authorize]` | Resolver US-1 |
| `GET /v1/resolvers/me/capas` | CAPAs assigned to me, overdue sorted first | `[Authorize]` | Resolver US-6 |
| `GET /v1/resolvers/me/approvals/pending` | CAPAs awaiting my verification submission | `[Authorize]` | Resolver US-5 |
| `GET /v1/incidents/{id}/capas` | All CAPAs on a case | `[Authorize]` | Resolver US-3 |
| `GET /v1/incidents/{id}/investigation/checklist-template` | Active checklist for the chosen methodology | `[Authorize]` | Resolver US-2 |
| `GET /v1/incidents/{id}/investigation/progress` | Computed checklist progress (X/Y, %) | `[Authorize]` | Resolver US-2 |
| `GET /v1/incidents/{id}/audit-timeline` | Full audit timeline for Resolver (visibility_scope-aware) | `[Authorize]` | Resolver US-7 |

#### 5.2.4 Monitorer / Compliance / Plant Manager (Monitoring §11, §12, §13)

| Endpoint | Purpose | Auth | Source |
|----------|---------|------|--------|
| `GET /v1/monitoring/executive-dashboard` | KPI rollup: open by state, breaching SLAs, financial escalations fired | `[Authorize(Roles = …)]` | Monitoring §11 |
| `GET /v1/monitoring/compliance-dashboard` | Overdue CAPA, Repeat-Failure CAPA, Disputed cases, Compliance-flagged | Compliance Officer / Plant Manager | Monitoring §11.2 |
| `GET /v1/monitoring/escalations/recent` | Last 24h of fired escalation events | Compliance / Plant Manager | Monitoring §11 |
| `GET /v1/monitoring/financial-escalations` | E-8 firings with USD thresholds | CFO / COO / Plant Manager | Monitoring §7.3 |
| `GET /v1/monitoring/sla-board` | Per-stage SLA board (Healthy / Warning / Critical / Breached) | Approver + above | Monitoring §5.2 |

#### 5.2.5 AI Feedback / Comments / Cross-cutting reads

| Endpoint | Purpose | Auth | Source |
|----------|---------|------|--------|
| `GET /v1/incidents/{id}/comments` | Threaded comments | `[Authorize]` | Monitoring §12.1.13 |
| `GET /v1/incidents/{id}/comments/{commentId}` | Single comment (with redaction applied per viewer) | `[Authorize]` | Monitoring §12.1.13 |
| `GET /v1/ai/outputs/{outputId}` | Validated AI output (immutable after validation) | `[Authorize]` | Monitoring §9.8.4 |
| `GET /v1/admin/configuration` | Workflow configuration matrix (versioned) | Admin / Plant Manager | Monitoring §13.6 |

Total: roughly **28 GET endpoints** are missing for the personas to function. Without them, the system has writes but no UI surface.

### 5.3 Wire-Shape & Cross-Cutting Concerns on the API

| Concern | Status |
|---------|--------|
| 422 problem-details on FluentValidation failure | ✅ |
| 404 problem-details on `NotFoundException` | ✅ |
| 409 on `expectedVersion` mismatch | ⚠️ Mapped conceptually but no existing endpoint exercises it; needs an exception type (`VersionMismatchException`) in Domain + middleware mapping |
| 409 on `Idempotency-Key` reuse with different payload | ⚠️ Requires the missing idempotency middleware |
| 400 on `ArgumentException` | ✅ |
| 401 on missing/bad bearer | ⚠️ JWT pipeline is placeholder; any unauthenticated call should produce 401, but currently the AddJwtBearer callback is empty |
| 403 on failed role check | ⚠️ Implicit through `[Authorize(Roles = ...)]` |
| 422 on rule violations (e.g., SLA paused, loop guard, terminal state, FSM) | ⚠️ No domain exceptions yet for `TerminalStateException`, `RoutingLoopException`, `MethodologyRationaleTooShortException` etc. These need to be modeled in `Domain/Exceptions/` and consumed by `GlobalExceptionMiddleware`. |
| Correlation-ID propagation | ✅ Middleware echoes `X-Correlation-Id` + `traceId` |

### 5.4 Role String Drift

Roles are inlined as `[Authorize(Roles = "SUPERVISOR,EHS,SAFETY_OFFICER,COMPLIANCE_OFFICER,PLANT_MANAGER")]` in three controllers, plus `RESOLVER` / `INVESTIGATION_LEAD` in the fourth. The OpenSpec uses names like `EHS` and `SAFETY_OFFICER` interchangeably. Recommend extracting `public static class Roles { public const string Supervisor = "SUPERVISOR"; ... }` in `FactoryShield.Api/Authorization/` to prevent drift.

### 5.5 Response DTO Location

Each controller defines its own response DTOs in the bottom half of the file (e.g., `CreateIncidentResponse`, `TriageIncidentResponse`). This is fine for v1, but as soon as a single DTO is needed by a query in another controller, it must be promoted to a shared folder. Plan for `Features/<Persona>/Contracts/` or `Api/Contracts/` to avoid coupling.

---

## 6. Role Workflow Coverage

### 6.1 Reporter — Coverage Matrix

| Epic 1 US | Spec requirement | Backend status |
|-----------|------------------|----------------|
| US-1 Access by Login/Guest/QR | Channel selector at entry | ✅ `POST /v1/incidents` accepts all 4 reporting modes (`NORMAL`, `CONFIDENTIAL`, `ANONYMOUS_GUEST`, `ANONYMOUS_QR`) |
| US-2 Submit Quick Incident | One incident, unique ID, source + timestamp + reporting mode | ✅ |
| US-3 Add Photo/Voice/Document | Initial + supplemental attachments | ❌ No attachments table; no upload endpoint; no timeline attach |
| US-4 Offline + Sync Later | Local draft, payload hash, sync status | ⚠️ Fields exist on `Case` (`OfflinePayloadHash`, `LocalDraftId`, `SyncAttemptCount`, etc.) but no `SyncIncident` command and no `GET /v1/me/sync-status` query |
| US-5 Anonymously / Confidentially | Encrypted reporter ID, reference token | ⚠️ Fields are present; reference-token generation/storage logic not yet implemented; `GetByReferenceTokenAsync` exists but no controller endpoint |
| US-6 QR + Location Context | QR prefill, prefilled factory/section/line | ⚠️ QR `id` stored on `Case`; no QR entity / `GET /v1/qr/{id}/prefill` |
| US-7 View Confirmation + Status | Reporter-scoped status, rejection reason, dispute window | ❌ No query endpoint |
| US-8 On Behalf | Separate creator vs affected worker; visible per role matrix | ⚠️ Fields present on `Case`; visibility matrix partially defined; no UI endpoint; no `on_behalf_log` audit row |

### 6.2 Approver — Coverage Matrix

| Epic 2 US | Spec requirement | Backend status |
|-----------|------------------|----------------|
| US-1 Review Queue with filters | Paged, filtered, SLA-stage-sorted | ❌ No `GetReviewQueueQuery` |
| US-2 Claim Incident | Same-level double-claim rejection, force-claim override, claim timeout | ✅ `ClaimIncidentCommand` implements business rules; ❌ no `ReleaseClaimCommand` and no background job to auto-release on timeout |
| US-3 Review Detail + Evidence | Full detail + audit transparency | ❌ No read endpoint |
| US-4 Approve + Hand Off | Manual + auto-routing, dual-control RCA_SIGNOFF | ✅ `DecideIncidentCommand` handles Approve; ⚠️ Cosigner dual-control lives only in `ApprovalEvent` entity and not yet in the handler logic |
| US-5 Soft/Hard Reject | Dispute window opening + Compliance flagging | ⚠️ Decision handler supports reject; ❌ no `dispute` table and no SoftReject-side command to open the dispute window; no `compliance_flagged` flag flip |
| US-6 Reassign + Loop Guard | Re-routes, loop-guard blocks re-route to passed level | ⚠️ Handler enforces via `LoopContext` / `FreshRcaRequiredException` for CAPA loop; ❌ no level-loop-guard rule for category/severity reassignment |
| US-7 Dispute resolution queue | Disputed case re-enters queue, unclaimed, fresh review | ❌ No endpoints; depends on missing `dispute` entity |

Plus from Monitoring Spec:

| Capability | Status |
|------------|--------|
| Identity unmask (Compliance + Plant/COO dual-control) | ❌ No command; no `IdentityAccessAudit` row writing |
| Evidence export (regulator letter, document_reference) | ❌ No command; no `EvidenceExportLog` row |
| Compliance Officer write `compliance_flagged` | ❌ No command |
| Resolve / Reopen / Withdraw state transitions | ❌ Implied but not modeled |
| Merge duplicate | ❌ Not implemented |

### 6.3 Resolver — Coverage Matrix

| Epic 2 US | Spec requirement | Backend status |
|-----------|------------------|----------------|
| US-1 Assigned Incidents dashboard | Paged, filtered, SLA visibility | ❌ No read endpoint |
| US-2 Record Investigation + Root Cause | Methodology capture, lock on exit | ✅ `RecordInvestigationCommand`; ⚠️ `OTHER` rationale ≥ 50 chars enforcement is in `RecordInvestigationCommandValidator` but DB CHECK not yet added |
| US-3 Create CAPA | Owner + due date mandatory; verification lock on `VERIFIED` | ✅ `CreateCapaCommand`; ⚠️ verification-lock not yet enforced |
| US-4 Upload Resolution Evidence | Linked to timeline, validatable, retryable | ❌ No attachment entity / command |
| US-5 Resolve or Escalate | Approval flow, escalation reason mandatory | ⚠️ `UpdateCapaStatusCommand` exists; ❌ `ResolveIncidentCommand` not modeled; ❌ `RequestApprovalCommand` for CAPA Verification not modeled |
| US-6 Track Assigned Actions | Overdue flag, sorted view | ⚠️ Logic in handler; ❌ read endpoint missing |
| US-7 Audit Timeline | All events, visibility_scope-aware | ❌ No read endpoint |
| US-8 Automated SLA Escalation | SLA breach → escalation event | ⚠️ Escalation event entity exists; ❌ no background worker / `IHostedService` firing E-1…E-9 |

### 6.4 Monitorer / Compliance / Plant Manager

| Capability | Status |
|------------|--------|
| Compliance dashboard | ❌ |
| Executive dashboard with E-8 firings | ❌ |
| Identity unmask with audit | ❌ |
| Configuration audit log query | ❌ |
| SLA matrix tuning (with dual-control) | ❌ No `configuration_audit_log`; no `Admin` controller |

---

## 7. Enterprise Readiness Review

### 7.1 RFC 7807 Problem Details

| Status | Detail |
|--------|--------|
| ✅ | `GlobalExceptionMiddleware` emits `application/problem+json` with `Type`, `Title`, `Status`, `Detail`, `Instance` |
| ✅ | `X-Correlation-Id` echoed on every problem-detail response |
| ✅ | Stable type URIs (`https://errors.factoryshield/{validation,not-found,bad-request,unauthorized,internal}`) |
| ⚠️ | List of status codes is incomplete — needs extensions for `409 Conflict` (version mismatch, idempotency conflict), `422 unprocessable entity` (FSM violations), `423 Locked` (claimed-by-another), `503 Service Unavailable` (deferred audit) per Monitoring §22.2 |

### 7.2 Authentication

| Concern | Status |
|---------|--------|
| `[FromClaim]` primitive | ✅ |
| JWT bearer pipeline | ❌ **Placeholder.** `AddJwtBearer("Bearer", _ => {})` has no `Authority`, no `Audience`, no `TokenValidationParameters`. Production would fail any real token. |
| Role-based authorization attributes | ✅ Pattern present |
| Cross-cutting claim lookup (`sub`, `tenant_id`, role) | ✅ Via `[FromClaim]` |
| Identity unmask with dual-control (Monitoring §9.4) | ❌ Not implemented; needs a Compliance+Plant/COO cosign flow |
| Reporting mode-aware visibility | ❌ No `CallerHasCaseVisibility` filter — the placeholder `GetIncident` doesn't even exist yet |

### 7.3 Idempotency

| Concern | Status |
|---------|--------|
| Header name `Idempotency-Key` | ✅ Controllers read it (as `Guid?`) |
| Server-side cache of `(route, identity, idempotency-key) → response` for 24h | ❌ **No middleware.** Every handler is exposed to duplicate-submission risk. |
| Same key + different payload → 409 | ❌ Cannot enforce without middleware |
| Replay semantics for offline sync | ❌ Field `OfflinePayloadHash` exists but no dedupe at the server |

### 7.4 Optimistic Concurrency

| Concern | Status |
|---------|--------|
| `Case.Version` column | ✅ |
| `CorrectiveAction.Version` column | ✅ |
| `[ConcurrencyCheck]` on entity | ✅ |
| `expectedVersion` in transport | ✅ |
| 409 problem on mismatch | ⚠️ Inferred, but middleware does not yet map `DbUpdateConcurrencyException` → 409 |

### 7.5 Audit Immutability

| Concern | Status |
|---------|--------|
| `CaseStateLog`, `ApprovalEvent`, `EscalationEvent`, `InvestigationChecklistProgress` shaped as append-only | ✅ At entity level |
| DB trigger preventing UPDATE/DELETE for app role | ❌ Not in any migration; needs `BEFORE UPDATE OR DELETE ... RAISE EXCEPTION` trigger and a security-definer function |
| Retention: life of company + 7 years | ⚠️ Not enforced by schema (acceptable — DB partitioning policy) |
| Atomic write: case_state_log + main mutation in same transaction | ✅ Pattern via `IUnitOfWork.SaveChangesAsync` + `BeginTransactionAsync` |
| Identity unmask log row in same transaction | ❌ No command yet |

### 7.6 Observability

| Concern | Status |
|---------|--------|
| Structured logging | ⚠️ Implicit via ASP.NET Core logging; no Serilog/OpenTelemetry registration in `Program.cs` |
| Distributed tracing | ⚠️ `traceId` echoed in problem-details but no `OpenTelemetry` exporter |
| Metrics | ❌ No `Meter`/`Counter` instrumentation on handlers |
| Health checks | ❌ No `/health` endpoint registered |

### 7.7 Multi-Tenancy

| Concern | Status |
|---------|--------|
| `TenantId` field on `Case` | ✅ |
| Repository methods take `tenantId` parameter | ✅ |
| Global query filter for tenant scoping | ❌ Pattern is in repositories but not enforced via `HasQueryFilter`; risk of accidental cross-tenant query in future code |
| Tenant from JWT (`[FromClaim("tenant_id")]`) | ✅ Pattern in controllers |

### 7.8 Compliance-Specific Concerns

| Concern | Status |
|---------|--------|
| `incidentId` masking under ANONYMOUS_* modes | ⚠️ No view projection; depends on read query implementation |
| `CANNOT unmask ANONYMOUS` invariant | ❌ Not yet modeled |
| Co-sign validation on dual-control stages | ❌ Not modeled |
| `compliance_flagged` flag on Hard Reject | ❌ Not written |
| `compliance_violation_event` audit row on missing config audit | ❌ Not modeled |
| Quarantine / right-to-be-forgotten | ❌ Not modeled |
| `quarterly review of configuration_audit_log` (Compliance Officer) | ⚠️ Process concern; absent audit = absent process |

### 7.9 Hosting & Background Workers

| Concern | Status |
|---------|--------|
| `IHostedService` for SLA engine (E-1…E-9) | ❌ Not registered |
| `IHostedService` for QR/guest health monitoring | ❌ |
| `IHostedService` for offline-sync delivery worker | ❌ |
| `IHostedService` for notifications dispatcher | ❌ |

These are essential for the spec — E-2 L1 page-out requires a sub-minute cron, E-7 dispute nudge requires a 24h timer, E-9 CAPA breach requires a 72h timer.

---

## 8. Final Output

### 8.1 Current Architecture Health

| Area | Grade (A/B/C/D/F) | Comment |
|------|-------------------|---------|
| Layer separation | **A** | Clean Architecture is rigorously upheld; no EF in Domain, no ASP.NET in Application |
| Domain modeling | **B** | Core entities + 38 enums present; missing 14+ audit/identity/dispute tables |
| Application CQRS | **C** | Write side complete for 7 use cases (Triage stubbed); **read side nonexistent** |
| Infrastructure | **B** | EF Core, Fluent API, migrations, UTC normalization, design-time factory all in place; missing audit triggers and tenant global filter |
| API cross-cutting | **B-** | RFC 7807 and `[FromClaim]` are good; **idempotency and JWT are placeholders** |
| Observability | **C** | Trace-id propagation only; no OTel, no metrics |
| Universal-factory posture | **A** | RMG explicitly modeled as optional; no `Select` precondition on RMG |

**Overall: B-/C+ for a v0.5 implementation that is strong on the write path but cannot yet serve any persona's dashboard.**

### 8.2 Missing Components (ordered by persona-blocking importance)

| # | Component | Why it blocks | Owner | Estimated complexity |
|---|-----------|---------------|-------|----------------------|
| 1 | `GetIncidentByIdQuery` + `GET /v1/incidents/{id}` | All three personas need this single endpoint to see incident detail | Backend | S |
| 2 | `GetReviewQueueQuery` + `GET /v1/approvers/me/queue` | Approver cannot start work | Backend | M |
| 3 | `GetAssignedIncidentsQuery` + `GET /v1/resolvers/me/incidents` | Resolver cannot start work | Backend | M |
| 4 | `GetReporterIncidentsQuery` + `GET /v1/me/incidents` | Reporter cannot see status | Backend | S |
| 5 | `GetIncidentTimelineQuery` + `GET /v1/incidents/{id}/timeline` | All three personas need timeline | Backend | M |
| 6 | `TriageIncidentCommandHandler` (replace stub) + `TriageIncidentCommandValidator` | Supervisor role cannot progress cases | Backend | S |
| 7 | `IdempotencyMiddleware` + cache (Postgres or in-memory fallback) | Required to safely expose POSTs | Backend | M |
| 8 | `VersionMismatchException` → 409 mapping in `GlobalExceptionMiddleware` | Concurrency has no transport contract yet | Backend | XS |
| 9 | JWT validation parameters wiring (Authority/Audience/lifetime) | Auth is currently unconfigured | Backend | S |
| 10 | DB triggers for INSERT-only audit tables (NFR-AUD-*) | Compliance tier | Backend / DBA | M |
| 11 | `assignment_log` table + writer | Compliance tier | Backend | S |
| 12 | `case_comment_log` table + POST/GET endpoints | Compliance + UX | Backend | M |
| 13 | `attachments` table + upload + download endpoints | Photo / voice / doc lifecycle | Backend | L |
| 14 | SLA engine hosted service firing E-1…E-9 | Required for the SLAs the spec mandates | Backend | L |
| 15 | `dispute` + dispute_review entities and endpoints | Approver US-5 + Reporter US-7 flows | Backend | M |
| 16 | `identity_access_audit` + unmask endpoint | Compliance | Backend | M |
| 17 | `evidence_export_log` + export endpoint | Regulator workflow | Backend | M |
| 18 | `on_behalf_log` + UI binding | Reporter US-8 | Backend | S |
| 19 | `funnel_event` table + writer | Monitoring §23.1 telemetry | Backend | M |
| 20 | `ai_output` table + feedback endpoint | Monitoring §9.8 | Backend | M |
| 21 | `configuration_audit_log` + admin endpoints | Monitoring §13.6 | Backend | L |
| 22 | Read-model projections (`ReadDbContext`) once dashboards grow | Scaling | Backend | L |
| 23 | Notifications table + dispatcher + email/SMS provider | Closed-loop comms | Backend | L |
| 24 | Health checks and readiness probes | Ops readiness | Backend | S |
| 25 | OpenTelemetry exporter wiring | Enterprise readiness | Backend | M |

### 8.3 Risk Areas

| # | Risk | Mitigation |
|---|------|------------|
| R1 | No GET endpoints means the UI cannot be built; demos cannot proceed | Build queries 1–5 above as Phase 1 |
| R2 | Idempotency not implemented — duplicate-submit scenarios will create duplicate cases in production | Build IdempotencyMiddleware before opening to real Reporters |
| R3 | JWT pipeline is placeholder — non-functional auth | Wire `appsettings.json` Authority/Audience before any integration test |
| R4 | Append-only audit tables are not DB-enforced — DBAs can mutate them | Implement triggers and a security-definer function before compliance sign-off |
| R5 | No background workers for E-rules — SLA breaches will be silent | Add at least one `IHostedService` that scans `sla_clock` and fires E-rules; do not rely on per-handler code to enforce SLAs |
| R6 | Repository methods like `GetByIdForUpdateAsync` lack `tenantId` parameter; inconsistent with `GetByIdAsync` | Normalize to take `tenantId`; add an EF Core global query filter as defense-in-depth |
| R7 | Hardcoded role strings across controllers — drift risk when an OpenSpec role rename happens | Extract `Roles` constants class in a single `Authorization/` folder |
| R8 | `TriageIncidentCommand` is a stub — Supervisor triage flow has no backend handler | Highest priority Tier-1 item alongside the GET queries |
| R9 | The `IdentityAccessAudit` table is missing — confidential-report unmask has no audit row at all | Critical for compliance; build identity_access_audit before confidential mode is enabled |
| R10 | The notification fan-out mechanism is unimplemented — every escalation rule, every assignment, every state change has nowhere to deliver | The spec is notification-rich (channels: IN_APP, EMAIL, SMS, PUSH); introduce `notification` + dispatcher before opening to multi-user load |

### 8.4 Recommended Development Sequence

**Phase 1 — Unblock the UI (1–2 sprints)**
1. Implement `GetIncidentByIdQuery` handler + thin DTO + endpoint; replace `404` placeholder.
2. Implement `GetIncidentTimelineQuery` and `GET /v1/incidents/{id}/timeline`.
3. Implement `GetReporterIncidentsQuery`, `GetReviewQueueQuery`, `GetAssignedIncidentsQuery`.
4. Implement `TriageIncidentCommandHandler` and validator.
5. Wire JWT validation parameters in `Program.cs` (real config).

**Phase 2 — Compliance spine (1–2 sprints)**
6. `IdempotencyMiddleware` + Postgres-backed cache.
7. `VersionMismatchException` → 409 + domain exceptions per missing FSM case.
8. DB triggers: INSERT-only audit (case_state_log, approval_events, escalation_events, investigation_checklist_progresses, plus new tables). Add `identity_access_audit` table.
9. SLA engine `IHostedService` (E-1…E-9) with rate-limited per-case evaluation.
10. `assignment_log` + `evidence_export_log` writers (so Compliance Officer can audit).

**Phase 3 — Persona depth (2–3 sprints)**
11. Attachments (photo/voice/document) with chunking and pre-signed URLs.
12. Case comments + threading + redaction + AI feedback auto-pin.
13. Dispute (Soft Reject opening + review) and `dispute_window` enforcer.
14. `ResolveIncidentCommand`, `RequestApprovalCommand`, `RequestEscalationCommand` for Resolver.
15. Identity unmask with Compliance + Plant/COO dual-control and audit row.

**Phase 4 — Admin and operations (1–2 sprints)**
16. Configuration matrix admin API + `configuration_audit_log` writer + break-glass.
17. Notification dispatcher with provider abstraction.
18. Funnel events, QR health, guest session logs.
19. Health checks, OpenTelemetry exporters, structured logging sinks.

**Phase 5 — Hardening (continuous)**
20. Load tests on the dashboard queries; switch to a read-model when SLA queue queries exceed p95 budget.
21. Activate Postgres Row-Level Security (RLS) with `BYPASSRLS` removed from app role (Monitoring §18.5 security-definer strategy).
22. Privacy-mode unit tests for `CallerHasCaseVisibility` and `ReportingMode`-based masking.
23. Quarterly compliance review tooling.

---

## Appendix A — Universal-Factory Posture Statement

This audit holds the universal-factory posture: no implementation choice assumes RMG (Ready-Made Garment) specificity. Where RMG appears (in `RmgContext`, `RmgDepartment`, `RmgSubCategory`, `RmgContextAction`, `RmgContextSource`), it is **always optional**, never a precondition, and the system must function correctly for any factory that does not populate it (e.g., electronics assembly, food processing, automotive supplier, cement plant). Where the OpenSpec documents carry RMG-specific examples, those examples are illustrative, not normative.

Throughout this audit, every reference to RMG-specific monitoring (Monitoring §12.1.11) is treated as **optional context** that the universal system must carry when present and ignore when absent. This posture is already correctly reflected in the Domain (1:1 `RmgContext` with nullable fields, no FK dependency), and the audit recommends keeping it that way as further entity additions are scoped.

---

## Appendix B — Glossary of Acronyms Used in This Audit

| Term | Meaning |
|------|---------|
| CAPA | Corrective And Preventive Action |
| E-1…E-9 | Escalation rules 1 through 9 (Monitoring §7.3) |
| EHS | Environment, Health & Safety role |
| FSM | Finite State Machine (the case lifecycle state machine) |
| PII | Personally Identifiable Information |
| R&D | here: Review & Decision flow (Approver Epic 2) |
| RMG | Ready-Made Garment — optional industry context |
| RCA | Root Cause Analysis |
| SoD | Separation of Duties |
| SSR | here: Server-Side Render (not used; this audit is API-only) |
| USD/PKR | US Dollar / Pakistani Rupee — financial escalation threshold defaults |

---

*End of audit.*
