namespace FactoryShield.Domain.Exceptions;

/// <summary>
/// Domain-level exception thrown when an operation is
/// "syntactically valid but semantically rejected" — e.g., a state
/// transition that violates the lifecycle state machine, a
/// reclassification whose <c>previousValue</c> does not match the
/// on-record value, or an invalid routing decision. Mapped to HTTP
/// 422 by the API layer's <c>GlobalExceptionMiddleware</c>.
/// </summary>
/// <remarks>
/// <para>
/// Mirrors the contract envelope used by the API layer's other 422
/// source — FluentValidation's <c>ValidationException</c> — so domain
/// handlers and validator handlers render through the same HTTP
/// status. The middleware's exception switch binds to this base
/// class so domain handlers do not need to enumerate every
/// domain-specific type (e.g., <c>CaseInTerminalStateException</c>,
/// <c>ReclassificationMismatchException</c>).
/// </para>
/// </remarks>
public class UnprocessableEntityException : Exception
{
    /// <summary>
    /// Creates a new <see cref="UnprocessableEntityException"/>
    /// with the supplied human-readable message.
    /// </summary>
    /// <param name="message">
    /// Safe, user-actionable detail. Avoid leaking stack-fragment
    /// text or internal paths.
    /// </param>
    public UnprocessableEntityException(string message)
        : base(message)
    {
    }
}