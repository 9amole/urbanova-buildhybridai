using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Urbanova.Application.Analysis;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.Comparison;
using Urbanova.Application.Companies;
using Urbanova.Application.Costing;
using Urbanova.Application.Feedback;
using Urbanova.Application.Organizations;
using Urbanova.Application.Platform;
using Urbanova.Application.PipelineIntegration;
using Urbanova.Application.Reporting;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Application.Recommendations;
using Urbanova.Application.Scenarios;
using Urbanova.Domain.Analysis;
using Urbanova.Domain.Comparison;
using Urbanova.Domain.Costing;
using Urbanova.Domain.Interfaces;
using Urbanova.Domain.Recommendations;
using Urbanova.Domain.Reporting;
using Urbanova.Infrastructure.Analysis;
using Urbanova.Infrastructure.AnalysisJobs;
using Urbanova.Infrastructure.Companies;
using Urbanova.Infrastructure.Comparison;
using Urbanova.Infrastructure.Costing;
using Urbanova.Infrastructure.Feedback;
using Urbanova.Infrastructure.Organizations;
using Urbanova.Infrastructure.Platform;
using Urbanova.Infrastructure.Reporting;
using Urbanova.Infrastructure.FileProcessing;
using Urbanova.Infrastructure.Projects;
using Urbanova.Infrastructure.Recommendations;
using Urbanova.Infrastructure.Scenarios;

namespace Urbanova.Infrastructure.Persistence;

/// <summary>
/// Persistence wiring (+ module services that need AppDbContext; per-module DI
/// extensions split out from Phase 5 as the service count grows).
/// SQL Server health probe is registered by the Api project (owns the
/// AspNetCore.HealthChecks.SqlServer dependency) — see Program.cs.
/// </summary>
public static class DependencyInjection
{
    public const string ConnectionStringName = "UrbanovaDb";

    /// <returns>Connection string when SQL Server was registered; null when skipped (no CS configured).</returns>
    public static string? AddUrbanovaPersistence(this IServiceCollection services, IConfiguration config)
    {
        var cs = config.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(cs))
            return null;

        services.AddDbContext<AppDbContext>(o =>
        {
            o.UseSqlServer(cs, sql =>
            {
                sql.EnableRetryOnFailure();
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
            });
            o.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
        });
        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IProjectService, ProjectService>(); // Phase 4
        // Phase 5: file processing (register more IEngineeringFileProcessor impls to add formats).
        services.Configure<FileStorageOptions>(config.GetSection(FileStorageOptions.SectionName));
        services.AddScoped<IFileStorage, LocalFileStorage>();
        services.AddScoped<IEngineeringFileProcessor, GeoJsonFileProcessor>();
        services.AddScoped<IProcessorRegistry, ProcessorRegistry>();
        services.AddScoped<IFileService, FileService>();
        services.AddScoped<IGeometryService, GeometryService>(); // Phase 6
        // Phase 7 & Module 5: environmental analysis (registry-governed, config-driven; swap engines via IEnvironmentalAnalysisEngine).
        services.Configure<HeatAnalysisOptions>(config.GetSection(HeatAnalysisOptions.SectionName));
        services.Configure<ClassificationOptions>(config.GetSection(ClassificationOptions.SectionName));
        services.AddSingleton<IAnalysisRegistry, AnalysisRegistry>();
        services.AddScoped<IThermalZoneGroupingService, ThermalZoneGroupingService>();
        services.AddScoped<IEnvironmentalAnalysisEngine, HeatV01Engine>();
        services.AddScoped<IEnvironmentalClassificationService, ThresholdClassificationService>();
        services.AddScoped<IAnalysisService, AnalysisService>();
        // Phase 8: scenarios (validators live beside the service; Api registers them explicitly).
        services.Configure<ScenarioParameterOptions>(config.GetSection(ScenarioParameterOptions.SectionName));
        services.AddSingleton<IValidateOptions<ScenarioParameterOptions>, ScenarioParameterOptionsValidator>();
        services.AddOptions<ScenarioParameterOptions>().ValidateOnStart();
        services.AddScoped<ScenarioParameterCatalog>();
        services.AddScoped<IScenarioService, ScenarioService>();
        // Phase 9: comparison (methodology swappable via IScenarioComparisonService).
        services.AddScoped<IScenarioComparisonService, ComparisonEngine>();
        services.AddScoped<IComparisonService, ComparisonService>();
        // Phase 10: recommendations (rules swappable via IRecommendationEngine).
        services.AddScoped<IRecommendationEngine, RuleRecommendationEngine>();
        services.AddScoped<IRecommendationService, RecommendationService>();
        // Phase 11: cost estimation (catalog swappable via IPriceCatalog).
        services.Configure<PriceCatalogOptions>(config.GetSection(PriceCatalogOptions.SectionName));
        services.AddScoped<IPriceCatalog, FilePriceCatalog>();
        services.AddScoped<ICostService, CostService>();
        // Phase 12: reporting (formats swappable via IReportGenerator).
        services.Configure<ReportingOptions>(config.GetSection(ReportingOptions.SectionName));
        services.AddScoped<IReportGenerator, JsonReportGenerator>();
        services.AddScoped<IReportGenerator, HtmlReportGenerator>();
        services.AddScoped<IReportFileStore, LocalReportFileStore>();
        services.AddScoped<IReportService, ReportService>();
        // Phase 13: company directory + user listing.
        services.AddScoped<ICompanyService, CompanyService>();
        services.AddScoped<IUserService, UserService>();
        // Organization & RBAC management + Audit logging
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IPlatformAdminService, PlatformAdminService>();
        // Async analysis jobs: durable submission on the run path (202 + queued job) plus the
        // read-side status/result surfaces. The worker foundation (lease service + hosted worker)
        // is registered separately by AnalysisWorkerDependencyInjection and is disabled by default;
        // no pipeline adapter, executor or result production is registered here.
        services.AddScoped<IPipelineResponseValidator, PipelineResponseValidator>();
        services.AddScoped<IAnalysisJobQueryService, AnalysisJobQueryService>();
        services.AddScoped<IAnalysisJobSubmissionService, AnalysisJobSubmissionService>();
        // Module 10: User Feedback & Learning
        services.AddScoped<IFeedbackService, FeedbackService>();
        services.AddScoped<IFeedbackAnalyticsService, FeedbackAnalyticsService>();
        return cs;
    }
}
