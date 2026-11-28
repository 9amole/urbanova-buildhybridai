using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Urbanova.Application.Storage;
using Urbanova.Infrastructure.Storage;

namespace Urbanova.UnitTests;

/// <summary>
/// B5 wiring: configuration selects the provider, startup validation fails closed, and consumers
/// can replace the lifecycle hooks without touching the storage facade.
/// </summary>
public sealed class ArtifactStorageDependencyInjectionTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "urbanova-artifact-di-tests", Guid.NewGuid().ToString("N"));

    private static IConfiguration Config(params (string Key, string Value)[] pairs) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(pairs.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();

    [Fact]
    public void DefaultConfiguration_RegistersTheLocalProviderAndInertHooks()
    {
        var services = new ServiceCollection();
        services.AddArtifactStorage(Config());

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IObjectStorageProvider>()
            .Should().BeOfType<LocalFileSystemObjectStorageProvider>();
        provider.GetRequiredService<IArtifactStorage>().Should().BeOfType<ArtifactStorage>();
        provider.GetRequiredService<IArtifactRetentionPolicy>()
            .Should().BeOfType<NoExpirationRetentionPolicy>();
        provider.GetRequiredService<IArtifactDeletionHook>()
            .Should().BeOfType<NoOpArtifactDeletionHook>();
        provider.GetRequiredService<IArtifactAuditSink>()
            .Should().BeOfType<NullArtifactAuditSink>();
    }

    [Fact]
    public async Task ConfiguredLocalRoot_IsUsedEndToEnd()
    {
        var services = new ServiceCollection();
        services.AddArtifactStorage(Config(
            ("ArtifactStorage:Provider", "Local"),
            ("ArtifactStorage:LocalRootPath", _root)));

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IArtifactStorage>();
        var key = ArtifactObjectKey.For(
            ArtifactScope.Create(Guid.NewGuid(), Guid.NewGuid()),
            ArtifactKind.Image,
            Guid.NewGuid(),
            ".png");

        var metadata = await storage.PutAsync(new ArtifactWriteRequest(
            key,
            "image.png",
            "image/png",
            null,
            new MemoryStream(Encoding.UTF8.GetBytes("png-bytes"))));

        metadata.SizeBytes.Should().Be(9);
        (await storage.ExistsAsync(key)).Should().BeTrue();
        Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Should().ContainSingle();
    }

    [Fact]
    public void S3Selection_FailsClosedAtStartupValidation()
    {
        var services = new ServiceCollection();
        services.AddArtifactStorage(Config(
            ("ArtifactStorage:Provider", "S3"),
            ("ArtifactStorage:S3:BucketName", "urbanova-artifacts"),
            ("ArtifactStorage:S3:Region", "eu-central-1")));

        using var provider = services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<IArtifactStorage>();

        act.Should().Throw<OptionsValidationException>()
            .WithMessage("*scaffolding*");
    }

    [Fact]
    public void InvalidOptions_FailWhenResolved()
    {
        var services = new ServiceCollection();
        services.AddArtifactStorage(Config(("ArtifactStorage:MaxObjectBytes", "0")));

        using var provider = services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<IArtifactStorage>();

        act.Should().Throw<OptionsValidationException>()
            .WithMessage("*MaxObjectBytes*");
    }

    [Fact]
    public void ConsumerHooksRegisteredBeforeTheExtension_AreKept()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IArtifactAuditSink, RecordingAuditSink>();
        services.AddArtifactStorage(Config());

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IArtifactAuditSink>().Should().BeOfType<RecordingAuditSink>();
    }

    [Fact]
    public async Task S3Scaffold_FailsEveryOperationAsUnavailable()
    {
        var s3 = new S3CompatibleObjectStorageProvider(Options.Create(new ArtifactStorageOptions
        {
            Provider = ArtifactStorageProvider.S3,
            S3 = new S3CompatibleStorageOptions
            {
                BucketName = "urbanova-artifacts",
                Region = "eu-central-1",
            },
        }));
        var key = ArtifactObjectKey.For(
            ArtifactScope.Create(Guid.NewGuid(), Guid.NewGuid()),
            ArtifactKind.AiArtifact,
            Guid.NewGuid(),
            ".json");

        (await Assert.ThrowsAsync<ArtifactStorageException>(
                () => s3.PutAsync(key, new MemoryStream(), "application/json")))
            .ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageUnavailable);
        (await Assert.ThrowsAsync<ArtifactStorageException>(
                () => s3.OpenReadAsync(key)))
            .ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageUnavailable);
        (await Assert.ThrowsAsync<ArtifactStorageException>(
                () => s3.ExistsAsync(key)))
            .ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageUnavailable);
        (await Assert.ThrowsAsync<ArtifactStorageException>(
                () => s3.DeleteAsync(key)))
            .ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageUnavailable);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private sealed class RecordingAuditSink : IArtifactAuditSink
    {
        public Task RecordAsync(ArtifactAuditRecord record, CancellationToken ct = default) =>
            Task.CompletedTask;
    }
}
