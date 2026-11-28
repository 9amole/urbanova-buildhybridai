namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Write-side port for durable analysis-job submission. Implementations live in Infrastructure
/// (EF Core); the Application contract has no persistence dependency.
/// <para>
/// The operation is create-or-reuse: for an identical user + project + canonical request it
/// returns the existing queued/running job, otherwise it inserts a new queued job. A losing
/// concurrent insert must recover by re-reading the database winner, never by returning an
/// internal error for the expected collision.
/// </para>
/// </summary>
public interface IAnalysisJobSubmissionService
{
    Task<AnalysisJobSubmissionResult> SubmitAsync(
        AnalysisJobSubmissionRequest request,
        CancellationToken cancellationToken);
}
