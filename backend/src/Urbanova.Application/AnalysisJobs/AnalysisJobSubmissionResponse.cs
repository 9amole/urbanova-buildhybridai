using System.Text.Json.Serialization;

namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Public <c>202 Accepted</c> body for <c>POST /api/v1/analysis/run</c>. Exactly four snake_case
/// fields: job identity, lifecycle status, and the relative status/result URLs. It deliberately
/// carries no request JSON, hash, mode, credentials, row version, completion timestamp or result
/// body.
/// </summary>
public sealed class AnalysisJobSubmissionResponse
{
    /// <summary>Relative path prefix shared by the public status and result routes.</summary>
    public const string StatusPathPrefix = "/api/v1/analysis/status/";

    /// <summary>Relative path prefix shared by the public status and result routes.</summary>
    public const string ResultPathPrefix = "/api/v1/analysis/result/";

    [JsonPropertyName("job_id")]
    public Guid JobId { get; init; }

    [JsonPropertyName("status")]
    public string Status { get; init; } = string.Empty;

    [JsonPropertyName("status_url")]
    public string StatusUrl { get; init; } = string.Empty;

    [JsonPropertyName("result_url")]
    public string ResultUrl { get; init; } = string.Empty;

    /// <summary>Builds the contract response with deterministic relative URLs.</summary>
    public static AnalysisJobSubmissionResponse Create(Guid jobId, string status)
    {
        if (jobId == Guid.Empty)
            throw new ArgumentException("A submission response requires a job id.", nameof(jobId));
        ArgumentException.ThrowIfNullOrWhiteSpace(status);

        var id = jobId.ToString("D");

        return new AnalysisJobSubmissionResponse
        {
            JobId = jobId,
            Status = status,
            StatusUrl = StatusPathPrefix + id,
            ResultUrl = ResultPathPrefix + id,
        };
    }
}
