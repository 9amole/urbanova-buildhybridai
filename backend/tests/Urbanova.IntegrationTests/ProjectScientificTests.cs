using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Urbanova.Application.Auth;
using Urbanova.Application.Projects;

namespace Urbanova.IntegrationTests;

[Collection(IntegrationDbCollection.Name)]
public sealed class ProjectScientificTests(IntegrationDbFixture fixture) : IntegrationDbTestBase(fixture)
{
    private sealed class EngineHandler : HttpMessageHandler, IHttpClientFactory
    {
        public JsonObject? Remote { get; set; }
        public JsonObject? LastPatch { get; private set; }
        public int Created { get; private set; }
        public int Calls { get; private set; }
        public bool Offline { get; set; }
        public byte[]? UploadBody { get; private set; }
        public string? UploadContentType { get; private set; }
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls++;
            if (Offline) throw new HttpRequestException("Test provider offline");
            var path = r.RequestUri!.AbsolutePath;
            JsonNode body;
            if (path.EndsWith("/auth/login")) body = new JsonObject { ["token"] = "isolated-engine-token" };
            else if (path.EndsWith("/uploads"))
            {
                UploadBody = r.Content is null ? [] : await r.Content.ReadAsByteArrayAsync(ct);
                UploadContentType = r.Content?.Headers.ContentType?.ToString();
                body = new JsonObject { ["file"] = new JsonObject { ["id"] = "file_test" } };
            }
            else if (path == "/api/v1/projects" && r.Method == HttpMethod.Get)
                body = Remote is null ? new JsonArray() : new JsonArray(Remote.DeepClone());
            else if (path == "/api/v1/projects" && r.Method == HttpMethod.Post)
            {
                Created++;
                Remote = JsonNode.Parse(await r.Content!.ReadAsStringAsync(ct))!.AsObject();
                Remote["id"] = "prj_scientific_test";
                Remote["location_confirmed"] = false;
                body = new JsonObject { ["project"] = Remote.DeepClone() };
            }
            else if (r.Method == HttpMethod.Patch)
            {
                LastPatch = JsonNode.Parse(await r.Content!.ReadAsStringAsync(ct))!.AsObject();
                foreach (var item in LastPatch) Remote![item.Key] = item.Value?.DeepClone();
                body = new JsonObject { ["project"] = Remote!.DeepClone() };
            }
            else body = new JsonObject { ["project"] = Remote!.DeepClone() };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        }
    }

    private static async Task<AuthResponse> SignIn(HttpClient client)
    {
        var registration = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest($"science-{Guid.NewGuid():N}@example.com", "Str0ng!Pass123", "Science test"));
        registration.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await registration.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return auth;
    }

    private static async Task<ProjectResponse> Create(HttpClient client, bool site = true)
    {
        var r = await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Saved before science", null,
            site ? new SiteInput(null,30.12,31.85,"{\"type\":\"Polygon\",\"coordinates\":[[[31.849,30.119],[31.851,30.119],[31.851,30.121],[31.849,30.121],[31.849,30.119]]]}","EPSG:4326",null) : null,
            "mixed_use", "[\"surface_heat\",\"vegetation\"]", true));
        r.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await r.Content.ReadFromJsonAsync<ProjectResponse>())!;
    }

    /// <summary>
    /// PR-1A quarantines the legacy bridge, including scientific sync. These tests exercise the
    /// retained code path, so they explicitly re-enable the surface with a dedicated credential —
    /// never by falling back to Jwt:Key.
    /// </summary>
    private WebApplicationFactory<Program> EngineFactory(EngineHandler engine) =>
        Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Integration:Surfaces:LegacyWorkflowBridge"] = "true",
                    ["AiEngine:BaseUrl"] = "https://engine.example",
                    ["AiEngine:BridgeKey"] = new string('b', 48),
                }));
            builder.ConfigureTestServices(services =>
                services.AddSingleton<IHttpClientFactory>(engine));
        });

    [Fact]
    public async Task MultipartUploadSurvivesActualMvcModelBindingWithFileAndCategory()
    {
        var engine = new EngineHandler();
        using var factory = EngineFactory(engine);
        using var client = factory.CreateClient(); await SignIn(client);
        using var form = new MultipartFormDataContent("workflow-regression-boundary");
        form.Add(new StringContent("urban_plan"), "category");
        form.Add(new StringContent("replace"), "plan_mode");
        form.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("{\"type\":\"FeatureCollection\",\"features\":[]}")), "file", "plan.geojson");
        var response = await client.PostAsync("/api/workflow/projects/prj_upload_test/uploads",form);
        response.StatusCode.Should().Be(HttpStatusCode.OK,await response.Content.ReadAsStringAsync());
        engine.UploadBody.Should().NotBeNullOrEmpty("MVC must not consume the multipart body before the gateway forwards it");
        var text = Encoding.UTF8.GetString(engine.UploadBody!);
        text.Should().Contain("urban_plan").And.Contain("plan.geojson").And.Contain("FeatureCollection");
        engine.UploadContentType.Should().Contain("multipart/form-data").And.Contain("workflow-regression-boundary");
    }

    [Fact]
    public async Task SqlCatalogPersistsBeforeScience_ThenConnectionIsDurableAndIdempotent()
    {
        var engine = new EngineHandler();
        using var factory = EngineFactory(engine);
        using var client = factory.CreateClient(); await SignIn(client);
        var project = await Create(client);
        engine.Calls.Should().Be(0);
        project.ScientificProjectId.Should().BeNull();
        var list = (await client.GetFromJsonAsync<PagedResult<ProjectResponse>>("/api/projects"))!;
        list.Items.Should().ContainSingle(p => p.Id == project.Id && p.SyntheticData);
        var sync = await client.PostAsync($"/api/projects/{project.Id}/scientific/sync", null);
        sync.StatusCode.Should().Be(HttpStatusCode.OK, await sync.Content.ReadAsStringAsync());
        var saved = (await client.GetFromJsonAsync<ProjectResponse>($"/api/projects/{project.Id}"))!;
        saved.ScientificProjectId.Should().Be("prj_scientific_test");
        saved.Site!.Latitude.Should().Be(30.12);
        engine.Remote!["objectives"]!.AsArray().Should().HaveCount(2);
        engine.Remote["synthetic_data"]!.GetValue<bool>().Should().BeTrue();
        (await client.PostAsync($"/api/projects/{project.Id}/scientific/sync", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        engine.Created.Should().Be(1);
        engine.LastPatch!.ContainsKey("latitude").Should().BeFalse("unchanged locations must not reset confirmation");
        engine.LastPatch.ContainsKey("boundary").Should().BeFalse();
    }

    [Fact]
    public async Task ProviderOutageKeepsSqlDraftAndAnotherUserCannotConnectIt()
    {
        var engine = new EngineHandler { Offline = true };
        using var factory = EngineFactory(engine);
        using var owner = factory.CreateClient(); await SignIn(owner);
        var project = await Create(owner);
        (await owner.PostAsync($"/api/projects/{project.Id}/scientific/sync",null)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await owner.GetFromJsonAsync<ProjectResponse>($"/api/projects/{project.Id}"))!.ScientificProjectId.Should().BeNull();
        using var stranger = factory.CreateClient(); await SignIn(stranger);
        var calls = engine.Calls;
        (await stranger.PostAsync($"/api/projects/{project.Id}/scientific/sync",null)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        engine.Calls.Should().Be(calls);
    }

    [Fact]
    public async Task DraftWithoutCoordinatesNeverCallsScientificService()
    {
        var engine = new EngineHandler();
        using var factory = EngineFactory(engine);
        using var client = factory.CreateClient(); await SignIn(client);
        var project = await Create(client, false);
        (await client.PostAsync($"/api/projects/{project.Id}/scientific/sync",null)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        engine.Calls.Should().Be(0);
    }

    [Fact]
    public async Task RecoversExistingRemoteProjectAfterInterruptedSqlLinkSave()
    {
        var engine = new EngineHandler();
        using var factory = EngineFactory(engine);
        using var client = factory.CreateClient(); await SignIn(client);
        var project = await Create(client);
        engine.Remote = new JsonObject { ["id"]="prj_recovered", ["description"]=$"[urbanova-backend:{project.Id:D}]", ["latitude"]=30.12,["longitude"]=31.85,
            ["boundary"]=JsonNode.Parse(project.Site!.BoundaryGeoJson!) };
        var sync = await client.PostAsync($"/api/projects/{project.Id}/scientific/sync",null);
        sync.StatusCode.Should().Be(HttpStatusCode.OK,await sync.Content.ReadAsStringAsync());
        engine.Created.Should().Be(0);
        (await client.GetFromJsonAsync<ProjectResponse>($"/api/projects/{project.Id}"))!.ScientificProjectId.Should().Be("prj_recovered");
    }
}
