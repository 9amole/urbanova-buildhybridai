using System.Buffers;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Urbanova.Api.Analysis;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.UnitTests;

/// <summary>
/// Bounded body reader tests: declared-length fast path, exact-limit acceptance, one-byte-past
/// detection for unknown lengths, the framework's 413 conversion, other failure propagation,
/// pooled-buffer lifetime, deterministic rent/return pairing on cancellation and idempotent
/// disposal.
/// </summary>
public sealed class AnalysisRequestBodyReaderTests
{
    private const int Limit = PipelineRequestLimits.MaxRequestBodyBytes;

    private static DefaultHttpContext RequestWith(Stream body, long? declaredLength)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = body;
        context.Request.ContentLength = declaredLength;
        return context;
    }

    [Fact]
    public async Task EmptyBody_ReadsEmptyPayload()
    {
        var context = RequestWith(new MemoryStream(), declaredLength: 0);

        using var result = await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        result.IsTooLarge.Should().BeFalse();
        result.IsDisposed.Should().BeFalse();
        result.Utf8Json.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public async Task SmallBody_ReturnsExactBytes()
    {
        var bytes = Encoding.UTF8.GetBytes("""{"site_geojson":{}}""");
        var context = RequestWith(new MemoryStream(bytes), bytes.Length);

        using var result = await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        result.IsTooLarge.Should().BeFalse();
        result.Utf8Json.ToArray().Should().Equal(bytes);
    }

    [Fact]
    public async Task BodyWithoutDeclaredLength_ReturnsExactBytes()
    {
        var bytes = Encoding.UTF8.GetBytes("{}");
        var context = RequestWith(new MemoryStream(bytes), declaredLength: null);

        using var result = await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        result.IsTooLarge.Should().BeFalse();
        result.Utf8Json.ToArray().Should().Equal(bytes);
    }

    [Fact]
    public async Task BodyExactlyAtLimit_IsAccepted()
    {
        var bytes = new byte[Limit];
        var context = RequestWith(new MemoryStream(bytes), Limit);

        using var result = await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        result.IsTooLarge.Should().BeFalse();
        result.Utf8Json.Length.Should().Be(Limit);
    }

    [Fact]
    public async Task DeclaredLengthAboveLimit_IsTooLarge_WithoutReadingTheStream()
    {
        var context = RequestWith(new ReadForbiddenStream(), declaredLength: Limit + 1);

        using var result = await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        result.IsTooLarge.Should().BeTrue();
        var act = () => result.Utf8Json.ToArray();
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task UnknownLengthBodyOneBytePastLimit_IsTooLarge()
    {
        var context = RequestWith(new MemoryStream(new byte[Limit + 1]), declaredLength: null);

        using var result = await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        result.IsTooLarge.Should().BeTrue();
    }

    [Fact]
    public async Task Framework413Rejection_IsConvertedToTooLarge()
    {
        var context = RequestWith(
            new StatusThrowingStream(StatusCodes.Status413PayloadTooLarge),
            declaredLength: null);

        using var result = await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        result.IsTooLarge.Should().BeTrue();
    }

    [Fact]
    public async Task FrameworkNon413Rejection_Propagates()
    {
        var context = RequestWith(
            new StatusThrowingStream(StatusCodes.Status400BadRequest),
            declaredLength: null);

        var act = async () => await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        await act.Should().ThrowAsync<BadHttpRequestException>()
            .Where(ex => ex.StatusCode == StatusCodes.Status400BadRequest);
    }

    [Fact]
    public async Task GenericReadFailure_Propagates()
    {
        var context = RequestWith(new FailingStream(new IOException("connection reset")), declaredLength: null);

        var act = async () => await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        await act.Should().ThrowAsync<IOException>();
    }

    [Fact]
    public async Task Dispose_IsIdempotent_AndRejectsFurtherUse()
    {
        var context = RequestWith(new MemoryStream(Encoding.UTF8.GetBytes("{}")), declaredLength: 2);
        var result = await AnalysisRequestBodyReader.ReadAsync(context.Request, CancellationToken.None);

        result.IsDisposed.Should().BeFalse();
        result.Dispose();
        result.IsDisposed.Should().BeTrue();
        result.Dispose();

        var act = () => result.Utf8Json.ToArray();
        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public async Task ReadAsync_NullRequest_Throws()
    {
        var act = async () => await AnalysisRequestBodyReader.ReadAsync(null!, CancellationToken.None);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task CanceledRead_PropagatesOperationCanceled_AndReturnsTheRentedBufferExactlyOnce()
    {
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        var context = RequestWith(new CancelingStream(), declaredLength: null);
        context.RequestAborted = canceled.Token;
        var pool = new TrackingArrayPool();

        // The cancellation surfaces to the caller as a canceled operation (awaiting the canceled
        // task materializes the OperationCanceledException). It is never converted into a
        // TooLarge result, an invalid-body result or a success result: no read result is
        // returned at all, so the body can never be exposed after cancellation.
        var act = () => AnalysisRequestBodyReader.ReadAsync(context.Request, canceled.Token, pool);
        await act.Should().ThrowAsync<OperationCanceledException>();

        // Deterministic buffer-return proof: the reader rented exactly one buffer from the
        // injected pool and returned that same array exactly once before rethrowing. No
        // process-global allocation measurement, forced collection or timing assumption is
        // involved.
        pool.RentCount.Should().Be(1);
        pool.ReturnCount.Should().Be(1);
        pool.Returned.Single().Should().BeSameAs(pool.Rented.Single());
    }

    /// <summary>
    /// Deterministic <see cref="ArrayPool{T}"/> stand-in: records every rent and return so tests
    /// can assert exact pairing (one rent, one return, same array) without process-global
    /// allocation, forced collections or timing assumptions.
    /// </summary>
    private sealed class TrackingArrayPool : ArrayPool<byte>
    {
        private readonly List<byte[]> _rented = [];
        private readonly List<byte[]> _returned = [];

        public int RentCount => _rented.Count;

        public int ReturnCount => _returned.Count;

        public IReadOnlyList<byte[]> Rented => _rented;

        public IReadOnlyList<byte[]> Returned => _returned;

        public override byte[] Rent(int minimumLength)
        {
            var array = new byte[minimumLength];
            _rented.Add(array);
            return array;
        }

        public override void Return(byte[] array, bool clearArray = false) => _returned.Add(array);
    }

    /// <summary>Any read attempt fails the test: proves the declared-length fast path short-circuits.</summary>
    private sealed class ReadForbiddenStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new InvalidOperationException("The body must not be read.");
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("The body must not be read.");
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Simulates the framework's request-size rejection during a body read.</summary>
    private sealed class StatusThrowingStream(int statusCode) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
            => throw new BadHttpRequestException("Rejected by the server.", statusCode);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => throw new BadHttpRequestException("Rejected by the server.", statusCode);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Simulates a transport failure unrelated to the size limit.</summary>
    private sealed class FailingStream(Exception exception) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw exception;
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => throw exception;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Simulates the transport aborting the body read when the request is canceled.</summary>
    private sealed class CancelingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count)
            => throw new OperationCanceledException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => ValueTask.FromException<int>(new OperationCanceledException(cancellationToken));
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
