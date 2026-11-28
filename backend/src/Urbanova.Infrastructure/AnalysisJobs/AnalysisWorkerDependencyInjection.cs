using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Urbanova.Application.AnalysisJobs;

namespace Urbanova.Infrastructure.AnalysisJobs;

/// <summary>
/// Wiring for the analysis worker foundation. Options and startup validation are registered even
/// when persistence is absent; the lease service and hosted worker only exist when a database is
/// configured. The worker itself is disabled by default, so registering it is inert unless
/// <c>AnalysisWorker:Enabled</c> is explicitly set to <c>true</c>.
/// </summary>
public static class AnalysisWorkerDependencyInjection
{
    public static void AddAnalysisWorker(
        IServiceCollection services,
        IConfiguration config,
        bool persistenceConfigured)
    {
        services.Configure<AnalysisWorkerOptions>(
            config.GetSection(AnalysisWorkerOptions.SectionName));
        services.AddSingleton<IValidateOptions<AnalysisWorkerOptions>, AnalysisWorkerOptionsValidator>();
        services.AddOptions<AnalysisWorkerOptions>().ValidateOnStart();

        if (!persistenceConfigured)
        {
            return;
        }

        services.AddScoped<IAnalysisJobLeaseService, SqlServerAnalysisJobLeaseService>();
        services.AddHostedService<AnalysisJobWorker>();
    }
}
