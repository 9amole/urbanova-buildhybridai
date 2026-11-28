using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Application.Organizations;
using Urbanova.Application.Projects;
using Urbanova.Domain;
using Urbanova.Domain.Entities;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Module 1 organization/team RBAC over HTTP against LocalDB: registration ownership,
/// invitation lifecycle (accept / wrong email / revoke / resend), organization isolation,
/// project viewer-editor boundaries, and ownership transfer. Requires MSSQLLocalDB; each
/// test starts from a Respawn-reset shared catalog, and TestApp verifies the resolved database.
/// </summary>
public sealed class OrganizationRbacTests : IAsyncLifetime
{
    private const string Password = "Str0ng!Pass1";

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public async Task InitializeAsync()
    {
        _factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync();
        _anon = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _anon.Dispose();
        await _factory.DisposeAsync();
    }

    private TestEmailSink EmailSink => _factory.Services.GetRequiredService<TestEmailSink>();

    private AppDbContext NewDbContext() =>
        _factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    private HttpClient ClientFor(string accessToken)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterAsync(string? email = null)
    {
        email ??= $"rbac-{Guid.NewGuid():N}@example.com";
        var res = await _anon.PostAsJsonAsync(
            "/api/auth/register", new RegisterRequest(email, Password, null));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        return (ClientFor(auth.AccessToken), auth);
    }

    private async Task<Guid> SeedOrganizationAsync(Guid ownerId, string? name = null)
    {
        await using var db = NewDbContext();
        var company = new Company
        {
            Name = name ?? $"Org {Guid.NewGuid():N}",
            CreatedBy = ownerId,
            OwnerId = ownerId,
        };
        db.Companies.Add(company);
        db.OrganizationMemberships.Add(new OrganizationMembership
        {
            CompanyId = company.Id,
            UserId = ownerId,
            Role = OrganizationRole.Owner,
            CreatedBy = ownerId,
        });
        var user = await db.DomainUsers.SingleAsync(u => u.Id == ownerId);
        user.CompanyId = company.Id;
        await db.SaveChangesAsync();
        return company.Id;
    }

    private async Task AddOrganizationMemberAsync(
        Guid companyId, Guid userId, OrganizationRole role)
    {
        await using var db = NewDbContext();
        db.OrganizationMemberships.Add(new OrganizationMembership
        {
            CompanyId = companyId,
            UserId = userId,
            Role = role,
        });
        await db.SaveChangesAsync();
    }

    private static string InvitationToken(Urbanova.Application.Email.EmailMessage message)
    {
        var match = Regex.Match(message.Body, @"accept-invite\?token=([0-9a-f]{64})");
        match.Success.Should().BeTrue("the invitation email must carry the 64-hex raw token in its link");
        return match.Groups[1].Value;
    }

    private async Task<(Guid Id, string Token, string Email)> InviteAsync(
        HttpClient owner, Guid companyId, string? email = null,
        OrganizationRole role = OrganizationRole.Member)
    {
        email ??= $"invitee-{Guid.NewGuid():N}@example.com";
        var res = await owner.PostAsJsonAsync(
            $"/api/organizations/{companyId}/invitations",
            new CreateInvitationRequest(email, role));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var invitation = (await res.Content.ReadFromJsonAsync<OrganizationInvitationResponse>())!;
        invitation.Status.Should().Be(InvitationStatus.Pending);

        var message = await EmailSink.WaitForMessageAsync(m => m.To == email);
        return (invitation.Id, InvitationToken(message), email);
    }

    private static Task<HttpResponseMessage> AcceptAsync(HttpClient client, string token) =>
        client.PostAsJsonAsync("/api/organizations/invitations/accept", new AcceptInvitationRequest(token));

    private static CreateProjectRequest NewProject(string name = "RBAC Project") =>
        new(name, "Project for RBAC tests",
            new SiteInput("Main St 1", 52.52, 13.405, null, "EPSG:4326", 1500));

