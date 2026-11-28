using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Urbanova.Application.Storage;

namespace Urbanova.UnitTests;

/// <summary>
/// B5 facade: the shared policy layer around any provider. These tests use a recording provider so
/// no filesystem or database is touched; they assert measured size, hashing, hooks, compensation
/// and fail-closed behavior.
/// </summary>
public sealed class ArtifactStorageTests
{
    private static readonly Guid TenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProjectId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid ArtifactId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static ArtifactObjectKey Key(ArtifactKind kind = ArtifactKind.AnalysisOutput) =>
        ArtifactObjectKey.For(
            ArtifactScope.Create(TenantId, ProjectId), kind, ArtifactId, ".json");

    private static ArtifactWriteRequest Request(
        ArtifactObjectKey? key = null,
        string content = "{\"ok\":true}",
        string contentType = "application/json",
        long? declaredLengthBytes = null,
        Guid? createdBy = null,
        string fileName = "result.json") =>
        new(
            key ?? Key(),
            fileName,
            contentType,
            declaredLengthBytes,
            new MemoryStream(Encoding.UTF8.GetBytes(content)),
            createdBy);

    private static ArtifactStorage CreateStorage(
        FakeProvider provider,
        ArtifactStorageOptions? options = null,
        IArtifactRetentionPolicy? retention = null,
        IArtifactDeletionHook? deletion = null,
        IArtifactAuditSink? audit = null) =>
        new(
            provider,
            Options.Create(options ?? new ArtifactStorageOptions()),
            retention ?? new NoExpirationRetentionPolicy(),
            deletion ?? new NoOpArtifactDeletionHook(),
            audit ?? new NullArtifactAuditSink());

