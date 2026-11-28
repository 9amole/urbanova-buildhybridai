using System.Reflection;
using System.Text.Json.Serialization;
using FluentAssertions;
using Urbanova.Application.AnalysisJobs;
using Urbanova.Domain;
using Urbanova.Domain.Entities;

namespace Urbanova.UnitTests;

/// <summary>
/// Status projection tests: the public contract carries exactly seven snake_case fields, the
/// lifecycle enum maps explicitly to the lowercase contract values, and an unknown persisted
/// status is a coded internal failure rather than a silent default.
/// </summary>
public sealed class AnalysisJobStatusMapperTests
{
    private static readonly Guid ProjectId = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

    private static AnalysisJob NewJob()
    {
        var job = AnalysisJob.Create(
            ProjectId,
            Guid.NewGuid(),
            """{"analysis_year":2026}""",
            new string('a', 64),
            Urbanova.Domain.AnalysisPipelineMode.Proxy,
            false);
        job.CreatedAt = new DateTimeOffset(2026, 10, 18, 20, 0, 0, TimeSpan.Zero);
        job.UpdatedAt = new DateTimeOffset(2026, 10, 18, 20, 5, 0, TimeSpan.Zero);
        job.RowVersion = [1, 2, 3, 4, 5, 6, 7, 8];
        return job;
    }

    [Fact]
    public void ToResponse_ProjectsAllSevenFields()
    {
        var job = NewJob();

        var response = AnalysisJobStatusMapper.ToResponse(job, hasResult: true);

        response.JobId.Should().Be(job.Id);
        response.ProjectId.Should().Be(ProjectId);
        response.Status.Should().Be("queued");
        response.CreatedAt.Should().Be(job.CreatedAt);
        response.UpdatedAt.Should().Be(job.UpdatedAt);
        response.HasResult.Should().BeTrue();
        response.RowVersion.Should().Be(Convert.ToBase64String(job.RowVersion!));
    }

    [Fact]
    public void ToResponse_NullJob_Throws()
    {
        var act = () => AnalysisJobStatusMapper.ToResponse(null!, hasResult: false);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ToResponse_WithoutRowVersion_ProjectsEmptyString()
    {
        var job = NewJob();
        job.RowVersion = null;

        AnalysisJobStatusMapper.ToResponse(job, hasResult: false).RowVersion.Should().BeEmpty();
    }

    [Theory]
    [InlineData(AnalysisStatus.Queued, "queued")]
    [InlineData(AnalysisStatus.Running, "running")]
    [InlineData(AnalysisStatus.Succeeded, "succeeded")]
    [InlineData(AnalysisStatus.Failed, "failed")]
    public void ToStatusValue_MapsExplicitLowercaseValues(AnalysisStatus status, string expected)
    {
        AnalysisJobStatusMapper.ToStatusValue(status).Should().Be(expected);
    }

    [Fact]
    public void ToStatusValue_UnknownPersistedValue_IsACodedInternalError()
    {
        var act = () => AnalysisJobStatusMapper.ToStatusValue((AnalysisStatus)42);

        act.Should().Throw<AnalysisJobException>()
            .Which.ErrorCode.Should().Be(AnalysisJobErrorCodes.InternalError);
    }

    [Fact]
    public void StatusResponse_DeclaresExactlyTheSevenContractFields()
    {
        var expected = new Dictionary<string, Type>(StringComparer.Ordinal)
        {
            ["job_id"] = typeof(Guid),
            ["project_id"] = typeof(Guid),
            ["status"] = typeof(string),
            ["created_at"] = typeof(DateTimeOffset),
            ["updated_at"] = typeof(DateTimeOffset),
            ["has_result"] = typeof(bool),
            ["row_version"] = typeof(string),
        };

        var properties = typeof(AnalysisJobStatusResponse)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance);

        properties.Should().HaveCount(7, "the public status contract is closed");

        foreach (var property in properties)
        {
            var name = property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name;

            name.Should().NotBeNullOrEmpty("every status field must declare its snake_case wire name");
            expected.Should().ContainKey(name!);
            property.PropertyType.Should().Be(expected[name!]);
        }

        properties.Select(property => property.GetCustomAttribute<JsonPropertyNameAttribute>()!.Name)
            .Should().BeEquivalentTo(expected.Keys);
    }

    [Fact]
    public void ExceptionFactories_UseStableCodes_AndSafeDetailsWithoutIdentifiers()
    {
        var projectNotFound = AnalysisJobException.ProjectNotFound();
        projectNotFound.ErrorCode.Should().Be(AnalysisJobErrorCodes.ProjectNotFound);
        projectNotFound.Message.Should().Be("The project was not found.",
            "public not-found details never echo project identifiers");

        var jobNotFound = AnalysisJobException.JobNotFound();
        jobNotFound.ErrorCode.Should().Be(AnalysisJobErrorCodes.JobNotFound);
        jobNotFound.Message.Should().Be("The analysis job was not found.",
            "public not-found details never echo job identifiers");

        AnalysisJobException.ProjectForbidden().ErrorCode.Should().Be(AnalysisJobErrorCodes.ProjectForbidden);
        AnalysisJobException.JobForbidden().ErrorCode.Should().Be(AnalysisJobErrorCodes.JobForbidden);
        AnalysisJobException.NotReady().ErrorCode.Should().Be(AnalysisJobErrorCodes.NotReady);
        AnalysisJobException.JobFailed().ErrorCode.Should().Be(AnalysisJobErrorCodes.JobFailed);
        AnalysisJobException.ResultMissing().ErrorCode.Should().Be(AnalysisJobErrorCodes.ResultMissing);
        AnalysisJobException.ResultIntegrityFailed().ErrorCode.Should().Be(AnalysisJobErrorCodes.ResultIntegrityFailed);
        AnalysisJobException.ResultMalformed().ErrorCode.Should().Be(AnalysisJobErrorCodes.ResultMalformed);
        AnalysisJobException.ResultSchemaUnsupported().ErrorCode.Should().Be(AnalysisJobErrorCodes.ResultSchemaUnsupported);
        AnalysisJobException.ResultInvalid().ErrorCode.Should().Be(AnalysisJobErrorCodes.ResultInvalid);
        AnalysisJobException.InternalError("safe").ErrorCode.Should().Be(AnalysisJobErrorCodes.InternalError);
    }

    [Fact]
    public void ExceptionConstruction_BlankCode_Throws()
    {
        var act = () => new AnalysisJobException(" ", "message");

        act.Should().Throw<ArgumentException>();
    }
}
