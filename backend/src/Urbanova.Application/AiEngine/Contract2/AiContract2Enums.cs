using System.Text.Json.Serialization;

namespace Urbanova.Application.AiEngine.Contract2;

/// <summary>Upstream <c>Objective</c> literal set (closed). Exact wire strings; integer enums are rejected.</summary>
internal enum AiContractObjective
{
    [JsonStringEnumMemberName("main_concerns")] MainConcerns,
    [JsonStringEnumMemberName("surface_heat")] SurfaceHeat,
    [JsonStringEnumMemberName("vegetation")] Vegetation,
    [JsonStringEnumMemberName("shade")] Shade,
    [JsonStringEnumMemberName("compare_alternatives")] CompareAlternatives,
    [JsonStringEnumMemberName("planning_compliance")] PlanningCompliance,
    [JsonStringEnumMemberName("data_gaps")] DataGaps,
}

/// <summary>Upstream design kind literal: <c>baseline</c> | <c>alternative</c>. Exactly one baseline is validated by the engine.</summary>
internal enum AiContractDesignKind
{
    [JsonStringEnumMemberName("baseline")] Baseline,
    [JsonStringEnumMemberName("alternative")] Alternative,
}

/// <summary>Upstream <c>RuleType</c> literal set (closed).</summary>
internal enum AiContractRuleType
{
    [JsonStringEnumMemberName("max_building_coverage_pct")] MaxBuildingCoveragePct,
    [JsonStringEnumMemberName("max_height_m")] MaxHeightM,
    [JsonStringEnumMemberName("max_floors")] MaxFloors,
    [JsonStringEnumMemberName("min_setback_m")] MinSetbackM,
    [JsonStringEnumMemberName("min_green_space_pct")] MinGreenSpacePct,
    [JsonStringEnumMemberName("min_open_space_pct")] MinOpenSpacePct,
    [JsonStringEnumMemberName("max_far")] MaxFar,
    [JsonStringEnumMemberName("plot_area_m2")] PlotAreaM2,
    [JsonStringEnumMemberName("permitted_land_use")] PermittedLandUse,
    [JsonStringEnumMemberName("parking_requirement")] ParkingRequirement,
}

/// <summary>Upstream <c>QuantityType</c> literal set (closed).</summary>
internal enum AiContractQuantityType
{
    [JsonStringEnumMemberName("green_space_added_m2")] GreenSpaceAddedM2,
    [JsonStringEnumMemberName("hard_surface_removed_m2")] HardSurfaceRemovedM2,
    [JsonStringEnumMemberName("trees_added_count")] TreesAddedCount,
    [JsonStringEnumMemberName("shade_structure_added_m2")] ShadeStructureAddedM2,
    [JsonStringEnumMemberName("building_footprint_removed_m2")] BuildingFootprintRemovedM2,
    [JsonStringEnumMemberName("cool_paving_m2")] CoolPavingM2,
}

/// <summary>Upstream <c>ModuleName</c> literal set (closed) for <c>settings.modules</c>.</summary>
internal enum AiContractModuleName
{
    [JsonStringEnumMemberName("climate_baseline")] ClimateBaseline,
    [JsonStringEnumMemberName("site_context")] SiteContext,
    [JsonStringEnumMemberName("land_cover")] LandCover,
    [JsonStringEnumMemberName("urban_form")] UrbanForm,
    [JsonStringEnumMemberName("vegetation")] Vegetation,
    [JsonStringEnumMemberName("surface_heat")] SurfaceHeat,
    [JsonStringEnumMemberName("solar_shade")] SolarShade,
    [JsonStringEnumMemberName("heat_stress")] HeatStress,
    [JsonStringEnumMemberName("planning_compliance")] PlanningCompliance,
    [JsonStringEnumMemberName("hotspots")] Hotspots,
    [JsonStringEnumMemberName("interventions")] Interventions,
}

/// <summary>Upstream result status literal: <c>succeeded</c> | <c>partially_succeeded</c> | <c>failed</c>. Required.</summary>
internal enum AiContractAnalysisStatus
{
    [JsonStringEnumMemberName("succeeded")] Succeeded,
    [JsonStringEnumMemberName("partially_succeeded")] PartiallySucceeded,
    [JsonStringEnumMemberName("failed")] Failed,
}

/// <summary>Upstream usage-context literal: <c>non_commercial_evaluation</c> | <c>commercial</c>. Required.</summary>
internal enum AiContractUsageContext
{
    [JsonStringEnumMemberName("non_commercial_evaluation")] NonCommercialEvaluation,
    [JsonStringEnumMemberName("commercial")] Commercial,
}
