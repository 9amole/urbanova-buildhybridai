using System.Text;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.UnitTests;

/// <summary>
/// Structural GeoJSON contract tests for <c>site_geojson</c> (BACKEND_API_SPEC.md §1): Feature
/// or single-Feature FeatureCollection, required site properties with operational length limits,
/// Polygon/MultiPolygon only, WGS84 coordinate ranges, minimum ring length, exact ring closure
/// and the coordinate-position cap with traversal stop. Purely structural: no topology,
/// winding-order, area or scientific suitability checks are pinned here because none exist.
/// </summary>
public sealed class PipelineRequestGeoJsonValidatorTests
{
    private static readonly DateTimeOffset UtcNow = new(2026, 10, 18, 20, 30, 0, TimeSpan.Zero);

    private const string ValidProperties = """{"site_id":"S","site_name":"N","governorate":"G","district":"D"}""";
    private const string UnitSquareRing = "[[0,0],[1,0],[1,1],[0,0]]";
    private const string UnitSquarePolygon = "{\"type\":\"Polygon\",\"coordinates\":[" + UnitSquareRing + "]}";

    private const string SiteGeoJsonPath = "$.site_geojson";
    private const string GeometryPath = "$.site_geojson.geometry";
    private const string CoordinatesPath = "$.site_geojson.geometry.coordinates";
    private const string UnsupportedGeometryTypeMessage = "Geometry type must be the exact string \"Polygon\" or \"MultiPolygon\".";
    private const string UnsupportedCrsMessage =
        "Explicit CRS metadata is not supported; coordinates must use WGS84 longitude/latitude.";

    // ---------------------------------------------------------------- site_geojson envelope