    [Fact]
    public async Task Put_StoresContentAndReturnsMeasuredMetadata()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider);
        var createdBy = Guid.NewGuid();

        var metadata = await storage.PutAsync(Request(createdBy: createdBy));

        metadata.Reference.Key.Should().Be(Key());
        metadata.ArtifactId.Should().Be(ArtifactId);
        metadata.TenantId.Should().Be(TenantId);
        metadata.ProjectId.Should().Be(ProjectId);
        metadata.Kind.Should().Be(ArtifactKind.AnalysisOutput);
        metadata.FileName.Should().Be("result.json");
        metadata.ContentType.Should().Be("application/json");
        metadata.SizeBytes.Should().Be(11);
        metadata.CreatedBy.Should().Be(createdBy);
        metadata.CreatedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
        metadata.ExpiresAt.Should().BeNull();
        metadata.Sha256Hex.Should().Be(
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("{\"ok\":true}")))
                .ToLowerInvariant());

        provider.WriteKeys.Should().ContainSingle().Which.Should().Be(Key());
        provider.LastContentType.Should().Be("application/json");
        provider.LastContent.Should().Equal(Encoding.UTF8.GetBytes("{\"ok\":true}"));
    }

    [Fact]
    public async Task Put_NormalizesContentTypeBeforeTheProviderSeesIt()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider);

        var metadata = await storage.PutAsync(
            Request(contentType: "Application/JSON; charset=utf-8"));

        metadata.ContentType.Should().Be("application/json");
        provider.LastContentType.Should().Be("application/json");
    }

    [Fact]
    public async Task Put_RejectsDisallowedContentType_WithoutCallingTheProvider()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider, new ArtifactStorageOptions
        {
            AllowedContentTypes = ["image/png"],
        });

        var act = () => storage.PutAsync(Request(contentType: "application/json"));

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.ContentTypeNotAllowed);
        provider.WriteKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task Put_RejectsMalformedContentType()
    {
        var storage = CreateStorage(new FakeProvider());

        var act = () => storage.PutAsync(Request(contentType: "not a media type"));

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidContentType);
    }

    [Fact]
    public async Task Put_RejectsDeclaredLengthAboveTheLimitBeforeWriting()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider, new ArtifactStorageOptions { MaxObjectBytes = 4 });

        var act = () => storage.PutAsync(Request(content: "{}", declaredLengthBytes: 5));

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.TooLarge);
        provider.WriteKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task Put_RejectsActualLengthAboveTheLimit()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider, new ArtifactStorageOptions { MaxObjectBytes = 4 });

        var act = () => storage.PutAsync(Request(content: "12345"));

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.TooLarge);
        provider.WriteKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task Put_AcceptsContentExactlyAtTheLimit()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider, new ArtifactStorageOptions { MaxObjectBytes = 4 });

        var metadata = await storage.PutAsync(Request(content: "1234"));

        metadata.SizeBytes.Should().Be(4);
        provider.Objects.Should().ContainKey(Key());
    }

    [Fact]
    public async Task Put_RejectsEmptyContentAndRemovesTheWrittenObject()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider);

        var act = () => storage.PutAsync(Request(content: string.Empty));

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidContent);
        provider.DeleteKeys.Should().ContainSingle().Which.Should().Be(Key());
    }

    [Fact]
    public async Task Put_RejectsAProviderThatDoesNotConsumeTheContentToTheEnd()
    {
        var provider = new FakeProvider { ReadAtMostBytes = 4 };
        var storage = CreateStorage(provider);

        var act = () => storage.PutAsync(Request(content: "1234567890"));

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageFailure);
        provider.DeleteKeys.Should().ContainSingle().Which.Should().Be(Key());
    }

    [Fact]
    public async Task Put_RejectsProviderSizeMismatchAndRemovesTheWrittenObject()
    {
        var provider = new FakeProvider { ReportSizeOverride = 1 };
        var storage = CreateStorage(provider);

        var act = () => storage.PutAsync(Request());

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageFailure);
        provider.DeleteKeys.Should().ContainSingle().Which.Should().Be(Key());
    }

    [Fact]
    public async Task Put_WhenTheReceiptKeyDiffers_RemovesTheObjectWrittenUnderTheReceiptKey()
    {
        var receiptKey = ArtifactObjectKey.For(
            ArtifactScope.Create(TenantId, ProjectId), ArtifactKind.Report, Guid.NewGuid(), ".json");
        var provider = new FakeProvider { ReceiptKeyOverride = receiptKey };
        var storage = CreateStorage(provider);

        var act = () => storage.PutAsync(Request());

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageFailure);
        provider.DeleteKeys.Should().Contain(receiptKey);
        provider.Objects.Should().NotContainKey(receiptKey);
    }

    [Fact]
    public async Task Put_WrapsProviderFailure()
    {
        var provider = new FakeProvider { PutException = new IOException("disk unavailable") };
        var storage = CreateStorage(provider);

        var act = () => storage.PutAsync(Request());

        var exception = (await act.Should().ThrowAsync<ArtifactStorageException>()).Which;
        exception.ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageFailure);
        exception.InnerException.Should().BeOfType<IOException>();
    }

    [Fact]
    public async Task Put_AppliesTheRetentionPolicy()
    {
        var storage = CreateStorage(
            new FakeProvider(),
            retention: new FixedRetentionPolicy(TimeSpan.FromDays(7)));

        var metadata = await storage.PutAsync(Request());

        metadata.ExpiresAt.Should().NotBeNull();
        metadata.ExpiresAt!.Value.Should().BeCloseTo(
            metadata.CreatedAt.AddDays(7), TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task Put_RejectsAnExpiryThatIsNotInTheFuture()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(
            provider,
            retention: new FixedRetentionPolicy(TimeSpan.FromDays(-1)));

        var act = () => storage.PutAsync(Request());

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidRequest);
        provider.WriteKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task Put_RecordsAMetadataOnlyAuditEvent()
    {
        var audit = new RecordingAuditSink();
        var createdBy = Guid.NewGuid();
        var storage = CreateStorage(new FakeProvider(), audit: audit);

        var metadata = await storage.PutAsync(Request(createdBy: createdBy));

        var record = audit.Records.Should().ContainSingle().Subject;
        record.Action.Should().Be(ArtifactAuditAction.Stored);
        record.Reference.Should().Be(metadata.Reference);
        record.ActorId.Should().Be(createdBy);
        record.Metadata.Should().Be(metadata);
    }

    [Fact]
    public async Task Put_RemovesTheObjectWhenTheAuditHookFails()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider, audit: new ThrowingAuditSink());

        var act = () => storage.PutAsync(Request());

        var exception = (await act.Should().ThrowAsync<ArtifactStorageException>()).Which;
        exception.ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageFailure);
        exception.InnerException.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("audit sink unavailable");
        provider.DeleteKeys.Should().ContainSingle().Which.Should().Be(Key());
        provider.Objects.Should().NotContainKey(Key());
    }

    [Fact]
    public async Task Put_WhenTheAuditHookIsCancelled_ReThrowsUnwrappedAndCompensatesWithANonCancelledToken()
    {
        var provider = new FakeProvider();
        using var cancellation = new CancellationTokenSource();
        var storage = CreateStorage(provider, audit: new CancellingAuditSink(cancellation));

        var act = () => storage.PutAsync(Request(), cancellation.Token);

        (await act.Should().ThrowAsync<OperationCanceledException>())
            .Which.Should().NotBeOfType<ArtifactStorageException>();
        provider.DeleteKeys.Should().ContainSingle().Which.Should().Be(Key());
        provider.Objects.Should().NotContainKey(Key());
        provider.LastDeleteCancellationToken.Should().NotBeNull();
        provider.LastDeleteCancellationToken!.Value.CanBeCanceled.Should().BeFalse();
        provider.LastDeleteCancellationToken.Value.IsCancellationRequested.Should().BeFalse();
    }

    [Fact]
    public async Task Put_RejectsADisplayFileNameThatContainsAPath()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider);

        var act = () => storage.PutAsync(Request(fileName: "../result.json"));

        (await act.Should().ThrowAsync<ArtifactStorageException>())
            .Which.ErrorCode.Should().Be(ArtifactStorageErrorCodes.InvalidRequest);
        provider.WriteKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_WhenTheProviderReportsMissing_DoesNotInvokeHooks()
    {
        var provider = new FakeProvider { DeleteResult = false };
        var audit = new RecordingAuditSink();
        var deletion = new RecordingDeletionHook();
        var storage = CreateStorage(provider, deletion: deletion, audit: audit);

        var deleted = await storage.DeleteAsync(new ArtifactDeleteRequest(Key(), Guid.NewGuid()));

        deleted.Should().BeFalse();
        deletion.References.Should().BeEmpty();
        audit.Records.Should().BeEmpty();
    }

    [Fact]
    public async Task Delete_InvokesTheDeletionAndAuditHooks()
    {
        var provider = new FakeProvider();
        var audit = new RecordingAuditSink();
        var deletion = new RecordingDeletionHook();
        var actorId = Guid.NewGuid();
        var storage = CreateStorage(provider, deletion: deletion, audit: audit);

        var deleted = await storage.DeleteAsync(new ArtifactDeleteRequest(Key(), actorId));

        deleted.Should().BeTrue();
        deletion.References.Should().ContainSingle().Which.Key.Should().Be(Key());
        var record = audit.Records.Should().ContainSingle().Subject;
        record.Action.Should().Be(ArtifactAuditAction.Deleted);
        record.Reference.Key.Should().Be(Key());
        record.ActorId.Should().Be(actorId);
        record.Metadata.Should().BeNull();
    }

    [Fact]
    public async Task Delete_WhenALifecycleHookFails_ReturnsTheStableStorageFailureAfterDeletion()
    {
        var provider = new FakeProvider();
        var storage = CreateStorage(provider, deletion: new ThrowingDeletionHook());

        var act = () => storage.DeleteAsync(new ArtifactDeleteRequest(Key(), Guid.NewGuid()));

        var exception = (await act.Should().ThrowAsync<ArtifactStorageException>()).Which;
        exception.ErrorCode.Should().Be(ArtifactStorageErrorCodes.StorageFailure);
        exception.InnerException.Should().BeOfType<InvalidOperationException>()
            .Which.Message.Should().Be("deletion hook unavailable");
        provider.DeleteKeys.Should().ContainSingle().Which.Should().Be(Key());
    }

    [Fact]
    public async Task OpenReadAndExists_DelegateToTheProvider()
    {
        var provider = new FakeProvider { LastContent = Encoding.UTF8.GetBytes("stored") };
        var storage = CreateStorage(provider);

        await using (var stream = await storage.OpenReadAsync(Key()))
        using (var reader = new StreamReader(stream))
        {
            (await reader.ReadToEndAsync()).Should().Be("stored");
        }

        (await storage.ExistsAsync(Key())).Should().BeTrue();
    }

    private sealed class FakeProvider : IObjectStorageProvider
    {
        public List<ArtifactObjectKey> WriteKeys { get; } = [];

        public List<ArtifactObjectKey> DeleteKeys { get; } = [];

        public Dictionary<ArtifactObjectKey, byte[]> Objects { get; } = [];

        public byte[]? LastContent { get; set; }

        public string? LastContentType { get; private set; }

        public long? ReportSizeOverride { get; set; }

        public int? ReadAtMostBytes { get; set; }

        public bool DeleteResult { get; set; } = true;

        public Exception? PutException { get; set; }

        public ArtifactObjectKey? ReceiptKeyOverride { get; set; }

        public CancellationToken? LastDeleteCancellationToken { get; private set; }

        public async Task<StoredObject> PutAsync(
            ArtifactObjectKey key,
            Stream content,
            string contentType,
            CancellationToken ct = default)
        {
            if (PutException is not null)
                throw PutException;

            using var buffer = new MemoryStream();
            if (ReadAtMostBytes is { } limit)
            {
                var chunk = new byte[Math.Max(1, Math.Min(limit, 4096))];
                var remaining = limit;
                while (remaining > 0)
                {
                    var read = await content.ReadAsync(
                        chunk.AsMemory(0, Math.Min(chunk.Length, remaining)), ct);
                    if (read == 0)
                        break;

                    buffer.Write(chunk, 0, read);
                    remaining -= read;
                }
            }
            else
            {
                await content.CopyToAsync(buffer, ct);
            }

            var bytes = buffer.ToArray();
            LastContent = bytes;
            LastContentType = contentType;
            WriteKeys.Add(key);

            var receiptKey = ReceiptKeyOverride ?? key;
            Objects[receiptKey] = bytes;
            return new StoredObject(receiptKey, ReportSizeOverride ?? bytes.Length);
        }

        public Task<Stream> OpenReadAsync(ArtifactObjectKey key, CancellationToken ct = default) =>
            Task.FromResult<Stream>(new MemoryStream(LastContent ?? []));

        public Task<bool> ExistsAsync(ArtifactObjectKey key, CancellationToken ct = default) =>
            Task.FromResult(true);

        public Task<bool> DeleteAsync(ArtifactObjectKey key, CancellationToken ct = default)
        {
            DeleteKeys.Add(key);
            LastDeleteCancellationToken = ct;
            if (DeleteResult)
                Objects.Remove(key);
            return Task.FromResult(DeleteResult);
        }
    }

    private sealed class FixedRetentionPolicy(TimeSpan lifetime) : IArtifactRetentionPolicy
    {
        public DateTimeOffset? GetExpiresAt(ArtifactKind kind, DateTimeOffset storedAt) =>
            storedAt.Add(lifetime);
    }

    private sealed class RecordingAuditSink : IArtifactAuditSink
    {
        public List<ArtifactAuditRecord> Records { get; } = [];

        public Task RecordAsync(ArtifactAuditRecord record, CancellationToken ct = default)
        {
            Records.Add(record);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingDeletionHook : IArtifactDeletionHook
    {
        public List<ArtifactReference> References { get; } = [];

        public Task OnDeletedAsync(ArtifactReference reference, CancellationToken ct = default)
        {
            References.Add(reference);
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingAuditSink : IArtifactAuditSink
    {
        public Task RecordAsync(ArtifactAuditRecord record, CancellationToken ct = default) =>
            throw new InvalidOperationException("audit sink unavailable");
    }

    private sealed class CancellingAuditSink(CancellationTokenSource cancellation) : IArtifactAuditSink
    {
        public Task RecordAsync(ArtifactAuditRecord record, CancellationToken ct = default)
        {
            cancellation.Cancel();
            throw new OperationCanceledException(cancellation.Token);
        }
    }

    private sealed class ThrowingDeletionHook : IArtifactDeletionHook
    {
        public Task OnDeletedAsync(ArtifactReference reference, CancellationToken ct = default) =>
            throw new InvalidOperationException("deletion hook unavailable");
    }
}
