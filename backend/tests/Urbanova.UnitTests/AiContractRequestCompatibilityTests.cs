using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// E2 public-request compatibility: field-by-field comparison of the public .NET request
/// contract with the AI Contract 2.0 request schema and the Python request model. Verified
/// differences are pinned here; no public contract is loosened by this increment.
/// </summary>
public sealed class AiContractRequestCompatibilityTests
{
    private static JsonObject RequestSchema() => AiContractFixtures.LoadObject("schemas/analysis_request.schema.json");

    private static JsonObject RootProperties(JsonObject schema) =>
        schema["properties"]!.AsObject();

    private static string[] PublicNetRequestMembers() =>
        AiContractSchemaExtensions.GetJsonPropertyNames(typeof(PipelineAnalysisRequest));

    [Fact]
    public void PublicNetRequest_RootMembersAreTheE1SixFieldContract()
    {
        PublicNetRequestMembers().Should().Equal(
        [
            "analysis_month",
            "analysis_year",
            "clip_to_boundary",
            "data_confidence_override",
            "grid_resolution_m",
            "site_geojson",
        ], "public request members are pinned: the E1 public contract is not changed in E2");

        PublicNetRequestMembers().Should().BeEquivalentTo(
            ["site_geojson", "grid_resolution_m", "analysis_year", "analysis_month", "clip_to_boundary", "data_confidence_override"]);
    }

    [Fact]
    public void AiRequestSchema_RootPropertiesAndRequiredArePinned()
    {
        var schema = RequestSchema();
        var root = RootProperties(schema);

        root.MemberNames().OrderBy(name => name, StringComparer.Ordinal)
            .Should().Equal("compare", "contract_version", "designs", "objectives", "rates", "request_id", "rules", "settings", "site");

        schema["required"]!.AsArray().Select(element => element.GetValue<string>())
            .Should().Equal("contract_version", "site");

        schema["additionalProperties"]!.GetValue<bool>().Should().BeFalse(
            "the AI request root is a closed object; unknown members are rejected");
    }

    [Fact]
    public void AiRequestSchema_RequiredAndOptionalFieldsMatchPythonModel()
    {
        var schema = RequestSchema();
        var root = RootProperties(schema);

        // Executable Python source (urbanova/engine/contract.py at the pinned SHA): the fields of
        // class AnalysisRequest are pinned here as the private transport's contract.
        var pythonModelFields = new[]
        {
            "contract_version", "site", "objectives", "designs", "rules", "rates", "settings", "compare", "request_id",
        };

        root.MemberNames().OrderBy(name => name, StringComparer.Ordinal)
            .Should().Equal(pythonModelFields.OrderBy(name => name, StringComparer.Ordinal));

        // The private AnalysisRequest defaults make only contract_version + site required.
        schema["required"]!.AsArray().Select(element => element.GetValue<string>())
            .Should().Equal("contract_version", "site");
    }

    [Fact]
    public void PublicNetAndAiRequest_ShareNoRootMembers()
    {
        var publicMembers = PublicNetRequestMembers().ToHashSet();
        var aiMembers = RootProperties(RequestSchema()).MemberNames().ToHashSet();

        publicMembers.Intersect(aiMembers).Should().BeEmpty();

        // Verified mismatch (pinned): E1 public members absent from the AI 2.0 request;
        // AI members absent from the public request. The public contract is preserved as is.
        publicMembers.Except(aiMembers).Should().BeEquivalentTo(
            ["site_geojson", "grid_resolution_m", "analysis_year", "analysis_month", "clip_to_boundary", "data_confidence_override"]);
        aiMembers.Except(publicMembers).Should().BeEquivalentTo(
            ["compare", "contract_version", "designs", "objectives", "rates", "request_id", "rules", "settings", "site"]);
    }

