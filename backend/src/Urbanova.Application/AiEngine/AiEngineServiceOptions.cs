namespace Urbanova.Application.AiEngine;

/// <summary>
/// Binds to the <c>AiEngineService</c> section. These are the only server-owned settings for the
/// private AI Engine service boundary. The service is disabled by default: no built-in endpoint
/// or key. When <see cref="Enabled"/> is <c>true</c>, <see cref="BaseUrl"/> and
/// <see cref="ServiceKey"/> are mandatory and are validated at startup by
/// <see cref="AiEngineServiceOptionsValidator"/>. No real key is committed anywhere.
/// </summary>
public sealed class AiEngineServiceOptions
{
    public const string SectionName = "AiEngineService";

    /// <summary>True to register and allow calls to the private AI Engine service. Default <c>false</c>.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Absolute URL of the private AI Engine service root. When a path is configured
    /// (a path-base), probe paths append to it, so <c>https://engine.example.com/base</c> serves
    /// <c>/base/internal/health</c>. Never carries credentials, a query or a fragment.
    /// </summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Dedicated service key sent as the <c>X-Service-Key</c> header on readiness requests only.
    /// Readiness requires it; health does not. Empty when the service is disabled.
    /// </summary>
    public string ServiceKey { get; set; } = string.Empty;

    /// <summary>Per-probe HTTP timeout in seconds; bounded by the validator. Default 10.</summary>
    public double ProbeTimeoutSeconds { get; set; } = 10d;

    /// <summary>Maximum accepted probe response size in bytes; bounded by the validator. Default 1 MiB.</summary>
    public long MaxResponseBytes { get; set; } = 1_048_576;

    // ---- E3 private Contract 2.0 analyse client (narrowly scoped; reuses this AiEngineService section) ----

    /// <summary>
    /// Per-analyse-call HTTP timeout in seconds. The engine's own analyse deadline is 14 minutes (504 <c>deadline</c>);
    /// this client bound sits just above it (PR-3: 900 s) so the engine's answer, not the client, ends a long run.
    /// Caller cancellation remains independent. Bounded 1-900. Default 900.
    /// </summary>
    public double WorkRequestTimeoutSeconds { get; set; } = 900d;

    /// <summary>
    /// Timeout in seconds for the quick engine calls (extract-plan, extract-rules, report; engine deadline 60 s).
    /// Bounded 1-300. Default 90.
    /// </summary>
    public double QuickRequestTimeoutSeconds { get; set; } = 90d;

    /// <summary>E3 maximum serialized analyse request size in bytes; enforced before transport. Bounded. Default 4 MiB.</summary>
    public long MaxAnalyseRequestBytes { get; set; } = 4 * 1024 * 1024;

    /// <summary>
    /// E3 maximum analyse response size in bytes; enforced during streaming (and on declared Content-Length).
    /// Bounded. Default 8 MiB: evidence-backed above the pinned NC-01 response (~3.13 MB) with headroom; not unbounded.
    /// </summary>
    public long MaxAnalyseResponseBytes { get; set; } = 8 * 1024 * 1024;
}
