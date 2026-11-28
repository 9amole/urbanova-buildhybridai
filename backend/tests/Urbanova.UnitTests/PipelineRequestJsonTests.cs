using System.Text;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Strict request JSON contract tests for the scientific analysis request (BACKEND_API_SPEC.md §1):
/// exact case-sensitive field names, unknown/duplicate member rejection, strict number handling,
/// operational limits (4 MiB, depth 64) and the three parse-result states. Request-side counterpart
/// of the response deserialization tests; all payloads are small inline JSON strings authored for
/// unit tests only.
/// </summary>
public sealed class PipelineRequestJsonTests
{
    private static readonly DateTimeOffset UtcNow = new(2026, 10, 18, 20, 30, 0, TimeSpan.Zero);

    private const string ValidFeature = """
    {
      "type": "Feature",
      "properties": {
        "site_id": "SITE-EG-2024-001",
        "site_name": "New Cairo District 5",
        "governorate": "Cairo",
        "district": "New Cairo"
      },
      "geometry": {
        "type": "Polygon",
        "coordinates": [
          [
            [31.45, 30.02],
            [31.50, 30.02],
            [31.50, 30.06],
            [31.45, 30.06],
            [31.45, 30.02]
          ]
        ]
      }
    }
    """;

    private const string ValidRequest = """
    {
      "site_geojson": {
        "type": "Feature",
        "properties": {
          "site_id": "SITE-EG-2024-001",
          "site_name": "New Cairo District 5",
          "governorate": "Cairo",
          "district": "New Cairo"
        },
        "geometry": {
          "type": "Polygon",
          "coordinates": [
            [
              [31.45, 30.02],
              [31.50, 30.02],
              [31.50, 30.06],
              [31.45, 30.06],
              [31.45, 30.02]
            ]
          ]
        }
      },
      "grid_resolution_m": 30,
      "analysis_year": 2026,
      "analysis_month": 10,
      "clip_to_boundary": false,
      "data_confidence_override": null
    }
    """;

    [Fact]
    public void ValidMinimumFeatureRequest_Parses_WithSubmittedAndEffectiveRequests()
    {
        var result = Parse(Request(ValidFeature));

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.SubmittedRequest.Should().NotBeNull();
        result.EffectiveRequest.Should().NotBeNull();

        result.EffectiveRequest!.GridResolutionM.Should().Be(30);
        result.EffectiveRequest.AnalysisYear.Should().Be(2026);
        result.EffectiveRequest.AnalysisMonth.Should().Be(10);
        result.EffectiveRequest.ClipToBoundary.Should().BeFalse();
        result.EffectiveRequest.DataConfidenceOverride.Should().BeNull();
    }

    [Fact]
    public void ValidFullyPopulatedRequest_Parses_WithExplicitValues()
    {
        var result = Parse(ValidRequest);

        result.IsValid.Should().BeTrue("the approved contract shape is exactly this payload");
        result.EffectiveRequest!.GridResolutionM.Should().Be(30);
        result.EffectiveRequest.AnalysisYear.Should().Be(2026);
        result.EffectiveRequest.AnalysisMonth.Should().Be(10);
        result.EffectiveRequest.ClipToBoundary.Should().BeFalse();
        result.EffectiveRequest.SiteGeoJson.GetProperty("type").GetString().Should().Be("Feature");
    }

