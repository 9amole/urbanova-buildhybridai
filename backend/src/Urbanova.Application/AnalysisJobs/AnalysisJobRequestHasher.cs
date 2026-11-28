using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Canonical JSON + SHA-256 fingerprinting for durable analysis-job submissions.
/// <para>
/// The canonical form is compact JSON with object properties sorted by name (ordinal) and
/// numbers normalized through their round-trippable double value. It is produced only from the
/// already validated <see cref="PythonAnalysisPipelineRequest"/>, so semantically identical
/// requests (member order, whitespace, insignificant numeric formatting) produce the same
/// payload and hash while array order — which is meaningful for polygons and rings — is
/// preserved.
/// </para>
/// <para>
/// The request hash covers the project id, the canonical Python request JSON, the captured
/// execution mode and the public clip flag. It deliberately excludes the submitting user, job
/// id, timestamps, retries, lease/output paths and credentials. The per-user idempotency key is
/// derived separately by <see cref="Urbanova.Domain.Entities.AnalysisJob"/>.
/// </para>
/// <para>Pure and deterministic: no clock, environment, I/O or persistence access.</para>
/// </summary>
public static class AnalysisJobRequestHasher
{
    private const string RequestHashDomain = "urbanova.analysis-job.request.v1";

    /// <summary>Length of a lowercase SHA-256 hex digest.</summary>
    public const int HashLength = 64;

    /// <summary>
    /// Serializes the exact Python request body into canonical JSON. The input must already have
    /// passed request validation; this method performs no scientific checks.
    /// </summary>
    public static string Canonicalize(PythonAnalysisPipelineRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var element = JsonSerializer.SerializeToElement(request);
        return Canonicalize(element);
    }

    /// <summary>Canonicalizes an arbitrary JSON value using the documented stable rules.</summary>
    public static string Canonicalize(JsonElement element)
    {
        using var stream = new MemoryStream();

        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            WriteCanonical(writer, element);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    /// Computes the lowercase SHA-256 request hash. The versioned, newline-separated framing
    /// makes the project/mode/clip/payload components unambiguous.
    /// </summary>
    public static string ComputeRequestHash(
        Guid projectId,
        string canonicalRequestJson,
        AiPipelineMode pipelineMode,
        bool clipToBoundary)
    {
        if (projectId == Guid.Empty)
            throw new ArgumentException("A request hash requires a project id.", nameof(projectId));
        if (string.IsNullOrWhiteSpace(canonicalRequestJson))
            throw new ArgumentException("A canonical request payload is required.", nameof(canonicalRequestJson));

        var mode = pipelineMode switch
        {
            AiPipelineMode.Proxy => 0,
            AiPipelineMode.Satellite => 1,
            _ => throw new ArgumentOutOfRangeException(nameof(pipelineMode), "Pipeline mode must be a defined value."),
        };

        var material = $"{RequestHashDomain}\n{projectId:D}\n{mode}\n{(clipToBoundary ? 1 : 0)}\n{canonicalRequestJson}";

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(material)));
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();

                foreach (var property in element.EnumerateObject()
                             .OrderBy(candidate => candidate.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();

                foreach (var item in element.EnumerateArray())
                {
                    WriteCanonical(writer, item);
                }

                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;

            case JsonValueKind.Number:
                if (element.TryGetDouble(out var number) && double.IsFinite(number))
                {
                    writer.WriteNumberValue(number);
                }
                else
                {
                    // Out-of-double-range literals are preserved verbatim rather than rejected;
                    // validated scientific values never reach this branch.
                    writer.WriteRawValue(element.GetRawText(), skipInputValidation: true);
                }

                break;

            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;

            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;

            case JsonValueKind.Null:
                writer.WriteNullValue();
                break;

            default:
                throw new ArgumentException("Canonical JSON requires a defined JSON value.", nameof(element));
        }
    }
}
