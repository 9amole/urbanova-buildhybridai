using Urbanova.Domain;
using Urbanova.Domain.Entities;

namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Maps the persisted <see cref="AnalysisJob"/> state onto the public status contract. The status
/// value mapping is explicit and lowercase on purpose: the public contract does not reuse the
/// Domain enum names, and an unknown persisted value is an internal failure, never a silent
/// default.
/// </summary>
public static class AnalysisJobStatusMapper
{
    /// <summary>Public status value for a queued job.</summary>
    public const string Queued = "queued";

    /// <summary>Public status value for a running job.</summary>
    public const string Running = "running";

    /// <summary>Public status value for a succeeded job.</summary>
    public const string Succeeded = "succeeded";

    /// <summary>Public status value for a failed job.</summary>
    public const string Failed = "failed";

    /// <summary>
    /// Projects a job onto the seven-field status contract. <paramref name="hasResult"/> is the
    /// persistence-level result presence, resolved by the caller so this mapper stays free of
    /// data-access concerns.
    /// </summary>
    public static AnalysisJobStatusResponse ToResponse(AnalysisJob job, bool hasResult)
    {
        ArgumentNullException.ThrowIfNull(job);

        return new AnalysisJobStatusResponse
        {
            JobId = job.Id,
            ProjectId = job.ProjectId,
            Status = ToStatusValue(job.Status),
            CreatedAt = job.CreatedAt,
            UpdatedAt = job.UpdatedAt,
            HasResult = hasResult,
            RowVersion = job.RowVersion is { Length: > 0 } rowVersion
                ? Convert.ToBase64String(rowVersion)
                : string.Empty,
        };
    }

    /// <summary>
    /// Maps the Domain lifecycle enum to the public lowercase contract value. An out-of-range
    /// persisted value throws a safe internal error (mapped to 500 by the Api layer) instead of
    /// leaking the raw numeric value.
    /// </summary>
    public static string ToStatusValue(AnalysisStatus status) => status switch
    {
        AnalysisStatus.Queued => Queued,
        AnalysisStatus.Running => Running,
        AnalysisStatus.Succeeded => Succeeded,
        AnalysisStatus.Failed => Failed,
        _ => throw AnalysisJobException.InternalError("The analysis job carries an unknown status value."),
    };
}
