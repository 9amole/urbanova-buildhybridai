using System.Text.Json;

namespace Urbanova.Application.AiEngine.Contract2;

/// <summary>
/// Explicit, transport-neutral E3 mapping input. The public <c>PipelineAnalysisRequest</c> (closed six-field E1
/// contract) cannot supply every Contract 2.0 field, so E3 uses this internal model instead. No field is added to
/// any public API. Server-owned orchestration values are validated; scientific values must be explicitly supplied;
/// anything not safely derivable fails closed. Never accepted from an untrusted caller for the server-owned fields.
/// <para>
/// Field ownership classification (see E3 doc):
/// <list type="bullet">
///   <item><b>server-owned orchestration</b>: <see cref="TenantId"/>, <see cref="JobId"/>, <see cref="RequestId"/>,
///         contract version (always "2.0"), <see cref="OutputPrefixClaim"/> (checked, not authoritative),
///         <see cref="OutputPrefix"/> computed;</item>
///   <item><b>explicitly required internal inputs</b>: <see cref="Site"/>, <see cref="Objectives"/>;</item>
///   <item><b>optional explicit internal inputs</b>: <see cref="Designs"/>, <see cref="Rules"/>, <see cref="Rates"/>,
///         <see cref="Settings"/>, <see cref="Compare"/> (left absent when not supplied; upstream defaults not silently invented);</item>
///   <item><b>not safely derivable</b>: site latitude/longitude, verified_site_area_m2, climate_period, designs,
///         verified rules, rates, objective selection - none are synthesized from public input.</item>
/// </list>
/// </para>
/// </summary>
internal sealed class AiAnalyseMappingInput
{
    /// <summary>Server-owned tenant id; upstream pattern <c>^[A-Za-z0-9_-]{1,64}$</c>; required; validated.</summary>
    public required string TenantId { get; init; }

    /// <summary>Server-owned AnalysisJob id; non-empty GUID; required; canonical lowercase form used for output_prefix.</summary>
    public required Guid JobId { get; init; }

    /// <summary>Server-owned correlation id == submitted X-Request-Id; <c>^[A-Za-z0-9._:-]{1,64}$</c>; required; sets request_id.</summary>
    public required string RequestId { get; init; }

    /// <summary>Scientific site; required; latitude/longitude explicitly supplied (never derived); optional members explicit.</summary>
    public required AiContractSite Site { get; init; }

    /// <summary>Objective selection; required, non-empty, bounded; NOT invented (no implicit main_concerns).</summary>
    public required IReadOnlyList<AiContractObjective> Objectives { get; init; }

    /// <summary>
    /// Optional claim of the output prefix. NOT authoritative: if supplied it must equal the computed
    /// <c>tenants/{tenant_id}/jobs/{job_id}</c> exactly, otherwise mapping fails (reject tenant/job mismatch).
    /// </summary>
    public string? OutputPrefixClaim { get; init; }

    /// <summary>Optional designs; empty = site-only analysis; bounded; never synthesized from public input.</summary>
    public IReadOnlyList<AiContractDesign> Designs { get; init; } = [];

    /// <summary>Optional verified rules + counts; never invented.</summary>
    public AiContractRules? Rules { get; init; }

    /// <summary>Optional rates; never invented.</summary>
    public IReadOnlyList<AiContractRate>? Rates { get; init; }

    /// <summary>Optional approved server-owned analysis settings; only what .NET already owns; nothing invented.</summary>
    public AiContractSettings? Settings { get; init; }

    /// <summary>Optional comparison request; not invented.</summary>
    public AiContractCompareRequest? Compare { get; init; }
}
