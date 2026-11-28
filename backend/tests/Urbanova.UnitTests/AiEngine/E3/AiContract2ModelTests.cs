using System.Reflection;
using System.Text.Json.Serialization;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>E3 private model tests: exact member names, snake_case wire names, required vs optional, versions, enums, ranges, closed request, no binary.</summary>
public sealed class AiContract2ModelTests
{
    private static readonly Assembly ApplicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;

    [Fact]
    public void Envelope_ExactWireNames()
    {
        WireNames(typeof(AiAnalyseEnvelope)).Should().Equal(["job_id", "output_prefix", "request", "tenant_id"]);
    }

    [Fact]
    public void AnalysisRequest_ExactWireNames()
    {
        WireNames(typeof(AiContractAnalysisRequest)).Should().Equal(
            ["compare", "contract_version", "designs", "objectives", "rates", "request_id", "rules", "settings", "site"]);
    }

    [Fact]
    public void Site_ExactWireNames() => WireNames(typeof(AiContractSite)).Should().Equal(["boundary", "climate_period", "latitude", "longitude", "verified_site_area_m2"]);

    [Fact]
    public void Design_ExactWireNames() => WireNames(typeof(AiContractDesign)).Should().Equal(["features", "id", "kind", "name"]);

    [Fact]
    public void Rules_ExactWireNames() => WireNames(typeof(AiContractRules)).Should().Equal(["conflicting_plot_areas_m2", "unverified_count", "verified"]);

    [Fact]
    public void VerifiedRule_ExactWireNames() => WireNames(typeof(AiContractVerifiedRule)).Should().Equal(["id", "rule_type", "source", "value", "value_text"]);

    [Fact]
    public void Rate_ExactWireNames() => WireNames(typeof(AiContractRate)).Should().Equal(
        ["currency", "id", "maintenance_per_year", "price_date", "quantity_type", "rate", "region", "source", "unit"]);

    [Fact]
    public void ClimatePeriod_ExactWireNames() => WireNames(typeof(AiContractClimatePeriod)).Should().Equal(["end_year", "start_year"]);

    [Fact]
    public void AnalyseResponse_ExactWireNames() => WireNames(typeof(AiContractAnalyseResponse)).Should().Equal(["contract_version", "files", "job_id", "result", "timings"]);

    [Fact]
    public void AnalysisResult_ExactWireNames() => WireNames(typeof(AiContractAnalysisResult)).Should().Equal(
        ["analysis_version", "comparison", "contract_version", "datasets", "designs", "engine_version", "generated_at",
         "input_fingerprint", "limitations", "provider_requests", "request_id", "status", "usage_context", "warnings"]);

    [Fact]
    public void OutputFile_ExactWireNames() => WireNames(typeof(AiContractOutputFile)).Should().Equal(["bytes", "media_type", "path", "sha256"]);

    [Fact]
    public void Timings_ExactWireNames() => WireNames(typeof(AiContractTimings)).Should().Equal(["modules", "total_s"]);

    [Fact]
    public void ErrorBody_ExactWireNames()
    {
        WireNames(typeof(AiContractErrorBody)).Should().Equal(["error"]);
        WireNames(typeof(AiContractErrorInfo)).Should().Equal(["code", "details", "message", "request_id", "retryable"]);
        WireNames(typeof(AiContractErrorDetail)).Should().Equal(["loc", "msg"]);
    }

    // ---------------- enums exact strings; integer rejected ----------------

    [Fact]
    public void AnalysisStatus_ExactEnumStrings()
    {
        EnumStrings(typeof(AiContractAnalysisStatus)).Should().BeEquivalentTo(["succeeded", "partially_succeeded", "failed"]);
    }

    [Fact]
    public void UsageContext_ExactEnumStrings() => EnumStrings(typeof(AiContractUsageContext)).Should().BeEquivalentTo(["non_commercial_evaluation", "commercial"]);

    [Fact]
    public void Objective_ExactEnumStrings() => EnumStrings(typeof(AiContractObjective)).Should().BeEquivalentTo(
        ["main_concerns", "surface_heat", "vegetation", "shade", "compare_alternatives", "planning_compliance", "data_gaps"]);

    [Fact]
    public void RuleType_ExactEnumStrings() => EnumStrings(typeof(AiContractRuleType)).Should().BeEquivalentTo(
        ["max_building_coverage_pct", "max_height_m", "max_floors", "min_setback_m", "min_green_space_pct", "min_open_space_pct",
         "max_far", "plot_area_m2", "permitted_land_use", "parking_requirement"]);

