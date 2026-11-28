using System.Reflection;
using FluentAssertions;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.UnitTests;

/// <summary>
/// Guards the transport-neutral Application port for the future AI/Data pipeline: a typed
/// Python invocation envelope, safe result factories and a single async operation with no
/// transport concepts. No concrete transport (HTTP/process/Docker), credentials, endpoint or
/// retry loop exists in this repository; the canonical invocation is persisted on a queued job
/// but never sent or executed in this increment.
/// </summary>
public sealed class PipelineIntegrationPortTests
{
    [Fact]
    public void InvocationEnvelope_CarriesThePythonBodyAndTheSeparateModeFlag()
    {
        var properties = typeof(PythonAnalysisPipelineInvocation)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        properties.Should().Equal(
            ["ClipToBoundary", "IncludeSatellitePixels", "Request"],
            "the envelope pairs the exact Python body with the runner's separate mode argument");
    }

    [Fact]
    public void Port_OffersExactlyOneTransportNeutralOperation()
    {
        var methods = typeof(IAnalysisPipelineClient).GetMethods();

        var method = methods.Should().ContainSingle().Which;
        method.Name.Should().Be("InvokeAsync");
        method.ReturnType.Should().Be(typeof(Task<PipelineInvocationResult>));
        method.GetParameters().Select(p => p.ParameterType).Should().BeEquivalentTo(
            [typeof(PythonAnalysisPipelineInvocation), typeof(CancellationToken)],
            "the port carries no HTTP, URL, process, Docker, auth, retry or timeout concepts");
    }

    [Fact]
    public void SuccessResult_CarriesRawJson_ForLaterParsingAndValidation()
    {
        var result = PipelineInvocationResult.Success("{\"_schema\":{}}");

        result.IsSuccess.Should().BeTrue();
        result.ResponseJson.Should().Be("{\"_schema\":{}}");
        result.FailureMessage.Should().BeNull();
    }

    [Fact]
    public void FailedResult_CarriesSafeMessage_AndNoPayload()
    {
        var result = PipelineInvocationResult.Failed("Pipeline invocation failed. See server logs.");

        result.IsSuccess.Should().BeFalse();
        result.ResponseJson.Should().BeNull();
        result.FailureMessage.Should().Be("Pipeline invocation failed. See server logs.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Success_RequiresRawJson(string invalidJson)
    {
        FluentActions.Invoking(() => PipelineInvocationResult.Success(invalidJson))
            .Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Failed_RequiresSafeMessage(string invalidMessage)
    {
        FluentActions.Invoking(() => PipelineInvocationResult.Failed(invalidMessage))
            .Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task Port_IsImplementable_WithoutAnyTransport()
    {
        IAnalysisPipelineClient client = new StubPipelineClient();

        var result = await client.InvokeAsync(new PythonAnalysisPipelineInvocation(), CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.FailureMessage.Should().Be("synthetic stub: no transport exists in this repository");
    }

    private sealed class StubPipelineClient : IAnalysisPipelineClient
    {
        public Task<PipelineInvocationResult> InvokeAsync(
            PythonAnalysisPipelineInvocation invocation,
            CancellationToken cancellationToken = default)
            => Task.FromResult(PipelineInvocationResult.Failed("synthetic stub: no transport exists in this repository"));
    }
}
