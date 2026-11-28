using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Urbanova.Application.AiEngine.Contract2;

namespace Urbanova.Application.AiEngine.Results;

/// <summary>
/// Deterministic, pure E4 normalizer for an already parsed E3 Contract 2.0 analyse response. It performs no HTTP
/// call, no storage access, no file open, no persistence, no Worker call, no clock read, no randomness, no
/// environment read and no database access. It validates cross-field integrity invariants that JSON deserialization
/// cannot express, then produces an immutable, transport-independent internal value model.
/// <para>
/// Input is the parsed <see cref="AiContractAnalyseResponse"/>; raw JSON is never the primary input and the E3 strict
/// parse and correlation checks are not bypassed. Failures raise <see cref="AiResultNormalizationException"/> with a
/// stable category and a safe field path; no raw result content is included.
/// </para>
/// </summary>
internal static class AiResultNormalizer
{
    private static readonly Regex TenantIdRegex = new(AiContract2.TenantIdPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex RequestIdRegex = new(AiContract2.RequestIdPattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex FingerprintRegex = new("^[0-9a-f]{16}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex GeneratedAtRegex = new(
        @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));
    private static readonly Regex ModuleNameRegex = new("^[A-Za-z0-9_.:-]{1,64}$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex MediaTypeRegex = new(
        @"^[!#$%&'*+.^_`|~0-9A-Za-z-]+/[!#$%&'*+.^_`|~0-9A-Za-z-]+$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));
    private static readonly Regex UriOrDriveSchemeRegex = new("^[A-Za-z][A-Za-z0-9+.\\-]*:", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Validate and normalize one parsed Contract 2.0 analyse response against explicit .NET-owned expectations.
    /// Deterministic for identical input and context.
    /// </summary>
    public static AiNormalizedAnalysisResult Normalize(
        AiContractAnalyseResponse response,
        AiResultNormalizationContext context)
    {
        ArgumentNullException.ThrowIfNull(response);
        ArgumentNullException.ThrowIfNull(context);

        var tenantId = ValidateTenantId(context.ExpectedTenantId);
        if (context.ExpectedJobId == Guid.Empty)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidIdentity, "context.expectedJobId", "The expected job id is empty.");
        }

        var expectedRequestId = ValidateRequestId(context.ExpectedRequestId, "context.expectedRequestId");
        ValidateContractVersion(context.ExpectedContractVersion, "context.expectedContractVersion");

        if (context.ExpectedInputFingerprint is { } expectedFingerprint)
        {
            ValidateFingerprintFormat(expectedFingerprint, "context.expectedInputFingerprint");
        }

        if (context.ExpectedOutputPrefix is { } expectedPrefix)
        {
            var computed = string.Format(
                CultureInfo.InvariantCulture,
                AiContract2.OutputPrefixFormat,
                tenantId,
                context.ExpectedJobId.ToString("D", CultureInfo.InvariantCulture).ToLowerInvariant());
            if (!string.Equals(expectedPrefix, computed, StringComparison.Ordinal))
            {
                throw Fail(
                    AiResultNormalizationFailureKind.InvalidIdentity,
                    "context.expectedOutputPrefix",
                    "The expected output prefix is not the private AI workspace prefix computed from tenant and job.");
            }
        }

        var result = response.Result
            ?? throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result", "The required result object is missing.");

        var jobId = ValidateJobId(response.JobId, context.ExpectedJobId);
        ValidateContractVersion(response.ContractVersion, "contract_version");
        ValidateContractVersion(result.ContractVersion, "result.contract_version");

        var requestId = ValidateCorrelatedRequestId(result.RequestId, expectedRequestId);
        var engineVersion = ValidateVersionText(result.EngineVersion, "result.engine_version", AiResultNormalizationLimits.MaxEngineVersionLength);
        var analysisVersion = ValidateVersionText(result.AnalysisVersion, "result.analysis_version", AiResultNormalizationLimits.MaxAnalysisVersionLength);
        var fingerprint = ValidateFingerprint(result.InputFingerprint, context.ExpectedInputFingerprint);
        var generatedAt = ValidateGeneratedAt(result.GeneratedAt);
        var usageContext = MapUsageContext(result.UsageContext);
        var status = MapStatus(result.Status);

        var designs = NormalizeDesigns(result.Designs);
        ValidateStatusConsistency(status, designs.Statuses);

        var datasets = NormalizeDatasets(result.Datasets);
        var providerRequests = NormalizeProviderRequests(result.ProviderRequests);
        var comparison = NormalizeComparison(result.Comparison);
        var warnings = NormalizeTextList(result.Warnings, "result.warnings", AiResultNormalizationLimits.MaxWarningItems);
        var limitations = NormalizeTextList(result.Limitations, "result.limitations", AiResultNormalizationLimits.MaxLimitationItems);
        var artifacts = NormalizeFiles(response.Files);
        var timings = NormalizeTimings(response.Timings);

        return new AiNormalizedAnalysisResult
        {
            JobId = jobId,
            RequestId = requestId,
            ContractVersion = AiContract2.ContractVersion,
            EngineVersion = engineVersion,
            AnalysisVersion = analysisVersion,
            InputFingerprint = fingerprint,
            GeneratedAt = generatedAt.Parsed,
            GeneratedAtRaw = generatedAt.Raw,
            UsageContext = usageContext,
            Status = status,
            IsSuccessful = status == AiNormalizedResultStatus.Succeeded,
            HasUsableResult = status != AiNormalizedResultStatus.Failed,
            DesignStatuses = designs.Statuses.AsReadOnly(),
            Designs = designs.Designs.AsReadOnly(),
            Datasets = datasets.AsReadOnly(),
            ProviderRequests = providerRequests.AsReadOnly(),
            Comparison = comparison,
            Warnings = warnings.AsReadOnly(),
            Limitations = limitations.AsReadOnly(),
            ArtifactCandidates = artifacts.AsReadOnly(),
            Timings = timings,
        };
    }

    // ------------------------------------------------------------------ context + identity

    private static string ValidateTenantId(string? tenantId)
    {
        if (string.IsNullOrEmpty(tenantId) || !TenantIdRegex.IsMatch(tenantId))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidIdentity, "context.expectedTenantId", "The expected tenant id is invalid.");
        }

