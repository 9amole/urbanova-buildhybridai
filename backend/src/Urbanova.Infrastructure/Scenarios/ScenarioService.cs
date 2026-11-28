using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Urbanova.Application.Analysis;
using Urbanova.Application.Scenarios;
using Urbanova.Domain;
using Urbanova.Domain.BusinessRules;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Analysis;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Scenarios;

/// <summary>
/// Scenario use cases (Phase 8). Owner & RBAC-scoped throughout. Baselines lock at creation
/// (never silently overwritten); alternatives inherit via <see cref="ScenarioRules"/>
/// with request parameters merged over the baseline's. Updates bump Version with
/// RowVersion concurrency. Analyze delegates to the shared analysis pipeline.
/// </summary>
public sealed class ScenarioService(
    AppDbContext db,
    IValidator<CreateScenarioRequest> createValidator,
    IValidator<UpdateScenarioRequest> updateValidator,
    ScenarioParameterCatalog parameterCatalog,
    IAnalysisService analysis,
    ILogger<ScenarioService> logger,
    IProjectAccessChecker accessChecker,
    IServiceScopeFactory scopeFactory) : IScenarioService
{
    public async Task<ScenarioResponse> CreateAsync(
        Guid ownerId, Guid projectId, CreateScenarioRequest request, CancellationToken ct = default)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            throw ScenarioException.Invalid(string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)));

        var exists = await db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!exists)
            throw ScenarioException.Invalid($"Project '{projectId}' was not found.");

        if (!await accessChecker.CanEditAsync(ownerId, projectId, ct))
            throw ScenarioException.Forbidden();

        // Start from the baseline run's preserved inputs when linked.
        var parameters = new Dictionary<string, double>(StringComparer.Ordinal);
        Guid? baseRunId = null;
        if (request.BaseAnalysisRunId is not null)
        {
            var run = await db.AnalysisRuns.SingleOrDefaultAsync(r => r.Id == request.BaseAnalysisRunId, ct);
            if (run is null || run.ProjectId != projectId)
                throw ScenarioException.Invalid($"Baseline analysis run '{request.BaseAnalysisRunId}' was not found in this project.");
            baseRunId = run.Id;
            if (!AnalysisSnapshot.TryExtractParameters(run.InputSnapshotJson, out var snapshotParams))
                logger.LogWarning("Ignoring corrupt input snapshot on analysis run {RunId}; starting from empty parameters.", run.Id);
            foreach (var (k, v) in snapshotParams)
                parameters[k] = v;
        }

        if (request.ParentScenarioId is null)
        {
            ProjectRules.ValidateName(request.Name);
            if (request.Parameters is not null)
                foreach (var (k, v) in request.Parameters)
                    parameters[k] = v;

            // Schema validation: keys must belong to the approved catalog with values in range.
            parameterCatalog.Validate(parameters);

            // A project has at most one Baseline (SC FR 002 / BR 02): creation is serialized
            // against the project row, so the duplicate check and insert are one critical section.
            return await CreateBaselineAsync(
                ownerId, projectId, request.Name.Trim(), baseRunId, parameters, ct);
        }

        var parent = await db.Scenarios.SingleOrDefaultAsync(s => s.Id == request.ParentScenarioId, ct);
        if (parent is null || parent.ProjectId != projectId)
            throw ScenarioException.Invalid($"Parent baseline scenario '{request.ParentScenarioId}' was not found in this project.");
        if (parent.Kind != ScenarioKind.Baseline)
            throw ScenarioException.Invalid("Alternative scenarios can only branch from a Baseline scenario.");

        var scenario = ScenarioRules.CreateAlternative(parent, request.Name);
        // Merge order: parent params → linked run params → request params win.
        // (`parameters` already holds the linked run's preserved inputs from above.)
        var merged = JsonSerializer.Deserialize<Dictionary<string, double>>(parent.ParametersJson) ?? [];
        foreach (var (k, v) in parameters)
            merged[k] = v;
        if (request.Parameters is not null)
            foreach (var (k, v) in request.Parameters)
                merged[k] = v;
        scenario.ParametersJson = JsonSerializer.Serialize(merged);
        scenario.BaseAnalysisRunId = baseRunId ?? parent.BaseAnalysisRunId;

        // Schema validation: keys must belong to the approved catalog with values in range.
        parameterCatalog.Validate(
            JsonSerializer.Deserialize<Dictionary<string, double>>(scenario.ParametersJson) ?? []);

        db.Scenarios.Add(scenario);
        await db.SaveChangesAsync(ct);
        return await LoadAsync(scenario.Id, ct);
    }

    /// <summary>
    /// Serializes Baseline creation per project. The authoritative Projects row is re-read with
    /// <c>UPDLOCK, HOLDLOCK</c> so a concurrent baseline creation waits for this transaction and
    /// then observes it; a deleted project cannot receive an insert. The duplicate check runs
    /// only while that lock is held, and the lock lives until the insert commits or rolls back.
    /// </summary>
    private async Task<ScenarioResponse> CreateBaselineAsync(
        Guid ownerId,
        Guid projectId,
        string name,
        Guid? baseRunId,
        Dictionary<string, double> parameters,
        CancellationToken ct)
    {
        var parametersJson = JsonSerializer.Serialize(parameters);
        Guid scenarioId = Guid.Empty;

        // A retry must replay the whole lock → check → insert sequence; each attempt therefore
        // uses a fresh AppDbContext (and transaction) from a new scope, exactly as the scenario
        // update path does, instead of reusing tracked state from the failed attempt.
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            using var writeScope = scopeFactory.CreateScope();
            var writeDb = writeScope.ServiceProvider.GetRequiredService<AppDbContext>();

            await using var tx = await writeDb.Database.BeginTransactionAsync(ct);

            // Only this project is locked (the lock is a range/update lock on its row), never the
            // whole Projects or Scenarios table. Parameterized, never string-concatenated.
            var lockedProject = await writeDb.Projects
                .FromSqlInterpolated($"""
                    SELECT * FROM Projects WITH (UPDLOCK, HOLDLOCK)
                    WHERE Id = {projectId}
                    """)
                .AsNoTracking()
                .Select(p => new { p.Id })
                .SingleOrDefaultAsync(ct);
            if (lockedProject is null)
                throw ScenarioException.Invalid($"Project '{projectId}' was not found.");

            var baselineExists = await writeDb.Scenarios
                .AnyAsync(s => s.ProjectId == projectId && s.Kind == ScenarioKind.Baseline, ct);
            if (baselineExists)
                throw ScenarioException.BaselineAlreadyExists();

            var baseline = new Scenario
            {
                ProjectId = projectId,
                BaseAnalysisRunId = baseRunId,
                Kind = ScenarioKind.Baseline,
                Name = name,
                ParametersJson = parametersJson,
                IsLocked = true, // baselines never silently overwritten (PRD §11)
                Version = 1,
                CreatedBy = ownerId,
            };
            writeDb.Scenarios.Add(baseline);
            await writeDb.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            scenarioId = baseline.Id;
        });

        // The write context is isolated; drop the read context's stale tracking.
        db.ChangeTracker.Clear();
        return await LoadAsync(scenarioId, ct);
    }

    public async Task<IReadOnlyList<ScenarioResponse>> ListAsync(Guid ownerId, Guid projectId, CancellationToken ct = default)
    {
        var exists = await db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!exists)
            throw ScenarioException.Invalid($"Project '{projectId}' was not found.");

        if (!await accessChecker.CanViewAsync(ownerId, projectId, ct))
            throw ScenarioException.Forbidden();

        var scenarios = await db.Scenarios
            .Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.Kind)
            .ThenBy(s => s.CreatedAt)
            .ToListAsync(ct);
        return [.. scenarios.Select(ToResponse)];
    }

    public async Task<ScenarioResponse> GetAsync(Guid ownerId, Guid scenarioId, CancellationToken ct = default)
    {
        var scenario = await db.Scenarios.SingleOrDefaultAsync(s => s.Id == scenarioId, ct)
            ?? throw ScenarioException.NotFound(scenarioId);
        await OwnsAsync(ownerId, scenario.ProjectId, scenarioId, ct);
        return ToResponse(scenario);
    }

    public async Task<ScenarioResponse> UpdateAsync(
        Guid ownerId, Guid scenarioId, UpdateScenarioRequest request, CancellationToken ct = default)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            throw ScenarioException.Invalid(string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)));

        var scenario = await db.Scenarios.SingleOrDefaultAsync(s => s.Id == scenarioId, ct)
            ?? throw ScenarioException.NotFound(scenarioId);

        if (!await accessChecker.CanEditAsync(ownerId, scenario.ProjectId, ct))
            throw ScenarioException.Forbidden();

        if (scenario.IsLocked)
            throw ScenarioException.Locked();

        string? newName = null;
        if (request.Name is not null)
        {
            ProjectRules.ValidateName(request.Name);
            newName = request.Name.Trim();
        }

        string? newParametersJson = null;
        var parametersChanged = false;
        if (request.Parameters is not null)
        {
            parameterCatalog.Validate(request.Parameters);
            // Semantic comparison: replacement remains replacement, but identical values
            // (regardless of JSON/dictionary key order) are not an input change (SC FR 011).
            var previous = AnalysisSnapshot.ReadParameterMap(scenario.ParametersJson);
            parametersChanged = !AnalysisSnapshot.ParametersEqual(previous, request.Parameters);
            newParametersJson = JsonSerializer.Serialize(request.Parameters);
        }

        // The scenario write and the stale-marking of its own prior successful runs must be
        // atomic (SC FR 011 / BR 07). A retry must replay the WHOLE operation: reusing this
        // context would be unsafe because SaveChanges accepts tracked state before commit, so
        // a rollback would leave no pending scenario UPDATE to replay. Each execution-strategy
        // attempt therefore gets a fresh AppDbContext (and transaction) from a new scope.
        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            await strategy.ExecuteAsync(async () =>
            {
                using var writeScope = scopeFactory.CreateScope();
                var writeDb = writeScope.ServiceProvider.GetRequiredService<AppDbContext>();

                await using var tx = await writeDb.Database.BeginTransactionAsync(ct);
                var target = await writeDb.Scenarios.SingleAsync(s => s.Id == scenarioId, ct);

                // Optimistic concurrency: caller's RowVersion must match DB for every attempt.
                writeDb.Entry(target).Property(s => s.RowVersion).OriginalValue = request.RowVersion;

                if (newName is not null)
                    target.Name = newName;
                if (newParametersJson is not null)
                    target.ParametersJson = newParametersJson;
                target.Version += 1;

                await writeDb.SaveChangesAsync(ct);
                if (parametersChanged)
                {
                    await writeDb.AnalysisRuns
                        .Where(r => r.ScenarioId == scenarioId
                            && r.Status == AnalysisStatus.Succeeded
                            && r.IsCurrent)
                        .ExecuteUpdateAsync(s => s.SetProperty(r => r.IsCurrent, false), ct);
                }
                await tx.CommitAsync(ct);
            });
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw ScenarioException.ConcurrencyConflict(ex);
        }

        // The write context is intentionally isolated; drop the read context's stale tracking.
        db.ChangeTracker.Clear();
        return await LoadAsync(scenarioId, ct);
    }

    public async Task<(AnalysisRunResponse Response, bool IsNew)> AnalyzeAsync(
        Guid ownerId, Guid scenarioId, AnalyzeScenarioRequest request, CancellationToken ct = default)
    {
        var scenario = await db.Scenarios.SingleOrDefaultAsync(s => s.Id == scenarioId, ct)
            ?? throw ScenarioException.NotFound(scenarioId);
        await OwnsAsync(ownerId, scenario.ProjectId, scenarioId, ct);

        try
        {
            return await analysis.RunForScenarioAsync(ownerId, scenarioId, request.FileId, ct);
        }
        catch (AnalysisException ex) when (ex.ErrorCode is "NOT_FOUND" or "FORBIDDEN")
        {
            // Re-scope analysis errors to scenario semantics without leaking (inner keeps the cause).
            throw ex.ErrorCode == "NOT_FOUND"
                ? ScenarioException.NotFound(scenarioId, ex)
                : ScenarioException.Forbidden(ex);
        }
    }

    private async Task OwnsAsync(Guid ownerId, Guid projectId, Guid scenarioId, CancellationToken ct)
    {
        var exists = await db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!exists)
            throw ScenarioException.NotFound(scenarioId);

        if (!await accessChecker.CanViewAsync(ownerId, projectId, ct))
            throw ScenarioException.Forbidden();
    }

    private async Task<ScenarioResponse> LoadAsync(Guid id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        var scenario = await db.Scenarios.SingleAsync(s => s.Id == id, ct);
        return ToResponse(scenario);
    }

    private static ScenarioResponse ToResponse(Scenario s) => new(
        s.Id, s.ProjectId, s.Kind.ToString(), s.Name,
        JsonSerializer.Deserialize<Dictionary<string, double>>(s.ParametersJson) ?? [],
        s.IsLocked, s.Version, s.ParentScenarioId, s.BaseAnalysisRunId,
        s.RowVersion, s.CreatedAt, s.UpdatedAt);
}
