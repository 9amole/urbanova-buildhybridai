using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Urbanova.Application.Storage;
using Urbanova.Infrastructure.Storage;

namespace Urbanova.UnitTests;

/// <summary>
/// B5 local provider: tenant/project layout, measured size, atomic overwrite, idempotent delete
/// and cancellation cleanup. Every test uses a unique temporary root.
/// </summary>
public sealed class LocalFileSystemObjectStorageTests : IDisposable
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProjectId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ArtifactId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "urbanova-artifact-tests", Guid.NewGuid().ToString("N"));

    private readonly LocalFileSystemObjectStorageProvider _provider;

    public LocalFileSystemObjectStorageTests()
    {
        _provider = new LocalFileSystemObjectStorageProvider(Options.Create(new ArtifactStorageOptions
        {
            LocalRootPath = _root,
        }));
    }

    private static ArtifactObjectKey Key(ArtifactKind kind = ArtifactKind.AnalysisOutput) =>
        ArtifactObjectKey.For(
            ArtifactScope.Create(TenantId, ProjectId), kind, ArtifactId, ".json");

    private static MemoryStream Content(string value) => new(Encoding.UTF8.GetBytes(value));

    [Fact]
    public async Task Put_WritesUnderTenantProjectAndReturnsMeasuredSize()
    {
        var stored = await _provider.PutAsync(Key(), Content("{\"value\":1}"), "application/json");

        stored.SizeBytes.Should().Be(11);
        stored.Key.Should().Be(Key());

        var expectedPath = Path.Combine(
            _root,
            "tenants",
            TenantId.ToString("N"),
            "projects",
            ProjectId.ToString("N"),
            "analysis-output",
            $"{ArtifactId:N}.json");

        File.Exists(expectedPath).Should().BeTrue();
        (await File.ReadAllTextAsync(expectedPath)).Should().Be("{\"value\":1}");
        (await _provider.ExistsAsync(Key())).Should().BeTrue();
    }

    [Fact]
    public async Task Put_OverwritesTheSameKeyAtomically()
    {
        await _provider.PutAsync(Key(), Content("first"), "application/json");
        await _provider.PutAsync(Key(), Content("second"), "application/json");

        await using var stream = await _provider.OpenReadAsync(Key());
        using var reader = new StreamReader(stream);
        (await reader.ReadToEndAsync()).Should().Be("second");
    }

    [Fact]
    public async Task OpenRead_MissingArtifact_ThrowsNotFound()
    {
        var act = () => _provider.OpenReadAsync(Key(ArtifactKind.Report));

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.NotFound);
    }

    [Fact]
    public async Task Delete_IsIdempotent()
    {
        await _provider.PutAsync(Key(), Content("{}"), "application/json");

        (await _provider.DeleteAsync(Key())).Should().BeTrue();
        (await _provider.ExistsAsync(Key())).Should().BeFalse();
        (await _provider.DeleteAsync(Key())).Should().BeFalse();
    }

    [Fact]
    public async Task Put_WithACancelledToken_LeavesNoTemporaryOrFinalFile()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var act = () => _provider.PutAsync(
            Key(), Content("cancelled"), "application/json", cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();

        if (Directory.Exists(_root))
        {
            Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories)
                .Should().BeEmpty("a cancelled write must clean up its temporary file");
        }
    }

    [Fact]
    public async Task Put_RejectsAnInvalidContentType()
    {
        var act = () => _provider.PutAsync(Key(), Content("{}"), "not-a-media-type");

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidContentType);
    }

    [Fact]
    public async Task FacadeAndLocalProvider_RoundTripWithoutDatabase()
    {
        var storage = new ArtifactStorage(
            _provider,
            Options.Create(new ArtifactStorageOptions { LocalRootPath = _root }),
            new NoExpirationRetentionPolicy(),
            new NoOpArtifactDeletionHook(),
            new NullArtifactAuditSink());

        var metadata = await storage.PutAsync(new ArtifactWriteRequest(
            Key(ArtifactKind.Report), "report.json", "application/json", null, Content("{\"report\":true}")));

        await using (var stream = await storage.OpenReadAsync(metadata.ObjectKey))
        using (var reader = new StreamReader(stream))
        {
            (await reader.ReadToEndAsync()).Should().Be("{\"report\":true}");
        }

        (await storage.DeleteAsync(new ArtifactDeleteRequest(metadata.ObjectKey))).Should().BeTrue();
        (await storage.ExistsAsync(metadata.ObjectKey)).Should().BeFalse();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }
}
