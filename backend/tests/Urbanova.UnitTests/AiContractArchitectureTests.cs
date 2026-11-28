using System.Reflection;
using FluentAssertions;

namespace Urbanova.UnitTests;

/// <summary>
/// E2 public/internal boundary guards (mirrors <c>AiEngineBoundaryTests</c>): private AI
/// Contract 2.0 transport models stay in Application, no Python or binary artifact content enters
/// the public DTO set, the B5 canonical key layout is pinned, and no legacy proxy type is reused.
/// </summary>
public sealed class AiContractArchitectureTests
{
    private static readonly Assembly ApplicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;
    private static readonly Assembly ApiAssembly = typeof(Urbanova.Api.Controllers.PipelineAnalysisController).Assembly;

    [Fact]
    public void AiContractTypes_LiveInTheApplicationPipelineIntegrationNamespace()
    {
        // The E2 private transport models are the existing public Application contracts
        // (PipelineIntegration): they are compared, not duplicated (see
        // AiContractRequestCompatibilityTests / AiContractResponseCompatibilityTests).
        var types = new[]
        {
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisRequest),
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisEffectiveRequest),
            typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisResponse),
            typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineRequest),
            typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineInvocation),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestMapper),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestValidator),
            typeof(Urbanova.Application.PipelineIntegration.PipelineResponseValidator),
            typeof(Urbanova.Application.PipelineIntegration.PipelineRequestLimits),
        };

        types.Should().OnlyContain(type => type.Namespace == "Urbanova.Application.PipelineIntegration");
    }

    [Fact]
    public void ApplicationAssembly_DoesNotReferenceTransportOrPersistenceAssemblies()
    {
        var refs = ApplicationAssembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToHashSet();

        refs.Should().NotContain("System.Net.Http");
        refs.Should().NotContain("Microsoft.EntityFrameworkCore");
        refs.Should().NotContain("Urbanova.Infrastructure");
        refs.Should().NotContain(name => name != null && name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public void ApiAssembly_ExposesNoAiContractType()
    {
        var offenders = ApiAssembly.GetTypes()
            .Where(type => type.IsPublic)
            .Where(type => (type.Name ?? string.Empty).Contains("AiContract", StringComparison.Ordinal))
            .Select(type => type.FullName)
            .ToArray();

        offenders.Should().BeEmpty("E2 adds no public ASP.NET contract types; the AI 2.0 models stay internal to Application");
    }

    [Fact]
    public void B5StorageKey_LayoutIsPinned()
    {
        var tenantId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var projectId = Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa");
        var artifactId = Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff");

        var key = Urbanova.Application.Storage.ArtifactObjectKey.For(
            Urbanova.Application.Storage.ArtifactScope.Create(tenantId, projectId),
            Urbanova.Application.Storage.ArtifactKind.AnalysisOutput,
            artifactId,
            ".json");

        key.Value.Should().Be($"tenants/{tenantId:N}/projects/{projectId:N}/analysis-output/{artifactId:N}.json");
    }

    [Fact]
    public void StorageDtos_ContainNoBinaryArtifactContent()
    {
        var types = ApplicationAssembly.GetTypes()
            .Where(type => type.Namespace == "Urbanova.Application.Storage")
            .Where(type => type.IsVisible);

        types.Should().NotBeEmpty();

        foreach (var type in types)
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                property.PropertyType.Should().NotBeAssignableTo<byte[]>()
                    .And.NotBeAssignableTo<Array>(
                        "storage DTOs carry metadata and references, never binary content (E2, pinned)");
            }
        }
    }

    [Fact]
    public void AiEngineBoundary_StillHasNoWorkflowOrRelayTypes()
    {
        var offenders = typeof(Urbanova.Infrastructure.AiEngine.AiEngineHttpProbeClient).Assembly.GetTypes()
            .Where(type => type.Name.Contains("WorkflowEngineClient", StringComparison.Ordinal)
                        || type.Name.Contains("Relay", StringComparison.Ordinal))
            .Select(type => type.FullName ?? type.Name)
            .ToArray();

        offenders.Should().BeEmpty("the AI Engine boundary must not revive workflow or legacy relay types");
    }
}
