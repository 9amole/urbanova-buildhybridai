using System.Text.Json.Serialization;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Pipeline response contract enums (schema version 2.0 / pipeline version 4.0).
/// The serialized names are fixed by backend/docs/BACKEND_API_SPEC.md §_schema and §4.
/// Unknown values are deserialization failures (see PipelineResponseJson) and are never
/// silently mapped to a default.
/// </summary>
public enum DataConfidence
{
    [JsonStringEnumMemberName("HIGH")]
    High,

    [JsonStringEnumMemberName("MEDIUM")]
    Medium,

    [JsonStringEnumMemberName("LOW")]
    Low,
}

/// <summary>TRI condition classes (contract §4: "acceptable" | "moderate" | "problem").</summary>
public enum ConditionClass
{
    [JsonStringEnumMemberName("acceptable")]
    Acceptable,

    [JsonStringEnumMemberName("moderate")]
    Moderate,

    [JsonStringEnumMemberName("problem")]
    Problem,
}

/// <summary>
/// Intervention priority buckets (contract §4). Boundary semantics between the buckets are
/// explicitly pending AI/Data clarification; this repository never derives or re-bands them.
/// </summary>
public enum InterventionPriority
{
    [JsonStringEnumMemberName("immediate")]
    Immediate,

    [JsonStringEnumMemberName("planned")]
    Planned,

    [JsonStringEnumMemberName("preventive")]
    Preventive,

    [JsonStringEnumMemberName("none")]
    None,
}

/// <summary>TRI cause factors (contract §4 dominant_cause / cause_attribution factor values).</summary>
public enum DominantCause
{
    [JsonStringEnumMemberName("LST")]
    Lst,

    [JsonStringEnumMemberName("NDVI")]
    Ndvi,

    [JsonStringEnumMemberName("ISF")]
    Isf,

    [JsonStringEnumMemberName("SVF")]
    Svf,

    [JsonStringEnumMemberName("Solar")]
    Solar,

    [JsonStringEnumMemberName("BCR")]
    Bcr,
}
