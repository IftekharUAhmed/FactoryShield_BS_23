using System.Reflection;
using System.Text;
using FactoryShield.Api.Filters;
using FactoryShield.Api.Middleware;
using FactoryShield.Application.Common.Abstractions.Persistence;
using FactoryShield.Application.Common.Abstractions.Persistence.Repositories;
using FactoryShield.Infrastructure.Data;
using FactoryShield.Infrastructure.Persistence;
using FactoryShield.Infrastructure.Persistence.Repositories;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

// ──────────────────────────────────────────────────────────────
//  Persistence (Infrastructure)
// ──────────────────────────────────────────────────────────────
builder.Services.AddDbContext<FactoryShieldDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

// Unit-of-work and repositories are scoped to match the DbContext lifetime
// so a single request uses a single change tracker / transaction.
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();
builder.Services.AddScoped<ICaseRepository, CaseRepository>();

// ──────────────────────────────────────────────────────────────
//  Application — MediatR + FluentValidation
// ──────────────────────────────────────────────────────────────
// MediatR scans the Application assembly for IRequest / IRequestHandler
// implementations; this is the only registration needed for new
// commands / queries to be picked up automatically.
builder.Services.AddMediatR(cfg =>
{
    cfg.RegisterServicesFromAssembly(
        Assembly.Load("FactoryShield.Application"));

    // Open-generic pipeline behavior — runs every registered
    // IValidator<TRequest> against the incoming request BEFORE the
    // handler executes. Surfaces failures as FluentValidation's
    // ValidationException, which GlobalExceptionMiddleware translates
    // to HTTP 422.
    cfg.AddOpenBehavior(
        typeof(FactoryShield.Application.Common.Behaviors.ValidationBehavior<,>));
});

// FluentValidation: register all validators in the Application assembly
// and plug the validation pipeline into MVC so model binding fails fast
// on bad input. The MediatR pipeline behavior bridge ensures command
// validators run before handlers.
builder.Services.AddValidatorsFromAssembly(
    Assembly.Load("FactoryShield.Application"));

// ──────────────────────────────────────────────────────────────
//  API — MVC + Swagger
// ──────────────────────────────────────────────────────────────
builder.Services
    .AddControllers(options =>
    {
        // Surface [FromClaim]-annotated parameters via our custom binder.
        // The binder provider inspects `BindingSource.Special` (the
        // source our `FromClaimAttribute` returns) and reflects on the
        // action parameter to recover the claim name declared on the
        // attribute. Routes the parameter through `FromClaimModelBinder`,
        // which pulls the value from `HttpContext.User.FindFirst(claimName)`.
        options.ModelBinderProviders.Insert(0, new FromClaimModelBinderProvider());
    })
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy =
            System.Text.Json.JsonNamingPolicy.SnakeCaseLower;
        options.JsonSerializerOptions.DictionaryKeyPolicy =
            System.Text.Json.JsonNamingPolicy.SnakeCaseLower;

        // Bind string enum values from JSON (e.g., "SAFETY") onto
        // .NET enums. We use SnakeCaseUpper to match the wire contract
        // documented in the comments on each Domain enum
        // (UPPER_SNAKE_CASE). Without this converter the deserializer
        // can only handle integer enum members and rejects string
        // values such as "SAFETY" with
        // "The JSON value could not be converted to …IncidentCategory."
        // which trips the InvalidModelStateResponseFactory above and
        // surfaces as HTTP 422 "The command field is required" once
        // the entire body fails to bind.
        options.JsonSerializerOptions.Converters.Add(
            new System.Text.Json.Serialization.JsonStringEnumConverter(
                System.Text.Json.JsonNamingPolicy.SnakeCaseUpper,
                allowIntegerValues: true));
    });

