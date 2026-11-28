using System.Text.Json;
using Urbanova.Application.AiEngine;

namespace Urbanova.Infrastructure.AiEngine;

/// <summary>
/// Strict parse policy for private AI Engine probe payloads (upstream contract 2.0). Wire names
/// are the upstream snake_case names; the client rejects malformed JSON and incompatible shapes
/// via <see cref="AiEngineProbeException.Kind"/> = <see cref="AiEngineProbeFailureKind.MalformedResponse"/>.
/// </summary>
internal static class AiEngineStrictJson
{
    /// <summary>Case-sensitive matching; the upstream names are snake_case, so camelCase would silently mismatch.</summary>
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = false,
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 64,
    };

    public static JsonDocument ParseDocument(byte[] body)
    {
        try
        {
            return JsonDocument.Parse(body, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64,
            });
        }
        catch (JsonException exception)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                "The AI Engine response is not valid JSON.",
                exception);
        }
    }

    public static T? Deserialize<T>(JsonDocument document) where T : class
    {
        try
        {
            return document.RootElement.Deserialize<T>(Options);
        }
        catch (JsonException exception)
        {
            throw new AiEngineProbeException(
                AiEngineProbeFailureKind.MalformedResponse,
                $"The AI Engine response is not compatible with the expected contract: {exception.Message}",
                exception);
        }
    }
}
