using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace FactoryShield.Api.Filters;

/// <summary>
/// Pulls a named JWT claim into the action parameter, declaratively, via
/// the <see cref="FromClaimAttribute"/> marker. Implemented as an MVC
/// model binder so the framework resolves it before model validation.
/// </summary>
/// <remarks>
/// <para>
/// The marker <see cref="FromClaimAttribute"/> returns
/// <see cref="BindingSource.Special"/> so the framework tags the
/// parameter's binding source. <see cref="FromClaimModelBinderProvider"/>
/// checks that signal and routes the parameter through this binder.
/// The binder then reflects on the action parameter to recover the
/// claim name (which the attribute stores in <c>ClaimType</c>) and
/// looks it up on <c>HttpContext.User</c>.
/// </para>
/// </remarks>
public sealed class FromClaimModelBinder : IModelBinder
{
    /// <inheritdoc />
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        ArgumentNullException.ThrowIfNull(bindingContext);

        var claimName = ResolveClaimName(bindingContext);
        if (string.IsNullOrWhiteSpace(claimName))
        {
            bindingContext.Result = ModelBindingResult.Failed();
            return Task.CompletedTask;
        }

        var user = bindingContext.HttpContext.User;

        // Anonymous requests leave nullable parameters as null; the
        // [Authorize] filter returns 401 before the action runs.
        //
        // PHASE 1 JWT-CLAIM REMAPPING FALLBACK.
        //
        // ASP.NET Core's <see cref="JwtSecurityTokenHandler"/> defaults
        // <see cref="JwtSecurityTokenHandler.DefaultMapInboundClaims"/>
        // to <c>true</c>. When that flag is on, inbound JWT claim
        // names are mapped onto the WS-Federation / SAML style
        // <c>ClaimTypes.*</c> URIs — e.g. <c>"sub"</c> becomes
        // <c>http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier</c>.
        //
        // That mapping is invisible to a <c>FindFirst("sub")</c>
        // lookup, so an action parameter annotated with
        // <c>[FromClaim("sub")]</c> would resolve to <c>null</c>
        // while the JWT clearly contains a <c>sub</c>. The downstream
        // query then filters by <c>Guid.Empty</c> (for non-nullable
        // <c>Guid</c> parameters) or by <c>null</c> (for nullable
        // <c>Guid?</c> parameters), and the reporter's submissions
        // vanish from every dashboard list endpoint — the row lands
        // in the DB under one identity, the GET asks for a
        // different one.
        //
        // We do TWO things to stay correct in the face of that flag:
        //
        //   1. Program.cs disables <c>MapInboundClaims</c> on the
        //      <see cref="JwtBearerOptions"/> so the inbound claim
        //      keeps its short JWT name (preferred posture — the
        //      Industry-recommended fix).
        //
        //   2. As belt-and-braces defence-in-depth, this binder also
        //      checks the legacy <see cref="ClaimTypes"/> URI when
        //      the short-name lookup comes back empty. Without this
        //      fallback, a future refactor that re-enables the
        //      inbound mapping (or a third-party middleware that
        //      re-maps claims) would silently break every
        //      <c>[FromClaim("sub")]</c> / <c>[FromClaim("tenant_id")]</c>
        //      site in the codebase — exactly the failure mode that
        //      caused the GET /v1/me/incidents table to render
        //      empty after a successful POST /v1/incidents.
        var raw = ResolveClaimValue(user, claimName);

        if (string.IsNullOrEmpty(raw))
        {
            bindingContext.Result = ModelBindingResult.Success(null);
            return Task.CompletedTask;
        }

        var targetType = Nullable.GetUnderlyingType(bindingContext.ModelType)
            ?? bindingContext.ModelType;

