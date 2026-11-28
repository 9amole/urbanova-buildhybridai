using FluentAssertions;
using Microsoft.OpenApi.Any;
using Urbanova.Api.Swagger;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Domain;

namespace Urbanova.UnitTests;

/// <summary>
/// OpenAPI helper tests: the documented run contract is the closed six-field schema (only
/// <c>site_geojson</c> required), the status projection carries exactly the seven snake_case
/// fields, the run response set contains no success status, and pipeline enums render with their
/// exact contract string names while domain enums stay untouched.
/// </summary>
public sealed class PipelineAnalysisSchemasTests
{
    [Fact]
    public void ScientificRequestSchema_IsClosedWithExactlySixFields()
    {
        var schema = PipelineAnalysisSchemas.CreateScientificRequestSchema();

        schema.Type.Should().Be("object");
        schema.AdditionalPropertiesAllowed.Should().BeFalse();
        schema.Properties.Keys.Should().BeEquivalentTo(
        [
            "site_geojson",
            "grid_resolution_m",
            "analysis_year",
            "analysis_month",
            "clip_to_boundary",
            "data_confidence_override",
        ]);
        schema.Required.Should().BeEquivalentTo(["site_geojson"], "only site_geojson is required");
    }

    [Fact]
    public void ScientificRequestSchema_FieldShapes()
    {
        var properties = PipelineAnalysisSchemas.CreateScientificRequestSchema().Properties;

        var site = properties["site_geojson"];
        site.Type.Should().Be("object");
        site.Nullable.Should().BeFalse("site_geojson is required and non-null");
        site.Description.Should().Contain("FeatureCollection").And.Contain("exactly one Feature")
            .And.Contain("Polygon").And.Contain("MultiPolygon")
            .And.Contain("longitude/latitude").And.Contain("crs member is rejected")
            .And.Contain("site_id").And.Contain("128 characters")
            .And.Contain("site_name").And.Contain("256 characters")
            .And.Contain("governorate").And.Contain("district")
            .And.Contain("200,000 coordinate positions")
            .And.Contain("not validated in this phase");

        var grid = properties["grid_resolution_m"];
        grid.Type.Should().Be("number");
        grid.Format.Should().Be("double");
        grid.Nullable.Should().BeTrue();
        grid.Minimum.Should().Be(10);
        grid.Maximum.Should().Be(1000);
        (grid.ExclusiveMinimum ?? false).Should().BeFalse("the approved grid range is inclusive");
        (grid.Default as OpenApiDouble)!.Value.Should().Be(30);
        grid.Description.Should().Contain("defaults to 30").And.Contain("between 10 and 1000 (inclusive)");

        var year = properties["analysis_year"];
        year.Type.Should().Be("integer");
        year.Format.Should().Be("int32");
        year.Nullable.Should().BeTrue();
        year.Minimum.Should().Be(2013);
        year.Maximum.Should().Be(2030);
        year.Default.Should().BeNull("the year default is resolved per request, never a stale fixed calendar year");
        year.Description.Should().Contain("current UTC year").And.Contain("between 2013 and 2030 (inclusive)")
            .And.Contain("quoted numeric literals are rejected");

        var month = properties["analysis_month"];
        month.Type.Should().Be("integer");
        month.Format.Should().Be("int32");
        month.Nullable.Should().BeTrue();
        month.Minimum.Should().Be(1);
        month.Maximum.Should().Be(12);
        month.Description.Should().Contain("current UTC month");

        var clip = properties["clip_to_boundary"];
        clip.Type.Should().Be("boolean");
        clip.Nullable.Should().BeTrue();
        (clip.Default as OpenApiBoolean)!.Value.Should().BeFalse();
        clip.Description.Should().Contain("defaults to false");

        var confidence = properties["data_confidence_override"];
        confidence.Type.Should().Be("string");
        confidence.Nullable.Should().BeTrue();
        (confidence.Enum ?? []).Should().BeEmpty("no HIGH/MEDIUM/LOW value is accepted in this phase");
        confidence.Description.Should().Contain("Reserved").And.Contain("every non-null value is rejected")
            .And.Contain("HIGH/MEDIUM/LOW are not accepted");
    }