    [Fact]
    public void DesignKind_ExactEnumStrings() => EnumStrings(typeof(AiContractDesignKind)).Should().BeEquivalentTo(["baseline", "alternative"]);

    [Fact]
    public void QuantityType_ExactEnumStrings() => EnumStrings(typeof(AiContractQuantityType)).Should().BeEquivalentTo(
        ["green_space_added_m2", "hard_surface_removed_m2", "trees_added_count", "shade_structure_added_m2",
         "building_footprint_removed_m2", "cool_paving_m2"]);

    [Fact]
    public void ModuleName_ExactEnumStrings() => EnumStrings(typeof(AiContractModuleName)).Should().BeEquivalentTo(
        ["climate_baseline", "site_context", "land_cover", "urban_form", "vegetation", "surface_heat", "solar_shade",
         "heat_stress", "planning_compliance", "hotspots", "interventions"]);

    [Fact]
    public void IntegerEnumValue_Rejected_InResponse()
    {
        var json = E3Factories.MinimalResponseJson("r").Replace("\"status\": \"succeeded\"", "\"status\": 0");
        Action act = () => AiContract2Json.ParseAnalyseResponse(System.Text.Encoding.UTF8.GetBytes(json), "r", E3TestSupport.SampleSiteJob);
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void UnsupportedVersion_Rejected()
    {
        var json = E3Factories.MinimalResponseJson("r").Replace("\"contract_version\": \"2.0\"", "\"contract_version\": \"3.0\"");
        Action act = () => AiContract2Json.ParseAnalyseResponse(System.Text.Encoding.UTF8.GetBytes(json), "r", E3TestSupport.SampleSiteJob);
        act.Should().Throw<AiEngineAnalyseException>().Which.Kind.Should().Be(AiEngineAnalyseFailureKind.MalformedResponse);
    }

    // ---------------- strict request JSON ----------------

    [Fact]
    public void Request_Closed_UnknownMemberRejected()
    {
        var json = ValidRequestJson().Replace("\"site\":", "\"unknown_x\": 1, \"site\":");
        Action act = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(json));
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Theory]
    [InlineData("job_id")]
    [InlineData("tenant_id")]
    [InlineData("output_prefix")]
    [InlineData("request")]
    [InlineData("request.contract_version")]
    [InlineData("request.site")]
    [InlineData("request.site.latitude")]
    [InlineData("request.site.longitude")]
    public void Request_MissingRequiredMember_Rejected(string member)
    {
        var doc = System.Text.Json.Nodes.JsonNode.Parse(ValidRequestJson())!;
        var parts = member.Split('.');
        System.Text.Json.Nodes.JsonNode node = doc;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            node = node[parts[i]]!;
        }

        node.AsObject().Remove(parts[^1]);

