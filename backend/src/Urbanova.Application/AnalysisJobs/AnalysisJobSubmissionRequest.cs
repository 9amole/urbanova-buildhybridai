using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Application.AnalysisJobs;

/// <summary>
/// Fully validated input for one durable job submission. Construction canonicalizes the mapped
/// Python request and computes its request hash exactly once; callers cannot submit a partially
/// formed payload, a caller-supplied hash or a mode inconsistent with the invocation.
/// <para>
/// The submitting user is captured separately from the request hash (which is project-scoped)
/// so the idempotency scope is user + project + request.
/// </para>
/// </summary>
public sealed class AnalysisJobSubmissionRequest
{
    private AnalysisJobSubmissionRequest()
    {
    }

    public Guid ProjectId { get; private init; }

    public Guid RequestedByUserId { get; private init; }

    /// <summary>Canonical Python <c>AnalysisRequestSchema</c> body persisted for execution.</summary>
    public string RequestJson { get; private init; } = string.Empty;

    /// <summary>Lowercase SHA-256 hex digest over project + canonical request + mode + clip.</summary>
    public string RequestHash { get; private init; } = string.Empty;

    public AiPipelineMode PipelineMode { get; private init; }

    public bool ClipToBoundary { get; private init; }

    /// <summary>
    /// Creates the submission request from the authenticated context and the pure mapped
    /// invocation. Throws only for programmer misuse or an invalid server-owned mode.
    /// </summary>
    public static AnalysisJobSubmissionRequest Create(
        Guid projectId,
        Guid requestedByUserId,
        PythonAnalysisPipelineInvocation invocation,
        AiPipelineMode pipelineMode)
    {
        if (projectId == Guid.Empty)
            throw new ArgumentException("A submission requires a project id.", nameof(projectId));
        if (requestedByUserId == Guid.Empty)
            throw new ArgumentException("A submission requires the submitting user id.", nameof(requestedByUserId));

        ArgumentNullException.ThrowIfNull(invocation);

        if (!Enum.IsDefined(pipelineMode))
            throw new ArgumentOutOfRangeException(nameof(pipelineMode), "Pipeline mode must be a defined value.");

        var expectsSatellitePixels = pipelineMode == AiPipelineMode.Satellite;

        if (invocation.IncludeSatellitePixels != expectsSatellitePixels)
        {
            throw new ArgumentException(
                "The invocation mode flag is inconsistent with the selected pipeline mode.",
                nameof(invocation));
        }

        var canonicalRequestJson = AnalysisJobRequestHasher.Canonicalize(invocation.Request);
        var requestHash = AnalysisJobRequestHasher.ComputeRequestHash(
            projectId,
            canonicalRequestJson,
            pipelineMode,
            invocation.ClipToBoundary);

        return new AnalysisJobSubmissionRequest
        {
            ProjectId = projectId,
            RequestedByUserId = requestedByUserId,
            RequestJson = canonicalRequestJson,
            RequestHash = requestHash,
            PipelineMode = pipelineMode,
            ClipToBoundary = invocation.ClipToBoundary,
        };
    }
}
