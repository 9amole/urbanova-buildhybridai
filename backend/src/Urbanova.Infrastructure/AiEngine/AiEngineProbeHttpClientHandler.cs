namespace Urbanova.Infrastructure.AiEngine;

/// <summary>
/// Terminal handler for the dedicated AI Engine probe HttpClient: automatic redirects are
/// disabled so the <c>X-Service-Key</c> header cannot follow a redirect to an unintended host
/// (the framework redirect handler re-sends custom headers; only the Authorization header is
/// cleared on redirects). The probe surface is otherwise standard HttpClientHandler behavior.
/// </summary>
public sealed class AiEngineProbeHttpClientHandler : HttpClientHandler
{
    public AiEngineProbeHttpClientHandler()
    {
        AllowAutoRedirect = false;
    }
}
