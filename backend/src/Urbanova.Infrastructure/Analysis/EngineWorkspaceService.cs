using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;
using Urbanova.Application.EngineWorkspaces;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.Infrastructure.Analysis;

/// <summary>One analyse at a time per project (in-process; the engine's own 409 guards the job id).</summary>
internal sealed class EngineRunGate
{
    private readonly ConcurrentDictionary<Guid, byte> _running = new();

    public bool TryEnter(Guid projectId) => _running.TryAdd(projectId, 0);

    public void Exit(Guid projectId) => _running.TryRemove(projectId, out _);
}

/// <summary>
/// The stateful .NET side of the S20 engine (docs/ENGINE_WORKSPACE_API.md). Keeps designs, rules, the last run and
/// report metadata per project; calls the stateless engine for extraction, analysis and reports. The analyse path is
/// the E3/E4 code: <see cref="AiAnalyseMapper"/> → <see cref="IAiEngineAnalyseClient"/> → <see cref="AiResultNormalizer"/>.
/// </summary>
internal sealed class EngineWorkspaceService(
    IEngineWorkspaceStore store,
    IEngineServiceClient engine,
    IAiEngineAnalyseClient analyseClient,
    IAiEngineServiceProbe probe,
    IOptions<EngineWorkspaceOptions> options,
    EngineRunGate gate,
    EngineRetryPolicy retry,
    TimeProvider clock,
    ILogger<EngineWorkspaceService> logger) : IEngineWorkspaceService
{
    public const string Baseline = "baseline";
    public const string Alternative = "alternative";
    public const long MaxUploadBytes = 25L * 1024 * 1024; // the engine's URBANOVA_MAX_UPLOAD_MB

    internal static readonly IReadOnlyList<string> DefaultObjectives =
        ["main_concerns", "surface_heat", "shade", "planning_compliance", "compare_alternatives"];

    private static readonly string[] RuleStatuses = ["candidate", "verified", "rejected"];
    private static readonly string[] RuleOrigins = ["engine", "on_device", "in_cloud", "manual"];

    internal static readonly JsonSerializerOptions StoreJson = new(JsonSerializerDefaults.Web);

    /// <summary>The engine response re-serialised with every member kept (the engine's report needs <c>comparison: null</c>).</summary>
    private static readonly JsonSerializerOptions ResponseJson = new(AiContract2Json.WriteOptions)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private readonly EngineWorkspaceOptions _options = options.Value;

    // ================================================================== GET

    public async Task<EngineWorkspaceState> GetAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        var row = await store.LoadAsync(projectId, ct);
        return BuildState(project, row, await IsReadyAsync(ct));
    }

    // ================================================================== designs

    public async Task<EngineWorkspaceState> UploadPlanAsync(Guid projectId, EngineUpload file, string? epsg, string? design, CancellationToken ct = default)
    {
        var designId = string.IsNullOrWhiteSpace(design) ? Baseline : design.Trim();
        if (designId is not (Baseline or Alternative))
        {
            throw Rejected("design must be 'baseline' or 'alternative'.", "design");
        }

        if (epsg is { Length: > 0 } && !int.TryParse(epsg.Trim(), out _))
        {
            throw Rejected("epsg must be an EPSG code number, e.g. 32636.", "epsg");
        }

        var project = await RequireProjectAsync(projectId, ct);
        var site = RequireSite(project);
        var bytes = await ReadUploadAsync(file, ct);
        var requestId = NewRequestId("plan");

        var body = await retry.ExecuteAsync(
            (_, c) => engine.ExtractPlanAsync(file.FileName, file.ContentType, bytes, SiteJson(site), epsg, _options.TenantId, requestId, c), ct);

        if (!body.TryGetProperty("features", out var features) || !IsFeatureCollection(features))
        {
            throw new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 502, "The engine's extract-plan answer has no FeatureCollection.");
        }

        var now = clock.GetUtcNow();
        var saved = await store.UpdateAsync(projectId, row =>
        {
            var designs = ReadDesigns(row);
            designs.RemoveAll(d => d.Id == designId);
            designs.Add(new EngineDesign
            {
                Id = designId,
                Name = designId == Baseline ? "Baseline" : "Alternative",
                Kind = designId,
                Features = features.Clone(),
                Summary = body.TryGetProperty("summary", out var s) ? s.Clone() : null,
                Warnings = body.TryGetProperty("warnings", out var w) ? w.Clone() : null,
                UpdatedAt = now,
            });
            row.DesignsJson = Write(Order(designs));
        }, ct);

        return BuildState(project, saved, engineReady: true);
    }

    public async Task<EngineWorkspaceState> PutDesignAsync(Guid projectId, string designId, JsonElement features, CancellationToken ct = default)
    {
        if (designId is not (Baseline or Alternative))
        {
            throw new EngineWorkspaceException(EngineErrorCodes.NotFound, 404, "Only the designs 'baseline' and 'alternative' exist.");
        }

        if (!IsFeatureCollection(features))
        {
            throw Rejected("features must be a GeoJSON FeatureCollection with a features array.", "features");
        }

        if (features.GetProperty("features").GetArrayLength() > AiContract2.MaxFeaturesPerDesign)
        {
            throw Rejected($"A design may have at most {AiContract2.MaxFeaturesPerDesign} features.", "features", "features");
        }

        var project = await RequireProjectAsync(projectId, ct);
        var now = clock.GetUtcNow();
        var clone = features.Clone();
        var saved = await store.UpdateAsync(projectId, row =>
        {
            var designs = ReadDesigns(row);
            var existing = designs.FirstOrDefault(d => d.Id == designId);
            if (existing is null)
            {
                existing = new EngineDesign { Id = designId, Name = designId == Baseline ? "Baseline" : "Alternative", Kind = designId };
                designs.Add(existing);
            }

            existing.Features = clone;
            existing.UpdatedAt = now;
            row.DesignsJson = Write(Order(designs));
        }, ct);

        return BuildState(project, saved, await IsReadyAsync(ct));
    }

    public async Task<EngineWorkspaceState> DeleteAlternativeAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        var saved = await store.UpdateAsync(projectId, row =>
        {
            var designs = ReadDesigns(row);
            designs.RemoveAll(d => d.Id == Alternative);
            row.DesignsJson = Write(designs);
        }, ct);

        return BuildState(project, saved, await IsReadyAsync(ct));
    }

    // ================================================================== rules

    public async Task<EngineWorkspaceState> ExtractRulesAsync(Guid projectId, EngineUpload file, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        var bytes = await ReadUploadAsync(file, ct);
        var requestId = NewRequestId("rules");

        var body = await retry.ExecuteAsync(
            (_, c) => engine.ExtractRulesAsync(file.FileName, file.ContentType, bytes, _options.TenantId, requestId, c), ct);

        if (!body.TryGetProperty("candidates", out var candidates) || candidates.ValueKind != JsonValueKind.Array)
        {
            throw new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 502, "The engine's extract-rules answer has no candidates.");
        }

        var document = Path.GetFileName(file.FileName);
        var fresh = candidates.EnumerateArray().Select(c => CandidateToRule(c, document)).ToList();
        var extraction = new EngineRulesExtraction
        {
            Pages = body.TryGetProperty("pages", out var p) && p.TryGetInt32(out var pages) ? pages : null,
            PagesNotRead = Prop(body, "pages_not_read"),
            PagesReadByOcr = Prop(body, "pages_read_by_ocr"),
            Warnings = Prop(body, "warnings"),
            Conflicts = Prop(body, "conflicts"),
            Issues = Prop(body, "issues"),
            Document = document,
            RuleTypes = fresh.Select(r => r.RuleType).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal).ToList(),
            At = clock.GetUtcNow(),
        };

        var saved = await store.UpdateAsync(projectId, row =>
        {
            // Replace only the engine's own candidates that nobody reviewed; keep verified, rejected and other origins.
            var rules = Read<List<EngineRule>>(row.RulesJson) ?? [];
            rules.RemoveAll(r => r.Origin == "engine" && r.Status == "candidate");
            rules.AddRange(fresh);
            row.RulesJson = Write(rules);
            row.RulesExtractionJson = Write(extraction);
        }, ct);

        return BuildState(project, saved, engineReady: true);
    }

    public async Task<EngineWorkspaceState> PutRulesAsync(Guid projectId, IReadOnlyList<EngineRuleInput> rules, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var project = await RequireProjectAsync(projectId, ct);
        var current = await store.LoadAsync(projectId, ct);
        var extraction = Read<EngineRulesExtraction>(current?.RulesExtractionJson);
        var known = new HashSet<string>(Wire<AiContractRuleType>.Names, StringComparer.Ordinal);
        known.UnionWith(extraction?.RuleTypes ?? []);

        var validated = ValidateRules(rules, known);

        var saved = await store.UpdateAsync(projectId, row => row.RulesJson = Write(validated), ct);
        return BuildState(project, saved, await IsReadyAsync(ct));
    }

    internal static List<EngineRule> ValidateRules(IReadOnlyList<EngineRuleInput> rules, IReadOnlySet<string> knownTypes)
    {
        var errors = new List<EngineErrorDetail>();
        var result = new List<EngineRule>(rules.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var verifiedTypes = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < rules.Count; i++)
        {
            var input = rules[i];
            void Fail(string field, string msg) => errors.Add(new EngineErrorDetail(Loc("rules", i, field), msg));

            if (input is null)
            {
                Fail("rule", "A rule must be an object.");
                continue;
            }

            var ruleType = input.RuleType?.Trim() ?? string.Empty;
            if (!knownTypes.Contains(ruleType))
            {
                Fail("ruleType", $"Unknown rule type '{ruleType}'.");
            }

            double? value = null;
            if (input.Value is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } raw)
            {
                if (raw.ValueKind == JsonValueKind.Number && raw.TryGetDouble(out var d) && double.IsFinite(d))
                {
                    value = d;
                }
                else
                {
                    Fail("value", "value must be a number.");
                }
            }

            var status = string.IsNullOrWhiteSpace(input.Status) ? "candidate" : input.Status.Trim();
            if (!RuleStatuses.Contains(status))
            {
                Fail("status", "status must be candidate, verified or rejected.");
            }

            var origin = string.IsNullOrWhiteSpace(input.Origin) ? "manual" : input.Origin.Trim();
            if (!RuleOrigins.Contains(origin))
            {
                Fail("origin", "origin must be engine, on_device, in_cloud or manual.");
            }

            if (status == "verified")
            {
                if (value is null)
                {
                    Fail("value", "A verified rule needs a numeric value.");
                }

                if (!verifiedTypes.Add(ruleType))
                {
                    Fail("status", $"Only one rule of type '{ruleType}' may be verified.");
                }
            }

            if (input.Page is < 1)
            {
                Fail("page", "page must be 1 or more.");
            }

            var id = string.IsNullOrWhiteSpace(input.Id) ? NewRuleId() : input.Id.Trim();
            if (id.Length > 64 || !ids.Add(id))
            {
                Fail("id", "Rule ids must be unique and at most 64 characters.");
            }

            result.Add(new EngineRule
            {
                Id = id,
                RuleType = ruleType,
                Value = value,
                Unit = input.Unit,
                Page = input.Page,
                ExactText = input.ExactText,
                Document = input.Document,
                Origin = origin,
                Confidence = input.Confidence,
                Notes = input.Notes ?? [],
                Status = status,
            });
        }

        if (errors.Count > 0)
        {
            throw new EngineWorkspaceException(EngineErrorCodes.EngineRejected, 422, "Some rules are not valid.", details: errors);
        }

        return result;
    }

    // ================================================================== analyse

    public async Task<EngineWorkspaceState> AnalyseAsync(Guid projectId, IReadOnlyList<string>? objectives, CancellationToken ct = default)
    {
        var project = await RequireProjectAsync(projectId, ct);
        var site = RequireSite(project);
        var row = await store.LoadAsync(projectId, ct);
        var designs = ReadDesigns(row);
        var baseline = designs.FirstOrDefault(d => d.Id == Baseline)
            ?? throw new EngineWorkspaceException(EngineErrorCodes.NoDesign, 409, "Upload or draw the baseline design before running the analysis.");
        var alternative = designs.FirstOrDefault(d => d.Id == Alternative);
        var rules = Read<List<EngineRule>>(row?.RulesJson) ?? [];
        var parsedObjectives = ParseObjectives(objectives, hasAlternative: alternative is not null);

        if (!gate.TryEnter(projectId))
        {
            throw new EngineWorkspaceException(EngineErrorCodes.JobRunning, 409, "An analysis of this project is already running.");
        }

        try
        {
            var tenantId = _options.TenantId;
            var stopwatch = Stopwatch.StartNew();
            var (envelope, response, jobId, requestId) = await retry.ExecuteAsync(async (_, c) =>
            {
                // A fresh job id per attempt: a retried 504 must not collide with the engine's duplicate-job guard (409).
                var job = Guid.NewGuid();
                var reqId = "ws-" + job.ToString("N");
                var env = MapEnvelope(BuildMappingInput(tenantId, job, reqId, site, parsedObjectives, baseline, alternative, rules));
                var resp = await analyseClient.AnalyseAsync(env, reqId, c);
                return (env, resp, job, reqId);
            }, ct);
            stopwatch.Stop();

            try
            {
                AiResultNormalizer.Normalize(response, new AiResultNormalizationContext
                {
                    ExpectedTenantId = tenantId,
                    ExpectedJobId = jobId,
                    ExpectedRequestId = requestId,
                    ExpectedOutputPrefix = envelope.OutputPrefix,
                });
            }
            catch (AiResultNormalizationException exception)
            {
                logger.LogWarning(exception, "Engine analyse result for project {ProjectId} failed normalisation", projectId);
                throw new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 502,
                    "The engine's analyse result failed the backend checks: " + exception.Message, inner: exception);
            }

            var at = clock.GetUtcNow();
            var run = new StoredRun
            {
                At = at,
                RequestId = requestId,
                JobId = jobId,
                TenantId = tenantId,
                DurationMs = stopwatch.ElapsedMilliseconds,
                Status = Wire<AiContractAnalysisStatus>.Name(response.Result.Status),
                Request = JsonSerializer.SerializeToElement(envelope.Request, AiContract2Json.WriteOptions),
                Response = JsonSerializer.SerializeToElement(response, ResponseJson),
            };

            var saved = await store.UpdateAsync(projectId, r =>
            {
                r.LastRunJson = Write(run);
                r.LastRunAt = at;
                r.ReportsJson = null; // reports belong to the previous run
            }, ct);

            return BuildState(project, saved, engineReady: true);
        }
        finally
        {
            gate.Exit(projectId);
        }
    }

    internal static List<AiContractObjective> ParseObjectives(IReadOnlyList<string>? objectives, bool hasAlternative)
    {
        var useDefault = objectives is null || objectives.Count == 0;
        var names = useDefault
            ? DefaultObjectives.Where(o => hasAlternative || o != "compare_alternatives").ToList()
            : objectives!.ToList();

        var errors = new List<EngineErrorDetail>();
        var parsed = new List<AiContractObjective>();
        for (var i = 0; i < names.Count; i++)
        {
            if (Wire<AiContractObjective>.TryParse(names[i], out var objective))
            {
                parsed.Add(objective);
            }
            else
            {
                errors.Add(new EngineErrorDetail(Loc("objectives", i), $"Unknown objective '{names[i]}'."));
            }
        }

        if (errors.Count > 0)
        {
            throw new EngineWorkspaceException(EngineErrorCodes.EngineRejected, 422, "Some objectives are not valid.", details: errors);
        }

        return parsed;
    }

    internal static AiAnalyseMappingInput BuildMappingInput(
        string tenantId, Guid jobId, string requestId, EngineSiteState site, IReadOnlyList<AiContractObjective> objectives,
        EngineDesign baseline, EngineDesign? alternative, IReadOnlyList<EngineRule> rules)
    {
        var designs = new List<AiContractDesign>
        {
            new() { Id = baseline.Id, Name = baseline.Name, Kind = AiContractDesignKind.Baseline, Features = baseline.Features },
        };
        if (alternative is not null)
        {
            designs.Add(new AiContractDesign { Id = alternative.Id, Name = alternative.Name, Kind = AiContractDesignKind.Alternative, Features = alternative.Features });
        }

        var verified = new List<AiContractVerifiedRule>();
        foreach (var rule in rules.Where(r => r.Status == "verified" && r.Value is not null))
        {
            // A verified rule of a type the contract does not know cannot be checked by the engine; it is not sent.
            if (!Wire<AiContractRuleType>.TryParse(rule.RuleType, out var ruleType))
            {
                continue;
            }

            verified.Add(new AiContractVerifiedRule
            {
                RuleType = ruleType,
                Value = rule.Value,
                Source = new AiContractRuleSource
                {
                    Document = string.IsNullOrWhiteSpace(rule.Document) ? $"{rule.Origin} entry" : rule.Document,
                    Page = rule.Page is >= 1 ? rule.Page : null,
                    Text = rule.ExactText,
                },
            });
        }

        return new AiAnalyseMappingInput
        {
            TenantId = tenantId,
            JobId = jobId,
            RequestId = requestId,
            Site = new AiContractSite
            {
                Latitude = site.Latitude!.Value,
                Longitude = site.Longitude!.Value,
                Boundary = site.Boundary,
            },
            Objectives = objectives,
            Designs = designs,
            Rules = new AiContractRules
            {
                Verified = verified,
                UnverifiedCount = rules.Count(r => r.Status == "candidate"),
            },
            Compare = alternative is null
                ? null
                : new AiContractCompareRequest { BaselineId = baseline.Id, AlternativeIds = [alternative.Id] },
        };
    }

    private static AiAnalyseEnvelope MapEnvelope(AiAnalyseMappingInput input)
    {
        try
        {
            return AiAnalyseMapper.Map(input);
        }
        catch (AiAnalyseMappingException exception)
        {
            throw new EngineWorkspaceException(EngineErrorCodes.EngineRejected, 422, exception.Message, inner: exception);
        }
    }

    // ================================================================== reports

    public async Task<EngineWorkspaceState> ReportAsync(Guid projectId, string? lang, CancellationToken ct = default)
    {
        var language = NormaliseLang(lang);
        var project = await RequireProjectAsync(projectId, ct);
        var row = await store.LoadAsync(projectId, ct);
        var run = Read<StoredRun>(row?.LastRunJson)
            ?? throw new EngineWorkspaceException(EngineErrorCodes.NoRun, 409, "Run the analysis before asking for a report.");
        var root = RequireFileStoreRoot();

        var prefix = $"tenants/{run.TenantId}/jobs/{run.JobId:D}/report";
        var body = BuildReportBody(run, language, project, prefix);
        var requestId = NewRequestId("report");
        var answer = await retry.ExecuteAsync((_, c) => engine.ReportAsync(body, requestId, c), ct);

        var file = FindPdf(answer, language)
            ?? throw new EngineWorkspaceException(EngineErrorCodes.ReportMismatch, 502, "The engine's report answer lists no PDF.");
        var relative = prefix + "/" + file.Path;
        await VerifyFileAsync(root, relative, file.Bytes, file.Sha256, ct);

        var stored = new StoredReport { Bytes = file.Bytes, Sha256 = file.Sha256, At = clock.GetUtcNow(), Path = relative, JobId = run.JobId };
        var saved = await store.UpdateAsync(projectId, r =>
        {
            var reports = Read<Dictionary<string, StoredReport>>(r.ReportsJson) ?? [];
            reports[language] = stored;
            r.ReportsJson = Write(reports);
        }, ct);

        return BuildState(project, saved, engineReady: true);
    }

    public async Task<EngineReportFile> OpenReportAsync(Guid projectId, string lang, CancellationToken ct = default)
    {
        var language = NormaliseLang(lang);
        await RequireProjectAsync(projectId, ct);
        var row = await store.LoadAsync(projectId, ct);
        var reports = Read<Dictionary<string, StoredReport>>(row?.ReportsJson);
        if (reports is null || !reports.TryGetValue(language, out var report))
        {
            throw new EngineWorkspaceException(EngineErrorCodes.NotFound, 404, $"There is no '{language}' report yet.");
        }

        var bytes = await VerifyFileAsync(RequireFileStoreRoot(), report.Path, report.Bytes, report.Sha256, ct);
        return new EngineReportFile(new MemoryStream(bytes, writable: false), $"urbanova_report_{language}.pdf", bytes.LongLength);
    }

    internal static byte[] BuildReportBody(StoredRun run, string lang, EngineProjectInfo project, string outputPrefix)
    {
        if (!run.Response.TryGetProperty("result", out var result))
        {
            throw new EngineWorkspaceException(EngineErrorCodes.NoRun, 409, "The stored run has no result; run the analysis again.");
        }

        var location = string.Join(", ", new[] { project.City, project.Country }.Where(s => !string.IsNullOrWhiteSpace(s)));
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteString("tenant_id", run.TenantId);
            w.WritePropertyName("result");
            result.WriteTo(w);
            w.WritePropertyName("request");
            run.Request.WriteTo(w);
            w.WriteString("design_id", Baseline);
            w.WriteString("lang", lang);
            w.WriteStartObject("project");
            w.WriteString("name", Clip(string.IsNullOrWhiteSpace(project.Name) ? "Project" : project.Name, 160));
            if (location.Length > 0)
            {
                w.WriteString("location_label", Clip(location, 160));
            }
            else
            {
                w.WriteNull("location_label");
            }

            w.WriteNull("prepared_for");
            w.WriteEndObject();
            w.WriteString("output_prefix", outputPrefix);
            w.WriteEndObject();
        }

        return buffer.ToArray();
    }

    internal sealed record PdfFile(string Path, long Bytes, string Sha256);

    internal static PdfFile? FindPdf(JsonElement answer, string lang)
    {
        if (!answer.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var wanted = lang == "ar" ? "report_ar.pdf" : "report.pdf";
        PdfFile? fallback = null;
        foreach (var f in files.EnumerateArray())
        {
            if (f.ValueKind != JsonValueKind.Object
                || !f.TryGetProperty("path", out var p) || p.GetString() is not { Length: > 0 } path
                || !f.TryGetProperty("bytes", out var b) || !b.TryGetInt64(out var bytes)
                || !f.TryGetProperty("sha256", out var s) || s.GetString() is not { Length: 64 } sha)
            {
                continue;
            }

            var candidate = new PdfFile(path, bytes, sha.ToLowerInvariant());
            if (path == wanted)
            {
                return candidate;
            }

            if (fallback is null && f.TryGetProperty("media_type", out var m) && m.GetString() == "application/pdf")
            {
                fallback = candidate;
            }
        }

        return fallback;
    }

    /// <summary>Reads the file under the file-store root and checks its size and SHA-256 against the engine's metadata.</summary>
    internal static async Task<byte[]> VerifyFileAsync(string root, string relativePath, long expectedBytes, string expectedSha256, CancellationToken ct)
    {
        var rootFull = Path.GetFullPath(root);
        var rootWithSep = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(rootFull, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new EngineWorkspaceException(EngineErrorCodes.ReportMismatch, 502, "The report path is outside the file store.");
        }

        if (!File.Exists(full))
        {
            throw new EngineWorkspaceException(EngineErrorCodes.ReportMismatch, 502,
                "The report PDF is not in the file store (is EngineWorkspace:FileStoreRoot the engine's URBANOVA_FILESTORE root?).");
        }

        var bytes = await File.ReadAllBytesAsync(full, ct);
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (bytes.LongLength != expectedBytes || !string.Equals(sha, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new EngineWorkspaceException(EngineErrorCodes.ReportMismatch, 502,
                "The report PDF does not match the size or SHA-256 the engine reported.");
        }

        return bytes;
    }

    // ================================================================== state

    private EngineWorkspaceState BuildState(EngineProjectInfo project, EngineWorkspace? row, bool engineReady)
    {
        var run = Read<StoredRun>(row?.LastRunJson);
        var reports = Read<Dictionary<string, StoredReport>>(row?.ReportsJson);
        return new EngineWorkspaceState
        {
            ProjectId = project.ProjectId,
            EngineReady = engineReady,
            Site = SiteOf(project),
            Designs = ReadDesigns(row),
            Rules = Read<List<EngineRule>>(row?.RulesJson) ?? [],
            RulesExtraction = Read<EngineRulesExtraction>(row?.RulesExtractionJson),
            LastRun = run is null
                ? null
                : new EngineLastRun { At = run.At, RequestId = run.RequestId, DurationMs = run.DurationMs, Status = run.Status, Response = run.Response },
            Reports = new EngineReports { En = ReportInfo(reports, "en"), Ar = ReportInfo(reports, "ar") },
        };
    }

    private static EngineReportInfo? ReportInfo(Dictionary<string, StoredReport>? reports, string lang) =>
        reports is not null && reports.TryGetValue(lang, out var r)
            ? new EngineReportInfo { Bytes = r.Bytes, Sha256 = r.Sha256, At = r.At }
            : null;

    private async Task<bool> IsReadyAsync(CancellationToken ct)
    {
        try
        {
            var readiness = await probe.GetReadinessAsync(ct);
            return readiness.Status is "ok" or "degraded"; // the engine answers 200 for both; 503 for "fail"
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogDebug(exception, "AI Engine readiness probe failed");
            return false;
        }
    }

    private async Task<EngineProjectInfo> RequireProjectAsync(Guid projectId, CancellationToken ct) =>
        await store.GetProjectAsync(projectId, ct)
        ?? throw new EngineWorkspaceException(EngineErrorCodes.NotFound, 404, "Project not found.");

    internal static EngineSiteState SiteOf(EngineProjectInfo project) => new()
    {
        Latitude = project.Latitude,
        Longitude = project.Longitude,
        Boundary = ParseBoundary(project.BoundaryGeoJson),
    };

    private static EngineSiteState RequireSite(EngineProjectInfo project)
    {
        var site = SiteOf(project);
        if (site.Latitude is null || site.Longitude is null)
        {
            throw new EngineWorkspaceException(EngineErrorCodes.NoSite, 409, "Set the project's site location (latitude and longitude) first.");
        }

        return site;
    }

    internal static JsonElement? ParseBoundary(string? geoJson)
    {
        if (string.IsNullOrWhiteSpace(geoJson))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(geoJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? doc.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static string SiteJson(EngineSiteState site)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteNumber("latitude", site.Latitude!.Value);
            w.WriteNumber("longitude", site.Longitude!.Value);
            if (site.Boundary is { } boundary)
            {
                w.WritePropertyName("boundary");
                boundary.WriteTo(w);
            }

            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    // ================================================================== helpers

    internal static EngineRule CandidateToRule(JsonElement c, string document) => new()
    {
        Id = NewRuleId(),
        RuleType = Str(c, "rule_type") ?? string.Empty,
        Value = c.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d) ? d : null,
        Unit = Str(c, "unit"),
        Page = c.TryGetProperty("page", out var p) && p.TryGetInt32(out var page) ? page : null,
        ExactText = Str(c, "exact_text"),
        Document = document,
        Origin = "engine",
        Confidence = Str(c, "confidence"),
        Notes = c.TryGetProperty("notes", out var n) && n.ValueKind == JsonValueKind.Array
            ? n.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : [],
        Status = "candidate",
    };

    private async Task<byte[]> ReadUploadAsync(EngineUpload file, CancellationToken ct)
    {
        if (file.Length > MaxUploadBytes)
        {
            throw new EngineWorkspaceException(EngineErrorCodes.EngineRejected, 422, "The file is larger than 25 MB.", details: [new EngineErrorDetail(Loc("file"), "too large")]);
        }

        if (file.Length == 0)
        {
            throw Rejected("The file is empty.", "file");
        }

        using var buffer = new MemoryStream();
        await file.Content.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private string RequireFileStoreRoot() =>
        string.IsNullOrWhiteSpace(_options.FileStoreRoot)
            ? throw new EngineWorkspaceException(EngineErrorCodes.EngineUnavailable, 503,
                "EngineWorkspace:FileStoreRoot is not configured; set it to the engine's URBANOVA_FILESTORE root.")
            : _options.FileStoreRoot;

    private static string NormaliseLang(string? lang)
    {
        var l = string.IsNullOrWhiteSpace(lang) ? "en" : lang.Trim().ToLowerInvariant();
        return l is "en" or "ar" ? l : throw Rejected("lang must be 'en' or 'ar'.", "lang");
    }

    private static bool IsFeatureCollection(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object
        && e.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "FeatureCollection"
        && e.TryGetProperty("features", out var f) && f.ValueKind == JsonValueKind.Array;

    private static List<EngineDesign> ReadDesigns(EngineWorkspace? row) => Read<List<EngineDesign>>(row?.DesignsJson) ?? [];

    private static List<EngineDesign> Order(List<EngineDesign> designs) => designs.OrderBy(d => d.Id == Baseline ? 0 : 1).ToList();

    private static T? Read<T>(string? json) where T : class =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<T>(json, StoreJson);

    private static string Write<T>(T value) => JsonSerializer.Serialize(value, StoreJson);

    private static JsonElement? Prop(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.Clone() : null;

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Clip(string s, int max) => s.Length <= max ? s : s[..max];

    private static string NewRequestId(string kind) => $"ws-{kind}-{Guid.NewGuid():N}";

    private static string NewRuleId() => "r-" + Guid.NewGuid().ToString("N")[..12];

    private static IReadOnlyList<JsonElement> Loc(params object[] segments) =>
        segments.Select(s => s is int i ? JsonSerializer.SerializeToElement(i) : JsonSerializer.SerializeToElement(s.ToString())).ToList();

    private static EngineWorkspaceException Rejected(string message, params object[] loc) =>
        new(EngineErrorCodes.EngineRejected, 422, message, details: [new EngineErrorDetail(Loc(loc), message)]);
}

/// <summary>The stored last run: what the frontend sees plus what the report needs (the request and the job id).</summary>
internal sealed class StoredRun
{
    public DateTimeOffset At { get; set; }

    public string RequestId { get; set; } = string.Empty;

    public Guid JobId { get; set; }

    public string TenantId { get; set; } = string.Empty;

    public long DurationMs { get; set; }

    public string Status { get; set; } = string.Empty;

    /// <summary>The AnalysisRequest sent (contract 2.0, snake_case).</summary>
    public JsonElement Request { get; set; }

    /// <summary>The engine analyse response body.</summary>
    public JsonElement Response { get; set; }
}

internal sealed class StoredReport
{
    public long Bytes { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    public DateTimeOffset At { get; set; }

    /// <summary>Path relative to the file-store root: <c>tenants/&lt;t&gt;/jobs/&lt;job&gt;/report/report.pdf</c>.</summary>
    public string Path { get; set; } = string.Empty;

    public Guid JobId { get; set; }
}

/// <summary>Wire names of the contract enums (their <see cref="JsonStringEnumMemberNameAttribute"/> values).</summary>
internal static class Wire<TEnum> where TEnum : struct, Enum
{
    private static readonly Dictionary<string, TEnum> ByName = typeof(TEnum)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .ToDictionary(
            f => f.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name ?? f.Name,
            f => (TEnum)f.GetValue(null)!,
            StringComparer.Ordinal);

    private static readonly Dictionary<TEnum, string> ByValue = ByName.ToDictionary(kv => kv.Value, kv => kv.Key);

    public static IEnumerable<string> Names => ByName.Keys;

    public static bool TryParse(string? name, out TEnum value)
    {
        value = default;
        return name is not null && ByName.TryGetValue(name, out value);
    }

    public static string Name(TEnum value) => ByValue.TryGetValue(value, out var name) ? name : value.ToString();
}
