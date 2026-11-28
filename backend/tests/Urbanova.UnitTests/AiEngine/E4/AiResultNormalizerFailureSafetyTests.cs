using System.Reflection;
using FluentAssertions;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 failure safety: stable categories and safe field paths, no raw scientific content, no returned file path values,
/// no service key, no binary content and no public ProblemDetails mapping.
/// </summary>
public sealed class AiResultNormalizerFailureSafetyTests
{
    [Fact]
    public void Exception_DoesNotIncludeScientificContentOrReturnedPaths()
    {
        const string warningText = "SYNTHETIC-WARNING-BODY-MUST-NOT-LEAK";
        const string filePath = "../SYNTHETIC-PATH-MUST-NOT-LEAK.png";
        var response = E4TestSupport.Response(
            warnings: [warningText],
            files: [E4TestSupport.File(filePath)]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.Message.Should().NotContain(warningText);
        exception.Message.Should().NotContain("SYNTHETIC-PATH");
        exception.FieldPath.Should().Be("files[0].path");
        exception.ToString().Should().NotContain(warningText);
        exception.ToString().Should().NotContain("SYNTHETIC-PATH");
    }

    [Fact]
    public void Exception_DoesNotExposeTheServiceKey()
    {
        const string serviceKey = "0123456789abcdef0123456789abcdef";
        var response = E4TestSupport.Response(files: [E4TestSupport.File("../x")]);

        var exception = Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));

        exception.ToString().Should().NotContain(serviceKey);
        typeof(AiResultNormalizationException).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .Should().NotContain(n => n.Contains("ServiceKey", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Exception_DoesNotReferenceTransportOrServiceKeyTypes()
    {
        var propertyTypes = typeof(AiResultNormalizationException)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.PropertyType.FullName ?? string.Empty)
            .ToArray();

        propertyTypes.Should().NotContain(n => n.Contains("AiEngineServiceOptions", StringComparison.Ordinal));
        propertyTypes.Should().NotContain(n => n.Contains("AiContract", StringComparison.Ordinal));
        propertyTypes.Should().NotContain(n => n.Contains("Http", StringComparison.Ordinal));
    }

    [Fact]
    public void FailureCategories_AreStableAndExposeSafeFieldPaths()
    {
        var failures = new (AiResultNormalizationFailureKind Kind, string FieldPath, Func<AiContractAnalyseResponse, AiResultNormalizationContext, AiNormalizedAnalysisResult> Act)[]
        {
            (AiResultNormalizationFailureKind.CorrelationMismatch, "job_id",
                (response, _) => AiResultNormalizer.Normalize(response, E4TestSupport.Context(jobId: Guid.Parse("11111111-2222-3333-4444-555555555555")))),
            (AiResultNormalizationFailureKind.UnsupportedContractVersion, "result.contract_version",
                (response, context) => AiResultNormalizer.Normalize(E4TestSupport.Response(resultContractVersion: "9.9"), context)),
            (AiResultNormalizationFailureKind.InvalidFingerprint, "result.input_fingerprint",
                (response, context) => AiResultNormalizer.Normalize(E4TestSupport.Response(inputFingerprint: "BAD"), context)),
            (AiResultNormalizationFailureKind.InvalidGeneratedTimestamp, "result.generated_at",
                (response, context) => AiResultNormalizer.Normalize(E4TestSupport.Response(generatedAt: "BAD"), context)),
            (AiResultNormalizationFailureKind.InvalidStatus, "result.status",
                (response, context) =>
                {
                    var invalid = E4TestSupport.Response();
                    invalid.Result.Status = (AiContractAnalysisStatus)42;
                    return AiResultNormalizer.Normalize(invalid, context);
                }),
            (AiResultNormalizationFailureKind.InvalidScientificSection, "result.designs[0].metrics",
                (response, context) => AiResultNormalizer.Normalize(
                    E4TestSupport.Response(designs: [E4TestSupport.Design(metrics: "{}")]), context)),
            (AiResultNormalizationFailureKind.InvalidFileManifest, "files[0].path",
                (response, context) => AiResultNormalizer.Normalize(
                    E4TestSupport.Response(files: [E4TestSupport.File("../x")]), context)),
            (AiResultNormalizationFailureKind.InvalidTiming, "timings.total_s",
                (response, context) => AiResultNormalizer.Normalize(
                    E4TestSupport.Response(timings: new AiContractTimings { TotalS = -1, Modules = [] }), context)),
            (AiResultNormalizationFailureKind.SafetyLimitExceeded, "timings.modules",
                (response, context) =>
                {
                    var modules = new Dictionary<string, double>();
                    for (var index = 0; index <= AiResultNormalizationLimits.MaxTimingModules; index++)
                    {
                        modules[$"m{index}"] = 1;
                    }

                    return AiResultNormalizer.Normalize(
                        E4TestSupport.Response(timings: new AiContractTimings { TotalS = 1, Modules = modules }), context);
                }),
            (AiResultNormalizationFailureKind.InvalidIdentity, "result.engine_version",
                (response, context) => AiResultNormalizer.Normalize(E4TestSupport.Response(engineVersion: ""), context)),
        };

        foreach (var (kind, fieldPath, act) in failures)
        {
            var exception = Assert.Throws<AiResultNormalizationException>(
                () => act(E4TestSupport.Response(), E4TestSupport.Context()));

            exception.Kind.Should().Be(kind);
            exception.FieldPath.Should().Be(fieldPath);
            exception.Message.Should().NotBeNullOrWhiteSpace();
        }
    }

    [Fact]
    public void NoPublicProblemDetailsMapping_ExistsInTheE4Boundary()
    {
        var types = typeof(AiResultNormalizer).Assembly.GetTypes()
            .Where(t => t.Namespace == "Urbanova.Application.AiEngine.Results")
            .ToArray();

        types.Should().NotBeEmpty();
        types.Should().OnlyContain(t => !t.IsPublic);
        types.Select(t => t.Name).Should().NotContain(n => n.Contains("ProblemDetails", StringComparison.Ordinal));
        types.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Select(m => m.ReturnType.FullName ?? string.Empty)
            .Should().NotContain(n => n.Contains("ProblemDetails", StringComparison.Ordinal));
    }
}
