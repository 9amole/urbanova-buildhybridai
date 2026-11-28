using System.Text;
using System.Text.Json.Nodes;
using FluentAssertions;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Application.AiEngine.Results;
using Urbanova.UnitTests.AiEngine.E3;

namespace Urbanova.UnitTests.AiEngine.E4;

/// <summary>
/// E4 timing integrity: finite non-negative values, safe bounded names, no invented sum-to-total rule (parallelism is
/// possible upstream), no SLA/job-duration derivation and no relationship to the E3 WorkRequestTimeoutSeconds bound.
/// </summary>
public sealed class AiResultNormalizerTimingTests
{
    private static AiResultNormalizationException Failure(AiContractTimings timings)
    {
        var response = E4TestSupport.Response(timings: timings);
        return Assert.Throws<AiResultNormalizationException>(
            () => AiResultNormalizer.Normalize(response, E4TestSupport.Context()));
    }

    [Fact]
    public void ValidTimings_ArePreservedInTransportOrder()
    {
        var timings = new AiContractTimings
        {
            TotalS = 12.5,
            Modules = new Dictionary<string, double>
            {
                ["climate_baseline"] = 1.25,
                ["site_context"] = 0,
                ["solar_shade"] = 4.5,
            },
        };

        var normalized = AiResultNormalizer.Normalize(E4TestSupport.Response(timings: timings), E4TestSupport.Context());

        normalized.Timings.TotalSeconds.Should().Be(12.5);
        normalized.Timings.Modules.Select(m => m.Name).Should().Equal("climate_baseline", "site_context", "solar_shade");
        normalized.Timings.Modules.Select(m => m.Seconds).Should().Equal(1.25, 0, 4.5);
    }

    [Fact]
    public void FinalLiveShapedResponse_WithPopulatedModules_IsAcceptedAndPreserved()
    {
        var finalFixturePath = Path.Combine(
            AppContext.BaseDirectory, "Fixtures/AiEngine/df668dd/examples/service/analyse.response.sample_site.json");
        var fixture = JsonNode.Parse(File.ReadAllText(finalFixturePath))!;
        var total = fixture["timings"]!["total_s"]!.GetValue<double>();

        fixture["timings"]!["modules"] = new JsonObject
        {
            ["climate_baseline"] = 40.0,
            ["solar_shade"] = 70.0,
        };

        var response = E4TestSupport.Parse(
            Encoding.UTF8.GetBytes(fixture.ToJsonString()),
            E3TestSupport.SampleSiteRequestId,
            E3TestSupport.SampleSiteJob);

        var normalized = AiResultNormalizer.Normalize(response, E4TestSupport.Context());

        normalized.Timings.TotalSeconds.Should().Be(total);
        normalized.Timings.Modules.Select(module => module.Name).Should().Equal("climate_baseline", "solar_shade");
        normalized.Timings.Modules.Select(module => module.Seconds).Should().Equal(40.0, 70.0);
        normalized.Timings.Modules.Sum(module => module.Seconds).Should().BeGreaterThan(total,
            "live modules may run in parallel, so E4 must not require sum(module timings) <= total_s");
    }

    [Fact]
    public void ZeroTimings_AreAccepted()
    {
        var timings = new AiContractTimings { TotalS = 0, Modules = new Dictionary<string, double> { ["site_context"] = 0 } };

        var normalized = AiResultNormalizer.Normalize(E4TestSupport.Response(timings: timings), E4TestSupport.Context());

        normalized.Timings.TotalSeconds.Should().Be(0);
        normalized.Timings.Modules.Single().Seconds.Should().Be(0);
    }

    [Fact]
    public void NegativeTotal_IsRejected()
    {
        var exception = Failure(new AiContractTimings { TotalS = -0.1, Modules = [] });

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidTiming);
        exception.FieldPath.Should().Be("timings.total_s");
    }

    [Fact]
    public void NegativeModuleTiming_IsRejected()
    {
        var exception = Failure(new AiContractTimings
        {
            TotalS = 1,
            Modules = new Dictionary<string, double> { ["site_context"] = -1 },
        });

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidTiming);
        exception.FieldPath.Should().Be("timings.modules");
    }

    [Fact]
    public void NaNAndInfinity_AreRejected()
    {
        Failure(new AiContractTimings { TotalS = double.NaN, Modules = [] })
            .Kind.Should().Be(AiResultNormalizationFailureKind.InvalidTiming);
        Failure(new AiContractTimings { TotalS = double.PositiveInfinity, Modules = [] })
            .Kind.Should().Be(AiResultNormalizationFailureKind.InvalidTiming);
        Failure(new AiContractTimings
        {
            TotalS = 1,
            Modules = new Dictionary<string, double> { ["site_context"] = double.NegativeInfinity },
        }).Kind.Should().Be(AiResultNormalizationFailureKind.InvalidTiming);
    }

    [Fact]
    public void EmptyTimingName_IsRejected()
    {
        var exception = Failure(new AiContractTimings
        {
            TotalS = 1,
            Modules = new Dictionary<string, double> { [string.Empty] = 1 },
        });

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidTiming);
    }

    [Fact]
    public void OversizedTimingName_IsRejectedAtTheSafetyBound()
    {
        var exception = Failure(new AiContractTimings
        {
            TotalS = 1,
            Modules = new Dictionary<string, double> { [new string('m', AiResultNormalizationLimits.MaxTimingNameLength + 1)] = 1 },
        });

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidTiming);
    }

    [Fact]
    public void UnsafeTimingName_IsRejected()
    {
        var exception = Failure(new AiContractTimings
        {
            TotalS = 1,
            Modules = new Dictionary<string, double> { ["bad name"] = 1 },
        });

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.InvalidTiming);
    }

    [Fact]
    public void ModuleSumGreaterThanTotal_IsAccepted_BecauseModulesMayRunInParallel()
    {
        var timings = new AiContractTimings
        {
            TotalS = 1,
            Modules = new Dictionary<string, double>
            {
                ["climate_baseline"] = 10,
                ["solar_shade"] = 10,
            },
        };

        var normalized = AiResultNormalizer.Normalize(E4TestSupport.Response(timings: timings), E4TestSupport.Context());

        normalized.Timings.TotalSeconds.Should().Be(1);
        normalized.Timings.Modules.Sum(m => m.Seconds).Should().Be(20);
    }

    [Fact]
    public void TooManyModuleTimings_AreRejectedAtTheSafetyBound()
    {
        var modules = new Dictionary<string, double>();
        for (var index = 0; index <= AiResultNormalizationLimits.MaxTimingModules; index++)
        {
            modules[$"module_{index}"] = 1;
        }

        var exception = Failure(new AiContractTimings { TotalS = 1, Modules = modules });

        exception.Kind.Should().Be(AiResultNormalizationFailureKind.SafetyLimitExceeded);
        exception.FieldPath.Should().Be("timings.modules");
    }

    [Fact]
    public void TimingValues_AreNotConvertedToJobDurationsOrSlas()
    {
        var type = typeof(AiNormalizedTimings);

        type.GetProperties().Select(p => p.Name).Should().BeEquivalentTo("TotalSeconds", "Modules");
        typeof(AiModuleTiming).GetProperties().Select(p => p.Name).Should().BeEquivalentTo("Name", "Seconds");
    }
}
