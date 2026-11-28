using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Urbanova.IntegrationTests;

/// <summary>
/// OpenAPI documentation checks for the public analysis endpoints: the exact contract routes
/// (<c>{job_id}</c> placeholders), the closed six-field request schema with the complete
/// nullability/default/range descriptions, the required header, the status projection schema, the
/// pipeline contract enums, controlled ProblemDetails media types, and the framework-generated
/// 401/429 responses that deliberately carry no ProblemDetails body.
/// </summary>
public sealed class PipelineAnalysisApiDocsTests : IClassFixture<TestAppFixture>
{
    private readonly WebApplicationFactory<Program> _factory;

    public PipelineAnalysisApiDocsTests(TestAppFixture fixture)
    {
        _factory = fixture.Factory;
    }

    private async Task<(JsonElement Root, JsonElement Paths)> GetSwaggerAsync()
    {
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/swagger/v1/swagger.json");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var cloned = document.RootElement.Clone();
        return (cloned, cloned.GetProperty("paths"));
    }

    [Fact]
    public async Task OpenApiDocument_DocumentsTheExactContractRoutesAndTheReadProjections()
    {
        var (root, paths) = await GetSwaggerAsync();

        // Exact contract route placeholders: {job_id} and nothing else.
        var pathNames = paths.EnumerateObject().Select(entry => entry.Name).ToArray();
        pathNames.Should().Contain("/api/v1/analysis/status/{job_id}");
        pathNames.Should().Contain("/api/v1/analysis/result/{job_id}");
        pathNames.Should().NotContain(name => name.Contains("{jobId}", StringComparison.Ordinal),
            "the contract and the controller use the exact job_id placeholder");

        var run = paths.GetProperty("/api/v1/analysis/run").GetProperty("post");

        // Required X-Project-Id header, GUID-typed.
        var header = run.GetProperty("parameters").EnumerateArray()
            .Single(parameter => parameter.GetProperty("name").GetString() == "X-Project-Id");
        header.GetProperty("in").GetString().Should().Be("header");
        header.GetProperty("required").GetBoolean().Should().BeTrue();
        header.GetProperty("schema").GetProperty("format").GetString().Should().Be("uuid");

        // Durable submission: 202 plus the controlled failure set; 503 is gone.
        var runResponses = run.GetProperty("responses");
        runResponses.EnumerateObject().Select(entry => entry.Name)
            .Should().BeEquivalentTo(["202", "400", "401", "403", "404", "413", "422", "429", "500"]);

        var accepted = runResponses.GetProperty("202");
        var acceptedSchema = accepted.GetProperty("content").GetProperty("application/json").GetProperty("schema");
        acceptedSchema.GetProperty("additionalProperties").GetBoolean().Should().BeFalse();
        string[] acceptedFields = ["job_id", "status", "status_url", "result_url"];
        acceptedSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(acceptedFields);
        acceptedSchema.GetProperty("required").EnumerateArray().Select(entry => entry.GetString())
            .Should().BeEquivalentTo(acceptedFields);

        var location = accepted.GetProperty("headers").GetProperty("Location");
        location.GetProperty("required").GetBoolean().Should().BeTrue();
        location.GetProperty("schema").GetProperty("type").GetString().Should().Be("string");

        var responseHeaderNames = runResponses.EnumerateObject()
            .SelectMany(entry => entry.Value.TryGetProperty("headers", out var headers)
                && headers.ValueKind == JsonValueKind.Object
                ? headers.EnumerateObject()
                : Enumerable.Empty<JsonProperty>())
            .Select(header => header.Name)
            .ToArray();
        responseHeaderNames.Should().Equal(["Location"],
            "the accepted response is the only documented run response with a header");

        // Strict JSON only: no example snippets anywhere in the run operation.
        ContainsPropertyName(run, "example").Should().BeFalse();
        ContainsPropertyName(run, "examples").Should().BeFalse();

        // Status projection: closed seven-field snake_case schema.
        var status = paths.GetProperty("/api/v1/analysis/status/{job_id}").GetProperty("get");
        status.GetProperty("responses").EnumerateObject().Select(entry => entry.Name)
            .Should().BeEquivalentTo(["200", "401", "403", "404", "500"]);
        var statusSchema = status.GetProperty("responses").GetProperty("200")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema");
        statusSchema.GetProperty("additionalProperties").GetBoolean().Should().BeFalse();
        string[] statusFields =
            ["job_id", "project_id", "status", "created_at", "updated_at", "has_result", "row_version"];
        statusSchema.GetProperty("properties").EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(statusFields);
        statusSchema.GetProperty("required").EnumerateArray().Select(entry => entry.GetString())
            .Should().BeEquivalentTo(statusFields);

        // Result: the validated pipeline response is the documented root; failures include 409.
        var result = paths.GetProperty("/api/v1/analysis/result/{job_id}").GetProperty("get");
        result.GetProperty("responses").EnumerateObject().Select(entry => entry.Name)
            .Should().BeEquivalentTo(["200", "401", "403", "404", "409", "500"]);
        var resultSchema = ResolveSchema(
            root,
            result.GetProperty("responses").GetProperty("200")
                .GetProperty("content").GetProperty("application/json").GetProperty("schema"));
        resultSchema.GetProperty("properties").TryGetProperty("_schema", out _)
            .Should().BeTrue("the result schema is the pipeline response envelope, not a wrapper");

        // Pipeline contract enums render as their exact JSON string values.
        var stringEnumValues = root.GetProperty("components").GetProperty("schemas").EnumerateObject()
            .Where(schema => schema.Value.TryGetProperty("enum", out var values)
                && values.ValueKind == JsonValueKind.Array
                && values.EnumerateArray().All(value => value.ValueKind == JsonValueKind.String))
            .SelectMany(schema => schema.Value.GetProperty("enum").EnumerateArray())
            .Select(value => value.GetString())
            .ToArray();
        stringEnumValues.Should().Contain("HIGH").And.Contain("MEDIUM").And.Contain("LOW")
            .And.Contain("acceptable").And.Contain("immediate");

        // The legacy HeatV01 analysis routes stay documented and separate.
        pathNames.Should().Contain(path => path.StartsWith("/api/projects/", StringComparison.Ordinal)
            && path.EndsWith("/analysis", StringComparison.Ordinal));
        pathNames.Should().Contain(path => path.StartsWith("/api/analysis/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpenApiDocument_DocumentsTheCompleteScientificRequestSchema()
    {
        var (_, paths) = await GetSwaggerAsync();

        var run = paths.GetProperty("/api/v1/analysis/run").GetProperty("post");
        var requestBody = run.GetProperty("requestBody");
        requestBody.GetProperty("required").GetBoolean().Should().BeTrue();

        // Operational restrictions of the read/parse pipeline are documented on the body.
        var bodyDescription = requestBody.GetProperty("description").GetString()!;
        bodyDescription.Should().Contain("4 MiB").And.Contain("depth 64")
            .And.Contain("duplicate JSON properties").And.Contain("unknown root fields")
            .And.Contain("comments").And.Contain("trailing commas")
            .And.Contain("quoted numeric values").And.Contain("NaN").And.Contain("Infinity")
            .And.Contain("exactly one Feature")
            .And.Contain("persists one queued AnalysisJob")
            .And.Contain("does not execute the pipeline");

        var requestSchema = requestBody.GetProperty("content").GetProperty("application/json").GetProperty("schema");
        requestSchema.GetProperty("type").GetString().Should().Be("object");
        requestSchema.GetProperty("additionalProperties").GetBoolean().Should().BeFalse();
        var properties = requestSchema.GetProperty("properties");
        properties.EnumerateObject().Select(property => property.Name)
            .Should().BeEquivalentTo(
                ["site_geojson", "grid_resolution_m", "analysis_year", "analysis_month", "clip_to_boundary", "data_confidence_override"],
                "the contract is closed with exactly six fields and no project_id body field");
        requestSchema.GetProperty("required").EnumerateArray().Select(entry => entry.GetString())
            .Should().BeEquivalentTo(["site_geojson"], "only site_geojson is required");

        // site_geojson: non-null object with the implemented GeoJSON restrictions documented.
        var site = properties.GetProperty("site_geojson");
        site.GetProperty("type").GetString().Should().Be("object");
        site.TryGetProperty("nullable", out var siteNullable).Should().BeFalse(
            "site_geojson is required and never nullable");
        site.GetProperty("description").GetString().Should()
            .Contain("FeatureCollection").And.Contain("exactly one Feature")
            .And.Contain("Polygon").And.Contain("MultiPolygon")
            .And.Contain("longitude/latitude").And.Contain("crs member is rejected")
            .And.Contain("site_id").And.Contain("128 characters")
            .And.Contain("site_name").And.Contain("256 characters")
            .And.Contain("governorate").And.Contain("district")
            .And.Contain("200,000 coordinate positions")
            .And.Contain("not validated in this phase");

        // grid_resolution_m: nullable double in the approved 10-1000 m inclusive range, default 30.
        var grid = properties.GetProperty("grid_resolution_m");
        grid.GetProperty("type").GetString().Should().Be("number");
        grid.GetProperty("format").GetString().Should().Be("double");
        grid.GetProperty("nullable").GetBoolean().Should().BeTrue();
        grid.GetProperty("minimum").GetDecimal().Should().Be(10);
        grid.GetProperty("maximum").GetDecimal().Should().Be(1000);
        (!grid.TryGetProperty("exclusiveMinimum", out var exclusiveMinimum)
            || exclusiveMinimum.GetBoolean() == false).Should().BeTrue(
            "the approved grid range is inclusive");
        grid.GetProperty("default").GetDouble().Should().Be(30);
        grid.GetProperty("description").GetString().Should()
            .Contain("defaults to 30").And.Contain("between 10 and 1000 (inclusive)");

        // analysis_year: nullable int32 in 2013-2030, dynamic default documented, no stale fixed year.
        var year = properties.GetProperty("analysis_year");
        year.GetProperty("type").GetString().Should().Be("integer");
        year.GetProperty("format").GetString().Should().Be("int32");
        year.GetProperty("nullable").GetBoolean().Should().BeTrue();
        year.GetProperty("minimum").GetInt32().Should().Be(2013);
        year.GetProperty("maximum").GetInt32().Should().Be(2030);
        year.TryGetProperty("default", out _).Should().BeFalse(
            "the year default is the current UTC year resolved per request, never a fixed calendar year");
        year.GetProperty("description").GetString().Should()
            .Contain("current UTC year").And.Contain("between 2013 and 2030 (inclusive)")
            .And.Contain("quoted numeric literals are rejected");

        // analysis_month: nullable int32 in 1..12, dynamic default documented.
        var month = properties.GetProperty("analysis_month");
        month.GetProperty("type").GetString().Should().Be("integer");
        month.GetProperty("nullable").GetBoolean().Should().BeTrue();
        month.GetProperty("minimum").GetInt32().Should().Be(1);
        month.GetProperty("maximum").GetInt32().Should().Be(12);
        month.GetProperty("description").GetString().Should().Contain("current UTC month");

        // clip_to_boundary: nullable boolean, default false.
        var clip = properties.GetProperty("clip_to_boundary");
        clip.GetProperty("type").GetString().Should().Be("boolean");
        clip.GetProperty("nullable").GetBoolean().Should().BeTrue();
        clip.GetProperty("default").GetBoolean().Should().BeFalse();
        clip.GetProperty("description").GetString().Should().Contain("defaults to false");

        // data_confidence_override: reserved null-only field in this phase; no accepted enum values.
        var confidence = properties.GetProperty("data_confidence_override");
        confidence.GetProperty("nullable").GetBoolean().Should().BeTrue();
        confidence.TryGetProperty("enum", out _).Should().BeFalse(
            "HIGH/MEDIUM/LOW are not accepted values in this phase");
        confidence.GetProperty("description").GetString().Should()
            .Contain("Reserved").And.Contain("every non-null value is rejected")
            .And.Contain("HIGH/MEDIUM/LOW are not accepted");
    }

    [Fact]
    public async Task OpenApiDocument_DocumentsFramework401And429WithoutProblemDetailsBodies()
    {
        var (_, paths) = await GetSwaggerAsync();

        var runResponses = paths.GetProperty("/api/v1/analysis/run").GetProperty("post").GetProperty("responses");

        // 401: status documented, no ProblemDetails body claimed (framework JWT challenge is bodyless).
        var unauthorized = runResponses.GetProperty("401");
        unauthorized.TryGetProperty("content", out var unauthorizedContent).Should().BeFalse(
            "the framework challenge returns no controlled ProblemDetails body");
        unauthorized.GetProperty("description").GetString().Should().Contain("no ProblemDetails body");

        // 429: status documented, no ProblemDetails body claimed, and no Retry-After header
        // claimed either — the .NET 10 rate-limiting middleware writes none (verified at runtime).
        var tooManyRequests = runResponses.GetProperty("429");
        tooManyRequests.TryGetProperty("content", out var tooManyContent).Should().BeFalse(
            "the framework rate-limiter rejection returns no controlled ProblemDetails body");
        tooManyRequests.GetProperty("description").GetString().Should()
            .Contain("framework rejection").And.Contain("no ProblemDetails body");
        tooManyRequests.TryGetProperty("headers", out _).Should().BeFalse(
            "the framework limiter writes no Retry-After header, so none is documented");

        // Controlled endpoint errors keep their application/problem+json bodies.
        foreach (var status in new[] { "400", "403", "404", "413", "422", "500" })
        {
            runResponses.GetProperty(status).GetProperty("content")
                .TryGetProperty("application/problem+json", out _)
                .Should().BeTrue($"controlled {status} failures use the ProblemDetails media type");
        }

        foreach (var (path, statuses) in new (string Path, string[] Statuses)[]
        {
            ("/api/v1/analysis/status/{job_id}", ["403", "404", "500"]),
            ("/api/v1/analysis/result/{job_id}", ["403", "404", "409", "500"]),
        })
        {
            var responses = paths.GetProperty(path).GetProperty("get").GetProperty("responses");
            responses.GetProperty("401").TryGetProperty("content", out _).Should().BeFalse();
            foreach (var status in statuses)
            {
                responses.GetProperty(status).GetProperty("content")
                    .TryGetProperty("application/problem+json", out _)
                    .Should().BeTrue($"controlled {status} failures use the ProblemDetails media type");
            }
        }

        // The 404 descriptions do not claim that a route mismatch (malformed job id) has a body.
        paths.GetProperty("/api/v1/analysis/status/{job_id}").GetProperty("get")
            .GetProperty("responses").GetProperty("404").GetProperty("description").GetString()
            .Should().Contain("bodyless framework 404");
        paths.GetProperty("/api/v1/analysis/result/{job_id}").GetProperty("get")
            .GetProperty("responses").GetProperty("404").GetProperty("description").GetString()
            .Should().Contain("bodyless framework 404");
    }

    private static JsonElement ResolveSchema(JsonElement root, JsonElement schema)
    {
        while (schema.TryGetProperty("$ref", out var reference))
        {
            var current = root;
            foreach (var segment in reference.GetString()!.TrimStart('#').TrimStart('/').Split('/'))
            {
                current = current.GetProperty(segment);
            }

            schema = current;
        }

        return schema;
    }

    private static bool ContainsPropertyName(JsonElement element, string propertyName)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                return element.EnumerateObject().Any(property =>
                    property.NameEquals(propertyName) || ContainsPropertyName(property.Value, propertyName));
            case JsonValueKind.Array:
                return element.EnumerateArray().Any(item => ContainsPropertyName(item, propertyName));
            default:
                return false;
        }
    }
}
