namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Validates a submitted scientific analysis request against the approved Backend contract
/// (BACKEND_API_SPEC.md §1) and materializes the defaulted effective request. Semantics only:
/// strict JSON parsing mechanics live in Urbanova.Infrastructure (<c>PipelineRequestJson</c>);
/// this interface and its result types stay transport-neutral and independent of HTTP or job
/// concerns. No implementation is registered in dependency injection in this PR.
/// </summary>
public interface IPipelineRequestValidator
{
    /// <summary>
    /// Validates <paramref name="request"/> and returns every finding in deterministic contract
    /// order. <paramref name="utcNow"/> is the single UTC instant used to materialize the
    /// analysis year/month defaults when those fields are absent or explicitly null; the same
    /// instant always supplies both. A fully valid request yields a valid
    /// <see cref="PipelineRequestValidationResult"/> carrying the fully typed effective request;
    /// an invalid one yields errors and no effective request.
    /// </summary>
    PipelineRequestValidationResult Validate(PipelineAnalysisRequest request, DateTimeOffset utcNow);
}
