using FluentValidation;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi.Models;
using Serilog;
using System.Threading.RateLimiting;
using Urbanova.Api.Integration;
using Urbanova.Api.Middleware;
using Urbanova.Api.Services;
using Urbanova.Api.Swagger;
using Urbanova.Application.Analysis;
using Urbanova.Application.Auth;
using Urbanova.Application.Common;
using Urbanova.Application.Companies;
using Urbanova.Application.Costing;
using Urbanova.Application.Feedback;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Application.Organizations;
using Urbanova.Application.Platform;
using Urbanova.Application.Projects;
using Urbanova.Application.Scenarios;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
// Explicit runtime settings must take precedence over checkout-local defaults.
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

// --- Logging (Serilog -> console; sinks/file added in later phases) ---
builder.Host.UseSerilog((ctx, cfg) => cfg
    .ReadFrom.Configuration(ctx.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console());

// --- API baseline ---
// Reverse proxy header forwarding (X-Forwarded-For, X-Forwarded-Proto)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddControllers();
builder.Services.Configure<IntegrationSurfaceOptions>(
    builder.Configuration.GetSection(IntegrationSurfaceOptions.SectionName));
builder.Services.AddSingleton<IValidateOptions<IntegrationSurfaceOptions>, IntegrationSurfaceOptionsValidator>();
builder.Services.AddOptions<IntegrationSurfaceOptions>().ValidateOnStart();
builder.Services.AddHttpClient();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<Urbanova.Api.Workflow.WorkflowEngineClient>();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

// Server-owned Python pipeline settings (mode, cloud cover, hotspot thresholds, retry/timeout).
// Validated at startup even when persistence is not configured; no credentials or transport
// implementation are registered here. The public analysis request never supplies these values.
builder.Services.Configure<AiPipelineOptions>(
    builder.Configuration.GetSection(AiPipelineOptions.SectionName));
builder.Services.AddSingleton<IValidateOptions<AiPipelineOptions>, AiPipelineOptionsValidator>();
builder.Services.AddOptions<AiPipelineOptions>().ValidateOnStart();

// E1: private AI Engine service boundary. Registered always; validation applies whether or not
// the service is enabled. See docs/AI_ENGINE_SERVICE_E1_BASELINE.md (upstream AI SHA 8d42852).
Urbanova.Infrastructure.AiEngine.AiEngineDependencyInjection.AddAiEngineService(
    builder.Services, builder.Configuration);

// B5: binary artifact storage foundation. Configuration-driven provider selection (Local today,
// S3-compatible scaffolding for the future); metadata, authorization, retention and references
// stay in .NET. Registered independently of persistence, so CI smoke hosts validate it too.
Urbanova.Infrastructure.Storage.ArtifactStorageDependencyInjection.AddArtifactStorage(
    builder.Services, builder.Configuration);

// Swagger UI (Development only): JWT Bearer Authorize button wired for the API's tokens.
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "URBANOVA API",
        Version = "v1",
        Description = "URBANOVA Backend API — Module 1: Authentication, Accounts & Permissions.\n\n"
            + "### Quick Start & Execution Guide:\n"
            + "1. Click **Authorize** (top right) and paste your JWT `accessToken` (without the `Bearer ` prefix).\n"
            + "2. All requests are pre-configured with realistic example bodies and parameter IDs.\n"
            + "3. Click **Execute** on any endpoint to test it directly.",
    });
    // Register example shows only the fields a caller really needs (companyId stays
    // in the schema as an optional link, but is omitted from the sample placeholder).
    options.SchemaFilter<RegisterRequestSchemaFilter>();
    // Multi-step registration example: realistic personal + company payload with valid
    // allowed values (schema untouched, sample only).
    options.SchemaFilter<RegisterWithCompanyRequestSchemaFilter>();
    // Verify-email example: clearly non-usable placeholder token (the real value is the
    // single-use token from the delivered email).
    options.SchemaFilter<VerifyEmailRequestSchemaFilter>();
    // PR2 OTP/resend examples: fake example.com addresses and placeholder codes only.
    options.SchemaFilter<EmailOtpSchemaFilter>();
    // PR3 forgot/reset contracts: required non-nullable fields, write-only secrets, fake examples.
    options.SchemaFilter<PasswordResetSchemaFilter>();
    // Module 1 sample bodies and parameter descriptions
    options.SchemaFilter<Module1SchemaFilter>();
    // Domain enums documentation (integer values and member names)
    options.SchemaFilter<DomainEnumSchemaFilter>();
    // Auth validation responses: the real application/problem+json envelope (Auth-only).
    options.OperationFilter<AuthValidationOperationFilter>();
    // Module 1 operation summaries, descriptions and parameter defaults
    options.OperationFilter<Module1OperationFilter>();
    options.OperationFilter<Module2OperationFilter>();
    options.OperationFilter<Module3OperationFilter>();
    options.OperationFilter<Module5OperationFilter>();
    options.OperationFilter<Module10OperationFilter>();
    // Ordered tags so Module 1 controllers appear at the very top
    options.DocumentFilter<SwaggerTagOrderDocumentFilter>();
    // Public analysis endpoints: closed request/status contracts and the durable-submission response set.
    options.OperationFilter<PipelineAnalysisOperationFilter>();
    // Pipeline contract enums render with their exact JSON string names (HIGH/LOW/...).
    options.SchemaFilter<PipelineEnumSchemaFilter>();
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste your JWT accessToken here (without the 'Bearer ' prefix). Example: eyJhbGciOi...",
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        },
    });
});

