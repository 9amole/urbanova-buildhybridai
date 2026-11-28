namespace Urbanova.Application.Projects;

/// <summary>Project DTOs. Controllers map these — EF entities never leave the service layer.</summary>
public sealed record SiteInput(
    string? Address,
    double? Latitude,
    double? Longitude,
    string? BoundaryGeoJson,
    string? Crs,
    double? AreaM2,
    string? City = null,
    string? Country = null);

public sealed record CreateProjectRequest(
    string Name,
    string? Description,
    SiteInput? Site,
    string? ProjectType = null,
    string? AnalysisObjective = null,
    bool SyntheticData = false);

public sealed record UpdateProjectRequest(
    string Name,
    string? Description,
    string? Status,
    SiteInput? Site,
    byte[]? RowVersion,
    string? ProjectType = null,
    string? AnalysisObjective = null,
    bool SyntheticData = false);

public sealed record SiteResponse(
    Guid Id,
    string? Address,
    double? Latitude,
    double? Longitude,
    string? BoundaryGeoJson,
    string Crs,
    double? AreaM2,
    string? City = null,
    string? Country = null);

public sealed record ProjectAssociatedRecordsSummary(
    int FilesCount,
    int ScenariosCount,
    int AnalysisRunsCount,
    int ReportsCount,
    bool HasCurrentAnalysis);

public sealed record ProjectResponse(
    Guid Id,
    Guid OwnerId,
    string Name,
    string? Description,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    byte[]? RowVersion,
    SiteResponse? Site,
    string? ProjectType = null,
    string? AnalysisObjective = null,
    ProjectAssociatedRecordsSummary? AssociatedRecords = null,
    string? ScientificProjectId = null,
    bool SyntheticData = false);

public sealed record PagedResult<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages);

public sealed record FileSummaryDto(
    Guid Id,
    string FileName,
    string ValidationStatus,
    DateTimeOffset UploadedAt);

public sealed record ProjectReadinessResponse(
    Guid ProjectId,
    bool IsReady,
    bool HasValidSite,
    bool HasValidFile,
    bool HasCurrentAnalysis,
    IReadOnlyList<string> MissingInputs,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<FileSummaryDto> AvailableFiles);
