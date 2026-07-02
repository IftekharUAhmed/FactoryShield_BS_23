using System.IdentityModel.Tokens.Jwt;
using System.Net.Mime;
using System.Security.Claims;
using FactoryShield.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FactoryShield.Api.Controllers;

/// <summary>
/// Development-only test-token endpoint. Mints a short-lived HS256
/// JWT for one of the canonical FactoryShield roles so the API can
/// be exercised end-to-end through the Swagger "Authorize" button
/// without standing up an external identity provider.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Dev-only.</strong> This controller is registered without
/// an environment guard today because the entire stack is dev
/// (Phase 1). A production deployment must either remove this
/// controller or guard it behind
/// <c>app.Environment.IsDevelopment()</c> so the test-token endpoint
/// cannot be reached in production.
/// </para>
/// <para>
/// <strong>Single source of truth for the signing key.</strong> The
/// controller depends on <see cref="JwtTokenIssuer"/>, which is
/// itself constructed from the same <c>Jwt</c> config section the
/// <c>AddJwtBearer</c> pipeline validates against — so a token
/// minted here is always accepted by the same process.
/// </para>
/// <para>
/// <strong>Identity is synthetic.</strong> The minted token carries
/// a deterministic <c>sub</c> (UUID v5 derived from the role) and
/// a synthetic <c>tenant_id</c>. This is acceptable for the
/// in-process dev flow; a real auth pipeline will replace these
/// with values sourced from the IdP.
/// </para>
/// </remarks>
[ApiController]
[Route("v1/auth")]
[Produces(MediaTypeNames.Application.Json)]
[AllowAnonymous]
public sealed class TestAuthController : ControllerBase
{
    /// <summary>
    /// Canonical role set the test endpoint can mint tokens for. The
    /// string values are the SAME values the controller-level
    /// <c>[Authorize(Roles = "...")]</c> attributes use, so the
    /// minted token is immediately usable against the protected
    /// endpoints.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, TestRoleDescriptor> SupportedRoles =
        new Dictionary<string, TestRoleDescriptor>(StringComparer.OrdinalIgnoreCase)
        {
            ["REPORTER"] = new(
                DisplayName: "Test Reporter",
                ApprovalLevel: "L1",
                ApproverRole: null,
                ResolverRole: null,
                TenantId: Guid.Parse("11111111-1111-1111-1111-111111111111")),
            ["SUPERVISOR"] = new(
                DisplayName: "Test Supervisor",
                ApprovalLevel: "SUPERVISOR",
                ApproverRole: "SUPERVISOR",
                ResolverRole: null,
                TenantId: Guid.Parse("11111111-1111-1111-1111-111111111111")),
            ["RESOLVER"] = new(
                DisplayName: "Test Resolver",
                ApprovalLevel: "L1",
                ApproverRole: "RESOLVER",
                ResolverRole: "RESOLVER",
                TenantId: Guid.Parse("11111111-1111-1111-1111-111111111111")),
            ["COMPLIANCE_OFFICER"] = new(
                DisplayName: "Test Compliance Officer",
                ApprovalLevel: "COMPLIANCE",
                ApproverRole: "COMPLIANCE_OFFICER",
                ResolverRole: null,
                TenantId: Guid.Parse("11111111-1111-1111-1111-111111111111")),
        };

    private readonly JwtTokenIssuer _issuer;

    /// <summary>
    /// Creates a new <see cref="TestAuthController"/>.
    /// </summary>
    public TestAuthController(JwtTokenIssuer issuer)
    {
        _issuer = issuer ?? throw new ArgumentNullException(nameof(issuer));
    }

