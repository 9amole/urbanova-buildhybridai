using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Urbanova.Api.Middleware;

namespace Urbanova.UnitTests;

/// <summary>
/// Client-abort behavior of the centralized error handler. A genuine disconnect arrives as an
/// <see cref="OperationCanceledException"/> with <c>RequestAborted</c> canceled; it must never be
/// converted into an attempted 500 ProblemDetails write. An unrelated
/// OperationCanceledException (RequestAborted NOT canceled) must keep the normal error mapping.
/// <para>
/// TestServer cannot reliably simulate a mid-response client disconnect for an observable
/// server-side response (the client aborts its own response stream, so nothing can be asserted
/// about the server's would-be response), so the middleware branch is proven here with a
/// <see cref="DefaultHttpContext"/> instead.
/// </para>
/// </summary>
public sealed class ExceptionHandlingMiddlewareCancellationTests
{
    [Fact]
    public async Task CanceledRequestAborted_OperationCanceledException_IsNotConvertedIntoAnErrorResponse()
    {
        var context = NewContext(requestAborted: true);

        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new OperationCanceledException(context.RequestAborted),
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        // The middleware returns without writing anything. The untouched in-memory default status
        // code (200) is NOT a public HTTP 200 contract: the request is canceled/disconnected, so
        // there is no client left to receive a response. The assertion proves the cancellation
        // was not converted into an attempted 500 error response; the following assertions prove
        // no response body was written.
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK,
            "the untouched default status proves no 500 response was written for the client abort");
        context.Response.ContentType.Should().BeNull("no response content type was written for the abort");
        Body(context).Should().BeEmpty("no response body was written for the disconnected client");
    }

    [Fact]
    public async Task NonCanceledOperationCanceledException_StillBecomesTheInternalErrorProblem()
    {
        var context = NewContext(requestAborted: false);

        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new OperationCanceledException("internal timeout, not a client abort"),
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        // The guard is narrow: an OCE that is not a client abort keeps the normal mapping.
        // (The middleware's own media type is its pre-existing behavior and out of this
        // correction's scope; only the guard narrowness is asserted here.)
        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        context.Response.ContentType.Should().StartWith("application/json");

        var body = Body(context);
        using var document = JsonDocument.Parse(body);
        document.RootElement.GetProperty("code").GetString().Should().Be("INTERNAL_ERROR");
    }

    private static DefaultHttpContext NewContext(bool requestAborted)
    {
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection()
                .AddSingleton<IHostEnvironment>(new StubHostEnvironment())
                .BuildServiceProvider(),
        };
        context.Response.Body = new MemoryStream();

        if (requestAborted)
        {
            context.RequestAborted = new CancellationToken(canceled: true);
        }

        return context;
    }

    private static string Body(DefaultHttpContext context)
    {
        var stream = (MemoryStream)context.Response.Body;
        stream.Position = 0;
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Urbanova.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
