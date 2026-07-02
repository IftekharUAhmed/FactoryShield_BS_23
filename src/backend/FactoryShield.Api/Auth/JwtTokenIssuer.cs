using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace FactoryShield.Api.Auth;

/// <summary>
/// Mints HS256-signed JWT bearer tokens using the same issuer /
/// audience / signing-key configuration the
/// <see cref="Microsoft.AspNetCore.Authentication.JwtBearer"/> pipeline
/// validates with. Registered as a singleton in
/// <c>Program.cs</c> so the same key signs and validates.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Single source of truth.</strong> The constructor copies
/// the three values out of <c>IConfiguration</c> at startup. A
/// separate configuration source cannot change the values mid-run
/// without restarting the process; this is intentional — the
/// developer-experience test endpoint can never end up signing
/// tokens the bearer pipeline cannot later validate.
/// </para>
/// <para>
/// <strong>Dev-only by design.</strong> Production deployments
/// configure issuer, audience, and a strong signing key through
/// the <c>Jwt</c> config section (env vars in K8s / App Service).
/// The hard-coded fallback string in <c>Program.cs</c> is a guard
/// for local <c>dotnet run</c>; it is intentionally weak so it
/// triggers loud configuration warnings on any non-dev environment.
/// </para>
/// </remarks>
public sealed class JwtTokenIssuer
{
    private const string SigningAlgorithm = SecurityAlgorithms.HmacSha256;

    private readonly string _issuer;
    private readonly string _audience;
    private readonly SigningCredentials _credentials;

    /// <summary>
    /// Creates a new <see cref="JwtTokenIssuer"/>.
    /// </summary>
    /// <param name="issuer"><c>iss</c> claim value.</param>
    /// <param name="audience"><c>aud</c> claim value.</param>
    /// <param name="signingKey">
    /// HS256 signing key. Must be at least 32 characters (256 bits)
    /// once encoded as UTF-8 bytes to satisfy
    /// <see cref="SymmetricSecurityKey"/>'s minimum length rule.
    /// </param>
    public JwtTokenIssuer(string issuer, string audience, string signingKey)
    {
        if (string.IsNullOrWhiteSpace(issuer))
            throw new ArgumentException("Issuer must be provided.", nameof(issuer));
        if (string.IsNullOrWhiteSpace(audience))
            throw new ArgumentException("Audience must be provided.", nameof(audience));
        if (string.IsNullOrWhiteSpace(signingKey))
            throw new ArgumentException("Signing key must be provided.", nameof(signingKey));

        _issuer = issuer;
        _audience = audience;

        var keyBytes = Encoding.UTF8.GetBytes(signingKey);
        if (keyBytes.Length < 32)
        {
            throw new ArgumentException(
                "HS256 signing key must be at least 32 bytes once UTF-8 encoded.",
                nameof(signingKey));
        }

        _credentials = new SigningCredentials(
            new SymmetricSecurityKey(keyBytes),
            SigningAlgorithm);
    }

    /// <summary>
    /// Issues a JWT with the given claims, valid for the supplied
    /// lifetime.
    /// </summary>
    /// <param name="claims">Claims to embed in the token.</param>
    /// <param name="lifetime">
    /// Token lifetime. Defaults to 8 hours — long enough to cover an
    /// evening of dev work without forcing a re-login, short enough
    /// that a leaked token has limited blast radius.
    /// </param>
    /// <returns>The signed token as a JWT string.</returns>
    public string Issue(
        IEnumerable<Claim> claims,
        TimeSpan? lifetime = null)
    {
        ArgumentNullException.ThrowIfNull(claims);

        var now = DateTime.UtcNow;
        var validFor = lifetime ?? TimeSpan.FromHours(8);

        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            notBefore: now,
            expires: now.Add(validFor),
            signingCredentials: _credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
