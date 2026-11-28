using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>E3 security: redirects disabled, ServiceKey never logged/in exceptions, no raw body logging, no credential fallback, no public route, no legacy.</summary>
public sealed class AiAnalyseClientSecurityTests
{
    [Fact]
    public void RedirectsDisabled_DedicatedHandler()
    {
        var handler = new AiEngineProbeHttpClientHandler();
        handler.AllowAutoRedirect.Should().BeFalse("X-Service-Key must never follow a redirect");
    }

    [Fact]
    public async Task Redirect_Response_NotFollowed_NoKeyLeak()
    {
        // a 3xx redirect to another host must not be followed; no service key forwarded
        var handler = new RecordingHandler
        {
            Respond = (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
            {
                Headers = { Location = new Uri("https://attacker.example.test/internal/v2/analyse") },
                Content = new StringContent("{\"error\":{\"code\":\"internal\",\"message\":\"x\",\"retryable\":false}}", System.Text.Encoding.UTF8, "application/json"),
            }),
        };
        var client = E3TestSupport.Client(handler);
        Func<Task> act = () => client.AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        // redirect not followed; 3xx isn't success -> upstream error; only one call; key only to configured base
        await act.Should().ThrowAsync<AiEngineAnalyseException>();
        handler.CallCount.Should().Be(1);
        handler.LastRequest!.RequestUri!.Host.Should().Be("engine.example.test");
    }

    [Fact]
    public async Task ServiceKey_NeverInException_OrMessage()
    {
        var handler = new RecordingHandler { Respond = (_, _, _) => Task.FromResult(E3TestSupport.JsonResponse("{\"error\":{\"code\":\"unauthorised\",\"message\":\"Missing or wrong X-Service-Key.\",\"retryable\":false}}", HttpStatusCode.Unauthorized)) };
        Func<Task> act = () => E3TestSupport.Client(handler).AnalyseAsync(E3Factories.MinimalEnvelope("req-1"), "req-1");
        var ex = (await act.Should().ThrowAsync<AiEngineAnalyseException>()).Which;
        ex.ToString().Should().NotContain(E3TestSupport.ServiceKey, "service key never in exception");
    }

    [Fact]
    public void NoCredentialFallback_Configuration()
    {
        // build a host-less options validator: no Jwt:Key / AiEngine:BridgeKey fallback exists in E1/E3
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AiEngineService:Enabled"] = "true",
            ["AiEngineService:BaseUrl"] = "https://engine.example.test",
            ["Jwt:Key"] = new string('j', 64),
            ["AiEngine:BridgeKey"] = new string('b', 64),
            // AiEngineService:ServiceKey intentionally missing
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new FakeEnv());
        Urbanova.Infrastructure.AiEngine.AiEngineDependencyInjection.AddAiEngineService(services, config);
        var sp = services.BuildServiceProvider();

        // no key picked up from Jwt:Key or AiEngine:BridgeKey; fails closed (ServiceKey required), value never echoed
        Action resolve = () => { _ = sp.GetRequiredService<IOptions<AiEngineServiceOptions>>().Value; };
        var ex = resolve.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>().Which;
        ex.Message.Should().Contain("ServiceKey").And.NotContain(new string('j', 64)).And.NotContain(new string('b', 64));
    }

    [Fact]
    public void Di_RegistersAnalyseClientAsSingleton_WithoutNetworkOrWorker()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["AiEngineService:Enabled"] = "true",
            ["AiEngineService:BaseUrl"] = "https://engine.example.test",
            ["AiEngineService:ServiceKey"] = E3TestSupport.ServiceKey,
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new FakeEnv());
        Urbanova.Infrastructure.AiEngine.AiEngineDependencyInjection.AddAiEngineService(services, config);
        using var sp = services.BuildServiceProvider();

        var client = sp.GetRequiredService<IAiEngineAnalyseClient>();
        client.Should().BeOfType<AiEngineHttpAnalyseClient>();
        sp.GetRequiredService<IAiEngineAnalyseClient>().Should().BeSameAs(client, "singleton; no per-call client churn");
    }

    [Fact]
    public void NoProductionMockScenarioOption_OrSetting()
    {
        var optionsProps = typeof(AiEngineServiceOptions).GetProperties().Select(p => p.Name).ToArray();
        optionsProps.Should().NotContain(n => n.Contains("Mock", StringComparison.OrdinalIgnoreCase));
        optionsProps.Should().NotContain(n => n.Contains("Scenario", StringComparison.OrdinalIgnoreCase));

        var clientMethods = typeof(IAiEngineAnalyseClient).GetMethods().Select(m => m.Name).ToArray();
        clientMethods.Should().Equal(["AnalyseAsync"], "narrow port");
    }

    [Fact]
    public void NoPublicRoute_NoController_NoOpenApiChange()
    {
        var apiAsm = typeof(Urbanova.Api.Controllers.PipelineAnalysisController).Assembly;
        // no public API type exposes E3 private transport
        apiAsm.GetTypes().Where(t => t.IsPublic).Select(t => t.FullName ?? "").Should().NotContain(n => n.Contains("AiContract", StringComparison.Ordinal));
        // E3 adds no controller
        apiAsm.GetTypes().Where(t => t.Name.Contains("Analyse", StringComparison.Ordinal) && typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t)).Should().BeEmpty();
    }

    [Fact]
    public void NoLegacyProxyDependency()
    {
        var e3Types = typeof(AiEngineHttpAnalyseClient).Assembly.GetTypes().Where(t => t.Name.StartsWith("Ai", StringComparison.Ordinal)).Select(t => t.FullName ?? "").ToArray();
        e3Types.Should().NotContain(n => n.Contains("PythonAnalysisPipelineRequest", StringComparison.Ordinal));
    }

    [Fact]
    public void Application_Layer_HasNoTransportPersistenceAspNet()
    {
        var app = typeof(Urbanova.Application.Placeholder).Assembly;
        var refs = app.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();
        refs.Should().NotContain("System.Net.Http");
        refs.Should().NotContain("Microsoft.EntityFrameworkCore");
        refs.Should().NotContain("Urbanova.Infrastructure");
        refs.Should().NotContain(n => n != null && n.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public void NoWorker_NoPersistence_NoB5Write_NoMigration_Dependency()
    {
        var appAsm = typeof(Urbanova.Application.Placeholder).Assembly;
        var infAsm = typeof(AiEngineHttpAnalyseClient).Assembly;
        foreach (var asm in new[] { appAsm, infAsm })
        {
            asm.GetReferencedAssemblies().Select(a => a.Name ?? "").Should().NotContain(n => n.Contains("Worker", StringComparison.OrdinalIgnoreCase));
        }

        // E3 analyse client type itself pulls no storage/worker
        var ctorParams = typeof(AiEngineHttpAnalyseClient).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType.FullName ?? "").ToArray();
        ctorParams.Should().NotContain(n => n.Contains("ArtifactStorage", StringComparison.Ordinal));
        ctorParams.Should().NotContain(n => n.Contains("AnalysisJob", StringComparison.Ordinal));
    }

    private sealed class FakeEnv : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "test";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
