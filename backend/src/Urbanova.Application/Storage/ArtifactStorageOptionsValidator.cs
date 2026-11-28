using Microsoft.Extensions.Options;

namespace Urbanova.Application.Storage;

/// <summary>
/// Fail-fast validation for <see cref="ArtifactStorageOptions"/>. A bad size limit, an allow-all
/// content policy or an unimplemented provider must stop startup instead of producing a runtime
/// surprise on the first artifact write.
/// </summary>
public sealed class ArtifactStorageOptionsValidator : IValidateOptions<ArtifactStorageOptions>
{
    public const long MinimumMaxObjectBytes = 1;
    public const long MaximumMaxObjectBytes = 5_368_709_120; // 5 GiB

    public ValidateOptionsResult Validate(string? name, ArtifactStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();

        if (!Enum.IsDefined(options.Provider))
            failures.Add("Provider must be exactly Local or S3.");

        if (string.IsNullOrWhiteSpace(options.LocalRootPath))
            failures.Add("LocalRootPath is required.");
        else if (options.LocalRootPath.Length > 1024)
            failures.Add("LocalRootPath must be 1024 characters or fewer.");
        else if (options.LocalRootPath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            failures.Add("LocalRootPath contains invalid path characters.");

        if (options.MaxObjectBytes is < MinimumMaxObjectBytes or > MaximumMaxObjectBytes)
        {
            failures.Add(
                $"MaxObjectBytes must be between {MinimumMaxObjectBytes} and {MaximumMaxObjectBytes} bytes (inclusive).");
        }

        if (options.AllowedContentTypes is null || options.AllowedContentTypes.Count == 0)
        {
            failures.Add("AllowedContentTypes must contain at least one media type or subtype wildcard.");
        }
        else
        {
            foreach (var pattern in options.AllowedContentTypes)
            {
                if (!ArtifactContentTypes.TryNormalizePattern(pattern, out var normalized))
                {
                    failures.Add($"AllowedContentTypes entry '{pattern}' is not a valid media type or subtype wildcard.");
                    continue;
                }

                if (string.Equals(normalized, "*/*", StringComparison.Ordinal))
                {
                    failures.Add("AllowedContentTypes must not contain the allow-all wildcard '*/*'.");
                }
            }
        }

        if (options.Provider == ArtifactStorageProvider.S3)
            ValidateS3(options.S3 ?? new S3CompatibleStorageOptions(), failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateS3(S3CompatibleStorageOptions s3, List<string> failures)
    {
        if (string.IsNullOrWhiteSpace(s3.BucketName))
        {
            failures.Add("S3:BucketName is required when Provider is S3.");
        }
        else if (!IsValidBucketName(s3.BucketName))
        {
            failures.Add("S3:BucketName must be 3-63 lowercase letters, digits, dots or hyphens.");
        }

        if (string.IsNullOrWhiteSpace(s3.ServiceUrl))
        {
            if (string.IsNullOrWhiteSpace(s3.Region))
                failures.Add("S3:Region or S3:ServiceUrl is required when Provider is S3.");
        }
        else if (!Uri.TryCreate(s3.ServiceUrl, UriKind.Absolute, out var serviceUri)
                 || (serviceUri.Scheme != Uri.UriSchemeHttp && serviceUri.Scheme != Uri.UriSchemeHttps)
                 || !string.IsNullOrEmpty(serviceUri.UserInfo))
        {
            failures.Add("S3:ServiceUrl must be an absolute HTTP(S) URL without embedded credentials.");
        }

        if (!string.IsNullOrWhiteSpace(s3.Prefix) && !IsSafePrefix(s3.Prefix))
        {
            failures.Add("S3:Prefix must be a relative key prefix without traversal, empty segments or separators other than '/'.");
        }

        // B5 ships the S3-compatible adapter as reviewed scaffolding only. Selecting it is a
        // fail-closed configuration error until the adapter (SDK, credentials chain, retries and
        // integration tests) is delivered in a later increment.
        failures.Add(
            "ArtifactStorage:Provider 'S3' is scaffolding only in B5; the S3-compatible adapter is not implemented. Use 'Local' until the adapter lands.");
    }

    private static bool IsValidBucketName(string bucketName)
    {
        if (bucketName.Length is < 3 or > 63)
            return false;
        if (!char.IsAsciiLetterOrDigit(bucketName[0]) || !char.IsAsciiLetterOrDigit(bucketName[^1]))
            return false;
        if (bucketName.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '.')))
        {
            return false;
        }

        return !bucketName.Contains("..", StringComparison.Ordinal)
               && !bucketName.Contains(".-", StringComparison.Ordinal)
               && !bucketName.Contains("-.", StringComparison.Ordinal);
    }

    private static bool IsSafePrefix(string prefix)
    {
        if (prefix.Length > 512 || prefix.Contains('\\') || prefix.StartsWith('/'))
            return false;

        var segments = prefix.Split('/');
        return segments.All(segment =>
            segment.Length > 0
            && segment is not "." and not ".."
            && segment.All(character =>
                char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.'));
    }
}
