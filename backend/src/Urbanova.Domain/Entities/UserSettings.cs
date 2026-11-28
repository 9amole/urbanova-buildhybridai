using Urbanova.Domain.Common;

namespace Urbanova.Domain.Entities;

/// <summary>
/// Persisted user preferences and client settings per user.
/// Stored as JSON documents to allow section-based hydration.
/// </summary>
public sealed class UserSettings : EntityBase
{
    public Guid UserId { get; set; }

    public string? PreferencesJson { get; set; }

    public string? NotificationsJson { get; set; }

    public string? ProfileJson { get; set; }
}
