using System.Text;
using FluentAssertions;
using Urbanova.Domain.ValueObjects;
using Urbanova.Infrastructure.FileProcessing;

namespace Urbanova.UnitTests;

/// <summary>
/// Module 3 Unit Tests: IP FR 005 (Coordinate Systems & Spatial Validity),
/// IP FR 006 (Missing/Invalid Spatial Information), BR 01, BR 03.
/// </summary>
public sealed class Module3SpatialValidationTests
{
    private readonly GeoJsonFileProcessor _processor = new();

    private static Stream Bytes(string s) => new MemoryStream(Encoding.UTF8.GetBytes(s));

    [Theory]
    [InlineData("EPSG:4326")]
    [InlineData("urn:ogc:def:crs:OGC:1.3:CRS84")]
    [InlineData("urn:ogc:def:crs:OGC::CRS84")]
    [InlineData("urn:ogc:def:crs:EPSG::4326")]
    [InlineData("OGC:CRS84")]
    [InlineData("WGS84")]
    [InlineData("http://www.opengis.net/def/crs/OGC/1.3/CRS84")]
    public async Task ValidateAsync_SupportedWgs84CrsVariants_PassValidation(string crsName)
    {
        var json = $$"""
            {
              "type": "FeatureCollection",
              "crs": { "type": "name", "properties": { "name": "{{crsName}}" } },
              "features": [
                {
                  "type": "Feature",
                  "properties": {},
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[13.0, 52.0], [14.0, 52.0], [14.0, 53.0], [13.0, 52.0]]]
                  }
                }
              ]
            }
            """;

        var result = await _processor.ValidateAsync(Bytes(json), "test.geojson");
        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ValidateAsync_UnsupportedCrsName_FailsWithDescriptiveError()
    {
        const string json = """
            {
              "type": "FeatureCollection",
              "crs": { "type": "name", "properties": { "name": "UNKNOWN:9999" } },
              "features": [
                {
                  "type": "Feature",
                  "properties": {},
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[13.0, 52.0], [14.0, 52.0], [14.0, 53.0], [13.0, 52.0]]]
                  }
                }
              ]
            }
            """;

        var result = await _processor.ValidateAsync(Bytes(json), "test.geojson");
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Contains("unsupported or invalid CRS 'UNKNOWN:9999'"));
    }

    [Fact]
    public async Task ExtractGeometryAsync_UnsupportedCrsName_ReturnsFailResult()
    {
        const string json = """
            {
              "type": "FeatureCollection",
              "crs": { "type": "name", "properties": { "name": "INVALID_CRS" } },
              "features": [
                {
                  "type": "Feature",
                  "properties": {},
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[13.0, 52.0], [14.0, 52.0], [14.0, 53.0], [13.0, 52.0]]]
                  }
                }
              ]
            }
            """;

        var extraction = await _processor.ExtractGeometryAsync(Bytes(json), "test.geojson");
        extraction.Success.Should().BeFalse();
        extraction.Errors.Should().Contain(e => e.Contains("Unsupported or invalid CRS 'INVALID_CRS'"));
    }

    [Theory]
    [InlineData(200.0, 52.0, "longitude 200")]
    [InlineData(-195.0, 52.0, "longitude -195")]
    [InlineData(13.0, 95.0, "latitude 95")]
    [InlineData(13.0, -95.0, "latitude -95")]
    public async Task ValidateAsync_InvalidGeographicCoordinates_FailsWithRangeError(double lon, double lat, string expectedFragment)
    {
        var json = $$"""
            {
              "type": "Feature",
              "properties": {},
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[0.0, 0.0], [{{lon}}, {{lat}}], [1.0, 1.0], [0.0, 0.0]]]
              }
            }
            """;

        var result = await _processor.ValidateAsync(Bytes(json), "test.geojson");
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Contains(expectedFragment));
    }

    [Fact]
    public async Task ValidateAsync_ProjectedCoordinatesWithoutCrs_FlagsAmbiguousCrs()
    {
        // 500000, 4200000 are UTM coordinates in meters, but provided without CRS definition
        const string json = """
            {
              "type": "Feature",
              "properties": {},
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[500000, 4200000], [500100, 4200000], [500100, 4200100], [500000, 4200000]]]
              }
            }
            """;

        var result = await _processor.ValidateAsync(Bytes(json), "projected.geojson");
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.Contains("outside valid geographic range") && e.Contains("projected coordinates"));
    }

    [Fact]
    public async Task ValidateAsync_MissingOptionalProperties_PassesSuccessfully()
    {
        // A GeoJSON feature without properties or with null properties
        const string json = """
            {
              "type": "FeatureCollection",
              "features": [
                {
                  "type": "Feature",
                  "geometry": {
                    "type": "Polygon",
                    "coordinates": [[[13.0, 52.0], [14.0, 52.0], [14.0, 53.0], [13.0, 52.0]]]
                  }
                }
              ]
            }
            """;

        var result = await _processor.ValidateAsync(Bytes(json), "site.geojson");
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task ExtractGeometryAsync_InvalidCoordinates_FailsExtraction()
    {
        const string json = """
            {
              "type": "Feature",
              "properties": {},
              "geometry": {
                "type": "Polygon",
                "coordinates": [[[0.0, 0.0], [250.0, 50.0], [1.0, 1.0], [0.0, 0.0]]]
              }
            }
            """;

        var extraction = await _processor.ExtractGeometryAsync(Bytes(json), "test.geojson");
        extraction.Success.Should().BeFalse();
        extraction.Errors.Should().Contain(e => e.Contains("longitude 250 is outside valid geographic range"));
    }
}
