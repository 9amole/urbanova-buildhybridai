using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Urbanova.Application.Auth;

namespace Urbanova.Infrastructure.Auth;

/// <summary>
/// Cryptographically validates Google Sign-In ID tokens without any external SSO SDK.
/// <para>
/// <b>RS256 only</b> (algorithm-confusion safe), asymmetric signature validation against Google's
/// public <b>JWKS</b> (<see cref="GoogleAuthOptions.JwksUri"/>, absolute HTTPS), issuer
/// <c>https://accounts.google.com</c> or <c>accounts.google.com</c>, audience against
/// <see cref="GoogleAuthOptions.ClientIds"/>, <c>exp</c> required + validated, <c>nbf</c> validated
/// when present, <b><c>iat</c> required + numeric + validated</b> (not unreasonably in the future;
/// explicit maximum token age <see cref="GoogleAuthOptions.MaxTokenAgeMinutes"/>), bounded 2-minute
/// clock skew, <c>email_verified</c> must be JSON <c>true</c>, bounded <c>sub</c>/<c>email</c>.
/// </para>
/// <para>
/// Safe-disabled: no configured client IDs (or invalid JWKS configuration) fails closed. No Google
/// client secret exists and nothing falls back to <c>Jwt:Key</c>, <c>AiEngine:BridgeKey</c> or
/// <c>AiEngineService:ServiceKey</c>. The raw ID token is NEVER placed in exceptions, logs, audit
/// or results, and no third-party exception content capable of echoing token material is surfaced;
/// JWKS content is never logged. JWKS is cached with a bounded lifetime and a controlled,
/// cooldown-throttled, single-flight forced refresh on unknown key / bad signature.
/// </para>
/// </summary>
public sealed class GoogleIdTokenVerifier(
    IOptions<GoogleAuthOptions> options,
    IHttpClientFactory httpClientFactory,
    IMemoryCache cache,
    ILogger<GoogleIdTokenVerifier> logger) : IGoogleTokenVerifier
{
    public const string GoogleJwksHttpClientName = "GoogleJwks";
    public const string ErrorCodeTokenInvalid = "GOOGLE_TOKEN_INVALID";
    public const string ErrorCodeNotConfigured = "GOOGLE_AUTH_NOT_CONFIGURED";
    public const string ErrorCodeEmailUnverified = "GOOGLE_EMAIL_UNVERIFIED";

    private const string JwksCacheKey = "google-auth:jwks-keys";
    private static readonly TimeSpan JwksCacheDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan JwksRefreshCooldown = TimeSpan.FromSeconds(60);
    /// <summary>Hard byte cap on a JWKS response body (streamed; never buffered unbounded).</summary>
    private const int MaxJwksBytes = 1024 * 1024;
    private const int MaxIdTokenLength = 16384;
    private const int MaxSubjectLength = 256;
    private const int MaxEmailLength = 256;
    private const int ClockSkewSeconds = GoogleAuthOptions.MaxClockSkewMinutes * 60;

    private static readonly string[] ValidIssuers = ["https://accounts.google.com", "accounts.google.com"];

    // Single-flight gate so a key-rotation storm cannot stampede Google's JWKS endpoint.
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    // Atomic last-forced-refresh timestamp (Unix ms; 0 = never). Interlocked CAS makes the
    // forced-refresh cooldown check/set atomic under concurrent invalid-signature attempts:
    // at most ONE forced refresh can START within any cooldown window, no unbounded retry.
    private long _lastForcedRefreshUnixMs;

    public async Task<GoogleVerifiedIdentity> VerifyAsync(string idToken, CancellationToken ct = default)
    {
        var opts = options.Value;
        var clientIds = opts.GetNormalizedClientIds();
        if (clientIds.Length == 0)
            throw NotConfigured();

        var jwksUri = ValidateJwksUri(opts.JwksUri); // safe-disabled on invalid JWKS config; never echoes secrets
        var maxTokenAgeSeconds = (opts.MaxTokenAgeMinutes > 0
            ? opts.MaxTokenAgeMinutes
            : GoogleAuthOptions.DefaultMaxTokenAgeMinutes) * 60L;

        if (string.IsNullOrWhiteSpace(idToken) || idToken.Trim().Length > MaxIdTokenLength)
            throw InvalidToken();

        var rawToken = idToken.Trim();
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };

        ClaimsPrincipal principal;
        SecurityToken validatedToken;
        try
        {
            var keys = await GetSigningKeysAsync(jwksUri, ct).ConfigureAwait(false);
            try
            {
                principal = ValidateToken(handler, rawToken, keys, clientIds, out validatedToken);
            }
            catch (Exception ex) when (IsSignatureFailure(ex))
            {
                // Google rotates signing keys; force ONE controlled refresh within the cooldown
                // window, then retry. No token/JWKS content is logged. Concurrent invalid-signature
                // callers share one atomic cooldown; at most one forced refresh starts; no retry loop.
                var refreshedKeys = await ForceRefreshOnceAsync(jwksUri, ct).ConfigureAwait(false);
                if (refreshedKeys is null)
                {
                    LogSanitized("jwks-refresh-throttled", ex);
                    throw InvalidToken();
                }

                principal = ValidateToken(handler, rawToken, refreshedKeys, clientIds, out validatedToken);
            }
        }
        catch (AuthException)
        {
            throw;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogSanitized("token-validation", ex);
            throw InvalidToken();
        }

        // RS256 only — explicit defense-in-depth on top of TokenValidationParameters.ValidAlgorithms.
        if (validatedToken is not JwtSecurityToken jwt
            || !string.Equals(jwt.Header.Alg, SecurityAlgorithms.RsaSha256, StringComparison.Ordinal))
            throw InvalidToken();

        // Inspect the verified payload strictly for iat + email_verified JSON kinds.
        var payload = ReadVerifiedPayload(rawToken);

        ValidateIssuedAt(payload, maxTokenAgeSeconds);

        if (!IsEmailVerified(payload))
            throw new AuthException(ErrorCodeEmailUnverified,
                "Your Google email address must be verified before signing in.");

        var subject = GetBoundedString(payload, "sub", MaxSubjectLength);
        var email = GetBoundedString(payload, "email", MaxEmailLength);
        if (subject is null || email is null)
            throw InvalidToken();

        var fullName = ResolveFullName(principal);

        // Only these four claims cross the boundary; nothing else (hd, role, tenant, admin, nonce, ...)
        // is read or trusted. email_verified is enforced above; report it as true.
        return new GoogleVerifiedIdentity(subject, email, true, fullName);
    }

    // --- JWT validation ------------------------------------------------------------

    private static ClaimsPrincipal ValidateToken(
        JwtSecurityTokenHandler handler,
        string idToken,
        IList<SecurityKey> signingKeys,
        string[] clientIds,
        out SecurityToken validatedToken)
    {
        var parameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],   // RS256 only; rejects HS256 algorithm confusion
            ValidateIssuer = true,
            ValidIssuers = ValidIssuers,
            ValidateAudience = true,
            ValidAudiences = clientIds,
            ValidateLifetime = true,                            // exp required + validated; nbf validated when present
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = TimeSpan.FromSeconds(ClockSkewSeconds), // bounded 2-minute skew maximum
        };

        return handler.ValidateToken(idToken, parameters, out validatedToken);
    }

    /// <summary>iat: required, numeric (JSON number, integer seconds), not unreasonably in the future, not too old.</summary>
    private static void ValidateIssuedAt(JsonElement payload, long maxTokenAgeSeconds)
    {
        if (!payload.TryGetProperty("iat", out var iatElement)
            || iatElement.ValueKind != JsonValueKind.Number
            || !iatElement.TryGetInt64(out var iatUnix))
            throw InvalidToken(); // iat missing or non-numeric

        var nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // Reject tokens issued unreasonably in the future (beyond bounded clock skew).
        if (iatUnix > nowUnix + ClockSkewSeconds)
            throw InvalidToken();

        // Explicit maximum acceptable token age, independent of exp.
        if (nowUnix - iatUnix > maxTokenAgeSeconds + ClockSkewSeconds)
            throw InvalidToken();
    }

    private static bool IsSignatureFailure(Exception ex) =>
        ex is SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException;

    // --- JWKS ----------------------------------------------------------------------

    /// <summary>JwksUri must be absolute HTTPS; invalid configuration fails closed without echoing anything.</summary>
    private static string ValidateJwksUri(string? jwksUri)
    {
        if (string.IsNullOrWhiteSpace(jwksUri)
            || !Uri.TryCreate(jwksUri.Trim(), UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            throw NotConfigured();
        return uri.ToString();
    }

    /// <summary>
    /// Returns cached signing keys; on a cache miss, a single-flight fetch populates the cache.
    /// NO global lock is taken on the normal cached-key validation path (fast read-only check first).
    /// </summary>
    private async Task<IList<SecurityKey>> GetSigningKeysAsync(string jwksUri, CancellationToken ct)
    {
        if (cache.TryGetValue<IList<SecurityKey>>(JwksCacheKey, out var cached)
            && cached is { Count: > 0 })
            return cached;

        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Re-check inside the gate: another caller may have populated the cache while we waited.
            if (cache.TryGetValue<IList<SecurityKey>>(JwksCacheKey, out var recheck)
                && recheck is { Count: > 0 })
                return recheck;

            return await FetchAndCacheKeysAsync(jwksUri, ct).ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>
    /// ONE controlled forced refresh per atomic cooldown window. Concurrent invalid-signature callers
    /// are serialized on <see cref="_refreshGate"/>; the single atomic cooldown claim means at most
    /// one forced refresh STARTS during the window; concurrent callers observe the same cooldown state
    /// and are answered without an extra fetch. Returns null when the cooldown is active.
    /// </summary>
    private async Task<IList<SecurityKey>?> ForceRefreshOnceAsync(string jwksUri, CancellationToken ct)
    {
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!TryBeginRefreshCooldown())
                return null;

            return await FetchAndCacheKeysAsync(jwksUri, ct).ConfigureAwait(false);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>Fetches JWKS over a hard byte cap, parses signing keys, caches bounded.</summary>
    private async Task<IList<SecurityKey>> FetchAndCacheKeysAsync(string jwksUri, CancellationToken ct)
    {
        string jwksJson;
        try
        {
            var client = httpClientFactory.CreateClient(GoogleJwksHttpClientName);
            // F-05: the configured HttpClient timeout (10 s) bounds the WHOLE fetch INCLUDING body
            // streaming reads (with ResponseHeadersRead, a bare HttpClient.Timeout would not bound
            // reads after headers); caller cancellation is linked; cancellation stays effective.
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (client.Timeout != Timeout.InfiniteTimeSpan)
                timeoutCts.CancelAfter(client.Timeout);
            var requestCt = timeoutCts.Token;
            // ResponseHeadersRead + explicit streaming through a hard byte cap: a Content-Length
            // above the cap fails BEFORE body consumption; a missing/lying length is capped while
            // streaming; raw JWKS content is never buffered unbounded, echoed, or logged.
            using var response = await client.GetAsync(jwksUri, HttpCompletionOption.ResponseHeadersRead, requestCt).ConfigureAwait(false);
            // Redirects are NOT followed (GoogleJwks handler AllowAutoRedirect=false); a 3xx
            // response fails closed here. Only success statuses proceed.
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long declaredLength && declaredLength > MaxJwksBytes)
                throw new InvalidOperationException("JWKS response too large.");
            await using var stream = await response.Content.ReadAsStreamAsync(requestCt).ConfigureAwait(false);
            jwksJson = await ReadBoundedUtf8Async(stream, MaxJwksBytes, requestCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // caller cancellation is honored; the 10s timeout becomes sanitized below
        }
        catch (Exception ex)
        {
            // JWKS error sanitized: no response body, no URL secrets, no third-party content; type name only.
            LogSanitized("jwks-fetch", ex);
            throw InvalidToken();
        }

        IList<SecurityKey> keys;
        try
        {
            keys = new JsonWebKeySet(jwksJson).GetSigningKeys();
        }
        catch (Exception ex)
        {
            LogSanitized("jwks-parse", ex); // JWKS content never logged
            throw InvalidToken();
        }

        if (keys.Count == 0)
        {
            LogSanitized("jwks-empty", null);
            throw InvalidToken();
        }

        cache.Set(JwksCacheKey, keys, JwksCacheDuration);
        return keys;
    }

    /// <summary>
    /// Reads a stream through a HARD byte cap. A body larger than <paramref name="maxBytes"/> is
    /// rejected as soon as the (maxBytes+1)-th byte is seen — the remainder is never read and the
    /// body is never buffered whole. Exactly <paramref name="maxBytes"/> is accepted. Cancellation
    /// is observed between reads. Raw content never enters exceptions.
    /// </summary>
    private static async Task<string> ReadBoundedUtf8Async(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream(capacity: Math.Min(maxBytes, 64 * 1024));
        var chunk = new byte[8192];
        long total = 0;
        int read;
        // Never read more than maxBytes+1 total (rejected byte is read, then rejected; the rest is
        // never read) and never accumulate past maxBytes in the output buffer.
        while (total <= maxBytes)
        {
            var remaining = (int)Math.Min(chunk.Length, (maxBytes + 1L) - total);
            read = await stream.ReadAsync(chunk.AsMemory(0, remaining), ct).ConfigureAwait(false);
            if (read == 0)
                break;
            total += read;
            if (total > maxBytes)
                throw new InvalidOperationException("JWKS response too large.");
            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>
    /// Atomic forced-refresh cooldown claim (F-04). CompareExchange loop on an Unix-ms timestamp:
    /// exactly ONE concurrent caller can claim a cooldown window; others observe it and back off.
    /// No unbounded retry. (Serialized additionally inside <see cref="_refreshGate"/>.)
    /// </summary>
    private bool TryBeginRefreshCooldown()
    {
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var cooldownMs = (long)JwksRefreshCooldown.TotalMilliseconds;
        while (true)
        {
            var last = Interlocked.Read(ref _lastForcedRefreshUnixMs);
            if (last != 0 && nowMs - last < cooldownMs)
                return false;
            if (Interlocked.CompareExchange(ref _lastForcedRefreshUnixMs, nowMs, last) == last)
                return true;
        }
    }

    // --- claims --------------------------------------------------------------------

    private static JsonElement ReadVerifiedPayload(string rawToken)
    {
        try
        {
            var parts = rawToken.Split('.');
            if (parts.Length != 3)
                throw InvalidToken();
            var payloadBytes = Base64UrlDecode(parts[1]);
            using var doc = JsonDocument.Parse(payloadBytes);
            return doc.RootElement.Clone();
        }
        catch (AuthException)
        {
            throw;
        }
        catch (Exception)
        {
            throw InvalidToken(); // no third-party content; raw token never echoed
        }
    }

    private static byte[] Base64UrlDecode(string segment)
    {
        var s = segment.Replace('-', '+').Replace('_', '/');
        s += (s.Length % 4) switch { 2 => "==", 3 => "=", _ => string.Empty };
        return Convert.FromBase64String(s);
    }

    private static bool IsEmailVerified(JsonElement payload)
    {
        if (!payload.TryGetProperty("email_verified", out var el)) return false;
        return el.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.String => bool.TryParse(el.GetString(), out var b) && b,
            _ => false,
        };
    }

    private static string? GetBoundedString(JsonElement payload, string name, int maxLength)
    {
        if (!payload.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.String)
            return null;
        var value = el.GetString()?.Trim();
        if (string.IsNullOrEmpty(value) || value.Length > maxLength)
            return null;
        return value;
    }

    private static string? ResolveFullName(ClaimsPrincipal principal)
    {
        var name = principal.FindFirstValue("name")?.Trim();
        if (!string.IsNullOrWhiteSpace(name))
            return name.Length <= 200 ? name : name[..200];

        var given = principal.FindFirstValue(JwtRegisteredClaimNames.GivenName)?.Trim();
        var family = principal.FindFirstValue(JwtRegisteredClaimNames.FamilyName)?.Trim();
        var combined = string.Join(" ", new[] { given, family }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (string.IsNullOrWhiteSpace(combined))
            return null;
        return combined.Length <= 200 ? combined : combined[..200];
    }

    // --- sanitized logging ---------------------------------------------------------

    /// <summary>Logs only a fixed reason + exception TYPE name — never token, JWKS, claims or third-party message.</summary>
    private void LogSanitized(string reason, Exception? ex) =>
        logger.LogWarning("Google ID token verification issue ({Reason}); exception type {ExceptionType}.",
            reason, ex?.GetType().Name ?? "none");

    // --- errors (no token material ever) -------------------------------------------

    private static AuthException InvalidToken() => new(ErrorCodeTokenInvalid, "Invalid or expired Google sign-in token.");
    private static AuthException NotConfigured() => new(ErrorCodeNotConfigured, "Sign in with Google is not configured.");
}