// Return RFC 7807 problem-details for automatic 400 responses so the
// GlobalExceptionMiddleware envelope is consistent for both
// framework-generated and manually-thrown failures.
builder.Services.Configure<Microsoft.AspNetCore.Mvc.ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var problem = new ValidationProblemDetails(context.ModelState)
        {
            Type = "https://errors.factoryshield/validation",
            Title = "Validation failed",
            Status = StatusCodes.Status422UnprocessableEntity,
            Detail = "One or more fields failed validation.",
            Instance = context.HttpContext.Request.Path,
        };

        // Echo correlation id when present.
        if (context.HttpContext.Request.Headers.TryGetValue(
            "X-Correlation-Id", out var correlationId))
        {
            problem.Extensions["correlationId"] = correlationId.ToString();
        }

        return new UnprocessableEntityObjectResult(problem)
        {
            ContentTypes = { "application/problem+json" },
        };
    };
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "FactoryShield API",
        Version = "v1",
        Description = "FactoryShield incident management API — Clean Architecture, CQRS, MediatR. " +
                      "Use GET /v1/auth/test-token?role=REPORTER (or SUPERVISOR / RESOLVER / " +
                      "COMPLIANCE_OFFICER) to mint a development JWT, then click the " +
                      "Authorize button above and paste `Bearer {token}`.",
    });

    // ── Schema-id disambiguation ─────────────────────────────────────────
    // Multiple response DTOs declare nested records of the SAME simple
    // name (e.g., `ClaimIncidentResponse.RoutingResponse`,
    // `EscalateIncidentResponse.RoutingResponse`,
    // `UpdateCapaStatusResponse.RoutingResponse`,
    // `RecordInvestigationResponse.SelectedByResponse` vs
    // `CreateCapaResponse.SelectedByResponse`, etc.).
    //
    // Swashbuckle's default schema-id generator collapses nested types to
    // their simple name, so two distinct CLR types compete for the same
    // schema-id and generation aborts with
    // `InvalidOperationException: Can't use schemaId "X" for type "Y".
    // The same schemaId is already used for type "Z"`.
    //
    // Replacing the generator with a fully-qualified resolver makes the
    // schema-id unique per CLR type (e.g.,
    // `FactoryShield.Api.Controllers.ClaimIncidentResponse_RoutingResponse`)
    // and unblocks `/swagger/v1/swagger.json`. The schema-id is only an
    // internal OpenAPI-document key; the wire shape is unaffected.
    options.CustomSchemaIds(static type =>
    {
        // Compose a unique, deterministic schema-id by recursively walking
        // the type's container chain and any open generic arguments. This
        // guarantees that two distinct CLR types — even nested records of
        // the same simple name (`ClaimIncidentResponse.RoutingResponse` vs
        // `EscalateIncidentResponse.RoutingResponse`), or two closed
        // generics over different marker types
        // (`Reclassification<CategoryValue, IncidentCategory>` vs
        // `Reclassification<SeverityValue, Severity>`) — never collide.
        //
        // Walking the declaring-type chain (rather than relying on
        // `type.FullName`, which uses '+' as the nested-type separator)
        // also avoids the namespace separator clash that Swashbuckle's
        // default generator mishandles.
        static string BuildId(Type t)
        {
            // Strip the generic arity marker (` `) so the resulting
            // schema-id is a valid OpenAPI component name.
            var localName = t.Name;
            var tickIndex = localName.IndexOf('`');
            if (tickIndex >= 0)
            {
                localName = localName[..tickIndex];
            }

            string prefix;
            if (t.IsNested && t.DeclaringType is not null)
            {
                prefix = BuildId(t.DeclaringType) + "_";
            }
            else if (t.Namespace is not null)
            {
                prefix = t.Namespace + ".";
            }
            else
            {
                prefix = string.Empty;
            }

            var head = prefix + localName;

            if (t.IsGenericType)
            {
                // Closed generic — append the argument schema-ids so two
                // closed generics over different argument types don't
                // collide (the head alone strips the arity and is not
                // unique by itself).
                var argIds = string.Join(
                    "_",
                    t.GetGenericArguments().Select(BuildId));
                return $"{head}_{argIds}";
            }

            return head;
        }

        return BuildId(type);
    });

    // JWT Bearer definition — adds the Authorize button to Swagger UI.
    // After authentication the bearer token is auto-attached to every
    // request the user issues from the "Try it out" panel.
    var bearerSchemeId = JwtBearerDefaults.AuthenticationScheme;
    var bearerScheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "JWT Bearer token. Format: `Bearer {token}`.",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Reference = new OpenApiReference
        {
            Id = bearerSchemeId,
            Type = ReferenceType.SecurityScheme,
        },
    };

    options.AddSecurityDefinition(bearerSchemeId, bearerScheme);

    // Require the bearer scheme on every operation by default; the
    // controller-level [AllowAnonymous] still takes precedence at
    // runtime because the framework's [Authorize] filter is the
    // authoritative gate, not the OpenAPI document.
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [bearerScheme] = Array.Empty<string>(),
    });
});

