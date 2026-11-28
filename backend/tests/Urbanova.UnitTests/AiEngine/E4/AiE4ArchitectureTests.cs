using System.Reflection;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 architecture guards: internal Application-only normalization, no transport/ASP.NET/Infrastructure/EF/Worker/
/// storage/database dependency, no controller or public route, E3 unchanged and public Pipeline contracts unchanged.
/// </summary>
public sealed class AiE4ArchitectureTests
{
    private static readonly Assembly ApplicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;
    private static readonly Assembly ApiAssembly = typeof(Urbanova.Api.Controllers.PipelineAnalysisController).Assembly;
    private static readonly Type[] E4Types = ApplicationAssembly.GetTypes()
        .Where(t => t.Namespace == "Urbanova.Application.AiEngine.Results")
        .ToArray();

    [Fact]
    public void E4Types_AreInternal_ApplicationOnly()
    {
        E4Types.Should().NotBeEmpty();
        E4Types.Should().OnlyContain(t => !t.IsPublic && !t.IsNestedPublic);
        E4Types.Should().OnlyContain(t => t.Assembly == ApplicationAssembly);
    }

    [Fact]
    public void E4Boundary_HasNoTransportPersistenceAspNetInfrastructureOrWorkerDependency()
    {
        foreach (var type in E4Types)
        {
            var memberTypeNames = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(p => p.PropertyType.FullName ?? string.Empty)
                .Concat(type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Select(f => f.FieldType.FullName ?? string.Empty))
                .Concat(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .SelectMany(m => m.GetParameters().Select(p => p.ParameterType.FullName ?? string.Empty)
                        .Append(m.ReturnType.FullName ?? string.Empty)))
                .ToArray();

            memberTypeNames.Should().NotContain(n => n.Contains("HttpClient", StringComparison.Ordinal), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("JsonDocument", StringComparison.Ordinal), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("Stream", StringComparison.Ordinal), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("DbContext", StringComparison.Ordinal), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("Urbanova.Infrastructure", StringComparison.Ordinal), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("Microsoft.AspNetCore", StringComparison.Ordinal), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("AnalysisJob", StringComparison.Ordinal), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("ArtifactStorage", StringComparison.Ordinal), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("Worker", StringComparison.OrdinalIgnoreCase), type.Name);
            memberTypeNames.Should().NotContain(n => n.Contains("DbSet", StringComparison.Ordinal), type.Name);
        }
    }

    [Fact]
    public void ApplicationAssembly_StillHasNoTransportOrPersistenceReference()
    {
        var refs = ApplicationAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();

        refs.Should().NotContain("System.Net.Http");
        refs.Should().NotContain("Microsoft.EntityFrameworkCore");
        refs.Should().NotContain("Urbanova.Infrastructure");
        refs.Should().NotContain(n => n != null && n.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        refs.Should().NotContain(n => n != null && n.Contains("Worker", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NoControllerOrPublicRoute_IsAdded()
    {
        E4Types.Should().NotContain(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t));
        ApiAssembly.GetTypes().Where(t => t.IsPublic).Select(t => t.FullName ?? string.Empty)
            .Should().NotContain(n => n.Contains("AiNormalized", StringComparison.Ordinal)
                || n.Contains("AiResultNormalization", StringComparison.Ordinal)
                || n.Contains("AiArtifactCandidate", StringComparison.Ordinal));

        var controllers = ApiAssembly.GetTypes().Where(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t));
        foreach (var controller in controllers)
        {
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                method.GetParameters().Select(p => p.ParameterType.FullName ?? string.Empty)
                    .Should().NotContain(n => n.Contains("AiNormalized", StringComparison.Ordinal)
                        || n.Contains("AiResultNormalization", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void E3AnalysePortAndClient_AreUnchanged()
    {
        var methods = typeof(IAiEngineAnalyseClient).GetMethods();
        methods.Should().ContainSingle();
        var method = methods.Single();
        method.Name.Should().Be("AnalyseAsync");
        method.ReturnType.Should().Be(typeof(Task<AiContractAnalyseResponse>));
        method.GetParameters().Select(p => p.ParameterType)
            .Should().Equal(typeof(AiAnalyseEnvelope), typeof(string), typeof(CancellationToken));
        typeof(AiEngineHttpAnalyseClient).Should().NotBeNull();
    }

    [Fact]
    public void PublicPipelineContracts_AreUnchanged()
    {
        AiContractSchemaExtensions.GetJsonPropertyNames(typeof(PipelineAnalysisRequest)).Should().Equal(
        [
            "analysis_month",
            "analysis_year",
            "clip_to_boundary",
            "data_confidence_override",
            "grid_resolution_m",
            "site_geojson",
        ]);

        AiContractSchemaExtensions.GetJsonPropertyNames(typeof(PipelineAnalysisResponse)).Should().Equal(
        [
            "_schema",
            "analysis_results",
            "cause_attribution",
            "cost_estimate",
            "expected_impact",
            "future_predictions",
            "problem_areas",
            "recommendations",
            "site_profile",
            "thermal_risk",
        ]);
    }

    [Fact]
    public void E4Types_ExposeNoPublicScientificContract()
    {
        var publicNames = E4Types.Where(t => t.IsPublic).Select(t => t.Name).ToArray();
        publicNames.Should().BeEmpty("E4 normalized models are internal, not public API contracts");
        typeof(AiNormalizedAnalysisResult).IsPublic.Should().BeFalse();
        typeof(AiArtifactCandidate).IsPublic.Should().BeFalse();
        typeof(AiResultNormalizer).IsPublic.Should().BeFalse();
    }
}
