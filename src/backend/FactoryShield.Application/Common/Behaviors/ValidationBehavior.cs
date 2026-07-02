using FluentValidation;
using MediatR;

namespace FactoryShield.Application.Common.Behaviors;

/// <summary>
/// MediatR pipeline behavior that runs every registered
/// <see cref="IValidator{TRequest}"/> against the incoming request
/// BEFORE the handler executes. Aggregates per-property failures and
/// throws a <see cref="ValidationException"/> (FluentValidation) when
/// any rule trips — the API layer's
/// <c>GlobalExceptionMiddleware</c> renders that to an HTTP 422
/// <see href="https://datatracker.ietf.org/doc/html/rfc7807">RFC 7807</see>
/// problem-details response with the per-field <c>errors[]</c>
/// envelope expected by the api-contracts docs.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Where it lives in the pipeline.</strong> MediatR invokes
/// pipeline behaviors in registration order. This behavior is
/// registered as the only open-generic behavior (see
/// <c>Program.cs</c>), so it is the outermost wrapper around every
/// <c>IRequestHandler</c> — meaning a validation failure short-circuits
/// before the handler's transactional logic runs, saving an unnecessary
/// <c>SaveChangesAsync</c> round-trip.
/// </para>
/// <para>
/// <strong>Why per-handler <c>IValidator&lt;T&gt;</c> instances are
/// injected.</strong> FluentValidation's
/// <c>AddValidatorsFromAssembly</c> registration (Program.cs) registers
/// a single <c>IValidator&lt;T&gt;</c> per request type in DI as a
/// transient. Wrapping the open-generic behavior in
/// <see cref="IEnumerable{T}"/> future-proofs the pipeline for cases
/// where a single request has multiple validators (e.g., a domain rule
/// + a transport rule).
/// </para>
/// </remarks>
public sealed class ValidationBehavior<TRequest, TResponse>
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly IEnumerable<IValidator<TRequest>> _validators;

    /// <summary>
    /// Creates a new <see cref="ValidationBehavior{TRequest, TResponse}"/>
    /// bound to the supplied validator set.
    /// </summary>
    /// <param name="validators">
    /// The validators registered for <typeparamref name="TRequest"/>.
    /// May be empty (the behavior becomes a no-op).
    /// </param>
    public ValidationBehavior(IEnumerable<IValidator<TRequest>> validators)
    {
        _validators = validators ?? Array.Empty<IValidator<TRequest>>();
    }

    /// <inheritdoc />
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(next);

        if (!_validators.Any())
        {
            return await next().ConfigureAwait(false);
        }

        var context = new ValidationContext<TRequest>(request);

        var results = await Task
            .WhenAll(_validators.Select(v => v.ValidateAsync(context, cancellationToken)))
            .ConfigureAwait(false);

        var failures = results
            .SelectMany(r => r.Errors)
            .Where(f => f is not null)
            .ToList();

        if (failures.Count > 0)
        {
            // FluentValidation's ValidationException is mapped to HTTP 422
            // by GlobalExceptionMiddleware; the per-property errors land
            // in the contract envelope's "errors[]" array.
            throw new ValidationException(failures);
        }

        return await next().ConfigureAwait(false);
    }
}