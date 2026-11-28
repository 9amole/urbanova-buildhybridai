using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Urbanova.Application.Auth;
using Urbanova.Domain;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Organizations;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Auth;

/// <summary>
/// Phase 3 auth wiring: IdentityCore + EF stores, JWT Bearer, fallback + RBAC project policies.
/// Requires persistence (AppDbContext) to be registered first.
/// Key policy: explicit Jwt:Key wins; otherwise Development gets an ephemeral
/// session key (warning — set a persistent secret via user-secrets); non-Development
/// without a key fails fast with a clear error.
/// </summary>
public static class AuthDependencyInjection
{
    public static void AddUrbanovaAuth(
        IServiceCollection services,
        IConfiguration config,
        IHostEnvironment env)
    {
        var passwordResetSection = config.GetSection(PasswordResetOptions.SectionName);
        services.Configure<PasswordResetOptions>(passwordResetSection);
        var passwordReset = passwordResetSection.Get<PasswordResetOptions>() ?? new PasswordResetOptions();
        passwordReset.Validate(
            env,
            !string.IsNullOrWhiteSpace(passwordResetSection[nameof(PasswordResetOptions.UrlTemplate)]));

        var invitationSection = config.GetSection(InvitationOptions.SectionName);
        services.Configure<InvitationOptions>(invitationSection);
        var invitationOptions = invitationSection.Get<InvitationOptions>() ?? new InvitationOptions();
        invitationOptions.Validate(
            env,
            !string.IsNullOrWhiteSpace(invitationSection[nameof(InvitationOptions.UrlTemplate)]));

        services.Configure<JwtOptions>(config.GetSection(JwtOptions.SectionName));
        var jwt = config.GetSection(JwtOptions.SectionName).Get<JwtOptions>() ?? new JwtOptions();

        if (string.IsNullOrWhiteSpace(jwt.Key))
        {
            if (!env.IsDevelopment())
                throw new InvalidOperationException("Configure Jwt:Key with a persistent secret of at least 32 UTF-8 bytes.");
            jwt.Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            Console.WriteLine("[Urbanova] Jwt:Key is not configured; using an ephemeral Development key. Configure a persistent key for stable sessions and AI project linking.");
        }
        else if (Encoding.UTF8.GetBytes(jwt.Key).Length < 32)
        {
            throw new InvalidOperationException("Jwt:Key must be at least 256 bits (32 bytes when UTF-8 encoded).");
        }

        // Persist the resolved key so TokenService + validation share it (covers ephemeral dev keys).
        services.Configure<JwtOptions>(o =>
        {
            o.Issuer = jwt.Issuer;
            o.Audience = jwt.Audience;
            o.Key = jwt.Key;
            o.AccessTokenMinutes = jwt.AccessTokenMinutes;
            o.RefreshTokenDays = jwt.RefreshTokenDays;
        });

        services.AddIdentityCore<UrbanovaIdentityUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                o.Password.RequiredLength = 8;
                // Keep default strength (upper/lower/digit/non-alphanumeric); PRD roles arrive later.
                // VULN-001: per-account brute-force backstop (rate limiting is per-IP in Program.cs).
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = jwt.Issuer,
                    ValidAudience = jwt.Audience,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
                    ClockSkew = TimeSpan.FromMinutes(2),
                };