        try
        {
            object? converted = targetType == typeof(Guid)
                ? Guid.Parse(raw)
                : targetType == typeof(string)
                    ? raw
                    : Convert.ChangeType(raw, targetType);

            bindingContext.Result = ModelBindingResult.Success(converted);
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            bindingContext.ModelState.TryAddModelError(
                bindingContext.ModelName,
                $"Claim '{claimName}' could not be parsed as {targetType.Name}.");
            bindingContext.Result = ModelBindingResult.Failed();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Looks up the claim value on the principal, tolerating both the
    /// short JWT claim name (e.g. <c>"sub"</c>, <c>"tenant_id"</c>) and
    /// the legacy <see cref="ClaimTypes"/> URI that the
    /// <see cref="System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler"/>
    /// may have remapped it to (when
    /// <see cref="System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler.DefaultMapInboundClaims"/>
    /// is left at its default <c>true</c>).
    /// </summary>
    /// <param name="user">Authenticated <see cref="ClaimsPrincipal"/>.</param>
    /// <param name="claimName">
    /// Short JWT claim name the action parameter asked for (the
    /// <see cref="FromClaimAttribute.ClaimType"/>).
    /// </param>
    /// <returns>
    /// The raw claim string, or <c>null</c> if the principal has no
    /// such claim under either name. Callers downstream treat the
    /// null as "claim missing" and surface a 401 / leave nullable
    /// parameters at null.
    /// </returns>
    private static string? ResolveClaimValue(ClaimsPrincipal? user, string claimName)
    {
        if (user?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        // Primary lookup — short JWT name (e.g. "sub", "tenant_id").
        // This is the path that fires when MapInboundClaims is
        // disabled in Program.cs (the preferred posture).
        var direct = user.FindFirst(claimName)?.Value;
        if (!string.IsNullOrEmpty(direct))
        {
            return direct;
        }

        // Fallback — legacy ClaimTypes URI. The mapping table is
        // small (sub, email, name, given_name, family_name, …) so
        // we cover the few FactoryShield actually uses via
        // [FromClaim]. A non-exhaustive catch-all is acceptable
        // because the only known mappings are the short JWT names
        // we already passed in.
        var legacyUri = claimName switch
        {
            "sub" => ClaimTypes.NameIdentifier,
            "email" => ClaimTypes.Email,
            "name" => ClaimTypes.Name,
            // Custom FactoryShield claims (tenant_id, approval_level,
            // approver_role, resolver_role) are NOT in the default
            // mapping table — they survive the inbound remap
            // untouched. The short-name lookup above is sufficient.
            _ => null,
        };

        if (legacyUri is null)
        {
            return null;
        }

        return user.FindFirst(legacyUri)?.Value;
    }

    /// <summary>
    /// Resolves the claim name for the parameter being bound. We
    /// recover it by reflecting on the action method's parameter
    /// list and matching the parameter name against the
    /// <see cref="FromClaimAttribute"/> declared on it.
    /// </summary>
    /// <remarks>
    /// ASP.NET Core's MVC binding pipeline does not directly expose
    /// the <see cref="FromClaimAttribute"/> instance on
    /// <see cref="ModelBindingContext"/>, so we walk the current
    /// <see cref="Microsoft.AspNetCore.Mvc.ActionContext"/> action
    /// descriptor instead. This is a per-request reflection walk —
    /// cheap enough for the Phase 1 traffic profile, and it keeps
    /// the binder provider self-contained (no dependency on
    /// <c>BindingMetadataProvider</c>, which the .NET 10 runtime
    /// has moved out of the public surface).
    /// </remarks>
    /// <param name="bindingContext">Active model-binding context.</param>
    /// <returns>
    /// The claim name declared on the parameter's
    /// <see cref="FromClaimAttribute"/>, or <c>null</c> if the
    /// parameter is not decorated with that attribute (the binder
    /// rejects such parameters via
    /// <see cref="ModelBindingResult.Failed"/>).
    /// </returns>
    private static string? ResolveClaimName(ModelBindingContext bindingContext)
    {
        var actionContext = bindingContext.ActionContext;
        var parameterName = bindingContext.FieldName;

        var parameterDescriptor = actionContext.ActionDescriptor.Parameters
            .FirstOrDefault(p => string.Equals(p.Name, parameterName, StringComparison.Ordinal));

        if (parameterDescriptor is null)
        {
            return null;
        }

        // For controller-based actions the parameter descriptor is
        // a `Microsoft.AspNetCore.Mvc.Controllers.ControllerParameterDescriptor`,
        // which exposes the underlying `System.Reflection.ParameterInfo`.
        // Minimal APIs use a different descriptor type that does not
        // expose reflection — in that case FromClaim is unused
        // (the attribute targets action parameters on MVC controllers
        // by design) and we return null so the binder falls through.
        if (parameterDescriptor is not Microsoft.AspNetCore.Mvc.Controllers.ControllerParameterDescriptor controllerParam)
        {
            return null;
        }

        var attr = controllerParam.ParameterInfo
            .GetCustomAttributes(typeof(FromClaimAttribute), inherit: false)
            .OfType<FromClaimAttribute>()
            .FirstOrDefault();

        return attr?.ClaimType;
    }
}

/// <summary>
/// <see cref="IModelBinderProvider"/> that wires <see cref="FromClaimModelBinder"/>
/// to action parameters marked with <see cref="FromClaimAttribute"/>.
/// </summary>
/// <remarks>
/// <para>
/// The framework stamps <see cref="ModelMetadata.BinderModelName"/> on any
/// parameter that carries an <see cref="IBindingSourceMetadata"/> binding-source
/// attribute. <see cref="FromClaimAttribute"/> returns
/// <see cref="BindingSource.Special"/>; this provider is the matching binder
/// that resolves the claim into the parameter value. We also restrict the
/// provider to parameter metadata so we do not hijack body / query / header
/// binding for unrelated parameters.
/// </para>
/// </remarks>
public sealed class FromClaimModelBinderProvider : IModelBinderProvider
{
    /// <inheritdoc />
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Only inspect action parameters (not body model properties,
        // query-string entries, route values, etc.). FromClaim lives
        // on action signatures only — letting the provider walk
        // every binding source would silently intercept unrelated
        // model-binding traffic.
        if (context.Metadata.MetadataKind != ModelMetadataKind.Parameter)
        {
            return null;
        }

        // Only route parameters that declared a binding source via
        // IBindingSourceMetadata. This is the universal signal that
        // the parameter has an attribute marker on it — and since
        // FromClaimAttribute is the only attribute in this assembly
        // that uses BindingSource.Special, a Special-bound parameter
        // is ours. (Built-in [FromQuery] / [FromHeader] / [FromRoute]
        // / [FromBody] attributes use their own dedicated sources —
        // Query / Header / Path / Body — so they never reach this
        // branch.)
        if (context.Metadata.BindingSource != BindingSource.Special)
        {
            return null;
        }

        return new FromClaimModelBinder();
    }
}

/// <summary>
/// MVC binding source that pulls a named JWT claim into the action
/// parameter. Avoids the boilerplate of <c>User.FindFirstValue(...)</c>
/// in every action.
/// </summary>
/// <remarks>
/// <para>
/// Returns <see cref="BindingSource.Special"/> so the framework
/// distinguishes the parameter from the built-in sources (Query,
/// Header, Route, Body, Form). <see cref="FromClaimModelBinderProvider"/>
/// inspects this binding source at binder-resolution time and routes
/// matching parameters through <see cref="FromClaimModelBinder"/>,
/// which pulls the value from <c>HttpContext.User.FindFirst(claimName)</c>.
/// </para>
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false)]
public sealed class FromClaimAttribute : Attribute, IBindingSourceMetadata
{
    /// <summary>Initialises a new <see cref="FromClaimAttribute"/>.</summary>
    /// <param name="claimType">JWT claim type (e.g., <c>"sub"</c>).</param>
    public FromClaimAttribute(string claimType)
    {
        ClaimType = claimType ?? throw new ArgumentNullException(nameof(claimType));
    }

    /// <summary>JWT claim type to read.</summary>
    public string ClaimType { get; }

    /// <inheritdoc />
    public BindingSource BindingSource => BindingSource.Special;
}