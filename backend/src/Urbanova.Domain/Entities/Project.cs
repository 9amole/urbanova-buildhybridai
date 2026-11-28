using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Root aggregate. Ownership = OwnerId (Identity user Guid).
/// Navigation to Identity user deliberately omitted so Domain stays
/// free of ASP.NET Core Identity (see ArchitectureGuardTests).
/// </summary>
public sealed class Project : EntityBase
{
    public Guid OwnerId { get; set; }

    public Guid? CompanyId { get; set; }

    public Company? Company { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public ProjectStatus Status { get; set; } = ProjectStatus.Draft;

    public string? ProjectType { get; set; }

    public string? AnalysisObjective { get; set; }

    public string? ScientificProjectId { get; set; }

    public bool SyntheticData { get; set; }

    public Site? Site { get; set; }

    public ICollection<EngineeringFile> Files { get; set; } = new List<EngineeringFile>();

    public ICollection<Scenario> Scenarios { get; set; } = new List<Scenario>();

    public ICollection<AnalysisRun> AnalysisRuns { get; set; } = new List<AnalysisRun>();

    public ICollection<AnalysisJob> AnalysisJobs { get; set; } = new List<AnalysisJob>();

    public ICollection<Recommendation> Recommendations { get; set; } = new List<Recommendation>();

    public ICollection<CostEstimate> CostEstimates { get; set; } = new List<CostEstimate>();

    public ICollection<Report> Reports { get; set; } = new List<Report>();

    public ICollection<ProjectMembership> Memberships { get; set; } = new List<ProjectMembership>();
}
