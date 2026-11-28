using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Persists security-sensitive organization and membership operations.
/// Passwords, tokens, and secrets must NEVER be recorded here.
/// </summary>
public sealed class AuditLog : EntityBase
{
    public Guid? ActorId { get; set; }

    public Guid? CompanyId { get; set; }

    public Guid? TargetResourceId { get; set; }

    public string Action { get; set; } = string.Empty;

    public string TargetType { get; set; } = string.Empty;

    /// <summary>Outcome of the recorded operation (Success, Failure, Denied, Expired, ...).</summary>
    public string Outcome { get; set; } = "Success";

    public string? MetadataJson { get; set; }

    public string? TraceId { get; set; }

    public string? IpAddress { get; set; }
}
