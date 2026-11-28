namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// Engine-reported timings, normalized without SLA meaning. <see cref="TotalSeconds"/> is the Engine's reported
/// total; module values are Engine-reported per-module seconds (currently the service always emits an empty map).
/// Module values may exceed the total because modules can run in parallel; E4 does not sum them and does not derive
/// job durations, deadlines or SLAs. The E3 <c>WorkRequestTimeoutSeconds</c> client bound is unrelated to these values.
/// </summary>
internal sealed class AiNormalizedTimings
{
    public required double TotalSeconds { get; init; }

    /// <summary>Preserved in the order the transport enumerated them; order carries no scientific meaning.</summary>
    public required IReadOnlyList<AiModuleTiming> Modules { get; init; }
}

/// <summary>One Engine-reported module timing.</summary>
internal sealed class AiModuleTiming
{
    public required string Name { get; init; }

    public required double Seconds { get; init; }
}
