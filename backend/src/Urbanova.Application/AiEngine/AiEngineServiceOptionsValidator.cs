using System.Net;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Urbanova.Application.AiEngine;

/// <summary>
/// Fail-fast validation for <see cref="AiEngineServiceOptions"/>. A missing key, a bad URL or an
/// out-of-range timeout must stop startup instead of producing an unusable boundary. When the
/// service is disabled, the address and key are not required: there is no host to reach.
/// <para>
/// Validation messages never echo the service key value. The loopback rule mirrors the upstream
/// AI service policy: HTTP is accepted only for localhost, 127.0.0.1 and ::1 in Development.
/// </para>
/// </summary>
public sealed class AiEngineServiceOptionsValidator(IHostEnvironment hostEnvironment)
    : IValidateOptions<AiEngineServiceOptions>
{
    public const double MinimumProbeTimeoutSeconds = 0.5;
    public const double MaximumProbeTimeoutSeconds = 300d;
    public const long MinimumMaxResponseBytes = 64 * 1024;
    public const long MaximumMaxResponseBytes = 8 * 1024 * 1024;
    public const int MinimumServiceKeyLength = 32;

    // E3 analyse client bounds (safe lower + upper; temporary client safety, not upstream SLA)
    public const double MinimumWorkRequestTimeoutSeconds = 1d;
    public const double MaximumWorkRequestTimeoutSeconds = 900d; // PR-3: just above the engine's 14-minute analyse deadline
    public const double MinimumQuickRequestTimeoutSeconds = 1d;
    public const double MaximumQuickRequestTimeoutSeconds = 300d;
    public const long MinimumAnalyseRequestBytes = 1;
    public const long MaximumAnalyseRequestBytes = 32 * 1024 * 1024;
    public const long MinimumAnalyseResponseBytes = 1;
    public const long MaximumAnalyseResponseBytes = 32 * 1024 * 1024;

    public ValidateOptionsResult Validate(string? name, AiEngineServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!IsFiniteInRange(options.ProbeTimeoutSeconds, MinimumProbeTimeoutSeconds, MaximumProbeTimeoutSeconds))
        {
            failures.Add(
                $"ProbeTimeoutSeconds must be a finite number between {MinimumProbeTimeoutSeconds} and {MaximumProbeTimeoutSeconds} (inclusive).");
        }

        if (options.MaxResponseBytes is < MinimumMaxResponseBytes or > MaximumMaxResponseBytes)
        {
            failures.Add(
                $"MaxResponseBytes must be an integer between {MinimumMaxResponseBytes} and {MaximumMaxResponseBytes} (inclusive).");
        }

        if (!IsFiniteInRange(options.WorkRequestTimeoutSeconds, MinimumWorkRequestTimeoutSeconds, MaximumWorkRequestTimeoutSeconds))
        {
            failures.Add(
                $"WorkRequestTimeoutSeconds must be a finite number between {MinimumWorkRequestTimeoutSeconds} and {MaximumWorkRequestTimeoutSeconds} (inclusive); not an upstream SLA.");
        }

        if (!IsFiniteInRange(options.QuickRequestTimeoutSeconds, MinimumQuickRequestTimeoutSeconds, MaximumQuickRequestTimeoutSeconds))
        {
            failures.Add(
                $"QuickRequestTimeoutSeconds must be a finite number between {MinimumQuickRequestTimeoutSeconds} and {MaximumQuickRequestTimeoutSeconds} (inclusive).");
        }

        if (options.MaxAnalyseRequestBytes is < MinimumAnalyseRequestBytes or > MaximumAnalyseRequestBytes)
        {
            failures.Add(
                $"MaxAnalyseRequestBytes must be an integer between {MinimumAnalyseRequestBytes} and {MaximumAnalyseRequestBytes} (inclusive).");
        }

        if (options.MaxAnalyseResponseBytes is < MinimumAnalyseResponseBytes or > MaximumAnalyseResponseBytes)
        {
            failures.Add(
                $"MaxAnalyseResponseBytes must be an integer between {MinimumAnalyseResponseBytes} and {MaximumAnalyseResponseBytes} (inclusive).");
        }

        if (!options.Enabled)
        {
            return failures.Count == 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(failures);
        }

        if (string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            failures.Add(
                "AiEngineService:BaseUrl is required when AiEngineService:Enabled is true; there is no default external endpoint.");
        }
        else
        {
            failures.AddRange(ValidateBaseUrl(options.BaseUrl, hostEnvironment.EnvironmentName));
        }

        if (string.IsNullOrWhiteSpace(options.ServiceKey))
        {
            failures.Add(
                "AiEngineService:ServiceKey is required when AiEngineService:Enabled is true. There is no fallback to Jwt:Key or the legacy AiEngine:BridgeKey.");
        }
        else if (options.ServiceKey.Length < MinimumServiceKeyLength)
        {
            failures.Add(
                $"AiEngineService:ServiceKey must be at least {MinimumServiceKeyLength} characters when AiEngineService:Enabled is true " +
                "(the upstream AI service enforces a 32-character minimum). The key value is not echoed in validation messages.");
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static List<string> ValidateBaseUrl(string baseUrl, string environmentName)
    {
        var failures = new List<string>();

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add("AiEngineService:BaseUrl must be an absolute http(s) URL.");
            return failures;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            failures.Add("AiEngineService:BaseUrl must not contain credentials; use the dedicated service key instead.");
        }

        if (!string.IsNullOrEmpty(uri.Query))
        {
            failures.Add("AiEngineService:BaseUrl must not contain a query.");
        }

        if (!string.IsNullOrEmpty(uri.Fragment))
        {
            failures.Add("AiEngineService:BaseUrl must not contain a fragment.");
        }

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            var isDevelopment = string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase);
            if (!isDevelopment || !IsLoopbackHost(uri))
            {
                failures.Add(
                    "AiEngineService:BaseUrl must use HTTPS outside Development. In Development, HTTP is accepted only " +
                    "for the loopback hosts localhost, 127.0.0.1 and ::1.");
            }
        }

        return failures;
    }

    private static bool IsLoopbackHost(Uri uri)
    {
        var host = uri.Host;
        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address);
    }

    private static bool IsFiniteInRange(double value, double minimum, double maximum)
        => double.IsFinite(value) && value >= minimum && value <= maximum;
}
