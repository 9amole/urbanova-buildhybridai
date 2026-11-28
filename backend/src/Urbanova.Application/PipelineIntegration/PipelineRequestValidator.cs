using System.Globalization;
using System.Text.Json;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Strict semantic validation and default materialization for the submitted scientific analysis
/// request (BACKEND_API_SPEC.md §1). JSON syntax and structural strictness (duplicate members,
/// unknown root members, non-finite number literals, operational limits) live in the
/// Infrastructure parser (<c>PipelineRequestJson</c>); this validator works on the already
/// captured request model and reports findings instead of throwing.
/// <para>
/// Null semantics are field-specific and explicit: <c>site_geojson</c> is required (absent and
/// explicit null are both invalid), while <c>grid_resolution_m</c>, <c>analysis_year</c>,
/// <c>analysis_month</c> and <c>clip_to_boundary</c> are defaulted exactly when absent or
/// explicitly null. <c>data_confidence_override</c> is reserved and null-only until
/// authorization semantics are approved; every non-null value is rejected.
/// </para>
/// <para>
/// GeoJSON validation is structural only: WGS84 longitude/latitude ranges, Polygon/MultiPolygon
/// nesting, minimum ring length, exact ring closure and the operational coordinate-position
/// cap. It deliberately does not check topology, self-intersection, winding order, duplicate
/// intermediate positions, site area or scientific suitability: those need a geospatial library
/// or AI/Data confirmation and remain deferred.
/// </para>
/// <para>
/// Errors are ordered deterministically: root fields in contract order
/// (<c>site_geojson</c>, <c>grid_resolution_m</c>, <c>analysis_year</c>, <c>analysis_month</c>,
/// <c>clip_to_boundary</c>, <c>data_confidence_override</c>); inside <c>site_geojson</c>:
/// top-level type, feature count, feature/properties, geometry type, then coordinate traversal
/// order. Messages never contain raw values, geometry or parser internals.
/// </para>
/// <para>
/// Scalar ranges are the approved AI/Data contract ranges: <c>grid_resolution_m</c> 10-1000
/// metres inclusive and <c>analysis_year</c> 2013-2030 inclusive. Activity months remain 1-12.
/// </para>
/// <para>
/// No dependency-injection registration, no persistence, no job creation, no invocation: this
/// class is pure validation.
/// </para>
/// </summary>
public sealed class PipelineRequestValidator : IPipelineRequestValidator
{
    private const string SiteGeoJsonPath = "$.site_geojson";
    private const string GridResolutionPath = "$.grid_resolution_m";
    private const string AnalysisYearPath = "$.analysis_year";
    private const string AnalysisMonthPath = "$.analysis_month";
    private const string ClipToBoundaryPath = "$.clip_to_boundary";
    private const string DataConfidenceOverridePath = "$.data_confidence_override";

    private const string SiteGeoJsonTypeMessage =
        "site_geojson.type must be the exact string \"Feature\" or \"FeatureCollection\".";

    private const string UnsupportedGeometryTypeMessage =
        "Geometry type must be the exact string \"Polygon\" or \"MultiPolygon\".";

    private const string UnsupportedCrsMessage =
        "Explicit CRS metadata is not supported; coordinates must use WGS84 longitude/latitude.";

    public PipelineRequestValidationResult Validate(PipelineAnalysisRequest request, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<PipelineRequestValidationError>();

        ValidateSiteGeoJson(request.SiteGeoJson, errors);
        var gridResolutionM = ValidateGridResolutionM(request.GridResolutionM, errors);
        var analysisYear = ValidateAnalysisYear(request.AnalysisYear, errors);
        var analysisMonth = ValidateAnalysisMonth(request.AnalysisMonth, errors);
        var clipToBoundary = ValidateClipToBoundary(request.ClipToBoundary, errors);
        ValidateDataConfidenceOverride(request.DataConfidenceOverride, errors);

        if (errors.Count > 0)
        {
            return new PipelineRequestValidationResult(errors, effectiveRequest: null);
        }

        // One UTC instant supplies both clock-derived defaults; the clock is never read twice and
        // server-local time is never used. The instant itself is not stored in the result.
        var utc = utcNow.ToUniversalTime();

        var effectiveRequest = new PipelineAnalysisEffectiveRequest
        {
            // The captured element was already cloned by the parser, so it is independent of the
            // temporary JsonDocument and is reused instead of being cloned again.
            SiteGeoJson = request.SiteGeoJson,
            GridResolutionM = gridResolutionM ?? 30d,
            AnalysisYear = analysisYear ?? utc.Year,
            AnalysisMonth = analysisMonth ?? utc.Month,
            ClipToBoundary = clipToBoundary ?? false,
            DataConfidenceOverride = null,
        };

        return new PipelineRequestValidationResult(errors, effectiveRequest);
    }

