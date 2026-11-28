namespace Urbanova.Infrastructure.AnalysisJobs;

/// <summary>
/// Settings for the disabled-by-default analysis worker foundation (section
/// <c>AnalysisWorker</c>). The worker only claims and renews leases; it never invokes a pipeline,
/// writes results or advances a job to a terminal state.
/// </summary>
public sealed class AnalysisWorkerOptions
{
    public const string SectionName = "AnalysisWorker";

    /// <summary>
    /// Off by default so every existing deployment and test host keeps the submission-only
    /// behavior until an operator explicitly opts in.
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>Delay between claim/renew cycles, in seconds.</summary>
    public int PollIntervalSeconds { get; set; } = 5;

    /// <summary>Duration of a claimed lease, in seconds (must cover at least three polls).</summary>
    public int LeaseDurationSeconds { get; set; } = 120;

    /// <summary>Maximum number of jobs this process keeps leased at once.</summary>
    public int BatchSize { get; set; } = 10;
}