    [Fact]
    public void StatusResponseSchema_IsClosedWithExactlySevenSnakeCaseFields()
    {
        var schema = PipelineAnalysisSchemas.CreateStatusResponseSchema();

        schema.Type.Should().Be("object");
        schema.AdditionalPropertiesAllowed.Should().BeFalse();
        schema.Properties.Keys.Should().BeEquivalentTo(
        [
            "job_id", "project_id", "status", "created_at", "updated_at", "has_result", "row_version",
        ]);
        schema.Required.Should().BeEquivalentTo(schema.Properties.Keys, "the status contract is fully populated");

        schema.Properties["status"].Enum.Cast<OpenApiString>().Select(value => value.Value)
            .Should().Equal("queued", "running", "succeeded", "failed");
    }

    [Fact]
    public void AcceptedResponseSchema_IsClosedWithExactlyFourSnakeCaseFields()
    {
        var schema = PipelineAnalysisSchemas.CreateAcceptedResponseSchema();

        schema.Type.Should().Be("object");
        schema.AdditionalPropertiesAllowed.Should().BeFalse();
        schema.Properties.Keys.Should().BeEquivalentTo(["job_id", "status", "status_url", "result_url"]);
        schema.Required.Should().BeEquivalentTo(schema.Properties.Keys,
            "every accepted-response field is always present");
        schema.Properties["job_id"].Format.Should().Be("uuid");
        schema.Properties["status"].Enum.Cast<OpenApiString>().Select(value => value.Value)
            .Should().Equal("queued", "running");
        schema.Properties["status_url"].Description.Should().Contain("/api/v1/analysis/status/{job_id}");
        schema.Properties["result_url"].Description.Should().Contain("/api/v1/analysis/result/{job_id}")
            .And.Contain("ANALYSIS_NOT_READY");
        foreach (var forbidden in new[]
                 {
                     "request", "request_json", "request_hash", "mode", "row_version", "completed_at", "result",
                 })
        {
            schema.Properties.Keys.Should().NotContain(forbidden,
                "the acknowledgement never leaks the canonical payload, hash, mode or result");
        }
    }

    [Fact]
    public void ProblemDetailsSchema_ExposesFindingsAsCodePathMessage()
    {
        var schema = PipelineAnalysisSchemas.CreateProblemDetailsSchema();

        schema.Properties.Keys.Should().Contain(["code", "traceId", "errors"]);
        schema.Properties["errors"].Items.AdditionalPropertiesAllowed.Should().BeFalse();
        schema.Properties["errors"].Items.Properties.Keys.Should().BeEquivalentTo(["code", "path", "message"]);
    }

    [Fact]
    public void RunResponses_DocumentAcceptedSubmissionAndFailures()
    {
        var statuses = PipelineAnalysisSchemas.RunResponses.Select(response => response.Status).ToArray();

        statuses.Should().Equal(202, 400, 401, 403, 404, 413, 422, 429, 500);
        statuses.Should().NotContain(503, "durable submission replaces PIPELINE_NOT_CONFIGURED");
        statuses.Should().ContainSingle(status => status >= 200 && status < 300)
            .Which.Should().Be(202, "only an accepted queued job is a success response");
    }

    [Fact]
    public void StatusAndResultResponses_DocumentTheReadContract()
    {
        PipelineAnalysisSchemas.StatusResponses.Select(response => response.Status)
            .Should().Equal(200, 401, 403, 404, 500);
        PipelineAnalysisSchemas.ResultResponses.Select(response => response.Status)
            .Should().Equal(200, 401, 403, 404, 409, 500);
    }

    [Theory]
    [InlineData(typeof(DataConfidence), new[] { "HIGH", "MEDIUM", "LOW" })]
    [InlineData(typeof(ConditionClass), new[] { "acceptable", "moderate", "problem" })]
    [InlineData(typeof(InterventionPriority), new[] { "immediate", "planned", "preventive", "none" })]
    [InlineData(typeof(DominantCause), new[] { "LST", "NDVI", "ISF", "SVF", "Solar", "BCR" })]
    public void GetStringEnumValues_ReturnsExactContractNames(Type type, string[] expected)
    {
        PipelineEnumSchemaFilter.GetStringEnumValues(type).Should().Equal(expected);
    }

    [Theory]
    [InlineData(typeof(AnalysisStatus))]
    [InlineData(typeof(ProjectStatus))]
    [InlineData(typeof(ReportFormat))]
    [InlineData(typeof(string))]
    public void GetStringEnumValues_LeavesOtherTypesUntouched(Type type)
    {
        PipelineEnumSchemaFilter.GetStringEnumValues(type).Should().BeNull();
    }
}
