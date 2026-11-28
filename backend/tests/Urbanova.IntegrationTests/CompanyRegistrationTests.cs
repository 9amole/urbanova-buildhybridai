using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Urbanova.Application.Auth;
using Urbanova.Application.Companies;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Multi-step registration over HTTP: personal details (step 1) + company profile
/// (step 2) in one atomic call with VULN-001-neutral responses (one 202, never tokens),
/// plus the preserved legacy register paths (without company / with an existing companyId).
/// VULN-004: wizard accounts must redeem the emailed verification token before sign-in, so
/// <see cref="LoginAsync"/> verifies first (token read from the captured email); the gate
/// itself is covered by <c>EmailVerificationTests</c>.
/// Requires MSSQLLocalDB. Each test rebuilds Urbanova_Test via migrations; TestApp wires the
/// host at the DI level and verifies the resolved database before a test runs, so this suite
/// never targets Urbanova_Dev.
/// </summary>
public sealed class CompanyRegistrationTests : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private CountingPasswordHasher _passwordHasherProbe = null!;

    public async Task InitializeAsync()
    {
        // VULN-003: wrap the real configured hasher so tests can count PBKDF2 work per
        // request. Delegates unchanged — hashing and verification behave identically.
        // (Injected through TestApp's ConfigureTestServices hook, so it survives the
        // database-isolation re-registration.)
        _factory = await ExclusiveTestDatabase.ResetAndCreateFactoryAsync(
            configureTestServices: services => services.Replace(
            ServiceDescriptor.Singleton<IPasswordHasher<UrbanovaIdentityUser>>(sp =>
                new CountingPasswordHasher(new PasswordHasher<UrbanovaIdentityUser>(
                    sp.GetRequiredService<IOptions<PasswordHasherOptions>>())))));

        _passwordHasherProbe = (CountingPasswordHasher)_factory.Services
            .GetRequiredService<IPasswordHasher<UrbanovaIdentityUser>>();

        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@example.com";

    private static RegisterWithCompanyRequest NewRequest(
        string? email = null,
        string fullName = "Ada Lovelace",
        string password = "Str0ng!Pass1",
        string? confirmPassword = null,
        string? phoneNumber = "+1 555 010 2030",
        string role = "Engineer",
        string? linkedIn = null,
        string? companyName = null,
        string companyType = "Consulting Office",
        string companySize = "11-50",
        string industry = "Urban Planning",
        string country = "United Arab Emirates",
        string city = "Dubai",
        string? address = null,
        string? website = null,
        bool includeCompany = true) => new(
            fullName,
            email ?? UniqueEmail("wizard"),
            password,
            confirmPassword ?? password,
            phoneNumber,
            role,
            linkedIn,
            includeCompany
                ? new CompanyRegistrationRequest(
                    companyName ?? $"Firm {Guid.NewGuid():N}",
                    companyType, companySize, industry, country, city, address, website)
                : null!);

    private Task<HttpResponseMessage> PostAsync(RegisterWithCompanyRequest request) =>
        _client.PostAsJsonAsync("/api/auth/register-with-company", request);

    private TestEmailSink EmailSink => _factory.Services.GetRequiredService<TestEmailSink>();

    /// <summary>
    /// Wizard accounts cannot sign in until the emailed single-use token is redeemed
    /// (VULN-004), so this helper completes verification first (the token is read from the
    /// captured email) — these tests exercise registration/company behavior, not the gate.
    /// </summary>
    private async Task<AuthResponse> LoginAsync(string email, string password)
    {
        var message = await EmailSink.WaitForMessageAsync(m => m.To == email);
        var token = TestEmailSink.ExtractVerificationToken(message);
        var verify = await _client.PostAsJsonAsync("/api/auth/verify-email", new VerifyEmailRequest(token));
        verify.StatusCode.Should().Be(HttpStatusCode.OK, "the captured verification token must redeem");

        var res = await _client.PostAsJsonAsync("/api/auth/login", new LoginRequest(email, password));
        res.StatusCode.Should().Be(HttpStatusCode.OK, "registered credentials must sign in via login");
        return (await res.Content.ReadFromJsonAsync<AuthResponse>())!;
    }

    private async Task<CurrentUserResponse> GetMeAsync(string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var res = await _client.SendAsync(request);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<CurrentUserResponse>())!;
    }

    private async Task<CompanyResponse> GetCompanyAsync(string accessToken, Guid id)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/companies/{id}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var res = await _client.SendAsync(request);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await res.Content.ReadFromJsonAsync<CompanyResponse>())!;
    }

    private AppDbContext NewDbContext() =>
        _factory.Services.CreateScope().ServiceProvider.GetRequiredService<AppDbContext>();

    [Fact]
    public async Task RegisterWithCompany_CreatesAccountCompanyAndLink()
    {
        var request = NewRequest(website: "https://greenline.example.com");
        var res = await PostAsync(request);
        res.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // VULN-001: the endpoint never hands out tokens or a session...
        (await res.Content.ReadAsStringAsync())
            .Should().NotContain("accessToken").And.NotContain("refreshToken");

        // ...but the account is real: login issues the credentials.
        var login = await LoginAsync(request.Email, request.Password);
        login.Company.Should().NotBeNull("login echoes the company linked by registration");
        login.Company!.Name.Should().Be(request.Company.Name);

        // /me exposes the personal profile, the profile role and the company link.
        var me = await GetMeAsync(login.AccessToken);
        me.DisplayName.Should().Be("Ada Lovelace");
        me.Role.Should().Be("Engineer");
        me.PhoneNumber.Should().Be("+1 555 010 2030");
        me.Company!.Id.Should().Be(login.Company.Id);

        // The company carries the full profile and lists the new member.
        var company = await GetCompanyAsync(login.AccessToken, login.Company.Id);
        company.CompanyType.Should().Be("Consulting Office");
        company.CompanySize.Should().Be("11-50");
        company.Industry.Should().Be("Urban Planning");
        company.Country.Should().Be("United Arab Emirates");
        company.City.Should().Be("Dubai");
        company.Website.Should().Be("https://greenline.example.com");
        company.MemberCount.Should().Be(1);
    }

    [Fact]
    public async Task RegisterWithCompany_CanonicalizesAllowedValues()
    {
        var request = NewRequest(
            role: "engineer",
            companyType: "consulting office",
            companySize: "200+",
            industry: "urban planning");
        (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var login = await LoginAsync(request.Email, request.Password);
        var me = await GetMeAsync(login.AccessToken);
        me.Role.Should().Be("Engineer", "allowed values are stored in canonical display form");

        var company = await GetCompanyAsync(login.AccessToken, login.Company!.Id);
        company.CompanyType.Should().Be("Consulting Office");
    }

    [Fact]
    public async Task RegisterWithCompany_NewVsExistingEmail_ResponsesAreIndistinguishable()
    {
        // VULN-001 regression: the SAME payload sent twice (new email, then already
        // registered email) must yield byte-identical responses — status, body, structure.
        var request = NewRequest();

        var freshRes = await PostAsync(request);
        var duplicateRes = await PostAsync(request);

        freshRes.StatusCode.Should().Be(HttpStatusCode.Accepted);
        duplicateRes.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var freshBody = await freshRes.Content.ReadAsStringAsync();
        var duplicateBody = await duplicateRes.Content.ReadAsStringAsync();
        duplicateBody.Should().Be(freshBody,
            "an already-registered email must be indistinguishable from a new one");
        duplicateRes.Content.Headers.ContentType.Should().Be(freshRes.Content.Headers.ContentType);

        // No tokens and no authenticated session in either response.
        freshBody.Should().NotContain("accessToken").And.NotContain("refreshToken")
            .And.NotContain("expiresAtUtc");
        freshRes.Headers.Contains("Set-Cookie").Should().BeFalse();
        duplicateRes.Headers.Contains("Set-Cookie").Should().BeFalse();

        // The duplicate attempt leaves no side effects: one account, one company row.
        await using var db = NewDbContext();
        (await db.DomainUsers.CountAsync(u => u.Email == request.Email)).Should().Be(1);
        (await db.Companies.CountAsync(c => c.Name == request.Company.Name)).Should().Be(1);
    }

    [Fact]
    public async Task RegisterWithCompany_DuplicateEmail_PaysTheSamePasswordHashWorkAsFresh()
    {
        // VULN-003 regression: the duplicate path burns a discarded dummy PBKDF2 hash, so a
        // request's CPU cost no longer separates new from already-registered emails. Parity
        // is asserted by counting hasher invocations — never by wall-clock timing.
        var request = NewRequest();

        _passwordHasherProbe.Reset();
        var freshRes = await PostAsync(request);
        var freshHashCalls = _passwordHasherProbe.HashCalls;

        _passwordHasherProbe.Reset();
        var duplicateRes = await PostAsync(request);
        var duplicateHashCalls = _passwordHasherProbe.HashCalls;

        freshRes.StatusCode.Should().Be(HttpStatusCode.Accepted);
        duplicateRes.StatusCode.Should().Be(HttpStatusCode.Accepted);

        freshHashCalls.Should().Be(1,
            "a fresh registration hashes the password exactly once (inside CreateAsync) — no wasted work");
        duplicateHashCalls.Should().Be(1,
            "the duplicate path must perform the dummy hash (VULN-003 timing equalization)");

        await using var db = NewDbContext();
        var registeredId = await db.Users
            .Where(u => u.Email == request.Email).Select(u => u.Id).SingleAsync();
        _passwordHasherProbe.LastHashedUserId.Should().Be(registeredId,
            "the dummy hash must run against the already-registered user's context");
    }

    [Fact]
    public async Task RegisterWithCompany_WeakPassword_Returns400_WithNoPartialState()
    {
        // Long enough for the API validator, rejected by the Identity strength policy:
        // the company insert must roll back with the failed account creation.
        var request = NewRequest(password: "abcdefgh");
        var res = await PostAsync(request);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // VULN-001: the password profile is checked BEFORE the email lookup, so the same
        // weak-password payload fails identically for an already-registered email (a 202
        // here while a fresh email returns 400 would be an enumeration oracle).
        var registered = NewRequest();
        (await PostAsync(registered)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var existingRes = await PostAsync(NewRequest(email: registered.Email, password: "abcdefgh"));
        existingRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var freshDoc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        using var existingDoc = JsonDocument.Parse(await existingRes.Content.ReadAsStringAsync());
        freshDoc.RootElement.GetProperty("code").GetString().Should().Be("REGISTRATION_INVALID");
        existingDoc.RootElement.GetProperty("code").GetString().Should().Be("REGISTRATION_INVALID");
        existingDoc.RootElement.GetProperty("detail").GetString().Should().Be(
            freshDoc.RootElement.GetProperty("detail").GetString(),
            "the same weak password must fail identically for new and existing emails");

        // No partial state: no company row, no account and no OTP challenge for the
        // weak-password attempt. The successful registration in this test owns exactly one.
        await using var db = NewDbContext();
        (await db.Companies.AnyAsync(c => c.Name == request.Company.Name)).Should().BeFalse();
        (await db.DomainUsers.AnyAsync(u => u.Email == request.Email)).Should().BeFalse();
        (await db.DomainUsers.CountAsync(u => u.Email == registered.Email)).Should().Be(1);
        (await db.EmailOtpChallenges.CountAsync()).Should().Be(1,
            "only the successful registration creates an OTP challenge");
    }

    [Fact]
    public async Task RegisterWithCompany_MissingRequiredFields_Return400()
    {
        var cases = new[]
        {
            NewRequest(fullName: ""),
            NewRequest(role: ""),
            NewRequest(includeCompany: false, companyName: "Ignored"),
            NewRequest(country: ""),
            NewRequest(city: ""),
        };
        foreach (var request in cases)
            (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RegisterWithCompany_InvalidEnumValues_Return400()
    {
        var cases = new[]
        {
            NewRequest(role: "Astronaut"),
            NewRequest(companyType: "Bakery"),
            NewRequest(companySize: "500+"),
            NewRequest(industry: "Space"),
        };
        foreach (var request in cases)
            (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RegisterWithCompany_InvalidEmailOrWebsite_Return400()
    {
        (await PostAsync(NewRequest(email: "not-an-email"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(NewRequest(website: "notaurl"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await PostAsync(NewRequest(website: "ftp://example.com"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task RegisterWithCompany_ValidationFailures_IdenticalForNewAndExistingEmail()
    {
        // Request-shape validation runs before the email lookup, so invalid payloads fail
        // the same way whether or not the email is already registered (VULN-001).
        var registered = NewRequest();
        (await PostAsync(registered)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        foreach (var (freshPayload, existingPayload) in new[]
        {
            (NewRequest(role: "Astronaut"), NewRequest(email: registered.Email, role: "Astronaut")),
            (NewRequest(fullName: ""), NewRequest(email: registered.Email, fullName: "")),
        })
        {
            var freshRes = await PostAsync(freshPayload);
            var existingRes = await PostAsync(existingPayload);
            freshRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            existingRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

            using var freshDoc = JsonDocument.Parse(await freshRes.Content.ReadAsStringAsync());
            using var existingDoc = JsonDocument.Parse(await existingRes.Content.ReadAsStringAsync());
            existingDoc.RootElement.GetProperty("errors").GetRawText().Should().Be(
                freshDoc.RootElement.GetProperty("errors").GetRawText(),
                "validation errors must not depend on email existence");
        }
    }

    [Fact]
    public async Task RegisterWithCompany_PhoneAndAddressOptional()
    {
        var request = NewRequest(phoneNumber: null, address: null);
        (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var login = await LoginAsync(request.Email, request.Password);
        var me = await GetMeAsync(login.AccessToken);
        me.PhoneNumber.Should().BeNull();

        var company = await GetCompanyAsync(login.AccessToken, login.Company!.Id);
        company.Address.Should().BeNull();
    }

    [Fact]
    public async Task RegisterWithCompany_DuplicateCompanyName_Allowed()
    {
        // Matches the current directory behavior (no unique Name constraint): two firms
        // with the same name are distinct companies.
        var companyName = $"Same Firm {Guid.NewGuid():N}";
        var firstRequest = NewRequest(companyName: companyName);
        var secondRequest = NewRequest(companyName: companyName);
        (await PostAsync(firstRequest)).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await PostAsync(secondRequest)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var a = await GetMeAsync((await LoginAsync(firstRequest.Email, firstRequest.Password)).AccessToken);
        var b = await GetMeAsync((await LoginAsync(secondRequest.Email, secondRequest.Password)).AccessToken);
        a.Company!.Id.Should().NotBe(b.Company!.Id);
    }

    [Fact]
    public async Task Register_WithoutCompany_StillWorks()
    {
        var email = UniqueEmail("legacy");
        var res = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(email, "Str0ng!Pass1", "Legacy User"));
        res.StatusCode.Should().Be(HttpStatusCode.Created);

        var body = await res.Content.ReadFromJsonAsync<AuthResponse>();
        body!.Company.Should().BeNull();

        var me = await GetMeAsync(body.AccessToken);
        me.Company.Should().BeNull();
        me.Role.Should().BeNull("the legacy flow carries no profile role");
    }

    [Fact]
    public async Task Register_WithExistingCompanyId_LinksUser()
    {
        // Owner creates a company through the directory.
        var ownerEmail = UniqueEmail("owner");
        var ownerRes = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(ownerEmail, "Str0ng!Pass1", "Owner"));
        var owner = await ownerRes.Content.ReadFromJsonAsync<AuthResponse>();

        using var companyRequest = new HttpRequestMessage(HttpMethod.Post, "/api/companies")
        {
            Content = JsonContent.Create(new CreateCompanyRequest($"Existing Firm {Guid.NewGuid():N}", null)),
        };
        companyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner!.AccessToken);
        var companyRes = await _client.SendAsync(companyRequest);
        companyRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var company = await companyRes.Content.ReadFromJsonAsync<CompanyResponse>();

        // A new user links to the EXISTING company via companyId (pre-multi-step behavior).
        var memberEmail = UniqueEmail("member");
        var memberRes = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(memberEmail, "Str0ng!Pass1", "Member", company!.Id));
        memberRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var member = await memberRes.Content.ReadFromJsonAsync<AuthResponse>();
        member!.Company.Should().NotBeNull();
        member.Company!.Id.Should().Be(company.Id);
    }

    [Fact]
    public async Task Register_WithUnknownCompanyId_Returns400RegistrationInvalid()
    {
        var res = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(UniqueEmail("ghost"), "Str0ng!Pass1", "Ghost", Guid.NewGuid()));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await res.Content.ReadAsStringAsync()).Should().Contain("REGISTRATION_INVALID");
    }

    // --- PR #1: registration profile alignment (confirmPassword, linkedIn, value catalogs) ---

    [Fact]
    public async Task RegisterWithCompany_LinkedIn_IsPersistedCanonicallyAndReturnedByMe()
    {
        var request = NewRequest(linkedIn: "  https://WWW.LINKEDIN.COM/in/Ana-Silva/  ");
        (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var login = await LoginAsync(request.Email, request.Password);
        var me = await GetMeAsync(login.AccessToken);
        me.LinkedIn.Should().Be("https://www.linkedin.com/in/Ana-Silva");

        await using var db = NewDbContext();
        (await db.DomainUsers.SingleAsync(u => u.Email == request.Email))
            .LinkedInUrl.Should().Be("https://www.linkedin.com/in/Ana-Silva");

        // The public JSON exposes the additive linkedIn field only — never the internal name.
        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        var raw = await (await _client.SendAsync(meRequest)).Content.ReadAsStringAsync();
        raw.Should().Contain("\"linkedIn\"").And.NotContain("LinkedInUrl");
    }

    [Fact]
    public async Task RegisterWithCompany_LinkedInOptional_BlankOrMissingStaysNull()
    {
        foreach (var linkedIn in new string?[] { null, "", "   " })
        {
            var request = NewRequest(linkedIn: linkedIn);
            (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.Accepted);

            await using var db = NewDbContext();
            (await db.DomainUsers.SingleAsync(u => u.Email == request.Email))
                .LinkedInUrl.Should().BeNull("blank LinkedIn input means the profile is absent");
        }
    }

    [Fact]
    public async Task RegisterWithCompany_WithoutLinkedIn_MeReturnsNullLinkedIn()
    {
        var request = NewRequest(linkedIn: null);
        (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var login = await LoginAsync(request.Email, request.Password);
        (await GetMeAsync(login.AccessToken)).LinkedIn.Should().BeNull();
    }

    [Fact]
    public async Task RegisterWithCompany_InvalidLinkedIn_Returns400Problem_WithNoPartialState()
    {
        string[] invalid =
        [
            "http://www.linkedin.com/in/ana-silva",
            "https://example.com/in/ana-silva",
            "https://www.linkedin.com/company/urbanova",
            "https://www.linkedin.com/in/ana-silva?trk=profile",
            "ana-silva",
        ];

        var emails = new List<string>();
        foreach (var linkedIn in invalid)
        {
            var request = NewRequest(linkedIn: linkedIn);
            emails.Add(request.Email);

            var res = await PostAsync(request);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            res.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
            doc.RootElement.GetProperty("instance").GetString().Should().Be("/api/auth/register-with-company");
            doc.RootElement.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
            var errors = doc.RootElement.GetProperty("errors");
            errors.TryGetProperty("LinkedIn", out var linkedInErrors).Should().BeTrue();
            linkedInErrors[0].GetString().Should().Be("LinkedIn must be a valid HTTPS personal profile URL.");
        }

        await using var db = NewDbContext();
        (await db.DomainUsers.AnyAsync(u => emails.Contains(u.Email))).Should().BeFalse();
        (await db.EmailVerificationTokens.AnyAsync()).Should().BeFalse();
        (await db.EmailOtpChallenges.AnyAsync()).Should().BeFalse();
        (await db.Companies.AnyAsync()).Should().BeFalse();
        await Task.Delay(150);
        EmailSink.Snapshot().Should().NotContain(m => emails.Contains(m.To));
    }

    [Fact]
    public async Task RegisterWithCompany_PasswordConfirmationMismatch_Returns400_WithNoPartialState()
    {
        var request = NewRequest(confirmPassword: "Str0ng!Pass2");
        var res = await PostAsync(request);
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        res.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var raw = await res.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        doc.RootElement.GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
        doc.RootElement.GetProperty("title").GetString().Should().Be("VALIDATION_FAILED");
        doc.RootElement.GetProperty("instance").GetString().Should().Be("/api/auth/register-with-company");
        doc.RootElement.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        var errors = doc.RootElement.GetProperty("errors");
        errors.TryGetProperty("ConfirmPassword", out var confirmErrors).Should().BeTrue();
        confirmErrors[0].GetString().Should().Be("Password confirmation does not match.");

        // Passwords never echo back, and no stack trace or internals leak.
        raw.Should().NotContain("Str0ng!Pass1").And.NotContain("Str0ng!Pass2")
            .And.NotContain("Exception").And.NotContain("StackTrace");

        await using var db = NewDbContext();
        (await db.DomainUsers.AnyAsync(u => u.Email == request.Email)).Should().BeFalse();
        (await db.Companies.AnyAsync(c => c.Name == request.Company.Name)).Should().BeFalse();
        (await db.EmailVerificationTokens.AnyAsync()).Should().BeFalse();
        (await db.EmailOtpChallenges.AnyAsync()).Should().BeFalse();
        await Task.Delay(150);
        EmailSink.Snapshot().Should().BeEmpty("a rejected registration must never enqueue email");
    }

    [Fact]
    public async Task Register_LegacyValidation_KeepsBehavior_AndCarriesProblemEnvelope()
    {
        var res = await _client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("not-an-email", "Str0ng!Pass1", "Ada"));
        res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        res.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var raw = await res.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        doc.RootElement.GetProperty("code").GetString().Should().Be("VALIDATION_FAILED");
        doc.RootElement.GetProperty("traceId").GetString().Should().NotBeNullOrWhiteSpace();
        doc.RootElement.GetProperty("instance").GetString().Should().Be("/api/auth/register");
        doc.RootElement.GetProperty("errors").TryGetProperty("Email", out _).Should().BeTrue();
        raw.Should().NotContain("Str0ng!Pass1");
    }

    [Fact]
    public async Task RegisterWithCompany_OfferedValues_PersistCanonically()
    {
        var request = NewRequest(
            role: "site engineer",
            companyType: "engineering firm",
            industry: "construction");
        (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var login = await LoginAsync(request.Email, request.Password);
        (await GetMeAsync(login.AccessToken)).Role.Should().Be("Site Engineer");

        var company = await GetCompanyAsync(login.AccessToken, login.Company!.Id);
        company.CompanyType.Should().Be("Engineering Firm");
        company.Industry.Should().Be("Construction");
    }

    [Fact]
    public async Task RegisterWithCompany_OtherValue_PersistsExactlyOther()
    {
        var request = NewRequest(role: "other", companyType: "other", industry: "other");
        (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var login = await LoginAsync(request.Email, request.Password);
        (await GetMeAsync(login.AccessToken)).Role.Should().Be("Other");

        var company = await GetCompanyAsync(login.AccessToken, login.Company!.Id);
        company.CompanyType.Should().Be("Other");
        company.Industry.Should().Be("Other");
    }

    [Fact]
    public async Task RegisterWithCompany_LegacyValues_StayAcceptedUnchanged()
    {
        var request = NewRequest(
            role: "engineer",
            companyType: "architecture firm",
            industry: "architecture & engineering");
        (await PostAsync(request)).StatusCode.Should().Be(HttpStatusCode.Accepted);

        var login = await LoginAsync(request.Email, request.Password);
        (await GetMeAsync(login.AccessToken)).Role.Should().Be("Engineer");

        var company = await GetCompanyAsync(login.AccessToken, login.Company!.Id);
        company.CompanyType.Should().Be("Architecture Firm");
        company.Industry.Should().Be("Architecture & Engineering",
            "legacy values stay accepted and are never remapped");
    }

    [Fact]
    public async Task RegisterWithCompany_UnknownValues_Return400_WithNoPartialState()
    {
        var requests = new[]
        {
            NewRequest(role: "Astronaut"),
            NewRequest(companyType: "Bakery"),
            NewRequest(companySize: "500+"),
            NewRequest(industry: "Space"),
        };

        foreach (var request in requests)
        {
            var res = await PostAsync(request);
            res.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await res.Content.ReadAsStringAsync()).Should().Contain("VALIDATION_FAILED");
        }

        var emails = requests.Select(r => r.Email).ToArray();
        await using var db = NewDbContext();
        (await db.DomainUsers.AnyAsync(u => emails.Contains(u.Email))).Should().BeFalse();
        (await db.EmailVerificationTokens.AnyAsync()).Should().BeFalse();
        (await db.EmailOtpChallenges.AnyAsync()).Should().BeFalse();
        (await db.Companies.AnyAsync()).Should().BeFalse();
    }

    /// <summary>
    /// VULN-003 test probe: delegates to the real configured hasher (hashing/verification
    /// behavior unchanged) while counting PBKDF2 invocations, so tests can assert the
    /// duplicate-email path pays the same hashing work as a fresh registration without
    /// wall-clock assertions. Captures no password material — only the hashed user's id.
    /// </summary>
    private sealed class CountingPasswordHasher(PasswordHasher<UrbanovaIdentityUser> inner)
        : IPasswordHasher<UrbanovaIdentityUser>
    {
        private int _hashCalls;

        public int HashCalls => Volatile.Read(ref _hashCalls);
        public Guid? LastHashedUserId { get; private set; }

        public void Reset()
        {
            Interlocked.Exchange(ref _hashCalls, 0);
            LastHashedUserId = null;
        }

        public string HashPassword(UrbanovaIdentityUser user, string password)
        {
            Interlocked.Increment(ref _hashCalls);
            LastHashedUserId = user.Id;
            return inner.HashPassword(user, password);
        }

        public PasswordVerificationResult VerifyHashedPassword(
            UrbanovaIdentityUser user, string hashedPassword, string providedPassword) =>
            inner.VerifyHashedPassword(user, hashedPassword, providedPassword);
    }
}
