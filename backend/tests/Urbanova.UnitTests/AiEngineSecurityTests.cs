using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests;

/// <summary>
/// Security-focused tests for the AI Engine boundary: the key never leaks into validation
/// errors or exceptions, and there is no fallback to Jwt:Key or the legacy AiEngine:BridgeKey
/// (structural guards live in <see cref="AiEngineBoundaryTests"/>).
/// </summary>
public sealed class AiEngineSecurityTests
{
    [Fact]
    public void ValidationMessages_NeverContainTheServiceKey()
    {
        const string secretKey = "SECRET-NOT-A-REAL-KEY-0123456789abcdef";
        var validator = new AiEngineServiceOptionsValidator(new TestHostEnvironment("Production"));

        var validResult = validator.Validate(null, new AiEngineServiceOptions { Enabled = true, BaseUrl = "https://engine.test", ServiceKey = secretKey });
        validResult.Succeeded.Should().BeTrue();

        var failureResult = validator.Validate(null, new AiEngineServiceOptions { Enabled = true, ServiceKey = secretKey });

        failureResult.Failed.Should().BeTrue();
        failureResult.Failures.Should().NotContain(message => message.Contains(secretKey, StringComparison.Ordinal),
            "validation messages must not echo the key value");
    }

    [Fact]
    public async Task ExceptionsNeverContainTheServiceKey()
    {
        const string secretKey = "SECRET-NOT-A-REAL-KEY-0123456789abcdef";
        var handler = new StubAiEngineHandler(
            _ => new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized) { Content = new StringContent(AiEngineFixtures.ReadRaw(AiEngineFixtures.Error401FileName)) });
        var client = AiEngineProbeTestFactory.CreateClient(handler, new AiEngineServiceOptions
        {
            Enabled = true,
            BaseUrl = "https://engine.test",
            ServiceKey = secretKey,
        });
        var act = () => client.GetReadinessAsync();

        var exception = await act.Should().ThrowAsync<AiEngineProbeException>();

        exception.Which.ToString().Should().NotContain(secretKey, "the key is never echoed by the client");
        exception.Which.ErrorBody!.Error!.Message.Should().Be("Missing or wrong X-Service-Key.");
    }

    [Fact]
    public void AiEngineServiceOptions_HasNoFallbackCredentialFields()
    {
        var forbiddenFragments = new[] { "Jwt", "BridgeKey", "Password", "Credential", "Token", "Secret", "ApiKey", "ConnectionString", "UserName", "Username" };

        typeof(AiEngineServiceOptions)
            .GetProperties()
            .Select(property => property.Name)
            .Should().NotContain(name => forbiddenFragments.Any(fragment => name.Contains(fragment, StringComparison.Ordinal)),
                "the only credential on this boundary is the dedicated ServiceKey");
    }

    private sealed class TestHostEnvironment(string environmentName) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string Name { get; set; } = "Test";
        public string ApplicationName { get; set; } = "Urbanova.UnitTests";
        public string EnvironmentName { get; set; } = environmentName;
        public string ContentRootPath { get; set; } = string.Empty;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
