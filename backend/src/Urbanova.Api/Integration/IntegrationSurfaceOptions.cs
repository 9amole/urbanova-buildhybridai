using System.Text;
using Microsoft.Extensions.Options;

namespace Urbanova.Api.Integration;

/// <summary>
/// PR-1A quarantine switches. Every surface defaults to <c>false</c>: a missing setting is a
/// disabled surface, never an enabled one. Enabling a surface is a separate, reviewed decision
/// that must satisfy <see cref="IntegrationSurfaceOptionsValidator"/> at startup.
/// </summary>
public sealed class IntegrationSurfaceOptions
{
    public const string SectionName = "Integration:Surfaces";

    /// <summary>Raw pass-through proxy to the deployed AI engine (<c>api/ai</c>).</summary>
    public bool RawAiProxy { get; set; }

    /// <summary>Anonymous Detective proxy (<c>api/detective</c>).</summary>
    public bool Detective { get; set; }

    /// <summary>Legacy workflow bridge: <c>workflow-public</c>, <c>workflow-ui</c> and the generic proxy.</summary>
    public bool LegacyWorkflowBridge { get; set; }
}

/// <summary>
/// Fail-closed configuration contract for the quarantined surfaces. Enabling a surface without
/// its dedicated transport settings stops the host at startup instead of silently falling back
/// to the JWT signing key or a built-in endpoint.
/// </summary>
public sealed class IntegrationSurfaceOptionsValidator(IConfiguration configuration)
    : IValidateOptions<IntegrationSurfaceOptions>
{
    public const int MinimumBridgeKeyBytes = 32;

    public ValidateOptionsResult Validate(string? name, IntegrationSurfaceOptions options)
    {
        var failures = new List<string>();

        if (options.LegacyWorkflowBridge)
        {
            var bridgeKey = configuration["AiEngine:BridgeKey"];
            if (string.IsNullOrWhiteSpace(bridgeKey)
                || Encoding.UTF8.GetByteCount(bridgeKey) < MinimumBridgeKeyBytes)
            {
                failures.Add(
                    "AiEngine:BridgeKey must be a dedicated service credential of at least 32 UTF-8 bytes " +
                    "when Integration:Surfaces:LegacyWorkflowBridge is enabled. " +
                    "Jwt:Key is never used as a fallback.");
            }
        }

        if (options.RawAiProxy || options.Detective)
        {
            var baseUrl = configuration["AiEngine:BaseUrl"];
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                failures.Add(
                    "AiEngine:BaseUrl must be an explicit absolute http(s) URL when " +
                    "Integration:Surfaces:RawAiProxy or Integration:Surfaces:Detective is enabled. " +
                    "There is no built-in default endpoint.");
            }
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
