using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Api.Analysis;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.UnitTests;

/// <summary>
/// ProblemDetails factory tests: stable human-readable titles that never repeat the machine code,
/// the machine code staying in the <c>code</c> extension, the controlled
/// <c>application/problem+json</c> media type on every error result, and the findings projection.
/// </summary>
public sealed class AnalysisProblemDetailsTests
{
    private static DefaultHttpContext Context()
    {
        var context = new DefaultHttpContext { TraceIdentifier = "trace-12345" };
        context.Request.Path = "/api/v1/analysis/run";
        return context;
    }

    [Theory]
    [InlineData(ProjectIdHeader.RequiredCode, "Project header required")]
    [InlineData(ProjectIdHeader.InvalidCode, "Invalid project header")]
    [InlineData(AnalysisJobErrorCodes.ProjectNotFound, "Project not found")]
    [InlineData(AnalysisJobErrorCodes.ProjectForbidden, "Forbidden")]
    [InlineData(AnalysisJobErrorCodes.JobForbidden, "Forbidden")]
    [InlineData(AnalysisJobErrorCodes.JobNotFound, "Analysis job not found")]
    [InlineData(AnalysisJobErrorCodes.NotReady, "Analysis not ready")]
    [InlineData(AnalysisJobErrorCodes.JobFailed, "Analysis failed")]
    [InlineData(AnalysisJobErrorCodes.ResultMissing, "Analysis result missing")]
    [InlineData(AnalysisJobErrorCodes.ResultIntegrityFailed, "Analysis result integrity failure")]
    [InlineData(AnalysisJobErrorCodes.ResultMalformed, "Stored analysis result is invalid")]
    [InlineData(AnalysisJobErrorCodes.ResultInvalid, "Stored analysis result is invalid")]
    [InlineData(AnalysisJobErrorCodes.ResultSchemaUnsupported, "Unsupported analysis result schema")]
    [InlineData(AnalysisJobErrorCodes.InternalError, "Internal server error")]
    [InlineData(PipelineRequestValidationCodes.JsonInvalid, "Invalid analysis request JSON")]
    [InlineData(PipelineRequestValidationCodes.RootInvalid, "Invalid analysis request JSON")]
    [InlineData(PipelineRequestValidationCodes.TooLarge, "Request too large")]
    [InlineData(PipelineRequestValidationCodes.TooComplex, "Analysis request too complex")]
    [InlineData(PipelineRequestValidationCodes.UnknownField, "Invalid analysis request")]
    [InlineData(PipelineRequestValidationCodes.UnsupportedGeometryType, "Invalid analysis request")]
    public void TitleFor_ReturnsAStableHumanReadableTitleThatIsNotTheMachineCode(string code, string expectedTitle)
    {
        var title = AnalysisProblemDetails.TitleFor(code);

        title.Should().Be(expectedTitle);
        title.Should().NotBe(code, "the stable machine code lives in the code extension, never in the title");
    }

    [Fact]
    public void Create_CarriesTypeInstanceCodeAndTraceIdWithTheHumanTitle()
    {
        var context = Context();

        var problem = AnalysisProblemDetails.Create(
            AnalysisJobErrorCodes.JobNotFound,
            "The analysis job was not found.",
            StatusCodes.Status404NotFound,
            context);

        problem.Status.Should().Be(404);
        problem.Title.Should().Be("Analysis job not found");
        problem.Detail.Should().Be("The analysis job was not found.");
        problem.Type.Should().Be("https://urbanova.local/errors/analysis_job_not_found");
        problem.Instance.Should().Be("/api/v1/analysis/run");
        problem.Extensions["code"].Should().Be(AnalysisJobErrorCodes.JobNotFound);
        problem.Extensions["traceId"].Should().Be("trace-12345");
    }

    [Fact]
    public void Result_UsesTheExplicitStatusAndTheControlledProblemJsonMediaType()
    {
        var problem = AnalysisProblemDetails.Create(
            AnalysisJobErrorCodes.NotReady,
            "The analysis result is not ready.",
            StatusCodes.Status409Conflict,
            Context());

        var result = AnalysisProblemDetails.Result(problem);

        result.StatusCode.Should().Be(StatusCodes.Status409Conflict);
        result.ContentTypes.Should().Equal(AnalysisProblemDetails.ContentType);
        result.Value.Should().BeSameAs(problem);
    }

    [Fact]
    public void ForRequestFindings_UsesThePrimaryStatusAndCodeAndKeepsEveryFindingAsCodePathMessage()
    {
        var findings = new[]
        {
            new PipelineRequestValidationError(PipelineRequestValidationCodes.TooLarge, "$", "Request body is too large."),
            new PipelineRequestValidationError(PipelineRequestValidationCodes.TooComplex, "$", "Too deep."),
        };

        var problem = AnalysisProblemDetails.ForRequestFindings(findings, Context());

        problem.Status.Should().Be(StatusCodes.Status413PayloadTooLarge);
        problem.Title.Should().Be("Request too large");
        problem.Extensions["code"].Should().Be(PipelineRequestValidationCodes.TooLarge);

        var errors = problem.Extensions["errors"].Should().BeOfType<PipelineRequestErrorEntry[]>().Subject;
        errors.Should().HaveCount(2);
        errors[0].Code.Should().Be(PipelineRequestValidationCodes.TooLarge);
        errors[0].Path.Should().Be("$");
        errors[0].Message.Should().Be("Request body is too large.");
        errors[1].Code.Should().Be(PipelineRequestValidationCodes.TooComplex);
    }
}
