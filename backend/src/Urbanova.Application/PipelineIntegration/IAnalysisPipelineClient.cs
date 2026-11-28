namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Transport-neutral port for the future AI/Data analysis pipeline. The concrete transport
/// (HTTP service, local process, container, ...) — along with authentication, retry semantics
/// and deployment — is still pending AI/Data confirmation. This repository contains no
/// implementation and registers none; nothing here may be exposed to the frontend or mistaken
/// for a running pipeline integration.
/// </summary>
public interface IAnalysisPipelineClient
{
    /// <summary>
    /// Invokes the pipeline with the mapped Python request envelope and returns either the raw
    /// response JSON (which must then be parsed with <c>PipelineResponseJson</c> and validated via
    /// <see cref="IPipelineResponseValidator"/>) or a safe failure description. Implementations
    /// must never surface provider internals.
    /// </summary>
    Task<PipelineInvocationResult> InvokeAsync(
        PythonAnalysisPipelineInvocation invocation,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Outcome of a pipeline invocation. Exactly one of <see cref="ResponseJson"/> /
/// <see cref="FailureMessage"/> is set. Failure classification and retryability are pending
/// AI/Data error-taxonomy confirmation and are deliberately not modeled here.
/// </summary>
public sealed class PipelineInvocationResult
{
    /// <summary>Raw pipeline response JSON on success; parse + validate before any use.</summary>
    public string? ResponseJson { get; private init; }

    /// <summary>Safe, human-readable failure summary; never raw provider internals or secrets.</summary>
    public string? FailureMessage { get; private init; }

    /// <summary>True when a response payload is available for validation.</summary>
    public bool IsSuccess => ResponseJson is not null;

    public static PipelineInvocationResult Success(string responseJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(responseJson);
        return new PipelineInvocationResult { ResponseJson = responseJson };
    }

    public static PipelineInvocationResult Failed(string failureMessage)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureMessage);
        return new PipelineInvocationResult { FailureMessage = failureMessage };
    }
}
