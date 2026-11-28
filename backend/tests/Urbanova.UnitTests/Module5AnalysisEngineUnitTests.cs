using FluentAssertions;
using Microsoft.Extensions.Options;
using Urbanova.Application.Analysis;
using Urbanova.Domain;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.ValueObjects;
using Urbanova.Infrastructure.Analysis;

namespace Urbanova.UnitTests;

/// <summary>
/// Unit tests for Module 5: Analysis Engine (AE FR 001 - AE FR 021, BR 01 - BR 16).
/// Verifies registry governance, pre-flight parameter validation, boundary consistency,
/// clustering discrepancy detection, and insufficient data handling.
/// </summary>
public sealed class Module5AnalysisEngineUnitTests
{
    [Fact]
    public void Registry_EnablesHeatAnalysis_AsPrimaryMvp()
    {
        // AE FR 001, BR 01
        var registry = new AnalysisRegistry();
        var all = registry.GetAll();

        all.Should().NotBeEmpty();
        var heat = registry.TryGet("HeatAnalysis");
        heat.Should().NotBeNull();
        heat!.Status.Should().Be(AnalysisTypeStatus.Enabled);
        heat.Metric.Should().Be("LandSurfaceTempProxy");
        heat.Unit.Should().Be("Celsius");
        heat.Method.Should().Be("v0.1-weighted-area");
        heat.ScientificValidationStatus.Should().Be("ProxyCalculationPendingFieldValidation");

        registry.IsEnabled("HeatAnalysis").Should().BeTrue();
    }

    [Theory]
    [InlineData("GreenAreaAnalysis", AnalysisTypeStatus.Planned)]
    [InlineData("BuildingDensity", AnalysisTypeStatus.Planned)]
    [InlineData("SunExposure", AnalysisTypeStatus.Planned)]
    [InlineData("Shading", AnalysisTypeStatus.Planned)]
    [InlineData("WindAnalysis", AnalysisTypeStatus.Unavailable)]
    [InlineData("OutdoorComfort", AnalysisTypeStatus.Unavailable)]
    public void Registry_MarksCandidateAnalyses_AsPlannedOrUnavailable(string type, AnalysisTypeStatus expectedStatus)
    {
        // AE FR 001, BR 01, AE TC 023
        var registry = new AnalysisRegistry();
        var desc = registry.TryGet(type);

        desc.Should().NotBeNull();
        desc!.Status.Should().Be(expectedStatus);
        registry.IsEnabled(type).Should().BeFalse("candidate analyses must not be advertised as enabled until scientifically approved");
    }

    [Fact]
    public void Registry_UnknownAnalysis_ReturnsNullAndDisabled()
    {
        var registry = new AnalysisRegistry();
        registry.TryGet("NonExistentAnalysis").Should().BeNull();
        registry.IsEnabled("NonExistentAnalysis").Should().BeFalse();
    }

