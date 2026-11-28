using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Api.Analysis;

/// <summary>HTTP mapping for one request parse failure: status + primary code + safe detail.</summary>
public readonly record struct PipelineRequestProblem(int Status, string Code, string Detail);

/// <summary>
/// Maps strict request-parser findings onto the public HTTP contract:
/// <list type="bullet">
/// <item>structural JSON failures (malformed JSON, non-object root, unknown/duplicate members,
/// wrong field type) → 400,</item>
/// <item>the operational size limit → 413,</item>
/// <item>the complexity limit and every remaining contract violation → 422.</item>
/// </list>
/// The primary problem code is the first finding's stable code (findings are deterministic and,
/// for fatal parser errors, exactly one). All findings — code, path, message only — are exposed
/// through the <c>errors</c> extension of the ProblemDetails payload.
/// </summary>
public static class PipelineRequestProblemMapper
{
    /// <summary>400 — structurally invalid JSON or an unknown/duplicate/wrong-typed member.</summary>
    public const int BadRequestStatus = StatusCodes.Status400BadRequest;

    /// <summary>413 — payload above the operational byte limit.</summary>
    public const int PayloadTooLargeStatus = StatusCodes.Status413PayloadTooLarge;

    /// <summary>422 — complexity limit or contract violation.</summary>
    public const int UnprocessableEntityStatus = StatusCodes.Status422UnprocessableEntity;

    /// <summary>The five contract codes that are structural 400s rather than contract 422s.</summary>
    public static IReadOnlySet<string> BadRequestCodes { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        PipelineRequestValidationCodes.JsonInvalid,
        PipelineRequestValidationCodes.RootInvalid,
        PipelineRequestValidationCodes.UnknownField,
        PipelineRequestValidationCodes.DuplicateField,
        PipelineRequestValidationCodes.FieldTypeInvalid,
    };

    /// <summary>
    /// Maps a non-empty deterministic finding list. The first finding is the primary problem; all
    /// findings (including the primary) are returned separately for the <c>errors</c> extension.
    /// </summary>
    public static PipelineRequestProblem Map(IReadOnlyList<PipelineRequestValidationError> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (errors.Count == 0)
        {
            throw new ArgumentException("At least one request finding is required to build a problem.", nameof(errors));
        }

        var primary = errors[0];
        return new PipelineRequestProblem(MapStatus(primary.Code), primary.Code, primary.Message);
    }

    /// <summary>
    /// Status for one stable request code. Unknown codes (which the closed parser never emits)
    /// fall back to 422 contract-invalid rather than guessing a structural failure.
    /// </summary>
    public static int MapStatus(string code)
    {
        ArgumentNullException.ThrowIfNull(code);

        if (string.Equals(code, PipelineRequestValidationCodes.TooLarge, StringComparison.Ordinal))
        {
            return PayloadTooLargeStatus;
        }

        return BadRequestCodes.Contains(code) ? BadRequestStatus : UnprocessableEntityStatus;
    }

    /// <summary>
    /// The 413 finding synthesized when the body reader rejects the payload before parsing
    /// (declared length above the limit or the framework's own 413). Identical in shape to the
    /// parser's own too-large finding.
    /// </summary>
    public static PipelineRequestValidationError RequestTooLarge() => new(
        PipelineRequestValidationCodes.TooLarge,
        "$",
        $"The request payload exceeds the Backend operational limit of {PipelineRequestLimits.MaxRequestBodyBytes} bytes.");
}