    [Fact]
    public void MissingSiteGeoJson_IsRequired()
    {
        var result = ParseRaw("{}");

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonRequired, SiteGeoJsonPath);
        error.Message.Should().Be("site_geojson is required.");
    }

    [Fact]
    public void ExplicitNullSiteGeoJson_IsInvalid()
    {
        var result = ParseRaw("{ \"site_geojson\": null }");

        AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, SiteGeoJsonPath);
    }

    [Theory]
    [InlineData("\"Feature\"")]
    [InlineData("42")]
    [InlineData("true")]
    [InlineData("[ ]")]
    public void NonObjectSiteGeoJson_IsInvalid(string rawSiteGeoJson)
    {
        var result = ParseRaw("{ \"site_geojson\": " + rawSiteGeoJson + " }");

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, SiteGeoJsonPath);
        error.Message.Should().Be("site_geojson must be a GeoJSON object (Feature or single-Feature FeatureCollection).");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"type\":42}")]
    [InlineData("{\"type\":\"Point\"}")]
    [InlineData("{\"type\":\"FEATURE\"}")]
    [InlineData("{\"type\":\"Feature \"}")]
    public void MissingOrUnrecognizedGeoJsonType_IsInvalid(string rawSiteGeoJson)
    {
        var result = ParseRaw("{ \"site_geojson\": " + rawSiteGeoJson + " }");

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, SiteGeoJsonPath + ".type");
        error.Message.Should().Be("site_geojson.type must be the exact string \"Feature\" or \"FeatureCollection\".");
    }

    // ---------------------------------------------------------------- FeatureCollection

    [Theory]
    [InlineData("{\"type\":\"FeatureCollection\"}")]
    [InlineData("{\"type\":\"FeatureCollection\",\"features\":{}}")]
    [InlineData("{\"type\":\"FeatureCollection\",\"features\":null}")]
    public void FeatureCollectionWithoutAFeaturesArray_IsInvalid(string rawSiteGeoJson)
    {
        var result = ParseRaw("{ \"site_geojson\": " + rawSiteGeoJson + " }");

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, SiteGeoJsonPath + ".features");
        error.Message.Should().Be("FeatureCollection.features must be a JSON array containing exactly one Feature.");
    }

    [Fact]
    public void EmptyFeatureCollection_IsRejectedWithItsDedicatedCode()
    {
        var result = ParseRaw("{ \"site_geojson\": { \"type\": \"FeatureCollection\", \"features\": [] } }");

        var error = AssertSingleError(result, PipelineRequestValidationCodes.FeatureCollectionEmpty, SiteGeoJsonPath + ".features");
        error.Message.Should().Be("FeatureCollection must contain exactly one Feature; none were provided.");
    }

    [Fact]
    public void FeatureCollectionWithMultipleFeatures_IsRejectedWithoutMergeSemantics()
    {
        var features = "[" + Feature(ValidProperties, UnitSquarePolygon) + "," + Feature(ValidProperties, UnitSquarePolygon) + "]";
        var result = Parse(FeatureCollection(features));

        var error = AssertSingleError(
            result,
            PipelineRequestValidationCodes.FeatureCollectionMultipleUnsupported,
            SiteGeoJsonPath + ".features");
        error.Message.Should().Be("FeatureCollection must contain exactly one Feature; multiple Features are not supported.");
    }

    [Fact]
    public void FeatureCollectionWithNonObjectFeature_IsInvalidAtTheFeaturePath()
    {
        var result = Parse(FeatureCollection("[42]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, SiteGeoJsonPath + ".features[0]");
        error.Message.Should().Be("Each site_geojson Feature must be a GeoJSON object.");
    }

    [Fact]
    public void FeatureCollectionMemberWithWrongType_IsInvalidAtTheNestedTypePath()
    {
        var nestedFeature = "{\"type\":\"Point\",\"properties\":" + ValidProperties + ",\"geometry\":" + UnitSquarePolygon + "}";
        var result = Parse(FeatureCollection("[" + nestedFeature + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, SiteGeoJsonPath + ".features[0].type");
        error.Message.Should().Be("Feature.type must be the exact string \"Feature\".");
    }

    [Fact]
    public void FeatureCollectionMemberErrors_UseFullyIndexedPaths()
    {
        var nestedFeature = "{\"type\":\"Feature\",\"properties\":{},\"geometry\":{\"type\":\"Point\"}}";
        var result = Parse(FeatureCollection("[" + nestedFeature + "]"));

        result.Errors.Select(error => (error.Code, error.FieldPath)).Should().Equal(
            (PipelineRequestValidationCodes.SitePropertyMissing, SiteGeoJsonPath + ".features[0].properties.site_id"),
            (PipelineRequestValidationCodes.SitePropertyMissing, SiteGeoJsonPath + ".features[0].properties.site_name"),
            (PipelineRequestValidationCodes.SitePropertyMissing, SiteGeoJsonPath + ".features[0].properties.governorate"),
            (PipelineRequestValidationCodes.SitePropertyMissing, SiteGeoJsonPath + ".features[0].properties.district"),
            (PipelineRequestValidationCodes.UnsupportedGeometryType, SiteGeoJsonPath + ".features[0].geometry.type"));
    }

    // ---------------------------------------------------------------- Feature properties

    [Theory]
    [InlineData("{\"type\":\"Feature\",\"geometry\":" + UnitSquarePolygon + "}")]
    [InlineData("{\"type\":\"Feature\",\"properties\":null,\"geometry\":" + UnitSquarePolygon + "}")]
    [InlineData("{\"type\":\"Feature\",\"properties\":[],\"geometry\":" + UnitSquarePolygon + "}")]
    [InlineData("{\"type\":\"Feature\",\"properties\":\"x\",\"geometry\":" + UnitSquarePolygon + "}")]
    public void MissingOrNonObjectProperties_AreInvalid(string rawFeature)
    {
        var result = Parse(rawFeature);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, SiteGeoJsonPath + ".properties");
        error.Message.Should().Be("Feature.properties must be a JSON object.");
    }

    [Fact]
    public void MissingRequiredProperties_ProduceOneErrorEach_InContractOrder()
    {
        var result = ParseFeature("{}", UnitSquarePolygon);

        result.Errors.Select(error => (error.Code, error.FieldPath)).Should().Equal(
            (PipelineRequestValidationCodes.SitePropertyMissing, SiteGeoJsonPath + ".properties.site_id"),
            (PipelineRequestValidationCodes.SitePropertyMissing, SiteGeoJsonPath + ".properties.site_name"),
            (PipelineRequestValidationCodes.SitePropertyMissing, SiteGeoJsonPath + ".properties.governorate"),
            (PipelineRequestValidationCodes.SitePropertyMissing, SiteGeoJsonPath + ".properties.district"));

        result.Errors.Should().OnlyContain(error => error.Message == "Required site property is missing.");
    }

    [Theory]
    [InlineData("123")]
    [InlineData("true")]
    [InlineData("null")]
    [InlineData("{\"nested\":1}")]
    [InlineData("[\"S\"]")]
    public void RequiredPropertyWithWrongJsonType_IsInvalid(string rawValue)
    {
        var result = ParseFeature(PropertiesWith("site_id", rawValue), UnitSquarePolygon);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SitePropertyInvalid, SiteGeoJsonPath + ".properties.site_id");
        error.Message.Should().Be("Site property must be a non-empty JSON string.");
    }

    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    public void BlankRequiredProperty_IsInvalid(string rawValue)
    {
        var result = ParseFeature(PropertiesWith("site_id", rawValue), UnitSquarePolygon);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SitePropertyInvalid, SiteGeoJsonPath + ".properties.site_id");
        error.Message.Should().Be("Site property must be a non-empty JSON string.");
    }

    [Theory]
    [InlineData("site_id", 128, true)]
    [InlineData("site_id", 129, false)]
    [InlineData("site_name", 256, true)]
    [InlineData("site_name", 257, false)]
    [InlineData("governorate", 128, true)]
    [InlineData("governorate", 129, false)]
    [InlineData("district", 128, true)]
    [InlineData("district", 129, false)]
    public void RequiredPropertyLengthLimits_AreEnforced(string propertyName, int length, bool accepted)
    {
        var properties = "{\"site_id\":\"" + ValueFor("site_id") + "\","
            + "\"site_name\":\"" + ValueFor("site_name") + "\","
            + "\"governorate\":\"" + ValueFor("governorate") + "\","
            + "\"district\":\"" + ValueFor("district") + "\"}";

        var result = ParseFeature(properties, UnitSquarePolygon);

        if (accepted)
        {
            result.IsValid.Should().BeTrue($"{propertyName} at exactly {length} characters is accepted");
            return;
        }

        var error = AssertSingleError(
            result,
            PipelineRequestValidationCodes.SitePropertyInvalid,
            SiteGeoJsonPath + ".properties." + propertyName);
        error.Message.Should().Contain("Backend operational limit");

        string ValueFor(string name) => name == propertyName ? new string('a', length) : "x";
    }

    [Fact]
    public void NonAsciiSiteProperties_AreAccepted()
    {
        var properties = "{\"site_id\":\"SITE-01\",\"site_name\":\"New Cairo \u0627\u0644\u062a\u062c\u0645\u0639\","
            + "\"governorate\":\"\u0627\u0644\u0642\u0627\u0647\u0631\u0629\",\"district\":\"\u0627\u0644\u062a\u062c\u0645\u0639 \u0627\u0644\u0623\u0648\u0644\"}";

        var result = ParseFeature(properties, UnitSquarePolygon);

        result.IsValid.Should().BeTrue("the contract restricts length, not script or language");
    }

    [Fact]
    public void ExtraFeatureMembersAndExtraPropertyMembers_ArePreservedAndIgnored()
    {
        var properties = "{\"site_id\":\"S\",\"site_name\":\"N\",\"governorate\":\"G\",\"district\":\"D\","
            + "\"crs\":{\"type\":\"name\"},\"custom_ref\":\"X-1\"}";
        var feature = "{\"type\":\"Feature\",\"id\":7,\"bbox\":[0,0,1,1],\"properties\":" + properties
            + ",\"geometry\":" + UnitSquarePolygon + "}";

        var result = Parse(feature);

        result.IsValid.Should().BeTrue("unknown members inside site_geojson are preserved verbatim, never treated as request fields");
        var effective = result.EffectiveRequest!.SiteGeoJson;
        effective.GetProperty("id").GetInt32().Should().Be(7);
        effective.GetProperty("properties").GetProperty("crs").GetProperty("type").GetString().Should().Be("name");
        effective.GetProperty("properties").GetProperty("custom_ref").GetString().Should().Be("X-1");
    }

    // ---------------------------------------------------------------- geometry envelope

    [Theory]
    [InlineData("{\"type\":\"Feature\",\"properties\":" + ValidProperties + "}")]
    [InlineData("{\"type\":\"Feature\",\"properties\":" + ValidProperties + ",\"geometry\":null}")]
    public void MissingOrNullGeometry_IsRequired(string rawFeature)
    {
        var result = Parse(rawFeature);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, GeometryPath);
        error.Message.Should().Be("Feature.geometry is required.");
    }

    [Theory]
    [InlineData("\"x\"")]
    [InlineData("42")]
    [InlineData("[]")]
    public void NonObjectGeometry_IsInvalid(string rawGeometry)
    {
        var result = ParseFeature(ValidProperties, rawGeometry);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.SiteGeoJsonInvalid, GeometryPath);
        error.Message.Should().Be("Feature.geometry must be a GeoJSON object.");
    }

    [Theory]
    [InlineData("{\"coordinates\":[" + UnitSquareRing + "]}")]
    [InlineData("{\"type\":42,\"coordinates\":[" + UnitSquareRing + "]}")]
    [InlineData("{\"type\":\"Point\",\"coordinates\":[0,0]}")]
    [InlineData("{\"type\":\"LineString\",\"coordinates\":[[0,0],[1,1]]}")]
    [InlineData("{\"type\":\"MultiLineString\",\"coordinates\":[[[0,0],[1,1]]]}")]
    [InlineData("{\"type\":\"GeometryCollection\",\"geometries\":[]}")]
    [InlineData("{\"type\":\"polygon\",\"coordinates\":[" + UnitSquareRing + "]}")]
    [InlineData("{\"type\":\"MultiPolygon \",\"coordinates\":[[" + UnitSquareRing + "]]}")]
    public void UnsupportedOrMalformedGeometryTypes_AreRejected(string rawGeometry)
    {
        var result = ParseFeature(ValidProperties, rawGeometry);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.UnsupportedGeometryType, GeometryPath + ".type");
        error.Message.Should().Be(UnsupportedGeometryTypeMessage);
    }

    // ---------------------------------------------------------------- Polygon coordinates

    [Fact]
    public void PolygonWithoutCoordinatesMember_IsInvalid()
    {
        var result = ParseFeature(ValidProperties, "{\"type\":\"Polygon\"}");

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinatesInvalid, CoordinatesPath);
        error.Message.Should().Be("Polygon.coordinates is required and must be a non-empty array of linear rings.");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("{}")]
    [InlineData("[]")]
    public void PolygonCoordinatesThatAreNotANonEmptyArray_AreInvalid(string rawCoordinates)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", rawCoordinates));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinatesInvalid, CoordinatesPath);
        error.Message.Should().Be("Polygon.coordinates must be a non-empty array of linear rings.");
    }

    [Theory]
    [InlineData("42")]
    [InlineData("{}")]
    [InlineData("null")]
    public void RingThatIsNotAnArray_IsRingInvalid(string rawRing)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + rawRing + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.RingInvalid, CoordinatesPath + "[0]");
        error.Message.Should().Be("Each linear ring must be a JSON array of positions.");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[[0,0]]")]
    [InlineData("[[0,0],[1,0]]")]
    [InlineData("[[0,0],[1,0],[1,1]]")]
    public void RingWithFewerThanFourPositions_IsRingInvalid(string rawRing)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + rawRing + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.RingInvalid, CoordinatesPath + "[0]");
        error.Message.Should().Be("Each linear ring must contain at least four positions.");
    }

    [Fact]
    public void UnclosedRing_IsRingInvalid()
    {
        var ring = "[[0,0],[1,0],[1,1],[0,1]]";
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.RingInvalid, CoordinatesPath + "[0]");
        error.Message.Should().Be("Linear rings must be closed: the first and last positions must be identical.");
    }

    [Theory]
    [InlineData("[[0,0],[1,0],[1,1],[0.000000001,0.000000001]]")]
    [InlineData("[[0,0],[1,0],[1,1],[0,-0.000000001]]")]
    [InlineData("[[0,0],[1,0],[1,1],[0]]")]
    public void NearlyClosedOrTruncatedLastPosition_IsRejectedWithoutTolerance(string ring)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        result.IsValid.Should().BeFalse("closure is exact numeric equality; no epsilon is applied");
        result.Errors.Should().NotBeEmpty();
    }

    [Fact]
    public void ClosedRingWithExtraDimensions_IsAccepted()
    {
        var ring = "[[0,0,10],[1,0,5],[1,1,5],[0,0,20]]";

        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        result.IsValid.Should().BeTrue("optional extra position dimensions are ignored for closure");
    }

    [Fact]
    public void ClosedRingWithIdenticalIntermediatePositions_IsAccepted()
    {
        var ring = "[[0,0],[0,0],[0,0],[0,0]]";

        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        result.IsValid.Should().BeTrue("topology and intermediate-duplicate checks are deliberately deferred");
    }

    // ---------------------------------------------------------------- positions

    [Theory]
    [InlineData("42")]
    [InlineData("\"31.45\"")]
    [InlineData("[ ]")]
    [InlineData("[1]")]
    [InlineData("{}")]
    public void PositionThatIsNotALongitudeLatitudeArray_IsCoordinatesInvalid(string rawPosition)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + "[" + rawPosition + ",[1,0],[1,1],[0,0]]" + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinatesInvalid, CoordinatesPath + "[0][0]");
        error.Message.Should().Be("Each position must be an array with at least longitude and latitude.");
    }

    [Theory]
    [InlineData("[\"31.45\",30.02]", CoordinatesPath + "[0][0][0]")]
    [InlineData("[true,30.02]", CoordinatesPath + "[0][0][0]")]
    [InlineData("[31.45,\"30.02\"]", CoordinatesPath + "[0][0][1]")]
    [InlineData("[31.45,null]", CoordinatesPath + "[0][0][1]")]
    [InlineData("[31.45,{}]", CoordinatesPath + "[0][0][1]")]
    public void NonNumericOrdinates_AreCoordinatesInvalid(string rawPosition, string expectedPath)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + "[" + rawPosition + ",[1,0],[1,1],[0,0]]" + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinatesInvalid, expectedPath);
        error.Message.Should().Be("Positions must contain numeric longitude and latitude values, not strings or other JSON values.");
    }

    [Theory]
    [InlineData("[[180.0000001,0],[1,0],[1,1],[0,0]]")]
    [InlineData("[[-180.0000001,0],[1,0],[1,1],[0,0]]")]
    public void LongitudeOutsideMinus180To180_IsOutOfRange(string ring)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinateOutOfRange, CoordinatesPath + "[0][0][0]");
        error.Message.Should().Be("Longitude must be within [-180, 180].");
    }

    [Theory]
    [InlineData("[[0,90.0000001],[1,0],[1,1],[0,0]]")]
    [InlineData("[[0,-90.0000001],[1,0],[1,1],[0,0]]")]
    public void LatitudeOutsideMinus90To90_IsOutOfRange(string ring)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinateOutOfRange, CoordinatesPath + "[0][0][1]");
        error.Message.Should().Be("Latitude must be within [-90, 90].");
    }

    [Theory]
    [InlineData("[[180,90],[-180,-90],[0,0],[180,90]]")]
    [InlineData("[[-180,-90],[180,90],[0,0],[-180,-90]]")]
    public void CoordinateRangeBoundaries_AreAccepted(string ring)
    {
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        result.IsValid.Should().BeTrue("[-180, 180] and [-90, 90] are inclusive bounds");
    }

    [Fact]
    public void OverflowingOrdinate_IsRejectedByTheFinitenessCheck()
    {
        var ring = "[[1e400,0],[1,0],[1,1],[0,0]]";
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinateOutOfRange, CoordinatesPath + "[0][0][0]");
        error.Message.Should().Be("Coordinates must be finite numbers.");
    }

    [Fact]
    public void InvalidPositions_AreReportedInTraversalOrder()
    {
        var ring = "[[181,0],[1,91],[1,1],[0,0]]";
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        result.Errors.Select(error => (error.Code, error.FieldPath)).Should().Equal(
            (PipelineRequestValidationCodes.CoordinateOutOfRange, CoordinatesPath + "[0][0][0]"),
            (PipelineRequestValidationCodes.CoordinateOutOfRange, CoordinatesPath + "[0][1][1]"));
    }

    [Fact]
    public void UnreadableOrdinate_SuppressesOnlyTheClosureCheck()
    {
        var ring = "[[\"x\",0],[1,0],[1,1],[2,2]]";
        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        AssertSingleError(result, PipelineRequestValidationCodes.CoordinatesInvalid, CoordinatesPath + "[0][0][0]");
    }

    // ---------------------------------------------------------------- MultiPolygon

    [Fact]
    public void ValidMultiPolygon_IsAccepted()
    {
        var coordinates = "[" + "[" + UnitSquareRing + "]" + "," + "[[[10,10],[11,10],[11,11],[10,10]]]" + "]";

        var result = ParseFeature(ValidProperties, Geometry("MultiPolygon", coordinates));

        result.IsValid.Should().BeTrue();
        result.EffectiveRequest.Should().NotBeNull();
    }

    [Fact]
    public void MultiPolygonWithoutCoordinatesMember_IsInvalid()
    {
        var result = ParseFeature(ValidProperties, "{\"type\":\"MultiPolygon\"}");

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinatesInvalid, CoordinatesPath);
        error.Message.Should().Be("MultiPolygon.coordinates is required and must be a non-empty array of polygons.");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("[]")]
    public void MultiPolygonCoordinatesThatAreNotANonEmptyArray_AreInvalid(string rawCoordinates)
    {
        var result = ParseFeature(ValidProperties, Geometry("MultiPolygon", rawCoordinates));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinatesInvalid, CoordinatesPath);
        error.Message.Should().Be("MultiPolygon.coordinates must be a non-empty array of polygons.");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("42")]
    [InlineData("{}")]
    public void MultiPolygonMemberThatIsNotANonEmptyArray_IsInvalid(string rawPolygon)
    {
        var result = ParseFeature(ValidProperties, Geometry("MultiPolygon", "[" + rawPolygon + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.CoordinatesInvalid, CoordinatesPath + "[0]");
        error.Message.Should().Be("Each MultiPolygon member must be a non-empty array of linear rings.");
    }

    [Fact]
    public void MultiPolygonRingErrors_UseFullyIndexedPaths()
    {
        var firstPolygon = "[" + UnitSquareRing + "]";
        var secondPolygon = "[[[10,10],[11,10],[11,11],[10,11]]]";
        var result = ParseFeature(ValidProperties, Geometry("MultiPolygon", "[" + firstPolygon + "," + secondPolygon + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.RingInvalid, CoordinatesPath + "[1][0]");
        error.Message.Should().Be("Linear rings must be closed: the first and last positions must be identical.");
    }

    // ---------------------------------------------------------------- CRS policy

    [Theory]
    [InlineData("\"EPSG:4326\"")]
    [InlineData("{\"type\":\"name\",\"properties\":{\"name\":\"EPSG:32636\"}}")]
    public void FeatureLevelCrs_IsRejectedExactlyOnce(string rawCrs)
    {
        var feature = "{\"type\":\"Feature\",\"crs\":" + rawCrs + ",\"properties\":" + ValidProperties
            + ",\"geometry\":" + UnitSquarePolygon + "}";

        var result = Parse(feature);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.UnsupportedCrs, SiteGeoJsonPath + ".crs");
        error.Message.Should().Be(UnsupportedCrsMessage);
    }

    [Fact]
    public void FeatureCollectionLevelCrs_IsRejected()
    {
        var collection = "{\"type\":\"FeatureCollection\",\"crs\":{\"type\":\"name\",\"properties\":{\"name\":\"EPSG:32636\"}},"
            + "\"features\":[" + Feature(ValidProperties, UnitSquarePolygon) + "]}";

        var result = Parse(collection);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.UnsupportedCrs, SiteGeoJsonPath + ".crs");
        error.Message.Should().Be(UnsupportedCrsMessage);
    }

    [Fact]
    public void FeatureCollectionMemberCrs_IsRejectedAtTheNestedFeaturePath()
    {
        var nestedFeature = "{\"type\":\"Feature\",\"crs\":\"urn:ogc:def:crs:OGC:1.3:CRS84\",\"properties\":"
            + ValidProperties + ",\"geometry\":" + UnitSquarePolygon + "}";

        var result = Parse(FeatureCollection("[" + nestedFeature + "]"));

        var error = AssertSingleError(result, PipelineRequestValidationCodes.UnsupportedCrs, SiteGeoJsonPath + ".features[0].crs");
        error.Message.Should().Be(UnsupportedCrsMessage);
    }

    [Fact]
    public void GeometryLevelCrs_IsRejected()
    {
        var geometry = "{\"type\":\"Polygon\",\"crs\":{\"type\":\"name\"},\"coordinates\":[" + UnitSquareRing + "]}";
        var result = ParseFeature(ValidProperties, geometry);

        var error = AssertSingleError(result, PipelineRequestValidationCodes.UnsupportedCrs, GeometryPath + ".crs");
        error.Message.Should().Be(UnsupportedCrsMessage);
    }

    [Fact]
    public void FeatureAndGeometryCrs_ProduceTwoErrorsInTraversalOrder()
    {
        var feature = "{\"type\":\"Feature\",\"crs\":\"EPSG:4326\",\"properties\":" + ValidProperties
            + ",\"geometry\":{\"type\":\"Polygon\",\"crs\":{\"type\":\"name\"},\"coordinates\":[" + UnitSquareRing + "]}}";

        var result = Parse(feature);

        result.Errors.Select(error => (error.Code, error.FieldPath)).Should().Equal(
            (PipelineRequestValidationCodes.UnsupportedCrs, SiteGeoJsonPath + ".crs"),
            (PipelineRequestValidationCodes.UnsupportedCrs, GeometryPath + ".crs"));
    }

    // ---------------------------------------------------------------- coordinate position cap

    [Fact]
    public void CoordinatePositionsUpToTheMaximum_AreAccepted()
    {
        var ring = RepeatedPositionRing(PipelineRequestLimits.MaxCoordinatePositions);

        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        result.IsValid.Should().BeTrue(
            $"{PipelineRequestLimits.MaxCoordinatePositions} positioned pairs are the operational maximum, not an error");
        result.EffectiveRequest!.SiteGeoJson
            .GetProperty("geometry").GetProperty("coordinates")[0].GetArrayLength()
            .Should().Be(PipelineRequestLimits.MaxCoordinatePositions);
    }

    [Fact]
    public void MoreThanTheMaximumCoordinatePositions_IsTooComplex_AndStopsTraversal()
    {
        var ring = RepeatedPositionRing(PipelineRequestLimits.MaxCoordinatePositions + 1);

        var result = ParseFeature(ValidProperties, Geometry("Polygon", "[" + ring + "]"));

        AssertSingleError(result, PipelineRequestValidationCodes.TooComplex, CoordinatesPath);
        result.Errors[0].Message.Should().Be(
            $"Geometry exceeds the Backend operational limit of {PipelineRequestLimits.MaxCoordinatePositions} coordinate positions.");
    }

    [Fact]
    public void CoordinateBudget_IsSharedAcrossAllMultiPolygonRings_AndStopsTraversal()
    {
        var fullRing = RepeatedPositionRing(100_001);
        var unclosedRing = "[[0,0],[1,0],[1,1],[9,9]]";
        var coordinates = "[" + "[" + fullRing + "]" + "," + "[" + fullRing + "]" + "," + "[" + unclosedRing + "]" + "]";

        var result = ParseFeature(ValidProperties, Geometry("MultiPolygon", coordinates));

        AssertSingleError(result, PipelineRequestValidationCodes.TooComplex, CoordinatesPath);
        result.Errors.Should().ContainSingle(
            "traversal stops as soon as the budget is exceeded, so the later unclosed ring is never validated");
    }

    // ---------------------------------------------------------------- helpers

    private static PipelineRequestParseResult Parse(string rawSiteGeoJson)
        => PipelineRequestJson.Parse("{ \"site_geojson\": " + rawSiteGeoJson + " }", UtcNow);

    private static PipelineRequestParseResult ParseRaw(string rawRequest)
        => PipelineRequestJson.Parse(rawRequest, UtcNow);

    private static PipelineRequestParseResult ParseFeature(string properties, string geometry)
        => Parse(Feature(properties, geometry));

    private static string Feature(string properties, string geometry)
        => "{\"type\":\"Feature\",\"properties\":" + properties + ",\"geometry\":" + geometry + "}";

    private static string FeatureCollection(string features)
        => "{\"type\":\"FeatureCollection\",\"features\":" + features + "}";

    private static string Geometry(string type, string coordinates)
        => "{\"type\":\"" + type + "\",\"coordinates\":" + coordinates + "}";

    private static string PropertiesWith(string propertyName, string rawValue)
    {
        string ValueFor(string name) => name == propertyName ? rawValue : "\"x\"";

        return "{\"site_id\":" + ValueFor("site_id") + ",\"site_name\":" + ValueFor("site_name")
            + ",\"governorate\":" + ValueFor("governorate") + ",\"district\":" + ValueFor("district") + "}";
    }

    private static string RepeatedPositionRing(int positionCount)
    {
        var builder = new StringBuilder(positionCount * 6 + 2);
        builder.Append('[');

        for (var index = 0; index < positionCount; index++)
        {
            if (index > 0)
            {
                builder.Append(',');
            }

            builder.Append("[0,0]");
        }

        builder.Append(']');
        return builder.ToString();
    }

    private static PipelineRequestValidationError AssertSingleError(
        PipelineRequestParseResult result,
        string code,
        string path)
    {
        result.IsValid.Should().BeFalse();
        result.SubmittedRequest.Should().NotBeNull("the JSON parsed; only the contract shape is invalid");
        result.EffectiveRequest.Should().BeNull();
        result.Errors.Should().ContainSingle();
        result.Errors[0].Code.Should().Be(code);
        result.Errors[0].FieldPath.Should().Be(path);
        return result.Errors[0];
    }
}
