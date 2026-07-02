namespace FactoryShield.Domain.Exceptions;

/// <summary>
/// Domain-level exception thrown when the caller's
/// <c>expectedVersion</c> does not match the on-record
/// <c>cases.version</c>. Mapped to HTTP 409 by the API layer's
/// <c>GlobalExceptionMiddleware</c>.
/// </summary>
/// <remarks>
/// <para>
/// This exception lives in <c>FactoryShield.Domain.Exceptions</c>
/// so the API layer (which already references the
/// <see cref="NotFoundException"/> sibling) can switch on it without
/// taking a dependency on any Application-layer feature namespace —
/// keeping the Clean Architecture boundary intact.
/// </para>
/// <para>
/// Individual handlers may declare a local typed wrapper that derives
/// from this base (for source locality and grep ergonomics); the
/// middleware's <c>catch</c> binds to this base type so both the
/// direct and derived variants are mapped consistently.
/// </para>
/// </remarks>
public class OptimisticConcurrencyException : Exception
{
    /// <summary>Surrogate primary key of the case whose version mismatched.</summary>
    public Guid IncidentId { get; }

    /// <summary>The version supplied by the caller.</summary>
    public long ExpectedVersion { get; }

    /// <summary>The version currently persisted in the database.</summary>
    public long ActualVersion { get; }

    /// <summary>
    /// Creates a new <see cref="OptimisticConcurrencyException"/>
    /// describing the version mismatch.
    /// </summary>
    public OptimisticConcurrencyException(
        Guid incidentId,
        long expectedVersion,
        long actualVersion)
        : base(BuildMessage(incidentId, expectedVersion, actualVersion))
    {
        IncidentId = incidentId;
        ExpectedVersion = expectedVersion;
        ActualVersion = actualVersion;
    }

    private static string BuildMessage(Guid incidentId, long expected, long actual)
        => $"Optimistic concurrency conflict on case '{incidentId}': expected v{expected}, got v{actual}.";
}