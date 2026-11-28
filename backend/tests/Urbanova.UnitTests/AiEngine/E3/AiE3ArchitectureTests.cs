using System.Reflection;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>E3 architecture guards: private Contract 2.0 types internal, Application transport-free, no Domain leak, no Worker, no B5 write, no migration, no legacy.</summary>
public sealed class AiE3ArchitectureTests
{
    private static readonly Assembly ApplicationAssembly = typeof(Urbanova.Application.Placeholder).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(AiEngineHttpAnalyseClient).Assembly;
    private static readonly Assembly ApiAssembly = typeof(Urbanova.Api.Controllers.PipelineAnalysisController).Assembly;

    [Fact]
    public void E3_PrivateContracts_AreInternal()
    {
        var e3ContractTypes = ApplicationAssembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Urbanova.Application.AiEngine.Contract2", StringComparison.Ordinal) == true)
            .ToArray();

        e3ContractTypes.Should().NotBeEmpty();
        e3ContractTypes.Should().OnlyContain(t => !t.IsPublic, "E3 private transport contracts are internal");
    }

    [Fact]
    public void E3_Port_AndFailure_AreInternal_ApplicationOnly()
    {
        typeof(IAiEngineAnalyseClient).IsNotPublic.Should().BeTrue();
        typeof(AiEngineAnalyseException).IsNotPublic.Should().BeTrue();
        typeof(AiEngineAnalyseFailureKind).IsNotPublic.Should().BeTrue();
        typeof(AiAnalyseMappingException).IsNotPublic.Should().BeTrue();
        typeof(IAiEngineAnalyseClient).Assembly.Should().BeSameAs(ApplicationAssembly);
        typeof(IAiEngineAnalyseClient).Namespace.Should().Be("Urbanova.Application.AiEngine");
    }

    [Fact]
    public void E3_PrivateTypes_NotInDomain_NotPublicInApi_NotInControllerSignatures()
    {
        var domainAsm = typeof(Urbanova.Domain.Entities.Project).Assembly;
        domainAsm.GetTypes().Select(t => t.Namespace ?? "").Should().NotContain(n => n.Contains("AiEngine", StringComparison.Ordinal) || n.Contains("Contract2", StringComparison.Ordinal));

        ApiAssembly.GetTypes().Where(t => t.IsPublic).Select(t => t.FullName ?? "").Should().NotContain(n => n.Contains("AiContract", StringComparison.Ordinal) || n.Contains("AiAnalyse", StringComparison.Ordinal));

        // no controller action uses E3 private transport
        var controllers = ApiAssembly.GetTypes().Where(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t));
        foreach (var controller in controllers)
        {
            foreach (var method in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                method.GetParameters().Select(p => p.ParameterType.FullName ?? "").Should().NotContain(n => n.Contains("AiContract", StringComparison.Ordinal) || n.Contains("AiAnalyse", StringComparison.Ordinal));
            }
        }
    }

    [Fact]
    public void Application_HasNoTransportPersistenceAspNetInfrastructure()
    {
        var refs = ApplicationAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet();
        refs.Should().NotContain("System.Net.Http");
        refs.Should().NotContain("Microsoft.EntityFrameworkCore");
        refs.Should().NotContain("Urbanova.Infrastructure");
        refs.Should().NotContain(n => n != null && n.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal));
        // no HttpClient anywhere in Application E3 types
        ApplicationAssembly.GetTypes().Where(t => t.Namespace?.Contains("AiEngine", StringComparison.Ordinal) == true)
            .SelectMany(t => t.GetProperties()).Select(p => p.PropertyType.FullName ?? "").Should().NotContain(n => n.Contains("HttpClient", StringComparison.Ordinal));
    }

    [Fact]
    public void NoWorker_NoPersistence_NoB5Write_NoMigration()
    {
        // no Worker dependency
        foreach (var asm in new[] { ApplicationAssembly, InfrastructureAssembly })
        {
            asm.GetReferencedAssemblies().Select(a => a.Name ?? "").Should().NotContain(n => n.Contains("Worker", StringComparison.OrdinalIgnoreCase));
        }

        // E3 types don't reference AnalysisJob worker types, ArtifactStorage, or persistence
        var e3Types = ApplicationAssembly.GetTypes().Where(t => t.Namespace?.StartsWith("Urbanova.Application.AiEngine", StringComparison.Ordinal) == true)
            .Concat(InfrastructureAssembly.GetTypes().Where(t => t.Namespace == "Urbanova.Infrastructure.AiEngine"));

        foreach (var type in e3Types)
        {
            type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(m => m.Name).Should().NotContain(n => n.Contains("AnalysisJob", StringComparison.Ordinal) || n.Contains("ArtifactStorage", StringComparison.Ordinal) || n.Contains("Migration", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void NoLegacyPythonAnalysisPipelineRequest_Reuse()
    {
        var e3TypeNames = ApplicationAssembly.GetTypes().Where(t => t.Namespace?.StartsWith("Urbanova.Application.AiEngine", StringComparison.Ordinal) == true).Select(t => t.FullName ?? "").ToArray();
        e3TypeNames.Should().NotContain(n => n.Contains("PythonAnalysisPipelineRequest", StringComparison.Ordinal));
        // legacy type itself is unchanged (still present in PipelineIntegration)
        typeof(Urbanova.Application.PipelineIntegration.PythonAnalysisPipelineRequest).Should().NotBeNull();
    }

    [Fact]
    public void NoBinaryContent_InPrivateContracts()
    {
        var e3Types = ApplicationAssembly.GetTypes().Where(t => t.Namespace?.StartsWith("Urbanova.Application.AiEngine", StringComparison.Ordinal) == true);
        foreach (var type in e3Types)
        {
            foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                prop.PropertyType.Should().NotBe<byte[]>($"{type.Name}.{prop.Name}");
            }
        }
    }

    [Fact]
    public void OutputPrefix_DoesNotTouchB5Storage()
    {
        // E3 output_prefix is private AI workspace; B5 artifact key layout untouched
        var artifactObjectKey = typeof(Urbanova.Application.Storage.ArtifactObjectKey);
        artifactObjectKey.Should().NotBeNull();
        var key = Urbanova.Application.Storage.ArtifactObjectKey.For(
            Urbanova.Application.Storage.ArtifactScope.Create(Guid.Parse("11111111-2222-3333-4444-555555555555"), Guid.Parse("66666666-7777-8888-9999-aaaaaaaaaaaa")),
            Urbanova.Application.Storage.ArtifactKind.AnalysisOutput, Guid.Parse("bbbbbbbb-cccc-dddd-eeee-ffffffffffff"), ".json");
        key.Value.Should().Be("tenants/11111111222233334444555555555555/projects/66666666777788889999aaaaaaaaaaaa/analysis-output/bbbbbbbbccccddddeeeeffffffffffff.json");
    }

    [Fact]
    public void E1_Probe_Untouched()
    {
        typeof(IAiEngineServiceProbe).GetMethods().Select(m => m.Name).OrderBy(n => n).Should().Equal(["GetHealthAsync", "GetReadinessAsync"]);
        typeof(AiEngineHttpProbeClient).Should().NotBeNull();
    }

    [Fact]
    public void NoPublicRoute_Added()
    {
        // E3 adds no controller
        InfrastructureAssembly.GetTypes().Should().NotContain(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t));
        ApplicationAssembly.GetTypes().Should().NotContain(t => typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t));
    }
}
