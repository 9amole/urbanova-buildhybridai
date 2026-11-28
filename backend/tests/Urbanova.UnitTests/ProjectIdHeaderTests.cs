using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Urbanova.Api.Analysis;

namespace Urbanova.UnitTests;

/// <summary>
/// Header contract tests for the run endpoint: exactly one non-empty GUID, trimmed, no
/// fallback and no first-value-wins behavior. The raw header value is never part of a result.
/// </summary>
public sealed class ProjectIdHeaderTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private static DefaultHttpContext ContextWith(params string?[] values)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[ProjectIdHeader.HeaderName] = new StringValues(values);
        return context;
    }

    [Fact]
    public void MissingHeader_IsMissing()
    {
        var result = ProjectIdHeader.Parse(new DefaultHttpContext().Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Missing);
        result.ProjectId.Should().BeEmpty();
    }

    [Fact]
    public void EmptyHeaderValue_IsInvalid()
    {
        var result = ProjectIdHeader.Parse(ContextWith(string.Empty).Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Invalid);
    }

    [Fact]
    public void WhitespaceHeaderValue_IsInvalid()
    {
        var result = ProjectIdHeader.Parse(ContextWith("   ").Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Invalid);
    }

    [Fact]
    public void SingleValidGuid_IsValid()
    {
        var result = ProjectIdHeader.Parse(ContextWith(ProjectId.ToString()).Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Valid);
        result.ProjectId.Should().Be(ProjectId);
    }

    [Fact]
    public void ValidGuidWithSurroundingWhitespace_IsTrimmedAndValid()
    {
        var result = ProjectIdHeader.Parse(ContextWith($"  {ProjectId:D}\t").Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Valid);
        result.ProjectId.Should().Be(ProjectId);
    }

    [Fact]
    public void MultipleHeaderValues_AreInvalid()
    {
        var result = ProjectIdHeader.Parse(
            ContextWith(ProjectId.ToString(), Guid.NewGuid().ToString()).Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Invalid);
    }

    [Fact]
    public void NonGuidValue_IsInvalid()
    {
        var result = ProjectIdHeader.Parse(ContextWith("not-a-guid").Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Invalid);
    }

    [Fact]
    public void EmptyGuid_IsInvalid()
    {
        var result = ProjectIdHeader.Parse(ContextWith(Guid.Empty.ToString()).Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Invalid);
    }

    [Fact]
    public void CommaJoinedValuesInOneHeaderLine_AreInvalid()
    {
        var result = ProjectIdHeader.Parse(
            ContextWith($"{ProjectId},{ProjectId}").Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Invalid);
    }

    [Fact]
    public void NullHeaderElement_IsInvalid()
    {
        var result = ProjectIdHeader.Parse(ContextWith([null]).Request.Headers);

        result.Status.Should().Be(ProjectIdHeaderStatus.Invalid);
    }

    [Fact]
    public void Parse_NullHeaders_Throws()
    {
        var act = () => ProjectIdHeader.Parse(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
