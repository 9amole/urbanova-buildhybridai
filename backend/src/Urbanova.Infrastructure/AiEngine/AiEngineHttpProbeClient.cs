using System.Net;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;

namespace Urbanova.Infrastructure.AiEngine;

/// <summary>
/// HttpClient implementation of <see cref="IAiEngineServiceProbe"/> for the private AI Engine
/// service (upstream contract 2.0). Health is sent without any service key; readiness is sent
/// with exactly one <c>X-Service-Key</c> header. No automatic retries (E1).
/// <para>
/// Only probe behavior is implemented: health 200 parsing, readiness 200/401/503 parsing, the
/// ErrorBody envelope, response-size limiting, timeout/network/cancellation categories and debug
/// logs of the route and status. Service keys, authorization headers and response bodies are
/// never logged.
/// </para>
/// </summary>
public sealed class AiEngineHttpProbeClient : IAiEngineServiceProbe
{
    /// <summary>Header carrying the service key; sent only on readiness requests.</summary>
    public const string ServiceKeyHeaderName = "X-Service-Key";

    /// <summary>Exact relative route for <c>GET /internal/health</c>.</summary>
    public const string HealthRoute = "internal/health";

    /// <summary>Exact relative route for <c>GET /internal/ready</c>.</summary>
    public const string ReadinessRoute = "internal/ready";

    private static readonly string[] ValidReadinessStatuses = ["ok", "degraded", "fail"];

    private readonly HttpClient _httpClient;
    private readonly AiEngineServiceOptions _options;
    private readonly ILogger<AiEngineHttpProbeClient> _logger;

    public AiEngineHttpProbeClient(
        HttpClient httpClient,
        IOptions<AiEngineServiceOptions> options,
        ILogger<AiEngineHttpProbeClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        // The configured probe timeout bounds each request; timeouts surface as Timeout (the
        // catch in SendAsync distinguishes them from caller cancellation).
        httpClient.Timeout = TimeSpan.FromSeconds(_options.ProbeTimeoutSeconds);
    }

    public async Task<AiEngineHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(HealthRoute, authenticated: false, cancellationToken);

        if (response.StatusCode != HttpStatusCode.OK)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                $"Unexpected health status code {(int)response.StatusCode}.");
        }

        var body = await ReadCappedBodyAsync(response, cancellationToken);
        var health = Deserialize<AiEngineHealthResponse>(body);

        if (!string.Equals(health.Status, "ok", StringComparison.Ordinal)
            || string.IsNullOrEmpty(health.EngineVersion)
            || string.IsNullOrEmpty(health.ContractVersion)
            || string.IsNullOrEmpty(health.Mode))
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                "The health payload is missing required fields (status, engine_version, contract_version, mode).");
        }

        return health;
    }

    public async Task<AiEngineReadinessResponse> GetReadinessAsync(CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(ReadinessRoute, authenticated: true, cancellationToken);
        var body = await ReadCappedBodyAsync(response, cancellationToken);

        return response.StatusCode switch
        {
            HttpStatusCode.OK => ParseReadiness(body),
            HttpStatusCode.Unauthorized => throw ParseErrorBody(body, AiEngineProbeFailureKind.Unauthorised),
            HttpStatusCode.ServiceUnavailable => throw ParseNotReady(response, body),
            _ => throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                $"Unexpected readiness status code {(int)response.StatusCode}."),
        };
    }

    private static AiEngineReadinessResponse ParseReadiness(byte[] body)
    {
        var readiness = Deserialize<AiEngineReadinessResponse>(body);

        if (!ValidReadinessStatuses.Contains(readiness.Status))
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                "The readiness payload has an invalid or missing status.");
        }

        if (readiness.Checks is null)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                "The readiness payload is missing the required checks map.");
        }

        foreach (var check in readiness.Checks)
        {
            if (check.Value is null || !ValidReadinessStatuses.Contains(check.Value.Status))
            {
                throw new AiEngineProbeException(
                    AiEngineProbeFailureKind.MalformedResponse,
                    $"Readiness check '{check.Key}' has an invalid or missing status.");
            }
        }

        return readiness;
    }

    private static AiEngineProbeException ParseErrorBody(byte[] body, AiEngineProbeFailureKind kind)
    {
        var errorBody = Deserialize<AiEngineErrorBody>(body);
        var info = errorBody.Error;
        if (info is null || string.IsNullOrEmpty(info.Code) || string.IsNullOrEmpty(info.Message) || info.Retryable is null)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                "The error body is missing required fields (code, message, retryable).");
        }

        return new AiEngineProbeException(kind, info.Message, errorBody);
    }

    private static AiEngineProbeException ParseNotReady(HttpResponseMessage response, byte[] body)
    {
        var exception = ParseErrorBody(body, AiEngineProbeFailureKind.NotReady);

        int? retryAfter = null;
        if (response.Headers.TryGetValues("Retry-After", out var values))
        {
            var header = values.FirstOrDefault();
            if (header is not null && int.TryParse(header, out var seconds))
            {
                retryAfter = seconds;
            }
        }

        return new AiEngineProbeException(
            AiEngineProbeFailureKind.NotReady,
            exception.Message,
            exception.ErrorBody!,
            retryAfter);
    }

    private async Task<HttpResponseMessage> SendAsync(
        string relativeRoute, bool authenticated, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, BuildUri(relativeRoute));
        if (authenticated)
        {
            // Exactly one header on the readiness request; the health request has none.
            request.Headers.Add(ServiceKeyHeaderName, _options.ServiceKey);
        }

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.Timeout,
                "The AI Engine probe timed out waiting for the service response.");
        }
        catch (HttpRequestException exception)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.Network,
                $"The AI Engine service could not be reached: {exception.Message}",
                exception);
        }

        _logger.LogDebug(
            "AI Engine probe {Route} returned HTTP {StatusCode}", relativeRoute, response.StatusCode);
        return response;
    }

    private async Task<byte[]> ReadCappedBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var maxBytes = _options.MaxResponseBytes;
        if (response.Content is not { } content)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                "The AI Engine response has no body.");
        }

        if (content.Headers.ContentLength is long declaredLength && declaredLength > maxBytes)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                $"The AI Engine response exceeds the {maxBytes}-byte limit.");
        }

        using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[8_192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > maxBytes)
            {
                throw new AiEngineProbeException(
                    AiEngineProbeFailureKind.MalformedResponse,
                    $"The AI Engine response exceeds the {maxBytes}-byte limit.");
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }

        return buffer.ToArray();
    }

    private Uri BuildUri(string relativeRoute)
    {
        if (string.IsNullOrWhiteSpace(_options.BaseUrl))
        {
            throw new InvalidOperationException(
                "AiEngineService:Enabled is false or AiEngineService:BaseUrl is not configured; there is no probe destination.");
        }

        // Path-base behavior is explicit: a trailing path on BaseUrl is preserved and the probe
        // route is appended, so a BaseUrl of https://engine.example.com/base resolves to
        // /base/internal/health; a root-only BaseUrl resolves to /internal/health.
        var baseUri = new Uri(_options.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
        return new Uri(baseUri, relativeRoute);
    }

    private static T Deserialize<T>(byte[] body) where T : class
    {
        using var document = AiEngineStrictJson.ParseDocument(body);
        return AiEngineStrictJson.Deserialize<T>(document)
            ?? throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                "The AI Engine response is not an object.");
    }
}
