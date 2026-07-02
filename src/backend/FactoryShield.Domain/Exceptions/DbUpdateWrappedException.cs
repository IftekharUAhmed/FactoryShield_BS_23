namespace FactoryShield.Domain.Exceptions;

/// <summary>
/// Application-side wrapper around EF Core's
/// <c>Microsoft.EntityFrameworkCore.DbUpdateException</c>.
///
/// <para>
/// The Application layer is intentionally decoupled from EF Core
/// types so the Clean Architecture dependency rule holds (Application
/// depends on Domain only — never on Infrastructure / EF Core /
/// Npgsql). When the Infrastructure <c>UnitOfWork</c> implementation
/// encounters an EF Core update failure it rethrows this typed
/// exception carrying the inner Postgres / SQL message; the
/// application handlers can then translate the typed exception to
/// the appropriate domain-level envelope (e.g.,
/// <see cref="UnprocessableEntityException"/>) without taking a
/// direct reference on the EF Core types.
/// </para>
/// </summary>
/// <remarks>
/// Surfacing the inner provider exception message is the "demo-saver"
/// guard requested in the FK / column-length fix ticket: the EF Core
/// outer message ("An error occurred while saving the entity changes.
/// See the inner exception for details.") gives the API client no
/// actionable signal, while the inner
/// <c>PostgresException</c> message names the precise constraint,
/// column, or length that was violated — exactly the detail the
/// on-call engineer needs to triage the failure.
/// </remarks>
public class DbUpdateWrappedException : Exception
{
    /// <summary>
    /// The inner provider / SQL exception message.
    /// </summary>
    public string InnerMessage { get; }

    /// <summary>
    /// Creates a new <see cref="DbUpdateWrappedException"/>.
    /// </summary>
    /// <param name="innerMessage">
    /// The raw provider / SQL exception message. Captured verbatim so
    /// the API layer can render it inside the problem-details body.
    /// </param>
    /// <param name="originalException">
    /// The original EF Core / provider exception (kept as
    /// <see cref="Exception.InnerException"/> for diagnostic contexts
    /// that still want the full stack / chain).
    /// </param>
    public DbUpdateWrappedException(string innerMessage, Exception originalException)
        : base(
            $"Database update failed: {innerMessage}",
            originalException)
    {
        InnerMessage = innerMessage ?? throw new ArgumentNullException(nameof(innerMessage));
    }
}