        Action act = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(doc.ToJsonString()));
        act.Should().Throw<AiEngineAnalyseException>("required upstream request members must never silently default");
    }

    [Fact]
    public void Request_DuplicateMemberRejected()
    {
        var json = ValidRequestJson().Replace("\"latitude\": 1,", "\"latitude\": 1, \"latitude\": 1,");
        Action act = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(json));
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void Request_NaN_Infinity_Rejected()
    {
        Action nan = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(ValidRequestJson().Replace("\"latitude\": 1", "\"latitude\": NaN")));
        nan.Should().Throw<AiEngineAnalyseException>();

        Action inf = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(ValidRequestJson().Replace("\"latitude\": 1", "\"latitude\": Infinity")));
        inf.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void Request_StrictScalars_NoCoercion()
    {
        // string "1" for numeric latitude must not coerce
        Action strNum = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(ValidRequestJson().Replace("\"latitude\": 1", "\"latitude\": \"1\"")));
        strNum.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void Request_CaseSensitive()
    {
        var json = ValidRequestJson().Replace("\"contract_version\"", "\"Contract_Version\"");
        Action act = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(json));
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void Request_CommentsAndTrailingCommas_Rejected()
    {
        Action comment = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(ValidRequestJson().Replace("\"site\":", "/*x*/ \"site\":")));
        comment.Should().Throw<AiEngineAnalyseException>();

        Action trailing = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(ValidRequestJson().Replace("\"latitude\": 1,", "\"latitude\": 1,,")));
        trailing.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void Request_MalformedJson_Rejected()
    {
        Action act = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes("{ not json"));
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void Request_MalformedUtf8_Rejected()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(ValidRequestJson());
        // corrupt a byte inside a string region
        for (int i = 0; i < bytes.Length; i++) if (bytes[i] == (byte)'t') { bytes[i] = 0xFF; break; }
        Action act = () => AiContract2Json.ParseRequest(bytes);
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void Request_MaxDepth_Rejected()
    {
        // construct a request with extremely deep boundary
        var raw = "{\"contract_version\":\"2.0\",\"site\":{\"latitude\":1,\"longitude\":2,\"boundary\":" + new string('[', 300) + new string(']', 300) + "}}";
        var full = "{\"job_id\":\"11111111-2222-3333-4444-555555555555\",\"tenant_id\":\"t\",\"output_prefix\":\"x\",\"request\":" + raw + "}";
        Action act = () => AiContract2Json.ParseRequest(System.Text.Encoding.UTF8.GetBytes(full));
        act.Should().Throw<AiEngineAnalyseException>();
    }

    // ---------------- response additive fields + no binary + required ----------------

    [Fact]
    public void Response_AdditiveUnknownFields_Tolerated()
    {
        var json = E3Factories.MinimalResponseJson("r").Replace("\"files\": [],", "\"files\": [], \"future_field\": {\"x\":1},");
        Action act = () => AiContract2Json.ParseAnalyseResponse(System.Text.Encoding.UTF8.GetBytes(json), "r", E3TestSupport.SampleSiteJob);
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("contract_version")]
    [InlineData("engine_version")]
    [InlineData("analysis_version")]
    [InlineData("request_id")]
    [InlineData("input_fingerprint")]
    [InlineData("generated_at")]
    [InlineData("usage_context")]
    [InlineData("status")]
    [InlineData("designs")]
    [InlineData("datasets")]
    [InlineData("provider_requests")]
    [InlineData("comparison")]
    [InlineData("warnings")]
    [InlineData("limitations")]
    public void Response_MissingRequiredResultSection_Rejected(string member)
    {
        var json = E3Factories.MinimalResponseJson("r");
        var doc = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        var result = doc["result"]!.AsObject();
        result.Remove(member);
        var bytes = System.Text.Encoding.UTF8.GetBytes(doc.ToJsonString());
        Action act = () => AiContract2Json.ParseAnalyseResponse(bytes, "r", E3TestSupport.SampleSiteJob);
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Theory]
    [InlineData("path")]
    [InlineData("media_type")]
    [InlineData("bytes")]
    [InlineData("sha256")]
    public void Response_MissingRequiredOutputFileMember_Rejected(string member)
    {
        // Upstream OutputFile requires every member; a missing bytes must not silently default to 0.
        var json = E3Factories.MinimalResponseJson("r");
        var doc = System.Text.Json.Nodes.JsonNode.Parse(json)!;
        doc["files"] = System.Text.Json.Nodes.JsonNode.Parse(
            """[{"path":"layers/heat.png","media_type":"image/png","bytes":12,"sha256":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}]""");
        doc["files"]![0]!.AsObject().Remove(member);
        var bytes = System.Text.Encoding.UTF8.GetBytes(doc.ToJsonString());
        Action act = () => AiContract2Json.ParseAnalyseResponse(bytes, "r", E3TestSupport.SampleSiteJob);
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void Response_MalformedJson_Rejected()
    {
        Action act = () => AiContract2Json.ParseAnalyseResponse(System.Text.Encoding.UTF8.GetBytes("{nope"), "r", E3TestSupport.SampleSiteJob);
        act.Should().Throw<AiEngineAnalyseException>();
    }

    [Fact]
    public void NoBinaryContent_InDtos()
    {
        var e3Types = ApplicationAssembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Urbanova.Application.AiEngine", StringComparison.Ordinal) == true)
            .ToArray();

        e3Types.Should().NotBeEmpty();
        foreach (var type in e3Types)
        {
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                prop.PropertyType.Should().NotBe<byte[]>($"{type.Name}.{prop.Name}");
                prop.PropertyType.FullName.Should().NotContain("Byte[]");
            }
        }
    }

    // ---------------- helpers ----------------

    private static string[] WireNames(Type type)
        => type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name)
            .OrderBy(n => n, StringComparer.Ordinal).ToArray();

    private static string[] EnumStrings(Type enumType)
        => Enum.GetNames(enumType).Select(name =>
        {
            var member = enumType.GetField(name)!;
            return member.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? name;
        }).ToArray();

    private static string ValidRequestJson() => """
    {
      "job_id": "11111111-2222-3333-4444-555555555555",
      "tenant_id": "t",
      "output_prefix": "tenants/t/jobs/11111111-2222-3333-4444-555555555555",
      "request": {
        "contract_version": "2.0",
        "site": { "latitude": 1, "longitude": 2 },
        "objectives": ["main_concerns"]
      }
    }
    """;
}
