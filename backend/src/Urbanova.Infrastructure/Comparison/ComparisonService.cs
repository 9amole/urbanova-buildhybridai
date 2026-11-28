using Microsoft.EntityFrameworkCore;
using Urbanova.Application.Analysis;
using Urbanova.Application.Comparison;
using Urbanova.Domain;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.Comparison;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Analysis;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Comparison;

/// <summary>
/// Comparison orchestration (Phase 9): RBAC → kind checks → latest succeeded runs
/// → engine → DTOs. "Latest" = most recently completed run per scenario.
/// </summary>
public sealed class ComparisonService(
    AppDbContext db,
    IScenarioComparisonService engine,
    IProjectAccessChecker accessChecker) : IComparisonService
{

    public async Task<ComparisonResponse> CompareAsync(
        Guid ownerId, Guid projectId, Guid baselineId, Guid alternativeId,
        CancellationToken ct = default)
    {
        var exists = await db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!exists)
            throw ComparisonException.NotFound(projectId);
        if (!await accessChecker.CanViewAsync(ownerId, projectId, ct))
            throw ComparisonException.Forbidden();

        var baseline = await LoadScenarioAsync(projectId, baselineId, "baseline", ct);
        var alternative = await LoadScenarioAsync(projectId, alternativeId, "alternative", ct);
        if (baseline.Kind != ScenarioKind.Baseline)
            throw ComparisonException.Invalid($"Scenario '{baselineId}' is not a baseline scenario.");
        if (alternative.Kind != ScenarioKind.Alternative)
            throw ComparisonException.Invalid($"Scenario '{alternativeId}' is not an alternative scenario.");

        // A baseline is typically created FROM an analysis rather than re-run, so it may
        // fall back to its linked source run. An alternative, however, inherits that same
        // reference as lineage only: it is not evidence that the alternative was analyzed.
        var baseRun = await LatestSucceededRunAsync(baseline, ct)
            ?? await LinkedBaseRunAsync(baseline, ct)
            ?? throw ComparisonException.Invalid($"Baseline scenario '{baselineId}' has no succeeded analysis yet.");
        var altRun = await LatestSucceededRunAsync(alternative, ct)
            ?? throw ComparisonException.Invalid($"Alternative scenario '{alternativeId}' has no succeeded analysis yet.");

        ScenarioComparison result;
        try
        {
            // WhatChanged uses the selected runs' recorded inputs (the authoritative values
            // for the analyses that produced the results), after eligibility proved they match
            // the scenarios' current inputs.
            result = await engine.CompareAsync(new ComparisonInput(
                baseline.Id, baseRun.Values, baseRun.Parameters,
                alternative.Id, altRun.Values, altRun.Parameters), ct);
        }
        catch (ArgumentException ex)
        {
            throw ComparisonException.Invalid(ex.Message, ex);
        }

        // Phase 11: fill the cost dimension from Calculated estimates linked to each scenario.
        var cost = await CostDeltaAsync(baseline.Id, alternative.Id, result.Cost.Reason, ct);

        return new ComparisonResponse(
            new ComparisonSideDto(baseline.Id, baseRun.Run.Id, baseline.Name),
            new ComparisonSideDto(alternative.Id, altRun.Run.Id, alternative.Name),
            [.. result.WhatChanged.Select(c => new ParameterChangeDto(c.Parameter, c.Baseline, c.Alternative))],
            new EnvironmentalDeltaDto(
                [.. result.Environmental.Areas.Select(a => new AreaDeltaDto(
                    a.PolygonIndex, a.BaselineValue, a.BaselineClassification,
                    a.AlternativeValue, a.AlternativeClassification, a.Delta, a.Improved))],
                result.Environmental.MeanBaseline, result.Environmental.MeanAlternative,
                result.Environmental.MeanDelta, result.Environmental.ImprovedCount,
                result.Environmental.WorsenedCount, result.Environmental.ImprovedClassTransitions,
                result.Environmental.NewProblemAreas),
            cost,
            new DimensionStatusDto(result.Feasibility.Status, result.Feasibility.Reason),
            result.Tradeoffs);
    }

    private async Task<CostDeltaDto> CostDeltaAsync(
        Guid baselineId, Guid alternativeId, string? fallbackReason, CancellationToken ct)
    {
        var estimates = await db.CostEstimates
            .Where(e => e.ScenarioId == baselineId || e.ScenarioId == alternativeId)
            .ToListAsync(ct);
        if (estimates.Count == 0)
            return new CostDeltaDto("Unavailable", fallbackReason, null, null, null, null);

        var calculated = estimates.Where(e => e.Status == CostStatus.Calculated).ToList();
        if (calculated.Count == 0)
            return new CostDeltaDto("Unavailable",
                "Estimates exist but none have reliable prices.", null, null, null, null);

        // Totals across mixed currencies would be meaningless — refuse instead of mislabeling.
        var currencies = calculated
            .Select(e => (e.Currency ?? string.Empty).Trim().ToUpperInvariant())
            .Where(c => c.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (currencies.Count > 1)
            return new CostDeltaDto("Unavailable",
                $"Estimates span multiple currencies ({string.Join(", ", currencies)}); refusing to sum.",
                null, null, null, null);

        var baseTotal = calculated.Where(e => e.ScenarioId == baselineId).Sum(e => e.Total);
        var altTotal = calculated.Where(e => e.ScenarioId == alternativeId).Sum(e => e.Total);
        return new CostDeltaDto("Calculated", null, baseTotal, altTotal, altTotal - baseTotal,
            currencies.SingleOrDefault() ?? "USD");
    }

    private async Task<Scenario> LoadScenarioAsync(Guid projectId, Guid id, string role, CancellationToken ct)
    {
        var scenario = await db.Scenarios.SingleOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ComparisonException.NotFound(id);
        if (scenario.ProjectId != projectId)
            throw ComparisonException.Invalid($"The {role} scenario does not belong to this project.");
        return scenario;
    }

    private async Task<(AnalysisRun Run, List<AreaValue> Values, Dictionary<string, double> Parameters)?>
        LinkedBaseRunAsync(Scenario scenario, CancellationToken ct)
    {
        if (scenario.BaseAnalysisRunId is null)
            return null;
        var run = await db.AnalysisRuns
            .Where(r => r.Id == scenario.BaseAnalysisRunId && r.Status == AnalysisStatus.Succeeded)
            .Include(r => r.Result)
            .SingleOrDefaultAsync(ct);
        if (run?.Result is null)
            return null;
        return (run, ReadResultValues(scenario, run),
            EligibleParameters(scenario, run));
    }

    private async Task<(AnalysisRun Run, List<AreaValue> Values, Dictionary<string, double> Parameters)?>
        LatestSucceededRunAsync(Scenario scenario, CancellationToken ct)
    {
        var run = await db.AnalysisRuns
            .Where(r => r.ScenarioId == scenario.Id && r.Status == AnalysisStatus.Succeeded)
            .OrderByDescending(r => r.CompletedAt)
            .ThenByDescending(r => r.CreatedAt)
            .Include(r => r.Result)
            .FirstOrDefaultAsync(ct);
        if (run?.Result is null)
            return null;
        return (run, ReadResultValues(scenario, run),
            EligibleParameters(scenario, run));
    }

    /// <summary>
    /// SC FR 015 / BR 09 / SC TC 013: result payloads are comparison evidence, so an absent,
    /// empty, malformed, or non-finite payload must fail the comparison instead of becoming
    /// empty/zero-valued success data. Reuses the Module 7 strict reader; Missing and Corrupt
    /// both map to the existing INVALID_COMPARISON contract.
    /// </summary>
    private static List<AreaValue> ReadResultValues(Scenario scenario, AnalysisRun run)
    {
        var status = AnalysisSnapshot.ReadAreaValuesStrict(run.Result!.ValuesJson, out var values);
        if (status == AnalysisSnapshot.ResultReadStatus.Valid)
            return values;

        var role = scenario.Kind == ScenarioKind.Baseline ? "Baseline" : "Alternative";
        throw ComparisonException.Invalid(
            $"{role} scenario '{scenario.Id}' has an unusable analysis result payload " +
            $"(analysis run '{run.Id}', {status.ToString().ToLowerInvariant()} result values). " +
            "Re-run the analysis to obtain current results.");
    }

    /// <summary>
    /// SC FR 011 / SC FR 018: a selected run is usable only when it is still current and its
    /// recorded input parameters semantically match the scenario's current parameters. Absent
    /// or malformed snapshots are never treated as a match. Rejection uses the existing
    /// INVALID_COMPARISON client-error path; no new status contract is introduced.
    /// </summary>
    private static Dictionary<string, double> EligibleParameters(Scenario scenario, AnalysisRun run)
    {
        var role = scenario.Kind == ScenarioKind.Baseline ? "Baseline" : "Alternative";
        if (!run.IsCurrent)
            throw NoCurrentAnalysis(role, scenario.Id, run.Id);
        if (!AnalysisSnapshot.TryExtractParameters(run.InputSnapshotJson, out var recorded))
            throw NoCurrentAnalysis(role, scenario.Id, run.Id);
        var current = AnalysisSnapshot.ReadParameterMap(scenario.ParametersJson);
        if (!AnalysisSnapshot.ParametersEqual(recorded, current))
            throw NoCurrentAnalysis(role, scenario.Id, run.Id);
        return recorded;
    }

    private static ComparisonException NoCurrentAnalysis(string role, Guid scenarioId, Guid runId) =>
        ComparisonException.Invalid(
            $"{role} scenario '{scenarioId}' has no successful current analysis matching its current input state " +
            $"(analysis run '{runId}' is stale or was produced from different parameters). Re-run the analysis.");

}
