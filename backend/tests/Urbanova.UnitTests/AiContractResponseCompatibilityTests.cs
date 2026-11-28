using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// E2 result compatibility: the public .NET response contract vs the AI Contract 2.0 result
/// schema, the Python result model and the upstream sample-site result fixture. Verified
/// differences are pinned; additive upstream fields stay forward-compatible where the public
/// contract already tolerates them.
/// </summary>
public sealed class AiContractResponseCompatibilityTests
{
    private static JsonObject ResultSchema() => AiContractFixtures.LoadObject("schemas/analysis_result.schema.json");

    [Fact]
    public void AiResultRoot_RequiredFieldsArePinned()
    {
        ResultSchema()["required"]!.EnumStrings()
            .Should().Equal(
            [
                "contract_version", "engine_version", "analysis_version", "request_id",
                "input_fingerprint", "generated_at", "usage_context", "status",
                "designs", "datasets", "provider_requests", "comparison",
                "warnings", "limitations",
            ]);
    }

    [Fact]
    public void AiResult_UsageContextAndStatusAreEnums()
    {
        var schema = ResultSchema();

        schema["properties"]!["usage_context"]!["enum"]!.EnumStrings()
            .Should().Equal("non_commercial_evaluation", "commercial");

        schema["properties"]!["status"]!["enum"]!.EnumStrings()
            .Should().Equal("succeeded", "partially_succeeded", "failed");
    }

    [Fact]
    public void AiResult_PythonModelFieldsMatchSchemaProperties()
    {
        // Executable Python source (urbanova/engine/contract.py at the pinned SHA):
        // AnalysisResult declares exactly these members (request_id is optional there).
        var pythonResultFields = new[]
        {
            "contract_version", "engine_version", "analysis_version", "request_id",
            "input_fingerprint", "generated_at", "usage_context", "status",
            "designs", "datasets", "provider_requests", "comparison", "warnings", "limitations",
        };

        ResultSchema()["properties"]!.AsObject().MemberNames()
            .OrderBy(name => name, StringComparer.Ordinal)
            .Should().Equal(pythonResultFields.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    public void AiResult_IntegerTypedHotspotFieldsAreIntegers()
    {
        var defs = ResultSchema()["$defs"]!;

        defs["Hotspot"]!["properties"]!["number"]!["type"].GetValue<string>().Should().Be("integer");
        defs["Hotspot"]!["properties"]!["merged_from"]!["type"].GetValue<string>().Should().Be("integer");

        defs["Hotspot"]!["required"]!.AsArray().Select(element => element.GetValue<string>())
            .Should().Contain("number");
    }

    [Fact]
    public void SampleSiteResultFixture_ContainsAllAiRequiredRootFields()
    {
        using var fixture = AiContractFixtures.LoadDocument("examples/service/analyse.response.sample_site.json");
        var envelope = fixture.RootElement;

        envelope.GetProperty("contract_version").GetString().Should().Be("2.0");
        envelope.GetProperty("job_id").GetString().Should().Be("6f1c1b2a-0000-4000-8000-000000000001");

        var result = envelope.GetProperty("result");

        var resultKeys = result.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);

        resultKeys.Should().BeSupersetOf(
            ResultSchema()["required"]!.EnumStrings());

        result.GetProperty("request_id").GetString().Should().Be("example-synthetic-site");
        result.GetProperty("status").GetString().Should().Be("partially_succeeded");

        var hotspots = result.GetProperty("designs")[0].GetProperty("hotspots");
        hotspots.GetArrayLength().Should().BeGreaterThan(0);
        hotspots[0].GetProperty("number").ValueKind.Should().Be(JsonValueKind.Number);
    }

    [Fact]
    public void Nc01ResultFixture_ContainsAllAiRequiredRootFields()
    {
        using var fixture = AiContractFixtures.LoadDocument("examples/service/analyse.response.nc01.json");
        var result = fixture.RootElement.GetProperty("result");

        var resultKeys = result.EnumerateObject().Select(property => property.Name).ToHashSet(StringComparer.Ordinal);

        resultKeys.Should().BeSupersetOf(
            ResultSchema()["required"]!.EnumStrings());

        result.GetProperty("status").GetString().Should().Be("partially_succeeded");
        fixture.RootElement.GetProperty("job_id").GetString().Should().Be("6f1c1b2a-0000-4000-8000-000000000002");
    }

    [Fact]
    public void PublicNetResponse_RootMembersArePinnedAndAdditiveFieldsAreTolerated()
    {
        // Public .NET response contract members (verified; not changed in E2).
        AiContractSchemaExtensions.GetJsonPropertyNames(typeof(PipelineAnalysisResponse))
            .Should().Equal(
            [
                "_schema", "analysis_results", "cause_attribution", "cost_estimate",
                "expected_impact", "future_predictions", "problem_areas", "recommendations",
                "site_profile", "thermal_risk",
            ]);

        // Forward compatibility (existing behavior): unknown additive members are captured in
        // AdditionalFields by PipelineResponseJson; AI adds fields across versions.
        var response = PipelineResponseJson.Deserialize(
            """{"_schema":{"version":"2.0"},"ai_contract_additive_field":{"one":2}}""");

        response.AdditionalFields.Should().NotBeNull();
        response.AdditionalFields!.Keys.Should().Contain("ai_contract_additive_field");
    }
}