// Brute-force backstop (VULN-001): per-IP fixed windows on the anonymous auth
// endpoints. Rejection is 429 (not the 503 default). Per-account lockout in
// Identity is the primary control; this blunts distributed guessing.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    static RateLimitPartition<string> PerIp(
        HttpContext context, int permits, TimeSpan? window = null) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = window ?? TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
    options.AddPolicy<string>("auth-register", context => PerIp(context, 10));
    options.AddPolicy<string>("auth-login", context => PerIp(context, 10));
    options.AddPolicy<string>("auth-refresh", context => PerIp(context, 30));
    // PR2: OTP verification 10/min/IP; resend 5/hour/IP. Account-specific OTP attempts,
    // cooldown and rolling-hour issuance limits are enforced transactionally in the database.
    options.AddPolicy<string>("auth-verify-otp", context => PerIp(context, 10));
    options.AddPolicy<string>("auth-resend-verification",
        context => PerIp(context, 5, TimeSpan.FromHours(1)));
    // PR3: forgot-password 5/hour/IP; reset-password 10/minute/IP. Account-specific cooldown,
    // rolling-hour issuance and token state are enforced transactionally in the database.
    options.AddPolicy<string>("auth-forgot-password",
        context => PerIp(context, 5, TimeSpan.FromHours(1)));
    options.AddPolicy<string>("auth-reset-password", context => PerIp(context, 10));

    // Module 1 organization invitations: creation/resend is deliberately tighter than
    // acceptance so an organization cannot be used as an email-bombing relay; acceptance is
    // limited to blunt token probing.
    options.AddPolicy<string>("organization-invitations",
        context => PerIp(context, 20, TimeSpan.FromHours(1)));
    options.AddPolicy<string>("organization-invitation-accept", context => PerIp(context, 20));

    // Disabled run endpoint: 10 requests/minute per authenticated subject (sub → name
    // identifier → remote IP for the never-served anonymous case), no queueing. Rejection is the
    // framework 429; the endpoint never executes beyond the limit.
    options.AddPolicy<string>(Urbanova.Api.Analysis.AnalysisRateLimitPartition.PolicyName, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            Urbanova.Api.Analysis.AnalysisRateLimitPartition.KeyFor(context),
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = Urbanova.Api.Analysis.AnalysisRateLimitPartition.PermitLimit,
                Window = Urbanova.Api.Analysis.AnalysisRateLimitPartition.Window,
                QueueLimit = 0,
                AutoReplenishment = true,
            }));
});