    [Fact]
    public void ValidFeatureCollectionWithExactlyOneFeature_Parses_AndPreservesCollectionShape()
    {
        var featureCollection = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": {
                "site_id": "SITE-EG-2024-001",
                "site_name": "New Cairo District 5",
                "governorate": "Cairo",
                "district": "New Cairo"
              },
              "geometry": { "type": "Polygon", "coordinates": [ [ [31.45, 30.02], [31.50, 30.02], [31.50, 30.06], [31.45, 30.02] ] ] }
            }
          ]
        }
        """;

        var result = Parse(Request(featureCollection));

        result.IsValid.Should().BeTrue();

        // The captured element is preserved exactly as submitted: no Feature extraction, no merge.
        result.EffectiveRequest!.SiteGeoJson.GetProperty("type").GetString().Should().Be("FeatureCollection");
        result.EffectiveRequest.SiteGeoJson.GetProperty("features").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public void CapturedGeoJson_SurvivesDocumentDisposal_ForSubmittedAndEffectiveRequests()
    {
        var featureCollection = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": { "site_id": "S", "site_name": "N", "governorate": "G", "district": "D" },
              "geometry": { "type": "Polygon", "coordinates": [ [ [31.45, 30.02], [31.50, 30.02], [31.50, 30.06], [31.45, 30.02] ] ] }
            }
          ]
        }
        """;

        var result = Parse(Request(featureCollection));

        // The parser disposes its temporary JsonDocument before returning; deep access proves the
        // captured elements were cloned and are still alive.
        var coordinates = result.EffectiveRequest!.SiteGeoJson
            .GetProperty("features")[0]
            .GetProperty("geometry")
            .GetProperty("coordinates");

        coordinates[0][0][0].GetDouble().Should().Be(31.45);
        result.SubmittedRequest!.SiteGeoJson.GetProperty("features")[0].GetProperty("properties")
            .GetProperty("site_id").GetString().Should().Be("S");
    }

    [Fact]
    public void EmptyFeatureCollection_IsRejected()
    {
        var result = Parse(Request("""{ "type": "FeatureCollection", "features": [] }"""));

        result.IsValid.Should().BeFalse();
        result.EffectiveRequest.Should().BeNull();
        result.SubmittedRequest.Should().NotBeNull();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.FeatureCollectionEmpty);
        result.Errors[0].FieldPath.Should().Be("$.site_geojson.features");
    }

    [Fact]
    public void FeatureCollectionWithTwoFeatures_IsRejected_WithoutMergeSemantics()
    {
        var featureCollection = """
        {
          "type": "FeatureCollection",
          "features": [
            {
              "type": "Feature",
              "properties": { "site_id": "A", "site_name": "N", "governorate": "G", "district": "D" },
              "geometry": { "type": "Polygon", "coordinates": [ [ [0, 0], [1, 0], [1, 1], [0, 0] ] ] }
            },
            {
              "type": "Feature",
              "properties": { "site_id": "B", "site_name": "N", "governorate": "G", "district": "D" },
              "geometry": { "type": "Polygon", "coordinates": [ [ [2, 2], [3, 2], [3, 3], [2, 2] ] ] }
            }
          ]
        }
        """;

        var result = Parse(Request(featureCollection));

        result.IsValid.Should().BeFalse();
        result.EffectiveRequest.Should().BeNull();
        result.Errors.Should().ContainSingle("no Feature may be merged or selected");
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.FeatureCollectionMultipleUnsupported);
        result.Errors[0].FieldPath.Should().Be("$.site_geojson.features");
    }

    [Fact]
    public void UnknownRootField_IsRejected_AsFatal()
    {
        var result = Parse("{ \"site_geojson\": " + ValidFeature + ", \"project_id\": \"1\" }");

        result.IsValid.Should().BeFalse();
        result.SubmittedRequest.Should().BeNull("unknown root members are never retained or forwarded");
        result.EffectiveRequest.Should().BeNull();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.UnknownField);
        result.Errors[0].FieldPath.Should().Be("$.project_id");
        result.Errors[0].Message.Should().Be("Unknown request field.");
    }

    [Fact]
    public void DuplicateRootField_IsRejected_WithoutLastValueWins()
    {
        var result = Parse("{ \"site_geojson\": " + ValidFeature + ", \"analysis_month\": 10, \"analysis_month\": 11 }");

        result.IsValid.Should().BeFalse();
        result.SubmittedRequest.Should().BeNull();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.DuplicateField);
        result.Errors[0].FieldPath.Should().Be("$.analysis_month");
        result.Errors[0].Message.Should().Be("Duplicate request field.");
    }

    [Fact]
    public void DuplicateRequiredFeatureProperty_IsRejected()
    {
        var feature = """
        {
          "type": "Feature",
          "properties": {
            "site_id": "A",
            "site_name": "N",
            "governorate": "G",
            "district": "D",
            "site_id": "B"
          },
          "geometry": { "type": "Polygon", "coordinates": [ [ [0, 0], [1, 0], [1, 1], [0, 0] ] ] }
        }
        """;

        var result = Parse(Request(feature));

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.DuplicateField);
        result.Errors[0].FieldPath.Should().Be("$.site_geojson.properties.site_id");
    }

    [Fact]
    public void DuplicateMemberInNestedUnknownObject_IsRejected()
    {
        var feature = """
        {
          "type": "Feature",
          "properties": {
            "site_id": "A",
            "site_name": "N",
            "governorate": "G",
            "district": "D",
            "metadata": { "custom_ref": "X", "custom_ref": "Y" }
          },
          "geometry": { "type": "Polygon", "coordinates": [ [ [0, 0], [1, 0], [1, 1], [0, 0] ] ] }
        }
        """;

        var result = Parse(Request(feature));

        result.Errors.Should().ContainSingle("duplicate detection covers every nested object, not only schema members");
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.DuplicateField);
        result.Errors[0].FieldPath.Should().Be("$.site_geojson.properties.metadata.custom_ref");
    }

    [Fact]
    public void TrailingComma_IsRejected()
    {
        var result = Parse("{ \"site_geojson\": " + ValidFeature + ", }");

        AssertFatal(result, PipelineRequestValidationCodes.JsonInvalid, "$");
    }

    [Fact]
    public void JsonComment_IsRejected()
    {
        var result = Parse("{ \"site_geojson\": " + ValidFeature + ", // comment\n \"analysis_month\": 10 }");

        AssertFatal(result, PipelineRequestValidationCodes.JsonInvalid, "$");
    }

    [Fact]
    public void MalformedJson_IsRejected_WithGenericMessage_AndNoRawContent()
    {
        var result = Parse("{ \"site_geojson\": SECRET_TOKEN,, }");

        AssertFatal(result, PipelineRequestValidationCodes.JsonInvalid, "$");
        result.Errors[0].Message.Should().Be("The request payload is not valid JSON.");
        result.Errors[0].Message.Should().NotContain("SECRET_TOKEN", "message text is a fixed safe string");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n ")]
    public void EmptyPayload_IsRejected(string payload)
    {
        var result = Parse(payload);

        AssertFatal(result, PipelineRequestValidationCodes.JsonInvalid, "$");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"Feature\"")]
    [InlineData("42")]
    [InlineData("true")]
    [InlineData("null")]
    public void NonObjectRoot_IsRejected(string payload)
    {
        var result = Parse(payload);

        AssertFatal(result, PipelineRequestValidationCodes.RootInvalid, "$");
        result.Errors[0].Message.Should().Be("The request payload root must be a JSON object.");
    }

    [Fact]
    public void ExtraContentAfterRootObject_IsRejected()
    {
        var result = Parse(Request(ValidFeature) + " {}");

        AssertFatal(result, PipelineRequestValidationCodes.JsonInvalid, "$");
    }

    [Fact]
    public void WrongRootFieldCasing_IsUnknownField_NotDuplicate()
    {
        var result = Parse(
            "{ \"site_geojson\": " + ValidFeature + ", \"analysis_month\": 10, \"Analysis_Month\": 11 }");

        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.UnknownField);
        result.Errors[0].FieldPath.Should().Be("$.Analysis_Month");
    }

    [Fact]
    public void UnicodeLookalikeRootMember_IsRejectedAsUnknownField()
    {
        // "\u0430" is a Cyrillic "a": an ordinal comparison must not treat it as "analysis_month".
        var result = Parse(
            "{ \"site_geojson\": " + ValidFeature + ", \"\u0430nalysis_month\": 10 }");

        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.UnknownField);
        // The non-ASCII name is not identifier-safe, so it is rendered in escaped bracket notation.
        result.Errors[0].FieldPath.Should().Be("$['\u0430nalysis_month']");
    }

    [Theory]
    [InlineData("\"project_id\": 1", "$.project_id")]
    [InlineData("\"bad.field\": 1", "$['bad.field']")]
    [InlineData("\"bad'field\": 1", "$['bad\\'field']")]
    [InlineData("\"bad\\\\field\": 1", "$['bad\\\\field']")]
    [InlineData("\"bad\\nfield\": 1", "$['bad\\nfield']")]
    public void UnknownRootField_WithDynamicNames_UsesSafeLogicalPaths(string member, string expectedPath)
    {
        var result = Parse("{ \"site_geojson\": " + ValidFeature + ", " + member + " }");

        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.UnknownField);
        result.Errors[0].FieldPath.Should().Be(expectedPath);
        result.Errors[0].FieldPath.Should().NotContain("\n").And.NotContain("\r").And.NotContain("\t");
    }

    [Fact]
    public void DynamicPropertyNames_WithControlOrFormatCharacters_NeverLeakRawCharactersIntoPaths()
    {
        var result = Parse(
            "{ \"site_geojson\": " + ValidFeature + ", \"bad\\n\\u0001\\u202Efield\": 1 }");

        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.UnknownField);
        result.Errors[0].FieldPath.Should().Be("$['bad\\n\\u0001\\u202Efield']");
        result.Errors[0].FieldPath.Should().NotContain("\n");
        result.Errors[0].FieldPath.Should().NotContain("\u0001");
        result.Errors[0].FieldPath.Should().NotContain("\u202E");
    }

    [Fact]
    public void QuotedNumber_IsRejected()
    {
        var result = Parse(
            "{ \"site_geojson\": " + ValidFeature + ", \"grid_resolution_m\": \"30\" }");

        result.IsValid.Should().BeFalse();
        result.SubmittedRequest.Should().NotBeNull("the JSON parsed; only the field value is invalid");
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.FieldTypeInvalid);
        result.Errors[0].FieldPath.Should().Be("$.grid_resolution_m");
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    public void NonFiniteNumberLiteral_InScalarField_IsRejected(string literal)
    {
        var result = Parse(
            "{ \"site_geojson\": " + ValidFeature + ", \"grid_resolution_m\": " + literal + " }");

        AssertFatal(result, PipelineRequestValidationCodes.JsonInvalid, "$.grid_resolution_m");
    }

    [Fact]
    public void NonFiniteNumberLiteral_InsideGeometry_IsRejected()
    {
        var feature = """
        {
          "type": "Feature",
          "properties": { "site_id": "S", "site_name": "N", "governorate": "G", "district": "D" },
          "geometry": { "type": "Polygon", "coordinates": [ [ [NaN, 0], [1, 0], [1, 1], [0, 0] ] ] }
        }
        """;

        var result = Parse(Request(feature));

        result.IsValid.Should().BeFalse();
        result.Errors[0].Code.Should().Be(PipelineRequestValidationCodes.JsonInvalid);
        result.Errors[0].FieldPath.Should().Be("$.site_geojson.geometry.coordinates[0][0][0]");
    }

    [Fact]
    public void RequestAtMaximumJsonDepth_IsAccepted()
    {
        var result = Parse(RequestWithNestedProperties(nestedObjects: 61));

        result.IsValid.Should().BeTrue("depth 64 is the operational limit, not an error");
    }

    [Fact]
    public void MaximumJsonDepthExceeded_IsRejectedAsTooComplex()
    {
        var result = Parse(RequestWithNestedProperties(nestedObjects: 62));

        AssertFatal(result, PipelineRequestValidationCodes.TooComplex, "$");
        result.Errors[0].Message.Should().Be(
            $"The request JSON exceeds the Backend operational nesting limit of {PipelineRequestLimits.MaxJsonDepth}.");
    }

    [Fact]
    public void PayloadLargerThanFourMiB_IsRejectedAsTooLarge()
    {
        var payload = "{ \"pad\": \"" + new string('a', PipelineRequestLimits.MaxRequestBodyBytes) + "\" }";
        Encoding.UTF8.GetByteCount(payload).Should().BeGreaterThan(PipelineRequestLimits.MaxRequestBodyBytes);

        var result = Parse(payload);

        AssertFatal(result, PipelineRequestValidationCodes.TooLarge, "$");
    }

    [Fact]
    public void AsciiString_WhoseUtf8ByteCountExceedsTheLimit_IsRejectedAsTooLarge()
    {
        var payload = new string('a', PipelineRequestLimits.MaxRequestBodyBytes + 1);
        Encoding.UTF8.GetByteCount(payload).Should().Be(PipelineRequestLimits.MaxRequestBodyBytes + 1);

        var result = Parse(payload);

        AssertFatal(result, PipelineRequestValidationCodes.TooLarge, "$");
    }

    [Fact]
    public void UnicodeString_WhoseByteCountExceedsTheLimit_IsTooLarge_EvenWhenItsCharacterCountDoesNot()
    {
        // Same character count, different UTF-8 byte counts: the limit must be byte-based.
        var characterCount = (PipelineRequestLimits.MaxRequestBodyBytes / 3) + 1;
        var asciiPayload = new string('a', characterCount);
        var unicodePayload = new string('\u20AC', characterCount); // '€' encodes to three UTF-8 bytes

        characterCount.Should().BeLessThan(PipelineRequestLimits.MaxRequestBodyBytes);
        Encoding.UTF8.GetByteCount(asciiPayload).Should().BeLessThanOrEqualTo(PipelineRequestLimits.MaxRequestBodyBytes);
        Encoding.UTF8.GetByteCount(unicodePayload).Should().BeGreaterThan(PipelineRequestLimits.MaxRequestBodyBytes);

        // The ASCII payload passes the byte preflight (and then fails JSON parsing), so rejecting
        // the Unicode payload is driven by byte count, not by character count.
        Parse(asciiPayload).Errors[0].Code.Should().Be(PipelineRequestValidationCodes.JsonInvalid);

        AssertFatal(Parse(unicodePayload), PipelineRequestValidationCodes.TooLarge, "$");
    }

    [Fact]
    public void UnicodeRequest_WithinTheByteLimit_StillParsesNormally()
    {
        var payload = "{ \"site_geojson\": { \"type\": \"Feature\", \"properties\": { "
            + "\"site_id\": \"\u0645\u0648\u0642\u0639-001\", "
            + "\"site_name\": \"\u0645\u0646\u0637\u0642\u0629 \u0627\u0644\u062a\u062c\u0631\u0628\u0629\", "
            + "\"governorate\": \"\u0627\u0644\u0642\u0627\u0647\u0631\u0629\", "
            + "\"district\": \"\u0627\u0644\u062a\u062c\u0645\u0639\" }, "
            + "\"geometry\": { \"type\": \"Polygon\", \"coordinates\": "
            + "[ [ [31.45, 30.02], [31.50, 30.02], [31.50, 30.06], [31.45, 30.02] ] ] } }, "
            + "\"analysis_month\": 10 }";

        Encoding.UTF8.GetByteCount(payload).Should().BeLessThanOrEqualTo(PipelineRequestLimits.MaxRequestBodyBytes);

        var result = Parse(payload);

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest!.AnalysisMonth.Should().Be(10);
        result.EffectiveRequest.SiteGeoJson.GetProperty("properties").GetProperty("governorate").GetString()
            .Should().Be("\u0627\u0644\u0642\u0627\u0647\u0631\u0629");
    }

    [Fact]
    public void ByteOverload_PayloadLargerThanFourMiB_IsRejectedAsTooLarge()
    {
        var oversized = new byte[PipelineRequestLimits.MaxRequestBodyBytes + 1];

        var result = PipelineRequestJson.Parse(oversized, UtcNow);

        AssertFatal(result, PipelineRequestValidationCodes.TooLarge, "$");
    }

    [Fact]
    public void StringAndByteOverloads_EnforceTheSameRules()
    {
        var fromString = Parse(ValidRequest);
        var fromBytes = PipelineRequestJson.Parse(Encoding.UTF8.GetBytes(ValidRequest), UtcNow);

        fromString.IsValid.Should().BeTrue();
        fromBytes.IsValid.Should().BeTrue();
        fromBytes.EffectiveRequest!.AnalysisYear.Should().Be(fromString.EffectiveRequest!.AnalysisYear);
        fromBytes.EffectiveRequest.SiteGeoJson.GetRawText()
            .Should().Be(fromString.EffectiveRequest.SiteGeoJson.GetRawText());
    }

    private static PipelineRequestParseResult Parse(string json)
        => PipelineRequestJson.Parse(json, UtcNow);

    private static string Request(string siteGeoJson) => "{ \"site_geojson\": " + siteGeoJson + " }";

    private static string RequestWithNestedProperties(int nestedObjects)
    {
        var nested = "{ \"leaf\": 1 }";

        for (var i = 1; i < nestedObjects; i++)
        {
            nested = "{ \"nested\": " + nested + " }";
        }

        var feature = "{ \"type\": \"Feature\", \"properties\": { \"site_id\": \"S\", \"site_name\": \"N\", " +
            "\"governorate\": \"G\", \"district\": \"D\", \"extra\": " + nested + " }, " +
            "\"geometry\": { \"type\": \"Polygon\", \"coordinates\": [[[0,0],[1,0],[1,1],[0,0]]] } }";

        return Request(feature);
    }

    private static void AssertFatal(PipelineRequestParseResult result, string code, string path)
    {
        result.IsValid.Should().BeFalse();
        result.SubmittedRequest.Should().BeNull();
        result.EffectiveRequest.Should().BeNull();
        result.Errors.Should().ContainSingle("fatal parser errors are reported one at a time");
        result.Errors[0].Code.Should().Be(code);
        result.Errors[0].FieldPath.Should().Be(path);
    }
}
