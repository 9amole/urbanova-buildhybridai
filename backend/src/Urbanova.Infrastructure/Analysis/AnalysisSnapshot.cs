using System.Text.Json;
using Urbanova.Application.Analysis;
using Urbanova.Domain;
using Urbanova.Domain.Analysis;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>
/// Single reader for AnalysisRun snapshot JSON. Replaces four copy-pasted parsers
/// (ScenarioService, RecommendationService, ComparisonService, ReportService) so a
/// snapshot-shape change lands in one place. Corrupt input snapshots fall back to
/// empty collections via the Try* variants (callers log). Result payloads use the
/// strict read where a missing/malformed value must fail closed (Module 7), and the
/// legacy tolerant reader where an empty collection is the documented degradation.
/// </summary>
public static class AnalysisSnapshot
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Outcome of a strict snapshot-parameter read. The distinction matters for
    /// fail-closed callers: <see cref="Missing"/> and <see cref="Corrupt"/> are both
    /// unusable, but they are not the same evidence a writer produced.
    /// </summary>
    public enum ParameterReadStatus
    {
        /// <summary>The snapshot is an object with a <c>parameters</c> object (possibly empty).</summary>
        Valid,

        /// <summary>No snapshot, or the documented <c>parameters</c> segment is absent.</summary>
        Missing,

        /// <summary>Unparseable JSON, a non-object root, or a non-object/non-numeric parameter entry.</summary>
        Corrupt,
    }

    /// <summary>
    /// Strict read for callers that must not substitute defaults (Module 7 RE BR 17).
    /// A valid snapshot may legitimately contain defaults or omit optional parameters:
    /// an empty <c>parameters</c> object is <see cref="ParameterReadStatus.Valid"/>.
    /// Only a well-formed object with a <c>parameters</c> object qualifies; everything
    /// else is reported as Missing or Corrupt so the caller can fail closed.
    /// </summary>
    public static ParameterReadStatus ReadParametersStrict(
        string? json, out Dictionary<string, double> parameters)
    {
        parameters = [];
        if (string.IsNullOrWhiteSpace(json))
            return ParameterReadStatus.Missing;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return ParameterReadStatus.Corrupt;
            if (!doc.RootElement.TryGetProperty("parameters", out var segment))
                return ParameterReadStatus.Missing;
            if (segment.ValueKind != JsonValueKind.Object)
                return ParameterReadStatus.Corrupt;

            foreach (var prop in segment.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Number)
                {
                    parameters = [];
                    return ParameterReadStatus.Corrupt;
                }
                var value = prop.Value.GetDouble();
                if (!double.IsFinite(value))
                {
                    parameters = [];
                    return ParameterReadStatus.Corrupt;
                }
                parameters[prop.Name] = value;
            }
            return ParameterReadStatus.Valid;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            parameters = [];
            return ParameterReadStatus.Corrupt;
        }
    }

    /// <summary>
    /// Outcome of a strict result-values read. Stored result payloads are written in
    /// camelCase by <c>AnalysisService</c>; anything else is not the documented shape.
    /// </summary>
    public enum ResultReadStatus
    {
        /// <summary>A non-empty array of complete area-value objects.</summary>
        Valid,

        /// <summary>No payload at all (null/blank), distinct from malformed content.</summary>
        Missing,

        /// <summary>
        /// Unparseable JSON, a non-array/empty root, a non-object entry, a missing or
        /// wrongly typed field, a non-camelCase field name, a non-finite number, or a
        /// blank classification.
        /// </summary>
        Corrupt,
    }

    /// <summary>
    /// Strict read for callers that must not turn a missing or malformed result into
    /// empty/zero success data (Module 7 RE FR 026, RE BR 17). Only a non-empty array
    /// whose entries carry the exact documented camelCase fields qualifies; the caller
    /// fails closed on any other status instead of averaging or substituting defaults.
    /// </summary>
    public static ResultReadStatus ReadAreaValuesStrict(
        string? json, out List<AreaValue> values)
    {
        values = [];
        if (string.IsNullOrWhiteSpace(json))
            return ResultReadStatus.Missing;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return ResultReadStatus.Corrupt;
            if (doc.RootElement.GetArrayLength() == 0)
                return ResultReadStatus.Corrupt;

            var dtos = new List<AreaValueDto>(doc.RootElement.GetArrayLength());
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object
                    || !TryReadInt(element, "polygonIndex", out var polygonIndex)
                    || !TryReadFiniteDouble(element, "area", out var area)
                    || !TryReadFiniteDouble(element, "value", out var value)
                    || !element.TryGetProperty("classification", out var classification)
                    || classification.ValueKind != JsonValueKind.String
                    || string.IsNullOrWhiteSpace(classification.GetString()))
                    return ResultReadStatus.Corrupt;

                dtos.Add(new AreaValueDto(
                    polygonIndex, area, value, classification.GetString()!));
            }

            values = ToAreaValues(dtos);
            return ResultReadStatus.Valid;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            values = [];
            return ResultReadStatus.Corrupt;
        }
    }

    private static bool TryReadInt(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetInt32(out value);
    }

    private static bool TryReadFiniteDouble(JsonElement element, string name, out double value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property)
            && property.ValueKind == JsonValueKind.Number
            && property.TryGetDouble(out value)
            && double.IsFinite(value);
    }

    /// <returns>False when <paramref name="json"/> is missing or corrupt; <paramref name="parameters"/> is empty then.</returns>
    public static bool TryExtractParameters(string? json, out Dictionary<string, double> parameters)
    {
        parameters = [];
        if (string.IsNullOrWhiteSpace(json))
            return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("parameters", out var p)
                && p.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in p.EnumerateObject())
                    if (prop.Value.ValueKind == JsonValueKind.Number)
                        parameters[prop.Name] = prop.Value.GetDouble();
                return true;
            }
            return false;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or InvalidOperationException)
        {
            // Never throws: non-object roots (InvalidOperationException) and
            // unrepresentable numbers (FormatException) also mean "no params".
            parameters = [];
            return false;
        }
    }

    /// <summary>Corrupt snapshot → empty (analysis re-validates); never throws. Prefer <see cref="TryExtractParameters"/> when the caller should log.</summary>
    public static Dictionary<string, double> ExtractParameters(string? json) =>
        TryExtractParameters(json, out var parameters) ? parameters : [];

    /// <summary>
    /// Semantic parameter-map equality (SC FR 011): same key set and exactly equal numeric
    /// values. Deliberately order-independent and tolerance-free — projection order in the
    /// stored JSON must not look like an input change, and no approved tolerance contract
    /// exists. Callers must only pass maps they could actually read (a failed snapshot read
    /// is not an empty map); see <see cref="TryExtractParameters"/>.
    /// </summary>
    public static bool ParametersEqual(
        IReadOnlyDictionary<string, double> left,
        IReadOnlyDictionary<string, double> right)
    {
        if (left.Count != right.Count)
            return false;
        foreach (var (key, value) in left)
            if (!right.TryGetValue(key, out var other) || !value.Equals(other))
                return false;
        return true;
    }

    /// <summary>Unknown classifications fall back to <see cref="ProblemClass.ProblemArea"/>
    /// (fail closed toward visibility, never hide a potential problem area).</summary>
    public static List<AreaValue> ToAreaValues(IEnumerable<AreaValueDto> dtos) =>
        [.. dtos.Select(d => new AreaValue(
            d.PolygonIndex, d.Area, d.Value,
            Enum.TryParse<ProblemClass>(d.Classification, ignoreCase: true, out var cls)
                ? cls
                : ProblemClass.ProblemArea))];

    public static List<AreaValue> ReadAreaValues(string valuesJson)
    {
        var dtos = JsonSerializer.Deserialize<List<AreaValueDto>>(valuesJson, JsonOptions) ?? [];
        return ToAreaValues(dtos);
    }

    public static Dictionary<string, double> ReadParameterMap(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<Dictionary<string, double>>(json, JsonOptions) ?? [];
}
