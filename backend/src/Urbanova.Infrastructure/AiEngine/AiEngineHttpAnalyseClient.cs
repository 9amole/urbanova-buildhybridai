using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.Infrastructure.AiEngine;

/// <summary>
/// HttpClient implementation of <see cref="IAiEngineAnalyseClient"/> for the private AI Engine Contract 2.0
/// <c>POST /internal/v2/analyse</c> route. <b>E3 only: no live-work claim, no Worker, no persistence, no artifact
/// write, no public route, no automatic retry, no X-Mock-Scenario.</b> Sends exactly one <c>X-Service-Key</c> and
/// exactly one <c>X-Request-Id</c>; strict bounded UTF-8 JSON; strict ErrorBody; preserves Retry-After; classifies
/// timeout separately from caller cancellation (caller cancellation rethrown unwrapped); automatic redirects are
/// disabled (dedicated handler); the service key and raw bodies are never logged or placed in exceptions.
/// </summary>
internal sealed class AiEngineHttpAnalyseClient : IAiEngineAnalyseClient
{
    /// <summary>Exact private route.</summary>
    public const string AnalyseRoute = AiContract2.AnalyseRoute;

    private readonly HttpClient _httpClient;
    private readonly AiEngineServiceOptions _options;
    private readonly ILogger<AiEngineHttpAnalyseClient> _logger;

    public AiEngineHttpAnalyseClient(
        HttpClient httpClient,
        IOptions<AiEngineServiceOptions> options,
        ILogger<AiEngineHttpAnalyseClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        // We manage timeout ourselves (linked CTS) to distinguish timeout from caller cancellation; disable HttpClient's.
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
    }

