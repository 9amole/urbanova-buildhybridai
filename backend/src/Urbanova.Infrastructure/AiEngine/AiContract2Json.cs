using System.Text.Json;
using System.Text.Json.Serialization;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.Infrastructure.AiEngine;

/// <summary>
/// Strict JSON policy specific to the private AI Engine Contract 2.0 boundary (E3). Case-sensitive matching;
/// exact snake_case wire names; no comments; no trailing commas; strict number handling; enum strings only
/// (integer enums rejected); bounded max depth; duplicate member rejection; NaN/Infinity rejection; malformed
/// UTF-8 rejection. <b>Does not weaken the existing public Pipeline JSON policy.</b> No raw body is ever logged.
/// </summary>
internal static class AiContract2Json
{
    public const int MaxDepth = AiContract2.MaxJsonDepth;

    private static readonly JsonStringEnumConverter EnumConverter = new(allowIntegerValues: false);

    /// <summary>Output serializer options: exact names, omit nulls, deterministic order, snake_case, enum strings.</summary>
    public static readonly JsonSerializerOptions WriteOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.Strict,
        MaxDepth = MaxDepth,
        WriteIndented = false,
    };

    /// <summary>Strict re-parse options for the closed request model.</summary>
    public static readonly JsonSerializerOptions StrictRequestOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = MaxDepth,
        NumberHandling = JsonNumberHandling.Strict,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    /// <summary>Strict parse options for responses: duplicate rejection + strict scalars; additive unknown members tolerated.</summary>
    public static readonly JsonSerializerOptions StrictResponseOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = MaxDepth,
        NumberHandling = JsonNumberHandling.Strict,
        AllowDuplicateProperties = false,
    };

    static AiContract2Json()
    {
        WriteOptions.Converters.Add(EnumConverter);
        StrictRequestOptions.Converters.Add(EnumConverter);
        StrictResponseOptions.Converters.Add(EnumConverter);
    }

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = MaxDepth,
        AllowDuplicateProperties = false,
    };

    /// <summary>Serialize a private request to deterministic UTF-8 JSON bytes (exact snake_case; no nulls; no binary).</summary>
    public static byte[] SerializeRequestToUtf8(AiAnalyseEnvelope request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return JsonSerializer.SerializeToUtf8Bytes(request, WriteOptions);
    }

    /// <summary>Strictly re-parse a private Contract 2.0 request (closed; duplicate/unknown rejected; strict numbers; no NaN/Infinity).</summary>
    public static AiAnalyseEnvelope ParseRequest(ReadOnlyMemory<byte> utf8Json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, DocumentOptions);
        }
        catch (JsonException exception)
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.InvalidRequest, "The private request is not valid strict JSON.", exception);
        }

        using (document)
        {
            try
            {
                return document.RootElement.Deserialize<AiAnalyseEnvelope>(StrictRequestOptions)
                    ?? throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.InvalidRequest, "The private request is not an object.");
            }
            catch (JsonException exception)
            {
                throw new AiEngineAnalyseException(
                    AiEngineAnalyseFailureKind.InvalidRequest, "The private request is not a valid Contract 2.0 envelope.", exception);
            }
        }
    }

    /// <summary>
    /// Strictly parse a bounded Contract 2.0 <c>AnalyseResponse</c> from UTF-8 bytes. Malformed UTF-8/JSON, duplicate
    /// members, wrong scalar types, integer enums, missing required sections and unsupported contract versions are
    /// rejected. Additive unknown members are tolerated. No raw body in the error.
    /// </summary>
    public static AiContractAnalyseResponse ParseAnalyseResponse(ReadOnlyMemory<byte> utf8Json, string expectedRequestId, string expectedJobId)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, DocumentOptions);
        }
        catch (JsonException exception)
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The analyse response is not valid strict JSON.", exception);
        }

        using (document)
        {
            AiContractAnalyseResponse response;
            try
            {
                response = document.RootElement.Deserialize<AiContractAnalyseResponse>(StrictResponseOptions)
                    ?? throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The analyse response is not an object.");
            }
            catch (JsonException exception)
            {
                throw new AiEngineAnalyseException(
                    AiEngineAnalyseFailureKind.MalformedResponse, "The analyse response is not a valid Contract 2.0 analyse response.", exception);
            }

            ValidateAnalyseResponse(response, expectedRequestId, expectedJobId);
            return response;
        }
    }

    private static void ValidateAnalyseResponse(AiContractAnalyseResponse response, string expectedRequestId, string expectedJobId)
    {
        // Unsupported contract versions rejected.
        if (!string.Equals(response.ContractVersion, AiContract2.ContractVersion, StringComparison.Ordinal))
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "Unsupported analyse response contract_version.");
        }

        if (!string.Equals(response.Result.ContractVersion, AiContract2.ContractVersion, StringComparison.Ordinal))
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "Unsupported result contract_version.");
        }

        // Required response fields validated.
        if (string.IsNullOrEmpty(response.JobId))
        {
            throw MissingResponse("job_id");
        }

        if (!string.Equals(response.JobId, expectedJobId, StringComparison.OrdinalIgnoreCase))
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.CorrelationMismatch, "Analyse response job_id does not match the submitted job.");
        }

        var result = response.Result;
        if (string.IsNullOrEmpty(result.EngineVersion)) throw MissingResponse("result.engine_version");
        if (string.IsNullOrEmpty(result.AnalysisVersion)) throw MissingResponse("result.analysis_version");
        if (string.IsNullOrEmpty(result.InputFingerprint)) throw MissingResponse("result.input_fingerprint");
        if (string.IsNullOrEmpty(result.GeneratedAt)) throw MissingResponse("result.generated_at");
        if (result.Designs is null) throw MissingResponse("result.designs");
        if (result.Datasets is null) throw MissingResponse("result.datasets");
        if (result.ProviderRequests is null) throw MissingResponse("result.provider_requests");
        if (result.Warnings is null) throw MissingResponse("result.warnings");
        if (result.Limitations is null) throw MissingResponse("result.limitations");

        // Correlation: response request_id must match submitted request; never sourced from response.
        if (!string.Equals(result.RequestId, expectedRequestId, StringComparison.Ordinal))
        {
            throw new AiEngineAnalyseException(
                AiEngineAnalyseFailureKind.CorrelationMismatch, "Analyse result request_id does not match the submitted request correlation id.");
        }

        // Files + timings (service envelope) required + validated.
        if (response.Files is null) throw MissingResponse("files");
        foreach (var file in response.Files)
        {
            if (string.IsNullOrEmpty(file.Path)) throw MissingResponse("files[].path");
            if (string.IsNullOrEmpty(file.MediaType)) throw MissingResponse("files[].media_type");
            if (file.Bytes < 0) throw MissingResponse("files[].bytes");
            if (string.IsNullOrEmpty(file.Sha256) || !IsSha256(file.Sha256)) throw MissingResponse("files[].sha256");
        }

        if (response.Timings is null) throw MissingResponse("timings");
        if (!double.IsFinite(response.Timings.TotalS) || response.Timings.TotalS < 0) throw MissingResponse("timings.total_s");
        if (response.Timings.Modules is null) throw MissingResponse("timings.modules");
        foreach (var kvp in response.Timings.Modules)
        {
            if (!double.IsFinite(kvp.Value) || kvp.Value < 0) throw MissingResponse("timings.modules[]");
        }
    }

    private static bool IsSha256(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (var c in value)
        {
            var ok = c is >= '0' and <= '9' or >= 'a' and <= 'f';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private static AiEngineAnalyseException MissingResponse(string field) =>
        new(AiEngineAnalyseFailureKind.MalformedResponse, $"The analyse response is missing or has an invalid required member '{field}'.");

    /// <summary>Strictly parse upstream ErrorBody (duplicate/unknown rejected; strict scalars; known code; no raw body).</summary>
    public static AiContractErrorBody ParseErrorBody(ReadOnlyMemory<byte> utf8Json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8Json, DocumentOptions);
        }
        catch (JsonException exception)
        {
            throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The upstream error body is not valid strict JSON.", exception);
        }

        using (document)
        {
            AiContractErrorBody errorBody;
            try
            {
                // Upstream ErrorBody/ErrorInfo/ErrorDetail are not extra="forbid": additive unknown members are
                // tolerated exactly as upstream tolerates them. Duplicates, wrong scalar types, unknown codes and
                // missing required members are still rejected by the strict document/parse checks below.
                errorBody = document.RootElement.Deserialize<AiContractErrorBody>(StrictResponseOptions)
                    ?? throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The upstream error body is not an object.");
            }
            catch (JsonException exception)
            {
                throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The upstream error body is not a valid ErrorBody.", exception);
            }

            var info = errorBody.Error ?? throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The upstream error body is missing 'error'.");
            if (string.IsNullOrEmpty(info.Code)) throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The upstream error body is missing 'code'.");
            if (info.Message is null) throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The upstream error body is missing 'message'.");
            if (!AiContractErrorCodes.IsKnown(info.Code)) throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "The upstream error body has an unknown 'code'.");
            // retryable is non-nullable bool; strict parse already rejected missing/wrong type.
            if (info.Details is null) info.Details = [];
            foreach (var detail in info.Details)
            {
                if (detail.Msg is null) throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "An upstream error detail is missing 'msg'.");
                foreach (var loc in detail.Loc)
                {
                    if (loc.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
                    {
                        throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "An upstream error 'loc' segment must be a string or integer.");
                    }

                    if (loc.ValueKind == JsonValueKind.Number && !loc.TryGetInt64(out _))
                    {
                        throw new AiEngineAnalyseException(AiEngineAnalyseFailureKind.MalformedResponse, "An upstream error 'loc' integer segment is invalid.");
                    }
                }
            }

            return errorBody;
        }
    }
}