// --- CORS (frontend/) ---
// PR-1A: an explicit allow-list only. Cors:AllowedOrigins is the single source of truth for
// browser origins; Development additionally accepts loopback origins so the static Landing Page
// works from whatever local port it uses. A wildcard entry is never honoured: this policy allows
// credentials, and wildcard-origin plus credentials is invalid (and would expose every site to
// authenticated requests).
const string FrontendCorsPolicy = "Frontend";
var configuredCorsOrigins = (builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
    .Where(origin => !string.IsNullOrWhiteSpace(origin))
    .Select(origin => origin.Trim().TrimEnd('/'))
    .Where(origin => origin != "*")
    .ToHashSet(StringComparer.OrdinalIgnoreCase);
var developmentEnvironment = builder.Environment.IsDevelopment();

builder.Services.AddCors(options => options.AddPolicy(FrontendCorsPolicy, policy =>
{
    policy.SetIsOriginAllowed(origin =>
              configuredCorsOrigins.Contains(origin.TrimEnd('/'))
              || (developmentEnvironment && IsLocalDevelopmentOrigin(origin)))
          .AllowAnyHeader()
          .AllowAnyMethod()
          .AllowCredentials();
}));

// Development-only helper for the policy above: any origin whose host is this machine is
// accepted, so the Landing Page works from whatever static dev-server port is in use.
static bool IsLocalDevelopmentOrigin(string origin) =>
    Uri.TryCreate(origin, UriKind.Absolute, out var uri)
    && (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || uri.Host == "127.0.0.1"
        || uri.Host == "::1");

// Explicit validator registration (no reflection-based scanning by design).
builder.Services.AddScoped<IValidator<RegisterRequest>, RegisterRequestValidator>();
builder.Services.AddScoped<IValidator<RegisterWithCompanyRequest>, RegisterWithCompanyRequestValidator>();
builder.Services.AddScoped<IValidator<LoginRequest>, LoginRequestValidator>();
builder.Services.AddScoped<IValidator<GoogleLoginRequest>, GoogleLoginRequestValidator>();
builder.Services.AddScoped<IValidator<VerifyEmailRequest>, VerifyEmailRequestValidator>();
builder.Services.AddScoped<IValidator<VerifyEmailOtpRequest>, VerifyEmailOtpRequestValidator>();
builder.Services.AddScoped<IValidator<ResendVerificationRequest>, ResendVerificationRequestValidator>();
builder.Services.AddScoped<IValidator<ForgotPasswordRequest>, ForgotPasswordRequestValidator>();
builder.Services.AddScoped<IValidator<ResetPasswordRequest>, ResetPasswordRequestValidator>();
builder.Services.AddScoped<IValidator<ChangePasswordRequest>, ChangePasswordRequestValidator>();
builder.Services.AddScoped<IValidator<RefreshRequest>, RefreshRequestValidator>();
builder.Services.AddScoped<IValidator<CreateProjectRequest>, CreateProjectRequestValidator>(); // Phase 4
builder.Services.AddScoped<IValidator<UpdateProjectRequest>, UpdateProjectRequestValidator>();
builder.Services.AddScoped<IValidator<AnalyzeRequest>, AnalyzeRequestValidator>(); // Phase 7
builder.Services.AddScoped<IValidator<CreateScenarioRequest>, CreateScenarioRequestValidator>(); // Phase 8
builder.Services.AddScoped<IValidator<UpdateScenarioRequest>, UpdateScenarioRequestValidator>();
builder.Services.AddScoped<IValidator<CreateCostEstimateRequest>, CreateCostEstimateRequestValidator>(); // Phase 11
builder.Services.AddScoped<IValidator<CreateCompanyRequest>, CreateCompanyRequestValidator>(); // Phase 13
builder.Services.AddScoped<IValidator<UpdateCompanyRequest>, UpdateCompanyRequestValidator>();
builder.Services.AddScoped<IValidator<CreateInvitationRequest>, CreateInvitationRequestValidator>();
builder.Services.AddScoped<IValidator<AcceptInvitationRequest>, AcceptInvitationRequestValidator>();
builder.Services.AddScoped<IValidator<CreateOrganizationRequest>, CreateOrganizationRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateOrganizationPlanRequest>, UpdateOrganizationPlanRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateMemberRoleRequest>, UpdateMemberRoleRequestValidator>();
builder.Services.AddScoped<IValidator<TransferOwnershipRequest>, TransferOwnershipRequestValidator>();
builder.Services.AddScoped<IValidator<AssignProjectMemberRequest>, AssignProjectMemberRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateAccountStatusRequest>, UpdateAccountStatusRequestValidator>();
// Module 10: Feedback validators
builder.Services.AddScoped<IValidator<SubmitFeedbackRequest>, SubmitFeedbackRequestValidator>();
builder.Services.AddScoped<IValidator<UpdateFeedbackStatusRequest>, UpdateFeedbackStatusRequestValidator>();
builder.Services.AddScoped<IValidator<FeedbackFilterRequest>, FeedbackFilterRequestValidator>();
builder.Services.AddScoped<IValidator<ApproveFeedbackEvaluationRequest>, ApproveFeedbackEvaluationRequestValidator>();

// Module 1 entitlement seam: roles grant permission; plan/quota policy decides whether an
// authorized analysis may consume allowance. The Subscription module replaces this allow-all
// implementation; no commercial limit is invented here.
builder.Services.AddScoped<
    Urbanova.Application.Analysis.IAnalysisEntitlementService,
    Urbanova.Application.Analysis.AllowAllAnalysisEntitlementService>();

// Caller identity for owner-scoped services (Phase 4).
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, HttpContextCurrentUserService>();

// Phase 2: SQL Server persistence (skipped when no connection string, e.g. CI smoke).
var sqlConnectionString =
    Urbanova.Infrastructure.Persistence.DependencyInjection.AddUrbanovaPersistence(builder.Services, builder.Configuration);
if (sqlConnectionString is not null)
{
    builder.Services.AddHealthChecks().AddSqlServer(sqlConnectionString, name: "urbanova-db", tags: ["ready", "db"]);

    // Phase 3: Identity + JWT + authorization (requires persistence for EF stores).
    // Skipped with persistence; full API requires a database (documented in env-vars.md).
    Urbanova.Infrastructure.Auth.AuthDependencyInjection.AddUrbanovaAuth(
        builder.Services, builder.Configuration, builder.Environment);

    // Phase 3.x: verification-email delivery (SMTP / Development file drop / in-memory in
    // tests). Fails fast outside Development when no provider is configured — a wizard
    // account requires a delivered verification email to ever sign in (VULN-004).
    Urbanova.Infrastructure.Email.EmailDependencyInjection.AddUrbanovaEmail(
        builder.Services, builder.Configuration, builder.Environment);

    // Engine workspace (docs/ENGINE_WORKSPACE_API.md): designs, rules, last run and reports per project,
    // on the S20 engine service (AiEngineService section). Needs persistence.
    Urbanova.Infrastructure.Analysis.EngineWorkspaceDependencyInjection.AddEngineWorkspace(
        builder.Services, builder.Configuration);
}

// Analysis worker foundation: validated options always, lease service + hosted worker only with
// persistence. Disabled by default (AnalysisWorker:Enabled=false), so no DB scope or timer runs.
Urbanova.Infrastructure.AnalysisJobs.AnalysisWorkerDependencyInjection.AddAnalysisWorker(
    builder.Services, builder.Configuration, sqlConnectionString is not null);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseSerilogRequestLogging();

// Endpoint metadata must be resolved before the quarantine boundary can inspect it.
app.UseRouting();

// F-06: no /api/v1/auth/google alias (and no unknown /api/v1/auth* route). Unknown routes answer
// 404 BEFORE authenticated-fallback auth; no alias is added; known routes are untouched.
app.Use(async (context, next) =>
{
    if (context.GetEndpoint() is null
        && context.Request.Path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    await next(context);
});

// PR-1A: a disabled integration surface answers 404 before CORS, authentication, model binding
// or any outbound call. The surface is indistinguishable from a route that does not exist.
app.UseMiddleware<QuarantineMiddleware>();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

// Before authentication/authorization so CORS preflights (OPTIONS) are short-circuited
// instead of hitting the authenticated-by-default fallback policy.
app.UseCors(FrontendCorsPolicy);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "URBANOVA API v1");
        c.DocumentTitle = "URBANOVA API — Swagger Console";
        c.DocExpansion(Swashbuckle.AspNetCore.SwaggerUI.DocExpansion.List);
        c.DefaultModelRendering(Swashbuckle.AspNetCore.SwaggerUI.ModelRendering.Model);
        c.DisplayRequestDuration();
        c.EnableTryItOutByDefault();
        c.EnablePersistAuthorization();
    });
}

app.UseAuthentication();
app.UseAuthorization();

app.UseRateLimiter();

app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = check => !check.Tags.Contains("ready") }).AllowAnonymous().WithName("Live");
app.MapHealthChecks("/health/ready").AllowAnonymous().WithName("Ready");

// Diagnostics redirect (public by design).
app.MapGet("/", () => Results.Redirect("/swagger"))
    .AllowAnonymous()
    .ExcludeFromDescription();

app.Run();

// Required for WebApplicationFactory in IntegrationTests.
public partial class Program;
