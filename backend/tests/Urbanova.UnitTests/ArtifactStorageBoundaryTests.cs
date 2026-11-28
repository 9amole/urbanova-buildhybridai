using System.Reflection;
using FluentAssertions;
using Urbanova.Application.Storage;
using Urbanova.Infrastructure.Storage;

namespace Urbanova.UnitTests;

/// <summary>
/// B5 architecture boundaries: contracts stay in Application, implementations stay in
/// Infrastructure, storage ports expose only reviewed operations, and metadata can never carry
/// binary content into SQL.
/// </summary>
public sealed class ArtifactStorageBoundaryTests
{
    private static readonly Assembly ApplicationAssembly = typeof(ArtifactStorage).Assembly;

    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "Microsoft.AspNetCore",
        "Microsoft.EntityFrameworkCore",
        "Urbanova.Infrastructure",
        "Urbanova.Api",
    ];

    private static readonly Type[] ContractTypes =
    [
        typeof(ArtifactStorage),
        typeof(ArtifactStorageOptions),
        typeof(ArtifactStorageOptionsValidator),
        typeof(ArtifactStorageException),
        typeof(ArtifactStorageErrorCodes),
        typeof(ArtifactKind),
        typeof(ArtifactScope),
        typeof(ArtifactObjectKey),
        typeof(ArtifactContentTypes),
        typeof(ArtifactReference),
        typeof(ArtifactMetadata),
        typeof(ArtifactAuditAction),
        typeof(ArtifactAuditRecord),
        typeof(ArtifactWriteRequest),
        typeof(ArtifactDeleteRequest),
        typeof(StoredObject),
        typeof(IObjectStorageProvider),
        typeof(IArtifactStorage),
        typeof(IArtifactRetentionPolicy),
        typeof(IArtifactDeletionHook),
        typeof(IArtifactAuditSink),
        typeof(NoExpirationRetentionPolicy),
        typeof(NoOpArtifactDeletionHook),
        typeof(NullArtifactAuditSink),
    ];

    [Fact]
    public void StorageContracts_ShouldLiveInTheApplicationStorageNamespace()
    {
        ContractTypes.Should().OnlyContain(type =>
            type.Assembly == ApplicationAssembly
            && type.Namespace == "Urbanova.Application.Storage");
    }

    [Fact]
    public void StorageContracts_ShouldNotReferencePersistenceTransportOrOuterLayers()
    {
        var offenders = ApplicationAssembly.GetTypes()
            .Where(type => type.Namespace == "Urbanova.Application.Storage")
            .Where(type => DeclaredMemberTypes(type).Any(memberType =>
                ForbiddenAssemblyPrefixes.Any(prefix => DependsOnAssembly(memberType, prefix))))
            .Select(type => type.FullName ?? type.Name)
            .ToArray();

        offenders.Should().BeEmpty(
            "storage contracts are plain Application types; providers and transports live outside");
    }

    [Fact]
    public void ApplicationAssembly_ShouldNotReferenceAspNetCoreOrEfCoreAssembliesByPrefix()
    {
        var forbiddenReferences = ApplicationAssembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .Where(name => ForbiddenAssemblyPrefixes.Any(prefix =>
                name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToArray();

        forbiddenReferences.Should().BeEmpty(
            "Application must not take an ASP.NET Core (or outer-layer) assembly dependency, "
            + "including Microsoft.AspNetCore.* assemblies");
    }

    [Fact]
    public void MetadataAndReferences_ShouldNeverCarryBinaryContent()
    {
        foreach (var type in new[]
                 {
                     typeof(ArtifactMetadata),
                     typeof(ArtifactReference),
                     typeof(ArtifactAuditRecord),
                     typeof(StoredObject),
                 })
        {
            var propertyTypes = type
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => property.PropertyType)
                .ToArray();

            propertyTypes.Should().NotContain(propertyType =>
                propertyType == typeof(byte[])
                || typeof(Stream).IsAssignableFrom(propertyType)
                || (propertyType.IsGenericType
                    && (propertyType.GetGenericTypeDefinition() == typeof(Memory<>)
                        || propertyType.GetGenericTypeDefinition() == typeof(ReadOnlyMemory<>))
                    && propertyType.GetGenericArguments()[0] == typeof(byte)),
                $"{type.Name} is metadata only; binary content belongs to the storage provider");
        }
    }

    [Fact]
    public void InfrastructureImplementations_ShouldLiveInTheInfrastructureStorageNamespace()
    {
        typeof(LocalFileSystemObjectStorageProvider).Namespace
            .Should().Be("Urbanova.Infrastructure.Storage");
        typeof(S3CompatibleObjectStorageProvider).Namespace
            .Should().Be("Urbanova.Infrastructure.Storage");
        typeof(ArtifactStorageDependencyInjection).Namespace
            .Should().Be("Urbanova.Infrastructure.Storage");

        typeof(LocalFileSystemObjectStorageProvider).IsSealed.Should().BeTrue();
        typeof(S3CompatibleObjectStorageProvider).IsSealed.Should().BeTrue();
        typeof(ArtifactStorage).IsSealed.Should().BeTrue();
    }

    [Fact]
    public void ObjectStoragePort_ShouldExposeExactlyTheFourBinaryOperations()
    {
        var methods = typeof(IObjectStorageProvider)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(Signature)
            .OrderBy(signature => signature, StringComparer.Ordinal)
            .ToArray();

        methods.Should().Equal(
            [
                "DeleteAsync(ArtifactObjectKey, CancellationToken)",
                "ExistsAsync(ArtifactObjectKey, CancellationToken)",
                "OpenReadAsync(ArtifactObjectKey, CancellationToken)",
                "PutAsync(ArtifactObjectKey, Stream, String, CancellationToken)",
            ],
            "the provider owns binary content only: no metadata, authorization or retention operation");
    }

    [Fact]
    public void ArtifactStoragePort_ShouldExposeExactlyTheFourPolicyAwareOperations()
    {
        var methods = typeof(IArtifactStorage)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Select(Signature)
            .OrderBy(signature => signature, StringComparer.Ordinal)
            .ToArray();

        methods.Should().Equal(
            [
                "DeleteAsync(ArtifactDeleteRequest, CancellationToken)",
                "ExistsAsync(ArtifactObjectKey, CancellationToken)",
                "OpenReadAsync(ArtifactObjectKey, CancellationToken)",
                "PutAsync(ArtifactWriteRequest, CancellationToken)",
            ]);
    }

    private static string Signature(MethodInfo method) =>
        $"{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.Name))})";

    private static IEnumerable<Type> DeclaredMemberTypes(Type type)
    {
        const BindingFlags Declared =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        foreach (var property in type.GetProperties(Declared))
            yield return property.PropertyType;

        foreach (var field in type.GetFields(Declared))
            yield return field.FieldType;

        foreach (var @event in type.GetEvents(Declared))
        {
            if (@event.EventHandlerType is { } handlerType)
                yield return handlerType;
        }

        foreach (var method in type.GetMethods(Declared))
        {
            yield return method.ReturnType;
            foreach (var parameter in method.GetParameters())
                yield return parameter.ParameterType;
        }

        foreach (var constructor in type.GetConstructors(Declared))
        {
            foreach (var parameter in constructor.GetParameters())
                yield return parameter.ParameterType;
        }
    }

    private static bool DependsOnAssembly(Type type, string assemblyPrefix)
    {
        if (type.Assembly.GetName().Name is { } assemblyName
            && assemblyName.StartsWith(assemblyPrefix, StringComparison.Ordinal))
        {
            return true;
        }

        if (type.HasElementType && type.GetElementType() is { } elementType
            && DependsOnAssembly(elementType, assemblyPrefix))
        {
            return true;
        }

        return type.IsGenericType
               && type.GetGenericArguments().Any(argument => DependsOnAssembly(argument, assemblyPrefix));
    }
}
