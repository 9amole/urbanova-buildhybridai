using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace Urbanova.Infrastructure.Auth.Ownership;

/// <summary>
/// Resource-based requirement: caller must own or administer the project.
/// </summary>
public sealed class MustOwnProjectRequirement : IAuthorizationRequirement;

public sealed class MustOwnProjectHandler(IServiceProvider services)
    : AuthorizationHandler<MustOwnProjectRequirement, Guid>
{
    public const string PolicyName = "MustOwnProject";

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        MustOwnProjectRequirement requirement,
        Guid projectId)
    {
        var sub = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return;

        using var scope = services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();
        if (await checker.CanAdminAsync(userId, projectId))
            context.Succeed(requirement);
    }
}

/// <summary>
/// Resource-based requirement: caller can edit project content, upload files, and run analyses.
/// Allowed for Owner, Org Admin, and ProjectEditor.
/// </summary>
public sealed class MustEditProjectRequirement : IAuthorizationRequirement;

public sealed class MustEditProjectHandler(IServiceProvider services)
    : AuthorizationHandler<MustEditProjectRequirement, Guid>
{
    public const string PolicyName = "MustEditProject";

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        MustEditProjectRequirement requirement,
        Guid projectId)
    {
        var sub = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return;

        using var scope = services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();
        if (await checker.CanEditAsync(userId, projectId))
            context.Succeed(requirement);
    }
}

/// <summary>
/// Resource-based requirement: caller can view project content, analysis results, and reports.
/// Allowed for Owner, Org Admin, ProjectEditor, and ProjectViewer.
/// </summary>
public sealed class MustViewProjectRequirement : IAuthorizationRequirement;

public sealed class MustViewProjectHandler(IServiceProvider services)
    : AuthorizationHandler<MustViewProjectRequirement, Guid>
{
    public const string PolicyName = "MustViewProject";

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        MustViewProjectRequirement requirement,
        Guid projectId)
    {
        var sub = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(sub, out var userId))
            return;

        using var scope = services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();
        if (await checker.CanViewAsync(userId, projectId))
            context.Succeed(requirement);
    }
}
