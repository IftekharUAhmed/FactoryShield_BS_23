namespace FactoryShield.Application.Common.Abstractions.Persistence;

/// <summary>
/// Unit-of-Work abstraction owned by the Application layer. Concrete
/// implementations live in the Infrastructure layer (e.g. EF Core) so the
/// Application layer never references DbContext types directly — preserving
/// the Clean Architecture dependency rule.
/// </summary>
/// <remarks>
/// <para>
/// The handler calls <see cref="SaveChangesAsync"/> exactly once at the end
/// of the use case so that the entire aggregate is written inside a single
/// transaction (NFR-REL-01).
/// </para>
/// <para>
/// Read/write access to aggregate roots is exposed via the repository
/// interfaces in the <c>Repositories</c> namespace.
/// </para>
/// </remarks>
public interface IUnitOfWork
{
    /// <summary>
    /// Persists all tracked changes within the current unit-of-work scope.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of state entries written to the underlying store.</returns>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}