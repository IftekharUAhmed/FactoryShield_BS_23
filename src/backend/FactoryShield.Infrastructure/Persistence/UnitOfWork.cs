using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Domain.Exceptions;
using FactoryShield.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FactoryShield.Infrastructure.Persistence;

/// <summary>
/// EF Core implementation of <see cref="IUnitOfWork"/>. Wraps
/// <see cref="FactoryShieldDbContext.SaveChangesAsync(CancellationToken)"/>
/// so the Application layer never references the DbContext directly.
/// </summary>
/// <remarks>
/// <para>
/// A single <see cref="IUnitOfWork"/> instance is scoped to one HTTP request
/// (registered as <c>Scoped</c> in <c>Program.cs</c>); all repositories in
/// that request share the same change tracker and therefore participate in
/// the same database transaction (NFR-REL-01: atomic audit + state writes).
/// </para>
/// <para>
/// When a transaction is explicitly required (e.g., spanning multiple
/// <c>SaveChangesAsync</c> calls), callers can use
/// <see cref="BeginTransactionAsync"/>; otherwise EF Core's default
/// implicit transaction per <c>SaveChangesAsync</c> call applies.
/// </para>
/// <para>
/// The DbContext's <c>NormalizeDateTimesToUtc</c> hook (in
/// <see cref="FactoryShieldDbContext"/>) runs on every save, so persisted
/// <see cref="DateTime"/> values are always UTC-tagged — required by
/// Npgsql's <c>timestamptz</c> round-trip semantics.
/// </para>
/// </remarks>
public sealed class UnitOfWork : IUnitOfWork
{
    private readonly FactoryShieldDbContext _dbContext;

    /// <summary>
    /// Creates a new <see cref="UnitOfWork"/> backed by the supplied
    /// application-side <see cref="FactoryShieldDbContext"/>.
    /// </summary>
    /// <param name="dbContext">
    /// Scoped DbContext instance. Must be the same instance that backs every
    /// repository participating in the current unit-of-work.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="dbContext"/> is <c>null</c>.
    /// </exception>
    public UnitOfWork(FactoryShieldDbContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Delegates straight to the DbContext. The DbContext applies:
    /// <list type="bullet">
    ///   <item><c>DetectChanges</c> + UTC normalization for tracked entries.</item>
    ///   <item>Interceptor-based <c>audit_event</c> emission (§3.4).</item>
    ///   <item>EF Core's default implicit transaction for the call.</item>
    /// </list>
    ///
    /// <para>
    /// <strong>Demo-saver FK / column-length error guard.</strong>
    /// EF Core's <see cref="DbUpdateException"/> carries a generic
    /// outer message ("An error occurred while saving the entity
    /// changes. See the inner exception for details.") that gives the
    /// API client no actionable signal. When the underlying database
    /// rejects an INSERT — e.g. a foreign-key violation on
    /// <c>tenant_id</c> / <c>facility_id</c>, a
    /// <c>value too long for type character varying(32)</c>
    /// truncation on an enum-converted column, or a
    /// <c>null value in column "x" violates not-null constraint</c>
    /// — that detail lives in the inner provider exception.
    /// </para>
    ///
    /// <para>
    /// We unwrap the inner exception here and rethrow as the
    /// Application-layer typed
    /// <see cref="DbUpdateWrappedException"/>. The Application
    /// handlers can then surface the precise Postgres message to the
    /// caller (e.g. translated to a 422 by
    /// <c>GlobalExceptionMiddleware</c>) without taking a direct
    /// reference on EF Core / Npgsql types — preserving the Clean
    /// Architecture dependency rule.
    /// </para>
    /// </remarks>
    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await _dbContext
                .SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DbUpdateException ex)
        {
            // Forward the inner provider / SQL message; if for any
            // reason there is no inner exception, fall back to the
            // EF Core outer message so the caller still gets a
            // diagnostic sentence rather than a silent swallow.
            var inner = ex.InnerException;
            throw new DbUpdateWrappedException(
                innerMessage: inner?.Message ?? ex.Message,
                originalException: ex);
        }
    }

    /// <summary>
    /// Begins a database transaction. Optional — most use cases fit within
    /// the implicit transaction that EF Core opens around a single
    /// <see cref="SaveChangesAsync(CancellationToken)"/> call.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// An <see cref="IDbContextTransaction"/> that the caller is responsible
    /// for committing or rolling back.
    /// </returns>
    public Task<IDbContextTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default)
    {
        return _dbContext.Database.BeginTransactionAsync(cancellationToken);
    }
}