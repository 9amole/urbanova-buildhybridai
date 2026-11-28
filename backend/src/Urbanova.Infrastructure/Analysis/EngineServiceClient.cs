using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>The quick S20 engine work routes (deadline 60 s each): extract-plan, extract-rules and report.</summary>
internal interface IEngineServiceClient
{
    /// <summary>POST /internal/v2/extract-plan (multipart: file, site JSON, epsg, tenant_id). Returns the engine body unchanged.</summary>
    Task<JsonElement> ExtractPlanAsync(
        string fileName, string? contentType, byte[] content, string siteJson, string? epsg, string tenantId, string requestId, CancellationToken ct);

    /// <summary>POST /internal/v2/extract-rules (multipart: file, tenant_id). Returns the engine body unchanged.</summary>
    Task<JsonElement> ExtractRulesAsync(
        string fileName, string? contentType, byte[] content, string tenantId, string requestId, CancellationToken ct);

    /// <summary>POST /internal/v2/report (JSON). Returns the engine body unchanged (<c>{files: [...]}</c>).</summary>
    Task<JsonElement> ReportAsync(byte[] jsonBody, string requestId, CancellationToken ct);
}

/// <summary>
/// A failed quick engine call. Never carries the service key or a raw body. <see cref="HttpStatus"/> is null when no
/// answer came back (<see cref="IsTimeout"/> or <see cref="IsNetwork"/>).
/// </summary>
internal sealed class EngineCallException : Exception
{
    public EngineCallException(
        string message,
        int? httpStatus = null,
        string? engineCode = null,
        long? retryAfterSeconds = null,
        IReadOnlyList<AiContractErrorDetail>? details = null,
        bool isTimeout = false,
        bool isNetwork = false,
        bool isMalformed = false,
        Exception? inner = null)
        : base(message, inner)
    {
        HttpStatus = httpStatus;
        EngineCode = engineCode;
        RetryAfterSeconds = retryAfterSeconds;
        Details = details ?? [];
        IsTimeout = isTimeout;
        IsNetwork = isNetwork;
        IsMalformed = isMalformed;
    }

    public int? HttpStatus { get; }

    public string? EngineCode { get; }

    public long? RetryAfterSeconds { get; }

    public IReadOnlyList<AiContractErrorDetail> Details { get; }

    public bool IsTimeout { get; }

    public bool IsNetwork { get; }

    public bool IsMalformed { get; }
}

/// <summary>
/// HTTP implementation. Same <c>AiEngineService</c> options section and the same no-redirect handler as
/// <see cref="AiEngineHttpAnalyseClient"/>, so the <c>X-Service-Key</c> header never follows a redirect. Timeout:
/// <see cref="AiEngineServiceOptions.QuickRequestTimeoutSeconds"/> (default 90 s). No retries here: the caller's
/// <see cref="EngineRetryPolicy"/> decides.
/// </summary>
internal sealed class EngineHttpServiceClient : IEngineServiceClient
{
    public const string ExtractPlanRoute = "/internal/v2/extract-plan";
    public const string ExtractRulesRoute = "/internal/v2/extract-rules";
    public const string ReportRoute = "/internal/v2/report";

    private readonly HttpClient _http;
    private readonly AiEngineServiceOptions _options;
    private readonly ILogger<EngineHttpServiceClient> _logger;

    public EngineHttpServiceClient(HttpClient http, IOptions<AiEngineServiceOptions> options, ILogger<EngineHttpServiceClient> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
        _http.Timeout = Timeout.InfiniteTimeSpan; // own linked CTS: timeout distinct from caller cancellation
    }

    public Task<JsonElement> ExtractPlanAsync(
        string fileName, string? contentType, byte[] content, string siteJson, string? epsg, string tenantId, string requestId, CancellationToken ct)
    {
        return SendAsync(ExtractPlanRoute, requestId, () =>
        {
            var form = new MultipartFormDataContent();
            form.Add(FilePart(content, contentType), "file", fileName);
            form.Add(new StringContent(siteJson, Encoding.UTF8), "site");
            if (!string.IsNullOrWhiteSpace(epsg))
            {
                form.Add(new StringContent(epsg.Trim(), Encoding.UTF8), "epsg");
            }

            form.Add(new StringContent(tenantId, Encoding.UTF8), "tenant_id");
            return form;
        }, ct);
    }

