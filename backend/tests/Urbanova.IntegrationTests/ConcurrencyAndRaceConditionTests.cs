using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Urbanova.Application.Auth;
using Urbanova.Application.EngineeringFiles;
using Urbanova.Application.Projects;
using Urbanova.Domain.Entities;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Verifies application behavior under concurrent load and race conditions:
/// 1. Simultaneous refresh-token exchange races (single-use rotation invariant)
/// 2. Concurrent project updates with RowVersion (optimistic locking / lost update prevention)
/// 3. Concurrent duplicate file uploads (SHA-256 conflict handling)
/// 4. Concurrent deletion and retrieval (transactional clean outcomes, no 500s or deadlocks)
/// </summary>
[Collection(IntegrationDbCollection.Name)]
public sealed class ConcurrencyAndRaceConditionTests : IntegrationDbTestBase
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _anon = null!;

    public ConcurrencyAndRaceConditionTests(IntegrationDbFixture fixture) : base(fixture)
    {
    }

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        _factory = Factory;
        _anon = CreateClient();
    }

    public override async Task DisposeAsync()
    {
        _anon.Dispose();
        await base.DisposeAsync();
    }

    private static string UniqueEmail(string prefix) => $"{prefix}-{Guid.NewGuid():N}@urbanova.io";

    private async Task<(HttpClient Client, AuthResponse Auth)> RegisterAsync(string prefix = "concurrency")
    {
        var email = UniqueEmail(prefix);
        var res = await _anon.PostAsJsonAsync("/api/auth/register", new RegisterRequest(email, "Str0ng!Pass123", "Concurrency Co"));
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await res.Content.ReadFromJsonAsync<AuthResponse>())!;

        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    [Fact]
    public async Task Concurrent_RefreshToken_SimultaneousRequests_PreventsDoubleMinting()
    {
        // ARRANGE: Register user and get initial refresh token
        var (_, auth) = await RegisterAsync("rt-race");
        var token = auth.RefreshToken;

        // ACT: Dispatch two simultaneous refresh calls using the same token
        using var client1 = CreateClient();
        using var client2 = CreateClient();

        var task1 = client1.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(token));
        var task2 = client2.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(token));

        var responses = await Task.WhenAll(task1, task2);
        var status1 = responses[0].StatusCode;
        var status2 = responses[1].StatusCode;

        // ASSERT: Under race conditions, both requests must NEVER both succeed with 200 OK.
        // Exactly one may succeed and the other fails with 401 Unauthorized,
        // or reuse detection triggers and invalidates the token.
        var successCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        var unauthorizedCount = responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized);

        successCount.Should().BeInRange(0, 1, "at most one concurrent refresh request may succeed");
        (successCount + unauthorizedCount).Should().Be(2, "every response must be either OK or Unauthorized, never 500");
    }

    [Fact]
    public async Task Concurrent_ProjectUpdates_WithSameRowVersion_YieldsOneWinnerAndOneConflict()
    {
        // ARRANGE: Create project
        var (client, _) = await RegisterAsync("proj-race");
        var createRes = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "Initial Project Name",
            Description: "Initial Description",
            Site: new SiteInput("123 Street", 30.0, 31.0, null, "EPSG:4326", 1000.0)
        ));
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // ACT: Fire two concurrent updates with the same original RowVersion
        using var client1 = CreateClient();
        client1.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;
        using var client2 = CreateClient();
        client2.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;

        var update1 = new UpdateProjectRequest("Branch A Name", "Description A", "Active", null, project.RowVersion);
        var update2 = new UpdateProjectRequest("Branch B Name", "Description B", "Active", null, project.RowVersion);

        var task1 = client1.PutAsJsonAsync($"/api/projects/{project.Id}", update1);
        var task2 = client2.PutAsJsonAsync($"/api/projects/{project.Id}", update2);

        var responses = await Task.WhenAll(task1, task2);

        // ASSERT: Optimistic concurrency must allow exactly one winner and return 409 Conflict for the second
        var okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        var conflictCount = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);

        okCount.Should().Be(1, "exactly one concurrent update must succeed");
        conflictCount.Should().Be(1, "the losing concurrent update must receive 409 Conflict");
    }

    [Fact]
    public async Task Concurrent_DuplicateFileUploads_SameHash_YieldsOneCreatedAndOneConflict()
    {
        // ARRANGE: Create project
        var (client, _) = await RegisterAsync("file-race");
        var createRes = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "File Race Project",
            Description: "Testing duplicate uploads",
            Site: null
        ));
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        const string geoJsonContent = """
            {
              "type": "FeatureCollection",
              "features": [
                {
                  "type": "Feature",
                  "properties": { "name": "Race Feature" },
                  "geometry": { "type": "Point", "coordinates": [31.2, 30.1] }
                }
              ]
            }
            """;

        MultipartFormDataContent CreateMultipart()
        {
            var mp = new MultipartFormDataContent();
            var part = new ByteArrayContent(Encoding.UTF8.GetBytes(geoJsonContent));
            part.Headers.ContentType = new MediaTypeHeaderValue("application/geo+json");
            mp.Add(part, "file", "duplicate-race.geojson");
            return mp;
        }

        // ACT: Send two simultaneous upload requests of identical file content
        using var client1 = CreateClient();
        client1.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;
        using var client2 = CreateClient();
        client2.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;

        using var content1 = CreateMultipart();
        using var content2 = CreateMultipart();

        var task1 = client1.PostAsync($"/api/projects/{project.Id}/files", content1);
        var task2 = client2.PostAsync($"/api/projects/{project.Id}/files", content2);

        var responses = await Task.WhenAll(task1, task2);

        // ASSERT: Deduplication check / DB unique constraint must ensure only one file is saved,
        // and the duplicate returns 409 Conflict.
        var createdCount = responses.Count(r => r.StatusCode == HttpStatusCode.Created);
        var conflictCount = responses.Count(r => r.StatusCode == HttpStatusCode.Conflict);

        createdCount.Should().Be(1, "exactly one file upload must succeed with 201 Created");
        conflictCount.Should().Be(1, "the duplicate file upload must be rejected with 409 Conflict");
    }

    [Fact]
    public async Task Concurrent_ProjectDelete_And_Get_YieldsCleanOutcomesWithout500()
    {
        // ARRANGE: Create project
        var (client, _) = await RegisterAsync("del-race");
        var createRes = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest(
            Name: "Delete Race Project",
            Description: "Testing concurrent delete and get",
            Site: null
        ));
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = (await createRes.Content.ReadFromJsonAsync<ProjectResponse>())!;

        // ACT: Dispatch simultaneous DELETE and GET requests
        using var client1 = CreateClient();
        client1.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;
        using var client2 = CreateClient();
        client2.DefaultRequestHeaders.Authorization = client.DefaultRequestHeaders.Authorization;

        var deleteTask = client1.DeleteAsync($"/api/projects/{project.Id}");
        var getTask = client2.GetAsync($"/api/projects/{project.Id}");

        var responses = await Task.WhenAll(deleteTask, getTask);
        var deleteRes = responses[0];
        var getRes = responses[1];

        // ASSERT: Delete must succeed (204 or 200).
        // Get must either return 200 (if it finished before delete committed) or 404 (if it ran after).
        // Neither request should ever crash with 500 or cause a deadlock!
        deleteRes.StatusCode.Should().BeOneOf(HttpStatusCode.NoContent, HttpStatusCode.OK);
        getRes.StatusCode.Should().BeOneOf(HttpStatusCode.OK, HttpStatusCode.NotFound);
    }
}
