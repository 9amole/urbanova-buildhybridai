using System.Reflection;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests;

/// <summary>
/// Port guards for the E1 AI Engine boundary (mirrors <c>PipelineIntegrationPortTests</c>):
/// contracts live in Application, no transport/persistence types in Application or Domain,
/// nothing public in the API assembly.
/// </summary>
public sealed class AiEngineBoundaryTests
{
    private static readonly Type[] Contracts =
    [
        typeof(AiEngineServiceOptions),
        typeof(AiEngineServiceOptionsValidator),
        typeof(IAiEngineServiceProbe),
        typeof(AiEngineHealthResponse),
        typeof(AiEngineReadinessResponse),
        typeof(AiEngineReadinessCheck),
        typeof(AiEngineErrorBody),
        typeof(AiEngineErrorInfo),
        typeof(AiEngineErrorDetail),
        typeof(AiEngineProbeException),
        typeof(AiEngineProbeFailureKind),
    ];

    [Fact]
    public void AiEngineContracts_LiveInTheApplicationAiEngineNamespace()
    {
        var applicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;

        Contracts.Should().OnlyContain(t => t.Assembly == applicationAssembly && t.Namespace == "Urbanova.Application.AiEngine");
    }

    [Fact]
    public void ApplicationAiEngine_ShouldNotReferenceTransportOrPersistenceAssemblies()
    {
        var applicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;
        var refs = applicationAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();

        refs.Should().NotContain("System.Net.Http",
            "the probe port is transport-neutral; concrete transports are Infrastructure concerns");
        refs.Should().NotContain("Microsoft.EntityFrameworkCore");
        refs.Should().NotContain("Urbanova.Infrastructure");
        refs.Should().NotContain(name =>
            name != null && name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
    }

    [Fact]
    public void AiEngineClientAndDi_LiveInTheInfrastructureAiEngineNamespace()
    {
        typeof(AiEngineHttpProbeClient).Assembly.Should().BeSameAs(typeof(AiEngineDependencyInjection).Assembly);
        typeof(AiEngineHttpProbeClient).Namespace.Should().Be("Urbanova.Infrastructure.AiEngine");
        typeof(AiEngineDependencyInjection).Namespace.Should().Be("Urbanova.Infrastructure.AiEngine");
    }

    [Fact]
    public void AiEnginePort_OffersExactlyTheTwoProbeOperations()
    {
        var methods = typeof(IAiEngineServiceProbe)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})")
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        methods.Should().Equal(["GetHealthAsync(CancellationToken)", "GetReadinessAsync(CancellationToken)"]);

        var returnTypes = typeof(IAiEngineServiceProbe).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(method => method.ReturnType)
            .ToArray();
        returnTypes.Should().OnlyContain(type =>
            type == typeof(Task) || type == typeof(Task<AiEngineHealthResponse>) || type == typeof(Task<AiEngineReadinessResponse>));
    }

    [Fact]
    public void AiEngineDto_IsNotPublicInTheApiAssembly()
    {
        var apiAssembly = typeof(Urbanova.Api.Controllers.PipelineAnalysisController).Assembly;

        apiAssembly.GetTypes()
            .Where(type => type.IsPublic && type.Namespace?.StartsWith("Urbanova.Api", StringComparison.Ordinal) == true)
            .Where(type => type.Namespace!.Contains("AiEngine", StringComparison.Ordinal))
            .Select(type => type.FullName)
            .Should().BeEmpty("no AI Engine probe DTO or client is exposed by any public API type");
    }

    [Fact]
    public void LegacyWorkflowAndAiRelayTypes_AreNotReferencedByTheAiEngineBoundary()
    {
        var infrastructureAssembly = typeof(AiEngineHttpProbeClient).Assembly;
        var offenders = infrastructureAssembly.GetTypes()
            .Where(type => type.Name.Contains("WorkflowEngineClient") || type.Name.Contains("Relay"))
            .Select(type => type.FullName ?? type.Name)
            .ToArray();
        offenders.Should().BeEmpty("the AI Engine boundary must not revive workflow or legacy relay types");
    }
}
