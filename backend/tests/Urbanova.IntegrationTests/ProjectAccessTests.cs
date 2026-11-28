using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Auth.Ownership;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Phase 3: ownership authorization against LocalDB (requires MSSQLLocalDB).
/// HTTP-level 403 coverage lands with ProjectsController in Phase 4; here the
/// checker + MustOwnProject handler decisions are verified directly.
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class ProjectAccessTests : IntegrationDbTestBase
{
    private ServiceProvider _services = null!;
    private AppDbContext _db = null!;

    public ProjectAccessTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlServer(
            TestApp.ConnectionStringFor(TestApp.TestDatabase),
            sql => sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)));
        services.AddScoped<IProjectAccessChecker, ProjectAccessChecker>();
        services.AddScoped<IAuthorizationHandler, MustOwnProjectHandler>();
        services.AddLogging();
        _services = services.BuildServiceProvider();

        _db = _services.GetRequiredService<AppDbContext>();
        TestApp.AssertResolvedTestDatabase(_db, TestApp.TestDatabase);
    }

    public override async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        await _services.DisposeAsync();
        await base.DisposeAsync();
    }

    private async Task<Project> SeedProjectAsync(Guid ownerId, Guid? companyId = null)
    {
        var project = new Project
        {
            OwnerId = ownerId,
            CompanyId = companyId,
            Name = "Owned",
            Status = ProjectStatus.Draft,
        };
        _db.Projects.Add(project);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return project;
    }

    /// <summary>
    /// Seeds a real account pair: ProjectAccessChecker reads AccountStatus from the Identity
    /// row, while organization/project memberships point at the mirroring Domain user row.
    /// </summary>
    private async Task<Guid> SeedUserAsync(AccountStatus status = AccountStatus.Active)
    {
        var id = Guid.NewGuid();
        var email = $"seed-{id:N}@example.com";
        _db.Users.Add(new UrbanovaIdentityUser
        {
            Id = id,
            UserName = email,
            Email = email,
            DisplayName = "Seed User",
            Status = status,
        });
        _db.DomainUsers.Add(new User
        {
            Id = id,
            Email = email,
            DisplayName = "Seed User",
            Status = status,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return id;
    }

    private async Task<Guid> SeedCompanyAsync(Guid ownerId)
    {
        var company = new Company
        {
            Name = $"Org {Guid.NewGuid():N}",
            OwnerId = ownerId,
            CreatedBy = ownerId,
        };
        _db.Companies.Add(company);
        _db.OrganizationMemberships.Add(new OrganizationMembership
        {
            CompanyId = company.Id,
            UserId = ownerId,
            Role = OrganizationRole.Owner,
            CreatedBy = ownerId,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return company.Id;
    }

    private async Task AddOrganizationMemberAsync(
        Guid companyId, Guid userId, OrganizationRole role)
    {
        _db.OrganizationMemberships.Add(new OrganizationMembership
        {
            CompanyId = companyId,
            UserId = userId,
            Role = role,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task AddProjectMemberAsync(Guid projectId, Guid userId, ProjectRole role)
    {
        _db.ProjectMemberships.Add(new ProjectMembership
        {
            ProjectId = projectId,
            UserId = userId,
            Role = role,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Checker_Owner_ReturnsTrue_NonOwner_ReturnsFalse()
    {
        var owner = Guid.NewGuid();
        var project = await SeedProjectAsync(owner);

        using var scope = _services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();
        (await checker.IsOwnerAsync(owner, project.Id)).Should().BeTrue();
        (await checker.IsOwnerAsync(Guid.NewGuid(), project.Id)).Should().BeFalse();
        (await checker.IsOwnerAsync(owner, Guid.NewGuid())).Should().BeFalse();
    }

    private AuthorizationHandlerContext ContextFor(Guid? userId, Guid projectId)
    {
        ClaimsPrincipal principal = userId is null
            ? new ClaimsPrincipal(new ClaimsIdentity())
            : new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(JwtRegisteredClaimNames.Sub, userId.Value.ToString())], "jwt"));
        return new AuthorizationHandlerContext(
            [new MustOwnProjectRequirement()], principal, projectId);
    }

    [Fact]
    public async Task Handler_Owner_Succeeds_NonOwner_DoesNot()
    {
        var owner = Guid.NewGuid();
        var project = await SeedProjectAsync(owner);

        using var scope = _services.CreateScope();
        var handlers = scope.ServiceProvider.GetServices<IAuthorizationHandler>().ToList();

        var ownerCtx = ContextFor(owner, project.Id);
        foreach (var h in handlers) await h.HandleAsync(ownerCtx);
        ownerCtx.HasSucceeded.Should().BeTrue();

        var strangerCtx = ContextFor(Guid.NewGuid(), project.Id);
        foreach (var h in handlers) await h.HandleAsync(strangerCtx);
        strangerCtx.HasSucceeded.Should().BeFalse();
    }

    [Fact]
    public async Task Handler_Unauthenticated_DoesNotSucceed()
    {
        var project = await SeedProjectAsync(Guid.NewGuid());

        using var scope = _services.CreateScope();
        var handlers = scope.ServiceProvider.GetServices<IAuthorizationHandler>().ToList();

        var ctx = ContextFor(null, project.Id);
        foreach (var h in handlers) await h.HandleAsync(ctx);
        ctx.HasSucceeded.Should().BeFalse();
    }

    [Fact]
    public async Task Checker_CanView_TrueForOwnerEditorViewer_FalseForStrangerAndMissingProject()
    {
        var owner = await SeedUserAsync();
        var editor = await SeedUserAsync();
        var viewer = await SeedUserAsync();
        var stranger = await SeedUserAsync();
        var project = await SeedProjectAsync(owner);
        await AddProjectMemberAsync(project.Id, editor, ProjectRole.Editor);
        await AddProjectMemberAsync(project.Id, viewer, ProjectRole.Viewer);

        using var scope = _services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();

        (await checker.CanViewAsync(owner, project.Id)).Should().BeTrue();
        (await checker.CanViewAsync(editor, project.Id)).Should().BeTrue();
        (await checker.CanViewAsync(viewer, project.Id)).Should().BeTrue();
        (await checker.CanViewAsync(stranger, project.Id)).Should().BeFalse();
        (await checker.CanViewAsync(owner, Guid.NewGuid())).Should().BeFalse();
    }

    [Fact]
    public async Task Checker_CanEdit_TrueForOwnerEditorAndOrgAdmin_FalseForViewerAndOrgMember()
    {
        var owner = await SeedUserAsync();
        var orgOwner = await SeedUserAsync();
        var orgAdmin = await SeedUserAsync();
        var orgMember = await SeedUserAsync();
        var editor = await SeedUserAsync();
        var viewer = await SeedUserAsync();
        var stranger = await SeedUserAsync();

        var company = await SeedCompanyAsync(orgOwner);
        await AddOrganizationMemberAsync(company, orgAdmin, OrganizationRole.Admin);
        await AddOrganizationMemberAsync(company, orgMember, OrganizationRole.Member);
        var project = await SeedProjectAsync(owner, company);
        await AddProjectMemberAsync(project.Id, editor, ProjectRole.Editor);
        await AddProjectMemberAsync(project.Id, viewer, ProjectRole.Viewer);

        using var scope = _services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();

        (await checker.CanEditAsync(owner, project.Id)).Should().BeTrue();
        (await checker.CanEditAsync(orgOwner, project.Id)).Should().BeTrue();
        (await checker.CanEditAsync(orgAdmin, project.Id)).Should().BeTrue();
        (await checker.CanEditAsync(editor, project.Id)).Should().BeTrue();
        (await checker.CanEditAsync(viewer, project.Id)).Should().BeFalse();
        (await checker.CanEditAsync(orgMember, project.Id)).Should().BeFalse();
        (await checker.CanEditAsync(stranger, project.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Checker_CanAdmin_TrueForOwnerOrgOwnerAndOrgAdmin_FalseForEditorViewerAndMember()
    {
        var owner = await SeedUserAsync();
        var orgOwner = await SeedUserAsync();
        var orgAdmin = await SeedUserAsync();
        var orgMember = await SeedUserAsync();
        var editor = await SeedUserAsync();
        var viewer = await SeedUserAsync();

        var company = await SeedCompanyAsync(orgOwner);
        await AddOrganizationMemberAsync(company, orgAdmin, OrganizationRole.Admin);
        await AddOrganizationMemberAsync(company, orgMember, OrganizationRole.Member);
        var project = await SeedProjectAsync(owner, company);
        await AddProjectMemberAsync(project.Id, editor, ProjectRole.Editor);
        await AddProjectMemberAsync(project.Id, viewer, ProjectRole.Viewer);

        using var scope = _services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();

        (await checker.CanAdminAsync(owner, project.Id)).Should().BeTrue();
        (await checker.CanAdminAsync(orgOwner, project.Id)).Should().BeTrue();
        (await checker.CanAdminAsync(orgAdmin, project.Id)).Should().BeTrue();
        (await checker.CanAdminAsync(editor, project.Id)).Should().BeFalse();
        (await checker.CanAdminAsync(viewer, project.Id)).Should().BeFalse();
        (await checker.CanAdminAsync(orgMember, project.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Checker_SuspendedOrDeactivatedUser_LosesAccessEvenAsOwner()
    {
        var suspendedOwner = await SeedUserAsync(AccountStatus.Suspended);
        var deactivatedEditor = await SeedUserAsync(AccountStatus.Deactivated);
        var project = await SeedProjectAsync(suspendedOwner);
        await AddProjectMemberAsync(project.Id, deactivatedEditor, ProjectRole.Editor);

        using var scope = _services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();

        // Raw ownership lookup stays status-agnostic; every authorization decision must not.
        (await checker.IsOwnerAsync(suspendedOwner, project.Id)).Should().BeTrue();
        (await checker.CanAdminAsync(suspendedOwner, project.Id)).Should().BeFalse();
        (await checker.CanEditAsync(suspendedOwner, project.Id)).Should().BeFalse();
        (await checker.CanViewAsync(suspendedOwner, project.Id)).Should().BeFalse();

        (await checker.CanEditAsync(deactivatedEditor, project.Id)).Should().BeFalse();
        (await checker.CanViewAsync(deactivatedEditor, project.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Checker_ProjectWithoutCompany_DeniesOrganizationRoleAccess()
    {
        var owner = await SeedUserAsync();
        var orgAdmin = await SeedUserAsync();
        var company = await SeedCompanyAsync(owner);
        await AddOrganizationMemberAsync(company, orgAdmin, OrganizationRole.Admin);

        var project = await SeedProjectAsync(owner, companyId: null);

        using var scope = _services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();

        (await checker.CanAdminAsync(orgAdmin, project.Id)).Should().BeFalse();
        (await checker.CanEditAsync(orgAdmin, project.Id)).Should().BeFalse();
        (await checker.CanViewAsync(orgAdmin, project.Id)).Should().BeFalse();
        (await checker.CanViewAsync(owner, project.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task Checker_MissingIdentityRow_ToleratedForLegacyOwner()
    {
        // Documented behavior: owners addressed by id without an Identity row (legacy/system
        // rows and direct service calls) keep their project access.
        var legacyOwner = Guid.NewGuid();
        var project = await SeedProjectAsync(legacyOwner);

        using var scope = _services.CreateScope();
        var checker = scope.ServiceProvider.GetRequiredService<IProjectAccessChecker>();

        (await checker.CanAdminAsync(legacyOwner, project.Id)).Should().BeTrue();
        (await checker.CanEditAsync(legacyOwner, project.Id)).Should().BeTrue();
        (await checker.CanViewAsync(legacyOwner, project.Id)).Should().BeTrue();
    }
}
