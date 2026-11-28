namespace Urbanova.Application.Organizations;

public interface IAuditLogService
{
    Task RecordAsync(
        Guid? actorId,
        Guid? companyId,
        Guid? targetResourceId,
        string action,
        string targetType,
        object? metadata = null,
        string? traceId = null,
        string? ipAddress = null,
        CancellationToken ct = default,
        string outcome = "Success");

    Task<IReadOnlyList<AuditLogResponse>> ListAsync(
        Guid companyId,
        Guid callerId,
        int limit = 50,
        CancellationToken ct = default);
}
