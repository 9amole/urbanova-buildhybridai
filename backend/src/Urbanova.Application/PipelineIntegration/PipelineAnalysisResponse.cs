using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Root of the approved Urbanova analysis output contract (schema version 2.0, pipeline
/// version 4.0): exactly one <c>_schema</c> block plus the nine domain objects documented in
/// backend/docs/BACKEND_API_SPEC.md §2. Every section is nullable so that a missing section
/// is reported as a semantic validation error (<see cref="PipelineResponseValidator"/>)
/// instead of a deserialization failure.
/// Unknown additive members are tolerated and captured in <see cref="AdditionalFields"/>;
/// known fields stay strongly typed and are never defaulted.
/// </summary>
public sealed class PipelineAnalysisResponse
{
    [JsonPropertyName("_schema")]
    public PipelineSchemaInformation? Schema { get; init; }

    [JsonPropertyName("site_profile")]
    public SiteProfileSection? SiteProfile { get; init; }

    [JsonPropertyName("analysis_results")]
    public AnalysisResultsSection? AnalysisResults { get; init; }

    [JsonPropertyName("thermal_risk")]
    public ThermalRiskSection? ThermalRisk { get; init; }

    [JsonPropertyName("problem_areas")]
    public ProblemAreasSection? ProblemAreas { get; init; }

    [JsonPropertyName("cause_attribution")]
    public CauseAttributionSection? CauseAttribution { get; init; }

    [JsonPropertyName("recommendations")]
    public RecommendationsSection? Recommendations { get; init; }

    [JsonPropertyName("expected_impact")]
    public ExpectedImpactSection? ExpectedImpact { get; init; }

    [JsonPropertyName("cost_estimate")]
    public CostEstimateSection? CostEstimate { get; init; }

    [JsonPropertyName("future_predictions")]
    public FuturePredictionsSection? FuturePredictions { get; init; }

    /// <summary>Unknown additive top-level members (forward-compatibility policy).</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}
