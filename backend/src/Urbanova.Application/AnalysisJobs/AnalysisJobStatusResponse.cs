using System.Text.Json.Serialization;

namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Public status projection of an analysis job. Exactly seven snake_case fields: job identity,
/// project identity, lifecycle status (explicit lowercase contract value), audit timestamps,
/// result presence and the optimistic-concurrency token. No payload, no request, no error
/// internals and no pipeline references are exposed.
/// </summary>
public sealed class AnalysisJobStatusResponse
{
    [JsonPropertyName("job_id")]
    public Guid JobId { get; init; }

    [JsonPropertyName("project_id")]
    public Guid ProjectId { get; init; }

    /// <summary>Contract status value: <c>queued</c>, <c>running</c>, <c>succeeded</c> or <c>failed</c>.</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("created_at")]
    public DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("updated_at")]
    public DateTimeOffset UpdatedAt { get; init; }

    [JsonPropertyName("has_result")]
    public bool HasResult { get; init; }

    /// <summary>Base64 rowversion from the persistence layer (opaque concurrency token).</summary>
    [JsonPropertyName("row_version")]
    public string RowVersion { get; init; } = string.Empty;
}
