using Microsoft.Extensions.Options;

namespace Urbanova.Infrastructure.AnalysisJobs;

/// <summary>
/// Fail-fast validation for <see cref="AnalysisWorkerOptions"/>. A bad poll interval, lease or
/// batch size would otherwise claim jobs with an unusably short lease or spin without a bound.
/// The lease must cover at least three polls so a healthy worker can renew before expiry.
/// </summary>
public sealed class AnalysisWorkerOptionsValidator : IValidateOptions<AnalysisWorkerOptions>
{
    public const int MinimumPollIntervalSeconds = 1;
    public const int MaximumPollIntervalSeconds = 300;
    public const int MinimumLeaseDurationSeconds = 3;
    public const int MaximumLeaseDurationSeconds = 3600;
    public const int MinimumBatchSize = 1;
    public const int MaximumBatchSize = 100;

    public ValidateOptionsResult Validate(string? name, AnalysisWorkerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (options.PollIntervalSeconds is < MinimumPollIntervalSeconds or > MaximumPollIntervalSeconds)
        {
            failures.Add(
                "PollIntervalSeconds must be an integer between 1 and 300 (inclusive).");
        }

        if (options.LeaseDurationSeconds is < MinimumLeaseDurationSeconds or > MaximumLeaseDurationSeconds)
        {
            failures.Add(
                "LeaseDurationSeconds must be an integer between 3 and 3600 (inclusive).");
        }

        if (options.BatchSize is < MinimumBatchSize or > MaximumBatchSize)
        {
            failures.Add("BatchSize must be an integer between 1 and 100 (inclusive).");
        }

        if (options.LeaseDurationSeconds >= MinimumLeaseDurationSeconds
            && options.PollIntervalSeconds >= MinimumPollIntervalSeconds
            && options.LeaseDurationSeconds < 3L * options.PollIntervalSeconds)
        {
            failures.Add(
                "LeaseDurationSeconds must be at least three times PollIntervalSeconds.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
