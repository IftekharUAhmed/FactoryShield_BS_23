using System.Diagnostics;
using System.Net;
using System.Net.Mime;
using System.Text.Json;
using FluentValidation;
using FactoryShield.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FactoryShield.Api.Middleware;

/// <summary>
/// Single, central exception handler for the entire HTTP pipeline.
/// Translates every unhandled exception into a
/// <see href="https://datatracker.ietf.org/doc/html/rfc7807">RFC 7807</see>
/// <c>application/problem+json</c> response with no stack-trace leakage
/// in production.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Status mapping.</strong>
/// <list type="table">
///   <listheader><term>Exception</term><description>HTTP status</description></listheader>
///   <item><term><see cref="ValidationException"/> (FluentValidation)</term>
///       <description>422 Unprocessable Entity</description></item>
///   <item><term><see cref="ArgumentException"/> / <see cref="ArgumentNullException"/></term>
///       <description>400 Bad Request</description></item>
///   <item><term><see cref="NotFoundException"/></term>
///       <description>404 Not Found</description></item>
///   <item><term><see cref="OptimisticConcurrencyException"/></term>
///       <description>409 Conflict</description></item>
///   <item><term><see cref="DbUpdateConcurrencyException"/> (EF Core)</term>
///       <description>409 Conflict — defense-in-depth fallback when a
///       handler forgets to rethrow the typed exception.</description></item>
///   <item><term><see cref="UnprocessableEntityException"/></term>
///       <description>422 Unprocessable Entity</description></item>
///   <item><term><see cref="UnauthorizedAccessException"/></term>
///       <description>401 Unauthorized</description></item>
///   <item><term>anything else</term>
///       <description>500 Internal Server Error (stack trace redacted)</description></item>
/// </list>
/// </para>
/// <para>
/// <strong>Why 422 for validation.</strong> The api-contracts-incident.md
/// §1.4 envelope uses 422 for validation errors, which is the standard for
/// "syntactically valid but semantically rejected" requests.
/// </para>
/// <para>
/// <strong>No stack-trace leakage.</strong> <see cref="ProblemDetails.Detail"/>
/// contains only safe, user-actionable detail in non-development environments.
/// Full exception details — including stack traces — are routed to
/// <see cref="ILogger"/> via <see cref="LogExceptionAsync"/> so on-call
/// engineers can still diagnose the failure.
/// </para>
/// <para>
/// <strong>Correlation.</strong> When the request carries an
/// <c>X-Correlation-Id</c> header (set by <c>CorrelationIdMiddleware</c>),
/// the value is echoed into the problem-details body so a reporter's
/// customer-support interaction can be matched to the server log.
/// </para>
/// </remarks>
public sealed class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;
    private readonly IHostEnvironment _environment;

    // Stable type URIs that frontend clients can switch on. These are not
    // dereferenceable URLs (the spec discourages that); they are opaque
    // category identifiers.
    private const string TypeValidation = "https://errors.factoryshield/validation";
    private const string TypeNotFound = "https://errors.factoryshield/not-found";
    private const string TypeBadRequest = "https://errors.factoryshield/bad-request";
    private const string TypeUnauthorized = "https://errors.factoryshield/unauthorized";
    private const string TypeConcurrencyConflict = "https://errors.factoryshield/concurrency-conflict";
    private const string TypeUnprocessable = "https://errors.factoryshield/unprocessable";
    private const string TypeInternal = "https://errors.factoryshield/internal";

    private const string CorrelationHeader = "X-Correlation-Id";

    /// <summary>
    /// Shared JSON options matching ASP.NET Core's MVC pipeline so a
    /// problem-details payload can be inspected by both the framework's
    /// formatter and this middleware without re-serialising field names.
    /// </summary>
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// Creates a new instance of <see cref="GlobalExceptionMiddleware"/>.
    /// </summary>
    public GlobalExceptionMiddleware(
        RequestDelegate next,
        ILogger<GlobalExceptionMiddleware> logger,
        IHostEnvironment environment)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
    }

    /// <summary>
    /// Pipeline entry point. Catches every exception thrown downstream and
    /// translates it to an RFC 7807 problem-details response.
    /// </summary>
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
        {
            // OperationCanceledException is rethrown when the client aborts
            // the request; we do not emit a body in that case because the
            // response has already been torn down.
            await HandleAsync(context, ex).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Translates <paramref name="exception"/> into a problem-details
    /// response and writes it to <paramref name="context"/>.
    /// </summary>
    private async Task HandleAsync(HttpContext context, Exception exception)
    {
        var (statusCode, type, title, detail, errors) = MapException(context, exception);

        // Always log full exception details server-side. Production
        // responses redacted; development responses echo a short detail
        // (still no stack trace) for ergonomics.
        await LogExceptionAsync(context, exception, statusCode).ConfigureAwait(false);

        var problem = new ProblemDetails
        {
            Type = type,
            Title = title,
            Status = (int)statusCode,
            Detail = detail,
            Instance = context.Request.Path.HasValue ? context.Request.Path.Value : null,
        };

        // Surface the correlation id from the request, if present. This
        // mirrors the api-contracts-incident.md §1.4 envelope so clients
        // can include it in support tickets.
        if (context.Request.Headers.TryGetValue(CorrelationHeader, out var correlationId)
            && !string.IsNullOrWhiteSpace(correlationId))
        {
            problem.Extensions["correlationId"] = correlationId.ToString();
        }

        // Attach per-field errors for 422 responses so the client UI can
        // surface them inline. The contract's envelope uses a flat
        // "errors" array; we mirror that here.
        if (errors is { Count: > 0 })
        {
            problem.Extensions["errors"] = errors;
        }

        // Echo the trace identifier so support can correlate a customer
        // ticket to a specific request in distributed tracing.
        problem.Extensions["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier;

        context.Response.Clear();
        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = MediaTypeNames.Application.ProblemJson;

        await JsonSerializer
            .SerializeAsync(context.Response.Body, problem, JsonOptions, context.RequestAborted)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Maps a thrown exception to its HTTP-level representation.
    /// </summary>
    /// <returns>
    /// A tuple of status, type-URI, title, safe detail, and per-field
    /// errors (null when not applicable).
    /// </returns>
    private (HttpStatusCode Status, string Type, string Title, string Detail, List<ValidationError>? Errors) MapException(
        HttpContext context,
        Exception exception)
    {
        switch (exception)
        {
            case ValidationException fluentValidation:
            {
                var errors = fluentValidation.Errors
                    .Select(e => new ValidationError
                    {
                        Field = e.PropertyName,
                        Code = e.ErrorCode ?? "INVALID",
                        Message = e.ErrorMessage,
                    })
                    .ToList();

                return (
                    HttpStatusCode.UnprocessableEntity,
                    TypeValidation,
                    "Validation failed",
                    "One or more fields failed validation.",
                    errors);
            }

            case NotFoundException notFound:
            {
                return (
                    HttpStatusCode.NotFound,
                    TypeNotFound,
                    $"{notFound.ResourceType} not found",
                    notFound.Message,
                    null);
            }

            case FactoryShield.Domain.Exceptions.OptimisticConcurrencyException occ:
            {
                return (
                    HttpStatusCode.Conflict,
                    TypeConcurrencyConflict,
                    "Optimistic concurrency conflict",
                    occ.Message,
                    null);
            }

            case DbUpdateConcurrencyException dbConcurrency:
            {
                // EF Core's DbUpdateConcurrencyException is the transport-level
                // signal that the [ConcurrencyCheck] (or xmin shadow) on the
                // aggregate rejected the UPDATE — i.e., the caller's
                // expectedVersion did not match the on-record version. The
                // handler that did the change-tracking should normally have
                // caught this and rethrown OptimisticConcurrencyException, but
                // if a handler forgot, this guard catches the raw EF Core
                // exception and renders the canonical 409 envelope.
                return (
                    HttpStatusCode.Conflict,
                    TypeConcurrencyConflict,
                    "Optimistic concurrency conflict",
                    "The case was modified by another caller. Re-fetch the latest " +
                    "version, reconcile your changes, and retry.",
                    null);
            }

            case FactoryShield.Domain.Exceptions.DbUpdateWrappedException dbWrapped:
            {
                // Defense-in-depth fallback for the demo-saver guard:
                // when an Application-layer handler forgets to
                // translate the wrapped DbUpdateException into the
                // canonical UnprocessableEntityException, the
                // middleware still surfaces the precise inner
                // Postgres / SQL message instead of the generic
                // 500 envelope.
                return (
                    HttpStatusCode.UnprocessableEntity,
                    TypeUnprocessable,
                    "Database update rejected",
                    dbWrapped.InnerMessage,
                    null);
            }

            case FactoryShield.Domain.Exceptions.UnprocessableEntityException unproc:
            {
                return (
                    HttpStatusCode.UnprocessableEntity,
                    TypeUnprocessable,
                    "Unprocessable entity",
                    unproc.Message,
                    null);
            }

            case ArgumentException or ArgumentNullException:
            {
                return (
                    HttpStatusCode.BadRequest,
                    TypeBadRequest,
                    "Bad request",
                    exception.Message,
                    null);
            }

            case UnauthorizedAccessException:
            {
                return (
                    HttpStatusCode.Unauthorized,
                    TypeUnauthorized,
                    "Unauthorized",
                    "The caller is not authenticated or lacks the required permissions.",
                    null);
            }

            default:
            {
                // Do not leak the message in production because exceptions
                // frequently contain stack-fragment text, internal paths,
                // or connection-string fragments.
                var detail = _environment.IsDevelopment()
                    ? exception.Message
                    : "An unexpected error occurred. The incident has been logged.";

                return (
                    HttpStatusCode.InternalServerError,
                    TypeInternal,
                    "Internal server error",
                    detail,
                    null);
            }
        }
    }

    /// <summary>
    /// Records the exception to the server log. Severity scales with the
    /// resulting status code so transient 4xx events stay at
    /// <see cref="LogLevel.Warning"/> and 5xx events hit
    /// <see cref="LogLevel.Error"/>.
    /// </summary>
    private Task LogExceptionAsync(HttpContext context, Exception exception, HttpStatusCode statusCode)
    {
        var level = statusCode >= HttpStatusCode.InternalServerError
            ? LogLevel.Error
            : LogLevel.Warning;

        _logger.Log(
            level,
            exception,
            "Unhandled exception for {Method} {Path} -> {StatusCode}",
            context.Request.Method,
            context.Request.Path,
            (int)statusCode);

        return Task.CompletedTask;
    }

    /// <summary>
    /// Per-field error descriptor that matches the
    /// <c>errors[]</c> shape in api-contracts-incident.md §1.4.
    /// </summary>
    private sealed class ValidationError
    {
        public string Field { get; init; } = string.Empty;
        public string Code { get; init; } = "INVALID";
        public string Message { get; init; } = string.Empty;
    }
}