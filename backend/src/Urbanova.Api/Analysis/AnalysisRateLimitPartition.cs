using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace Urbanova.Api.Analysis;

/// <summary>
/// Rate-limit partitioning and policy name for the run endpoint. The limiter is
/// registered by <c>Program.cs</c> as <c>analysis-run</c> and applied to the POST action only:
/// 10 requests per minute, no queue, auto-replenishment. Every submission, including an
/// idempotent replay, consumes one permit.
/// <para>
/// The partition key is the authenticated subject (<c>sub</c>, then
/// <see cref="ClaimTypes.NameIdentifier"/> in case a token was issued with the mapped claim type);
/// anonymous traffic — which the endpoint never serves anyway — falls back to the remote IP. The
/// limiter middleware runs after authentication, so the subject is available for authenticated
/// calls. Rejection is the framework 429, not a bespoke ProblemDetails.
/// </para>
/// </summary>
public static class AnalysisRateLimitPartition
{
    /// <summary>Policy name registered in Program.cs and applied to the POST action.</summary>
    public const string PolicyName = "analysis-run";

    /// <summary>Permits per one-minute fixed window.</summary>
    public const int PermitLimit = 10;

    /// <summary>Window length.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>Resolves the partition key for a request (subject → name identifier → remote IP).</summary>
    public static string KeyFor(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var subject = context.User?.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? context.User?.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!string.IsNullOrWhiteSpace(subject))
        {
            return subject;
        }

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
