using FluentAssertions;
using Urbanova.Application.PipelineIntegration;

namespace Urbanova.UnitTests;

/// <summary>
/// Startup-validation tests for the server-owned Python pipeline options. A bad configuration
/// must fail fast instead of producing an invalid transport request; the public request contract
/// never accepts these values.
/// </summary>
public sealed class AiPipelineOptionsTests
{
    [Fact]
    public void Defaults_MatchTheApprovedServerOwnedValues()
    {
        var options = new AiPipelineOptions();

        options.Mode.Should().Be(AiPipelineMode.Proxy);
        options.CloudCoverMax.Should().Be(20);
        options.HotspotPercentile.Should().Be(85);
        options.HotspotMinTri.Should().Be(0.50);
        options.HttpMaxRetries.Should().Be(3);
        options.HttpTimeoutSeconds.Should().Be(30);

        new AiPipelineOptionsValidator().Validate(null, options).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void SectionName_IsTheCommittedConfigurationSection()
        => AiPipelineOptions.SectionName.Should().Be("AiPipeline");

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void CloudCover_BoundariesAreAccepted(double value)
        => Validate(options => options.CloudCoverMax = value).Succeeded.Should().BeTrue();

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100.01)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void CloudCover_OutsideRangeOrNonFiniteFails(double value)
        => AssertFails("CloudCoverMax", options => options.CloudCoverMax = value);

    [Theory]
    [InlineData(50)]
    [InlineData(99)]
    public void HotspotPercentile_BoundariesAreAccepted(double value)
        => Validate(options => options.HotspotPercentile = value).Succeeded.Should().BeTrue();

    [Theory]
    [InlineData(49.99)]
    [InlineData(99.01)]
    [InlineData(double.NaN)]
    public void HotspotPercentile_OutsideRangeOrNonFiniteFails(double value)
        => AssertFails("HotspotPercentile", options => options.HotspotPercentile = value);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void HotspotMinTri_BoundariesAreAccepted(double value)
        => Validate(options => options.HotspotMinTri = value).Succeeded.Should().BeTrue();

    [Theory]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    [InlineData(double.PositiveInfinity)]
    public void HotspotMinTri_OutsideRangeOrNonFiniteFails(double value)
        => AssertFails("HotspotMinTri", options => options.HotspotMinTri = value);

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void HttpMaxRetries_BoundariesAreAccepted(int value)
        => Validate(options => options.HttpMaxRetries = value).Succeeded.Should().BeTrue();

    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void HttpMaxRetries_OutsideRangeFails(int value)
        => AssertFails("HttpMaxRetries", options => options.HttpMaxRetries = value);

    [Fact]
    public void HttpTimeoutSeconds_MustBeFiniteAndPositive()
    {
        Validate(options => options.HttpTimeoutSeconds = 0.1).Succeeded.Should().BeTrue();

        AssertFails("HttpTimeoutSeconds", options => options.HttpTimeoutSeconds = 0);
        AssertFails("HttpTimeoutSeconds", options => options.HttpTimeoutSeconds = -1);
        AssertFails("HttpTimeoutSeconds", options => options.HttpTimeoutSeconds = double.NaN);
        AssertFails("HttpTimeoutSeconds", options => options.HttpTimeoutSeconds = double.PositiveInfinity);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void UndefinedModeFails(int rawMode)
        => AssertFails("Mode", options => options.Mode = (AiPipelineMode)rawMode);

    [Fact]
    public void Validator_ReportsEveryFailure_WithoutEchoingSecrets()
    {
        var options = new AiPipelineOptions
        {
            Mode = (AiPipelineMode)99,
            CloudCoverMax = -1,
            HotspotPercentile = 100,
            HotspotMinTri = 2,
            HttpMaxRetries = 11,
            HttpTimeoutSeconds = 0,
        };

        var result = new AiPipelineOptionsValidator().Validate(null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().HaveCount(6);
        result.Failures.Should().NotContain(message =>
            message.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || message.Contains("password", StringComparison.OrdinalIgnoreCase)
            || message.Contains("token", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_NullOptionsThrowsForProgrammerMisuse()
    {
        var act = () => new AiPipelineOptionsValidator().Validate(null, null!);

        act.Should().Throw<ArgumentNullException>();
    }

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(
        Action<AiPipelineOptions> configure)
    {
        var options = new AiPipelineOptions();
        configure(options);
        return new AiPipelineOptionsValidator().Validate(null, options);
    }

    private static void AssertFails(string expectedField, Action<AiPipelineOptions> configure)
    {
        var result = Validate(configure);

        result.Failed.Should().BeTrue();
        result.Failures.Should().ContainSingle()
            .Which.Should().StartWith(expectedField);
    }
}
