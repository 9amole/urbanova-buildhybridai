using Microsoft.Extensions.Options;

namespace Urbanova.Application.PipelineIntegration;

/// <summary>
/// Fail-fast validation for <see cref="AiPipelineOptions"/>. A hand-edited configuration mistake
/// (unknown mode, cloud cover outside 0-100, retry count outside 0-10, non-finite timeout) must
/// surface at startup instead of producing an invalid Python transport request later.
/// <para>
/// The accepted ranges mirror the non-secret constraints of the Python
/// <c>PipelineConfigSchema</c> and the AI/Data handoff. No credential, path or output setting is
/// validated here because none exists in the options type.
/// </para>
/// </summary>
public sealed class AiPipelineOptionsValidator : IValidateOptions<AiPipelineOptions>
{
    public ValidateOptionsResult Validate(string? name, AiPipelineOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!Enum.IsDefined(typeof(AiPipelineMode), options.Mode))
        {
            failures.Add("Mode must be exactly Proxy or Satellite.");
        }

        if (!IsFiniteInRange(options.CloudCoverMax, 0d, 100d))
        {
            failures.Add("CloudCoverMax must be a finite number between 0 and 100 (inclusive).");
        }

        if (!IsFiniteInRange(options.HotspotPercentile, 50d, 99d))
        {
            failures.Add("HotspotPercentile must be a finite number between 50 and 99 (inclusive).");
        }

        if (!IsFiniteInRange(options.HotspotMinTri, 0d, 1d))
        {
            failures.Add("HotspotMinTri must be a finite number between 0 and 1 (inclusive).");
        }

        if (options.HttpMaxRetries is < 0 or > 10)
        {
            failures.Add("HttpMaxRetries must be an integer between 0 and 10 (inclusive).");
        }

        if (!double.IsFinite(options.HttpTimeoutSeconds) || options.HttpTimeoutSeconds <= 0d)
        {
            failures.Add("HttpTimeoutSeconds must be a finite number greater than zero.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static bool IsFiniteInRange(double value, double minimum, double maximum)
        => double.IsFinite(value) && value >= minimum && value <= maximum;
}
