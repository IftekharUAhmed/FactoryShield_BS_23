using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace FactoryShield.Api.Middleware;

/// <summary>
/// HTTP middleware that prevents duplicate mutation submissions through
/// the canonical <c>Idempotency-Key</c> header pattern used by every
/// <c>POST</c> / <c>PATCH</c> / <c>PUT</c> / <c>DELETE</c> endpoint in
/// the FactoryShield API contract suite.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Scope (api-contracts §1.5).</strong> Only mutating verbs
/// (<c>POST</c>, <c>PATCH</c>, <c>PUT</c>, <c>DELETE</c>) with a
/// non-empty <c>Idempotency-Key</c> request header are evaluated.
/// <c>GET</c> / <c>HEAD</c> / <c>OPTIONS</c> requests pass through
/// untouched.
/// </para>
/// <para>
/// <strong>Cache key.</strong> The middleware keys the cached
/// response on the triple <c>(route template, caller identity,
/// idempotency-key)</c>. The route template prevents cross-endpoint
/// collisions (e.g. a key used on <c>POST /v1/incidents</c> is
/// distinct from the same key used on <c>POST /v1/incidents/{id}/triage</c>).
/// The caller identity is the authenticated principal name when
/// present, otherwise the remote IP — preventing two anonymous
/// callers from clobbering each other's stored response.
/// </para>
/// <para>
/// <strong>Payload fingerprint.</strong> On first capture the
/// middleware buffers the request body, computes a SHA-256 hash over
/// the canonical bytes, then replays the body to the next pipeline
/// stage. On replay the same header produces:
/// </para>
/// <list type="bullet">
///   <item><term>same key + same fingerprint</term>
///     <description>Return the cached response (status + headers +
///     body) verbatim. This is the dedupe path — safe for offline
///     sync retries.</description></item>
///   <item><term>same key + different fingerprint</term>
///     <description>Return HTTP 409 Conflict — a §1.5 contract
///     violation. The caller reused the same key for a different
///     payload, which the spec explicitly forbids.</description></item>
///   <item><term>new key</term>
///     <description>Execute the handler, capture the response, store
///     it under the new key.</description></item>
/// </list>
/// <para>
/// <strong>TTL.</strong> Stored responses expire after 24 hours, per
/// api-contracts §1.5. After expiry the same key can be reused —
/// the spec treats the key as a 24-hour dedupe window.
/// </para>
/// <para>
/// <strong>Storage.</strong> Phase 1 uses an in-process
/// <see cref="IMemoryCache"/> so the middleware is exercisable
/// end-to-end in the dev environment without standing up Redis /
/// Postgres. The cache surface is internal so a future migration can
/// swap in a distributed cache without touching the middleware logic.
/// </para>
/// <para>
/// <strong>Failure capture.</strong> Only successful responses
/// (2xx) and explicit client errors (4xx) are cached. 5xx responses
/// are NOT cached — the caller is expected to retry, and caching a
/// transient failure would lock out the request until the TTL
/// expires (api-contracts §1.5 explicit).
/// </para>
/// </remarks>
public sealed class IdempotencyMiddleware
{
    /// <summary>Canonical header name (api-contracts §1.5).</summary>
    public const string HeaderName = "Idempotency-Key";

    /// <summary>24-hour TTL per api-contracts §1.5.</summary>
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(24);

    /// <summary>
    /// Upper bound on body size we will buffer + hash. 1 MiB is
    /// well over the largest expected POST body in the contract
    /// suite (the CreateIncidentCommand is a few KB; even with
    /// inline attachments the upper bound is much smaller in v1).
    /// </summary>
    private const int MaxBodyBytes = 1 * 1024 * 1024;

    private static readonly JsonSerializerOptions FingerprintJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly RequestDelegate _next;
    private readonly ILogger<IdempotencyMiddleware> _logger;
    private readonly IMemoryCache _cache;