        return tenantId;
    }

    private static string ValidateRequestId(string? requestId, string fieldPath)
    {
        if (string.IsNullOrEmpty(requestId)
            || requestId.Length > AiContract2.MaxRequestIdLength
            || !RequestIdRegex.IsMatch(requestId))
        {
            throw Fail(AiResultNormalizationFailureKind.CorrelationMismatch, fieldPath, "The request correlation id is missing or malformed.");
        }

        return requestId;
    }

    private static string ValidateCorrelatedRequestId(string? requestId, string expectedRequestId)
    {
        if (string.IsNullOrEmpty(requestId))
        {
            throw Fail(AiResultNormalizationFailureKind.CorrelationMismatch, "result.request_id", "The result request id is missing.");
        }

        if (requestId.Length > AiContract2.MaxRequestIdLength || !RequestIdRegex.IsMatch(requestId))
        {
            throw Fail(AiResultNormalizationFailureKind.CorrelationMismatch, "result.request_id", "The result request id is malformed.");
        }

        if (!string.Equals(requestId, expectedRequestId, StringComparison.Ordinal))
        {
            throw Fail(AiResultNormalizationFailureKind.CorrelationMismatch, "result.request_id", "The result request id does not match the submitted correlation id.");
        }

        return requestId;
    }

    private static string ValidateJobId(string? jobIdText, Guid expectedJobId)
    {
        if (string.IsNullOrEmpty(jobIdText) || jobIdText.Length > 36 || !Guid.TryParse(jobIdText, out var jobId) || jobId == Guid.Empty)
        {
            throw Fail(AiResultNormalizationFailureKind.CorrelationMismatch, "job_id", "The response job id is missing or malformed.");
        }

        if (jobId != expectedJobId)
        {
            throw Fail(AiResultNormalizationFailureKind.CorrelationMismatch, "job_id", "The response job id does not match the submitted job.");
        }

        return jobId.ToString("D", CultureInfo.InvariantCulture).ToLowerInvariant();
    }

    private static void ValidateContractVersion(string? contractVersion, string fieldPath)
    {
        if (!string.Equals(contractVersion, AiContract2.ContractVersion, StringComparison.Ordinal))
        {
            throw Fail(AiResultNormalizationFailureKind.UnsupportedContractVersion, fieldPath, "Only Contract 2.0 is supported.");
        }
    }

    private static string ValidateVersionText(string? value, string fieldPath, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidIdentity, fieldPath, "The version value is missing.");
        }

        if (value.Length > maxLength)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, fieldPath, "The version value exceeds the internal safety bound.");
        }

        foreach (var character in value)
        {
            if (char.IsControl(character))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidIdentity, fieldPath, "The version value contains a control character.");
            }
        }

        return value;
    }

    private static string ValidateFingerprint(string? fingerprint, string? expectedFingerprint)
    {
        ValidateFingerprintFormat(fingerprint, "result.input_fingerprint");

        if (expectedFingerprint is not null && !string.Equals(fingerprint, expectedFingerprint, StringComparison.Ordinal))
        {
            throw Fail(
                AiResultNormalizationFailureKind.InvalidFingerprint,
                "result.input_fingerprint",
                "The input fingerprint does not match the independently supplied expectation.");
        }

        return fingerprint!;
    }

    private static void ValidateFingerprintFormat(string? fingerprint, string fieldPath)
    {
        if (fingerprint is null || !FingerprintRegex.IsMatch(fingerprint))
        {
            throw Fail(
                AiResultNormalizationFailureKind.InvalidFingerprint,
                fieldPath,
                "The input fingerprint must be exactly 16 lowercase hexadecimal characters.");
        }
    }

    private static (DateTimeOffset Parsed, string Raw) ValidateGeneratedAt(string? generatedAt)
    {
        if (string.IsNullOrEmpty(generatedAt)
            || generatedAt.Length > 64
            || !GeneratedAtRegex.IsMatch(generatedAt)
            || !DateTimeOffset.TryParse(
                generatedAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            throw Fail(
                AiResultNormalizationFailureKind.InvalidGeneratedTimestamp,
                "result.generated_at",
                "The generated timestamp is missing, not offset-aware or not a valid ISO 8601 instant.");
        }

        return (parsed, generatedAt);
    }

    private static AiNormalizedUsageContext MapUsageContext(AiContractUsageContext usageContext) => usageContext switch
    {
        AiContractUsageContext.NonCommercialEvaluation => AiNormalizedUsageContext.NonCommercialEvaluation,
        AiContractUsageContext.Commercial => AiNormalizedUsageContext.Commercial,
        _ => throw Fail(AiResultNormalizationFailureKind.InvalidIdentity, "result.usage_context", "The usage context is undefined."),
    };

    private static AiNormalizedResultStatus MapStatus(AiContractAnalysisStatus status) => status switch
    {
        AiContractAnalysisStatus.Succeeded => AiNormalizedResultStatus.Succeeded,
        AiContractAnalysisStatus.PartiallySucceeded => AiNormalizedResultStatus.PartiallySucceeded,
        AiContractAnalysisStatus.Failed => AiNormalizedResultStatus.Failed,
        _ => throw Fail(AiResultNormalizationFailureKind.InvalidStatus, "result.status", "The result status is undefined."),
    };

    private static AiNormalizedResultStatus MapDesignStatus(string? status, string fieldPath) => status switch
    {
        "succeeded" => AiNormalizedResultStatus.Succeeded,
        "partially_succeeded" => AiNormalizedResultStatus.PartiallySucceeded,
        "failed" => AiNormalizedResultStatus.Failed,
        _ => throw Fail(AiResultNormalizationFailureKind.InvalidStatus, fieldPath, "A design status is undefined."),
    };

    /// <summary>
    /// Executable upstream rule (<c>urbanova/engine/api.py</c>): <c>succeeded</c> only when every design succeeded,
    /// <c>failed</c> only when every design failed, otherwise <c>partially_succeeded</c>. A result always carries at
    /// least one design entry (a site-only analysis produces one entry with null design identity).
    /// </summary>
    private static void ValidateStatusConsistency(
        AiNormalizedResultStatus status,
        IReadOnlyList<AiNormalizedResultStatus> designStatuses)
    {
        var allSucceeded = designStatuses.All(s => s == AiNormalizedResultStatus.Succeeded);
        var allFailed = designStatuses.All(s => s == AiNormalizedResultStatus.Failed);

        var consistent = status switch
        {
            AiNormalizedResultStatus.Succeeded => allSucceeded,
            AiNormalizedResultStatus.Failed => allFailed,
            AiNormalizedResultStatus.PartiallySucceeded => !allSucceeded && !allFailed,
            _ => false,
        };

        if (!consistent)
        {
            throw Fail(
                AiResultNormalizationFailureKind.InvalidStatus,
                "result.status",
                "The result status is inconsistent with the per-design statuses.");
        }
    }

    // ------------------------------------------------------------------ scientific sections

    private sealed record DesignSection(List<JsonElement> Designs, List<AiNormalizedResultStatus> Statuses);

    private static DesignSection NormalizeDesigns(List<JsonElement>? designs)
    {
        if (designs is null)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.designs", "The required designs section is missing.");
        }

        if (designs.Count == 0)
        {
            throw Fail(
                AiResultNormalizationFailureKind.InvalidScientificSection,
                "result.designs",
                "At least one design result is required; a site-only analysis produces one entry.");
        }

        if (designs.Count > AiContract2.MaxDesigns)
        {
            throw Fail(
                AiResultNormalizationFailureKind.SafetyLimitExceeded,
                "result.designs",
                $"The designs section exceeds the upstream maximum of {AiContract2.MaxDesigns} entries.");
        }

        var normalized = new List<JsonElement>(designs.Count);
        var statuses = new List<AiNormalizedResultStatus>(designs.Count);
        var designIds = new HashSet<string>(StringComparer.Ordinal);
        var baselineCount = 0;

        for (var index = 0; index < designs.Count; index++)
        {
            var path = $"result.designs[{index}]";
            var design = designs[index];
            if (design.ValueKind != JsonValueKind.Object)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, path, "A design entry must be a JSON object.");
            }

            var designId = ReadStringOrNull(design, "design_id", path, 64);
            var designName = ReadStringOrNull(design, "design_name", path, 160);
            var kind = ReadStringOrNull(design, "kind", path, 16);
            var statusText = ReadRequiredString(design, "status", path, 32);
            var designStatus = MapDesignStatus(statusText, $"{path}.status");
            statuses.Add(designStatus);

            if (kind is not null and not ("baseline" or "alternative"))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.kind", "A design kind must be 'baseline', 'alternative' or null.");
            }

            if (kind is null)
            {
                if (designId is not null || designName is not null)
                {
                    throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, path, "A site-only design entry must have null design identity.");
                }
            }
            else
            {
                if (string.IsNullOrEmpty(designId) || string.IsNullOrEmpty(designName))
                {
                    throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, path, "A design entry must have a non-empty id and name.");
                }

                if (!designIds.Add(designId))
                {
                    throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.design_id", "Design ids must be unique.");
                }

                if (kind == "baseline" && ++baselineCount > 1)
                {
                    throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.kind", "At most one design may be the baseline.");
                }
            }

            RequireObject(design, "modules", path);
            RequireObjectArray(design, "metrics", path, AiResultNormalizationLimits.MaxMetricsPerDesign);
            RequireObjectArray(design, "findings", path, AiResultNormalizationLimits.MaxFindingsPerDesign);
            RequireObjectArray(design, "recommendations", path, AiResultNormalizationLimits.MaxRecommendationsPerDesign);
            RequireObjectArray(design, "layers", path, AiResultNormalizationLimits.MaxLayersPerDesign);
            RequireObjectArray(design, "objectives", path, AiContract2.MaxObjectives);
            _ = RequireStringArray(design, "warnings", path, AiResultNormalizationLimits.MaxDesignWarnings);

            if (design.TryGetProperty("analysis_mode", out var analysisMode))
            {
                if (analysisMode.ValueKind != JsonValueKind.String
                    || analysisMode.GetString() is not ("site" or "design"))
                {
                    throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.analysis_mode", "The analysis mode must be 'site' or 'design'.");
                }
            }

            RequireOptionalObjectArray(design, "hotspots", path, AiResultNormalizationLimits.MaxHotspotsPerDesign);
            RequireOptionalObjectArray(design, "site_context", path, AiResultNormalizationLimits.MaxSiteContextPerDesign);

            if (design.TryGetProperty("package", out var package)
                && package.ValueKind is not (JsonValueKind.Null or JsonValueKind.Object))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.package", "The package section must be an object or null.");
            }

            normalized.Add(design.Clone());
        }

        return new DesignSection(normalized, statuses);
    }

    private static List<JsonElement> NormalizeDatasets(List<JsonElement>? datasets)
    {
        if (datasets is null)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.datasets", "The required datasets section is missing.");
        }

        if (datasets.Count > AiResultNormalizationLimits.MaxDatasetItems)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, "result.datasets", "The datasets section exceeds the internal safety bound.");
        }

        var normalized = new List<JsonElement>(datasets.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < datasets.Count; index++)
        {
            var path = $"result.datasets[{index}]";
            var dataset = datasets[index];
            if (dataset.ValueKind != JsonValueKind.Object)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, path, "A dataset entry must be a JSON object.");
            }

            var id = ReadRequiredString(dataset, "id", path, AiResultNormalizationLimits.MaxDatasetIdentifierLength);
            _ = ReadRequiredString(dataset, "source_id", path, AiResultNormalizationLimits.MaxDatasetIdentifierLength);
            _ = ReadRequiredString(dataset, "dataset_type", path, AiResultNormalizationLimits.MaxDatasetIdentifierLength);
            _ = ReadStringOrNull(dataset, "data_nature", path, AiResultNormalizationLimits.MaxDatasetIdentifierLength);
            _ = ReadStringOrNull(dataset, "approval_status", path, AiResultNormalizationLimits.MaxDatasetIdentifierLength);
            _ = ReadRequiredString(dataset, "approval_label", path, AiResultNormalizationLimits.MaxDatasetIdentifierLength);
            RequireBoolean(dataset, "terms_confirmed", path);
            _ = ReadStringOrNull(dataset, "license", path, AiResultNormalizationLimits.MaxProviderFieldLength);
            _ = ReadStringOrNull(dataset, "attribution", path, AiResultNormalizationLimits.MaxProviderFieldLength);

            if (!ids.Add(id))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.id", "Dataset ids must be unique.");
            }

            normalized.Add(dataset.Clone());
        }

        return normalized;
    }

    private static List<JsonElement> NormalizeProviderRequests(List<JsonElement>? providerRequests)
    {
        if (providerRequests is null)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.provider_requests", "The required provider_requests section is missing.");
        }

        if (providerRequests.Count > AiResultNormalizationLimits.MaxProviderRequestItems)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, "result.provider_requests", "The provider_requests section exceeds the internal safety bound.");
        }

        var normalized = new List<JsonElement>(providerRequests.Count);
        for (var index = 0; index < providerRequests.Count; index++)
        {
            var path = $"result.provider_requests[{index}]";
            var request = providerRequests[index];
            if (request.ValueKind != JsonValueKind.Object)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, path, "A provider request entry must be a JSON object.");
            }

            if (request.TryGetProperty("provider", out var provider)
                && (provider.ValueKind != JsonValueKind.String
                    || string.IsNullOrEmpty(provider.GetString())
                    || provider.GetString()!.Length > AiResultNormalizationLimits.MaxEngineVersionLength))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.provider", "A provider name must be a bounded non-empty string.");
            }

            ValidateOptionalBoundedString(request, "url", path, AiResultNormalizationLimits.MaxProviderFieldLength);
            ValidateOptionalBoundedString(request, "message", path, AiResultNormalizationLimits.MaxProviderFieldLength);
            ValidateOptionalBoundedString(request, "outcome", path, 64);
            ValidateOptionalBoundedString(request, "at", path, 64);
            ValidateOptionalBoundedString(request, "purpose", path, 64);
            ValidateOptionalInteger(request, "status_code", path, allowNull: true, minimum: null);
            ValidateOptionalInteger(request, "duration_ms", path, allowNull: false, minimum: 0);
            ValidateOptionalInteger(request, "attempt", path, allowNull: false, minimum: 0);
            ValidateOptionalInteger(request, "cache_hit", path, allowNull: false, minimum: 0);
            ValidateOptionalInteger(request, "tokens_in", path, allowNull: false, minimum: 0);
            ValidateOptionalInteger(request, "tokens_out", path, allowNull: false, minimum: 0);

            normalized.Add(request.Clone());
        }

        return normalized;
    }

    private static JsonElement? NormalizeComparison(JsonElement? comparison)
    {
        if (comparison is not { } value || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.Object)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.comparison", "The comparison section must be an object or null.");
        }

        if (value.TryGetProperty("baseline_id", out var baselineId)
            && (baselineId.ValueKind != JsonValueKind.String
                || string.IsNullOrEmpty(baselineId.GetString())
                || baselineId.GetString()!.Length > 64))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.comparison.baseline_id", "The comparison baseline id must be a bounded non-empty string.");
        }

        if (value.TryGetProperty("alternative_ids", out var alternativeIds))
        {
            if (alternativeIds.ValueKind != JsonValueKind.Array
                || alternativeIds.GetArrayLength() > AiResultNormalizationLimits.MaxComparisonAlternatives)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.comparison.alternative_ids", "The comparison alternative ids must be a bounded array.");
            }

            foreach (var alternativeId in alternativeIds.EnumerateArray())
            {
                if (alternativeId.ValueKind != JsonValueKind.String
                    || string.IsNullOrEmpty(alternativeId.GetString())
                    || alternativeId.GetString()!.Length > 64)
                {
                    throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.comparison.alternative_ids", "A comparison alternative id must be a bounded non-empty string.");
                }
            }
        }

        if (value.TryGetProperty("rows", out var rows))
        {
            if (rows.ValueKind != JsonValueKind.Array
                || rows.GetArrayLength() > AiResultNormalizationLimits.MaxComparisonRows)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.comparison.rows", "The comparison rows must be a bounded array.");
            }

            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                {
                    throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, "result.comparison.rows", "A comparison row must be a JSON object.");
                }
            }
        }

        // Preserved verbatim: baseline, alternatives, rows, ranking, costs, choice and every additive member.
        return value.Clone();
    }

    private static List<string> NormalizeTextList(List<string>? items, string fieldPath, int maxItems)
    {
        if (items is null)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, fieldPath, "The required text section is missing.");
        }

        if (items.Count > maxItems)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, fieldPath, "The text section exceeds the internal safety bound.");
        }

        var normalized = new List<string>(items.Count);
        foreach (var item in items)
        {
            if (item is null)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, fieldPath, "Text entries must not be null.");
            }

            if (item.Length > AiResultNormalizationLimits.MaxTextLength)
            {
                throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, fieldPath, "A text entry exceeds the internal safety bound.");
            }

            if (item.Contains('\0'))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, fieldPath, "A text entry contains a NUL character.");
            }

            normalized.Add(item); // exact upstream text; order and duplicates preserved
        }

        return normalized;
    }

    // ------------------------------------------------------------------ file manifest (metadata only)

    private static List<AiArtifactCandidate> NormalizeFiles(List<AiContractOutputFile>? files)
    {
        if (files is null)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, "files", "The required file manifest is missing.");
        }

        if (files.Count > AiResultNormalizationLimits.MaxFileItems)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, "files", "The file manifest exceeds the internal safety bound.");
        }

        var candidates = new List<AiArtifactCandidate>(files.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalizedPaths = new List<string>(files.Count);

        for (var index = 0; index < files.Count; index++)
        {
            var file = files[index]
                ?? throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, $"files[{index}]", "A file entry is missing.");
            var path = $"files[{index}]";

            var normalizedPath = ValidateRelativePath(file.Path, $"{path}.path");
            if (!seen.Add(normalizedPath))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, $"{path}.path", "Duplicate file path under the ordinal case-sensitive policy.");
            }

            normalizedPaths.Add(normalizedPath);
            ValidateMediaType(file.MediaType, $"{path}.media_type");

            if (file.Bytes < 0)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, $"{path}.bytes", "The reported byte length must be non-negative.");
            }

            ValidateSha256(file.Sha256, $"{path}.sha256");

            candidates.Add(new AiArtifactCandidate
            {
                RelativePath = file.Path,
                MediaType = file.MediaType,
                ByteLength = file.Bytes,
                Sha256 = file.Sha256,
                Order = index,
            });
        }

        ValidateNoFileDirectoryCollisions(normalizedPaths, seen);
        return candidates;
    }

    private static string ValidateRelativePath(string? path, string fieldPath)
    {
        if (string.IsNullOrEmpty(path))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "A relative file path is required.");
        }

        if (path.Length > AiResultNormalizationLimits.MaxPathLength)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, fieldPath, "The relative file path exceeds the internal safety bound.");
        }

        foreach (var character in path)
        {
            if (character == '\0' || char.IsControl(character))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "The relative file path contains a control character.");
            }
        }

        if (UriOrDriveSchemeRegex.IsMatch(path))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "URI-like and drive-qualified paths are not allowed.");
        }

        if (path[0] is '/' or '\\')
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "Absolute paths are not allowed.");
        }

        // The pinned Engine emits posix relative paths only. A backslash would be ambiguous when a future Worker maps
        // the candidate to a platform path, so E4 fails closed instead of silently normalizing separators.
        if (path.Contains('\\'))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "Backslash separators are not allowed; returned paths must be posix relative paths.");
        }

        // Percent-encoded paths are never produced by the pinned Engine (it emits posix relative paths). Interpreting
        // them would require a decoder with unclear double-decoding semantics, so E4 fails closed.
        if (path.Contains('%'))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "Percent-encoded path segments are not allowed.");
        }

        var segments = path.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "Empty path segments (leading, trailing or doubled separators) are not allowed.");
            }

            if (segment is "." or "..")
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "Dot segments are not allowed.");
            }

            if (segment.Length > AiResultNormalizationLimits.MaxPathSegmentLength)
            {
                throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, fieldPath, "A path segment exceeds the internal safety bound.");
            }
        }

        return path;
    }

    private static void ValidateNoFileDirectoryCollisions(List<string> normalizedPaths, HashSet<string> allPaths)
    {
        foreach (var path in normalizedPaths)
        {
            var segments = path.Split('/');
            var prefix = string.Empty;
            for (var index = 0; index < segments.Length - 1; index++)
            {
                prefix = index == 0 ? segments[index] : $"{prefix}/{segments[index]}";
                if (allPaths.Contains(prefix))
                {
                    throw Fail(
                        AiResultNormalizationFailureKind.InvalidFileManifest,
                        "files",
                        "A returned path is both a file and a directory of another returned path.");
                }
            }
        }
    }

    private static void ValidateMediaType(string? mediaType, string fieldPath)
    {
        if (string.IsNullOrEmpty(mediaType))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "A media type is required.");
        }

        if (mediaType.Length > AiResultNormalizationLimits.MaxMediaTypeLength)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, fieldPath, "The media type exceeds the internal safety bound.");
        }

        if (!MediaTypeRegex.IsMatch(mediaType))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "The media type must be a bare 'type/subtype' token pair.");
        }
    }

    private static void ValidateSha256(string? sha256, string fieldPath)
    {
        if (sha256 is null || sha256.Length != 64)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "The SHA-256 must be exactly 64 lowercase hexadecimal characters.");
        }

        foreach (var character in sha256)
        {
            if (character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f'))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidFileManifest, fieldPath, "The SHA-256 must be exactly 64 lowercase hexadecimal characters.");
            }
        }
    }

    // ------------------------------------------------------------------ timings

    private static AiNormalizedTimings NormalizeTimings(AiContractTimings? timings)
    {
        if (timings is null)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidTiming, "timings", "The required timings section is missing.");
        }

        if (!double.IsFinite(timings.TotalS) || timings.TotalS < 0)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidTiming, "timings.total_s", "The total time must be a finite non-negative number.");
        }

        if (timings.Modules is null)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidTiming, "timings.modules", "The module timings section is missing.");
        }

        if (timings.Modules.Count > AiResultNormalizationLimits.MaxTimingModules)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, "timings.modules", "The module timings section exceeds the internal safety bound.");
        }

        var modules = new List<AiModuleTiming>(timings.Modules.Count);
        foreach (var pair in timings.Modules)
        {
            if (string.IsNullOrEmpty(pair.Key)
                || pair.Key.Length > AiResultNormalizationLimits.MaxTimingNameLength
                || !ModuleNameRegex.IsMatch(pair.Key))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidTiming, "timings.modules", "A module timing name is empty, unsafe or exceeds the bound.");
            }

            if (!double.IsFinite(pair.Value) || pair.Value < 0)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidTiming, "timings.modules", "A module timing must be a finite non-negative number.");
            }

            modules.Add(new AiModuleTiming { Name = pair.Key, Seconds = pair.Value });
        }

        // No sum(modules) <= total_s check: modules can run in parallel upstream. No SLA/job-duration derivation.
        return new AiNormalizedTimings { TotalSeconds = timings.TotalS, Modules = modules.AsReadOnly() };
    }

    // ------------------------------------------------------------------ JSON helpers

    private static string ReadRequiredString(JsonElement obj, string name, string path, int maxLength)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A required string member is missing or has an unexpected JSON kind.");
        }

        var text = value.GetString()!;
        if (text.Length == 0)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A required string member is empty.");
        }

        if (text.Length > maxLength)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, $"{path}.{name}", "A string member exceeds the internal safety bound.");
        }

        return text;
    }

    private static string? ReadStringOrNull(JsonElement obj, string name, string path, int maxLength)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A required nullable member is missing.");
        }

        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A nullable member must be a string or null.");
        }

        var text = value.GetString()!;
        if (text.Length > maxLength)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, $"{path}.{name}", "A string member exceeds the internal safety bound.");
        }

        return text;
    }

    private static void RequireBoolean(JsonElement obj, string name, string path)
    {
        if (!obj.TryGetProperty(name, out var value)
            || value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A required boolean member is missing or has an unexpected JSON kind.");
        }
    }

    private static void RequireObject(JsonElement obj, string name, string path)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Object)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A required object member is missing or has an unexpected JSON kind.");
        }
    }

    private static void RequireObjectArray(JsonElement obj, string name, string path, int maxItems)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A required array member is missing or has an unexpected JSON kind.");
        }

        if (value.GetArrayLength() > maxItems)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, $"{path}.{name}", "An array member exceeds the internal safety bound.");
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "An array member must contain JSON objects.");
            }
        }
    }

    private static void RequireOptionalObjectArray(JsonElement obj, string name, string path, int maxItems)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            return;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "An optional array member has an unexpected JSON kind.");
        }

        if (value.GetArrayLength() > maxItems)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, $"{path}.{name}", "An array member exceeds the internal safety bound.");
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "An array member must contain JSON objects.");
            }
        }
    }

    private static string[] RequireStringArray(JsonElement obj, string name, string path, int maxItems)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A required array member is missing or has an unexpected JSON kind.");
        }

        if (value.GetArrayLength() > maxItems)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, $"{path}.{name}", "An array member exceeds the internal safety bound.");
        }

        var items = new string[value.GetArrayLength()];
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A text array member must contain strings.");
            }

            var text = item.GetString()!;
            if (text.Length > AiResultNormalizationLimits.MaxTextLength)
            {
                throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, $"{path}.{name}", "A text array entry exceeds the internal safety bound.");
            }

            if (text.Contains('\0'))
            {
                throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "A text array entry contains a NUL character.");
            }

            items[index++] = text;
        }

        return items;
    }

    private static void ValidateOptionalBoundedString(JsonElement obj, string name, string path, int maxLength)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            return;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "An optional string member has an unexpected JSON kind.");
        }

        if (value.GetString()!.Length > maxLength)
        {
            throw Fail(AiResultNormalizationFailureKind.SafetyLimitExceeded, $"{path}.{name}", "An optional string member exceeds the internal safety bound.");
        }
    }

    private static void ValidateOptionalInteger(JsonElement obj, string name, string path, bool allowNull, int? minimum)
    {
        if (!obj.TryGetProperty(name, out var value))
        {
            return;
        }

        if (allowNull && value.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var number))
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "An optional integer member has an unexpected JSON kind.");
        }

        if (minimum is { } min && number < min)
        {
            throw Fail(AiResultNormalizationFailureKind.InvalidScientificSection, $"{path}.{name}", "An optional integer member is below its allowed minimum.");
        }
    }

    private static AiResultNormalizationException Fail(
        AiResultNormalizationFailureKind kind,
        string fieldPath,
        string message) => new(kind, fieldPath, message);
}
