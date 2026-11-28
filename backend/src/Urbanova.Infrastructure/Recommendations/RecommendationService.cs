using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Urbanova.Application.Recommendations;
using Urbanova.Domain;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.Entities;
using Urbanova.Domain.Recommendations;
using Urbanova.Infrastructure.Analysis;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Recommendations;

/// <summary>
/// Generate-and-store recommendations (Phase 10). Run resolution: explicit runId, else the
/// project's newest current, succeeded, supported, result-bearing run. Rows are generated
/// once per immutable run and then returned as-is (insert-only) — stable rows keep identities
/// and linked CostEstimates intact across repeated reads and reports.
/// </summary>
public sealed class RecommendationService(
    AppDbContext db,
    IRecommendationEngine engine,
    IAnalysisRegistry analysisRegistry,
    ILogger<RecommendationService> logger,
    IProjectAccessChecker accessChecker) : IRecommendationService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public async Task<IReadOnlyList<RecommendationResponse>> GetForProjectAsync(
        Guid ownerId, Guid projectId, Guid? runId, CancellationToken ct = default)
    {
        var exists = await db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!exists)
            throw RecommendationException.NotFound(projectId);
        if (!await accessChecker.CanViewAsync(ownerId, projectId, ct))
            throw RecommendationException.Forbidden();

        var run = runId is not null
            ? await db.AnalysisRuns.Include(r => r.Result).SingleOrDefaultAsync(r => r.Id == runId, ct)
                ?? throw RecommendationException.NotFound(runId.Value)
            : await ResolveLatestEligibleRunAsync(projectId, ct);

        // Project ownership is what this check enforces. Recommendation/scenario/cost
        // identity consistency is a separate costing concern (handled outside this PR),
        // so this is deliberately not claimed as full RE TC 038 coverage.
        if (run.ProjectId != projectId)
            throw RecommendationException.NotFound(run.Id);
        EnsureEligible(run);

        // Fail closed before reading cached rows: generation depends on the run's
        // recorded parameters. A missing/corrupt snapshot is NOT an empty parameter
        // set, so no impact calculation, persisted recommendation, or cached set may
        // be presented as the answer for this run (RE BR 17, RE FR 002/026). For
        // implicit selection this validates the newest basic-eligible run and never
        // substitutes an older run when the payload is unusable.
        var snapshotStatus = AnalysisSnapshot.ReadParametersStrict(
            run.InputSnapshotJson, out var parameters);
        if (snapshotStatus != AnalysisSnapshot.ParameterReadStatus.Valid)
        {
            logger.LogWarning(
                "Rejecting analysis run {RunId}: input snapshot read status {Status}.",
                run.Id, snapshotStatus);
            throw RecommendationException.UnusableAnalysis(
                run.Id,
                snapshotStatus == AnalysisSnapshot.ParameterReadStatus.Missing
                    ? "the run has no recorded input parameters and must be re-analysed"
                    : "the run's input snapshot is malformed and must be re-analysed");
        }

        // Idempotent read: AnalysisRuns are immutable, so rows already stored for
        // this run are the answer. Returning them preserves Recommendation identities
        // and linked CostEstimates (a delete/recreate would orphan estimates through
        // the SET NULL FKs and churn ids on every read and every report). The result
        // payload is validated first so a cached set cannot outlive a corrupt result.
        var resultStatus = AnalysisSnapshot.ReadAreaValuesStrict(
            run.Result!.ValuesJson, out var values);
        if (resultStatus != AnalysisSnapshot.ResultReadStatus.Valid)
        {
            logger.LogWarning(
                "Rejecting analysis run {RunId}: result values read status {Status}.",
                run.Id, resultStatus);
            throw RecommendationException.UnusableAnalysis(
                run.Id,
                resultStatus == AnalysisSnapshot.ResultReadStatus.Missing
                    ? "the run has no stored result values and must be re-analysed"
                    : "the run's result data is invalid and must be re-analysed");
        }

        var existing = await db.Recommendations
            .Where(r => r.AnalysisRunId == run.Id)
            .Include(r => r.RecommendationRule)
            .Include(r => r.CostEstimate)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(ct);
        if (existing.Count > 0)
            return [.. existing.Select(ToResponse)];

        var generated = await engine.GenerateAsync(new RecommendationInput(
            projectId, run.Id, run.ScenarioId,
            values,
            parameters), ct);

        // Resolve every cited rule before writing anything: an unknown or inactive
        // rule blocks the whole set with NO_EVIDENCE (PRD v0.2 §6) — never stored
        // as an unvalidated recommendation. One batched lookup; Code is unique-indexed.
        var codes = generated.Select(g => g.RuleCode).Distinct(StringComparer.Ordinal).ToList();
        var ruleRows = await db.RecommendationRules
            .Where(r => codes.Contains(r.Code))
            .ToListAsync(ct);
        var rules = ruleRows.ToDictionary(r => r.Code, StringComparer.Ordinal);
        foreach (var code in codes)
        {
            if (!rules.TryGetValue(code, out var rule) || !rule.IsActive)
                throw RecommendationException.NoEvidence(code);
        }

        // Insert-only generation: rows are created once per immutable run and never
        // replaced, so identities and cost links stay stable across repeated reads
        // and reports. Runs inside the execution strategy (EnableRetryOnFailure
        // forbids raw transactions); re-checks inside the transaction, and the unique
        // (AnalysisRunId, PolygonIndex) index closes the concurrent first-writer race:
        // the loser's insert is rejected and the winner's rows are returned below.
        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            await strategy.ExecuteAsync(async () =>
            {
                await using var tx = await db.Database.BeginTransactionAsync(ct);
                var current = await db.Recommendations
                    .Where(r => r.AnalysisRunId == run.Id)
                    .Select(r => r.Id)
                    .ToListAsync(ct);
                if (current.Count == 0)
                {
                    foreach (var g in generated)
                    {
                        db.Recommendations.Add(new Recommendation
                        {
                            ProjectId = projectId,
                            AnalysisRunId = run.Id,
                            ScenarioId = run.ScenarioId,
                            RecommendationRuleId = rules[g.RuleCode].Id,
                            Problem = g.Problem,
                            Cause = g.Cause,
                            Intervention = g.Intervention,
                            ExpectedImpactJson = JsonSerializer.Serialize(g.ExpectedImpact, JsonOptions),
                            EvidenceSource = g.EvidenceSource,
                            EvidenceLevel = g.EvidenceLevel,
                            PolygonIndex = g.PolygonIndex,
                            Feasibility = g.Feasibility,
                            Confidence = g.Confidence,
                            CreatedBy = ownerId,
                        });
                    }
                    await db.SaveChangesAsync(ct);
                }
                await tx.CommitAsync(ct);
            });
        }
        catch (DbUpdateException)
        {
            // Lost the concurrent first-write race: the unique index rejected our rows.
            // Return the winner's set — unless nothing was written (an unrelated failure),
            // in which case the original error stands.
            db.ChangeTracker.Clear();
            if (!await db.Recommendations.AnyAsync(r => r.AnalysisRunId == run.Id, ct))
                throw;
        }

        var rows = await db.Recommendations
            .Where(r => r.AnalysisRunId == run.Id)
            .Include(r => r.RecommendationRule)
            .Include(r => r.CostEstimate)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync(ct);
        return [.. rows.Select(ToResponse)];
    }

    /// <summary>
    /// Implicit selection returns the <em>newest</em> run that passes basic eligibility:
    /// an enabled analysis type, successful status, a result row, and currentness
    /// (RE FR 001, RE BR 18). This method deliberately does not inspect the snapshot or
    /// result payload — that usability check belongs to the caller, which fails closed
    /// against this run instead of silently substituting an older current run.
    /// </summary>
    private async Task<AnalysisRun> ResolveLatestEligibleRunAsync(
        Guid projectId, CancellationToken ct)
    {
        var candidates = await db.AnalysisRuns
            .Where(r => r.ProjectId == projectId
                && r.Status == AnalysisStatus.Succeeded
                && r.IsCurrent
                && r.Result != null)
            .OrderByDescending(r => r.CompletedAt)
            .ThenByDescending(r => r.CreatedAt)
            .Include(r => r.Result)
            .ToListAsync(ct);

        return candidates.FirstOrDefault(r =>
                   AnalysisRunEligibility.Evaluate(analysisRegistry, r) == AnalysisRunIneligibility.None)
            ?? throw RecommendationException.NoAnalysis();
    }

    /// <summary>
    /// Basic run eligibility (supported type, successful status, result presence,
    /// currentness) applies equally to explicit and implicit selection: an explicit ID
    /// must not bypass it. Each failure keeps the existing NO_ANALYSIS contract but
    /// names the actual run state, so an explicit caller is never told the project has
    /// no analysis when the supplied run is the problem. Snapshot/result payload
    /// usability is validated separately by the caller.
    /// </summary>
    private void EnsureEligible(AnalysisRun run)
    {
        switch (AnalysisRunEligibility.Evaluate(analysisRegistry, run))
        {
            case AnalysisRunIneligibility.UnsupportedType:
                throw RecommendationException.UnsupportedAnalysis(run.AnalysisType);
            case AnalysisRunIneligibility.NotCurrent:
                throw RecommendationException.NoCurrentAnalysis(run.Id);
            case AnalysisRunIneligibility.NotSucceeded:
                throw RecommendationException.RunNotSucceeded(run.Id, run.Status);
            case AnalysisRunIneligibility.MissingResult:
                throw RecommendationException.MissingResult(run.Id);
        }
    }

    // AnalysisRunId stays nullable: the FK is SET NULL when a run is deleted, and
    // Guid.Empty would masquerade as a real run id.
    private static JsonElement? ParseImpact(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        using var doc = JsonDocument.Parse(json!);
        return doc.RootElement.Clone();
    }

    private static RecommendationResponse ToResponse(Recommendation r) => new(
        r.Id, r.ProjectId, r.AnalysisRunId, r.ScenarioId, r.PolygonIndex,
        r.Problem, r.Cause, r.Intervention,
        ParseImpact(r.ExpectedImpactJson),
        r.RecommendationRule?.Code, r.EvidenceSource, r.EvidenceLevel.ToString(), r.Feasibility, r.Confidence,
        ParseReferences(r.RecommendationRule?.ScientificReferencesJson),
        ToCost(r.CostEstimate));

    /// <summary>
    /// Truthful two-field cost summary from the persisted link. The stored
    /// <see cref="CostEstimate"/> row is the source of truth — never recalculated
    /// here. Unlinked or dangling links stay Unavailable; a linked Unavailable
    /// row never presents its Total of 0 as a confirmed price.
    /// </summary>
    private static RecommendationCostDto ToCost(CostEstimate? estimate) => estimate switch
    {
        { Status: CostStatus.Calculated } => new RecommendationCostDto("Calculated", null),
        { Status: CostStatus.Unavailable } => new RecommendationCostDto(
            "Unavailable", "Linked cost estimate has no reliable price yet."),
        _ => new RecommendationCostDto(
            "Unavailable", "No cost estimate linked to this recommendation yet."),
    };

    private static IReadOnlyList<string> ParseReferences(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
