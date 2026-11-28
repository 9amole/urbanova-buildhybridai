using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Application.Companies;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Phase 13: company directory + user listing over HTTP against LocalDB.
/// </summary>
public sealed class CompaniesTests : IAsyncLifetime
{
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

    private async Task<HttpClient> AuthedAsync(string? companyId = null, string? email = null)
    {
        var res = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email ?? $"co-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null,
                companyId is null ? null : Guid.Parse(companyId)));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    [Fact]
    public async Task Company_Crud_RoundTrip()
    {
        var client = await AuthedAsync();

        var created = await client.PostAsJsonAsync("/api/companies",
            new CreateCompanyRequest("Acme", "Heat consultants"));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var company = (await created.Content.ReadFromJsonAsync<CompanyResponse>())!;
        company.Name.Should().Be("Acme");
        company.MemberCount.Should().Be(0);

        var list = await client.GetAsync("/api/companies");
        list.StatusCode.Should().Be(HttpStatusCode.OK);
        (await list.Content.ReadFromJsonAsync<List<CompanyResponse>>())!
            .Should().ContainSingle(c => c.Id == company.Id);

        var updated = await client.PutAsJsonAsync($"/api/companies/{company.Id}",
            new UpdateCompanyRequest("Acme v2", null));
        updated.StatusCode.Should().Be(HttpStatusCode.OK);

        var deleted = await client.DeleteAsync($"/api/companies/{company.Id}");
        deleted.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var gone = await client.GetAsync($"/api/companies/{company.Id}");
        gone.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Company_CreateInvalid_Returns400()
    {
        var client = await AuthedAsync();
        var res = await client.PostAsJsonAsync("/api/companies",
            new CreateCompanyRequest("", null));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Company_Anonymous_Returns401()
    {
        var res = await _anon.GetAsync("/api/companies");
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Register_WithCompany_LinksAndLists()
    {
        var owner = await AuthedAsync();
        var created = await owner.PostAsJsonAsync("/api/companies",
            new CreateCompanyRequest("Acme", null));
        var company = (await created.Content.ReadFromJsonAsync<CompanyResponse>())!;

        var email = $"member-{Guid.NewGuid():N}@example.com";
        var reg = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass1", "Member", company.Id));
        reg.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await reg.Content.ReadFromJsonAsync<AuthResponse>())!;
        auth.Company.Should().NotBeNull();
        auth.Company!.Id.Should().Be(company.Id);

        var meClient = _factory.CreateClient();
        meClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var me = await meClient.GetAsync("/api/auth/me");
        (await me.Content.ReadFromJsonAsync<CurrentUserResponse>())!.Company!.Name.Should().Be("Acme");

        var users = await owner.GetAsync("/api/users");
        users.StatusCode.Should().Be(HttpStatusCode.OK);
        var list = (await users.Content.ReadFromJsonAsync<List<DirectoryUserResponse>>())!;
        list.Where(u => u.Email == email).Should().ContainSingle()
            .Which.Company!.Id.Should().Be(company.Id);
        list.Should().Contain(u => u.Company == null);
    }

    [Fact]
    public async Task Register_UnknownCompany_Returns400()
    {
        var res = await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"ghost-{Guid.NewGuid():N}@example.com", "Str0ng!Pass1", null, Guid.NewGuid()));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Company_Delete_UnlinksMembers()
    {
        var owner = await AuthedAsync();
        var created = await owner.PostAsJsonAsync("/api/companies",
            new CreateCompanyRequest("Temp", null));
        var company = (await created.Content.ReadFromJsonAsync<CompanyResponse>())!;

        var email = $"unlink-{Guid.NewGuid():N}@example.com";
        await _anon.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass1", null, company.Id));

        (await owner.DeleteAsync($"/api/companies/{company.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        var users = await owner.GetAsync("/api/users");
        var list = (await users.Content.ReadFromJsonAsync<List<DirectoryUserResponse>>())!;
        list.Where(u => u.Email == email).Should().ContainSingle()
            .Which.Company.Should().BeNull();
    }
}