    private static async Task<ProjectResponse> CreateProjectAsync(HttpClient client, string name)
    {
        var res = await client.PostAsJsonAsync("/api/projects", NewProject(name));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await res.Content.ReadFromJsonAsync<ProjectResponse>())!;
    }

    [Fact]
    public async Task Registration_CompanyOwner_CanListTeamAndGetsOwnerMembership()
    {
        var email = $"wizard-{Guid.NewGuid():N}@example.com";
        var request = new RegisterWithCompanyRequest(
            "Wizard Owner", email, Password, Password, null, "Engineer", null,
            new CompanyRegistrationRequest(
                $"Wizard Firm {Guid.NewGuid():N}", "Consulting Office", "11-50",
                "Urban Planning", "Egypt", "Cairo", null, null));

        (await _anon.PostAsJsonAsync("/api/auth/register-with-company", request))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);

        var message = await EmailSink.WaitForMessageAsync(m => m.To == email);
        var otp = TestEmailSink.ExtractOtp(message);
        (await _anon.PostAsJsonAsync(
            "/api/auth/verify-email/otp", new VerifyEmailOtpRequest(email, otp)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var loginRes = await _anon.PostAsJsonAsync(
            "/api/auth/login", new LoginRequest(email, Password));
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await loginRes.Content.ReadFromJsonAsync<AuthResponse>())!;
        auth.Company.Should().NotBeNull();
        var companyId = auth.Company!.Id;

        using var owner = ClientFor(auth.AccessToken);
        var membersRes = await owner.GetAsync($"/api/organizations/{companyId}/members");
        membersRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var members = (await membersRes.Content
            .ReadFromJsonAsync<List<OrganizationMemberResponse>>())!;
        members.Should().ContainSingle(m =>
            m.UserId == auth.UserId && m.Role == OrganizationRole.Owner);

        await using var db = NewDbContext();
        (await db.Companies.SingleAsync(c => c.Id == companyId))
            .OwnerId.Should().Be(auth.UserId);
        (await db.OrganizationMemberships.SingleAsync(
            m => m.CompanyId == companyId && m.UserId == auth.UserId))
            .Role.Should().Be(OrganizationRole.Owner);
    }

    [Fact]
    public async Task Invitation_Accept_AddsMembershipAndLinksCompany()
    {
        var (owner, ownerAuth) = await RegisterAsync();
        var (invitee, inviteeAuth) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        var (_, token, email) = await InviteAsync(owner, companyId, inviteeAuth.Email);

        var accept = await AcceptAsync(invitee, token);
        accept.StatusCode.Should().Be(HttpStatusCode.OK);
        var member = (await accept.Content.ReadFromJsonAsync<OrganizationMemberResponse>())!;
        member.UserId.Should().Be(inviteeAuth.UserId);
        member.Email.Should().Be(email);
        member.Role.Should().Be(OrganizationRole.Member);

        await using var db = NewDbContext();
        (await db.OrganizationMemberships
            .SingleAsync(m => m.CompanyId == companyId && m.UserId == inviteeAuth.UserId))
            .Role.Should().Be(OrganizationRole.Member);
        (await db.DomainUsers.SingleAsync(u => u.Id == inviteeAuth.UserId))
            .CompanyId.Should().Be(companyId, "an unlinked invitee joins the invited organization");
        (await db.OrganizationInvitations.SingleAsync(i => i.InviteeEmail == email))
            .Status.Should().Be(InvitationStatus.Accepted);
    }

    [Fact]
    public async Task Invitation_Accept_RequiresTokenInRequestBody_NotTheUrl()
    {
        var (owner, ownerAuth) = await RegisterAsync();
        var (invitee, inviteeAuth) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        var (_, token, _) = await InviteAsync(owner, companyId, inviteeAuth.Email);

        var legacyRoute = await invitee.PostAsync(
            $"/api/organizations/invitations/{token}/accept", null);
        legacyRoute.StatusCode.Should().Be(HttpStatusCode.NotFound,
            "invitation secrets must never be accepted from API URLs");

        var accepted = await AcceptAsync(invitee, token);
        accepted.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Invitation_WrongEmail_IsForbiddenAndLeavesInvitationPending()
    {
        var (owner, ownerAuth) = await RegisterAsync();
        var (stranger, _) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        var (_, token, email) = await InviteAsync(owner, companyId);

        (await AcceptAsync(stranger, token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await using var db = NewDbContext();
        (await db.OrganizationInvitations.SingleAsync(i => i.InviteeEmail == email))
            .Status.Should().Be(InvitationStatus.Pending);
        (await db.OrganizationMemberships.AnyAsync(m => m.CompanyId == companyId
            && m.User != null && m.User.Email == email)).Should().BeFalse();
    }

    [Fact]
    public async Task Invitation_Revoked_CannotBeAccepted()
    {
        var (owner, ownerAuth) = await RegisterAsync();
        var (invitee, _) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        var (invitationId, token, _) = await InviteAsync(owner, companyId);

        (await owner.PostAsync(
            $"/api/organizations/{companyId}/invitations/{invitationId}/revoke", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await AcceptAsync(invitee, token)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        await using var db = NewDbContext();
        (await db.OrganizationInvitations.SingleAsync(i => i.Id == invitationId))
            .Status.Should().Be(InvitationStatus.Cancelled);
    }

    [Fact]
    public async Task Invitation_Resend_RotatesTokenAndOldLinkStopsWorking()
    {
        var (owner, ownerAuth) = await RegisterAsync();
        var (invitee, inviteeAuth) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        var (invitationId, oldToken, email) = await InviteAsync(owner, companyId, inviteeAuth.Email);

        (await owner.PostAsync(
            $"/api/organizations/{companyId}/invitations/{invitationId}/resend", null))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var messages = await EmailSink.WaitForMessageCountAsync(m => m.To == email, 2);
        var newToken = InvitationToken(messages[^1]);
        newToken.Should().NotBe(oldToken, "resending rotates the single-use token");

        (await AcceptAsync(invitee, oldToken)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await AcceptAsync(invitee, newToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OrganizationEndpoints_AreIsolatedBetweenCompanies()
    {
        var (ownerA, a) = await RegisterAsync();
        var (ownerB, b) = await RegisterAsync();
        var companyA = await SeedOrganizationAsync(a.UserId);
        var companyB = await SeedOrganizationAsync(b.UserId);
        var projectB = await CreateProjectAsync(ownerB, "B Project");

        (await ownerA.GetAsync($"/api/organizations/{companyB}/members"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ownerA.GetAsync($"/api/organizations/{companyB}/invitations"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ownerA.PostAsJsonAsync(
            $"/api/organizations/{companyB}/invitations",
            new CreateInvitationRequest($"intruder-{Guid.NewGuid():N}@example.com", OrganizationRole.Member)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await ownerA.GetAsync($"/api/projects/{projectB.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var list = await ownerA.GetFromJsonAsync<PagedResult<ProjectResponse>>("/api/projects");
        list!.TotalCount.Should().Be(0, "projects of another organization must not be listed");
        (await ownerB.GetAsync($"/api/organizations/{companyA}/members"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ProjectMembers_ViewerCanReadButNotWrite_EditorCanWrite()
    {
        var (owner, ownerAuth) = await RegisterAsync();
        var (viewer, viewerAuth) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        await AddOrganizationMemberAsync(companyId, viewerAuth.UserId, OrganizationRole.Member);
        var project = await CreateProjectAsync(owner, "Shared Project");

        var assignViewer = await owner.PostAsJsonAsync(
            $"/api/projects/{project.Id}/members",
            new AssignProjectMemberRequest(viewerAuth.UserId, ProjectRole.Viewer));
        assignViewer.StatusCode.Should().Be(HttpStatusCode.Created);

        (await viewer.GetAsync($"/api/projects/{project.Id}")).StatusCode
            .Should().Be(HttpStatusCode.OK);
        var forbiddenUpdate = await viewer.PutAsJsonAsync(
            $"/api/projects/{project.Id}",
            new UpdateProjectRequest("Viewer Edit", null, null, null, project.RowVersion));
        forbiddenUpdate.StatusCode.Should().Be(HttpStatusCode.Forbidden,
            "viewers can read a project but must not mutate it");
        (await viewer.DeleteAsync($"/api/projects/{project.Id}")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        var promote = await owner.PostAsJsonAsync(
            $"/api/projects/{project.Id}/members",
            new AssignProjectMemberRequest(viewerAuth.UserId, ProjectRole.Editor));
        promote.StatusCode.Should().Be(HttpStatusCode.Created);

        var allowedUpdate = await viewer.PutAsJsonAsync(
            $"/api/projects/{project.Id}",
            new UpdateProjectRequest("Editor Edit", null, null, null, project.RowVersion));
        allowedUpdate.StatusCode.Should().Be(HttpStatusCode.OK);
        (await allowedUpdate.Content.ReadFromJsonAsync<ProjectResponse>())!.Name
            .Should().Be("Editor Edit");
        (await viewer.DeleteAsync($"/api/projects/{project.Id}")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "only project admins/owners may delete");

        var (stranger, strangerAuth) = await RegisterAsync();
        (await owner.PostAsJsonAsync(
            $"/api/projects/{project.Id}/members",
            new AssignProjectMemberRequest(strangerAuth.UserId, ProjectRole.Viewer)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest,
                "a user outside the project's organization cannot be assigned");
    }

    [Fact]
    public async Task RevokedOrganizationMembership_ImmediatelyHidesSharedProject()
    {
        var (owner, ownerAuth) = await RegisterAsync();
        var (viewer, viewerAuth) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        await AddOrganizationMemberAsync(companyId, viewerAuth.UserId, OrganizationRole.Member);
        var project = await CreateProjectAsync(owner, "Revocable Project");

        (await owner.PostAsJsonAsync(
            $"/api/projects/{project.Id}/members",
            new AssignProjectMemberRequest(viewerAuth.UserId, ProjectRole.Viewer)))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        (await viewer.GetAsync($"/api/projects/{project.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await owner.DeleteAsync($"/api/organizations/{companyId}/members/{viewerAuth.UserId}"))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await viewer.GetAsync($"/api/projects/{project.Id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var listed = await viewer.GetFromJsonAsync<PagedResult<ProjectResponse>>("/api/projects");
        listed!.TotalCount.Should().Be(0,
            "a revoked organization membership cannot retain a stale shared-project listing");
    }

    [Fact]
    public async Task OwnershipTransfer_RequiresOwner_AndCompletesOnlyAfterProposedOwnerAccepts()
    {
        var (owner, ownerAuth) = await RegisterAsync();
        var (member, memberAuth) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        await AddOrganizationMemberAsync(companyId, memberAuth.UserId, OrganizationRole.Member);

        (await member.PostAsJsonAsync(
            $"/api/organizations/{companyId}/transfer-ownership",
            new TransferOwnershipRequest(memberAuth.UserId)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var initiate = await owner.PostAsJsonAsync(
            $"/api/organizations/{companyId}/transfer-ownership",
            new TransferOwnershipRequest(memberAuth.UserId));
        initiate.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var pending = (await initiate.Content.ReadFromJsonAsync<OwnershipTransferResponse>())!;
        pending.Status.Should().Be(OwnershipTransferStatus.Pending);

        // Step 1 is only a proposal: no role or owner changes yet.
        await using (var db = NewDbContext())
        {
            (await db.Companies.SingleAsync(c => c.Id == companyId))
                .OwnerId.Should().Be(ownerAuth.UserId);
            (await db.OrganizationMemberships.SingleAsync(
                m => m.CompanyId == companyId && m.UserId == ownerAuth.UserId))
                .Role.Should().Be(OrganizationRole.Owner);
            (await db.OrganizationMemberships.SingleAsync(
                m => m.CompanyId == companyId && m.UserId == memberAuth.UserId))
                .Role.Should().Be(OrganizationRole.Member);
        }

        (await owner.PostAsync(
            $"/api/organizations/{companyId}/transfer-ownership/{pending.Id}/accept", null))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden,
                "only the proposed new Owner may accept the transfer");

        (await member.GetAsync($"/api/organizations/{companyId}/transfer-ownership/pending"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var accept = await member.PostAsync(
            $"/api/organizations/{companyId}/transfer-ownership/{pending.Id}/accept", null);
        accept.StatusCode.Should().Be(HttpStatusCode.OK);
        (await accept.Content.ReadFromJsonAsync<OwnershipTransferResponse>())!
            .Status.Should().Be(OwnershipTransferStatus.Accepted);

        await using (var db = NewDbContext())
        {
            (await db.Companies.SingleAsync(c => c.Id == companyId))
                .OwnerId.Should().Be(memberAuth.UserId);
            (await db.OrganizationMemberships.SingleAsync(
                m => m.CompanyId == companyId && m.UserId == ownerAuth.UserId))
                .Role.Should().Be(OrganizationRole.Admin);
            (await db.OrganizationMemberships.SingleAsync(
                m => m.CompanyId == companyId && m.UserId == memberAuth.UserId))
                .Role.Should().Be(OrganizationRole.Owner);
        }

        (await owner.PostAsJsonAsync(
            $"/api/organizations/{companyId}/transfer-ownership",
            new TransferOwnershipRequest(ownerAuth.UserId)))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden,
                "ownership has moved away from the previous owner");

        (await member.DeleteAsync($"/api/organizations/{companyId}/members/{memberAuth.UserId}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest,
                "the current owner cannot be removed");

        (await member.PutAsJsonAsync(
            $"/api/organizations/{companyId}/members/{ownerAuth.UserId}/role",
            new UpdateMemberRoleRequest(OrganizationRole.Member)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LegacyRegistration_CannotSelfJoinAnOrganization()
    {
        var ownerEmail = $"wizard-{Guid.NewGuid():N}@example.com";
        var companyName = $"Closed Org {Guid.NewGuid():N}";
        var request = new RegisterWithCompanyRequest(
            "Wizard Owner", ownerEmail, Password, Password, null, "Engineer", null,
            new CompanyRegistrationRequest(
                companyName, "Consulting Office", "11-50",
                "Urban Planning", "Egypt", "Cairo", null, null));

        (await _anon.PostAsJsonAsync("/api/auth/register-with-company", request))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);

        Guid companyId;
        await using (var db = NewDbContext())
        {
            companyId = await db.Companies
                .Where(c => c.Name == companyName)
                .Select(c => c.Id)
                .SingleAsync();
        }

        var intruderEmail = $"intruder-{Guid.NewGuid():N}@example.com";
        var join = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(intruderEmail, Password, "Intruder", companyId));
        join.StatusCode.Should().Be(HttpStatusCode.BadRequest,
            "an organization with an Owner is invitation-only");
        (await join.Content.ReadAsStringAsync()).Should().Contain("REGISTRATION_INVALID");

        await using var check = NewDbContext();
        (await check.DomainUsers.AnyAsync(u => u.Email == intruderEmail)).Should().BeFalse();
        (await check.OrganizationMemberships.AnyAsync(m => m.CompanyId == companyId
            && m.User != null && m.User.Email == intruderEmail)).Should().BeFalse();
    }

    [Fact]
    public async Task AuditLog_IsReadableOnlyByOrganizationAdmins()
    {
        var (_, ownerAuth) = await RegisterAsync();
        var (_, memberAuth) = await RegisterAsync();
        var (_, strangerAuth) = await RegisterAsync();
        var companyId = await SeedOrganizationAsync(ownerAuth.UserId);
        await AddOrganizationMemberAsync(companyId, memberAuth.UserId, OrganizationRole.Member);

        using var scope = _factory.Services.CreateScope();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

        (await audit.ListAsync(companyId, ownerAuth.UserId)).Should().NotBeNull();

        await FluentActions.Awaiting(() => audit.ListAsync(companyId, memberAuth.UserId))
            .Should().ThrowAsync<OrganizationException>()
            .Where(e => e.StatusCode == 403);
        await FluentActions.Awaiting(() => audit.ListAsync(companyId, strangerAuth.UserId))
            .Should().ThrowAsync<OrganizationException>()
            .Where(e => e.StatusCode == 403);
    }
}
