using System.Security.Cryptography;

namespace Urbanova.Application.Storage;

/// <summary>
/// Read-through wrapper that enforces the measured size limit and computes SHA-256 while the
/// provider consumes the stream. The caller's stream remains open (storage never disposes content
/// it does not own). Exceeding the limit aborts the write with a stable storage error.
/// </summary>
internal sealed class SizeLimitedHashingStream : Stream
{
    private readonly Stream _inner;
    private readonly long _maxBytes;
    private readonly bool _leaveOpen;
    private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

    private long _bytesRead;
    private string? _sha256Hex;
    private bool _disposed;

    public SizeLimitedHashingStream(Stream inner, long maxBytes, bool leaveOpen = true)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        if (maxBytes <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));
        _maxBytes = maxBytes;
        _leaveOpen = leaveOpen;
    }

    public long BytesRead => _bytesRead;

    /// <summary>True once a read has returned zero, i.e. the provider consumed the content to the end.</summary>
    public bool IsComplete { get; private set; }

    /// <summary>Finalizes the hash; only meaningful after the provider has read to end of stream.</summary>
    public string Sha256Hex =>
        _sha256Hex ??= Convert.ToHexString(_hash.GetHashAndReset()).ToLowerInvariant();

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = _inner.Read(buffer, offset, count);
        if (read > 0)
            Accumulate(buffer.AsSpan(offset, read));
        else
            IsComplete = true;
        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        var read = _inner.Read(buffer);
        if (read > 0)
            Accumulate(buffer[..read]);
        else
            IsComplete = true;
        return read;
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        var read = await _inner.ReadAsync(buffer, cancellationToken);
        if (read > 0)
            Accumulate(buffer.Span[..read]);
        else
            IsComplete = true;
        return read;
    }

    public override void Flush() => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (_disposed)
            return;

        _disposed = true;
        if (disposing)
        {
            _hash.Dispose();
            if (!_leaveOpen)
                _inner.Dispose();
        }

        base.Dispose(disposing);
    }

    private void Accumulate(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length > _maxBytes - _bytesRead)
            throw ArtifactStorageException.TooLarge(_maxBytes);

        _hash.AppendData(buffer);
        _bytesRead += buffer.Length;
    }
}
