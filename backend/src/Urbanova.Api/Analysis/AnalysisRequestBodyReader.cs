using System.Buffers;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.Api.Analysis;

/// <summary>
/// Bounded, pooled request-body read result. Owns one rented pooled buffer (rented from
/// <see cref="ArrayPool{T}.Shared"/> by production callers) until <see cref="Dispose"/>, which
/// returns it to the same pool it was rented from; the payload is exposed as a memory slice over
/// that buffer (no second copy). Disposing is idempotent; using <see cref="Utf8Json"/> after
/// disposal throws. A too-large outcome carries no payload and is safe to ignore/dispose.
/// </summary>
public sealed class AnalysisRequestBodyReadResult : IDisposable
{
    private byte[]? _pooledBuffer;
    private readonly ArrayPool<byte>? _pool;
    private readonly int _length;

    private AnalysisRequestBodyReadResult(byte[]? pooledBuffer, ArrayPool<byte>? pool, int length, bool isTooLarge)
    {
        _pooledBuffer = pooledBuffer;
        _pool = pool;
        _length = length;
        IsTooLarge = isTooLarge;
    }

    /// <summary>The declared/actual body exceeded the operational limit; no payload is available.</summary>
    public bool IsTooLarge { get; }

    /// <summary><c>true</c> once the rented buffer has been returned to the pool.</summary>
    public bool IsDisposed => _pooledBuffer is null;

    /// <summary>
    /// The received UTF-8 bytes (empty for an empty body). Throws when the body was too large or
    /// after disposal: the returned memory is only valid during the result's lifetime.
    /// </summary>
    public ReadOnlyMemory<byte> Utf8Json
    {
        get
        {
            if (IsTooLarge)
            {
                throw new InvalidOperationException("The request body exceeded the operational limit; no payload is available.");
            }

            var buffer = _pooledBuffer
                ?? throw new ObjectDisposedException(nameof(AnalysisRequestBodyReadResult));

            return buffer.AsMemory(0, _length);
        }
    }

    /// <summary>Returns the rented buffer (if any) to the pool it was rented from; idempotent.</summary>
    public void Dispose()
    {
        var buffer = _pooledBuffer;
        _pooledBuffer = null;

        if (buffer is not null)
        {
            _pool!.Return(buffer);
        }
    }

    internal static AnalysisRequestBodyReadResult FromPooledBuffer(
        byte[] pooledBuffer,
        int length,
        ArrayPool<byte> pool)
        => new(pooledBuffer, pool, length, isTooLarge: false);

    internal static AnalysisRequestBodyReadResult TooLarge()
        => new(pooledBuffer: null, pool: null, length: 0, isTooLarge: true);
}

/// <summary>
/// Reads the scientific analysis request body with a hard 4 MiB UTF-8 cap and no unbounded
/// buffering. This reader is the public error authority for body size: it short-circuits on a
/// declared <c>Content-Length</c> above the limit, reads at most one byte past the limit, and
/// converts only the framework's 413 rejection (RequestSizeLimit / Kestrel) into the
/// <see cref="AnalysisRequestBodyReadResult.IsTooLarge"/> outcome. Any other failure propagates so
/// the API returns an internal error instead of misreporting a malformed request.
/// </summary>
public static class AnalysisRequestBodyReader
{
    /// <summary>
    /// Reads the request body up to <see cref="PipelineRequestLimits.MaxRequestBodyBytes"/>
    /// (inclusive). The caller owns the returned result and must dispose it.
    /// </summary>
    public static Task<AnalysisRequestBodyReadResult> ReadAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
        => ReadAsync(request, cancellationToken, ArrayPool<byte>.Shared);

    /// <summary>
    /// Pool-injectable overload (internal test seam only): production callers always reach this
    /// method through the public overload above with <see cref="ArrayPool{T}.Shared"/>, so runtime
    /// behavior is identical. Tests pass a deterministic tracking pool to observe rent/return
    /// pairing directly, with no process-global allocation or timing inference.
    /// </summary>
    internal static async Task<AnalysisRequestBodyReadResult> ReadAsync(
        HttpRequest request,
        CancellationToken cancellationToken,
        ArrayPool<byte> pool)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(pool);

        const int Limit = PipelineRequestLimits.MaxRequestBodyBytes;

        // Fast path: a declared length above the limit needs no read at all.
        if (request.ContentLength is long declaredLength && declaredLength > Limit)
        {
            return AnalysisRequestBodyReadResult.TooLarge();
        }

        var buffer = pool.Rent(Limit + 1);
        var total = 0;

        try
        {
            // Read up to one byte past the limit so "still more data" is observable without ever
            // materializing an unbounded body.
            while (total <= Limit)
            {
                var read = await request.Body.ReadAsync(
                    buffer.AsMemory(total, Limit + 1 - total),
                    cancellationToken);

                if (read == 0)
                {
                    break;
                }

                total += read;
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            // RequestSizeLimit / Kestrel rejected the body as too large (unknown-length or
            // chunked bodies). Only this documented 413 rejection is converted; a 400 or any
            // other failure stays an internal-facing error.
            pool.Return(buffer);
            return AnalysisRequestBodyReadResult.TooLarge();
        }
        catch
        {
            pool.Return(buffer);
            throw;
        }

        if (total > Limit)
        {
            pool.Return(buffer);
            return AnalysisRequestBodyReadResult.TooLarge();
        }

        return AnalysisRequestBodyReadResult.FromPooledBuffer(buffer, total, pool);
    }
}
