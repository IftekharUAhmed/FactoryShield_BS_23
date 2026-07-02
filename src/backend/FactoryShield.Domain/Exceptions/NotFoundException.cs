namespace FactoryShield.Domain.Exceptions;

/// <summary>
/// Domain-level exception thrown when an aggregate root, value object, or
/// named domain concept cannot be located. Mapped to HTTP 404 by the API
/// layer's <c>GlobalExceptionMiddleware</c>.
/// </summary>
/// <remarks>
/// <para>
/// This is a deliberate, narrow exception. It exists so the Application and
/// Domain layers can signal a missing-entity condition without coupling to
/// ASP.NET Core types such as <c>KeyNotFoundException</c> (which has different
/// semantics) or <c>HttpException</c> (which leaks HTTP concerns into the
/// domain).
/// </para>
/// <para>
/// The API layer is the only place that translates this to HTTP. The Domain
/// never decides which status code is emitted — it just declares "this thing
/// does not exist".
/// </para>
/// </remarks>
public class NotFoundException : Exception
{
    /// <summary>
    /// The kind of resource that was missing (e.g., <c>"Case"</c>,
    /// <c>"Facility"</c>, <c>"User"</c>).
    /// </summary>
    public string ResourceType { get; }

    /// <summary>
    /// The identifier that was searched for. May be a string, a GUID, or any
    /// value with a meaningful <c>ToString()</c>.
    /// </summary>
    public object ResourceId { get; }

    /// <summary>
    /// Creates a new <see cref="NotFoundException"/> describing a missing
    /// resource of the given type and identifier.
    /// </summary>
    /// <param name="resourceType">
    /// Human-readable resource type (e.g., <c>"Case"</c>). Capitalised
    /// because it appears in the API's problem-details <c>title</c>.
    /// </param>
    /// <param name="resourceId">
    /// Identifier the caller looked up. Stringified into the message.
    /// </param>
    /// <param name="message">
    /// Optional additional context appended to the default message.
    /// </param>
    public NotFoundException(string resourceType, object resourceId, string? message = null)
        : base(BuildMessage(resourceType, resourceId, message))
    {
        ResourceType = resourceType ?? throw new ArgumentNullException(nameof(resourceType));
        ResourceId = resourceId ?? throw new ArgumentNullException(nameof(resourceId));
    }

    private static string BuildMessage(string resourceType, object resourceId, string? message)
    {
        var baseMessage = $"{resourceType} with id '{resourceId}' was not found.";
        return string.IsNullOrWhiteSpace(message)
            ? baseMessage
            : $"{baseMessage} {message}";
    }
}