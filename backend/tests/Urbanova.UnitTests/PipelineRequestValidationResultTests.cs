using System.Reflection;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Invariants for the request validation result types (<see cref="PipelineRequestValidationResult"/>,
/// <see cref="PipelineRequestParseResult"/> and <see cref="PipelineRequestValidationError"/>): the
/// three mutually exclusive parse states, programmer-misuse guards, defensive error snapshots
/// (results never retain a caller-owned collection), the closed stable code catalog, deterministic
/// ordering across GeoJSON and scalar findings, and message safety (no raw values or parser
/// internals).
/// </summary>
public sealed class PipelineRequestValidationResultTests
{
    private static readonly DateTimeOffset UtcNow = new(2026, 10, 18, 20, 30, 0, TimeSpan.Zero);

    private const string MinimalFeature = """{"type":"Feature","properties":{"site_id":"S","site_name":"N","governorate":"G","district":"D"},"geometry":{"type":"Polygon","coordinates":[[[0,0],[1,0],[1,1],[0,0]]]}}""";

    private static readonly string[] ExpectedRequestCodes =
    [
        PipelineRequestValidationCodes.JsonInvalid,
        PipelineRequestValidationCodes.TooLarge,
        PipelineRequestValidationCodes.TooComplex,
        PipelineRequestValidationCodes.RootInvalid,
        PipelineRequestValidationCodes.UnknownField,
        PipelineRequestValidationCodes.DuplicateField,
        PipelineRequestValidationCodes.FieldTypeInvalid,
        PipelineRequestValidationCodes.SiteGeoJsonRequired,
        PipelineRequestValidationCodes.SiteGeoJsonInvalid,
        PipelineRequestValidationCodes.FeatureCollectionEmpty,
        PipelineRequestValidationCodes.FeatureCollectionMultipleUnsupported,
        PipelineRequestValidationCodes.SitePropertyMissing,
        PipelineRequestValidationCodes.SitePropertyInvalid,
        PipelineRequestValidationCodes.UnsupportedGeometryType,
        PipelineRequestValidationCodes.UnsupportedCrs,
        PipelineRequestValidationCodes.CoordinatesInvalid,
        PipelineRequestValidationCodes.CoordinateOutOfRange,
        PipelineRequestValidationCodes.RingInvalid,
        PipelineRequestValidationCodes.GridResolutionInvalid,
        PipelineRequestValidationCodes.AnalysisYearInvalid,
        PipelineRequestValidationCodes.AnalysisMonthInvalid,
        PipelineRequestValidationCodes.ClipToBoundaryInvalid,
        PipelineRequestValidationCodes.ConfidenceOverrideForbidden,
    ];

    // ---------------------------------------------------------------- validation result invariants

    [Fact]
    public void ValidationResult_WithErrors_IsInvalidAndCarriesNoEffectiveRequest()
    {
        var error = new PipelineRequestValidationError("CODE", "$.x", "message");

        var result = new PipelineRequestValidationResult([error], effectiveRequest: null);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle().Which.Should().BeSameAs(error);
        result.EffectiveRequest.Should().BeNull();
    }

    [Fact]
    public void ValidationResult_WithEffectiveRequest_IsValid()
    {
        var effective = EffectiveWith();

        var result = new PipelineRequestValidationResult([], effective);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.EffectiveRequest.Should().BeSameAs(effective);
    }

    [Fact]
    public void ValidationResult_EffectiveRequestAlongsideErrors_IsProgrammerMisuse()
    {
        var act = () => new PipelineRequestValidationResult(
            [new PipelineRequestValidationError("CODE", "$.x", "message")],
            EffectiveWith());

        act.Should().Throw<ArgumentException>().WithParameterName("effectiveRequest");
    }

    [Fact]
    public void ValidationResult_NoErrorsAndNoEffectiveRequest_IsProgrammerMisuse()
    {
        var act = () => new PipelineRequestValidationResult([], effectiveRequest: null);

        act.Should().Throw<ArgumentException>().WithParameterName("effectiveRequest");
    }

    [Fact]
    public void ValidationResult_NullErrors_Throws()
    {
        var act = () => new PipelineRequestValidationResult(null!, EffectiveWith());

        act.Should().Throw<ArgumentNullException>();
    }

    // ---------------------------------------------------------------- parse result states

    [Fact]
    public void FatalParseResult_CarriesOneErrorAndNoRequestModels()
    {
        var error = new PipelineRequestValidationError(PipelineRequestValidationCodes.JsonInvalid, "$", "message");

        var result = PipelineRequestParseResult.Fatal(error);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle().Which.Should().BeSameAs(error);
        result.SubmittedRequest.Should().BeNull("a fatal parser error never produces a partially captured request");
        result.EffectiveRequest.Should().BeNull();
    }

    [Fact]
    public void FatalParseResult_NullError_Throws()
    {
        var act = () => PipelineRequestParseResult.Fatal(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ValidParseResult_CarriesBothRequestsAndNoErrors()
    {
        var submitted = SubmittedWith();
        var effective = EffectiveWith();

        var result = PipelineRequestParseResult.Valid(submitted, effective);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.SubmittedRequest.Should().BeSameAs(submitted);
        result.EffectiveRequest.Should().BeSameAs(effective);
    }

    [Fact]
    public void ValidParseResult_NullArguments_Throw()
    {
        var submitted = SubmittedWith();
        var effective = EffectiveWith();

        ((Action)(() => PipelineRequestParseResult.Valid(null!, effective)))
            .Should().Throw<ArgumentNullException>();
        ((Action)(() => PipelineRequestParseResult.Valid(submitted, null!)))
            .Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void InvalidParseResult_WithoutErrors_IsProgrammerMisuse()
    {
        var act = () => PipelineRequestParseResult.Invalid(SubmittedWith(), []);

        act.Should().Throw<ArgumentException>().WithParameterName("errors");
    }

    [Fact]
    public void InvalidParseResult_NullSubmittedRequest_Throws()
    {
        var act = () => PipelineRequestParseResult.Invalid(
            null!,
            [new PipelineRequestValidationError("CODE", "$.x", "message")]);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void InvalidParseResult_KeepsTheSubmittedRequestWithoutAnEffectiveRequest()
    {
        var submitted = SubmittedWith();
        var errors = new[] { new PipelineRequestValidationError("CODE", "$.x", "message") };

        var result = PipelineRequestParseResult.Invalid(submitted, errors);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().BeEquivalentTo(errors);
        result.SubmittedRequest.Should().BeSameAs(submitted);
        result.EffectiveRequest.Should().BeNull();
    }

    // ---------------------------------------------------------------- defensive error snapshots

    [Fact]
    public void ValidationResult_Errors_AreASnapshotThatIgnoresLaterSourceMutations()
    {
        var original = new PipelineRequestValidationError("CODE_A", "$.a", "message A");
        var source = new List<PipelineRequestValidationError> { original };

        var result = new PipelineRequestValidationResult(source, effectiveRequest: null);

        source.Add(new PipelineRequestValidationError("CODE_B", "$.b", "message B"));

        result.Errors.Should().NotBeSameAs(source);
        result.Errors.Should().ContainSingle().Which.Should().BeSameAs(original);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void InvalidValidationResult_StaysInvalid_WhenTheSourceErrorsAreCleared()
    {
        var source = new List<PipelineRequestValidationError>
        {
            new("CODE", "$.x", "message"),
        };

        var result = new PipelineRequestValidationResult(source, effectiveRequest: null);

        source.Clear();

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle();
        result.EffectiveRequest.Should().BeNull();
    }

    [Fact]
    public void ValidValidationResult_StaysValid_WhenErrorsAreAddedToTheSourceAfterConstruction()
    {
        var source = new List<PipelineRequestValidationError>();
        var effective = EffectiveWith();

        var result = new PipelineRequestValidationResult(source, effective);

        source.Add(new PipelineRequestValidationError("CODE", "$.x", "message"));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.EffectiveRequest.Should().BeSameAs(effective);
    }

    [Fact]
    public void InvalidParseResult_Errors_AreASnapshotThatIgnoresLaterSourceMutations()
    {
        var original = new PipelineRequestValidationError("CODE_A", "$.a", "message A");
        var source = new List<PipelineRequestValidationError> { original };

        var result = PipelineRequestParseResult.Invalid(SubmittedWith(), source);

        source.Add(new PipelineRequestValidationError("CODE_B", "$.b", "message B"));

        result.Errors.Should().ContainSingle().Which.Should().BeSameAs(original);
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void InvalidParseResult_StaysInvalidAndKeepsItsErrors_WhenTheSourceErrorsAreCleared()
    {
        var source = new List<PipelineRequestValidationError>
        {
            new("CODE", "$.x", "message"),
        };

        var result = PipelineRequestParseResult.Invalid(SubmittedWith(), source);

        source.Clear();

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle();
        result.SubmittedRequest.Should().NotBeNull();
        result.EffectiveRequest.Should().BeNull();
    }

    [Fact]
    public void ExposedErrors_CannotBeMutatedThroughTheCollectionInterfaces()
    {
        var validationResult = new PipelineRequestValidationResult(
            new List<PipelineRequestValidationError> { new("CODE", "$.x", "message") },
            effectiveRequest: null);
        var parseResult = PipelineRequestParseResult.Invalid(
            SubmittedWith(),
            new List<PipelineRequestValidationError> { new("CODE", "$.x", "message") });

        foreach (var errors in new[]
        {
            validationResult.Errors,
            parseResult.Errors,
        })
        {
            Action add = () => ((IList<PipelineRequestValidationError>)errors)
                .Add(new PipelineRequestValidationError("CODE", "$.y", "message"));
            Action overwrite = () => ((IList<PipelineRequestValidationError>)errors)[0] =
                new PipelineRequestValidationError("CODE", "$.y", "message");

            add.Should().Throw<NotSupportedException>();
            overwrite.Should().Throw<NotSupportedException>();
        }
    }

    [Fact]
    public void ParseStateInvariant_EffectiveRequestIsPresentExactlyWhenTheRequestIsValid()
    {
        var valid = PipelineRequestJson.Parse("{ \"site_geojson\": " + MinimalFeature + " }", UtcNow);
        var contractInvalid = PipelineRequestJson.Parse("{ \"site_geojson\": " + MinimalFeature + ", \"analysis_month\": 13 }", UtcNow);
        var fatal = PipelineRequestJson.Parse("{ \"site_geojson\": ", UtcNow);

        valid.IsValid.Should().BeTrue();
        (valid.EffectiveRequest is not null).Should().Be(valid.IsValid);
        valid.SubmittedRequest.Should().NotBeNull();

        contractInvalid.IsValid.Should().BeFalse();
        (contractInvalid.EffectiveRequest is not null).Should().Be(contractInvalid.IsValid);
        contractInvalid.SubmittedRequest.Should().NotBeNull();

        fatal.IsValid.Should().BeFalse();
        fatal.EffectiveRequest.Should().BeNull();
        fatal.SubmittedRequest.Should().BeNull("fatal parser errors are the only state without a submitted request");
    }

    // ---------------------------------------------------------------- stable code catalog

    [Fact]
    public void RequestCodeCatalog_ContainsExactlyTheStableContractCodes()
    {
        var actual = RequestCodeCatalog();

        actual.Should().HaveCount(ExpectedRequestCodes.Length, "the catalog grows only together with an emitting, tested rule");
        actual.Should().BeEquivalentTo(ExpectedRequestCodes);
        actual.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void RequestCodeCatalog_EveryCodeIsRequestScoped()
    {
        RequestCodeCatalog().Should().OnlyContain(code => code.StartsWith("PIPELINE_REQUEST_", StringComparison.Ordinal));
    }

    [Fact]
    public void RequestCodeCatalog_DoesNotReuseResponseSideCodes()
    {
        RequestCodeCatalog().Should().NotIntersectWith(ResponseCodeCatalog(),
            "request and response findings stay independently versioned");
    }

    // ---------------------------------------------------------------- deterministic ordering

    [Fact]
    public void GeoJsonFindings_PrecedeScalarFindings_AndBothKeepContractOrder()
    {
        var payload = """
        {
          "site_geojson": {
            "type": "Feature",
            "properties": {},
            "geometry": { "type": "Point", "coordinates": [0, 0] }
          },
          "grid_resolution_m": 0,
          "analysis_year": "2026",
          "analysis_month": 13,
          "clip_to_boundary": 1,
          "data_confidence_override": "HIGH"
        }
        """;

        var result = PipelineRequestJson.Parse(payload, UtcNow);

        result.Errors.Select(error => error.Code).Should().Equal(
            PipelineRequestValidationCodes.SitePropertyMissing,
            PipelineRequestValidationCodes.SitePropertyMissing,
            PipelineRequestValidationCodes.SitePropertyMissing,
            PipelineRequestValidationCodes.SitePropertyMissing,
            PipelineRequestValidationCodes.UnsupportedGeometryType,
            PipelineRequestValidationCodes.GridResolutionInvalid,
            PipelineRequestValidationCodes.FieldTypeInvalid,
            PipelineRequestValidationCodes.AnalysisMonthInvalid,
            PipelineRequestValidationCodes.ClipToBoundaryInvalid,
            PipelineRequestValidationCodes.ConfidenceOverrideForbidden);
    }

    [Fact]
    public void CoordinateFindings_FollowGeoJsonTraversalOrder()
    {
        var feature = "{\"type\":\"Feature\",\"properties\":" + MinimalFeatureProperties()
            + ",\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[[[181,0],[1,91],[1,1],[0,0]]]}}";

        var result = PipelineRequestJson.Parse("{ \"site_geojson\": " + feature + " }", UtcNow);

        result.Errors.Select(error => error.FieldPath).Should().Equal(
            "$.site_geojson.geometry.coordinates[0][0][0]",
            "$.site_geojson.geometry.coordinates[0][1][1]");
    }

    [Fact]
    public void ARepeatedFinding_IsNeverReportedTwice_ForTheSameObject()
    {
        // A root Feature with a crs member previously risked being checked twice (once as the
        // top-level GeoJSON object, once as the Feature itself); feature and geometry crs
        // findings must still be distinct single findings.
        var feature = "{\"type\":\"Feature\",\"crs\":\"EPSG:4326\",\"properties\":" + MinimalFeatureProperties()
            + ",\"geometry\":{\"type\":\"Polygon\",\"crs\":{\"type\":\"name\"},"
            + "\"coordinates\":[[[0,0],[1,0],[1,1],[0,1]]]}}";

        var result = PipelineRequestJson.Parse("{ \"site_geojson\": " + feature + ", \"grid_resolution_m\": 0 }", UtcNow);

        result.Errors.Select(error => (error.Code, error.FieldPath)).Should().OnlyHaveUniqueItems();
        result.Errors.Select(error => error.Code).Should().Equal(
            PipelineRequestValidationCodes.UnsupportedCrs,
            PipelineRequestValidationCodes.UnsupportedCrs,
            PipelineRequestValidationCodes.RingInvalid,
            PipelineRequestValidationCodes.GridResolutionInvalid);
    }

    // ---------------------------------------------------------------- message safety

    public static TheoryData<string, string> UnsafePayloads => new()
    {
        { "{ \"site_geojson\": SECRET_TOKEN,, }", "SECRET_TOKEN" },
        {
            "{ \"site_geojson\": { \"type\": \"Feature\", \"properties\": "
                + MinimalFeatureProperties()
                + ", \"geometry\": { \"type\": \"Polygon\", \"coordinates\": "
                + "[[[999.123456,0],[1,0],[1,1],[0,0]]] } } }",
            "999.123456"
        },
        { "{ \"site_geojson\": " + MinimalFeature + ", \"grid_resolution_m\": \"42.424242\" }", "42.424242" },
    };

    [Theory]
    [MemberData(nameof(UnsafePayloads))]
    public void ErrorMessages_AreSafe_AndNeverLeakRawValuesOrParserInternals(string payload, string rawSecret)
    {
        var result = PipelineRequestJson.Parse(payload, UtcNow);

        result.IsValid.Should().BeFalse();

        foreach (var error in result.Errors)
        {
            error.Code.Should().NotBeNullOrWhiteSpace();
            error.FieldPath.Should().StartWith("$");
            error.Message.Should().NotBeNullOrWhiteSpace();
            error.Message.Should().NotContain(rawSecret);
            error.Message.Should().NotContain("JsonException");
            error.Message.Should().NotContain("System.");
            error.Message.Should().NotContain("LineNumber");
            error.Message.Should().NotContain("BytePositionInLine");
            error.Message.Should().NotContain("\\");
        }
    }

    // ---------------------------------------------------------------- helpers

    private static string MinimalFeatureProperties()
        => "{\"site_id\":\"S\",\"site_name\":\"N\",\"governorate\":\"G\",\"district\":\"D\"}";

    private static PipelineAnalysisRequest SubmittedWith() => new();

    private static PipelineAnalysisEffectiveRequest EffectiveWith() => new()
    {
        GridResolutionM = 30,
        AnalysisYear = 2026,
        AnalysisMonth = 10,
        ClipToBoundary = false,
    };

    private static string[] RequestCodeCatalog()
        => StringConstantCatalog(typeof(PipelineRequestValidationCodes));

    private static string[] ResponseCodeCatalog()
        => StringConstantCatalog(typeof(PipelineValidationCodes));

    private static string[] StringConstantCatalog(Type type)
        => type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToArray();
}
