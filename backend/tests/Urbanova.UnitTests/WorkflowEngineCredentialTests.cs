using FluentAssertions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Urbanova.Api.Workflow;

namespace Urbanova.UnitTests;

/// <summary>
/// PR-1A credential boundary: the legacy bridge has no built-in endpoint and never falls back
/// from its dedicated service credential to the JWT signing key.
/// </summary>
public sealed class WorkflowEngineCredentialTests
{
    private sealed class NeverCalledFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("No HTTP client may be created for this case.");
    }

    [Fact]
    public async Task JwtKeyAlone_CannotAuthenticateToTheEngine()
    {
        var engine = Engine(new Dictionary<string, string?>
        {
            ["AiEngine:BaseUrl"] = "https://engine.example",
            ["Jwt:Key"] = new string('j', 48),
        });

        var act = () => engine.Send(Guid.NewGuid(), "GET", "projects", [], null, default);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*AiEngine:BridgeKey*");
    }

    [Fact]
    public async Task MissingBaseUrl_FailsClosedInsteadOfUsingADefaultHost()
    {
        var engine = Engine(new Dictionary<string, string?>
        {
            ["AiEngine:BridgeKey"] = new string('b', 48),
        });

        var act = () => engine.Send(Guid.NewGuid(), "GET", "projects", [], null, default);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*AiEngine:BaseUrl*");
    }

    private static WorkflowEngineClient Engine(Dictionary<string, string?> values) =>
        new(new NeverCalledFactory(),
            new ConfigurationBuilder().AddInMemoryCollection(values).Build(),
            new MemoryCache(new MemoryCacheOptions()));
}
