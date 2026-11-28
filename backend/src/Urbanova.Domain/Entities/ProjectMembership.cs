using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Explicit project-level membership assigning a ProjectRole (Viewer or Editor).
/// </summary>
public sealed class ProjectMembership : EntityBase
{
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public ProjectRole Role { get; set; } = ProjectRole.Viewer;
}
