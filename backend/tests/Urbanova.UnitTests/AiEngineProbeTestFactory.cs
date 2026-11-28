using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests;

/// <summary>
/// Records each request and answers from a test delegate.
/// </summary>
internal sealed class StubAiEngineHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
    : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    public Exception? Exception { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (Exception is not null)
        {
            throw Exception;
        }

        return Task.FromResult(responder(request));
    }
}

/// <summary>
/// Shared construction of <see cref="AiEngineHttpProbeClient"/> for tests.
/// </summary>
internal static class AiEngineProbeTestFactory
{
    public const string BaseUrl = "https://engine.test";
    public const string ServiceKey = "0123456789abcdef0123456789abcdef"; // 32 characters

    public static AiEngineHttpProbeClient CreateClient(
        StubAiEngineHandler handler, AiEngineServiceOptions? options = null)
    {
        options ??= new AiEngineServiceOptions
        {
            Enabled = true,
            BaseUrl = BaseUrl,
            ServiceKey = ServiceKey,
        };
        return new AiEngineHttpProbeClient(
            new HttpClient(handler),
            Options.Create(options),
            NullLogger<AiEngineHttpProbeClient>.Instance);
    }
}