    [Fact]
    public void AiSiteFields_MatchSchema()
    {
        var schema = RequestSchema();
        var site = schema["$defs"]!["Site"]!;

        site["required"]!.AsArray().Select(element => element.GetValue<string>())
            .Should().Equal("latitude", "longitude");

        site["properties"]!.MemberNames().OrderBy(name => name, StringComparer.Ordinal)
            .Should().Equal("boundary", "climate_period", "latitude", "longitude", "verified_site_area_m2");

        site["properties"]!["latitude"]!["type"].GetValue<string>().Should().Be("number");
        site["properties"]!["latitude"]!["minimum"]!.GetValue<double>().Should().Be(-90d);
        site["properties"]!["latitude"]!["maximum"]!.GetValue<double>().Should().Be(90d);
        site["properties"]!["longitude"]!["minimum"]!.GetValue<double>().Should().Be(-180d);
        site["properties"]!["longitude"]!["maximum"]!.GetValue<double>().Should().Be(180d);

        // JSON Schema "exclusiveMinimum": 0 means the value must be > 0 (Python pydantic gt=0).
        site["properties"]!["verified_site_area_m2"]!["anyOf"]!.AsArray()[0]!["exclusiveMinimum"]!
            .GetValue<double>().Should().Be(0d);
        site["properties"]!["climate_period"]!["anyOf"]!.AsArray()[0]!["$ref"]
            .GetValue<string>().Should().Be("#/$defs/ClimatePeriod");
    }

    [Fact]
    public void AiObjectives_MatchSchemaEnum()
    {
        var schema = RequestSchema();
        var objectives = RootProperties(schema)["objectives"]!;

        objectives["items"]!["enum"]!.EnumStrings()
            .Should().Equal("main_concerns", "surface_heat", "vegetation", "shade", "compare_alternatives", "planning_compliance", "data_gaps");
    }

    [Fact]
    public void AiDesigns_AreLimitedToSixWithBaselineAndAlternativeKinds()
    {
        var schema = RequestSchema();
        var designs = schema["$defs"]!["Design"]!;

        designs["required"]!.AsArray().Select(element => element.GetValue<string>())
            .Should().Equal("id", "name", "kind", "features");

        RootProperties(schema)["designs"]!["maxItems"]!.GetValue<int>().Should().Be(6);
        designs["properties"]!["kind"]!["enum"]!.EnumStrings()
            .Should().Equal("baseline", "alternative");
        designs["properties"]!["id"]!["pattern"]!.GetValue<string>().Should().Be("^[A-Za-z0-9_.:-]+$");
    }

    [Fact]
    public void AiRulesAndRates_MatchSchema()
    {
        var schema = RequestSchema();
        var root = RootProperties(schema);

        var verifiedRuleType = schema["$defs"]!["VerifiedRule"]!["properties"]!["rule_type"]!["enum"]!;
        verifiedRuleType.EnumStrings().Should().Equal(
            "max_building_coverage_pct", "max_height_m", "max_floors", "min_setback_m",
            "min_green_space_pct", "min_open_space_pct", "max_far", "plot_area_m2",
            "permitted_land_use", "parking_requirement");

        schema["$defs"]!["Rate"]!["properties"]!["quantity_type"]!["enum"]!.EnumStrings()
            .Should().Equal(
                "green_space_added_m2", "hard_surface_removed_m2", "trees_added_count", "shade_structure_added_m2",
                "building_footprint_removed_m2", "cool_paving_m2");

        schema["$defs"]!["Rate"]!["properties"]!["rate"]!["minimum"]!.GetValue<double>().Should().Be(0d);
        schema["$defs"]!["Rate"]!["properties"]!["currency"]!["minLength"]!.GetValue<int>().Should().Be(3);
    }

    [Fact]
    public void AiSettings_MatchSchemaModulesEnum()
    {
        var schema = RequestSchema();

        var modules = schema["$defs"]!["Settings"]!["properties"]!["modules"]!["anyOf"]!.AsArray()[0]!["items"]!;
        modules["enum"]!.EnumStrings().Should().Equal(
            "climate_baseline", "site_context", "land_cover", "urban_form", "vegetation",
            "surface_heat", "solar_shade", "heat_stress", "planning_compliance", "hotspots", "interventions");
    }