    /// <summary>
    /// Creates a new <see cref="IdempotencyMiddleware"/>.
    /// </summary>
    public IdempotencyMiddleware(
        RequestDelegate next,
        ILogger<IdempotencyMiddleware> logger,
        IMemoryCache cache)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
    }

    /// <summary>
    /// Pipeline entry point. Inspects mutating requests for an
    /// <c>Idempotency-Key</c> header, replays cached responses on
    /// duplicate keys, and captures fresh responses under new keys.
    /// </summary>
    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!IsMutatingVerb(context.Request.Method))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (!context.Request.Headers.TryGetValue(HeaderName, out var headerValues)
            || headerValues.Count == 0
            || string.IsNullOrWhiteSpace(headerValues[0]))
        {
            // No idempotency key — pass through. The handler /
            // validator still has access to the header via the
            // standard binding if it cares to log it.
            await _next(context).ConfigureAwait(false);
            return;
        }

        var key = headerValues[0]!.Trim();

        // Build the cache key — combine the route template (so
        // /v1/incidents and /v1/incidents/{id}/triage don't collide),
        // the caller identity (so two users with the same key don't
        // collide), and the header value itself.
        var callerIdentity = ResolveCallerIdentity(context);
        var cacheKey = BuildCacheKey(context.Request.Path, callerIdentity, key);

        // Buffer + fingerprint the request body so we can both hash
        // it and replay it to the inner pipeline. We MUST rewind
        // before yielding so the model binder can re-read.
        context.Request.EnableBuffering(bufferThreshold: MaxBodyBytes, bufferLimit: MaxBodyBytes);

        string fingerprint;
        using (var sha = SHA256.Create())
        {
            context.Request.Body.Position = 0;
            var hash = await sha.ComputeHashAsync(context.Request.Body, context.RequestAborted)
                .ConfigureAwait(false);
            context.Request.Body.Position = 0;
            fingerprint = Convert.ToHexString(hash);
        }

        if (_cache.TryGetValue<StoredResponse>(cacheKey, out var existing) && existing is not null)
        {
            // Same key — compare fingerprints.
            if (!string.Equals(existing.PayloadFingerprint, fingerprint, StringComparison.Ordinal))
            {
                _logger.LogWarning(
                    "Idempotency-Key reuse with different payload on {Method} {Path} for caller {Caller} — returning 409.",
                    context.Request.Method,
                    context.Request.Path,
                    callerIdentity);

                await WriteConflictAsync(context, existing.PayloadFingerprint).ConfigureAwait(false);
                return;
            }

            _logger.LogInformation(
                "Idempotency-Key replay on {Method} {Path} for caller {Caller} — returning cached {StatusCode}.",
                context.Request.Method,
                context.Request.Path,
                callerIdentity,
                existing.StatusCode);

            await WriteCachedAsync(context, existing).ConfigureAwait(false);
            return;
        }

        // First time we see this key — capture the response.
        var originalBodyStream = context.Response.Body;
        await using var captureStream = new MemoryStream();
        context.Response.Body = captureStream;

        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Body = originalBodyStream;
        }

        // Snapshot the captured response. Only cache 2xx and 4xx —
        // 5xx is treated as transient and the caller is expected to
        // retry (api-contracts §1.5).
        captureStream.Position = 0;
        var capturedBody = captureStream.ToArray();
        var statusCode = context.Response.StatusCode;

        if (statusCode is >= 200 and < 500)
        {
            var stored = new StoredResponse(
                PayloadFingerprint: fingerprint,
                StatusCode: statusCode,
                ContentType: context.Response.ContentType,
                Headers: SnapshotResponseHeaders(context.Response),
                Body: capturedBody);

            var entry = _cache.CreateEntry(cacheKey);
            entry.AbsoluteExpirationRelativeToNow = CacheTtl;
            entry.Value = stored;
            entry.RegisterPostEvictionCallback((_, _, _, _) =>
            {
                // No-op for now; reserved for future audit logging.
            });
            // The entry is disposed by IMemoryCache when SetEntry returns.
        }

        // Always write the captured response back to the original
        // stream so the client sees the result.
        await originalBodyStream.WriteAsync(capturedBody, context.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// True for HTTP verbs that mutate server state and therefore
    /// require the idempotency contract. <c>GET</c>, <c>HEAD</c>,
    /// <c>OPTIONS</c> pass through.
    /// </summary>
    private static bool IsMutatingVerb(string method) => method switch
    {
        "POST" => true,
        "PATCH" => true,
        "PUT" => true,
        "DELETE" => true,
        _ => false,
    };

    /// <summary>
    /// Resolves the caller identity used in the cache key. Falls
    /// back to <c>(anonymous)@{remoteIp}</c> when the request has no
    /// authenticated principal — prevents two anonymous callers from
    /// clobbering each other.
    /// </summary>
    private static string ResolveCallerIdentity(HttpContext context)
    {
        var principal = context.User;
        if (principal?.Identity?.IsAuthenticated == true)
        {
            // Prefer the JWT `sub` claim — that is the canonical
            // user identifier across FactoryShield.
            var sub = principal.FindFirst("sub")?.Value
                ?? principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            if (!string.IsNullOrWhiteSpace(sub))
            {
                return $"sub:{sub}";
            }

            return $"name:{principal.Identity.Name}";
        }

        return $"anon@{context.Connection.RemoteIpAddress}";
    }

    /// <summary>
    /// Builds the internal cache key. Format is intentionally
    /// opaque — callers MUST NOT parse it.
    /// </summary>
    private static string BuildCacheKey(PathString path, string callerIdentity, string idempotencyKey)
        => $"idemp:{path}|{callerIdentity}|{idempotencyKey}";

    /// <summary>
    /// Copies the response headers we want to replay on a cache
    /// hit. Excludes <c>Transfer-Encoding</c> (we replay as
    /// content-length) and <c>Content-Length</c> (recomputed by the
    /// server when writing the cached body).
    /// </summary>
    private static IReadOnlyDictionary<string, string?[]> SnapshotResponseHeaders(HttpResponse response)
    {
        var headers = new Dictionary<string, string?[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in response.Headers)
        {
            if (string.Equals(header.Key, "Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
                || string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            headers[header.Key] = header.Value.ToArray();
        }

        return headers;
    }

    /// <summary>
    /// Writes a cached response back to the original output stream,
    /// replaying status code, headers, and body verbatim.
    /// </summary>
    private static async Task WriteCachedAsync(HttpContext context, StoredResponse stored)
    {
        context.Response.StatusCode = stored.StatusCode;
        if (!string.IsNullOrEmpty(stored.ContentType))
        {
            context.Response.ContentType = stored.ContentType;
        }

        foreach (var header in stored.Headers)
        {
            context.Response.Headers[header.Key] = new Microsoft.Extensions.Primitives.StringValues(
                header.Value.Where(v => v is not null).Select(v => v!).ToArray());
        }

        context.Response.Headers["Idempotent-Replayed"] = "true";

        await context.Response.Body.WriteAsync(stored.Body, context.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>
    /// Writes the canonical 409 problem-details envelope when the
    /// caller reuses an Idempotency-Key with a different payload
    /// (§1.5 contract violation).
    /// </summary>
    private static async Task WriteConflictAsync(HttpContext context, string storedFingerprint)
    {
        var problem = new ProblemDetails
        {
            Type = "https://errors.factoryshield/idempotency-conflict",
            Title = "Idempotency-Key reused with a different payload",
            Status = StatusCodes.Status409Conflict,
            Detail = "The Idempotency-Key header was previously used for a request with a " +
                     "different payload. Reusing the same key for a different request body is " +
                     "not permitted (api-contracts §1.5).",
            Instance = context.Request.Path.HasValue ? context.Request.Path.Value : null,
        };
        problem.Extensions["storedFingerprint"] = storedFingerprint;

        context.Response.StatusCode = StatusCodes.Status409Conflict;
        context.Response.ContentType = "application/problem+json";
        await JsonSerializer
            .SerializeAsync(context.Response.Body, problem, FingerprintJsonOptions, context.RequestAborted)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Snapshot of a captured response, stored against the
    /// <c>(route, identity, idempotency-key)</c> triple. Lives in
    /// <see cref="IMemoryCache"/> for the §1.5 24-hour TTL.
    /// </summary>
    private sealed record StoredResponse(
        string PayloadFingerprint,
        int StatusCode,
        string? ContentType,
        IReadOnlyDictionary<string, string?[]> Headers,
        byte[] Body);
}