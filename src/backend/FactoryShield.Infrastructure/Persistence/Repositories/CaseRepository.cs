using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using FactoryShield.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace FactoryShield.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core implementation of <see cref="ICaseRepository"/> against the
/// <see cref="FactoryShieldDbContext"/>. Handles persistence of the
/// <see cref="Case"/> aggregate root and its 1:1 dependents
/// (<see cref="RmgContext"/>, <see cref="BusinessImpact"/>).
/// </summary>
/// <remarks>
/// <para>
/// This class lives in the Infrastructure layer and is the only place where
/// the Application's <c>ICaseRepository</c> contract is wired to
/// <c>FactoryShieldDbContext</c>. The Application layer never references
/// <c>DbContext</c>, <c>DbSet</c>, or any EF Core type directly — that is the
/// Clean Architecture boundary this file upholds.
/// </para>
/// <para>
/// <strong>Aggregate-write semantics.</strong> The <see cref="Case"/> entity
/// owns its 1:1 children by composition (<see cref="Case.RmgContext"/>,
/// <see cref="Case.BusinessImpact"/>). Adding the aggregate root via
/// <see cref="AddAsync"/> and calling <see cref="IUnitOfWork.SaveChangesAsync"/>
/// causes EF Core to INSERT all tracked dependents in the same transaction,
/// which is required for the §3.4 audit atomicity guarantee (NFR-REL-01).
/// </para>
/// <para>
/// <strong>Read paths.</strong> Read methods use <c>.Include(...)</c> /
/// <c>.ThenInclude(...)</c> to hydrate the 1:1 child rows eagerly. That
/// matches the read-shape the API contract exposes (see
/// <c>GET /v1/incidents/{id}</c> in api-contracts-incident.md §4.4) so the
/// caller does not have to issue N+1 queries to assemble the response.
/// </para>
/// <para>
/// <strong>AsNoTracking.</strong> Read paths default to <c>AsNoTracking()</c>
/// because they do not mutate. Callers that need to update the entity should
/// opt-in via the dedicated tracked-get method.
/// </para>
/// <para>
/// <strong>Thread-safety.</strong> The repository is registered as
/// <c>Scoped</c>; one instance per HTTP request. The underlying
/// <see cref="DbContext"/> is also scoped. Concurrent use from the same
/// request is not expected.
/// </para>
/// </remarks>
public sealed class CaseRepository : ICaseRepository
{
    private readonly FactoryShieldDbContext _dbContext;

    /// <summary>
    /// Creates a new <see cref="CaseRepository"/> bound to the supplied
    /// scoped <see cref="FactoryShieldDbContext"/>.
    /// </summary>
    /// <param name="dbContext">
    /// Scoped DbContext. Must be the same instance shared with the
    /// <c>IUnitOfWork</c> for this request so writes are committed in a
    /// single transaction.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="dbContext"/> is <c>null</c>.
    /// </exception>
    public CaseRepository(FactoryShieldDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    // ──────────────────────────────────────────────────────────────
    //  Write API (ICaseRepository contract)
    // ──────────────────────────────────────────────────────────────

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// Stages the aggregate for INSERT. EF Core's change tracker picks up the
    /// populated <see cref="Case.RmgContext"/> and <see cref="Case.BusinessImpact"/>
    /// navigations and will INSERT them in the same transaction when the
    /// surrounding <see cref="FactoryShield.Application.Common.Abstractions.Persistence.IUnitOfWork"/>
    /// is saved. Cascading is wired to <c>OnDelete(DeleteBehavior.Cascade)</c>
    /// in <c>CaseConfiguration</c>.
    /// </para>
    /// <para>
    /// Null guards are intentionally omitted beyond the
    /// <see cref="ArgumentNullException"/> on the parameter itself — validation
    /// lives in the Application layer's FluentValidation rules so the
    /// persistence layer can stay thin.
    /// </para>
    /// </remarks>
    public async Task AddAsync(Case @case, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@case);

        // Begin tracking the aggregate root. EF Core will recursively
        // track the populated RmgContext / BusinessImpact navigations.
        await _dbContext.Cases
            .AddAsync(@case, cancellationToken)
            .ConfigureAwait(false);
    }

    // ──────────────────────────────────────────────────────────────
    //  Read helpers — available to the Application layer via the same
    //  repository. They eager-load the 1:1 children (.Include) so that
    //  composing the read DTO does not require N+1 round-trips.
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Loads a <see cref="Case"/> by its surrogate primary key with the
    /// 1:1 <see cref="RmgContext"/> and <see cref="BusinessImpact"/> children
    /// eager-loaded. Returned without change-tracking — safe for read-only
    /// projection to a DTO.
    /// </summary>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="incidentId">Surrogate key of the case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The case with both children attached, or <c>null</c> when no row
    /// matches <paramref name="incidentId"/>.
    /// </returns>
    public Task<Case?> GetByIdAsync(
        Guid tenantId,
        Guid incidentId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Cases
            .AsNoTracking()
            .Include(c => c.RmgContext)
            .Include(c => c.BusinessImpact)
            .FirstOrDefaultAsync(c => c.Id == incidentId && c.TenantId == tenantId, cancellationToken);
    }