    [Fact]
    public void SampleSiteRequestFixture_HasContractVersionTwoPointZeroAndTwoDesigns()
    {
        using var fixture = AiContractFixtures.LoadDocument("examples/service/analyse.request.sample_site.json");
        var envelope = fixture.RootElement;

        envelope.GetProperty("job_id").GetString().Should().Be("6f1c1b2a-0000-4000-8000-000000000001");
        envelope.GetProperty("tenant_id").GetString().Should().Be("example-tenant");
        envelope.GetProperty("output_prefix").GetString()
            .Should().Be("tenants/example-tenant/jobs/6f1c1b2a-0000-4000-8000-000000000001");

        var request = envelope.GetProperty("request");
        request.GetProperty("contract_version").GetString().Should().Be("2.0");
        request.GetProperty("request_id").GetString().Should().Be("example-synthetic-site");

        var site = request.GetProperty("site");
        site.GetProperty("latitude").GetDouble().Should().Be(30.12);
        site.GetProperty("longitude").GetDouble().Should().Be(31.85);
        site.TryGetProperty("boundary", out var boundary).Should().BeTrue();
        boundary.GetProperty("type").GetString().Should().Be("FeatureCollection");

        request.GetProperty("designs").GetArrayLength().Should().Be(2);
        request.GetProperty("designs")[0].GetProperty("kind").GetString().Should().Be("baseline");
        request.GetProperty("designs")[1].GetProperty("kind").GetString().Should().Be("alternative");
    }

    [Fact]
    public void Nc01RequestFixture_HasContractVersionTwoPointZeroAndTwoDesigns()
    {
        using var fixture = AiContractFixtures.LoadDocument("examples/service/analyse.request.nc01.json");
        var request = fixture.RootElement.GetProperty("request");

        request.GetProperty("contract_version").GetString().Should().Be("2.0");
        request.GetProperty("request_id").GetString().Should().Be("example-nc01");
        request.GetProperty("site").GetProperty("latitude").GetDouble().Should().Be(29.996809);
        request.GetProperty("site").GetProperty("longitude").GetDouble().Should().Be(31.482497);
        request.GetProperty("designs").GetArrayLength().Should().Be(2);
        request.GetProperty("designs")[0].GetProperty("kind").GetString().Should().Be("baseline");
        request.GetProperty("designs")[1].GetProperty("kind").GetString().Should().Be("alternative");
    }

    [Fact]
    public void InvalidRequestFixture_IsNegativeOnly_LatitudeOutOfRange()
    {
        using var fixture = AiContractFixtures.LoadDocument("examples/service/analyse.request.invalid.json");

        var site = fixture.RootElement.GetProperty("request").GetProperty("site");
        site.GetProperty("latitude").GetDouble().Should().Be(95);

        site.GetProperty("latitude").GetDouble().Should().NotBeInRange(-90d, 90d,
            "the upstream invalid fixture must fail the [-90, 90] latitude rule");
    }

    [Fact]
    public void PublicNetRequest_PipelineLimits_ArePinned()
    {
        // Pinned public limits verified by the comparison (E2 does not loosen them).
        PipelineRequestLimits.MinGridResolutionM.Should().Be(10d);
        PipelineRequestLimits.MaxGridResolutionM.Should().Be(1000d);
        PipelineRequestLimits.MinAnalysisYear.Should().Be(2013);
        PipelineRequestLimits.MaxAnalysisYear.Should().Be(2030);
        PipelineRequestLimits.MaxRequestBodyBytes.Should().Be(4 * 1024 * 1024);
        PipelineRequestLimits.MaxJsonDepth.Should().Be(64);
        PipelineRequestLimits.MaxCoordinatePositions.Should().Be(200_000);
    }

    [Fact]
    public void PublicNetParser_RejectsNonFiniteNumbers()
    {
        var nanResult = PipelineRequestJson.Parse("{\"grid_resolution_m\": NaN}", DateTimeOffset.UtcNow);
        nanResult.IsValid.Should().BeFalse();

        var infinityResult = PipelineRequestJson.Parse("{\"grid_resolution_m\": Infinity}", DateTimeOffset.UtcNow);
        infinityResult.IsValid.Should().BeFalse();
    }

    [Fact]
    public void PublicNetParser_RejectsDuplicateRootFields()
    {
        var result = PipelineRequestJson.Parse("{\"site_geojson\": 1, \"site_geojson\": 2}", DateTimeOffset.UtcNow);

        result.IsValid.Should().BeFalse();
        result.Errors.Any(error => error.Code == PipelineRequestValidationCodes.DuplicateField).Should().BeTrue();
    }
}
