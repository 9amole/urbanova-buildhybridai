using System.Reflection;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Urbanova.Api.Controllers;
using Urbanova.Api.Integration;

namespace Urbanova.UnitTests;

/// <summary>
/// PR-1A quarantine boundary: a disabled surface must answer 404 before any work happens, an
/// unknown surface must fail closed, and enabling a surface must still require its dedicated
/// transport settings at startup.
/// </summary>
public sealed class QuarantineBoundaryTests
{
    [Fact]
    public async Task DisabledSurface_StopsTheRequestWithNotFound()
    {
        var called = false;
        var middleware = Middleware(new IntegrationSurfaceOptions(), () => called = true);
        var context = Context(new QuarantinedSurfaceAttribute(IntegrationSurfaces.RawAiProxy));

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        called.Should().BeFalse();
    }

    [Fact]
    public async Task EnabledSurface_ReachesTheRestOfThePipeline()
    {
        var called = false;
        var middleware = Middleware(
            new IntegrationSurfaceOptions { RawAiProxy = true }, () => called = true);
        var context = Context(new QuarantinedSurfaceAttribute(IntegrationSurfaces.RawAiProxy));

        await middleware.InvokeAsync(context);

        called.Should().BeTrue();
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task UnknownSurface_FailsClosed()
    {
        var called = false;
        var middleware = Middleware(new IntegrationSurfaceOptions(), () => called = true);
        var context = Context(new QuarantinedSurfaceAttribute("NotAKnownSurface"));

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        called.Should().BeFalse();
    }

    [Fact]
    public async Task UnmarkedEndpoint_IsUntouched()
    {
        var called = false;
        var middleware = Middleware(new IntegrationSurfaceOptions(), () => called = true);
        var context = new DefaultHttpContext();
        context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(), "unmarked"));

        await middleware.InvokeAsync(context);

        called.Should().BeTrue();
    }

    [Theory]
    [InlineData(typeof(AiController), IntegrationSurfaces.RawAiProxy)]
    [InlineData(typeof(DetectiveController), IntegrationSurfaces.Detective)]
    [InlineData(typeof(WorkflowController), IntegrationSurfaces.LegacyWorkflowBridge)]
    public void QuarantinedController_IsMarkedAndHiddenFromOpenApi(Type controller, string surface)
    {
        controller.GetCustomAttributes(typeof(QuarantinedSurfaceAttribute), inherit: true)
            .Cast<QuarantinedSurfaceAttribute>()
            .Should().Contain(attribute => attribute.Surface == surface);

        controller.GetCustomAttribute<ApiExplorerSettingsAttribute>(inherit: true)!
            .IgnoreApi.Should().BeTrue(
                "disabled raw proxy routes must not be advertised by OpenAPI");
    }

    [Fact]
    public void AllSurfacesDisabled_PassesValidation()
    {
        Validate(new IntegrationSurfaceOptions(), new Dictionary<string, string?>())
            .Failed.Should().BeFalse();
    }

    [Fact]
    public void LegacyBridgeEnabled_WithoutDedicatedKey_FailsClosed()
    {
        var result = Validate(
            new IntegrationSurfaceOptions { LegacyWorkflowBridge = true },
            new Dictionary<string, string?>());

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("AiEngine:BridgeKey");
    }

    [Fact]
    public void LegacyBridgeEnabled_WithJwtKeyOnly_FailsClosed()
    {
        var result = Validate(
            new IntegrationSurfaceOptions { LegacyWorkflowBridge = true },
            new Dictionary<string, string?> { ["Jwt:Key"] = new string('j', 48) });

        result.Failed.Should().BeTrue(
            "the JWT signing key must never authenticate the bridge to the engine");
        result.FailureMessage.Should().Contain("Jwt:Key is never used as a fallback");
    }

    [Fact]
    public void LegacyBridgeEnabled_WithDedicatedKey_PassesValidation()
    {
        Validate(
            new IntegrationSurfaceOptions { LegacyWorkflowBridge = true },
            new Dictionary<string, string?> { ["AiEngine:BridgeKey"] = new string('b', 48) })
            .Failed.Should().BeFalse();
    }

    [Fact]
    public void RawProxyEnabled_WithoutBaseUrl_FailsClosed()
    {
        var result = Validate(
            new IntegrationSurfaceOptions { RawAiProxy = true },
            new Dictionary<string, string?> { ["AiEngine:BaseUrl"] = "" });

        result.Failed.Should().BeTrue();
        result.FailureMessage.Should().Contain("AiEngine:BaseUrl");
    }

    private static QuarantineMiddleware Middleware(IntegrationSurfaceOptions options, Action onNext) =>
        new(_ =>
        {
            onNext();
            return Task.CompletedTask;
        }, Options.Create(options));

    private static DefaultHttpContext Context(params QuarantinedSurfaceAttribute[] attributes)
    {
        var context = new DefaultHttpContext();
        context.SetEndpoint(new Endpoint(
            requestDelegate: null,
            new EndpointMetadataCollection(attributes.Cast<object>()),
            displayName: "quarantine-test"));
        return context;
    }

    private static ValidateOptionsResult Validate(
        IntegrationSurfaceOptions options, Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        return new IntegrationSurfaceOptionsValidator(configuration).Validate(null, options);
    }
}
