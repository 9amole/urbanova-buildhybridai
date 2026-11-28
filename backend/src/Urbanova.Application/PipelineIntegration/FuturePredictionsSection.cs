using System.Text.Json;
using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Contract Object 9 — <c>future_predictions</c>: rule-based climate scenario projections
/// (SSP2-4.5 / SSP5-8.5 × 2050/2070). These are scenario estimates, not forecasts; the
/// scientific methodology is pending AI/Data validation and is carried verbatim, never
/// recomputed here.
/// </summary>
public sealed class FuturePredictionsSection
{
    [JsonPropertyName("methodology")]
    public string? Methodology { get; init; }

    [JsonPropertyName("baseline")]
    public FutureBaseline? Baseline { get; init; }

    [JsonPropertyName("climate_scenarios")]
    public List<ClimateScenarioProjection>? ClimateScenarios { get; init; }

    [JsonPropertyName("seasonal_context")]
    public SeasonalContext? SeasonalContext { get; init; }

    [JsonPropertyName("intervention_effectiveness_note")]
    public string? InterventionEffectivenessNote { get; init; }

    /// <summary>Unknown additive members of this section.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? AdditionalFields { get; init; }
}

public sealed class FutureBaseline
{
    [JsonPropertyName("period")]
    public string? Period { get; init; }

    [JsonPropertyName("current_mean_tri")]
    public double? CurrentMeanTri { get; init; }

    [JsonPropertyName("current_hotspot_zones")]
    public int? CurrentHotspotZones { get; init; }
}

public sealed class ClimateScenarioProjection
{
    /// <summary>Scenario identifier, e.g. "SSP2-4.5". Modeled as a string because the contract
    /// only requires non-empty identifiers and does not define a closed enumeration.</summary>
    [JsonPropertyName("scenario")]
    public string? Scenario { get; init; }

    [JsonPropertyName("scenario_label")]
    public string? ScenarioLabel { get; init; }

    [JsonPropertyName("horizon_year")]
    public int? HorizonYear { get; init; }

    [JsonPropertyName("background_warming_c")]
    public double? BackgroundWarmingC { get; init; }

    [JsonPropertyName("uhi_amplification_c")]
    public double? UhiAmplificationC { get; init; }

    [JsonPropertyName("total_local_warming_c")]
    public double? TotalLocalWarmingC { get; init; }

    [JsonPropertyName("projected_mean_tri")]
    public double? ProjectedMeanTri { get; init; }

    [JsonPropertyName("tri_increase_vs_baseline")]
    public double? TriIncreaseVsBaseline { get; init; }

    [JsonPropertyName("projected_hotspot_zones_estimate")]
    public int? ProjectedHotspotZonesEstimate { get; init; }
}

public sealed class SeasonalContext
{
    [JsonPropertyName("summer_peak")]
    public SeasonalWindow? SummerPeak { get; init; }

    [JsonPropertyName("winter_min")]
    public SeasonalWindow? WinterMin { get; init; }
}

public sealed class SeasonalWindow
{
    /// <summary>Month range text, e.g. "June–September" (a string in the contract sample).</summary>
    [JsonPropertyName("months")]
    public string? Months { get; init; }

    [JsonPropertyName("typical_lst_offset_c")]
    public double? TypicalLstOffsetC { get; init; }

    [JsonPropertyName("typical_utci_offset_c")]
    public double? TypicalUtciOffsetC { get; init; }

    [JsonPropertyName("note")]
    public string? Note { get; init; }
}
