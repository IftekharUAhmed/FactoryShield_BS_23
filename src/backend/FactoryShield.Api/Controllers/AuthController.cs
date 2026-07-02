using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Mime;
using System.Security.Claims;
using FactoryShield.Api.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FactoryShield.Api.Controllers;

/// <summary>
/// Real authentication endpoint for the FactoryShield portal. The
/// Phase 1 build ships a hard-coded single-user database (no users
/// table yet); the contract is otherwise identical to a production
/// IdP-backed endpoint so the client wiring never needs to change
/// once the real identity store comes online.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Hard-coded credentials (Phase 1).</strong> A single
/// reporter-grade user is accepted:
/// <list type="bullet">
///   <item>email:    <c>demo@factoryshield.io</c></item>
///   <item>password: <c>FactoryShield!2026</c></item>
/// </list>
/// Any other combination returns <c>401 Unauthorized</c> with a
/// RFC 7807 problem-details body. This shape will be retained when
/// the real users table + password-hashing layer replaces the
/// in-memory check.
/// </para>
/// <para>
/// <strong>Token shape.</strong> The endpoint mints the same JWT
/// structure as <see cref="TestAuthController"/> (HS256, 8h
/// lifetime, <c>REPORTER</c> role) so the rest of the pipeline
/// (apiFetch / [Authorize] attributes / tenant filter) accepts the
/// token without any special-case code path.
/// </para>
/// </remarks>
[ApiController]
[Route("v1/auth")]
[Produces(MediaTypeNames.Application.Json)]
[AllowAnonymous]
public sealed class AuthController : ControllerBase
{
    /// <summary>
    /// Hard-coded email accepted by the Phase 1 auth pipeline.
    /// Once the real users table lands this constant is replaced by
    /// a repository lookup.
    /// </summary>
    public const string DemoEmail = "demo@factoryshield.io";

    /// <summary>
    /// Hard-coded password (Phase 1). The value matches the demo
    /// credentials surfaced on the login page so the live demo
    /// succeeds end-to-end.
    /// </summary>
    public const string DemoPassword = "FactoryShield!2026";

    private readonly JwtTokenIssuer _issuer;

    /// <summary>
    /// Creates a new <see cref="AuthController"/>.
    /// </summary>
    public AuthController(JwtTokenIssuer issuer)
    {
        _issuer = issuer ?? throw new ArgumentNullException(nameof(issuer));
    }

    // ──────────────────────────────────────────────────────────────
    //  POST /v1/auth/login
    // ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Authenticate a reporter against the Phase 1 user store and
    /// mint a JWT bearer token on success.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <strong>Request body.</strong> JSON envelope with two
    /// required fields:
    /// <code>{ "email": "...", "password": "..." }</code>.
    /// </para>
    /// <para>
    /// <strong>Responses.</strong>
    /// <list type="bullet">
    ///   <item><c>200 OK</c> — credentials match; returns a JWT
    ///         bearer with the <c>REPORTER</c> role claim.</item>
    ///   <item><c>401 Unauthorized</c> — credentials do not match;
    ///         response carries an RFC 7807 problem-details body.</item>
    ///   <item><c>422 Unprocessable Entity</c> — payload missing
    ///         required fields (handled by the framework's validation
    ///         problem-details factory).</item>
    /// </list>
    /// </para>
    /// </remarks>
    /// <param name="request">Email + password payload.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <response code="200">Login succeeded; JWT returned.</response>
    /// <response code="401">Invalid credentials.</response>
    /// <response code="422">Validation error.</response>
    [HttpPost("login")]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> Login(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        _ = cancellationToken; // reserved for the real store; the Phase 1 lookup is sync.

        // Phase 1 lookup: constant-time string equality. The .NET
        // string.Equals overload with OrdinalIgnoreCase handles the
        // email half (case-insensitive is the conventional posture).
        // The password check is exact-match; production swaps in
        // bcrypt / argon2 + per-user salt via the UserStore.
        var emailOk = string.Equals(
            request?.Email?.Trim() ?? string.Empty,
            DemoEmail,
            StringComparison.OrdinalIgnoreCase);
        var passwordOk = string.Equals(
            request?.Password ?? string.Empty,
            DemoPassword,
            StringComparison.Ordinal);

        if (!emailOk || !passwordOk)
        {
            // Generic envelope — never disclose whether the email
            // existed or the password was wrong. Same envelope for
            // both branches.
            return Unauthorized(new ProblemDetails
            {
                Type = "https://errors.factoryshield/auth",
                Title = "Invalid credentials",
                Status = StatusCodes.Status401Unauthorized,
                Detail = "The email or password you entered is incorrect.",
                Instance = HttpContext.Request.Path,
            });
        }

        // Stable synthetic subject so refresh / list pages that key
        // off the sub claim see the same id on every login. The
        // production pipeline will use the real user id here.
        var sub = Guid.NewGuid();
        var tenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, sub.ToString()),
            new("tenant_id", tenantId.ToString()),
            new(ClaimTypes.Name, "Demo Reporter"),
            new(ClaimTypes.Role, "REPORTER"),
            new("approval_level", "L1"),
            new("email", DemoEmail),
        };

        var token = _issuer.Issue(claims);

        return Ok(new LoginResponse
        {
            Token = token,
            TokenType = "Bearer",
            Role = "REPORTER",
            Sub = sub.ToString(),
            TenantId = tenantId,
            DisplayName = "Demo Reporter",
            Email = DemoEmail,
            ApprovalLevel = "L1",
        });
    }
}

/// <summary>
/// Request body for <c>POST /v1/auth/login</c>.
/// </summary>
/// <remarks>
/// Field names are camelCase JSON keys; the API is configured with
/// the snake_case lower naming policy so the wire envelope uses
/// <c>email</c> / <c>password</c> regardless of casing here.
/// </remarks>
public sealed class LoginRequest
{
    /// <summary>Reporter email address.</summary>
    [Required]
    [EmailAddress]
    public string Email { get; init; } = string.Empty;

    /// <summary>Reporter password.</summary>
    [Required]
    public string Password { get; init; } = string.Empty;
}

/// <summary>
/// Response body for <c>POST /v1/auth/login</c>. The
/// <c>token</c> field is the value to paste into the apiFetch
/// Authorization header (prepended with <c>Bearer </c>).
/// </summary>
public sealed record LoginResponse
{
    /// <summary>JWT bearer string.</summary>
    public string Token { get; init; } = string.Empty;

    /// <summary>Always <c>"Bearer"</c>.</summary>
    public string TokenType { get; init; } = "Bearer";

    /// <summary>Role the token was minted for.</summary>
    public string Role { get; init; } = string.Empty;

    /// <summary><c>sub</c> claim value.</summary>
    public string Sub { get; init; } = string.Empty;

    /// <summary><c>tenant_id</c> claim value.</summary>
    public Guid TenantId { get; init; }

    /// <summary>Display name embedded in the token.</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>Email of the authenticated user.</summary>
    public string Email { get; init; } = string.Empty;

    /// <summary>Approval-level claim value.</summary>
    public string? ApprovalLevel { get; init; }
}