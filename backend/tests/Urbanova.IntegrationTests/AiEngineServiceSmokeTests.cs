using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.IntegrationTests;

/// <summary>
/// E1 smoke tests: the API host boots with the private AI Engine service boundary disabled or
/// enabled, and invalid enabled configuration fails startup validation. Probe types must stay
/// internal to the Application layer; they surface in the host only through the registered
/// <see cref="IAiEngineServiceProbe"/> port.
/// </summary>
public sealed class AiEngineServiceSmokeTests
{
    private static readonly string ServiceKey32 = new('k', 32);

    [Fact]
    public void Host_BootsWhenAiEngineServiceIsDisabled()
    {
        using var factory = TestApp.CreateFactory();

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IAiEngineServiceProbe>().Should().BeOfType<AiEngineHttpProbeClient>();
    }

    [Fact]
    public void Host_BootsWhenAiEngineServiceIsEnabled()
    {
        using var factory = TestApp.CreateFactory(appConfiguration: new Dictionary<string, string?>
        {
            ["AiEngineService:Enabled"] = "true",
            ["AiEngineService:BaseUrl"] = "https://engine.example.test",
            ["AiEngineService:ServiceKey"] = ServiceKey32,
        });

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IAiEngineServiceProbe>().Should().BeOfType<AiEngineHttpProbeClient>();
    }

    [Fact]
    public void Host_BootsWhenEnabledAndProbeReplacedByInMemoryHandler()
    {
        using var factory = TestApp.CreateFactory(
            appConfiguration: new Dictionary<string, string?>
            {
                ["AiEngineService:Enabled"] = "true",
                ["AiEngineService:BaseUrl"] = "https://engine.example.test",
                ["AiEngineService:ServiceKey"] = ServiceKey32,
            },
            configureTestServices: services =>
            {
                services.RemoveAll<IAiEngineServiceProbe>();
                services.AddSingleton<IAiEngineServiceProbe>(new StubProbe());
            });

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IAiEngineServiceProbe>().Should().BeOfType<StubProbe>();
    }

    [Fact]
    public async Task Host_WithInvalidEnabledConfig_FailsStartupValidation()
    {
        var act = () =>
        {
            using var factory = TestApp.CreateFactory(appConfiguration: new Dictionary<string, string?>
            {
                ["AiEngineService:Enabled"] = "true",
                ["AiEngineService:BaseUrl"] = "https://engine.example.test",
                // AiEngineService:ServiceKey is intentionally missing.
            });
            factory.StartServer();
        };

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public async Task Host_WithTooShortKey_FailsStartupValidation()
    {
        var act = () =>
        {
            using var factory = TestApp.CreateFactory(appConfiguration: new Dictionary<string, string?>
            {
                ["AiEngineService:Enabled"] = "true",
                ["AiEngineService:BaseUrl"] = "https://engine.example.test",
                ["AiEngineService:ServiceKey"] = new string('k', 31),
            });
            factory.StartServer();
        };

        act.Should().Throw<OptionsValidationException>();
    }

    private sealed class StubProbe : IAiEngineServiceProbe
    {
        public Task<AiEngineHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new AiEngineHealthResponse());

        public Task<AiEngineReadinessResponse> GetReadinessAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new AiEngineReadinessResponse());
    }
}
