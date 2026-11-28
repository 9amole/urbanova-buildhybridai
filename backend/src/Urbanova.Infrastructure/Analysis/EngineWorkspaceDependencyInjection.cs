using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;
using Urbanova.Application.EngineWorkspaces;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.Infrastructure.Analysis;

public static class EngineWorkspaceDependencyInjection
{
    /// <summary>
    /// The engine workspace (docs/ENGINE_WORKSPACE_API.md). Needs persistence (AppDbContext) and
    /// <see cref="AiEngineDependencyInjection.AddAiEngineService"/> (options, probe, analyse client, no-redirect handler).
    /// </summary>
    public static void AddEngineWorkspace(this IServiceCollection services, IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(config);

        services.Configure<EngineWorkspaceOptions>(config.GetSection(EngineWorkspaceOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<EngineRunGate>();
        services.AddSingleton(_ => new EngineRetryPolicy());

        // Same no-redirect handler as the E1 probe and E3 analyse clients: X-Service-Key never follows a redirect.
        services.AddSingleton<IEngineServiceClient>(static sp => new EngineHttpServiceClient(
            new HttpClient(sp.GetRequiredService<AiEngineProbeHttpClientHandler>(), disposeHandler: false),
            sp.GetRequiredService<IOptions<AiEngineServiceOptions>>(),
            sp.GetRequiredService<ILogger<EngineHttpServiceClient>>()));

        services.AddScoped<IEngineWorkspaceStore, EfEngineWorkspaceStore>();
        services.AddScoped<IEngineWorkspaceService, EngineWorkspaceService>();
    }
}
