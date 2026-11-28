using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Urbanova.Application.Analysis;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Domain;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.Entities;
using Urbanova.Domain.ValueObjects;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>
/// Analysis orchestration (Module 5 & Phase 7/8): ownership & RBAC → type registry →
/// readiness validation → valid file → geometry → engine → classification →
/// thermal zone grouping → traceable run + result in ONE SaveChanges (never partial-valid).
/// Idempotent on (project, InputHash) for the current successful run only: replays reuse a
/// current run, while an invalidated (stale) success triggers a fresh execution.
/// Scenario runs scope the hash with the scenario id.
/// Engine failures persist a Failed run, then surface ANALYSIS_FAILED.
/// </summary>
public sealed class AnalysisService(
    AppDbContext db,
    IProcessorRegistry registry,
    IFileStorage storage,
    IEnvironmentalAnalysisEngine engine,
    IEnvironmentalClassificationService classification,
    IOptions<HeatAnalysisOptions> heatOptions,
    IOptions<ClassificationOptions> classOptions,
    Urbanova.Application.Scenarios.ScenarioParameterCatalog parameterCatalog,
    IProjectAccessChecker accessChecker,
    IAnalysisRegistry analysisRegistry,
    IThermalZoneGroupingService thermalZoneGrouping) : IAnalysisService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// Exact SQL Server index that guards the deduplication identity. Only a unique violation
    /// naming this index is a recoverable lost race; any other unique violation is a defect.
    /// </summary>
    internal const string DeduplicationIndexName = "IX_AnalysisRuns_ProjectId_InputHash";
    public Task<IReadOnlyList<AnalysisTypeDescriptor>> GetSupportedTypesAsync(CancellationToken ct = default) =>
        Task.FromResult(analysisRegistry.GetAll());

    public async Task<AnalysisReadinessDto> CheckReadinessAsync(
        Guid ownerId, Guid projectId, string? analysisType, Guid? fileId,
        Dictionary<string, double>? parameters = null, CancellationToken ct = default)
    {
        var project = await db.Projects
            .Include(p => p.Site)
            .SingleOrDefaultAsync(p => p.Id == projectId, ct)
            ?? throw AnalysisException.NotFound("Project", projectId);

        if (!await accessChecker.CanViewAsync(ownerId, projectId, ct))
            throw AnalysisException.Forbidden();

        var type = string.IsNullOrWhiteSpace(analysisType) ? "HeatAnalysis" : analysisType.Trim();
        var descriptor = analysisRegistry.TryGet(type);

        var missingMandatory = new List<string>();
        var missingOptional = new List<string>();
        var validationErrors = new List<string>();
        var warnings = new List<string>();
        var assumptions = new List<string>();

        // 1. Validate analysis type (AE FR 001, BR 01)
        if (descriptor is null || descriptor.Status != AnalysisTypeStatus.Enabled)
        {
            missingMandatory.Add(
                $"Analysis type '{type}' is not enabled for the Phase 1 MVP. Status: {(descriptor?.Status.ToString() ?? "Unknown")}.");
        }

        // 2. Validate project site (AE FR 002)
        if (project.Site is null)
        {
            missingMandatory.Add("Project site definition is missing.");
        }
        else
        {
            if (project.Site.Latitude is null || project.Site.Longitude is null)
            {
                missingMandatory.Add("Project site coordinates (latitude and longitude) are missing.");
            }
            else
            {
                if (project.Site.Latitude < -90.0 || project.Site.Latitude > 90.0 ||
                    project.Site.Longitude < -180.0 || project.Site.Longitude > 180.0)
                {
                    validationErrors.Add(
                        $"Project site coordinates ({project.Site.Latitude}, {project.Site.Longitude}) exceed valid geographic bounds.");
                }
            }
        }

        // 3. Validate engineering file & geometry (AE FR 002, AE TC 003, AE TC 005)
        if (fileId.HasValue && fileId.Value != Guid.Empty)
        {
            var file = await db.EngineeringFiles.SingleOrDefaultAsync(f => f.Id == fileId.Value, ct);
            if (file is null || file.ProjectId != projectId)
            {
                missingMandatory.Add($"Specified engineering file '{fileId.Value}' was not found in project.");
            }
            else if (file.ValidationStatus != FileValidationStatus.Valid)
            {
                validationErrors.Add($"Engineering file '{file.FileName}' is not validated (current status: {file.ValidationStatus}).");
            }
            else
            {
                // Attempt geometry inspection
                try
                {
                    var processor = registry.FindByFormat(file.FormatDetected ?? "")
                        ?? registry.Find(file.FileName, file.ContentType);
                    if (processor is null)
                    {
                        validationErrors.Add($"Unsupported engineering file format '{file.FormatDetected}'.");
                    }
                    else
                    {
                        await using var stream = await storage.OpenReadAsync(file.StoragePath, ct);
                        var extraction = await processor.ExtractGeometryAsync(stream, file.FileName, ct);
                        if (!extraction.Success || extraction.Geometry is null || extraction.Geometry.Polygons.Count == 0)
                        {
                            validationErrors.Add("Engineering file contains no extractable 2D polygon geometry.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    validationErrors.Add($"Failed to read engineering file geometry: {ex.Message}");
                }
            }
        }
        else
        {
            var hasAnyValidFile = await db.EngineeringFiles
                .AnyAsync(f => f.ProjectId == projectId && f.ValidationStatus == FileValidationStatus.Valid, ct);
            if (!hasAnyValidFile)
            {
                missingMandatory.Add("A validated engineering file containing 2D polygon geometry is required.");
            }
        }

        // 4. Validate parameters: Distinguish genuine zero vs missing (BR 03, AE TC 007, AE TC 008)
        var paramsDict = parameters ?? [];
        CheckParameter(paramsDict, "vegetationCoverPct", 0.0, 100.0, 0.0, missingOptional, validationErrors, assumptions);
        CheckParameter(paramsDict, "albedo", 0.0, 1.0, 0.3, missingOptional, validationErrors, assumptions);
        CheckParameter(paramsDict, "shadingPct", 0.0, 100.0, 0.0, missingOptional, validationErrors, assumptions);

        // Check for invalid or unknown parameter keys
        foreach (var (k, v) in paramsDict)
        {
            if (double.IsNaN(v) || double.IsInfinity(v))
            {
                validationErrors.Add($"Parameter '{k}' contains a non-finite numerical value.");
            }
        }

        // 5. Scientific disclaimers & limitations (AE FR 014, BR 07, AE TC 024)
        warnings.Add("LandSurfaceTempProxy represents a 2D proxy calculation under assumed surface and environmental conditions.");
        warnings.Add("Thermal risk classifications indicate relative heat concern and do not constitute regulatory, legal, health, or engineering certifications (BR 07, AE TC 024).");

        bool isReady = missingMandatory.Count == 0 && validationErrors.Count == 0;

        return new AnalysisReadinessDto(
            ProjectId: projectId,
            AnalysisType: type,
            IsReady: isReady,
            MissingMandatoryInputs: missingMandatory,
            MissingOptionalInputs: missingOptional,
            ValidationErrors: validationErrors,
            Warnings: warnings,
            Assumptions: assumptions);
    }

    private static void CheckParameter(
        Dictionary<string, double> parameters,
        string key, double min, double max, double defaultVal,
        List<string> missingOptional, List<string> validationErrors, List<string> assumptions)
    {
        if (parameters.TryGetValue(key, out var val))
        {
            // AE TC 007: Genuine zero is preserved, not confused with missing
            if (double.IsNaN(val) || double.IsInfinity(val))
            {
                validationErrors.Add($"Parameter '{key}' has non-finite value.");
            }
            else if (val < min || val > max)
            {
                validationErrors.Add($"Parameter '{key}' value ({val}) is outside approved range [{min}, {max}].");
            }
        }
        else
        {
            // AE TC 008: Missing input is explicitly documented, not silently filled without record
            missingOptional.Add($"{key} (optional - default assumption: {defaultVal})");
            assumptions.Add($"{key} was not provided; using documented default assumption of {defaultVal}.");
        }
    }

    public async Task<(AnalysisRunResponse Response, bool IsNew)> RunAsync(
        Guid ownerId, Guid projectId, AnalyzeRequest request, CancellationToken ct = default)
    {
        var exists = await db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!exists)
            throw AnalysisException.NotFound("Project", projectId);

        if (!await accessChecker.CanEditAsync(ownerId, projectId, ct))
            throw AnalysisException.Forbidden();

        // AE FR 001, BR 01, AE TC 002: Verify requested analysis is enabled
        var analysisType = string.IsNullOrWhiteSpace(request.AnalysisType) ? "HeatAnalysis" : request.AnalysisType.Trim();
        if (!analysisRegistry.IsEnabled(analysisType))
            throw AnalysisException.UnsupportedAnalysisType(analysisType);

        // AE TC 013: Verify clustering method is approved
        if (!string.IsNullOrWhiteSpace(request.ClusteringMethod))
        {
            var cm = request.ClusteringMethod.Trim();
            if (!cm.Equals("Adjacency-UnionFind-v1", StringComparison.OrdinalIgnoreCase) &&
                !cm.Equals("UnionFind", StringComparison.OrdinalIgnoreCase))
            {
                throw AnalysisException.UnapprovedClusteringMethod(request.ClusteringMethod);
            }
        }

        var file = await db.EngineeringFiles.SingleOrDefaultAsync(f => f.Id == request.FileId, ct)
            ?? throw AnalysisException.NotFound("Engineering file", request.FileId);
        if (file.ProjectId != projectId)
            throw AnalysisException.NotFound("Engineering file", request.FileId);
        if (file.ValidationStatus != FileValidationStatus.Valid)
            throw AnalysisException.InvalidFile("file must validate successfully before analysis.");

        var parameters = new SortedDictionary<string, double>(
            request.Parameters ?? new Dictionary<string, double>(), StringComparer.Ordinal);
        ValidateParameters(parameters);

        return await ExecuteAsync(
            ownerId, projectId, file, parameters,
            scenarioId: null, analysisType, request.ClusteringMethod, ct);
    }

    public async Task<(AnalysisRunResponse Response, bool IsNew)> RunForScenarioAsync(
        Guid ownerId, Guid scenarioId, Guid? fileIdOverride, CancellationToken ct = default)
    {
        var scenario = await db.Scenarios.SingleOrDefaultAsync(s => s.Id == scenarioId, ct)
            ?? throw AnalysisException.NotFound("Scenario", scenarioId);

        var exists = await db.Projects.AnyAsync(p => p.Id == scenario.ProjectId, ct);
        if (!exists)
            throw AnalysisException.NotFound("Scenario", scenarioId);

        if (!await accessChecker.CanEditAsync(ownerId, scenario.ProjectId, ct))
            throw AnalysisException.Forbidden();

        var parameters = new SortedDictionary<string, double>(
            JsonSerializer.Deserialize<Dictionary<string, double>>(scenario.ParametersJson) ?? [],
            StringComparer.Ordinal);
        ValidateParameters(parameters);

        Guid fileId = fileIdOverride ?? Guid.Empty;
        if (fileId == Guid.Empty)
        {
            EngineeringFile? baseFile = null;
            if (scenario.BaseAnalysisRunId is not null)
            {
                var baseRun = await db.AnalysisRuns.SingleOrDefaultAsync(r => r.Id == scenario.BaseAnalysisRunId, ct);
                if (baseRun?.EngineeringFileId is not null)
                    baseFile = await db.EngineeringFiles.SingleOrDefaultAsync(f => f.Id == baseRun.EngineeringFileId, ct);
            }
            if (baseFile is null)
                throw AnalysisException.InvalidFile("scenario has no baseline analysis file; provide fileId.");
            fileId = baseFile.Id;
        }

        var file = await db.EngineeringFiles.SingleOrDefaultAsync(f => f.Id == fileId, ct)
            ?? throw AnalysisException.NotFound("Engineering file", fileId);
        if (file.ProjectId != scenario.ProjectId)
            throw AnalysisException.NotFound("Engineering file", fileId);
        if (file.ValidationStatus != FileValidationStatus.Valid)
            throw AnalysisException.InvalidFile("file must validate successfully before analysis.");

        return await ExecuteAsync(
            ownerId, scenario.ProjectId, file, parameters,
            scenarioId, analysisType: "HeatAnalysis", clusteringMethod: null, ct);
    }

    public async Task<IReadOnlyList<AnalysisRunResponse>> ListRunsAsync(
        Guid ownerId, Guid projectId, CancellationToken ct = default)
    {
        var exists = await db.Projects.AnyAsync(p => p.Id == projectId, ct);
        if (!exists)
            throw AnalysisException.NotFound("Project", projectId);

        if (!await accessChecker.CanViewAsync(ownerId, projectId, ct))
            throw AnalysisException.Forbidden();

        var runs = await db.AnalysisRuns
            .Include(r => r.Result)
            .Where(r => r.ProjectId == projectId && r.Status == AnalysisStatus.Succeeded)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);

        return runs.Select(r => MapResponse(r)).ToList();
    }

    /// <summary>Shared pipeline: geometry → hashes → idempotent run. Direct-run hash inputs
    /// are frozen (scenario segment appended only for scenario runs).</summary>
    private async Task<(AnalysisRunResponse Response, bool IsNew)> ExecuteAsync(
        Guid ownerId, Guid projectId, EngineeringFile file,
        SortedDictionary<string, double> parameters, Guid? scenarioId,
        string analysisType, string? clusteringMethod,
        CancellationToken ct)
    {
        var processor = registry.FindByFormat(file.FormatDetected ?? "")
            ?? registry.Find(file.FileName, file.ContentType)
            ?? throw AnalysisException.InvalidFile($"unsupported format '{file.FormatDetected}'.");

        await using var stream = await storage.OpenReadAsync(file.StoragePath, ct);
        var extraction = await processor.ExtractGeometryAsync(stream, file.FileName, ct);
        if (!extraction.Success || extraction.Geometry is null)
            throw AnalysisException.GeometryFailed(extraction.Errors);
        var geometry = await processor.NormalizeGeometryAsync(extraction.Geometry, ct);

        // AE TC 005 / AE TC 006: Verify geometry has valid coordinates
        if (geometry.Polygons.Count == 0)
            throw AnalysisException.GeometryFailed(["Geometry extraction produced zero polygons."]);

        var heat = heatOptions.Value;
        var configSnapshot = JsonSerializer.Serialize(new
        {
            heat.Metric, heat.Unit, heat.Method, heat.MethodVersion, heat.ConfigVersion,
            heat.BaseTemperatureC, heat.VegCoolingPerPct, heat.ShadingCoolingPerPct,
            heat.AlbedoReference, heat.AlbedoSensitivity,
            acceptableBelow = classOptions.Value.AcceptableBelow,
            moderateBelow = classOptions.Value.ModerateBelow,
            clusteringMethod = clusteringMethod ?? ThermalZoneGroupingService.ApprovedMethod,
        }, JsonOptions);

        var geometryHash = Hash(JsonSerializer.Serialize(new
        {
            geometry.Crs,
            Polygons = geometry.Polygons.Select(p => p.Rings.Select(r => r.Select(pt => new[] { pt.X, pt.Y }))),
        }));

        // Scenario segment appended only for scenario runs: direct-run hashes are frozen.
        var inputHash = scenarioId is null
            ? Hash(JsonSerializer.Serialize(new
            {
                analysisType,
                engine = engine.EngineName,
                engineVersion = engine.EngineVersion,
                configVersion = heat.ConfigVersion,
                fileHash = file.HashSha256,
                geometryHash,
                parameters,
            }))
            : Hash(JsonSerializer.Serialize(new
            {
                analysisType,
                engine = engine.EngineName,
                engineVersion = engine.EngineVersion,
                configVersion = heat.ConfigVersion,
                fileHash = file.HashSha256,
                geometryHash,
                parameters,
                scenario = scenarioId,
            }));

        // Reuse only a successful run that is still current. A successful but stale run is
        // historical evidence: it must not satisfy a new request (recovery would dead-end).
        var existingId = await db.AnalysisRuns
            .Where(r => r.ProjectId == projectId && r.InputHash == inputHash
                && r.Status == AnalysisStatus.Succeeded && r.IsCurrent)
            .Select(r => (Guid?)r.Id)
            .SingleOrDefaultAsync(ct);
        if (existingId is not null)
            return (await LoadAsync(ownerId, existingId.Value, ct), false);

        var inputSnapshot = JsonSerializer.Serialize(new
        {
            analysisType,
            fileId = file.Id, fileHash = file.HashSha256, geometryHash,
            format = file.FormatDetected, parameters,
        }, JsonOptions);

        var now = DateTimeOffset.UtcNow;
        var run = new AnalysisRun
        {
            ProjectId = projectId,
            EngineeringFileId = file.Id,
            ScenarioId = scenarioId,
            AnalysisType = analysisType,
            EngineName = engine.EngineName,
            EngineVersion = engine.EngineVersion,
            ConfigVersion = heat.ConfigVersion,
            ConfigSnapshotJson = configSnapshot,
            InputSnapshotJson = inputSnapshot,
            InputHash = inputHash,
            Status = AnalysisStatus.Running,
            StartedAt = now,
            CreatedBy = ownerId,
            IsCurrent = true,
        };
        db.AnalysisRuns.Add(run);

        try
        {
            var engineResult = await engine.AnalyzeAsync(
                new AnalysisInput(projectId, geometry, parameters), ct);
            var classified = engineResult.Values
                .Select(v => new AreaValue(v.PolygonIndex, v.Area, v.Value, classification.Classify(v.Value)))
                .ToList();
            var summary = classification.Summarize(classified.Select(v => v.Value));

            // Group thermal findings into zones (AE FR 008, AE TC 013, AE TC 014)
            var thermalZones = thermalZoneGrouping.GroupThermalZones(
                classified, geometry, clusteringMethod);

            // Build explicit warnings and assumptions (AE FR 014, AE FR 018, BR 06, BR 07, AE TC 024)
            var warnings = new List<string>
            {
                "LandSurfaceTempProxy represents a 2D proxy calculation under assumed surface and environmental conditions.",
                "Thermal risk classifications indicate relative heat concern and do not constitute regulatory, legal, health, or engineering certifications (BR 07, AE TC 024)."
            };

            var assumptions = new List<string>();
            RecordAssumption(parameters, "vegetationCoverPct", heat.DefaultVegetationCoverPct, "%", assumptions);
            RecordAssumption(parameters, "albedo", heat.DefaultAlbedo, "unitless", assumptions);
            RecordAssumption(parameters, "shadingPct", heat.DefaultShadingPct, "%", assumptions);

            run.Status = AnalysisStatus.Succeeded;
            run.CompletedAt = DateTimeOffset.UtcNow;
            run.Result = new AnalysisResult
            {
                AnalysisRunId = run.Id,
                Metric = engineResult.Metric,
                Unit = engineResult.Unit,
                ValuesJson = JsonSerializer.Serialize(classified.Select(v => new
                {
                    polygonIndex = v.PolygonIndex, area = v.Area, value = v.Value,
                    classification = v.Classification.ToString(),
                }), JsonOptions),
                ClassificationSummaryJson = JsonSerializer.Serialize(new
                {
                    acceptable = summary[ProblemClass.Acceptable],
                    moderate = summary[ProblemClass.Moderate],
                    problemArea = summary[ProblemClass.ProblemArea],
                }, JsonOptions),
                ThermalZonesJson = JsonSerializer.Serialize(thermalZones, JsonOptions),
                WarningsJson = JsonSerializer.Serialize(warnings, JsonOptions),
                AssumptionsJson = JsonSerializer.Serialize(assumptions, JsonOptions),
                IsEstimated = engineResult.IsEstimated,
                MethodProvenance = engineResult.MethodProvenance,
                CreatedBy = ownerId,
            };

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (IsDeduplicationUniqueViolation(ex))
            {
                // Lost the insert race against an identical request: the filtered unique
                // index on (ProjectId, InputHash, Succeeded, current) rejected us, so replay
                // the current successful winner. Never resolve a conflict to a stale row.
                db.ChangeTracker.Clear();
                var winnerId = await db.AnalysisRuns
                    .Where(r => r.ProjectId == projectId && r.InputHash == inputHash
                        && r.Status == AnalysisStatus.Succeeded && r.IsCurrent)
                    .Select(r => (Guid?)r.Id)
                    .SingleOrDefaultAsync(ct);
                if (winnerId is not null)
                    return (await LoadAsync(ownerId, winnerId.Value, ct), false);

                // The filtered index guarantees a current successful winner whenever it fires,
                // so this is a defensive edge case (for example the winner was removed between
                // the collision and this lookup). The tracker was cleared above, so re-attach
                // the attempted run alone — never its result — as a Failed audit row before the
                // shared failure handler persists it. The original database exception is kept.
                PrepareFailedRunForPersistence(run);
                db.AnalysisRuns.Add(run);
                throw;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never partial-valid: persist the failure, then report it. An AnalysisException keeps
            // its own ErrorCode and is rethrown unchanged; anything else surfaces as ANALYSIS_FAILED.
            PrepareFailedRunForPersistence(run);
            // The deduplication handler clears the tracker before its no-winner path re-adds the
            // run. Re-add here for any other path that detached it, so persisting the Failed
            // audit row is never a silent no-op.
            if (db.Entry(run).State == EntityState.Detached)
                db.AnalysisRuns.Add(run);

            run.ErrorCode = (ex is AnalysisException analysisException)
                ? analysisException.ErrorCode
                : "ANALYSIS_FAILED";

            await db.SaveChangesAsync(ct);

            if (ex is AnalysisException)
                throw;
            throw AnalysisException.Failed(ex.Message, ex);
        }

        return (await LoadAsync(ownerId, run.Id, ct), true);
    }

    private static void RecordAssumption(
        SortedDictionary<string, double> parameters,
        string key, double defaultVal, string unit, List<string> assumptions)
    {
        if (parameters.TryGetValue(key, out var val))
        {
            assumptions.Add($"Parameter '{key}' explicitly supplied: {val} {unit}.");
        }
        else
        {
            assumptions.Add($"Parameter '{key}' not provided; applied documented default assumption: {defaultVal} {unit}.");
        }
    }

    public async Task<AnalysisRunResponse> GetAsync(Guid ownerId, Guid runId, CancellationToken ct = default) =>
        await LoadAsync(ownerId, runId, ct);

    private async Task<AnalysisRunResponse> LoadAsync(Guid ownerId, Guid runId, CancellationToken ct)
    {
        var run = await db.AnalysisRuns
            .Include(r => r.Result)
            .SingleOrDefaultAsync(r => r.Id == runId, ct)
            ?? throw AnalysisException.NotFound("Analysis run", runId);

        var exists = await db.Projects.AnyAsync(p => p.Id == run.ProjectId, ct);
        if (!exists)
            throw AnalysisException.NotFound("Analysis run", runId);

        if (!await accessChecker.CanViewAsync(ownerId, run.ProjectId, ct))
            throw AnalysisException.Forbidden();

        if (run.Result is null)
            throw AnalysisException.Failed("run has no result.");

        return MapResponse(run);
    }

    private static AnalysisRunResponse MapResponse(AnalysisRun run)
    {
        var values = JsonSerializer.Deserialize<List<AreaValueDto>>(run.Result!.ValuesJson, JsonOptions) ?? [];
        var summary = JsonSerializer.Deserialize<Dictionary<string, int>>(
            run.Result.ClassificationSummaryJson ?? "{}", JsonOptions) ?? [];

        var thermalZones = !string.IsNullOrWhiteSpace(run.Result.ThermalZonesJson)
            ? JsonSerializer.Deserialize<List<ThermalZoneDto>>(run.Result.ThermalZonesJson, JsonOptions)
            : [];

        var warnings = !string.IsNullOrWhiteSpace(run.Result.WarningsJson)
            ? JsonSerializer.Deserialize<List<string>>(run.Result.WarningsJson, JsonOptions)
            : [];

        var assumptions = !string.IsNullOrWhiteSpace(run.Result.AssumptionsJson)
            ? JsonSerializer.Deserialize<List<string>>(run.Result.AssumptionsJson, JsonOptions)
            : [];

        return new AnalysisRunResponse(
            RunId: run.Id,
            ProjectId: run.ProjectId,
            FileId: run.EngineeringFileId,
            ScenarioId: run.ScenarioId,
            Status: run.Status.ToString(),
            EngineName: run.EngineName,
            EngineVersion: run.EngineVersion,
            ConfigVersion: run.ConfigVersion,
            InputHash: run.InputHash,
            Metric: run.Result.Metric,
            Unit: run.Result.Unit,
            IsEstimated: run.Result.IsEstimated,
            Values: values,
            ClassificationSummary: summary,
            CreatedAt: run.CreatedAt,
            AnalysisType: string.IsNullOrWhiteSpace(run.AnalysisType) ? "HeatAnalysis" : run.AnalysisType,
            IsCurrent: run.IsCurrent,
            ThermalZones: thermalZones,
            Warnings: warnings,
            Assumptions: assumptions,
            CompletedAt: run.CompletedAt);
    }

    /// <summary>Re-scopes catalog errors (ScenarioException) to analysis semantics.</summary>
    private void ValidateParameters(SortedDictionary<string, double> parameters)
    {
        try
        {
            parameterCatalog.Validate(parameters);
        }
        catch (Urbanova.Application.Scenarios.ScenarioException ex)
        {
            throw new AnalysisException(ex.ErrorCode, ex.Message, ex);
        }
    }

    /// <summary>
    /// True only for the database-enforced deduplication collision — SQL Server 2601/2627
    /// naming <see cref="DeduplicationIndexName"/>, including wrapped exceptions. Every other
    /// unique violation (another index, a primary key) is a defect and must surface rather than
    /// masquerade as a lost race/replay.
    /// </summary>
    internal static bool IsDeduplicationUniqueViolation(DbUpdateException ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is not SqlException sql)
                continue;

            foreach (SqlError error in sql.Errors)
            {
                if (error.Number is not (2601 or 2627))
                    continue;

                // SQL Server names the violated index/constraint inside the message, always
                // delimited by single quotes:
                //   2601: "... with unique index 'IX_Name'."
                //   2627: "Violation of UNIQUE KEY constraint 'IX_Name'."
                // Matching the complete delimited identifier — not a bare substring — prevents a
                // different index whose name merely extends this one from being misclassified.
                if (MentionsDelimitedIdentifier(error.Message, DeduplicationIndexName))
                    return true;
            }
        }

        return false;
    }

    private static bool MentionsDelimitedIdentifier(string message, string identifier) =>
        message.Contains($"'{identifier}'", StringComparison.Ordinal)
        || message.Contains($"\"{identifier}\"", StringComparison.Ordinal)
        || message.Contains($"[{identifier}]", StringComparison.Ordinal);

    /// <summary>
    /// Converts the attempted run (tracked or freshly detached after a cleared race) into the
    /// established Failed-run audit shape: not current, no result, completed now, and insertable
    /// without a stale concurrency token.
    /// </summary>
    private void PrepareFailedRunForPersistence(AnalysisRun run)
    {
        run.Status = AnalysisStatus.Failed;
        run.IsCurrent = false;
        run.CompletedAt = DateTimeOffset.UtcNow;
        // A failed run must never carry a result: the graph was never committed, and replaying
        // it would persist partial-valid evidence for an execution that did not succeed. Detach
        // any tracked result graph so it cannot be inserted alongside the Failed audit row.
        if (run.Result is not null)
        {
            var result = run.Result;
            run.Result = null;
            var trackedResult = db.ChangeTracker.Entries<AnalysisResult>()
                .FirstOrDefault(entry => ReferenceEquals(entry.Entity, result));
            if (trackedResult is not null)
                trackedResult.State = EntityState.Detached;
        }
        // The row is (re)inserted; a token left over from the rejected insert must not be sent.
        run.RowVersion = null;
    }

    private static string Hash(string text)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
