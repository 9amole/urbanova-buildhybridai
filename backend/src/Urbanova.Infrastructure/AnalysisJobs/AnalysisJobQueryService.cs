using Microsoft.EntityFrameworkCore;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;
using Urbanova.Infrastructure.Pipeline;

namespace Urbanova.Infrastructure.AnalysisJobs;

/// <summary>
/// EF Core implementation of the read-only analysis-job query surface. Every method is a pure
/// read (<c>AsNoTracking</c>, no SaveChanges, no writes anywhere): the run endpoint verifies
/// project context without persisting here, and the status/result endpoints never mutate state.
/// <para>
/// Authorization is the shared project RBAC checker: starting an analysis requires edit access
/// (owner, organization Owner/Admin, or project Editor) and reading status/results requires view
/// access (additionally project Viewer). Platform Admin is not consulted, so it never receives
/// implicit customer content access.
/// </para>
/// <para>
/// Result reads apply the full verification gate (existence → access → lifecycle → result
/// presence → integrity → strict deserialization → schema version → contract validation) and
/// only ever return a serialized, fully validated schema 2.0 payload. Failure details never
/// include payload content, hashes or parser internals.
/// </para>
/// </summary>
public sealed class AnalysisJobQueryService(
    AppDbContext db,
    IPipelineResponseValidator validator,
    IProjectAccessChecker accessChecker) : IAnalysisJobQueryService
{
    public async Task EnsureProjectOwnedAsync(Guid ownerId, Guid projectId, CancellationToken cancellationToken)
    {
        // Existence first: a missing project is 404 even for a caller who could never own it,
        // and Guid.Empty can never identify a persisted project.
        if (projectId == Guid.Empty)
        {
            throw AnalysisJobException.ProjectNotFound();
        }

        var exists = await db.Projects
            .AsNoTracking()
            .AnyAsync(project => project.Id == projectId, cancellationToken);

        if (!exists)
        {
            throw AnalysisJobException.ProjectNotFound();
        }

        // Starting an analysis is a mutating action: view-only membership is insufficient.
        if (!await accessChecker.CanEditAsync(ownerId, projectId, cancellationToken))
        {
            throw AnalysisJobException.ProjectForbidden();
        }
    }

    public async Task<AnalysisJobStatusResponse> GetStatusAsync(
        Guid ownerId,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var job = await LoadJobAsync(jobId, cancellationToken)
            ?? throw AnalysisJobException.JobNotFound();

        if (!await accessChecker.CanViewAsync(ownerId, job.ProjectId, cancellationToken))
        {
            throw AnalysisJobException.JobForbidden();
        }

        // Presence only: the payload is never loaded for the status projection.
        var hasResult = await db.AnalysisJobResults
            .AsNoTracking()
            .AnyAsync(result => result.JobId == job.Job.Id, cancellationToken);

        return AnalysisJobStatusMapper.ToResponse(job.Job, hasResult);
    }

    public async Task<ValidatedAnalysisResultContent> GetResultAsync(
        Guid ownerId,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        var job = await LoadJobAsync(jobId, cancellationToken)
            ?? throw AnalysisJobException.JobNotFound();

        if (!await accessChecker.CanViewAsync(ownerId, job.ProjectId, cancellationToken))
        {
            throw AnalysisJobException.JobForbidden();
        }

        switch (job.Job.Status)
        {
            case AnalysisStatus.Queued:
            case AnalysisStatus.Running:
                throw AnalysisJobException.NotReady();
            case AnalysisStatus.Failed:
                throw AnalysisJobException.JobFailed();
            case AnalysisStatus.Succeeded:
                break;
            default:
                throw AnalysisJobException.InternalError("The analysis job carries an unknown status value.");
        }

        var result = await db.AnalysisJobResults
            .AsNoTracking()
            .SingleOrDefaultAsync(stored => stored.JobId == job.Job.Id, cancellationToken);

        if (result is null)
        {
            throw AnalysisJobException.ResultMissing();
        }

        if (!AnalysisResultIntegrityVerifier.Verify(result.PayloadJson, result.PayloadHash, result.SizeBytes))
        {
            throw AnalysisJobException.ResultIntegrityFailed();
        }

        if (!PipelineResponseJson.TryDeserialize(result.PayloadJson, out var response, out _))
        {
            throw AnalysisJobException.ResultMalformed();
        }

        var validation = validator.Validate(response);

        if (!validation.IsValid)
        {
            // Schema-version failures are reported distinctly (still 500: this is stored data
            // the backend cannot serve, not a client error).
            throw validation.Errors.Any(error =>
                    string.Equals(error.Code, PipelineValidationCodes.SchemaVersionUnsupported, StringComparison.Ordinal))
                ? AnalysisJobException.ResultSchemaUnsupported()
                : AnalysisJobException.ResultInvalid();
        }

        return new ValidatedAnalysisResultContent(PipelineResponseJson.SerializeToUtf8Bytes(response!));
    }

    /// <summary>Loads the job with its project id; <c>null</c> when the job does not exist.</summary>
    private async Task<JobAccessRow?> LoadJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        if (jobId == Guid.Empty)
        {
            return null;
        }

        return await (from job in db.AnalysisJobs.AsNoTracking()
                      join project in db.Projects.AsNoTracking() on job.ProjectId equals project.Id
                      where job.Id == jobId
                      select new JobAccessRow(job, project.Id))
            .SingleOrDefaultAsync(cancellationToken);
    }

    private sealed record JobAccessRow(AnalysisJob Job, Guid ProjectId);
}
