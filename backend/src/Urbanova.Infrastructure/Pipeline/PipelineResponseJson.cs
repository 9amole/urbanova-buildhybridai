using System.Text.Json;
using System.Text.Json.Serialization;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Infrastructure.Pipeline;

/// <summary>
/// Serialization policy for the approved AI/Data pipeline response contract
/// (schema version 2.0). Field names are mapped explicitly through [JsonPropertyName] on the
/// Application contract models; this class supplies JSON mechanics only:
/// <list type="bullet">
/// <item>exact property-name matching (no case-insensitive fallback),</item>
/// <item>strict number handling (string-encoded numbers are rejected),</item>
/// <item>string enums only — numeric enum values are rejected and unknown names fail parsing,</item>
/// <item>unknown additive members are tolerated and captured via [JsonExtensionData] at the
/// envelope / section level (forward-compatibility policy).</item>
/// </list>
/// No DI registration, no transport, no HTTP: this is a pure parser utility used by tests today
/// and by the future pipeline invocation adapter once the transport is confirmed.
/// </summary>
public static class PipelineResponseJson
{
    /// <summary>Strict reader options for pipeline response payloads.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions() => new()
    {
        PropertyNamingPolicy = null, // exact contract names via [JsonPropertyName]
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
    };

    /// <summary>
    /// Deserializes a pipeline response payload, or throws <see cref="JsonException"/> for
    /// malformed JSON, wrong known-field types, unknown enum values or a null root.
    /// </summary>
    public static PipelineAnalysisResponse Deserialize(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize<PipelineAnalysisResponse>(json, Options)
            ?? throw new JsonException("Pipeline response payload deserialized to null.");
    }

    /// <summary>
    /// Non-throwing parse for caller pipelines: deserialization failures are converted into a
    /// structured <see cref="PipelineValidationError"/> with the stable
    /// <see cref="PipelineValidationCodes.JsonInvalid"/> code and the failing JSON path.
    /// The message is deliberately generic (no raw payload content).
    /// </summary>
    public static bool TryDeserialize(
        string? json,
        out PipelineAnalysisResponse? response,
        out PipelineValidationError? error)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            response = null;
            error = new(PipelineValidationCodes.JsonInvalid, "$", "Pipeline response payload is empty.");
            return false;
        }

        try
        {
            response = Deserialize(json);
            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            response = null;
            error = new(
                PipelineValidationCodes.JsonInvalid,
                NormalizePath(ex.Path),
                "The payload is not a valid pipeline response for schema version 2.0.");
            return false;
        }
    }

    /// <summary>
    /// Serializes a validated pipeline response with the same strict options as
    /// <see cref="Deserialize"/>. Used when serving a stored result: the deserialized, fully
    /// validated response is written back as an exact schema 2.0 payload (root document, no
    /// wrapper), never as the raw stored text and never through different serializer settings.
    /// The shared <see cref="Options"/> instance is never mutated.
    /// </summary>
    public static byte[] SerializeToUtf8Bytes(PipelineAnalysisResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        return JsonSerializer.SerializeToUtf8Bytes(response, Options);
    }

    /// <summary>Maps System.Text.Json's "$.a.b[0]" paths onto the validator's "a.b[0]" convention.</summary>
    private static string NormalizePath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path == "$")
        {
            return "$";
        }

        var normalized = path.StartsWith("$.", StringComparison.Ordinal) ? path[2..] : path;
        return normalized.Length == 0 ? "$" : normalized;
    }
}