                // Every protected request revalidates the account lifecycle and the session
                // row behind the token's sid. This is what makes logout, suspension,
                // deactivation and revoked memberships effective for already-issued JWTs.
                o.Events = new JwtBearerEvents
                {
                    OnTokenValidated = ValidateLiveSessionAsync,
                };
            });

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build())
            .AddPolicy(PlatformAdminPolicy, p => p
                .RequireAuthenticatedUser()
                .RequireClaim(AuthClaimTypes.PlatformAdmin, "true"))
            .AddPolicy(MustOwnProjectHandler.PolicyName, p => p
                .RequireAuthenticatedUser()
                .AddRequirements(new MustOwnProjectRequirement()))
            .AddPolicy(MustEditProjectHandler.PolicyName, p => p
                .RequireAuthenticatedUser()
                .AddRequirements(new MustEditProjectRequirement()))
            .AddPolicy(MustViewProjectHandler.PolicyName, p => p
                .RequireAuthenticatedUser()
                .AddRequirements(new MustViewProjectRequirement()));

        // Google Sign-In (dedicated config; safe-disabled when GoogleAuth:ClientIds is empty).
        // No Google client secret; no fallback to Jwt:Key / AiEngine:BridgeKey / AiEngineService:ServiceKey.
        var googleAuthSection = config.GetSection(GoogleAuthOptions.SectionName);
        services.Configure<GoogleAuthOptions>(googleAuthSection);
        var googleAuth = googleAuthSection.Get<GoogleAuthOptions>() ?? new GoogleAuthOptions();
        ValidateGoogleAuth(googleAuth, env);
        services.AddMemoryCache();
        services.AddHttpClient(GoogleIdTokenVerifier.GoogleJwksHttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        })
            // F-12: dedicated Google JWKS handler NEVER follows redirects; a 3xx fails closed.
            // Not configurable: no setting can re-enable automatic redirects on this client.
            .ConfigurePrimaryHttpMessageHandler(CreateGoogleJwksHandler);
        // Singleton: thread-safe JWKS cache + single-flight refresh; depends only on singletons.
        services.AddSingleton<IGoogleTokenVerifier, GoogleIdTokenVerifier>();

        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IProjectAccessChecker, ProjectAccessChecker>();
        services.AddScoped<IAuthorizationHandler, MustOwnProjectHandler>();
        services.AddScoped<IAuthorizationHandler, MustEditProjectHandler>();
        services.AddScoped<IAuthorizationHandler, MustViewProjectHandler>();
    }

    /// <summary>
    /// F-12: dedicated handler for the GoogleJwks client. Automatic redirects are hard-disabled
    /// (not re-enableable by configuration); a redirect response fails closed with a sanitized
    /// stable error. No token or JWKS content is ever followed to another host.
    /// </summary>
    public static HttpMessageHandler CreateGoogleJwksHandler() => new HttpClientHandler { AllowAutoRedirect = false };

    /// <summary>
    /// Google Sign-In configuration validation. Safe-disabled (empty ClientIds) never throws.
    /// JWKS endpoint must be absolute HTTPS; production (non-Development, non-Testing) must use the
    /// official Google JWKS host unless a test-only override is used. Errors never echo secrets.
    /// </summary>
    private static void ValidateGoogleAuth(GoogleAuthOptions googleAuth, IHostEnvironment env)
    {
        if (googleAuth.MaxTokenAgeMinutes <= 0)
            throw new InvalidOperationException("GoogleAuth:MaxTokenAgeMinutes must be a positive number of minutes.");

        if (string.IsNullOrWhiteSpace(googleAuth.JwksUri))
            throw new InvalidOperationException("GoogleAuth:JwksUri must be an absolute HTTPS URI.");

        if (!Uri.TryCreate(googleAuth.JwksUri.Trim(), UriKind.Absolute, out var jwksUri)
            || !string.Equals(jwksUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("GoogleAuth:JwksUri must be an absolute HTTPS URI.");

        // Production must use the official Google JWKS host; any non-official override is test-only.
        var officialHost = string.Equals(
            jwksUri.Host, GoogleAuthOptions.OfficialGoogleJwksHost, StringComparison.OrdinalIgnoreCase);
        var testOnlyEnvironment = env.IsDevelopment() || env.IsEnvironment("Testing");
        if (!officialHost && !testOnlyEnvironment && googleAuth.IsConfigured)
            throw new InvalidOperationException(
                "GoogleAuth:JwksUri must use the official Google JWKS host in production " +
                "(https://www.googleapis.com/oauth2/v3/certs); non-official overrides are test-only.");
    }

    public const string PlatformAdminPolicy = "PlatformAdmin";

    /// <summary>
    /// Session-bound live authorization: a cryptographically valid token is still rejected
    /// when the account is no longer active/verified or when its refresh-token session row
    /// has been revoked or expired. Queries are read-only and scoped to the request.
    /// </summary>
    private static async Task ValidateLiveSessionAsync(TokenValidatedContext context)
    {
        try
        {
            var principal = context.Principal;
            var userId = ParseGuid(
                principal?.FindFirstValue(JwtRegisteredClaimNames.Sub)
                ?? principal?.FindFirstValue(ClaimTypes.NameIdentifier));
            var sessionId = ParseGuid(principal?.FindFirstValue(AuthClaimTypes.SessionId) ?? principal?.FindFirstValue(ClaimTypes.Sid));

            if (userId is null || sessionId is null)
            {
                context.Fail("The access token is not bound to a live session.");
                return;
            }

            var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();

            var identity = await db.Users
                .AsNoTracking()
                .Where(u => u.Id == userId.Value)
                .Select(u => new { u.Status, u.RequiresEmailVerification })
                .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

            if (identity is null
                || identity.RequiresEmailVerification
                || identity.Status != AccountStatus.Active)
            {
                context.Fail("The account is not active.");
                return;
            }

            // The Domain mirror can be absent for legacy/system rows; when present it must
            // also be active, so either row can suspend the account.
            var domainStatus = await db.DomainUsers
                .AsNoTracking()
                .Where(u => u.Id == userId.Value)
                .Select(u => (AccountStatus?)u.Status)
                .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

            if (domainStatus.HasValue && domainStatus.Value != AccountStatus.Active)
            {
                context.Fail("The account is not active.");
                return;
            }

            var now = DateTimeOffset.UtcNow;
            var sessionIsLive = await db.RefreshTokens
                .AsNoTracking()
                .AnyAsync(r => r.Id == sessionId.Value
                               && r.UserId == userId.Value
                               && r.RevokedAt == null
                               && r.ExpiresAt > now,
                    context.HttpContext.RequestAborted);

            if (!sessionIsLive)
            {
                context.Fail("The session has been revoked or expired.");
            }
        }
        catch (OperationCanceledException) when (context.HttpContext.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // A database failure must fail closed: never accept a token whose live
            // authorization state cannot be verified.
            context.Fail("The session could not be validated.");
        }
    }

    /// <summary>RFC 7807 401 for missing, invalid, expired or revoked sessions.</summary>
    private static Task WriteUnauthorizedAsync(JwtBearerChallengeContext context)
    {
        context.HandleResponse();
        return WriteProblemAsync(
            context.HttpContext,
            StatusCodes.Status401Unauthorized,
            "UNAUTHORIZED",
            "Authentication is required or the session is no longer valid.");
    }

    /// <summary>RFC 7807 403 for authenticated callers without the required permission.</summary>
    private static Task WriteForbiddenAsync(ForbiddenContext context) =>
        WriteProblemAsync(
            context.HttpContext,
            StatusCodes.Status403Forbidden,
            "FORBIDDEN",
            "You do not have permission to perform this operation.");

    private static Task WriteProblemAsync(HttpContext context, int status, string code, string detail)
    {
        if (context.Response.HasStarted)
            return Task.CompletedTask;

        var problem = new ProblemDetails
        {
            Type = $"https://urbanova.local/errors/{code.ToLowerInvariant()}",
            Title = code,
            Status = status,
            Detail = detail,
            Instance = context.Request.Path,
        };
        problem.Extensions["traceId"] = context.TraceIdentifier;
        problem.Extensions["code"] = code;

        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";
        return context.Response.WriteAsJsonAsync(problem);
    }

    private static Guid? ParseGuid(string? value) =>
        Guid.TryParse(value, out var id) ? id : null;
}
