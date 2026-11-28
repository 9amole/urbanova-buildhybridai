using Urbanova.Domain.Analysis;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>
/// Explicit registry of supported and candidate environmental analysis types (AE FR 001, BR 01, BR 04).
/// Governs what the engine advertises and executes.
/// </summary>
public sealed class AnalysisRegistry : IAnalysisRegistry
{
    private static readonly Dictionary<string, AnalysisTypeDescriptor> Descriptors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HeatAnalysis"] = new AnalysisTypeDescriptor(
            AnalysisType: "HeatAnalysis",
            DisplayName: "Urban Heat Island & Thermal Proxy Analysis",
            Purpose: "Calculates deterministic land surface temperature proxy across site design areas based on vegetation, shading, and albedo.",
            Status: AnalysisTypeStatus.Enabled,
            ScientificValidationStatus: "ProxyCalculationPendingFieldValidation",
            Metric: "LandSurfaceTempProxy",
            Unit: "Celsius",
            Method: "v0.1-weighted-area",
            MethodVersion: "0.1.0-mvp",
            EngineName: "HeatV01",
            RequiredInputs: ["ProjectGeometry", "EngineeringFile"],
            OptionalInputs: ["vegetationCoverPct", "albedo", "shadingPct"],
            SupportedOutputs: ["AreaValues", "ThermalZones", "ClassificationSummary"],
            Prerequisites: ["ValidEngineeringFile", "ValidSiteCoordinates", "Valid2DPolygonGeometry"],
            Limitations:
            [
                "2D proxy calculation based on surface properties",
                "Does not model 3D building wind or CFD microclimate",
                "Thermal concern indication is not a legal/health/engineering certification (BR 07)"
            ]),

        ["GreenAreaAnalysis"] = new AnalysisTypeDescriptor(
            AnalysisType: "GreenAreaAnalysis",
            DisplayName: "Green Area & Vegetation Coverage Analysis",
            Purpose: "Calculates mapped vegetation coverage, permeable surface ratios, and green area indicators.",
            Status: AnalysisTypeStatus.Planned,
            ScientificValidationStatus: "Planned",
            Metric: "GreenAreaRatio",
            Unit: "Percentage",
            Method: "v0.1-polygon-coverage",
            MethodVersion: "0.1.0-planned",
            EngineName: null,
            RequiredInputs: ["ProjectGeometry", "LandCoverLayers"],
            OptionalInputs: ["TargetGreenCoverageRatio"],
            SupportedOutputs: ["GreenCoverageRatio", "DeficitAreas"],
            Prerequisites: ["ApprovedMetricDefinition", "ValidatedLandCoverPolygons"],
            Limitations: ["Pending scientific metric approval (canopy vs mapped green space)"]),

        ["BuildingDensity"] = new AnalysisTypeDescriptor(
            AnalysisType: "BuildingDensity",
            DisplayName: "Building Footprint & Density Analysis",
            Purpose: "Calculates building footprint coverage and spatial density across design parcels.",
            Status: AnalysisTypeStatus.Planned,
            ScientificValidationStatus: "Planned",
            Metric: "BuildingFootprintRatio",
            Unit: "Ratio",
            Method: "v0.1-footprint-ratio",
            MethodVersion: "0.1.0-planned",
            EngineName: null,
            RequiredInputs: ["ProjectGeometry", "BuildingFootprintPolygons"],
            OptionalInputs: ["ZoningParcelBounds"],
            SupportedOutputs: ["BuildingCoverageRatio", "FloorAreaRatioProxy"],
            Prerequisites: ["ApprovedDensityMetric", "ValidatedBuildingGeometry"],
            Limitations: ["Pending metric definition (FAR vs building footprint coverage)"]),

        ["SunExposure"] = new AnalysisTypeDescriptor(
            AnalysisType: "SunExposure",
            DisplayName: "Solar Insolation & Sun Exposure Analysis",
            Purpose: "Calculates incident solar radiation hours across site surfaces.",
            Status: AnalysisTypeStatus.Planned,
            ScientificValidationStatus: "Planned",
            Metric: "SolarRadiationProxy",
            Unit: "kWh/m2/day",
            Method: "v0.1-solar-geometric",
            MethodVersion: "0.1.0-planned",
            EngineName: null,
            RequiredInputs: ["ProjectGeometry", "SiteLatitude", "SiteLongitude", "DateTimeRange"],
            OptionalInputs: ["SurroundingBuildingObstacles"],
            SupportedOutputs: ["DailyInsolationMap", "SunExposureHours"],
            Prerequisites: ["SolarPositionMethodology", "TemporalEnvironmentalInputs"],
            Limitations: ["Pending solar position and 3D geometry engine integration"]),

        ["Shading"] = new AnalysisTypeDescriptor(
            AnalysisType: "Shading",
            DisplayName: "Geometric Shade Cast & Obstacle Analysis",
            Purpose: "Evaluates building and canopy shade cast across pedestrian areas.",
            Status: AnalysisTypeStatus.Planned,
            ScientificValidationStatus: "Planned",
            Metric: "ShadingFraction",
            Unit: "Percentage",
            Method: "v0.1-raycast-proxy",
            MethodVersion: "0.1.0-planned",
            EngineName: null,
            RequiredInputs: ["ProjectGeometry", "BuildingHeights"],
            OptionalInputs: ["CanopyHeightLayers"],
            SupportedOutputs: ["ShadeFractionMap"],
            Prerequisites: ["BuildingHeightAttributes", "SolarVectorCalculation"],
            Limitations: ["Requires building height and 3D geometry input not present in 2D GeoJSON"]),

        ["WindAnalysis"] = new AnalysisTypeDescriptor(
            AnalysisType: "WindAnalysis",
            DisplayName: "Wind Microclimate & Aerodynamic Analysis",
            Purpose: "Evaluates wind funneling, stagnation zones, and pedestrian level wind comfort.",
            Status: AnalysisTypeStatus.Unavailable,
            ScientificValidationStatus: "Unverified",
            Metric: "WindSpeedProxy",
            Unit: "m/s",
            Method: "cfd-aerodynamic-simulation",
            MethodVersion: "0.0.0-unverified",
            EngineName: null,
            RequiredInputs: ["3DGeometryMesh", "PrevailingWindVectors", "BoundaryAtmosphericLayer"],
            OptionalInputs: ["RoughnessLength"],
            SupportedOutputs: ["PedestrianWindComfortMap", "StagnationAreas"],
            Prerequisites: ["ValidatedCFDEngine", "3DVolumetricGeometry", "AtmosphericBoundaryData"],
            Limitations: ["CFD aerodynamic simulation is out of scope for 2D Phase 1 MVP (BR 09)"]),

        ["OutdoorComfort"] = new AnalysisTypeDescriptor(
            AnalysisType: "OutdoorComfort",
            DisplayName: "Outdoor Thermal Comfort Analysis (UTCI / PET)",
            Purpose: "Evaluates physiological equivalent temperature and outdoor comfort indices.",
            Status: AnalysisTypeStatus.Unavailable,
            ScientificValidationStatus: "Unverified",
            Metric: "UTCIProxy",
            Unit: "Celsius",
            Method: "utci-empirical-model",
            MethodVersion: "0.0.0-unverified",
            EngineName: null,
            RequiredInputs: ["AirTemperature", "MeanRadiantTemperature", "RelativeHumidity", "WindSpeed"],
            OptionalInputs: ["MetabolicRate", "ClothingInsulation"],
            SupportedOutputs: ["ThermalStressCategory", "ComfortIndexMap"],
            Prerequisites: ["CompleteMultiVariableEnvironmentalDataset", "EmpiricalValidationAgainstFieldData"],
            Limitations: ["Multi-variable comfort index requires humidity, radiation, and wind observations"])
    };

    public IReadOnlyList<AnalysisTypeDescriptor> GetAll() =>
        Descriptors.Values.ToList();

    public AnalysisTypeDescriptor? TryGet(string analysisType) =>
        Descriptors.TryGetValue(analysisType, out var d) ? d : null;

    public bool IsEnabled(string analysisType) =>
        Descriptors.TryGetValue(analysisType, out var d) && d.Status == AnalysisTypeStatus.Enabled;
}
