using FactoryShield.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace FactoryShield.Infrastructure.Data;

/// <summary>
/// Application-side <see cref="DbContext"/> for the FactoryShield incident
/// domain. Configures the <c>cases</c>, <c>rmg_context</c>, and
/// <c>business_impact</c> tables via Fluent API
/// (<see cref="IEntityTypeConfiguration{TEntity}"/> implementations located in
/// the same assembly).
/// </summary>
/// <remarks>
/// <para>
/// Targets PostgreSQL via <c>Npgsql.EntityFrameworkCore.PostgreSQL</c>. All
/// enum properties are stored as <c>text</c> via
/// <see cref="PropertyBuilder.HasConversion{T}(System.Linq.Expressions.Expression{System.Func{T,string}},System.Linq.Expressions.Expression{System.Func{string,T}})"/>
/// (<c>.HasConversion&lt;string&gt;()</c>) so the database values match the
/// API contract's UPPER_SNAKE_CASE wire format.
/// </para>
/// <para>
/// DateTime values are persisted as <c>timestamp with time zone</c>. The
/// <see cref="SaveChangesAsync"/> override normalizes any inbound
/// <see cref="DateTimeKind.Unspecified"/> values to
/// <see cref="DateTimeKind.Utc"/> so Npgsql's UTC round-trip is unambiguous.
/// </para>
/// </remarks>
public class FactoryShieldDbContext : DbContext
{
    /// <summary>
    /// Creates a new instance of <see cref="FactoryShieldDbContext"/>.
    /// </summary>
    /// <param name="options">
    /// DbContext options configured by the host (connection string, Npgsql
    /// provider, logging, interceptors, etc.).
    /// </param>
    public FactoryShieldDbContext(DbContextOptions<FactoryShieldDbContext> options)
        : base(options)
    {
    }

    // ──────────────────────────────────────────────────────────────
    //  DbSets — primary aggregate roots and 1:1 children
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Incident cases. Maps to <c>cases</c>.
    /// </summary>
    public DbSet<Case> Cases => Set<Case>();

    /// <summary>
    /// Ready-Made Garment contextual fields (§12.1.11). Maps to
    /// <c>rmg_context</c> (1:1 with <see cref="Case"/>).
    /// </summary>
    public DbSet<RmgContext> RmgContexts => Set<RmgContext>();

    /// <summary>
    /// Quantitative / qualitative business impact estimate (§12.1.12). Maps
    /// to <c>business_impact</c> (1:1 with <see cref="Case"/>).
    /// </summary>
    public DbSet<BusinessImpact> BusinessImpacts => Set<BusinessImpact>();
    public DbSet<CaseStateLog> CaseStateLogs => Set<CaseStateLog>();
    public DbSet<ApprovalEvent> ApprovalEvents => Set<ApprovalEvent>();
    public DbSet<InvestigationChecklistProgress> InvestigationChecklistProgresses => Set<InvestigationChecklistProgress>();
    public DbSet<CorrectiveAction> CorrectiveActions => Set<CorrectiveAction>();
    public DbSet<EscalationEvent> EscalationEvents => Set<EscalationEvent>();

    // ──────────────────────────────────────────────────────────────
    //  Model construction
    // ──────────────────────────────────────────────────────────────

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        if (modelBuilder is null)
        {
            throw new ArgumentNullException(nameof(modelBuilder));
        }

        // Apply every IEntityTypeConfiguration<> in this assembly.
        // Adding a new entity only requires dropping a new *Configuration.cs
        // next to the existing ones — no manual registration here.
        modelBuilder.ApplyConfigurationsFromAssembly(
            typeof(FactoryShieldDbContext).Assembly);

        base.OnModelCreating(modelBuilder);
    }

    // ──────────────────────────────────────────────────────────────
    //  SaveChanges hooks — UTC normalization for PostgreSQL
    // ──────────────────────────────────────────────────────────────

    /// <inheritdoc />
    public override int SaveChanges()
    {
        NormalizeDateTimesToUtc();
        return base.SaveChanges();
    }

    /// <inheritdoc />
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        NormalizeDateTimesToUtc();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default)
    {
        NormalizeDateTimesToUtc();
        return base.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        NormalizeDateTimesToUtc();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// Walks every tracked entry and converts any
    /// <see cref="DateTimeKind.Unspecified"/> values to
    /// <see cref="DateTimeKind.Utc"/>. Npgsql interprets
    /// <c>timestamp with time zone</c> columns using the
    /// <see cref="DateTime.Kind"/> property; an unspecified kind is treated
    /// as <c>Local</c> by .NET, which silently shifts the value in time
    /// zones other than UTC. All FactoryShield timestamps are stored UTC.
    /// </summary>
    private void NormalizeDateTimesToUtc()
    {
        ChangeTracker.DetectChanges();

        foreach (EntityEntry entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified))
            {
                continue;
            }

            foreach (var property in entry.Properties)
            {
                if (property.CurrentValue is not DateTime dt)
                {
                    continue;
                }

                // Strip the kind before recomputing; otherwise
                // ToUniversalTime() / ToLocalTime() can flip values across
                // DST or timezone changes.
                if (dt.Kind == DateTimeKind.Unspecified)
                {
                    property.CurrentValue = DateTime.SpecifyKind(dt, DateTimeKind.Utc);
                }
                else if (dt.Kind == DateTimeKind.Local)
                {
                    property.CurrentValue = dt.ToUniversalTime();
                }
            }
        }
    }
}
