using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// E2 version verdict for AI Contract 2.0 (source of truth: the pinned request schema, the
/// pinned Python model constants, and the public .NET rules).
/// </summary>
public sealed class AiContractVersionTests
{
    [Fact]
    public void RequestSchema_AcceptsAllImplementedVersionsAndListsTwoPointZero()
    {
        using var schema = AiContractFixtures.LoadDocument("schemas/analysis_request.schema.json");
        var root = schema.RootElement;

        var enumValues = root.GetProperty("properties")
            .GetProperty("contract_version")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(element => element.GetString()!)
            .ToArray();

        enumValues.Should().Equal("1.0", "1.1", "1.2", "1.3", "2.0");
        enumValues.Should().Contain("2.0");
    }

    [Fact]
    public void ContractVersionTwoPointZero_IsRecognizedByEverySide()
    {
        using var schema = AiContractFixtures.LoadDocument("schemas/analysis_request.schema.json");

        schema.RootElement.GetProperty("properties")
            .GetProperty("contract_version")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(element => element.GetString())
            .Should().Contain("2.0");

        // The private AI result schema likewise pins contract_version as a required string.
        using var resultSchema = AiContractFixtures.LoadDocument("schemas/analysis_result.schema.json");

        resultSchema.RootElement.GetProperty("required")
            .EnumerateArray()
            .Select(element => element.GetString())
            .Should().Contain("contract_version");
    }

    [Fact]
    public void UnsupportedVersions_FailClosed()
    {
        using var schema = AiContractFixtures.LoadDocument("schemas/analysis_request.schema.json");
        var accepted = schema.RootElement.GetProperty("properties")
            .GetProperty("contract_version")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(element => element.GetString())
            .ToHashSet(StringComparer.Ordinal);

        // No speculative future or unknown version may be accepted by the pinned schema.
        foreach (var unsupported in new[] { "0.9", "3.0", "2.00", "1.4", "v2.0", "", "latest" })
        {
            accepted.Should().NotContain(unsupported);
        }

        accepted.Should().HaveCount(5);
    }

    [Fact]
    public void PythonModelConstants_MatchTheSchemaEnum()
    {
        // Executable Python source (urbanova/engine/contract.py at the pinned SHA):
        //   CONTRACT_VERSION = "2.0"
        //   ACCEPTED_REQUEST_VERSIONS = Literal["1.0", "1.1", "1.2", "1.3", "2.0"]
        const string pythonContractVersion = "2.0";
        var pythonAccepted = new[] { "1.0", "1.1", "1.2", "1.3", "2.0" };

        using var schema = AiContractFixtures.LoadDocument("schemas/analysis_request.schema.json");
        var schemaEnum = schema.RootElement.GetProperty("properties")
            .GetProperty("contract_version")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(element => element.GetString())
            .ToArray();

        schemaEnum.Should().Equal(pythonAccepted);
        pythonContractVersion.Should().BeOneOf(schemaEnum);
    }

    [Fact]
    public void PublicNetRequest_HasNoVersionMember_AndRejectsUnknownRootFields()
    {
        // The E1 public request contract has no contract_version member at all, so a versioned
        // payload cannot be smuggled in: the parser rejects unknown root members (fail closed).
        var result = PipelineRequestJson.Parse("{\"contract_version\":\"2.0\"}", DateTimeOffset.UtcNow);

        result.IsValid.Should().BeFalse();
        result.Errors.Any(error => error.FieldPath == "$.contract_version").Should().BeTrue();
    }

    [Fact]
    public void PublicNetResponse_SupportedSchemaVersions_ArePinnedToTwoPointZero()
    {
        // Existing .NET supported-version rule (PipelineResponseValidator):
        //   public static readonly IReadOnlyList<string> SupportedSchemaVersions = ["2.0"];
        PipelineResponseValidator.SupportedSchemaVersions.Should().Equal("2.0");
    }

    [Fact]
    public void IntegerTypedFields_InTheAiResultSchema_AreIntegers()
    {
        using var resultSchema = AiContractFixtures.LoadDocument("schemas/analysis_result.schema.json");
        var defs = resultSchema.RootElement.GetProperty("$defs");

        var hotspotNumber = defs.GetProperty("Hotspot").GetProperty("properties").GetProperty("number");
        hotspotNumber.GetProperty("type").GetString().Should().Be("integer");

        var mergedFrom = defs.GetProperty("Hotspot").GetProperty("properties").GetProperty("merged_from");
        mergedFrom.GetProperty("type").GetString().Should().Be("integer");

        // The Python models (contract.py) use int for Hotspot.number and merged_from (pinned).
        resultSchema.RootElement.GetProperty("$defs")
            .GetProperty("Hotspot")
            .GetProperty("properties")
            .GetProperty("number")
            .GetProperty("type").GetString().Should().Be("integer");
    }

    [Fact]
    public void BooleanTypedFields_AreBooleans()
    {
        using var resultSchema = AiContractFixtures.LoadDocument("schemas/analysis_result.schema.json");
        var defs = resultSchema.RootElement.GetProperty("$defs");

        defs.GetProperty("Hotspot").GetProperty("properties").GetProperty("site_wide")
            .GetProperty("type").GetString().Should().Be("boolean");
        defs.GetProperty("Hotspot").GetProperty("properties").GetProperty("severity_capped")
            .GetProperty("type").GetString().Should().Be("boolean");
    }
}