    // ---------------------------------------------------------------- site_geojson

    private static void ValidateSiteGeoJson(JsonElement siteGeoJson, List<PipelineRequestValidationError> errors)
    {
        if (siteGeoJson.ValueKind == JsonValueKind.Undefined)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonRequired,
                SiteGeoJsonPath,
                "site_geojson is required."));
            return;
        }

        if (siteGeoJson.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                SiteGeoJsonPath,
                "site_geojson must be a GeoJSON object (Feature or single-Feature FeatureCollection)."));
            return;
        }

        if (!siteGeoJson.TryGetProperty("type", out var typeElement)
            || typeElement.ValueKind != JsonValueKind.String)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                SiteGeoJsonPath + ".type",
                SiteGeoJsonTypeMessage));
            return;
        }

        switch (typeElement.GetString())
        {
            case "Feature":
                // ValidateFeature checks the Feature object's own crs member; a separate check
                // here would report the same object twice.
                ValidateFeature(siteGeoJson, SiteGeoJsonPath, errors);
                break;

            case "FeatureCollection":
                ValidateGeoJsonCrs(siteGeoJson, SiteGeoJsonPath, errors);
                ValidateSingleFeatureCollection(siteGeoJson, SiteGeoJsonPath, errors);
                break;

            default:
                errors.Add(new(
                    PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                    SiteGeoJsonPath + ".type",
                    SiteGeoJsonTypeMessage));
                break;
        }
    }

    /// <summary>
    /// A FeatureCollection is accepted only with exactly one Feature. Merging or selecting among
    /// multiple Features is not approved by the contract, so this is rejected instead of guessed.
    /// </summary>
    private static void ValidateSingleFeatureCollection(
        JsonElement featureCollection,
        string path,
        List<PipelineRequestValidationError> errors)
    {
        if (!featureCollection.TryGetProperty("features", out var features)
            || features.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                path + ".features",
                "FeatureCollection.features must be a JSON array containing exactly one Feature."));
            return;
        }

        if (features.GetArrayLength() == 0)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.FeatureCollectionEmpty,
                path + ".features",
                "FeatureCollection must contain exactly one Feature; none were provided."));
            return;
        }

        if (features.GetArrayLength() > 1)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.FeatureCollectionMultipleUnsupported,
                path + ".features",
                "FeatureCollection must contain exactly one Feature; multiple Features are not supported."));
            return;
        }

        ValidateFeature(features[0], path + ".features[0]", errors);
    }

    private static void ValidateFeature(JsonElement feature, string path, List<PipelineRequestValidationError> errors)
    {
        if (feature.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                path,
                "Each site_geojson Feature must be a GeoJSON object."));
            return;
        }

        ValidateGeoJsonCrs(feature, path, errors);

        if (!feature.TryGetProperty("type", out var typeElement)
            || typeElement.ValueKind != JsonValueKind.String
            || typeElement.GetString() != "Feature")
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                path + ".type",
                "Feature.type must be the exact string \"Feature\"."));
        }

        ValidateFeatureProperties(feature, path, errors);
        ValidateFeatureGeometry(feature, path, errors);
    }

    private static void ValidateFeatureProperties(
        JsonElement feature,
        string path,
        List<PipelineRequestValidationError> errors)
    {
        var propertiesPath = path + ".properties";

        if (!feature.TryGetProperty("properties", out var properties)
            || properties.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                propertiesPath,
                "Feature.properties must be a JSON object."));
            return;
        }

        ValidateRequiredSiteProperty(properties, "site_id", PipelineRequestLimits.MaxSiteIdLength, propertiesPath, errors);
        ValidateRequiredSiteProperty(properties, "site_name", PipelineRequestLimits.MaxSiteNameLength, propertiesPath, errors);
        ValidateRequiredSiteProperty(properties, "governorate", PipelineRequestLimits.MaxGovernorateLength, propertiesPath, errors);
        ValidateRequiredSiteProperty(properties, "district", PipelineRequestLimits.MaxDistrictLength, propertiesPath, errors);
    }

    private static void ValidateRequiredSiteProperty(
        JsonElement properties,
        string name,
        int maxLength,
        string propertiesPath,
        List<PipelineRequestValidationError> errors)
    {
        var propertyPath = propertiesPath + "." + name;

        if (!properties.TryGetProperty(name, out var value))
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SitePropertyMissing,
                propertyPath,
                "Required site property is missing."));
            return;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SitePropertyInvalid,
                propertyPath,
                "Site property must be a non-empty JSON string."));
            return;
        }

        var text = value.GetString();

        if (string.IsNullOrWhiteSpace(text))
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SitePropertyInvalid,
                propertyPath,
                "Site property must be a non-empty JSON string."));
            return;
        }

        if (text.Length > maxLength)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SitePropertyInvalid,
                propertyPath,
                $"Site property exceeds the Backend operational limit of {maxLength} characters."));
        }
    }

    // ---------------------------------------------------------------- geometry

    private static void ValidateFeatureGeometry(
        JsonElement feature,
        string path,
        List<PipelineRequestValidationError> errors)
    {
        var geometryPath = path + ".geometry";

        if (!feature.TryGetProperty("geometry", out var geometry) || geometry.ValueKind == JsonValueKind.Null)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                geometryPath,
                "Feature.geometry is required."));
            return;
        }

        if (geometry.ValueKind != JsonValueKind.Object)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.SiteGeoJsonInvalid,
                geometryPath,
                "Feature.geometry must be a GeoJSON object."));
            return;
        }

        ValidateGeoJsonCrs(geometry, geometryPath, errors);

        if (!geometry.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.UnsupportedGeometryType,
                geometryPath + ".type",
                UnsupportedGeometryTypeMessage));
            return;
        }

        var budget = new CoordinateBudget();

        switch (typeElement.GetString())
        {
            case "Polygon":
                ValidatePolygonCoordinates(geometry, geometryPath, budget, errors);
                break;

            case "MultiPolygon":
                ValidateMultiPolygonCoordinates(geometry, geometryPath, budget, errors);
                break;

            default:
                errors.Add(new(
                    PipelineRequestValidationCodes.UnsupportedGeometryType,
                    geometryPath + ".type",
                    UnsupportedGeometryTypeMessage));
                return;
        }

        if (budget.Exceeded)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.TooComplex,
                geometryPath + ".coordinates",
                $"Geometry exceeds the Backend operational limit of {PipelineRequestLimits.MaxCoordinatePositions} coordinate positions."));
        }
    }

    private static void ValidatePolygonCoordinates(
        JsonElement geometry,
        string geometryPath,
        CoordinateBudget budget,
        List<PipelineRequestValidationError> errors)
    {
        var coordinatesPath = geometryPath + ".coordinates";

        if (!geometry.TryGetProperty("coordinates", out var coordinates))
        {
            errors.Add(new(
                PipelineRequestValidationCodes.CoordinatesInvalid,
                coordinatesPath,
                "Polygon.coordinates is required and must be a non-empty array of linear rings."));
            return;
        }

        if (coordinates.ValueKind != JsonValueKind.Array || coordinates.GetArrayLength() == 0)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.CoordinatesInvalid,
                coordinatesPath,
                "Polygon.coordinates must be a non-empty array of linear rings."));
            return;
        }

        // Enumeration (never the JsonElement array indexer, whose cost grows with the index) keeps
        // traversal of very large coordinate arrays linear.
        var ringIndex = 0;
        foreach (var ring in coordinates.EnumerateArray())
        {
            if (budget.Exceeded)
            {
                return;
            }

            ValidateLinearRing(ring, $"{coordinatesPath}[{ringIndex}]", budget, errors);
            ringIndex++;
        }
    }

    private static void ValidateMultiPolygonCoordinates(
        JsonElement geometry,
        string geometryPath,
        CoordinateBudget budget,
        List<PipelineRequestValidationError> errors)
    {
        var coordinatesPath = geometryPath + ".coordinates";

        if (!geometry.TryGetProperty("coordinates", out var coordinates))
        {
            errors.Add(new(
                PipelineRequestValidationCodes.CoordinatesInvalid,
                coordinatesPath,
                "MultiPolygon.coordinates is required and must be a non-empty array of polygons."));
            return;
        }

        if (coordinates.ValueKind != JsonValueKind.Array || coordinates.GetArrayLength() == 0)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.CoordinatesInvalid,
                coordinatesPath,
                "MultiPolygon.coordinates must be a non-empty array of polygons."));
            return;
        }

        var polygonIndex = 0;
        foreach (var polygon in coordinates.EnumerateArray())
        {
            if (budget.Exceeded)
            {
                return;
            }

            var polygonPath = $"{coordinatesPath}[{polygonIndex}]";
            polygonIndex++;

            if (polygon.ValueKind != JsonValueKind.Array || polygon.GetArrayLength() == 0)
            {
                errors.Add(new(
                    PipelineRequestValidationCodes.CoordinatesInvalid,
                    polygonPath,
                    "Each MultiPolygon member must be a non-empty array of linear rings."));
                continue;
            }

            var ringIndex = 0;
            foreach (var ring in polygon.EnumerateArray())
            {
                if (budget.Exceeded)
                {
                    return;
                }

                ValidateLinearRing(ring, $"{polygonPath}[{ringIndex}]", budget, errors);
                ringIndex++;
            }
        }
    }

    /// <summary>
    /// Validates one linear ring: at least four positions, every position a numeric
    /// [longitude, latitude] pair within WGS84 range, and exact closure (first equals last after
    /// JSON number parsing, compared numerically with no tolerance and ignoring optional extra
    /// dimensions). No topology, winding or intermediate-duplicate checks are performed.
    /// </summary>
    private static void ValidateLinearRing(
        JsonElement ring,
        string path,
        CoordinateBudget budget,
        List<PipelineRequestValidationError> errors)
    {
        if (ring.ValueKind != JsonValueKind.Array)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.RingInvalid,
                path,
                "Each linear ring must be a JSON array of positions."));
            return;
        }

        var positionCount = ring.GetArrayLength();

        if (positionCount < 4)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.RingInvalid,
                path,
                "Each linear ring must contain at least four positions."));
            return;
        }

        var firstLongitude = 0d;
        var firstLatitude = 0d;
        var lastLongitude = 0d;
        var lastLatitude = 0d;
        var closedCheckPossible = true;
        var positionIndex = 0;

        foreach (var position in ring.EnumerateArray())
        {
            if (budget.Exceeded)
            {
                return;
            }

            budget.Count();

            if (budget.Exceeded)
            {
                return;
            }

            var positionPath = $"{path}[{positionIndex}]";
            var isFirstPosition = positionIndex == 0;
            var isLastPosition = positionIndex == positionCount - 1;
            positionIndex++;

            if (position.ValueKind != JsonValueKind.Array)
            {
                errors.Add(new(
                    PipelineRequestValidationCodes.CoordinatesInvalid,
                    positionPath,
                    "Each position must be an array with at least longitude and latitude."));
                closedCheckPossible = false;
                continue;
            }

            using var ordinates = position.EnumerateArray();

            if (!ordinates.MoveNext())
            {
                errors.Add(new(
                    PipelineRequestValidationCodes.CoordinatesInvalid,
                    positionPath,
                    "Each position must be an array with at least longitude and latitude."));
                closedCheckPossible = false;
                continue;
            }

            var longitudeElement = ordinates.Current;

            if (!ordinates.MoveNext())
            {
                errors.Add(new(
                    PipelineRequestValidationCodes.CoordinatesInvalid,
                    positionPath,
                    "Each position must be an array with at least longitude and latitude."));
                closedCheckPossible = false;
                continue;
            }

            var latitudeElement = ordinates.Current;

            if (!TryReadLongitude(longitudeElement, positionPath + "[0]", out var longitude, errors)
                || !TryReadLatitude(latitudeElement, positionPath + "[1]", out var latitude, errors))
            {
                closedCheckPossible = false;
                continue;
            }

            if (isFirstPosition)
            {
                firstLongitude = longitude;
                firstLatitude = latitude;
            }

            if (isLastPosition)
            {
                lastLongitude = longitude;
                lastLatitude = latitude;
            }
        }

        if (closedCheckPossible && (firstLongitude != lastLongitude || firstLatitude != lastLatitude))
        {
            errors.Add(new(
                PipelineRequestValidationCodes.RingInvalid,
                path,
                "Linear rings must be closed: the first and last positions must be identical."));
        }
    }

    private static bool TryReadLongitude(
        JsonElement element,
        string path,
        out double longitude,
        List<PipelineRequestValidationError> errors)
    {
        if (!TryReadFiniteOrdinate(element, path, out longitude, errors))
        {
            return false;
        }

        if (longitude < -180d || longitude > 180d)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.CoordinateOutOfRange,
                path,
                "Longitude must be within [-180, 180]."));
            return false;
        }

        return true;
    }

    private static bool TryReadLatitude(
        JsonElement element,
        string path,
        out double latitude,
        List<PipelineRequestValidationError> errors)
    {
        if (!TryReadFiniteOrdinate(element, path, out latitude, errors))
        {
            return false;
        }

        if (latitude < -90d || latitude > 90d)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.CoordinateOutOfRange,
                path,
                "Latitude must be within [-90, 90]."));
            return false;
        }

        return true;
    }

    private static bool TryReadFiniteOrdinate(
        JsonElement element,
        string path,
        out double value,
        List<PipelineRequestValidationError> errors)
    {
        value = 0d;

        if (element.ValueKind != JsonValueKind.Number)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.CoordinatesInvalid,
                path,
                "Positions must contain numeric longitude and latitude values, not strings or other JSON values."));
            return false;
        }

        if (!element.TryGetDouble(out value) || !double.IsFinite(value))
        {
            errors.Add(new(
                PipelineRequestValidationCodes.CoordinateOutOfRange,
                path,
                "Coordinates must be finite numbers."));
            return false;
        }

        return true;
    }

    /// <summary>
    /// Explicit CRS metadata of any shape is rejected: no explicit WGS84/EPSG:4326 JSON shape is
    /// established by the approved contract, so the conservative policy is "omit crs or fail".
    /// </summary>
    private static void ValidateGeoJsonCrs(JsonElement geoJsonObject, string path, List<PipelineRequestValidationError> errors)
    {
        if (geoJsonObject.TryGetProperty("crs", out _))
        {
            errors.Add(new(
                PipelineRequestValidationCodes.UnsupportedCrs,
                path + ".crs",
                UnsupportedCrsMessage));
        }
    }

    // ---------------------------------------------------------------- root scalar fields

    private static double? ValidateGridResolutionM(
        JsonElement gridResolutionM,
        List<PipelineRequestValidationError> errors)
    {
        if (IsAbsentOrNull(gridResolutionM))
        {
            return null;
        }

        if (gridResolutionM.ValueKind != JsonValueKind.Number)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.FieldTypeInvalid,
                GridResolutionPath,
                "grid_resolution_m must be a JSON number."));
            return null;
        }

        // Approved AI/Data range: 10-1000 m inclusive. This is deliberately tighter than the
        // Python config's permissive "greater than zero" check and matches the integration
        // handoff. Overflow and non-finite literals fail the finiteness check.
        if (!gridResolutionM.TryGetDouble(out var value)
            || !double.IsFinite(value)
            || value < PipelineRequestLimits.MinGridResolutionM
            || value > PipelineRequestLimits.MaxGridResolutionM)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.GridResolutionInvalid,
                GridResolutionPath,
                $"grid_resolution_m must be a finite number between {PipelineRequestLimits.MinGridResolutionM} and {PipelineRequestLimits.MaxGridResolutionM} (inclusive)."));
            return null;
        }

        return value;
    }

    private static int? ValidateAnalysisYear(JsonElement analysisYear, List<PipelineRequestValidationError> errors)
    {
        if (IsAbsentOrNull(analysisYear))
        {
            return null;
        }

        if (analysisYear.ValueKind != JsonValueKind.Number)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.FieldTypeInvalid,
                AnalysisYearPath,
                "analysis_year must be a JSON number."));
            return null;
        }

        // Approved AI/Data range: 2013-2030 inclusive, matching the Python runner schema and the
        // integration handoff. The default (current UTC year) is not clamped here; see
        // backend/docs/AI_PIPELINE_OPEN_QUESTIONS.md.
        if (!TryGetPlainInt32(analysisYear, out var year)
            || year < PipelineRequestLimits.MinAnalysisYear
            || year > PipelineRequestLimits.MaxAnalysisYear)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.AnalysisYearInvalid,
                AnalysisYearPath,
                $"analysis_year must be an integer between {PipelineRequestLimits.MinAnalysisYear} and {PipelineRequestLimits.MaxAnalysisYear} (inclusive)."));
            return null;
        }

        return year;
    }

    private static int? ValidateAnalysisMonth(JsonElement analysisMonth, List<PipelineRequestValidationError> errors)
    {
        if (IsAbsentOrNull(analysisMonth))
        {
            return null;
        }

        if (analysisMonth.ValueKind != JsonValueKind.Number)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.FieldTypeInvalid,
                AnalysisMonthPath,
                "analysis_month must be a JSON number."));
            return null;
        }

        if (!TryGetPlainInt32(analysisMonth, out var month) || month < 1 || month > 12)
        {
            errors.Add(new(
                PipelineRequestValidationCodes.AnalysisMonthInvalid,
                AnalysisMonthPath,
                "analysis_month must be an integer between 1 and 12 (inclusive)."));
            return null;
        }

        return month;
    }

    private static bool? ValidateClipToBoundary(
        JsonElement clipToBoundary,
        List<PipelineRequestValidationError> errors)
    {
        if (IsAbsentOrNull(clipToBoundary))
        {
            return null;
        }

        if (clipToBoundary.ValueKind == JsonValueKind.True)
        {
            return true;
        }

        if (clipToBoundary.ValueKind == JsonValueKind.False)
        {
            return false;
        }

        errors.Add(new(
            PipelineRequestValidationCodes.ClipToBoundaryInvalid,
            ClipToBoundaryPath,
            "clip_to_boundary must be a JSON boolean (true or false)."));
        return null;
    }

    private static void ValidateDataConfidenceOverride(
        JsonElement dataConfidenceOverride,
        List<PipelineRequestValidationError> errors)
    {
        if (IsAbsentOrNull(dataConfidenceOverride))
        {
            return;
        }

        errors.Add(new(
            PipelineRequestValidationCodes.ConfidenceOverrideForbidden,
            DataConfidenceOverridePath,
            "data_confidence_override is not permitted yet."));
    }

    // ---------------------------------------------------------------- helpers

    private static bool IsAbsentOrNull(JsonElement element)
        => element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null;

    /// <summary>
    /// Conservative integer policy: only plain integer JSON literals are accepted, so decimal or
    /// exponent notations (for example <c>2026.0</c> or <c>2.026e3</c>) are rejected even when
    /// the mathematical value is integral. Overflowing literals are rejected too.
    /// </summary>
    private static bool TryGetPlainInt32(JsonElement element, out int value)
    {
        value = 0;

        var rawText = element.GetRawText();

        if (rawText.Length == 0)
        {
            return false;
        }

        var digitStart = rawText[0] == '-' ? 1 : 0;

        if (digitStart == rawText.Length)
        {
            return false;
        }

        for (var index = digitStart; index < rawText.Length; index++)
        {
            if (rawText[index] is < '0' or > '9')
            {
                return false;
            }
        }

        return int.TryParse(
            rawText,
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out value);
    }

    /// <summary>
    /// Request-scoped positional budget. Traversal stops as soon as the operational limit is
    /// exceeded, so no further coordinate arrays are validated or allocated.
    /// </summary>
    private sealed class CoordinateBudget
    {
        private int _positions;

        public bool Exceeded { get; private set; }

        public void Count()
        {
            if (Exceeded)
            {
                return;
            }

            _positions++;

            if (_positions > PipelineRequestLimits.MaxCoordinatePositions)
            {
                Exceeded = true;
            }
        }
    }
}
