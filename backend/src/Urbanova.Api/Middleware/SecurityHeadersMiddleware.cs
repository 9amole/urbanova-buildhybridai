using Microsoft.AspNetCore.Http;

namespace Urbanova.Api.Middleware;

/// <summary>
/// Injects OWASP recommended HTTP response security headers across all API responses.
/// Hardens transport against MIME sniffing, clickjacking, insecure referrers, and unauthorized framing.
/// </summary>
public sealed class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IConfiguration configuration)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;

            headers.TryAdd("X-Content-Type-Options", "nosniff");
            var workflowUi = context.Request.Path.StartsWithSegments("/api/workflow-ui");
            if (!workflowUi) headers.TryAdd("X-Frame-Options", "DENY");
            headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
            headers.TryAdd("X-XSS-Protection", "0");
            headers.TryAdd("Permissions-Policy", "accelerometer=(), camera=(), geolocation=(), gyroscope=(), magnetometer=(), microphone=(), payment=(), usb=()");

            // For JSON/ProblemDetails API responses, disable framing and restrict content policy.
            // Swagger UI (Development only) is excluded so its styles and scripts can execute.
            if (workflowUi)
            {
                var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
                var allowed = origins.Where(origin => Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                    && uri.Scheme is "http" or "https" && uri.GetLeftPart(UriPartial.Authority) == origin);
                headers.TryAdd("Content-Security-Policy", "default-src 'self'; script-src 'self' https://unpkg.com; " +
                    "style-src 'self' 'unsafe-inline' https://unpkg.com; img-src 'self' data: blob: https:; " +
                    "connect-src 'self'; font-src 'self' data:; object-src 'none'; base-uri 'self'; " +
                    $"frame-ancestors 'self' {string.Join(' ', allowed)};");
            }
            else if (!context.Request.Path.StartsWithSegments("/swagger"))
            {
                headers.TryAdd("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none';");
            }

            return Task.CompletedTask;
        });

        await _next(context);
    }
}
