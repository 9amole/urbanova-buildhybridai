using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Test-only pipeline hook for the shared <c>IntegrationDb</c> host. <c>TestServer</c> leaves
/// <see cref="HttpContext.Connection"/>.<c>RemoteIpAddress</c> null, which would collapse every
/// client of a shared host into the same rate-limit partition ("unknown"). The fixture stamps
/// each client with <see cref="HeaderName"/> so per-IP limiter policies see the same isolation a
/// dedicated per-test host used to provide. Registered only by <see cref="IntegrationDbFixture"/>;
/// rate-limit suites keep their own hosts and are unaffected.
/// </summary>
internal sealed class TestRemoteIpStartupFilter : IStartupFilter
{
    /// <summary>Request header carrying the synthetic client address.</summary>
    public const string HeaderName = "X-Test-Remote-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            if (context.Request.Headers.TryGetValue(HeaderName, out var value)
                && IPAddress.TryParse(value, out var address))
            {
                context.Connection.RemoteIpAddress = address;
            }

            await nextMiddleware();
        });

        next(app);
    };
}