    /// <summary>
    /// Loads a <see cref="Case"/> by its 16-character
    /// <see cref="Case.ReferenceToken"/> (the reporter-visible handle used
    /// for anonymous status lookups per §9.2). Eager-loads both 1:1 children.
    /// </summary>
    /// <param name="referenceToken">
    /// The opaque token returned at submission time when
    /// <c>confidentiality.followUpAllowed = true</c>.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// The matching case with its children, or <c>null</c> when no row
    /// matches the token (or the token has been revoked by a state change).
    /// </returns>
    public Task<Case?> GetByReferenceTokenAsync(
        string referenceToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(referenceToken);

        return _dbContext.Cases
            .AsNoTracking()
            .Include(c => c.RmgContext)
            .Include(c => c.BusinessImpact)
            .FirstOrDefaultAsync(c => c.ReferenceToken == referenceToken, cancellationToken);
    }

    /// <summary>
    /// Tracked version of <see cref="GetByIdAsync"/>. Used by update paths
    /// (e.g., the initial-triage endpoint) that need to mutate the
    /// aggregate. Eager-loads both 1:1 children so the handler can
    /// upsert <see cref="RmgContext"/> / <see cref="BusinessImpact"/>
    /// without N+1 round-trips.
    /// </summary>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="incidentId">Surrogate key of the case.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A tracked <see cref="Case"/> with both children eager-loaded, or
    /// <c>null</c> when no row matches the (id, tenantId) predicate.
    /// </returns>
    public Task<Case?> GetByIdForUpdateAsync(
        Guid tenantId,
        Guid incidentId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Cases
            .Include(c => c.RmgContext)
            .Include(c => c.BusinessImpact)
            .FirstOrDefaultAsync(
                c => c.Id == incidentId && c.TenantId == tenantId,
                cancellationToken);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Stages a <see cref="CaseStateLog"/> INSERT on the shared change
    /// tracker. The actual INSERT is committed by the surrounding
    /// <c>IUnitOfWork.SaveChangesAsync</c> call so the audit emission
    /// is atomic with the case-level write that triggered it
    /// (NFR-REL-01).
    /// </remarks>
    public Task AppendStateLogAsync(
        Guid caseId,
        CaseState fromState,
        CaseState toState,
        Guid? actorId,
        string reasonCode,
        string? metadataJson,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(reasonCode);

        var entry = new CaseStateLog
        {
            Id = Guid.NewGuid(),
            CaseId = caseId,
            FromState = fromState,
            ToState = toState,
            ActorId = actorId,
            ReasonCode = reasonCode,
            ServerTimestamp = DateTime.UtcNow,
            MetadataJson = metadataJson,
        };

        _dbContext.CaseStateLogs.Add(entry);

        // No SaveChanges here — the handler calls IUnitOfWork.SaveChangesAsync
        // once at the end of the use case so the audit row is atomic with
        // the case-level write.
        return Task.CompletedTask;
    }

    /// <summary>
    /// Loads a CAPA row by its surrogate id, scoped to the caller's tenant
    /// AND the owning case. Returns <c>null</c> when not found / not visible.
    /// </summary>
    /// <param name="tenantId">Tenant (facility) partitioning key.</param>
    /// <param name="incidentId">Case id owning the CAPA.</param>
    /// <param name="capaId">Surrogate primary key of the CAPA row.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// A <see cref="CapaRow"/> projection with the minimal fields the
    /// <c>UpdateCapaStatus</c> handler needs.
    /// </returns>
    public Task<CapaRow?> GetCapaByIdAsync(
        Guid tenantId,
        Guid incidentId,
        Guid capaId,
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Set<CorrectiveAction>()
            .AsNoTracking()
            .Where(c => c.Id == capaId
                && c.CaseId == incidentId
                && _dbContext.Cases.Any(cs => cs.Id == c.CaseId && cs.TenantId == tenantId))
            .Select(c => new CapaRow
            {
                Id = c.Id,
                CaseId = c.CaseId,
                AssignedOwnerUserId = c.AssignedOwnerUserId,
                ActionStatus = c.ActionStatus,
                CompletionPercentage = c.CompletionPercentage,
                CapaSlaDueAt = c.CapaSlaDueAt,
                Version = c.Version,
            })
            .FirstOrDefaultAsync(cancellationToken);
    }

    // ──────────────────────────────────────────────────────────────
    //  Dashboard list methods — AsNoTracking paged projections for
    //  the three persona dashboards. All three are caller-scoped
    //  via the filter set; the caller identity is taken from the
    //  JWT claims and stamped into the filter, never read from a
    //  query parameter.
    // ──────────────────────────────────────────────────────────────

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <strong>Read-only path.</strong> Uses <c>AsNoTracking()</c> on
    /// the parent query; projects to the minimal
    /// <see cref="CaseSummaryRow"/> so the dashboard does not pay for
    /// the full aggregate hydration.
    /// </para>
    /// <para>
    /// <strong>Filter semantics.</strong> The query is strictly
    /// caller-scoped on <c>c.ReporterId == filter.ReporterId</c>; the
    /// tenant filter is intentionally omitted because the dashboard
    /// is per-reporter (the reporter's tenant is implicit from the
    /// JWT). When the caller passes an explicit <c>States</c> filter,
    /// it is applied as a containment check; otherwise the query
    /// returns all non-draft states (Draft is invisible by design
    /// per Monitoring &amp; Governance §2.1).
    /// </para>
    /// <para>
    /// <strong>Sort.</strong> Newest-first by <c>submittedAt</c> so the
    /// reporter sees their most recent submission at the top.
    /// </para>
    /// </remarks>
    public async Task<PagedResult<CaseSummaryRow>> GetListByReporterIdAsync(
        ReporterIncidentListFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);

        // Base query: AsNoTracking, scoped strictly by reporterId.
        IQueryable<Case> query = _dbContext.Cases
            .AsNoTracking()
            .Where(c => c.ReporterId == filter.ReporterId
                && c.State != CaseState.Draft);

        if (filter.States is { Count: > 0 })
        {
            var stateSet = filter.States.ToHashSet();
            query = query.Where(c => stateSet.Contains(c.State));
        }

        // Cheap count first so we don't materialise the page when the
        // caller asked for a page beyond the result set.
        var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);

