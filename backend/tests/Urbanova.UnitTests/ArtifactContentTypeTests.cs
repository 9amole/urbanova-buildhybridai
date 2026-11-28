using FluentAssertions;
using Urbanova.Application.Storage;

namespace Urbanova.UnitTests;

/// <summary>
/// B5 content policy: caller values are normalized and matched against an explicit allow-list.
/// Wildcards are limited to a subtype; an allow-all policy is never valid.
/// </summary>
public sealed class ArtifactContentTypeTests
{
    [Theory]
    [InlineData("Application/JSON", "application/json")]
    [InlineData("application/json; charset=utf-8", "application/json")]
    [InlineData(" image/PNG ", "image/png")]
    [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document")]
    public void TryNormalize_FoldsCaseAndDropsParameters(string input, string expected)
    {
        ArtifactContentTypes.TryNormalize(input, out var normalized).Should().BeTrue();
        normalized.Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("json")]
    [InlineData("/json")]
    [InlineData("application/")]
    [InlineData("application/json/extra")]
    [InlineData("application/*")]
    [InlineData("*/*")]
    [InlineData("application/js on")]
    [InlineData("application/js\non")]
    public void TryNormalize_RejectsMalformedOrWildcardValues(string? input)
    {
        ArtifactContentTypes.TryNormalize(input, out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("image/*")]
    [InlineData("IMAGE/*")]
    [InlineData("application/json")]
    public void TryNormalizePattern_AcceptsExactTypesAndSubtypeWildcards(string input)
    {
        ArtifactContentTypes.TryNormalizePattern(input, out var normalized).Should().BeTrue();
        normalized.Should().Be(input.ToLowerInvariant());
    }

    [Theory]
    [InlineData("*/*")]
    [InlineData("*/json")]
    [InlineData("image/p*")]
    [InlineData("")]
    public void TryNormalizePattern_RejectsOtherWildcards(string input)
    {
        ArtifactContentTypes.TryNormalizePattern(input, out _).Should().BeFalse();
    }

    [Fact]
    public void IsAllowed_MatchesExactTypesAndSubtypeWildcards()
    {
        ArtifactContentTypes.IsAllowed("application/json", ["application/json"]).Should().BeTrue();
        ArtifactContentTypes.IsAllowed("image/png", ["IMAGE/*"]).Should().BeTrue();
        ArtifactContentTypes.IsAllowed("text/html", ["image/*", "text/csv"]).Should().BeFalse();
        ArtifactContentTypes.IsAllowed("image/png", ["*/*"]).Should().BeFalse(
            "an invalid allow-all pattern is ignored, never treated as permission");
    }

    [Fact]
    public void Defaults_CoverTheRequiredArtifactFamilies()
    {
        ArtifactContentTypes.DefaultAllowed.Should().Contain(
            ["application/json", "application/pdf", "image/png", "text/plain", "text/html"]);
        ArtifactContentTypes.DefaultAllowed.Should().OnlyHaveUniqueItems();
        ArtifactContentTypes.DefaultAllowed
            .All(pattern => ArtifactContentTypes.TryNormalizePattern(pattern, out _))
            .Should().BeTrue();
    }
}