    [Fact]
    public void Validator_ValidRequest_Passes()
    {
        var validator = new AnalyzeRequestValidator();
        var req = new AnalyzeRequest(
            FileId: Guid.NewGuid(),
            Parameters: new() { ["vegetationCoverPct"] = 25.0, ["albedo"] = 0.4, ["shadingPct"] = 15.0 },
            AnalysisType: "HeatAnalysis",
            ClusteringMethod: "Adjacency-UnionFind-v1");

        var result = validator.Validate(req);
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("vegetationCoverPct", -1.0)]
    [InlineData("vegetationCoverPct", 101.0)]
    [InlineData("albedo", -0.1)]
    [InlineData("albedo", 1.5)]
    [InlineData("shadingPct", -5.0)]
    [InlineData("shadingPct", 120.0)]
    public void Validator_OutOfRangeParameters_FailsValidation(string key, double value)
    {
        // AE FR 004, AE TC 005
        var validator = new AnalyzeRequestValidator();
        var req = new AnalyzeRequest(
            FileId: Guid.NewGuid(),
            Parameters: new() { [key] = value });

        var result = validator.Validate(req);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorMessage.Contains("out of approved range"));
    }

    [Fact]
    public void Validator_NonFiniteParameters_FailsValidation()
    {
        // AE TC 005
        var validator = new AnalyzeRequestValidator();
        var req = new AnalyzeRequest(
            FileId: Guid.NewGuid(),
            Parameters: new() { ["albedo"] = double.NaN });

        var result = validator.Validate(req);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void GroupingService_UnapprovedClusteringMethod_ThrowsAnalysisException()
    {
        // AE TC 013: Method discrepancy detection
        var groupingService = new ThermalZoneGroupingService();
        var poly = new NormalizedPolygon([[new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(0, 0)]], Area: 1.0, MinX: 0, MinY: 0, MaxX: 1, MaxY: 1);
        var geometry = new NormalizedGeometry("EPSG:4326", "deg^2", [poly], TotalArea: 1.0, FeatureCount: 1, SkippedNonPolygonalFeatures: 0);
        var values = new List<AreaValue> { new(0, 1.0, 36.0, ProblemClass.ProblemArea) };

        var act = () => groupingService.GroupThermalZones(values, geometry, "DBSCAN");
        act.Should().Throw<AnalysisException>()
            .Which.ErrorCode.Should().Be("UNAPPROVED_CLUSTERING_METHOD");
    }

    [Fact]
    public void Classification_HalfOpenBoundaries_AppliedConsistently()
    {
        // AE FR 007, AE TC 012: Half-open interval boundary rules
        var options = Options.Create(new ClassificationOptions
        {
            AcceptableBelow = 30.0,
            ModerateBelow = 35.0
        });
        var classifier = new ThresholdClassificationService(options);

        // Value < 30 -> Acceptable
        classifier.Classify(29.99).Should().Be(ProblemClass.Acceptable);

        // Value == 30.0 -> Moderate (exact lower boundary)
        classifier.Classify(30.0).Should().Be(ProblemClass.Moderate);

        // Value == 34.99 -> Moderate
        classifier.Classify(34.99).Should().Be(ProblemClass.Moderate);

        // Value == 35.0 -> ProblemArea (exact upper boundary)
        classifier.Classify(35.0).Should().Be(ProblemClass.ProblemArea);

        // Value > 35.0 -> ProblemArea
        classifier.Classify(35.01).Should().Be(ProblemClass.ProblemArea);
    }

    [Fact]
    public void Classification_InvalidThresholds_ThrowsException()
    {
        // AE TC 011: Corrupted or unapproved thresholds block classification
        var invalidOptions = Options.Create(new ClassificationOptions
        {
            AcceptableBelow = 40.0,
            ModerateBelow = 30.0 // AcceptableBelow > ModerateBelow!
        });
        var classifier = new ThresholdClassificationService(invalidOptions);

        var act = () => classifier.Classify(32.0);
        act.Should().Throw<AnalysisException>()
            .WithMessage("*must be strictly less than*")
            .Which.ErrorCode.Should().Be("INVALID_CLASSIFICATION_THRESHOLDS");
    }

    [Fact]
    public void ThermalZoneGrouping_AdjacentPolygonsSameClass_MergedIntoZone()
    {
        // AE FR 008: Spatial adjacency grouping with Union-Find
        var groupingService = new ThermalZoneGroupingService();

        // Polygon 0: Square from (0,0) to (1,1)
        var poly0 = new NormalizedPolygon(
            [[new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(0, 0)]],
            Area: 1.0, MinX: 0, MinY: 0, MaxX: 1, MaxY: 1);

        // Polygon 1: Adjacent Square from (1,0) to (2,1) - shares boundary x=1
        var poly1 = new NormalizedPolygon(
            [[new(1, 0), new(2, 0), new(2, 1), new(1, 1), new(1, 0)]],
            Area: 1.0, MinX: 1, MinY: 0, MaxX: 2, MaxY: 1);

        var geometry = new NormalizedGeometry("EPSG:4326", "deg^2", [poly0, poly1], TotalArea: 2.0, FeatureCount: 2, SkippedNonPolygonalFeatures: 0);
        var values = new List<AreaValue>
        {
            new(0, 1.0, 36.0, ProblemClass.ProblemArea),
            new(1, 1.0, 38.0, ProblemClass.ProblemArea)
        };

        var zones = groupingService.GroupThermalZones(values, geometry, "Adjacency-UnionFind-v1");

        zones.Should().ContainSingle("adjacent polygons with identical ProblemArea classification must merge into one thermal zone");
        var zone = zones.Single();
        zone.ZoneId.Should().Be(1);
        zone.PolygonIndices.Should().BeEquivalentTo([0, 1]);
        zone.TotalArea.Should().Be(2.0);
        zone.MeanTemperature.Should().Be(37.0);
        zone.Classification.Should().Be("ProblemArea");
        zone.GroupingMethod.Should().Be("Adjacency-UnionFind-v1");
        zone.Status.Should().Be("Complete");
    }

    [Fact]
    public void ThermalZoneGrouping_AdjacentPolygonsDifferentClass_NotMerged()
    {
        // Polygons touch but have different classifications (Moderate vs ProblemArea) -> Stay distinct zones
        var groupingService = new ThermalZoneGroupingService();

        var poly0 = new NormalizedPolygon([[new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(0, 0)]], Area: 1.0, MinX: 0, MinY: 0, MaxX: 1, MaxY: 1);
        var poly1 = new NormalizedPolygon([[new(1, 0), new(2, 0), new(2, 1), new(1, 1), new(1, 0)]], Area: 1.0, MinX: 1, MinY: 0, MaxX: 2, MaxY: 1);
        var geometry = new NormalizedGeometry("EPSG:4326", "deg^2", [poly0, poly1], TotalArea: 2.0, FeatureCount: 2, SkippedNonPolygonalFeatures: 0);

        var values = new List<AreaValue>
        {
            new(0, 1.0, 32.0, ProblemClass.Moderate),
            new(1, 1.0, 38.0, ProblemClass.ProblemArea)
        };

        var zones = groupingService.GroupThermalZones(values, geometry);

        zones.Should().HaveCount(2, "adjacent polygons with differing classifications must not be merged together");
    }

    [Fact]
    public void ThermalZoneGrouping_UnapprovedMethod_ThrowsException()
    {
        // AE TC 013: DBSCAN discrepancy check
        var groupingService = new ThermalZoneGroupingService();
        var poly = new NormalizedPolygon([[new(0, 0), new(1, 0), new(1, 1), new(0, 1), new(0, 0)]], Area: 1.0, MinX: 0, MinY: 0, MaxX: 1, MaxY: 1);
        var geometry = new NormalizedGeometry("EPSG:4326", "deg^2", [poly], TotalArea: 1.0, FeatureCount: 1, SkippedNonPolygonalFeatures: 0);
        var values = new List<AreaValue> { new(0, 1.0, 36.0, ProblemClass.ProblemArea) };

        var act = () => groupingService.GroupThermalZones(values, geometry, "DBSCAN");
        act.Should().Throw<AnalysisException>()
            .WithMessage("*unapproved or has an unresolved discrepancy*")
            .Which.ErrorCode.Should().Be("UNAPPROVED_CLUSTERING_METHOD");
    }

    [Fact]
    public void ThermalZoneGrouping_InsufficientGeometry_MarksStatusLimited()
    {
        // AE TC 014: Insufficient spatial data results in Limited status rather than invalid classification
        var groupingService = new ThermalZoneGroupingService();

        // Polygon with degenerate area 0
        var degeneratePoly = new NormalizedPolygon(
            [[new(0, 0), new(0, 0), new(0, 0)]],
            Area: 0.0, MinX: 0, MinY: 0, MaxX: 0, MaxY: 0);

        var geometry = new NormalizedGeometry("EPSG:4326", "deg^2", [degeneratePoly], TotalArea: 0.0, FeatureCount: 1, SkippedNonPolygonalFeatures: 0);
        var values = new List<AreaValue> { new(0, 0.0, 37.0, ProblemClass.ProblemArea) };

        var zones = groupingService.GroupThermalZones(values, geometry);

        zones.Should().ContainSingle();
        var zone = zones.Single();
        zone.Status.Should().Be("Limited");
        zone.LimitationReason.Should().NotBeNullOrWhiteSpace();
        zone.LimitationReason.Should().Contain("degenerate");
    }
}