    // ──────────────────────────────────────────────────────────────
    //  GET /v1/auth/test-token?role={role}
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Mint a development JWT for the given role.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Supported roles:</strong>
    /// <c>REPORTER</c>, <c>SUPERVISOR</c>, <c>RESOLVER</c>,
    /// <c>COMPLIANCE_OFFICER</c>. Any other value returns HTTP 400.
    /// </para>
    /// <para>
    /// <strong>Usage in Swagger.</strong> Call this endpoint, copy
    /// the returned <c>token</c>, click the "Authorize" button at
    /// the top of the page, and paste
    /// <c>Bearer {token}</c>. Subsequent calls from the "Try it
    /// out" panel will be authenticated as the chosen role.
    /// </para>
    /// </remarks>
    /// <param name="role">
    /// Role to mint the token for. One of
    /// <c>REPORTER</c>, <c>SUPERVISOR</c>, <c>RESOLVER</c>,
    /// <c>COMPLIANCE_OFFICER</c>.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Token minted. Returns the bearer string and decoded claims.</response>
    /// <response code="400">Unsupported role.</response>
    [HttpGet("test-token")]
    [ProducesResponseType(typeof(TestTokenResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetTestToken(
        [FromQuery] string role,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(role))
        {
            return BadRequest(new ProblemDetails
            {
                Type = "https://errors.factoryshield/validation",
                Title = "Missing role",
                Status = StatusCodes.Status400BadRequest,
                Detail = "Query parameter 'role' is required.",
            });
        }

        if (!SupportedRoles.TryGetValue(role, out var descriptor))
        {
            return BadRequest(new ProblemDetails
            {
                Type = "https://errors.factoryshield/validation",
                Title = "Unsupported role",
                Status = StatusCodes.Status400BadRequest,
                Detail = $"Role '{role}' is not supported. " +
                         $"Use one of: {string.Join(", ", SupportedRoles.Keys)}.",
            });
        }

        // Derive a deterministic user id (UUID v5) from the role so
        // repeated calls produce the same `sub` — useful for the
        // dashboard list-endpoint smoke tests where the same reporter
        // must be visible across two requests. CRITICAL: this MUST be
        // deterministic, otherwise POST /v1/incidents (which stamps
        // ReporterId from `sub`) and GET /v1/me/incidents (which
        // filters on the SAME `sub` value) will never agree on a
        // user, and submitted incidents vanish from the list.
        var sub = TestAuthHelpers.DeterministicSubForRole(role);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, sub.ToString()),
            new("tenant_id", descriptor.TenantId.ToString()),
            new(ClaimTypes.Name, descriptor.DisplayName),
            // The `roles[]` claim is what [Authorize(Roles = "...")]
            // matches against. The factory shields controllers expect
            // UPPER_SNAKE_CASE strings (e.g. "SUPERVISOR"), not the
            // enum's PascalCase.
            new(ClaimTypes.Role, role.ToUpperInvariant()),
        };

        if (!string.IsNullOrEmpty(descriptor.ApprovalLevel))
            claims.Add(new Claim("approval_level", descriptor.ApprovalLevel));

        if (!string.IsNullOrEmpty(descriptor.ApproverRole))
            claims.Add(new Claim("approver_role", descriptor.ApproverRole));

        if (!string.IsNullOrEmpty(descriptor.ResolverRole))
            claims.Add(new Claim("resolver_role", descriptor.ResolverRole));

        var token = _issuer.Issue(claims);

        return Ok(new TestTokenResponse
        {
            Token = token,
            TokenType = "Bearer",
            Role = role.ToUpperInvariant(),
            Sub = sub.ToString(),
            TenantId = descriptor.TenantId,
            DisplayName = descriptor.DisplayName,
            ApprovalLevel = descriptor.ApprovalLevel,
            ApproverRole = descriptor.ApproverRole,
            ResolverRole = descriptor.ResolverRole,
        });
    }
}

/// <summary>
/// Response body for <c>GET /v1/auth/test-token</c>. The
/// <c>token</c> field is the value to paste into the Swagger
/// "Authorize" dialog (prepended with <c>Bearer </c>).
/// </summary>
public sealed record TestTokenResponse
{
    /// <summary>JWT bearer string (the value to paste in Swagger).</summary>
    public string Token { get; init; } = string.Empty;

    /// <summary>Always <c>"Bearer"</c>.</summary>
    public string TokenType { get; init; } = "Bearer";

    /// <summary>Role the token was minted for.</summary>
    public string Role { get; init; } = string.Empty;

    /// <summary>Synthetic <c>sub</c> claim value.</summary>
    public string Sub { get; init; } = string.Empty;

    /// <summary>Synthetic <c>tenant_id</c> claim value.</summary>
    public Guid TenantId { get; init; }

    /// <summary>Display name embedded in the token.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>Approval-level claim value, or null when the role does not carry one.</summary>
    public string? ApprovalLevel { get; init; }

    /// <summary>Approver-role claim value, or null.</summary>
    public string? ApproverRole { get; init; }

    /// <summary>Resolver-role claim value, or null.</summary>
    public string? ResolverRole { get; init; }
}

/// <summary>
/// Public descriptor for the test-token endpoint's role table.
/// Captures every claim a fully-populated factory token would
/// carry for the given role, so the test endpoint mints a
/// "complete" token the protected controllers can use without
/// missing-claim 401s.
/// </summary>
public sealed record TestRoleDescriptor(
    string DisplayName,
    string? ApprovalLevel,
    string? ApproverRole,
    string? ResolverRole,
    Guid TenantId);

/// <summary>
/// Internal helpers for the test-auth endpoint. Centralised here so
/// the route handler stays a thin transport adapter.
/// </summary>
internal static class TestAuthHelpers
{
    /// <summary>
    /// Deterministic per-role subject (UUID v5 derived from the role
    /// namespace constant and the role name). Repeated calls for the
    /// same role return the SAME <c>sub</c>, so reporter-scoped reads
    /// (e.g. <c>GET /v1/me/incidents</c>) see the cases submitted
    /// under previous demo tokens. Without this, POST /v1/incidents
    /// would store <c>ReporterId = A</c> while the next
    /// /auth/test-token call would mint a token with <c>sub = B</c>,
    /// and the list endpoint would render empty even though the row
    /// is in the database.
    /// </summary>
    private static readonly Guid RoleSubNamespace =
        Guid.Parse("8b2f1a4e-3c5d-4e7a-9f1b-2c3d4e5f6a7b");

    public static Guid DeterministicSubForRole(string role)
    {
        var nameBytes = System.Text.Encoding.UTF8.GetBytes(
            role.ToUpperInvariant());
        var nsBytes = RoleSubNamespace.ToByteArray();
        var concat = new byte[nsBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(nsBytes, 0, concat, 0, nsBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, concat, nsBytes.Length, nameBytes.Length);

        using var sha1 = System.Security.Cryptography.SHA1.Create();
        var hash = sha1.ComputeHash(concat);

        var b = new byte[16];
        Buffer.BlockCopy(hash, 0, b, 0, 16);
        // RFC 4122 §4.3 — version 5 (name-based), variant 1 (RFC 4122).
        b[6] = (byte)((b[6] & 0x0f) | 0x50);
        b[8] = (byte)((b[8] & 0x3f) | 0x80);
        return new Guid(b);
    }
}