    public Task<JsonElement> ExtractRulesAsync(
        string fileName, string? contentType, byte[] content, string tenantId, string requestId, CancellationToken ct)
    {
        return SendAsync(ExtractRulesRoute, requestId, () =>
        {
            var form = new MultipartFormDataContent();
            form.Add(FilePart(content, contentType), "file", fileName);
            form.Add(new StringContent(tenantId, Encoding.UTF8), "tenant_id");
            return form;
        }, ct);
    }

    public Task<JsonElement> ReportAsync(byte[] jsonBody, string requestId, CancellationToken ct)
    {
        return SendAsync(ReportRoute, requestId, () =>
        {
            var body = new ByteArrayContent(jsonBody);
            body.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            return body;
        }, ct);
    }

    private static ByteArrayContent FilePart(byte[] content, string? contentType)
    {
        var part = new ByteArrayContent(content);
        part.Headers.ContentType = MediaTypeHeaderValue.TryParse(contentType, out var media)
            ? media
            : new MediaTypeHeaderValue("application/octet-stream");
        return part;
    }

    private async Task<JsonElement> SendAsync(string route, string requestId, Func<HttpContent> content, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!_options.Enabled || string.IsNullOrWhiteSpace(_options.BaseUrl) || string.IsNullOrEmpty(_options.ServiceKey))
        {
            throw new EngineCallException("The AI Engine service is not enabled or not configured (AiEngineService section).", isNetwork: true);
        }

        var baseUri = new Uri(_options.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, route.TrimStart('/')))
        {
            Content = content(),
        };
        request.Headers.Add(AiContract2.ServiceKeyHeaderName, _options.ServiceKey);
        request.Headers.Add(AiContract2.RequestIdHeaderName, requestId);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.QuickRequestTimeoutSeconds));

        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            var body = await ReadCappedAsync(response, _options.MaxAnalyseResponseBytes, timeout.Token).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            _logger.LogDebug("AI Engine route {Route} returned HTTP {StatusCode}", route, status); // no key, no body

            if (status == 200)
            {
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    return doc.RootElement.Clone();
                }
                catch (JsonException exception)
                {
                    throw new EngineCallException($"The AI Engine {route} answer is not valid JSON.", status, isMalformed: true, inner: exception);
                }
            }

            throw BuildError(route, response, body, status);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw new EngineCallException($"The AI Engine {route} call timed out.", isTimeout: true, inner: exception);
        }
        catch (HttpRequestException exception)
        {
            throw new EngineCallException("The AI Engine service could not be reached.", isNetwork: true, inner: exception);
        }
    }

    private static EngineCallException BuildError(string route, HttpResponseMessage response, byte[] body, int status)
    {
        var retryAfter = ParseRetryAfter(response);
        try
        {
            var error = AiContract2Json.ParseErrorBody(body).Error;
            return new EngineCallException(
                string.IsNullOrEmpty(error.Message) ? $"The AI Engine returned HTTP {status}." : error.Message,
                status, error.Code, retryAfter, error.Details);
        }
        catch (AiEngineAnalyseException)
        {
            // A proxy's 502/504 page, or anything else that is not an engine ErrorBody: keep the status only.
            return new EngineCallException($"The AI Engine {route} returned HTTP {status}.", status, null, retryAfter);
        }
    }

    internal static long? ParseRetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return (long)Math.Max(0, delta.TotalSeconds);
        }

        if (response.Headers.TryGetValues("Retry-After", out var values)
            && long.TryParse(values.FirstOrDefault()?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds))
        {
            return seconds;
        }

        return null;
    }

    private static async Task<byte[]> ReadCappedAsync(HttpResponseMessage response, long maxBytes, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is long declared && declared > maxBytes)
        {
            throw new EngineCallException($"The AI Engine answer exceeds the {maxBytes}-byte limit.", (int)response.StatusCode, isMalformed: true);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16_384];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new EngineCallException($"The AI Engine answer exceeds the {maxBytes}-byte limit.", (int)response.StatusCode, isMalformed: true);
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
