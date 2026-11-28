namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Validates a deserialized pipeline response against the approved contract
/// (schema version 2.0 / pipeline version 4.0). Semantics only: JSON parsing mechanics live in
/// Urbanova.Infrastructure (<c>PipelineResponseJson</c>); this interface and its result types
/// stay transport-neutral and independent of HTTP/process concerns.
/// </summary>
public interface IPipelineResponseValidator
{
    /// <summary>
    /// Runs all contract-supported semantic checks and returns every finding. A <c>null</c>
    /// response yields a single root-level error; a valid response yields
    /// <see cref="PipelineValidationResult.Success"/>.
    /// </summary>
    PipelineValidationResult Validate(PipelineAnalysisResponse? response);
}
