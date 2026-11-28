using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Urbanova.Api.Controllers;
using Urbanova.Api.Workflow;
using Urbanova.Application.Common;

namespace Urbanova.UnitTests;

public sealed class WorkflowGatewayTests
{
    private sealed class Handler : HttpMessageHandler
    {
        public List<(string Path, string? Token, byte[] Body, string? ContentType)> Calls { get; } = [];
        public Func<HttpRequestMessage, int, HttpResponseMessage> Respond { get; set; } = (_, _) => Json("[]");
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.Parameter,
                request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct), request.Content?.Headers.ContentType?.ToString()));
            return Respond(request, Calls.Count);
        }
    }
    private sealed class Factory(Handler handler) : IHttpClientFactory
    { public HttpClient CreateClient(string name) => new(handler, false); }
    private sealed class User(Guid id) : ICurrentUserService
    { public Guid? UserId => id; public string? Email => "member@example.com"; }
    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private static WorkflowEngineClient Engine(Handler handler) => new(new Factory(handler),
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["AiEngine:BaseUrl"] = "https://engine.example", ["AiEngine:BridgeKey"] = new string('k', 48) }).Build(),
        new MemoryCache(new MemoryCacheOptions()));

    [Fact]
    public async Task ProvisionsSeparateAccountsAndCachesTokensWithoutExposingPasswords()
    {
        var handler = new Handler();
        var registered = new HashSet<string>();
        handler.Respond = (r, _) =>
        {
            if (!r.RequestUri!.AbsolutePath.StartsWith("/api/v1/auth/")) return Json("[]");
            var body = JsonDocument.Parse(handler.Calls[^1].Body).RootElement;
            var email = body.GetProperty("email").GetString()!;
            if (r.RequestUri.AbsolutePath.EndsWith("register")) { registered.Add(email); return Json("{}", HttpStatusCode.Created); }
            return registered.Contains(email) ? Json("{\"token\":\"engine-session\"}") : Json("{}", HttpStatusCode.Unauthorized);
        };
        var engine = Engine(handler);
        var first = Guid.NewGuid();
        using var a = await engine.Send(first, "GET", "projects", [], null, default);
        using var b = await engine.Send(first, "GET", "projects", [], null, default);
        using var c = await engine.Send(Guid.NewGuid(), "GET", "projects", [], null, default);
        registered.Should().HaveCount(2);
        handler.Calls.Count(r => r.Path.EndsWith("register")).Should().Be(2);
        handler.Calls.Where(r => r.Path == "/api/v1/projects").Should().OnlyContain(r => r.Token == "engine-session");
    }

    [Fact]
    public async Task RefreshesExpiredEngineSessionAndPreservesMultipartBytes()
    {
        var handler = new Handler();
        var loginCount = 0;
        var uploadCount = 0;
        handler.Respond = (r, _) => r.RequestUri!.AbsolutePath.EndsWith("login")
            ? Json($"{{\"token\":\"session-{++loginCount}\"}}")
            : ++uploadCount == 1 ? Json("{}", HttpStatusCode.Unauthorized) : Json("{\"id\":\"saved-file\"}", HttpStatusCode.Created);
        var engine = Engine(handler);
        var bytes = Encoding.UTF8.GetBytes("--boundary\r\nraw-file-data\r\n--boundary--");
        using var response = await engine.Send(Guid.NewGuid(), "POST", "projects/site/uploads", bytes,
            "multipart/form-data; boundary=boundary", default);
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        loginCount.Should().Be(2);
        handler.Calls.Where(c => c.Path.EndsWith("uploads")).Should().OnlyContain(c =>
            c.Body.SequenceEqual(bytes) && c.ContentType == "multipart/form-data; boundary=boundary");
    }

    [Fact]
    public async Task RelaysFailureStatusAndDownloadBytes()
    {
        var handler = new Handler();
        handler.Respond = (r, _) => r.RequestUri!.AbsolutePath.EndsWith("login")
            ? Json("{\"token\":\"session\"}") : Json("{\"detail\":\"Confirm location first\"}", HttpStatusCode.UnprocessableEntity);
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Body = new MemoryStream();
        context.Response.Body = new MemoryStream();
        var controller = new WorkflowController(Engine(handler), new User(Guid.NewGuid()))
        { ControllerContext = new ControllerContext { HttpContext = context } };
        await controller.Api("projects/site/analysis-runs", default);
        context.Response.StatusCode.Should().Be(422);
        Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()).Should().Contain("Confirm location first");

        byte[] pdf = [37, 80, 68, 70, 0, 255];
        handler.Respond = (_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(pdf) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            response.Content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = "report.pdf" };
            return response;
        };
        context.Response.Body = new MemoryStream();
        await controller.Api("reports/report/pdf", default);
        ((MemoryStream)context.Response.Body).ToArray().Should().Equal(pdf);
        context.Response.ContentType.Should().Be("application/pdf");
        context.Response.Headers.ContentDisposition.ToString().Should().Contain("report.pdf");
    }

    [Theory]
    [InlineData("auth/login")]
    [InlineData("auth/register")]
    [InlineData("../projects")]
    [InlineData("/projects")]
    public async Task RejectsAccountOperationsAndTraversal(string path)
    {
        var handler = new Handler();
        var controller = new WorkflowController(Engine(handler), new User(Guid.NewGuid()));
        (await controller.Api(path, default)).Should().BeOfType<BadRequestObjectResult>();
        handler.Calls.Should().BeEmpty();
    }

    [Fact]
    public void AdapterFailsClearlyOnIncompatibleEngineUi()
    {
        var adapt = () => WorkflowWebAssets.Adapt("app.js", "unrecognised version");
        adapt.Should().Throw<InvalidOperationException>();
        WorkflowWebAssets.Adapt("index.html", "<script src=\"app.js?v=1\"></script>")
            .Should().Contain("embedded.js");
    }

    [Fact]
    public async Task BrowserBridgeIsPackagedWithBackendAndContainsNoEngineCredentials()
    {
        var handler = new Handler();
        var controller = new WorkflowController(Engine(handler), new User(Guid.NewGuid()))
        { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var result = (ContentResult)await controller.Asset("embedded.js", default);
        result.Content.Should().Contain("event.source !== window.parent");
        result.Content.Should().Contain("event.origin !== workflowParentOrigin");
        result.Content.Should().NotContain("Bearer");
        handler.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task PublicGatewayDoesNotExposeProjectOrAccountEndpoints()
    {
        var handler = new Handler();
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        var controller = new WorkflowController(Engine(handler), new User(Guid.NewGuid()))
        { ControllerContext = new ControllerContext { HttpContext = context } };
        (await controller.Public("projects", default)).Should().BeOfType<NotFoundResult>();
        (await controller.Public("auth/me", default)).Should().BeOfType<NotFoundResult>();
        handler.Calls.Should().BeEmpty();
    }
}