// ──────────────────────────────────────────────────────────────
//  Authentication / Authorization — JWT Bearer.
//
//  Configuration is sourced from the "Jwt" config section. When the
//  section is absent (e.g., a quick `dotnet run` with no
//  appsettings overrides), a development default is supplied so
//  `TestAuthController` can mint tokens that the SAME process
//  validates back. The dev key is intentionally weak — production
//  deployments MUST set `Jwt:Issuer`, `Jwt:Audience`, and
//  `Jwt:SigningKey` to a strong value via environment variables.
// ──────────────────────────────────────────────────────────────
var jwtSection = builder.Configuration.GetSection("Jwt");
var jwtIssuer = jwtSection["Issuer"] ?? "factoryshield-dev";
var jwtAudience = jwtSection["Audience"] ?? "factoryshield-clients";
var jwtSigningKey = jwtSection["SigningKey"]
    ?? "dev-only-signing-key-please-replace-in-production-32+chars";

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
    {
        // CRITICAL: keep the inbound JWT claim names as-issued.
        //
        // The default for `JwtSecurityTokenHandler.MapInboundClaims`
        // is `true`, which silently rewrites the standard JWT claim
        // names onto the WS-Federation / SAML style `ClaimTypes.*`
        // URIs. The most-cited casualty is `"sub"` →
        // `http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier`.
        //
        // When that mapping is on, `user.FindFirst("sub")` returns
        // null even though the JWT clearly contains `"sub"`. Action
        // parameters annotated with `[FromClaim("sub")]` therefore
        // resolve to `Guid.Empty` / `null`, and the dashboard list
        // endpoints filter by a never-matching identity — the row
        // lands in the DB under one user, the GET asks for another.
        //
        // Disabling the mapping here is the .NET-recommended fix
        // and the canonical posture for new ASP.NET Core
        // applications. (Defence-in-depth: the `FromClaimModelBinder`
        // also falls back to the legacy `ClaimTypes` URI when the
        // short-name lookup is empty, so a future change that
        // re-enables the mapping cannot silently break the
        // controller surface again.)
        options.MapInboundClaims = false;

        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtSigningKey)),
            ClockSkew = TimeSpan.FromMinutes(2),
        };
    });

builder.Services.AddAuthorization();

// Expose the resolved JWT config so the test-token endpoint can mint
// tokens against the same key the auth pipeline validates with.
builder.Services.AddSingleton(new FactoryShield.Api.Auth.JwtTokenIssuer(
    issuer: jwtIssuer,
    audience: jwtAudience,
    signingKey: jwtSigningKey));

// Idempotency-Key middleware (§1.5) needs a cache to replay responses
// against (route, identity, idempotency-key) for the 24-hour dedupe
// window. The Phase 1 storage is in-process IMemoryCache; a future
// migration swaps in a distributed cache (Redis / Postgres) without
// touching the middleware.
builder.Services.AddMemoryCache();

// ──────────────────────────────────────────────────────────────
//  CORS — permissive policy for local SPA development.
//
//  The React app runs at http://localhost:5173 (Vite dev server) and
//  talks to this API at http://localhost:5056. Browsers will block the
//  cross-origin POST /v1/incidents submission without an explicit
//  Access-Control-Allow-Origin response header. A permissive policy
//  (AllowAnyOrigin / AllowAnyMethod / AllowAnyHeader) is the right
//  posture for local demos and integration tests; production deploys
//  are expected to replace this with an allow-list of origins via
//  configuration before this code ships outside the dev tenant.
// ──────────────────────────────────────────────────────────────
builder.Services.AddCors(options =>
{
    options.AddPolicy("DevPermissiveCors", policy =>
    {
        policy
            .AllowAnyOrigin()
            .AllowAnyMethod()
            .AllowAnyHeader();
    });
});

// SLA Engine hosted service — scans cases + CAPAs on a fixed cadence
// and fires EscalationEvent rows for breached SLAs (Monitoring §7.3).
// Registered as a singleton hosted service; resolves a fresh DI scope
// per tick so the scoped DbContext is owned by exactly one tick at a
// time.
builder.Services.Configure<FactoryShield.Infrastructure.BackgroundServices.SlaEngineOptions>(
    builder.Configuration.GetSection(FactoryShield.Infrastructure.BackgroundServices.SlaEngineOptions.SectionName));
builder.Services.AddHostedService<FactoryShield.Infrastructure.BackgroundServices.SlaEngineBackgroundService>();

var app = builder.Build();

// ──────────────────────────────────────────────────────────────
//  HTTP request pipeline
// ──────────────────────────────────────────────────────────────

// Global exception handler FIRST so every downstream exception (including
// MVC binding, authorisation failures, controller logic) is translated
// to RFC 7807 problem-details before the response is committed.
app.UseMiddleware<GlobalExceptionMiddleware>();

// CORS middleware MUST run BEFORE routing / auth / endpoints so the
// browser's preflight OPTIONS requests get the Access-Control-Allow-*
// headers and the actual POST /v1/incidents submission is allowed to
// cross the localhost:5173 → localhost:5056 origin boundary.
app.UseCors("DevPermissiveCors");

// Idempotency-Key middleware (api-contracts §1.5) — replays cached
// responses for duplicate POST/PATCH/PUT/DELETE submissions. Runs
// AFTER the exception handler so a §1.5 conflict renders the
// canonical 409 envelope rather than 500. Runs BEFORE auth so a
// duplicate anonymous submission cannot hold a slot open while the
// identity provider is slow.
app.UseMiddleware<IdempotencyMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "FactoryShield API v1");
        c.DocumentTitle = "FactoryShield API — v1";
    });
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();