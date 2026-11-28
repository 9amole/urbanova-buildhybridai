using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace Urbanova.Api.Workflow;

// Uses only the deployed engine's existing registration/login API. Tokens never leave .NET.
// PR-1A: the bridge is quarantined, has no built-in endpoint and never derives engine credentials
// from the JWT signing key.
public sealed class WorkflowEngineClient(IHttpClientFactory clients, IConfiguration config, IMemoryCache cache)
{
    public string BaseUrl
    {
        get
        {
            var configured = config["AiEngine:BaseUrl"];
            if (string.IsNullOrWhiteSpace(configured))
                throw new InvalidOperationException(
                    "AiEngine:BaseUrl is not configured. The legacy workflow bridge is quarantined and has no default endpoint.");
            return configured.TrimEnd('/');
        }
    }

    private HttpClient Client()
    {
        var client = clients.CreateClient("Workflow");
        client.Timeout = TimeSpan.FromMinutes(10);
        return client;
    }

    public Task<HttpResponseMessage> Asset(string asset, CancellationToken ct) =>
        Client().GetAsync($"{BaseUrl}/{asset}", ct);

    public async Task<HttpResponseMessage> Public(string method, string path, byte[] body, string? contentType, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), $"{BaseUrl}/api/v1/{path}");
        if (body.Length > 0)
        {
            request.Content = new ByteArrayContent(body);
            if (contentType is not null) request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        }
        return await Client().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    private async Task<string> Token(Guid userId, bool renew, CancellationToken ct)
    {
        var cacheKey = $"workflow-token:{BaseUrl}:{userId:N}";
        if (!renew && cache.TryGetValue<string>(cacheKey, out var cached)) return cached!;
        var key = config["AiEngine:BridgeKey"];
        if (string.IsNullOrEmpty(key) || Encoding.UTF8.GetByteCount(key) < 32)
            throw new InvalidOperationException(
                "Configure the dedicated AiEngine:BridgeKey with a stable secret of at least 32 bytes. " +
                "Jwt:Key is never used for engine authentication.");
        string Derive(string purpose) => Convert.ToHexString(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes($"urbanova-workflow:{purpose}:{userId:N}"))).ToLowerInvariant();
        var email = $"backend-{Derive("account")}@identity.urbanova.invalid";
        var password = Derive("password");
        var client = Client();
        using var first = await client.PostAsJsonAsync($"{BaseUrl}/api/v1/auth/login", new { email, password }, ct);
        HttpResponseMessage login = first;
        HttpResponseMessage? second = null;
        try
        {
            if (first.StatusCode == HttpStatusCode.Unauthorized)
            {
                using var registration = await client.PostAsJsonAsync($"{BaseUrl}/api/v1/auth/register",
                    new { email, password, name = "Urbanova workspace member" }, ct);
                if (!registration.IsSuccessStatusCode && registration.StatusCode != HttpStatusCode.Conflict)
                    throw new HttpRequestException("The scientific service could not provision a workspace account.");
                second = await client.PostAsJsonAsync($"{BaseUrl}/api/v1/auth/login", new { email, password }, ct);
                login = second;
            }
            if (!login.IsSuccessStatusCode) throw new HttpRequestException("The scientific service could not authenticate the workspace account.");
            using var data = JsonDocument.Parse(await login.Content.ReadAsStringAsync(ct));
            var token = data.RootElement.GetProperty("token").GetString()
                ?? throw new HttpRequestException("The scientific service returned no session token.");
            cache.Set(cacheKey, token, TimeSpan.FromMinutes(30));
            return token;
        }
        finally { second?.Dispose(); }
    }

    public async Task<HttpResponseMessage> Send(Guid userId, string method, string path,
        byte[] body, string? contentType, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await Token(userId, attempt > 0, ct);
            using var request = new HttpRequestMessage(new HttpMethod(method), $"{BaseUrl}/api/v1/{path}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body.Length > 0)
            {
                request.Content = new ByteArrayContent(body);
                if (contentType is not null) request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
            }
            var response = await Client().SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode != HttpStatusCode.Unauthorized || attempt > 0) return response;
            response.Dispose();
        }
    }
}
