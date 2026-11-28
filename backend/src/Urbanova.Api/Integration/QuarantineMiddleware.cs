using Microsoft.Extensions.Options;

namespace Urbanova.Api.Integration;

/// <summary>
/// Returns 404 for every request to a disabled integration surface before authentication,
/// model binding, CORS or any outbound call. A disabled surface is indistinguishable from a
/// route that does not exist, and the middleware runs before the action can reach
/// <c>WorkflowEngineClient</c> or any HTTP client.
/// </summary>
public sealed class QuarantineMiddleware(RequestDelegate next, IOptions<IntegrationSurfaceOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var surface = context.GetEndpoint()?.Metadata.GetMetadata<QuarantinedSurfaceAttribute>();
        if (surface is not null && !IsEnabled(surface.Surface))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next(context);
    }

    private bool IsEnabled(string surface) => surface switch
    {
        IntegrationSurfaces.RawAiProxy => options.Value.RawAiProxy,
        IntegrationSurfaces.Detective => options.Value.Detective,
        IntegrationSurfaces.LegacyWorkflowBridge => options.Value.LegacyWorkflowBridge,
        _ => false,
    };
}
