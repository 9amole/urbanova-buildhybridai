using System.Text.Json.Nodes;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Loads the SYNTHETIC contract fixtures under <c>Fixtures/Pipeline</c> (see the fixture README
/// in that folder). The fixtures are contract-derived samples authored for unit tests only:
/// they are not real AI/Data pipeline output and must never be used as production results.
/// Additional defect cases are produced by mutating the valid fixture in memory.
/// </summary>
internal static class PipelineFixtures
{
    public const string ValidHigh = "pipeline-response.synthetic.valid-high.json";
    public const string ValidLow = "pipeline-response.synthetic.valid-low.json";
    public const string BoundaryScores = "pipeline-response.synthetic.boundary-scores.json";
    public const string UnknownAdditiveFields = "pipeline-response.synthetic.unknown-additive-fields.json";
    public const string MissingSection = "pipeline-response.synthetic.missing-section.json";
    public const string InvalidZoneReference = "pipeline-response.synthetic.invalid-zone-reference.json";
    public const string InvalidClassificationTotal = "pipeline-response.synthetic.invalid-classification-total.json";
    public const string UnsupportedSchemaVersion = "pipeline-response.synthetic.unsupported-schema-version.json";
    public const string ProxyRequest = "pipeline-request.synthetic.proxy.json";

    public static string Directory { get; } = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Pipeline");

    /// <summary>Reads a fixture as raw text.</summary>
    public static string ReadRaw(string fileName)
        => File.ReadAllText(Path.Combine(Directory, fileName));

    /// <summary>
    /// Parses the valid fixture, applies an in-memory mutation and returns the resulting JSON
    /// string (for <see cref="PipelineResponseJson.TryDeserialize"/> flows).
    /// </summary>
    public static string BuildHighVariantJson(Action<JsonObject> mutation)
    {
        var root = JsonNode.Parse(ReadRaw(ValidHigh))!.AsObject();
        mutation(root);
        return root.ToJsonString();
    }

    /// <summary>Parses the valid fixture, applies an in-memory mutation and deserializes it.</summary>
    public static PipelineAnalysisResponse BuildHighVariant(Action<JsonObject> mutation)
        => PipelineResponseJson.Deserialize(BuildHighVariantJson(mutation));
}
