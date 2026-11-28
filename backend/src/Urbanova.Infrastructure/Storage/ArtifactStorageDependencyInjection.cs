using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Urbanova.Application.Storage;

namespace Urbanova.Infrastructure.Storage;

/// <summary>
/// Artifact storage wiring. Options and startup validation exist with or without a database, so
/// the same local filesystem configuration works in development, Docker Compose, staging and
/// production. The S3-compatible provider is registered for the future switch but selection fails
/// closed at startup until its adapter is implemented.
/// </summary>
public static class ArtifactStorageDependencyInjection
{
    public static void AddArtifactStorage(this IServiceCollection services, IConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(config);

        services.Configure<ArtifactStorageOptions>(
            config.GetSection(ArtifactStorageOptions.SectionName));
        services.AddSingleton<IValidateOptions<ArtifactStorageOptions>, ArtifactStorageOptionsValidator>();
        services.AddOptions<ArtifactStorageOptions>().ValidateOnStart();

        services.AddScoped<LocalFileSystemObjectStorageProvider>();
        services.AddScoped<S3CompatibleObjectStorageProvider>();
        services.AddScoped<IObjectStorageProvider>(serviceProvider =>
        {
            var provider = serviceProvider
                .GetRequiredService<IOptions<ArtifactStorageOptions>>()
                .Value
                .Provider;

            return provider switch
            {
                ArtifactStorageProvider.Local =>
                    serviceProvider.GetRequiredService<LocalFileSystemObjectStorageProvider>(),
                ArtifactStorageProvider.S3 =>
                    serviceProvider.GetRequiredService<S3CompatibleObjectStorageProvider>(),
                _ => throw new InvalidOperationException(
                    "ArtifactStorage:Provider is not configured with a supported value."),
            };
        });

        // Consumers may register their own hook implementations before calling this extension;
        // TryAdd keeps those registrations and supplies inert defaults otherwise.
        services.TryAddSingleton<IArtifactRetentionPolicy, NoExpirationRetentionPolicy>();
        services.TryAddSingleton<IArtifactDeletionHook, NoOpArtifactDeletionHook>();
        services.TryAddSingleton<IArtifactAuditSink, NullArtifactAuditSink>();
        services.AddScoped<IArtifactStorage, ArtifactStorage>();
    }
}