    public async Task<AiContractAnalyseResponse> AnalyseAsync(
        AiAnalyseEnvelope request,
        string requestId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested(); // already-cancelled caller: no transport attempt

        // ---- validate correlation + envelope before transport (fail closed) ----
        string correlationId;
        try
        {
            correlationId = AiAnalyseMapper.RequireRequestId(requestId);
        }
        catch (AiAnalyseMappingException exception)
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.InvalidRequest, exception.Message, exception);
        }

        if (!string.Equals(request.Request.RequestId, correlationId, StringComparison.Ordinal))
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.CorrelationMismatch, "request.request_id must match the submitted X-Request-Id correlation authority.");
        }

        ValidateEnvelope(request, correlationId);

        // ---- strict bounded serialization ----
        var body = AiContract2Json.SerializeRequestToUtf8(request);
        var maxRequestBytes = _options.MaxAnalyseRequestBytes;
        if (body.LongLength > maxRequestBytes)
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.InvalidRequest,
                $"The private analyse request exceeds the {maxRequestBytes}-byte limit."); // no body in exception
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, BuildUri())
        {
            Content = new ByteArrayContent(body),
        };
        httpRequest.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

        // exactly one service key + one request id; never X-Mock-Scenario; scrub any duplicates
        httpRequest.Headers.Remove(AiContract2.ServiceKeyHeaderName);
        httpRequest.Headers.Remove(AiContract2.RequestIdHeaderName);
        httpRequest.Headers.Remove("X-Mock-Scenario");
        httpRequest.Headers.Add(AiContract2.ServiceKeyHeaderName, RequireServiceKey());
        httpRequest.Headers.Add(AiContract2.RequestIdHeaderName, correlationId);

        // ---- caller cancellation + separate client safety timeout ----
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_options.WorkRequestTimeoutSeconds));

        HttpResponseMessage response;
        try
        {
            response = await _httpClient
                .SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // caller cancellation unwrapped
        }
        catch (OperationCanceledException exception)
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.Timeout,
                "The AI Engine analyse request timed out (E3 client safety bound; not an upstream SLA).",
                exception);
        }
        catch (HttpRequestException exception)
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.Network,
                "The AI Engine service could not be reached.", // no key/body; inner has no key
                exception);
        }

        using (response)
        {
            // echoed X-Request-Id, if present, must match; response never replaces .NET correlation
            if (response.Headers.TryGetValues(AiContract2.RequestIdHeaderName, out var echoed))
            {
                var first = echoed.FirstOrDefault();
                if (first is not null && !string.Equals(first, correlationId, StringComparison.Ordinal))
                {
                    throw new AiEngineAnalyseException(
                        AiEngineAnalyseFailureKind.CorrelationMismatch, "Echoed X-Request-Id does not match the submitted correlation id.");
                }
            }

            // ---- strict bounded response read ----
            var maxResponseBytes = _options.MaxAnalyseResponseBytes;
            RejectOversizedContentLength(response, maxResponseBytes);
            var responseBody = await ReadCappedBodyAsync(response, maxResponseBytes, timeoutCts.Token, cancellationToken).ConfigureAwait(false);

            var statusCode = (int)response.StatusCode;
            _logger.LogDebug("AI Engine analyse route {Route} returned HTTP {StatusCode}", AnalyseRoute, statusCode); // no key/body

            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw BuildUpstreamError(response, responseBody, statusCode);
            }

            // ---- strict result parsing + correlation ----
            return AiContract2Json.ParseAnalyseResponse(responseBody, correlationId, request.JobId);
        }
    }

    // ------------------------------------------------------------------ request validation
    private static void ValidateEnvelope(AiAnalyseEnvelope request, string correlationId)
    {
        if (request.Request is null)
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.InvalidRequest, "request is required.");
        }

        if (!string.Equals(request.Request.ContractVersion, AiContract2.ContractVersion, StringComparison.Ordinal))
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.InvalidRequest, "Unsupported contract_version.");
        }

        var tenant = request.TenantId;
        if (string.IsNullOrEmpty(tenant)
            || tenant.Length > 64 // bound before the regex; upstream pattern max is 64
            || !System.Text.RegularExpressions.Regex.IsMatch(tenant, AiContract2.TenantIdPattern))
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.InvalidRequest, "tenant_id is invalid.");
        }

        if (!Guid.TryParse(request.JobId, out var jobId) || jobId == Guid.Empty)
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.InvalidRequest, "job_id must be a non-empty GUID.");
        }

        var jobCanonical = jobId.ToString("D", CultureInfo.InvariantCulture).ToLowerInvariant();
        var wantPrefix = string.Format(CultureInfo.InvariantCulture, AiContract2.OutputPrefixFormat, tenant, jobCanonical);
        if (!string.Equals(request.OutputPrefix, wantPrefix, StringComparison.Ordinal))
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.InvalidRequest, "output_prefix does not match tenants/{tenant_id}/jobs/{job_id}.");
        }

        // request_id correlation already checked; nothing untrusted is read back.
    }

    private string RequireServiceKey()
    {
        var key = _options.ServiceKey;
        if (string.IsNullOrEmpty(key))
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.InvalidRequest, "AiEngineService:ServiceKey is required; no fallback to Jwt:Key or AiEngine:BridgeKey."); // value never echoed
        }

        return key;
    }

    // ------------------------------------------------------------------ response size enforcement
    private static void RejectOversizedContentLength(HttpResponseMessage response, long maxBytes)
    {
        if (response.Content is { } content && content.Headers.ContentLength is long declared && declared > maxBytes)
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.MalformedResponse, $"The AI Engine response exceeds the {maxBytes}-byte limit."); // no body
        }
    }

    private async Task<byte[]> ReadCappedBodyAsync(
        HttpResponseMessage response, long maxBytes, CancellationToken timeoutToken, CancellationToken callerToken)
    {
        if (response.Content is not { } content)
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The AI Engine response has no body.");
        }

        Stream stream;
        try
        {
            stream = await content.ReadAsStreamAsync(timeoutToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.Timeout, "The AI Engine analyse response timed out.", exception);
        }

        using (stream)
        using (var buffer = new MemoryStream())
        {
            var chunk = new byte[16_384];
            while (true)
            {
                // caller cancellation unwrapped; timeout distinct
                int read;
                try
                {
                    read = await stream.ReadAsync(chunk, timeoutToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException exception)
                {
                    throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.Timeout, "The AI Engine analyse response timed out.", exception);
                }

                if (read == 0)
                {
                    break;
                }

                if (buffer.Length + read > maxBytes)
                {
                    throw new AiEngineAnalyseException(
                        AiEngineAnalyseFailureKind.MalformedResponse, $"The AI Engine response exceeds the {maxBytes}-byte limit."); // no body
                }

                buffer.Write(chunk, 0, read); // memory stream; no cancellation
            }

            return buffer.ToArray();
        }
    }

    // ------------------------------------------------------------------ error mapping
    private static AiEngineAnalyseException BuildUpstreamError(HttpResponseMessage response, byte[] body, int statusCode)
    {
        string? retryAfterRaw = null;
        long? retryAfterSeconds = null;
        if (response.Headers.TryGetValues("Retry-After", out var retryValues))
        {
            retryAfterRaw = retryValues.FirstOrDefault(); // preserve verbatim; malformed not applied
            if (retryAfterRaw is not null
                && long.TryParse(retryAfterRaw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                && seconds >= 0
                && !retryAfterRaw.Trim().StartsWith('+')
                && !retryAfterRaw.Trim().StartsWith('-'))
            {
                retryAfterSeconds = seconds;
            }
        }

        // strict ErrorBody; oversized already capped; raw body never in exception
        AiContractErrorBody errorBody;
        try
        {
            errorBody = AiContract2Json.ParseErrorBody(body);
        }
        catch (AiEngineAnalyseException)
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.MalformedResponse,
                $"The AI Engine returned HTTP {statusCode} with an invalid ErrorBody.",
                statusCode,
                null,
                retryAfterRaw,
                retryAfterSeconds);
        }

        var code = errorBody.Error.Code;
        var kind = Classify(statusCode, code, out var mockOnly, out var liveNotImplemented);
        var message = string.IsNullOrEmpty(errorBody.Error.Message)
            ? $"The AI Engine returned HTTP {statusCode}."
            : errorBody.Error.Message; // upstream message (no raw body, no key)

        return new AiEngineAnalyseException(kind, message, statusCode, errorBody, retryAfterRaw, retryAfterSeconds, mockOnly, liveNotImplemented);
    }

    private static AiEngineAnalyseFailureKind Classify(int statusCode, string code, out bool mockOnly, out bool liveNotImplemented)
    {
        mockOnly = false;
        liveNotImplemented = false;

        // status + code combination; only evidence-backed mappings; no live claims for 409/429/live-503-busy/live-504-deadline
        if (statusCode == 400 && code == AiContractErrorCodes.BadJson) return AiEngineAnalyseFailureKind.BadJson;
        if (statusCode == 401 && code == AiContractErrorCodes.Unauthorised) return AiEngineAnalyseFailureKind.Unauthorised;
        if (statusCode == 404 && code == AiContractErrorCodes.NotFound) return AiEngineAnalyseFailureKind.NotFound;
        if (statusCode == 413 && code == AiContractErrorCodes.TooLarge) return AiEngineAnalyseFailureKind.TooLarge;
        if (statusCode == 415 && code == AiContractErrorCodes.UnsupportedFile) return AiEngineAnalyseFailureKind.UnsupportedFile;
        if (statusCode == 422 && code == AiContractErrorCodes.InvalidRequest) return AiEngineAnalyseFailureKind.InvalidRequestUpstream;
        if (statusCode == 500 && code == AiContractErrorCodes.Internal) return AiEngineAnalyseFailureKind.Internal;
        if (statusCode == 501 && code == AiContractErrorCodes.NotImplemented) { liveNotImplemented = true; return AiEngineAnalyseFailureKind.NotImplemented; }
        if (statusCode == 503 && code == AiContractErrorCodes.NotReady) return AiEngineAnalyseFailureKind.NotReady;
        if (statusCode == 503 && code == AiContractErrorCodes.Busy) { mockOnly = true; return AiEngineAnalyseFailureKind.BusyMockOnly; }
        if (statusCode == 504 && code == AiContractErrorCodes.Deadline) { mockOnly = true; return AiEngineAnalyseFailureKind.DeadlineMockOnly; }

        // e.g. 409 job_running, 429 rate_limited, 499 cancelled, or any other status: parse + preserve, no live mapping.
        return AiEngineAnalyseFailureKind.UpstreamError;
    }

    private Uri BuildUri()
    {
        var baseUrl = _options.BaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.InvalidRequest,
                "AiEngineService:Enabled is false or AiEngineService:BaseUrl is not configured; there is no analyse destination.");
        }

        var baseUri = new Uri(baseUrl.TrimEnd('/') + "/", UriKind.Absolute);
        // exact private route; a path-base on BaseUrl is preserved
        var relative = AnalyseRoute.TrimStart('/');
        return new Uri(baseUri, relative);
    }
}
