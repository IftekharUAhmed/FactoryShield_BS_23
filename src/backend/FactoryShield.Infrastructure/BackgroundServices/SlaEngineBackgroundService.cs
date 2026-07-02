using FactoryShield.Domain.Entities;
using FactoryShield.Domain.Enums;
using FactoryShield.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FactoryShield.Infrastructure.BackgroundServices;

/// <summary>
/// Long-running <see cref="BackgroundService"/> that scans the
/// <c>cases</c> and <c>corrective_actions</c> tables for SLA breaches
/// and fires the canonical <see cref="EscalationEvent"/> rows used by
/// every E-1…E-9 rule (Monitoring &amp; Governance Spec §7.3).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Why an <see cref="IHostedService"/>?</strong>
/// Approver Epic 2 §US-8 and the Compliance Dashboard widget #1 both
/// require that breaches are detected *asynchronously* — the per-handler
/// SLA check is too late (the case is already past due when the user
/// next touches it). The hosted service runs on a fixed cadence,
/// observes the global state, and writes one
/// <see cref="EscalationEvent"/> per rule-fire per case.
/// </para>
/// <para>
/// <strong>Rules implemented (Monitoring §7.3).</strong>
/// </para>
/// <list type="bullet">
///   <item>
///     <term>E-9 — CAPA Overdue</term>
///     <description>Fires when a CAPA's
///     <see cref="CorrectiveAction.CapaSlaDueAt"/> is in the past AND its
///     <see cref="CorrectiveAction.ActionStatus"/> is still in an open
///     state (<c>Open</c>, <c>InProgress</c>, <c>Blocked</c>) — i.e.,
///     the CAPA breach has not been remediated. Also flips the CAPA
///     to <see cref="CapaActionStatus.Overdue"/> so dashboards can
///     surface it. De-dupe: rule E-9 fires once per CAPA breach; the
///     hosted service excludes <see cref="CapaActionStatus.Overdue"/>
///     from the breach query, so the same CAPA is never re-fired once
///     flipped.</description>
///   </item>
///   <item>
///     <term>E-1 — Submitted Timer Breach (Triage Clock)</term>
///     <description>Fires when a case is in
///     <see cref="CaseState.Submitted"/> past its
///     <see cref="Case.TriageSlaDueAt"/>. De-dupe: existing E-1
///     <see cref="EscalationEvent"/> row blocks re-fire.</description>
///   </item>
///   <item>
///     <term>E-2 — L1 Unassigned (Assignment Clock)</term>
///     <description>Fires when a case is in
///     <see cref="CaseState.Triaged"/> past its
///     <see cref="Case.AssignmentSlaDueAt"/> AND has not been claimed
///     by any approver. De-dupe: existing E-2
///     <see cref="EscalationEvent"/> row blocks re-fire.</description>
///   </item>
///   <item>
///     <term>Resolution Clock breach</term>
///     <description>Fires when a case is in any non-terminal state past
///     its <see cref="Case.ResolutionSlaDueAt"/>. Logged with
///     <c>rule_id = "RESOLUTION_BREACH"</c> (engine-internal rule
///     name — wire form aligned with the canonical "E-*"
///     vocabulary). De-dupe: existing
///     <see cref="EscalationEvent"/> row with the same
///     <c>rule_id</c> on the same case in the same calendar window
///     blocks re-fire.</description>
///   </item>
/// </list>
/// <para>
/// <strong>Scope.</strong> The service is tenant-agnostic at the
/// process level — it scans every tenant in the database so the
/// single-process deployment is sufficient for v1. Future
/// multi-region deployments can shard the scan per tenant via
/// configuration; the de-dupe model is per-(tenant, case, rule) so
/// shard fan-out is safe.
/// </para>
/// <para>
/// <strong>Cadence.</strong> The default tick is 60 seconds — E-2
/// (L1 page-out) requires sub-minute latency in production. The
/// cadence is configurable via
/// <see cref="SlaEngineOptions.TickInterval"/> so dev / test runs can
/// slow it down without recompiling.
/// </para>
/// <para>
/// <strong>Failure containment.</strong> A failure in one tick
/// (e.g. transient DB error) does NOT crash the service — the
/// exception is logged and the next tick fires after
/// <see cref="SlaEngineOptions.TickInterval"/>. This is the canonical
/// hosted-service fault-tolerance pattern; the SLA engine must run
/// for the lifetime of the process, not stop on the first transient.
/// </para>
/// <para>
/// <strong>Service scope.</strong> Each tick resolves a fresh
/// <see cref="IServiceScope"/> and creates a short-lived
/// <see cref="FactoryShieldDbContext"/>. The hosted service itself
/// is registered as a singleton, so it MUST NOT hold a reference to
/// the scoped DbContext — that would cause cross-thread use of the
/// same change tracker and silent data corruption.
/// </para>
/// </remarks>
public sealed class SlaEngineBackgroundService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<SlaEngineBackgroundService> _logger;
    private readonly IOptionsMonitor<SlaEngineOptions> _options;

    /// <summary>
    /// Creates a new <see cref="SlaEngineBackgroundService"/>.
    /// </summary>
    /// <param name="serviceProvider">
    /// Root DI container — used to create a fresh DI scope per tick
    /// so the scoped <see cref="FactoryShieldDbContext"/> is owned
    /// by exactly one tick at a time.
    /// </param>
    /// <param name="logger">Logger for tick-level diagnostics.</param>
    /// <param name="options">
    /// Live options monitor — picked up at every tick so a config
    /// reload changes the cadence without restarting the process.
    /// </param>
    public SlaEngineBackgroundService(
        IServiceProvider serviceProvider,
        ILogger<SlaEngineBackgroundService> logger,
        IOptionsMonitor<SlaEngineOptions> options)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <inheritdoc />
    /// <remarks>
    /// The ExecuteAsync loop yields a delay between ticks so the
    /// hosted service does not busy-spin. On the very first tick the
    /// engine waits a short warm-up period so the host has finished
    /// starting up before the SLA scan races with health checks /
    /// migrations.
    /// </remarks>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "SLA Engine Background Service starting (tick = {TickSeconds}s).",
            _options.CurrentValue.TickInterval.TotalSeconds);

        // Warm-up — let the host settle, then enter the steady-state
        // tick loop. Using a delay keeps the cancellation token
        // cooperative — `stoppingToken` cancels the delay if the
        // host is shutting down.
        try
        {
            await Task.Delay(_options.CurrentValue.InitialDelay, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ExecuteTickAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Log the failure but DO NOT exit the loop. The SLA
                // engine is a critical background process — a single
                // transient DB failure must not stop the engine.
                _logger.LogError(
                    ex,
                    "SLA engine tick failed; will retry on the next interval.");
            }

            try
            {
                await Task.Delay(_options.CurrentValue.TickInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }

        _logger.LogInformation("SLA Engine Background Service stopping.");
    }

    /// <summary>
    /// Executes a single scan + fire tick. Resolves a fresh DI
    /// scope so the <see cref="FactoryShieldDbContext"/> is
    /// disposed at the end of the tick.
    /// </summary>
    private async Task ExecuteTickAsync(CancellationToken stoppingToken)
    {
        using var scope = _serviceProvider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FactoryShieldDbContext>();

        var firedCount = 0;

        firedCount += await FireCapaOverdueAsync(dbContext, stoppingToken).ConfigureAwait(false);
        firedCount += await FireSubmittedBreachAsync(dbContext, stoppingToken).ConfigureAwait(false);
        firedCount += await FireL1UnassignedAsync(dbContext, stoppingToken).ConfigureAwait(false);
        firedCount += await FireResolutionBreachAsync(dbContext, stoppingToken).ConfigureAwait(false);

        if (firedCount > 0)
        {
            _logger.LogInformation(
                "SLA engine tick fired {FiredCount} escalation event(s).", firedCount);
        }
    }

    /// <summary>
    /// E-9 — CAPA Overdue. Iterates the open CAPA set whose SLA
    /// due timestamp is in the past, fires E-9 once per CAPA, and
    /// flips the CAPA to <see cref="CapaActionStatus.Overdue"/> so
    /// dashboards can surface the breached state without a
    /// re-computation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Dedupe.</strong> The breach query excludes
    /// <see cref="CapaActionStatus.Overdue"/> CAPAs, so a CAPA that
    /// was already flipped is never re-processed. Once a CAPA is
    /// moved to <see cref="CapaActionStatus.Completed"/>,
    /// <see cref="CapaActionStatus.Cancelled"/>, or
    /// <see cref="CapaActionStatus.Verified"/>, the breach auto-resolves
    /// (no further E-9 fires).
    /// </para>
    /// </remarks>
    private async Task<int> FireCapaOverdueAsync(
        FactoryShieldDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        // Open-state CAPAs whose CAPA_SLA is past, EXCLUDING those
        // already flipped to Overdue — the state flip itself is the
        // dedupe signal.
        var openStatuses = new[]
        {
            CapaActionStatus.Open,
            CapaActionStatus.InProgress,
            CapaActionStatus.Blocked,
        };

        var overdueCapas = await dbContext.CorrectiveActions
            .Where(ca => openStatuses.Contains(ca.ActionStatus)
                && ca.CapaSlaDueAt < now)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var fired = 0;

        foreach (var capa in overdueCapas)
        {
            // Notify Compliance Officer + Plant Manager per §7.3.
            // The actual recipient list will be looked up from a
            // user table in a follow-up; for Phase 1 we emit an
            // empty list and let the notification dispatcher wire
            // it up later.
            var notified = Array.Empty<Guid>();

            dbContext.EscalationEvents.Add(new EscalationEvent
            {
                Id = Guid.NewGuid(),
                CaseId = capa.CaseId,
                RuleId = EscalationRuleWireNames.E9,
                FiredAt = now,
                NotifiedUserIds = notified,
                Resolution = EscalationResolution.Pending,
            });

            // Flip the CAPA to Overdue so dashboards surface the
            // breach without a recomputation. SaveChanges on the
            // shared UoW emits one transaction covering both rows.
            capa.ActionStatus = CapaActionStatus.Overdue;
            capa.LastUpdatedAt = now;

            fired++;
        }

        if (fired > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return fired;
    }

    /// <summary>
    /// E-1 — Submitted Timer Breach (Triage Clock). Fires once per
    /// case whose <c>triage_sla_due_at</c> is in the past AND the
    /// case is still in <see cref="CaseState.Submitted"/>.
    /// </summary>
    private async Task<int> FireSubmittedBreachAsync(
        FactoryShieldDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var breachedCaseIds = await dbContext.Cases
            .AsNoTracking()
            .Where(c => c.State == CaseState.Submitted
                && c.TriageSlaDueAt != null
                && c.TriageSlaDueAt < now)
            .Select(c => c.Id)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return await FireOncePerCaseAsync(
            dbContext,
            cancellationToken,
            breachedCaseIds,
            EscalationRuleWireNames.E1,
            now,
            pendingNotifications: Array.Empty<Guid>())
            .ConfigureAwait(false);
    }

    /// <summary>
    /// E-2 — L1 Unassigned (Assignment Clock). Fires when a case is
    /// in <see cref="CaseState.Triaged"/> past its
    /// <c>assignment_sla_due_at</c> AND has not been claimed by any
    /// approver.
    /// </summary>
    private async Task<int> FireL1UnassignedAsync(
        FactoryShieldDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        var breachedCaseIds = await dbContext.Cases
            .AsNoTracking()
            .Where(c => c.State == CaseState.Triaged
                && c.AssignmentSlaDueAt != null
                && c.AssignmentSlaDueAt < now
                && c.ClaimedBy == null)
            .Select(c => c.Id)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return await FireOncePerCaseAsync(
            dbContext,
            cancellationToken,
            breachedCaseIds,
            EscalationRuleWireNames.E2,
            now,
            pendingNotifications: Array.Empty<Guid>())
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Resolution Clock breach — fires when a case is in any
    /// non-terminal state past its <c>resolution_sla_due_at</c>.
    /// Logged with the engine-internal rule id
    /// <c>RESOLUTION_BREACH</c> (not in the §7.3 taxonomy; documented
    /// for future wire alignment).
    /// </summary>
    private async Task<int> FireResolutionBreachAsync(
        FactoryShieldDbContext dbContext,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;

        // Non-terminal states — anything still in flight.
        var openStates = new[]
        {
            CaseState.Submitted,
            CaseState.Triaged,
            CaseState.Assigned,
            CaseState.RcaReview,
            CaseState.CapaExecution,
            CaseState.Verification,
            CaseState.Resolved,
        };

        var breachedCaseIds = await dbContext.Cases
            .AsNoTracking()
            .Where(c => openStates.Contains(c.State)
                && c.ResolutionSlaDueAt != null
                && c.ResolutionSlaDueAt < now)
            .Select(c => c.Id)
            .Take(500)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return await FireOncePerCaseAsync(
            dbContext,
            cancellationToken,
            breachedCaseIds,
            "RESOLUTION_BREACH",
            now,
            pendingNotifications: Array.Empty<Guid>())
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Common helper for case-scoped rules (E-1, E-2,
    /// <c>RESOLUTION_BREACH</c>). Issues one
    /// <see cref="EscalationEvent"/> per case that hasn't already
    /// fired the given rule id.
    /// </summary>
    private async Task<int> FireOncePerCaseAsync(
        FactoryShieldDbContext dbContext,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid> candidateCaseIds,
        string ruleId,
        DateTime firedAt,
        Guid[] pendingNotifications)
    {
        if (candidateCaseIds.Count == 0)
        {
            return 0;
        }

        // Filter to cases that have NOT already fired this rule.
        // A single IN-list query keeps the round-trip cost low
        // even for wide breach windows.
        var alreadyFired = await dbContext.EscalationEvents
            .AsNoTracking()
            .Where(e => e.RuleId == ruleId && candidateCaseIds.Contains(e.CaseId))
            .Select(e => e.CaseId)
            .Distinct()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var alreadyFiredSet = alreadyFired.ToHashSet();
        var fresh = candidateCaseIds.Where(id => !alreadyFiredSet.Contains(id)).ToList();

        if (fresh.Count == 0)
        {
            return 0;
        }

        foreach (var caseId in fresh)
        {
            dbContext.EscalationEvents.Add(new EscalationEvent
            {
                Id = Guid.NewGuid(),
                CaseId = caseId,
                RuleId = ruleId,
                FiredAt = firedAt,
                NotifiedUserIds = pendingNotifications,
                Resolution = EscalationResolution.Pending,
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return fresh.Count;
    }
}

/// <summary>
/// Tunable configuration for <see cref="SlaEngineBackgroundService"/>.
/// </summary>
public sealed class SlaEngineOptions
{
    /// <summary>
    /// Configuration section name used by
    /// <c>builder.Services.Configure&lt;SlaEngineOptions&gt;(...)</c>.
    /// </summary>
    public const string SectionName = "SlaEngine";

    /// <summary>
    /// Time between SLA scan ticks. Default 60 seconds — matches
    /// the §7.3 E-2 page-out latency requirement.
    /// </summary>
    public TimeSpan TickInterval { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Delay before the first tick so the host has time to settle.
    /// Default 5 seconds.
    /// </summary>
    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(5);
}