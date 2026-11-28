namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Internal execution context for one validated public analysis request. It links the canonical
/// effective scientific request, the project context established by the header and ownership
/// gate, and a snapshot reference to the server-owned pipeline options.
/// <para>
/// This model is never persisted, serialized to the client or accepted from a caller. It exists
/// only so the pure <see cref="PipelineRequestMapper"/> has one explicit input. No job id, output
/// path, request hash, idempotency key or credential is carried.
/// </para>
/// <para>
/// The project name is a transport label only. The current read-side query surface
/// (<c>IAnalysisJobQueryService.EnsureProjectOwnedAsync</c>) does not expose the canonical
/// <c>Project.Name</c>, so this PR uses the deterministic fallback
/// <c>Project-{projectId:D}</c>. Replacing the fallback with the canonical name is an open
/// integration question, not a reason to query or persist anything additional here.
/// </para>
/// </summary>
public sealed class PipelineAnalysisExecutionRequest
{
    private PipelineAnalysisExecutionRequest()
    {
    }

    /// <summary>Validated project identifier from the required <c>X-Project-Id</c> header.</summary>
    public Guid ProjectId { get; private init; }

    /// <summary>Non-empty project label passed to the Python request (<c>project_name</c>).</summary>
    public string ProjectName { get; private init; } = string.Empty;

    /// <summary>Fully validated and defaulted scientific request.</summary>
    public PipelineAnalysisEffectiveRequest EffectiveRequest { get; private init; } = null!;

    /// <summary>Server-owned options bound from the <c>AiPipeline</c> configuration section.</summary>
    public AiPipelineOptions Options { get; private init; } = null!;

    /// <summary>
    /// Creates the execution context. <paramref name="projectName"/> is optional only because the
    /// current query surface cannot supply it; a missing or blank value becomes the documented
    /// deterministic fallback.
    /// </summary>
    public static PipelineAnalysisExecutionRequest Create(
        Guid projectId,
        string? projectName,
        PipelineAnalysisEffectiveRequest effectiveRequest,
        AiPipelineOptions options)
    {
        if (projectId == Guid.Empty)
        {
            throw new ArgumentException("A project identifier is required.", nameof(projectId));
        }

        ArgumentNullException.ThrowIfNull(effectiveRequest);
        ArgumentNullException.ThrowIfNull(options);

        return new PipelineAnalysisExecutionRequest
        {
            ProjectId = projectId,
            ProjectName = string.IsNullOrWhiteSpace(projectName)
                ? $"Project-{projectId:D}"
                : projectName,
            EffectiveRequest = effectiveRequest,
            Options = options,
        };
    }
}
