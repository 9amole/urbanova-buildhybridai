using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;

namespace Urbanova.Infrastructure.AiEngine;

/// <summary>
/// Wires the private AI Engine service boundary. Options and startup validation are registered
/// always; the probe is registered always, but when the service is disabled nothing resolves it
/// and no BaseUrl or key is required.
/// <para>
/// The HttpClient is dedicated to probes: it is created with <see cref="AiEngineProbeHttpClientHandler"/>,
/// a terminal handler with automatic redirects disabled, so the <c>X-Service-Key</c> header can
/// never leave the validated <c>AiEngineService:BaseUrl</c> through a redirect (the framework's
/// redirect handler re-sends custom headers such as X-Service-Key; only Authorization is cleared).
/// </para>
/// </summary>
public static class AiEngineDependencyInjection
{
    public static void AddAiEngineService(this IServiceCollection services, IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(config);

        services.Configure<AiEngineServiceOptions>(config.GetSection(AiEngineServiceOptions.SectionName));
        services.AddSingleton<IValidateOptions<AiEngineServiceOptions>, AiEngineServiceOptionsValidator>();
        services.AddOptions<AiEngineServiceOptions>().ValidateOnStart();

        services.AddSingleton<AiEngineProbeHttpClientHandler>();
        services.AddSingleton(
            static (IServiceProvider serviceProvider) => new AiEngineHttpProbeClient(
                new HttpClient(serviceProvider.GetRequiredService<AiEngineProbeHttpClientHandler>()),
                serviceProvider.GetRequiredService<IOptions<AiEngineServiceOptions>>(),
                serviceProvider.GetRequiredService<ILogger<AiEngineHttpProbeClient>>()));
        services.AddSingleton<IAiEngineServiceProbe>(
            static serviceProvider => serviceProvider.GetRequiredService<AiEngineHttpProbeClient>());

        // E3 private Contract 2.0 analyse client. Dedicated HttpClient; automatic redirects disabled so the
        // X-Service-Key header can never follow a redirect off the validated BaseUrl. No Worker registration,
        // no persistence, no artifact storage, no production mock scenario. Disabled feature => nothing resolves it.
        services.AddSingleton(
            static (IServiceProvider serviceProvider) => new AiEngineHttpAnalyseClient(
                new HttpClient(serviceProvider.GetRequiredService<AiEngineProbeHttpClientHandler>()),
                serviceProvider.GetRequiredService<IOptions<AiEngineServiceOptions>>(),
                serviceProvider.GetRequiredService<ILogger<AiEngineHttpAnalyseClient>>()));
        services.AddSingleton<IAiEngineAnalyseClient>(
            static serviceProvider => serviceProvider.GetRequiredService<AiEngineHttpAnalyseClient>());
    }
}