        List<CaseSummaryRow> items;
        if (totalCount == 0)
        {
            items = new List<CaseSummaryRow>(0);
        }
        else
        {
            items = await query
                .OrderByDescending(c => c.SubmittedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(c => new CaseSummaryRow
                {
                    Id = c.Id,
                    Version = c.Version,
                    State = c.State,
                    Category = c.Category,
                    Severity = c.Severity,
                    ShortDescription = c.ShortDescription,
                    FacilityId = c.FacilityId,
                    Department = c.Department,
                    SubmittedAt = c.SubmittedAt,
                    LastUpdatedAt = c.LastUpdatedAt,
                    RoutedToLevel = c.RoutedToLevel,
                    RoutedToRole = c.RoutedToRole,
                    ClaimedBy = c.ClaimedBy,
                    ClaimedAt = c.ClaimedAt,
                    TriageSlaDueAt = c.TriageSlaDueAt,
                    AssignmentSlaDueAt = c.AssignmentSlaDueAt,
                    ResolutionSlaDueAt = c.ResolutionSlaDueAt,
                    TenantId = c.TenantId,
                    RmgContext = c.RmgContext == null ? null : new RmgContextSummary
                    {
                        BuyerName = c.RmgContext.BuyerName,
                        StyleNumber = c.RmgContext.StyleNumber,
                        SubCategory = c.RmgContext.SubCategory,
                        Department = c.RmgContext.Department,
                    },
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return new PagedResult<CaseSummaryRow>
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            Items = items,
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <strong>Read-only path.</strong> Uses <c>AsNoTracking()</c>; the
    /// 1:1 <c>RmgContext</c> is included via the projection's null check
    /// (no client-side Include needed because we project to a
    /// <see cref="CaseSummaryRow"/> directly).
    /// </para>
    /// <para>
    /// <strong>Queue scope.</strong> Cases where
    /// <c>case.routed_to_level == filter.RoutedToLevel</c> AND the case
    /// is in a non-terminal, non-draft state. The default state filter
    /// (<c>SUBMITTED, TRIAGED</c>) is applied at the handler layer
    /// (Approver epic §4.5); this repository method accepts any
    /// caller-supplied state filter.
    /// </para>
    /// <para>
    /// <strong>Sort.</strong> Honours the §4.5 sort modes — earliest
    /// SLA due first, highest severity first, or oldest first.
    /// </para>
    /// </remarks>
    public async Task<PagedResult<CaseSummaryRow>> GetReviewQueueAsync(
        ReviewQueueFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);

        // Tenant + routing-level scope. The caller cannot widen the
        // queue beyond their own approval band — the JWT-derived
        // RoutedToLevel is the hard gate.
        IQueryable<Case> query = _dbContext.Cases
            .AsNoTracking()
            .Where(c => c.TenantId == filter.TenantId
                && c.RoutedToLevel == filter.RoutedToLevel
                && c.State != CaseState.Draft);

        if (filter.States is { Count: > 0 })
        {
            var stateSet = filter.States.ToHashSet();
            query = query.Where(c => stateSet.Contains(c.State));
        }

        if (filter.Severities is { Count: > 0 })
        {
            var severitySet = filter.Severities.ToHashSet();
            query = query.Where(c => severitySet.Contains(c.Severity));
        }

        // Apply sort BEFORE projecting so the server pushes the
        // ordering down to the database (avoids materialising the
        // full result set in memory).
        query = filter.Sort switch
        {
            ReviewQueueSort.SeverityDesc => query
                .OrderByDescending(c => c.Severity)
                .ThenBy(c => c.TriageSlaDueAt ?? DateTime.MaxValue),
            ReviewQueueSort.AgeDesc => query
                .OrderBy(c => c.SubmittedAt)
                .ThenBy(c => c.TriageSlaDueAt ?? DateTime.MaxValue),
            _ => query
                .OrderBy(c => c.TriageSlaDueAt ?? DateTime.MaxValue)
                .ThenByDescending(c => c.Severity),
        };

        var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);

        List<CaseSummaryRow> items;
        if (totalCount == 0)
        {
            items = new List<CaseSummaryRow>(0);
        }
        else
        {
            items = await query
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(c => new CaseSummaryRow
                {
                    Id = c.Id,
                    Version = c.Version,
                    State = c.State,
                    Category = c.Category,
                    Severity = c.Severity,
                    ShortDescription = c.ShortDescription,
                    FacilityId = c.FacilityId,
                    Department = c.Department,
                    SubmittedAt = c.SubmittedAt,
                    LastUpdatedAt = c.LastUpdatedAt,
                    RoutedToLevel = c.RoutedToLevel,
                    RoutedToRole = c.RoutedToRole,
                    ClaimedBy = c.ClaimedBy,
                    ClaimedAt = c.ClaimedAt,
                    TriageSlaDueAt = c.TriageSlaDueAt,
                    AssignmentSlaDueAt = c.AssignmentSlaDueAt,
                    ResolutionSlaDueAt = c.ResolutionSlaDueAt,
                    TenantId = c.TenantId,
                    RmgContext = c.RmgContext == null ? null : new RmgContextSummary
                    {
                        BuyerName = c.RmgContext.BuyerName,
                        StyleNumber = c.RmgContext.StyleNumber,
                        SubCategory = c.RmgContext.SubCategory,
                        Department = c.RmgContext.Department,
                    },
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return new PagedResult<CaseSummaryRow>
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            Items = items,
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <strong>Read-only path.</strong> Uses <c>AsNoTracking()</c>; the
    /// resolver-of-record signal lives on
    /// <c>corrective_action.assigned_owner_user_id</c> (Monitoring &amp;
    /// Governance §2.4 / §4.5), so the query joins through the CAPA
    /// table to find cases where the calling user owns at least one
    /// CAPA.
    /// </para>
    /// <para>
    /// <strong>Tenant gate.</strong> <c>cases.tenant_id</c> filter is
    /// required — callers must not see cases from a different tenant
    /// even if a CAPA owner id happens to collide.
    /// </para>
    /// <para>
    /// <strong>Distinct.</strong> A case with multiple CAPAs owned by
    /// the same resolver should appear once in the dashboard list.
    /// </para>
    /// <para>
    /// <strong>Sort.</strong> Newest-first by <c>last_updated_at</c> so
    /// the resolver sees the case they last touched at the top.
    /// </para>
    /// </remarks>
    public async Task<PagedResult<CaseSummaryRow>> GetAssignedListAsync(
        AssignedIncidentListFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);

        // Join through the CAPA table to find cases where the calling
        // user is the named owner of at least one CAPA. Distinct to
        // dedupe cases with multiple CAPAs owned by the same resolver.
        IQueryable<Case> query = _dbContext.Cases
            .AsNoTracking()
            .Where(c => c.TenantId == filter.TenantId
                && _dbContext.Set<CorrectiveAction>().Any(
                    ca => ca.CaseId == c.Id && ca.AssignedOwnerUserId == filter.ResolverId));

        if (filter.States is { Count: > 0 })
        {
            var stateSet = filter.States.ToHashSet();
            query = query.Where(c => stateSet.Contains(c.State));
        }

        // Count first (cheap) so we don't materialise the page when
        // the caller asked for a page beyond the result set.
        var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);

        List<CaseSummaryRow> items;
        if (totalCount == 0)
        {
            items = new List<CaseSummaryRow>(0);
        }
        else
        {
            items = await query
                .OrderByDescending(c => c.LastUpdatedAt)
                .ThenByDescending(c => c.SubmittedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(c => new CaseSummaryRow
                {
                    Id = c.Id,
                    Version = c.Version,
                    State = c.State,
                    Category = c.Category,
                    Severity = c.Severity,
                    ShortDescription = c.ShortDescription,
                    FacilityId = c.FacilityId,
                    Department = c.Department,
                    SubmittedAt = c.SubmittedAt,
                    LastUpdatedAt = c.LastUpdatedAt,
                    RoutedToLevel = c.RoutedToLevel,
                    RoutedToRole = c.RoutedToRole,
                    ClaimedBy = c.ClaimedBy,
                    ClaimedAt = c.ClaimedAt,
                    TriageSlaDueAt = c.TriageSlaDueAt,
                    AssignmentSlaDueAt = c.AssignmentSlaDueAt,
                    ResolutionSlaDueAt = c.ResolutionSlaDueAt,
                    TenantId = c.TenantId,
                    RmgContext = c.RmgContext == null ? null : new RmgContextSummary
                    {
                        BuyerName = c.RmgContext.BuyerName,
                        StyleNumber = c.RmgContext.StyleNumber,
                        SubCategory = c.RmgContext.SubCategory,
                        Department = c.RmgContext.Department,
                    },
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return new PagedResult<CaseSummaryRow>
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            Items = items,
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Monitoring read methods — Compliance Dashboard (§10.4) and
    //  AI Summary (§9.8). All read paths use AsNoTracking() and are
    //  strictly tenant-scoped.
    // ──────────────────────────────────────────────────────────────

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <strong>Overdue definition (Monitoring §4.5 / §7.3).</strong>
    /// A CAPA is overdue when <c>capa_sla_due_at &lt; now</c> AND its
    /// <see cref="CorrectiveAction.ActionStatus"/> is in an
    /// <em>open</em> state — that is, anything other than
    /// <see cref="CapaActionStatus.Completed"/>,
    /// <see cref="CapaActionStatus.Cancelled"/>, or
    /// <see cref="CapaActionStatus.Verified"/>. The
    /// <see cref="CapaActionStatus.Overdue"/> value is engine-set by
    /// the SLA worker after the breach, so it is also kept.
    /// </para>
    /// <para>
    /// <strong>Tenant gate.</strong> <c>cases.tenant_id</c> is the
    /// hard partition; CAPA ownership signals (<c>assigned_owner_user_id</c>)
    /// cannot widen visibility.
    /// </para>
    /// <para>
    /// <strong>Sort.</strong> Most-overdue first
    /// (<c>capa_sla_due_at ASC</c>) — the Compliance Officer needs to
    /// see the longest-breached CAPA at the top.
    /// </para>
    /// </remarks>
    public async Task<PagedResult<OverdueCapaRow>> GetOverdueCapasAsync(
        MonitoringListFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);

        // Open-state CAPAs that are still in flight. "Overdue" is a
        // property of (CAPA, time) — Completed/Cancelled/Verified
        // CAPAs are excluded even if capa_sla_due_at is in the past,
        // because the breach has been remediated / closed-out.
        var openStatuses = new[]
        {
            CapaActionStatus.Open,
            CapaActionStatus.InProgress,
            CapaActionStatus.Blocked,
            CapaActionStatus.Overdue,
        };

        var now = DateTime.UtcNow;

        var query = _dbContext.Set<CorrectiveAction>()
            .AsNoTracking()
            .Where(c => openStatuses.Contains(c.ActionStatus)
                && c.CapaSlaDueAt < now
                && _dbContext.Cases.Any(cs => cs.Id == c.CaseId && cs.TenantId == filter.TenantId));

        var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);

        List<OverdueCapaRow> items;
        if (totalCount == 0)
        {
            items = new List<OverdueCapaRow>(0);
        }
        else
        {
            items = await query
                .OrderBy(c => c.CapaSlaDueAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Join(
                    _dbContext.Cases.AsNoTracking(),
                    capa => capa.CaseId,
                    cs => cs.Id,
                    (capa, cs) => new OverdueCapaRow
                    {
                        CapaId = capa.Id,
                        CaseId = capa.CaseId,
                        CaseShortDescription = cs.ShortDescription,
                        CaseSeverity = cs.Severity,
                        CaseState = cs.State,
                        CapaActionTitle = capa.ActionTitle,
                        CapaPriority = capa.Priority,
                        ActionStatus = capa.ActionStatus,
                        AssignedOwnerUserId = capa.AssignedOwnerUserId,
                        AssignedOwnerDisplayName = capa.AssignedOwnerDisplayName,
                        CapaSlaDueAt = capa.CapaSlaDueAt,
                        OverdueHours = (now - capa.CapaSlaDueAt).TotalHours,
                        TenantId = cs.TenantId,
                    })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return new PagedResult<OverdueCapaRow>
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            Items = items,
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <strong>Repeat-Failure definition (Monitoring §2.3 GrillMe).</strong>
    /// A case is flagged as a Repeat-Failure CAPA when the count of
    /// <see cref="ApprovalEvent"/> rows with
    /// <c>action IN (REJECT, REQUEST_CHANGES)</c> at
    /// <see cref="ApprovalStage.CapaVerification"/> on the owning case
    /// exceeds 2. The widget returns the cases where the threshold is
    /// tripped, the latest CAPA id (if any), and the most-recent
    /// verification-stage rejection timestamp.
    /// </para>
    /// <para>
    /// <strong>Tenant gate.</strong> Same as
    /// <see cref="GetOverdueCapasAsync"/> — CAPA ownership signals
    /// cannot widen visibility.
    /// </para>
    /// </remarks>
    public async Task<PagedResult<RepeatFailureCapaRow>> GetRepeatFailureCapasAsync(
        MonitoringListFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);

        var rejectActions = new[]
        {
            ApprovalAction.Reject,
            ApprovalAction.RequestChanges,
        };

        // Build the per-case rejection-count projection first; the
        // tenant filter is applied on the case side (the ApprovalEvent
        // table does not carry tenant_id).
        var rejectionCounts = _dbContext.ApprovalEvents
            .AsNoTracking()
            .Where(a => a.ApprovalStage == ApprovalStage.CapaVerification
                && rejectActions.Contains(a.Action)
                && _dbContext.Cases.Any(cs => cs.Id == a.CaseId && cs.TenantId == filter.TenantId))
            .GroupBy(a => a.CaseId)
            .Select(g => new
            {
                CaseId = g.Key,
                RejectionCount = g.Count(),
                LastRejectionAt = g.Max(x => (DateTime?)x.ServerTimestamp),
            });

        // Threshold: more than 2 verification-stage rejections per case.
        var query = _dbContext.Cases
            .AsNoTracking()
            .Where(c => c.TenantId == filter.TenantId
                && rejectionCounts.Any(rc => rc.CaseId == c.Id && rc.RejectionCount > 2));

        var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);

        List<RepeatFailureCapaRow> items;
        if (totalCount == 0)
        {
            items = new List<RepeatFailureCapaRow>(0);
        }
        else
        {
            // Subquery: the most recent CAPA on each case (if any).
            var latestCapa = _dbContext.Set<CorrectiveAction>()
                .AsNoTracking()
                .Where(ca => _dbContext.Cases.Any(cs => cs.Id == ca.CaseId && cs.TenantId == filter.TenantId))
                .GroupBy(ca => ca.CaseId)
                .Select(g => new
                {
                    CaseId = g.Key,
                    CapaId = g.OrderByDescending(x => x.CreatedAt).Select(x => (Guid?)x.Id).FirstOrDefault(),
                    CapaTitle = g.OrderByDescending(x => x.CreatedAt).Select(x => x.ActionTitle).FirstOrDefault(),
                });

            items = await query
                .OrderByDescending(c => c.LastUpdatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(c => new RepeatFailureCapaRow
                {
                    CaseId = c.Id,
                    CaseShortDescription = c.ShortDescription,
                    CaseSeverity = c.Severity,
                    CaseState = c.State,
                    LatestCapaId = latestCapa.Where(l => l.CaseId == c.Id).Select(l => l.CapaId).FirstOrDefault(),
                    LatestCapaActionTitle = latestCapa.Where(l => l.CaseId == c.Id).Select(l => l.CapaTitle).FirstOrDefault(),
                    RejectionCount = rejectionCounts
                        .Where(rc => rc.CaseId == c.Id)
                        .Select(rc => rc.RejectionCount)
                        .FirstOrDefault(),
                    LastRejectionAt = rejectionCounts
                        .Where(rc => rc.CaseId == c.Id)
                        .Select(rc => rc.LastRejectionAt)
                        .FirstOrDefault(),
                    TenantId = c.TenantId,
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return new PagedResult<RepeatFailureCapaRow>
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            Items = items,
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <strong>Detection (Monitoring §7.3).</strong> Financial
    /// Escalation rows are sourced from
    /// <see cref="EscalationEvent"/> rows with
    /// <c>rule_id = "E-8"</c> (wire form —
    /// <see cref="EscalationRuleWireNames.E8"/>). The query joins
    /// through <c>cases</c> for the tenant gate and
    /// <c>business_impact</c> for the loss-at-fire estimate.
    /// </para>
    /// <para>
    /// <strong>Tenant gate.</strong> The
    /// <c>escalation_event</c> table does not carry
    /// <c>tenant_id</c>; the case-side join enforces it.
    /// </para>
    /// <para>
    /// <strong>Sort.</strong> Newest-first by <c>fired_at</c> so the
    /// Compliance Officer sees the most recent escalation at the
    /// top.
    /// </para>
    /// </remarks>
    public async Task<PagedResult<FinancialEscalationRow>> GetFinancialEscalationsAsync(
        MonitoringListFilter filter,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var page = Math.Max(1, filter.Page);
        var pageSize = Math.Clamp(filter.PageSize, 1, 200);

        // Latest E-8 event per case — multiple firings (after auto-resolve
        // and re-trigger) collapse to one row per case in the widget.
        var latestEventPerCase = _dbContext.EscalationEvents
            .AsNoTracking()
            .Where(e => e.RuleId == EscalationRuleWireNames.E8
                && _dbContext.Cases.Any(cs => cs.Id == e.CaseId && cs.TenantId == filter.TenantId))
            .GroupBy(e => e.CaseId)
            .Select(g => new
            {
                CaseId = g.Key,
                EventId = g.OrderByDescending(x => x.FiredAt).Select(x => x.Id).First(),
                FiredAt = g.Max(x => (DateTime?)x.FiredAt),
                NotifiedUserIds = g.OrderByDescending(x => x.FiredAt).Select(x => x.NotifiedUserIds).First(),
            });

        var query = _dbContext.Cases
            .AsNoTracking()
            .Where(c => c.TenantId == filter.TenantId
                && latestEventPerCase.Any(le => le.CaseId == c.Id));

        var totalCount = await query.CountAsync(cancellationToken).ConfigureAwait(false);

        List<FinancialEscalationRow> items;
        if (totalCount == 0)
        {
            items = new List<FinancialEscalationRow>(0);
        }
        else
        {
            // Pull estimated_loss_usd from the most recent business_impact
            // snapshot at or before the fire timestamp.
            items = await query
                .OrderByDescending(c => latestEventPerCase.Where(le => le.CaseId == c.Id).Select(le => le.FiredAt).FirstOrDefault())
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(c => new FinancialEscalationRow
                {
                    CaseId = c.Id,
                    CaseShortDescription = c.ShortDescription,
                    CaseSeverity = c.Severity,
                    CaseState = c.State,
                    EscalationEventId = latestEventPerCase.Where(le => le.CaseId == c.Id).Select(le => le.EventId).First(),
                    FiredAt = latestEventPerCase.Where(le => le.CaseId == c.Id).Select(le => le.FiredAt!.Value).First(),
                    EstimatedLossUsd = _dbContext.BusinessImpacts
                        .Where(b => b.CaseId == c.Id)
                        .OrderByDescending(b => b.Id)
                        .Select(b => (decimal?)b.EstimatedLossUsd)
                        .FirstOrDefault(),
                    NotifiedUserIds = latestEventPerCase.Where(le => le.CaseId == c.Id).Select(le => (IReadOnlyList<Guid>)le.NotifiedUserIds).First(),
                    TenantId = c.TenantId,
                })
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        return new PagedResult<FinancialEscalationRow>
        {
            Page = page,
            PageSize = pageSize,
            TotalCount = totalCount,
            Items = items,
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// Three independent counts, executed in a single round-trip via
    /// parallel <c>Task.WhenAll</c>. Each count is tenant-scoped
    /// through its respective join. The
    /// <see cref="ComplianceDashboardCounts.SnapshotAt"/> stamp is set
    /// server-side so the UI can show a "snapshot taken at" badge
    /// (Compliance Dashboard §10.4).
    /// </remarks>
    public async Task<ComplianceDashboardCounts> GetComplianceCountsAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;

        var openStatuses = new[]
        {
            CapaActionStatus.Open,
            CapaActionStatus.InProgress,
            CapaActionStatus.Blocked,
            CapaActionStatus.Overdue,
        };

        var rejectActions = new[]
        {
            ApprovalAction.Reject,
            ApprovalAction.RequestChanges,
        };

        // Three independent count queries run in parallel.
        var overdueTask = _dbContext.Set<CorrectiveAction>()
            .AsNoTracking()
            .Where(c => openStatuses.Contains(c.ActionStatus)
                && c.CapaSlaDueAt < now
                && _dbContext.Cases.Any(cs => cs.Id == c.CaseId && cs.TenantId == tenantId))
            .CountAsync(cancellationToken);

        var repeatFailureTask = _dbContext.Cases
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId
                && _dbContext.ApprovalEvents.Count(a =>
                    a.CaseId == c.Id
                    && a.ApprovalStage == ApprovalStage.CapaVerification
                    && rejectActions.Contains(a.Action)) > 2)
            .CountAsync(cancellationToken);

        var financialTask = _dbContext.EscalationEvents
            .AsNoTracking()
            .Where(e => e.RuleId == EscalationRuleWireNames.E8
                && _dbContext.Cases.Any(cs => cs.Id == e.CaseId && cs.TenantId == tenantId))
            .Select(e => e.CaseId)
            .Distinct()
            .CountAsync(cancellationToken);

        await Task.WhenAll(overdueTask, repeatFailureTask, financialTask).ConfigureAwait(false);

        return new ComplianceDashboardCounts
        {
            OverdueCapaCount = await overdueTask.ConfigureAwait(false),
            RepeatFailureCapaCount = await repeatFailureTask.ConfigureAwait(false),
            FinancialEscalationCount = await financialTask.ConfigureAwait(false),
            TenantId = tenantId,
            SnapshotAt = now,
        };
    }

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <strong>Phase 1 stub.</strong> The <c>ai_output</c> and
    /// <c>ai_feedback</c> tables are not part of the Phase 1
    /// schema; the AI Summary widget reads its content from those
    /// tables when the §9.8 migration lands. Until then, this
    /// method returns a pair of <c>null</c> rows so the API layer
    /// can surface a stable, contract-faithful 404 — the handler
    /// decides what to render for "no AI outputs yet".
    /// </para>
    /// <para>
    /// The tenant gate is enforced even on the empty result so a
    /// caller from tenant A cannot read tenant B's AI summary by
    /// guessing a case id.
    /// </para>
    /// </remarks>
    public async Task<AiSummaryPair?> GetAiSummaryAsync(
        Guid tenantId,
        Guid incidentId,
        CancellationToken cancellationToken = default)
    {
        // Tenant + case existence gate. Returns null when the case
        // is not found OR not visible to the caller's tenant
        // (information-hiding per api-contracts §1.3.1).
        var caseExists = await _dbContext.Cases
            .AsNoTracking()
            .AnyAsync(c => c.Id == incidentId && c.TenantId == tenantId, cancellationToken)
            .ConfigureAwait(false);

        if (!caseExists)
        {
            return null;
        }

        // Phase 1: no ai_output / ai_feedback tables exist yet.
        // The endpoint renders a 404 ("no AI summary available for
        // this case yet") through the API layer's null handling.
        return new AiSummaryPair
        {
            LatestAiOutput = null,
            LatestAiFeedback = null,
            TenantId = tenantId,
        };
    }

    // ──────────────────────────────────────────────────────────────
    //  Dashboard analytics — executive Overview dashboard
    //  (Monitoring & Governance Spec §10.1 / §10.4).
    // ──────────────────────────────────────────────────────────────

    /// <inheritdoc />
    /// <remarks>
    /// <para>
    /// <strong>Single tenant-scoped read.</strong> All six
    /// aggregations are constrained by
    /// <c>c.TenantId == tenantId</c> at the IQueryable level so
    /// EF Core pushes the filter down to the database.
    /// </para>
    /// <para>
    /// <strong>Parallel fan-out.</strong> The five independent
    /// aggregations (counts by state, counts by severity,
    /// incidents-today count, department group-by, recent list)
    /// run in parallel via <c>Task.WhenAll</c>. Each is its own
    /// query so the database can parallelise them — there is no
    /// transactional dependency between the counts and the list.
    /// </para>
    /// <para>
    /// <strong>Empty-database posture.</strong> When the tenant has
    /// no cases, every count returns 0 and the recent list is empty.
    /// The dashboard UI renders the zero-state gracefully — the
    /// KPI tiles show "0" and the donut chart shows zero-length
    /// slices — without any special-case branching.
    /// </para>
    /// <para>
    /// <strong>Incident Trend padding.</strong> The Trend query
    /// returns EXACTLY six data points (current month + 5 prior).
    /// Months with zero submissions are emitted as
    /// <c>{ Month: "Jul", Count: 0 }</c> rather than dropped, so
    /// the React SVG always has six points to plot. Without this
    /// padding, a brand-new tenant (or a tenant whose incidents all
    /// landed in the current month) would cause the SVG line chart
    /// to render empty / break the smooth curve.
    /// </para>
    /// </remarks>
    public async Task<DashboardAnalyticsRow> GetDashboardAnalyticsAsync(
        Guid tenantId,
        int recentLimit,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var todayStart = now.Date; // UTC midnight today.

        // ────────────────────────────────────────────────────────────
        //  Lifecycle-state buckets — drive the Open / InProgress KPI
        //  tiles. Submitted + Triaged are pre-work; Assigned through
        //  Verification are active-work. Resolved / Closed / Rejected
        //  / Withdrawn are terminal and excluded from both buckets.
        // ────────────────────────────────────────────────────────────
        var openStates = new[]
        {
            CaseState.Submitted,
            CaseState.Triaged,
        };
        var inProgressStates = new[]
        {
            CaseState.Assigned,
            CaseState.InProgress,
            CaseState.PendingEvidence,
            CaseState.Investigation,
            CaseState.RcaReview,
            CaseState.CapaExecution,
            CaseState.Verification,
        };

        // ────────────────────────────────────────────────────────────
        //  Build the 6-month window for the trend query — oldest
        //  first. TrendWindowStartUtc is the first instant of month
        //  M-5; we then group by year/month and left-join into the
        //  six-month skeleton so empty months come back as Count=0
        //  instead of disappearing from the result set.
        // ────────────────────────────────────────────────────────────
        const int TrendMonths = 6;
        var trendWindowStart = new DateTime(
            now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-(TrendMonths - 1));

        // Tenant-scoped base query — every aggregation shares this
        // IQueryable so the same predicate is reused across the
        // parallel fan-out.
        IQueryable<Case> baseQuery = _dbContext.Cases
            .AsNoTracking()
            .Where(c => c.TenantId == tenantId);

        // ────────────────────────────────────────────────────────────
        //  Five parallel reads. Each one is a single COUNT or SELECT
        //  statement at the DB layer.
        // ────────────────────────────────────────────────────────────
        var totalTask = baseQuery.CountAsync(cancellationToken);
        var openTask = baseQuery.CountAsync(c => openStates.Contains(c.State), cancellationToken);
        var inProgressTask = baseQuery.CountAsync(c => inProgressStates.Contains(c.State), cancellationToken);
        var lowTask = baseQuery.CountAsync(c => c.Severity == Severity.Low, cancellationToken);
        var mediumTask = baseQuery.CountAsync(c => c.Severity == Severity.Medium, cancellationToken);
        var highTask = baseQuery.CountAsync(c => c.Severity == Severity.High, cancellationToken);
        var todayTask = baseQuery.CountAsync(c => c.SubmittedAt >= todayStart, cancellationToken);

        // Department group-by — driven by EF Core's GroupBy translation.
        var departmentTask = baseQuery
            .GroupBy(c => c.Department)
            .Select(g => new DashboardDepartmentCountRow
            {
                Department = g.Key,
                Count = g.Count(),
            })
            .ToListAsync(cancellationToken);

        // Recent incidents — newest first, capped at recentLimit.
        var recentTask = baseQuery
            .OrderByDescending(c => c.SubmittedAt)
            .Take(recentLimit)
            .Select(c => new DashboardRecentIncidentRow
            {
                Id = c.Id,
                ShortDescription = c.ShortDescription,
                State = c.State,
                Severity = c.Severity,
                Department = c.Department,
                SubmittedAt = c.SubmittedAt,
            })
            .ToListAsync(cancellationToken);

        // Incident Trend — per-month counts for the last 6 months,
        // scoped to the same tenant window. Done in C# (not EF
        // GroupBy) because PostgreSQL DATE_TRUNC translation against
        // DateTime is provider-version-sensitive and we want a
        // deterministic shape that always pads to 6 points.
        var trendRawTask = baseQuery
            .Where(c => c.SubmittedAt >= trendWindowStart)
            .Select(c => c.SubmittedAt)
            .ToListAsync(cancellationToken);

        await Task.WhenAll(
                totalTask, openTask, inProgressTask,
                lowTask, mediumTask, highTask, todayTask,
                departmentTask, recentTask, trendRawTask)
            .ConfigureAwait(false);

        // ────────────────────────────────────────────────────────────
        //  Trend bucketing — always returns 6 points (oldest-first).
        //  Months with zero submissions are emitted as Count=0 so
        //  the React SVG never receives fewer than six points.
        // ────────────────────────────────────────────────────────────
        var trendPoints = BuildIncidentTrend(trendRawTask.Result, trendWindowStart, TrendMonths);

        return new DashboardAnalyticsRow
        {
            TotalIncidents = await totalTask.ConfigureAwait(false),
            OpenIncidents = await openTask.ConfigureAwait(false),
            InProgressIncidents = await inProgressTask.ConfigureAwait(false),
            SeverityLowCount = await lowTask.ConfigureAwait(false),
            SeverityMediumCount = await mediumTask.ConfigureAwait(false),
            SeverityHighCount = await highTask.ConfigureAwait(false),
            IncidentsToday = await todayTask.ConfigureAwait(false),
            DepartmentCounts = await departmentTask.ConfigureAwait(false),
            RecentIncidents = await recentTask.ConfigureAwait(false),
            IncidentTrend = trendPoints,
            TenantId = tenantId,
            SnapshotAt = now,
        };
    }

    /// <summary>
    /// Bucket the supplied submit-timestamps into per-month counts
    /// across exactly <paramref name="monthCount"/> months starting
    /// at <paramref name="windowStart"/> (inclusive, UTC). The result
    /// is always <paramref name="monthCount"/> entries long, oldest
    /// first; months with zero submissions are returned with
    /// <c>Count = 0</c> so the React SVG never sees a sparse array.
    /// </summary>
    private static IReadOnlyList<DashboardIncidentTrendPoint> BuildIncidentTrend(
        IReadOnlyCollection<DateTime> submittedAtValues,
        DateTime windowStart,
        int monthCount)
    {
        var labels = new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun",
                             "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };

        var buckets = new int[monthCount];

        foreach (var submittedAt in submittedAtValues)
        {
            // Normalise the inbound timestamp to UTC so the bucket
            // index is timezone-stable. The Case entity is stored as
            // UTC at rest but the in-memory shape is DateTime, so we
            // belt-and-braces normalise here.
            var utc = submittedAt.Kind switch
            {
                DateTimeKind.Utc => submittedAt,
                DateTimeKind.Local => submittedAt.ToUniversalTime(),
                _ => DateTime.SpecifyKind(submittedAt, DateTimeKind.Utc),
            };

            // Skip rows that landed before the 6-month window — the
            // SQL predicate above already filters them, but a future
            // caller could pass a wider pre-filter.
            if (utc < windowStart) continue;

            var monthsSinceStart =
                (utc.Year - windowStart.Year) * 12 + (utc.Month - windowStart.Month);
            if ((uint)monthsSinceStart >= (uint)monthCount) continue;

            buckets[monthsSinceStart]++;
        }

        var points = new DashboardIncidentTrendPoint[monthCount];
        for (var i = 0; i < monthCount; i++)
        {
            var monthStart = windowStart.AddMonths(i);
            points[i] = new DashboardIncidentTrendPoint
            {
                Month = labels[monthStart.Month - 1],
                Count = buckets[i],
                MonthStartUtc = monthStart,
            };
        }

        return points;
    }
}