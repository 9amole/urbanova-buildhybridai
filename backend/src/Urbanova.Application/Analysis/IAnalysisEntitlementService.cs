namespace Urbanova.Application.Analysis;

/// <summary>
/// Separates subscription-plan entitlements and usage quotas from role authorization.
/// Permission checks (account status, organization membership, project role) always run
/// first; this port then answers whether the already-authorized caller's organization may
/// consume another analysis allowance. The Subscription module supplies the real policy;
/// the default implementation permits every authorized request.
/// </summary>
public interface IAnalysisEntitlementService
{
    /// <summary>
    /// Throws <see cref="AnalysisEntitlementException"/> when the plan/quota blocks the
    /// operation. Never grants access by itself and never replaces a permission check.
    /// </summary>
    Task EnsureCanRunAnalysisAsync(Guid userId, Guid projectId, CancellationToken ct = default);
}

/// <summary>
/// Entitlement/quota failure. Deliberately distinct from permission failures so callers
/// receive a clear limitation response (402 Payment Required) instead of a misleading 403.
/// </summary>
public sealed class AnalysisEntitlementException(string errorCode, string message)
    : Exception(message)
{
    public const string Code = "ENTITLEMENT_EXCEEDED";

    public string ErrorCode { get; } = errorCode;

    public static AnalysisEntitlementException Exceeded(string detail) =>
        new(Code, detail);
}

/// <summary>
/// Module 1 default: no plan limits are invented because commercial quotas belong to the
/// Subscription module. All authorized analysis requests pass until that module supplies
/// a deployed policy implementation.
/// </summary>
public sealed class AllowAllAnalysisEntitlementService : IAnalysisEntitlementService
{
    public Task EnsureCanRunAnalysisAsync(Guid userId, Guid projectId, CancellationToken ct = default) =>
        Task.CompletedTask;
}
