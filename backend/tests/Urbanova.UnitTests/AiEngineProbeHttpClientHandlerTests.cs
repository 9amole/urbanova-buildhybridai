using FluentAssertions;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests;

/// <summary>
/// Redirect-safety guard for the dedicated AI Engine probe HttpClient handler.
/// </summary>
public sealed class AiEngineProbeHttpClientHandlerTests
{
    [Fact]
    public void Handler_DisablesAutomaticRedirects()
    {
        using var handler = new AiEngineProbeHttpClientHandler();

        handler.AllowAutoRedirect.Should().BeFalse(
            "the framework's redirect handler re-sends custom headers such as X-Service-Key; the probe must fail closed");
    }
}
