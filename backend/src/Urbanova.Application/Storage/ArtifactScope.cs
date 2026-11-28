namespace Urbanova.Application.Storage;

/// <summary>
/// Tenant/project isolation boundary for every artifact. Tenant maps to the owning organization
/// (Company) in Urbanova; a project without an organization still receives a non-empty tenant id
/// from the caller (for example the owner id) so that keys are always partitioned.
/// </summary>
public readonly record struct ArtifactScope
{
    private ArtifactScope(Guid tenantId, Guid projectId)
    {
        TenantId = tenantId;
        ProjectId = projectId;
    }

    public Guid TenantId { get; }

    public Guid ProjectId { get; }

    public static ArtifactScope Create(Guid tenantId, Guid projectId)
    {
        if (tenantId == Guid.Empty)
            throw ArtifactStorageException.InvalidScope("TenantId must not be empty.");
        if (projectId == Guid.Empty)
            throw ArtifactStorageException.InvalidScope("ProjectId must not be empty.");

        return new ArtifactScope(tenantId, projectId);
    }
}
