using FluentAssertions;
using Microsoft.Extensions.Options;
using Urbanova.Infrastructure.AnalysisJobs;

namespace Urbanova.UnitTests;

/// <summary>
/// Analysis worker foundation: disabled-by-default settings and fail-fast range validation. No
/// database, timer or worker process is involved.
/// </summary>
public sealed class AnalysisWorkerOptionsTests
{
    private static AnalysisWorkerOptions Defaults() => new();

    private static ValidateOptionsResult Validate(AnalysisWorkerOptions options) =>
        new AnalysisWorkerOptionsValidator().Validate(Options.DefaultName, options);

    [Fact]
    public void Options_UseTheReviewedDisabledByDefaultValues()
    {
        var options = Defaults();

        options.Enabled.Should().BeFalse("the worker stays off until an operator opts in");
        options.PollIntervalSeconds.Should().Be(5);
        options.LeaseDurationSeconds.Should().Be(120);
        options.BatchSize.Should().Be(10);
        AnalysisWorkerOptions.SectionName.Should().Be("AnalysisWorker");
    }

    [Fact]
    public void Validator_AcceptsTheDefaults()
    {
        Validate(Defaults()).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Validator_AcceptsTheBoundaryValues()
    {
        Validate(new AnalysisWorkerOptions
        {
            PollIntervalSeconds = 1,
            LeaseDurationSeconds = 3,
            BatchSize = 1,
        }).Succeeded.Should().BeTrue();

        Validate(new AnalysisWorkerOptions
        {
            PollIntervalSeconds = 300,
            LeaseDurationSeconds = 3600,
            BatchSize = 100,
        }).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(301)]
    public void Validator_RejectsPollIntervalOutsideTheRange(int pollIntervalSeconds)
    {
        var result = Validate(new AnalysisWorkerOptions { PollIntervalSeconds = pollIntervalSeconds });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("PollIntervalSeconds", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3601)]
    public void Validator_RejectsLeaseDurationOutsideTheRange(int leaseDurationSeconds)
    {
        var result = Validate(new AnalysisWorkerOptions
        {
            PollIntervalSeconds = 1,
            LeaseDurationSeconds = leaseDurationSeconds,
        });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("LeaseDurationSeconds", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void Validator_RejectsBatchSizeOutsideTheRange(int batchSize)
    {
        var result = Validate(new AnalysisWorkerOptions { BatchSize = batchSize });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("BatchSize", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(5, 14)]
    [InlineData(10, 29)]
    [InlineData(300, 899)]
    public void Validator_RequiresLeaseToCoverAtLeastThreePolls(int pollIntervalSeconds, int leaseDurationSeconds)
    {
        var result = Validate(new AnalysisWorkerOptions
        {
            PollIntervalSeconds = pollIntervalSeconds,
            LeaseDurationSeconds = leaseDurationSeconds,
        });

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message =>
            message.Contains("at least three times", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(5, 15)]
    [InlineData(10, 30)]
    [InlineData(300, 900)]
    public void Validator_AcceptsLeaseAtExactlyThreePolls(int pollIntervalSeconds, int leaseDurationSeconds)
    {
        Validate(new AnalysisWorkerOptions
        {
            PollIntervalSeconds = pollIntervalSeconds,
            LeaseDurationSeconds = leaseDurationSeconds,
        }).Succeeded.Should().BeTrue();
    }
}
