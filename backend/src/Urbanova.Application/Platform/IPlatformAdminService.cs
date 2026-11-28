using Urbanova.Domain;

namespace Urbanova.Application.Platform;

/// <summary>
/// Explicitly authorized platform-administration use cases. Platform Admin is an internal
/// operational role, never a customer subscription role: it grants only these audited
/// metadata/administration operations and no implicit organization or project content access.
/// </summary>
public interface IPlatformAdminService
{
    /// <summary>
    /// Lists organization metadata for support/reporting. Project content, files and analysis
    /// results are deliberately absent. Every read is audited.
    /// </summary>
    Task<IReadOnlyList<PlatformOrganizationResponse>> ListOrganizationsAsync(
        Guid callerId, CancellationToken ct = default);

    /// <summary>
    /// Changes an account's lifecycle status. Suspended/deactivated accounts immediately lose
    /// every active session and protected-action access. Audited with the previous and new status.
    /// </summary>
    Task<PlatformAccountResponse> UpdateAccountStatusAsync(
        Guid callerId, Guid targetUserId, AccountStatus status, CancellationToken ct = default);
}

public sealed record PlatformOrganizationResponse(
    Guid Id,
    string Name,
    OrganizationStatus Status,
    SubscriptionPlan SubscriptionPlan,
    Guid? OwnerId,
    int MemberCount,
    DateTimeOffset CreatedAt);

public sealed record PlatformAccountResponse(
    Guid UserId,
    string Email,
    string? DisplayName,
    AccountStatus Status,
    bool IsPlatformAdmin,
    DateTimeOffset? LastLoginAt);

public sealed record UpdateAccountStatusRequest(AccountStatus Status);

public sealed class PlatformAdminException(string errorCode, string message, int statusCode = 403)
    : Exception(message)
{
    public string ErrorCode { get; } = errorCode;
    public int StatusCode { get; } = statusCode;
}
