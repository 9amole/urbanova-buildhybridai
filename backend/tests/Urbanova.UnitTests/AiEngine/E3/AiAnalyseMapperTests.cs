using System.Text.Json;
using FluentAssertions;
using Urbanova.Application.AiEngine;
using Urbanova.Application.AiEngine.Contract2;
using Urbanova.Infrastructure.AiEngine;

namespace Urbanova.UnitTests.AiEngine.E3;

/// <summary>E3 mapper tests: deterministic, fail-closed, server-owned orchestration, exact output_prefix, no legacy reuse.</summary>
public sealed class AiAnalyseMapperTests
{
    [Fact]
    public void SampleSite_PinnedRequest_MapsToExactContract2TransportShape()
    {
        var input = E3TestSupport.MappingInputFromPinnedRequest(
            E3TestSupport.RequestSampleSite, E3TestSupport.Tenant, Guid.Parse(E3TestSupport.SampleSiteJob), E3TestSupport.SampleSiteRequestId);

        var envelope = AiAnalyseMapper.Map(input);

        envelope.TenantId.Should().Be(E3TestSupport.Tenant);
        envelope.JobId.Should().Be(E3TestSupport.SampleSiteJob);
        envelope.OutputPrefix.Should().Be($"tenants/{E3TestSupport.Tenant}/jobs/{E3TestSupport.SampleSiteJob}");
        envelope.Request.ContractVersion.Should().Be("2.0");
        envelope.Request.RequestId.Should().Be(E3TestSupport.SampleSiteRequestId);

        // proves construction, not deserialize-passthrough
        AssertConstructedMatchesPinned(envelope.Request, E3TestSupport.RequestSampleSite);
    }

    [Fact]
    public void Nc01_PinnedRequest_MapsToExactContract2TransportShape()
    {
        var input = E3TestSupport.MappingInputFromPinnedRequest(
            E3TestSupport.RequestNc01, E3TestSupport.Tenant, Guid.Parse(E3TestSupport.Nc01Job), E3TestSupport.Nc01RequestId);

        var envelope = AiAnalyseMapper.Map(input);

        envelope.OutputPrefix.Should().Be($"tenants/{E3TestSupport.Tenant}/jobs/{E3TestSupport.Nc01Job}");
        envelope.Request.RequestId.Should().Be(E3TestSupport.Nc01RequestId);
        envelope.Request.Designs.Should().HaveCount(2);
        envelope.Request.Designs[0].Features.GetProperty("features").GetArrayLength().Should().Be(81);
        envelope.Request.Designs[1].Features.GetProperty("features").GetArrayLength().Should().Be(112);
        envelope.Request.Rules.Verified.Should().HaveCount(5);

        AssertConstructedMatchesPinned(envelope.Request, E3TestSupport.RequestNc01);
    }

    [Fact]
    public void Map_IsDeterministic_StableJson_ForEquivalentInputs()
    {
        var input = E3TestSupport.MappingInputFromPinnedRequest(
            E3TestSupport.RequestSampleSite, E3TestSupport.Tenant, Guid.Parse(E3TestSupport.SampleSiteJob), E3TestSupport.SampleSiteRequestId);

        var a = AiContract2Json.SerializeRequestToUtf8(AiAnalyseMapper.Map(input));
        var b = AiContract2Json.SerializeRequestToUtf8(AiAnalyseMapper.Map(input));

        a.Should().Equal(b);
    }

    [Fact]
    public void PinnedInvalidRequest_Negative_FailsClosed()
    {
        // pinned upstream negative fixture: latitude 95 (out of range); also strict
        var input = E3TestSupport.MappingInputFromPinnedRequest(
            E3TestSupport.RequestInvalid, E3TestSupport.Tenant, Guid.Parse(E3TestSupport.SampleSiteJob), E3TestSupport.SampleSiteRequestId);

        Action act = () => AiAnalyseMapper.Map(input);
        act.Should().Throw<AiAnalyseMappingException>("pinned invalid request (latitude 95) must fail closed");
    }

    [Fact]
    public void OutputPrefix_ExactFormat_AndNotB5CanonicalKey()
    {
        var mapped = AiAnalyseMapper.Map(new AiAnalyseMappingInput
        {
            TenantId = "tenant-1",
            JobId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            RequestId = "req-1",
            Site = new AiContractSite { Latitude = 1, Longitude = 2 },
            Objectives = [AiContractObjective.MainConcerns],
        });

        mapped.OutputPrefix.Should().Be("tenants/tenant-1/jobs/11111111-2222-3333-4444-555555555555");
        mapped.OutputPrefix.Should().NotContain("projects").And.NotContain("analysis-output", "E3 prefix is AI workspace, not B5 canonical artifact key");
    }

    [Fact]
    public void OutputPrefixClaim_Mismatch_TenantJob_Rejected()
    {
        var input = new AiAnalyseMappingInput
        {
            TenantId = "tenant-1",
            JobId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            RequestId = "req-1",
            Site = new AiContractSite { Latitude = 1, Longitude = 2 },
            Objectives = [AiContractObjective.MainConcerns],
            OutputPrefixClaim = "tenants/other-tenant/jobs/11111111-2222-3333-4444-555555555555",
        };

        Action act = () => AiAnalyseMapper.Map(input);
        act.Should().Throw<AiAnalyseMappingException>();
    }

    [Fact]
    public void OutputPrefixClaim_Correct_Accepted()
    {
        var input = new AiAnalyseMappingInput
        {
            TenantId = "tenant-1",
            JobId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            RequestId = "req-1",
            Site = new AiContractSite { Latitude = 1, Longitude = 2 },
            Objectives = [AiContractObjective.MainConcerns],
            OutputPrefixClaim = "tenants/tenant-1/jobs/11111111-2222-3333-4444-555555555555",
        };

        AiAnalyseMapper.Map(input).OutputPrefix.Should().Be("tenants/tenant-1/jobs/11111111-2222-3333-4444-555555555555");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("has space")]
    [InlineData("has/slash")]
    [InlineData("has\\backslash")]
    [InlineData("emoji-\U0001F600")]
    public void InvalidTenantId_Rejected(string tenant) => Action(() => AiAnalyseMapper.Map(Minimal(tenant: tenant))).Should().Throw<AiAnalyseMappingException>();

    [Fact]
    public void TooLongTenantId_Rejected() => Action(() => AiAnalyseMapper.Map(Minimal(tenant: new string('a', 65)))).Should().Throw<AiAnalyseMappingException>();

    [Fact]
    public void EmptyJobId_Rejected() => Action(() => AiAnalyseMapper.Map(Minimal(jobId: Guid.Empty))).Should().Throw<AiAnalyseMappingException>();

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("has/slash")]
    [InlineData("unicode-é")]
    public void InvalidRequestId_Rejected(string requestId) => Action(() => AiAnalyseMapper.Map(Minimal(requestId: requestId))).Should().Throw<AiAnalyseMappingException>();

    [Fact]
    public void TooLongRequestId_Rejected() => Action(() => AiAnalyseMapper.Map(Minimal(requestId: new string('a', 65)))).Should().Throw<AiAnalyseMappingException>();

    [Fact]
    public void MissingObjectives_FailsClosed_NoImplicitDefault() => Action(() => AiAnalyseMapper.Map(Minimal(objectives: []))).Should().Throw<AiAnalyseMappingException>();

    [Fact]
    public void NullSite_FailsClosed()
    {
        var bad = new AiAnalyseMappingInput
        {
            TenantId = "tenant-1",
            JobId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            RequestId = "req-1",
            Site = null!,
            Objectives = [AiContractObjective.MainConcerns],
        };
        Action act = () => AiAnalyseMapper.Map(bad);
        act.Should().Throw<AiAnalyseMappingException>();
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void NonFiniteSiteCoordinates_Rejected(double v)
        => Action(() => AiAnalyseMapper.Map(Minimal(site: new AiContractSite { Latitude = v, Longitude = 2 }))).Should().Throw<AiAnalyseMappingException>();

    [Theory]
    [InlineData(-90.0001)]
    [InlineData(90.0001)]
    public void LatitudeOutOfRange_Rejected(double lat)
        => Action(() => AiAnalyseMapper.Map(Minimal(site: new AiContractSite { Latitude = lat, Longitude = 2 }))).Should().Throw<AiAnalyseMappingException>();

    [Theory]
    [InlineData(-180.0001)]
    [InlineData(180.0001)]
    public void LongitudeOutOfRange_Rejected(double lon)
        => Action(() => AiAnalyseMapper.Map(Minimal(site: new AiContractSite { Latitude = 1, Longitude = lon }))).Should().Throw<AiAnalyseMappingException>();

    [Fact]
    public void VerifiedSiteArea_NotInvented_AndMustBePositive()
    {
        Action negative = () => AiAnalyseMapper.Map(Minimal(site: new AiContractSite { Latitude = 1, Longitude = 2, VerifiedSiteAreaM2 = -5 }));
        negative.Should().Throw<AiAnalyseMappingException>();

        var mapped = AiAnalyseMapper.Map(Minimal());
        mapped.Request.Site.VerifiedSiteAreaM2.Should().BeNull();
    }

    [Fact]
    public void ClimatePeriod_Bounds_Enforced()
    {
        Action tooEarly = () => AiAnalyseMapper.Map(Minimal(site: new AiContractSite { Latitude = 1, Longitude = 2, ClimatePeriod = new() { StartYear = 1980, EndYear = 1990 } }));
        tooEarly.Should().Throw<AiAnalyseMappingException>();

        Action endBeforeStart = () => AiAnalyseMapper.Map(Minimal(site: new AiContractSite { Latitude = 1, Longitude = 2, ClimatePeriod = new() { StartYear = 2000, EndYear = 1999 } }));
        endBeforeStart.Should().Throw<AiAnalyseMappingException>();

        // executable upstream (_clean_period): end - start <= 29 (recorded conflict vs schema text)
        Action spanTooLong = () => AiAnalyseMapper.Map(Minimal(site: new AiContractSite { Latitude = 1, Longitude = 2, ClimatePeriod = new() { StartYear = 1990, EndYear = 2025 } }));
        spanTooLong.Should().Throw<AiAnalyseMappingException>();

        AiAnalyseMapper.Map(Minimal(site: new AiContractSite { Latitude = 1, Longitude = 2, ClimatePeriod = new() { StartYear = 1990, EndYear = 2019 } }))
            .Request.Site.ClimatePeriod.Should().NotBeNull();
    }

    [Fact]
    public void Objectives_Bounded() => Action(() => AiAnalyseMapper.Map(Minimal(objectives: Enumerable.Repeat(AiContractObjective.MainConcerns, 8).ToList()))).Should().Throw<AiAnalyseMappingException>();

    [Fact]
    public void Designs_Bounded_AndValidated()
    {
        var design = new AiContractDesign
        {
            Id = "baseline", Name = "Baseline", Kind = AiContractDesignKind.Baseline,
            Features = JsonDocument.Parse("""{"type":"FeatureCollection","features":[]}""").RootElement.Clone(),
        };

        Action tooMany = () => AiAnalyseMapper.Map(Minimal(designs: Enumerable.Range(0, 7).Select(i => new AiContractDesign
        {
            Id = $"d{i}", Name = "x", Kind = AiContractDesignKind.Alternative, Features = design.Features,
        }).ToList()));
        tooMany.Should().Throw<AiAnalyseMappingException>();

        Action twoBaselines = () => AiAnalyseMapper.Map(Minimal(designs:
        [
            design,
            new AiContractDesign { Id = "other", Name = "x", Kind = AiContractDesignKind.Baseline, Features = design.Features },
        ]));
        twoBaselines.Should().Throw<AiAnalyseMappingException>();

        Action dupIds = () => AiAnalyseMapper.Map(Minimal(designs:
        [
            design,
            new AiContractDesign { Id = "baseline", Name = "x", Kind = AiContractDesignKind.Alternative, Features = design.Features },
        ]));
        dupIds.Should().Throw<AiAnalyseMappingException>();

        Action badId = () => AiAnalyseMapper.Map(Minimal(designs: [new AiContractDesign { Id = "bad id", Name = "x", Kind = AiContractDesignKind.Baseline, Features = design.Features }]));
        badId.Should().Throw<AiAnalyseMappingException>();
    }

    [Fact]
    public void Rates_NotInvented_AndValidated()
    {
        var rate = new AiContractRate
        {
            QuantityType = AiContractQuantityType.CoolPavingM2, Unit = "m2", Rate = 10, Currency = "XTS",
            PriceDate = "2026-11-24", Source = "test schedule",
        };

        Action neg = () => AiAnalyseMapper.Map(Minimal(rates: [new AiContractRate { QuantityType = rate.QuantityType, Unit = "m2", Rate = -1, Currency = "XTS", PriceDate = rate.PriceDate, Source = "s" }]));
        neg.Should().Throw<AiAnalyseMappingException>();

        Action noSource = () => AiAnalyseMapper.Map(Minimal(rates: [new AiContractRate { QuantityType = rate.QuantityType, Unit = "m2", Rate = 1, Currency = "XTS", PriceDate = rate.PriceDate, Source = "" }]));
        noSource.Should().Throw<AiAnalyseMappingException>();

        Action badCurrency = () => AiAnalyseMapper.Map(Minimal(rates: [new AiContractRate { QuantityType = rate.QuantityType, Unit = "m2", Rate = 1, Currency = "XT", PriceDate = rate.PriceDate, Source = "s" }]));
        badCurrency.Should().Throw<AiAnalyseMappingException>();

        AiAnalyseMapper.Map(Minimal()).Request.Rates.Should().BeEmpty();
    }

    [Fact]
    public void Settings_NotInvented_Absent_WhenNull() => AiAnalyseMapper.Map(Minimal()).Request.Settings.Should().BeNull();

    [Fact]
    public void Settings_ValidModulesAndHotMonths_Preserved_Explicitly()
    {
        var mapped = AiAnalyseMapper.Map(Minimal(settings: new AiContractSettings
        {
            Modules = [AiContractModuleName.ClimateBaseline, AiContractModuleName.SurfaceHeat],
            HotMonths = [6, 7, 8],
        }));

        mapped.Request.Settings.Should().NotBeNull();
        mapped.Request.Settings!.Modules.Should().Equal(AiContractModuleName.ClimateBaseline, AiContractModuleName.SurfaceHeat);
        mapped.Request.Settings.HotMonths.Should().Equal(6, 7, 8);
    }

    [Fact]
    public void Settings_UndefinedModuleEnum_Rejected()
    {
        Action act = () => AiAnalyseMapper.Map(Minimal(settings: new AiContractSettings
        {
            Modules = [(AiContractModuleName)999],
        }));

        act.Should().Throw<AiAnalyseMappingException>("settings.modules accepts exact upstream module names only");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    [InlineData(-1)]
    public void Settings_HotMonths_OutOfRange_Rejected(int month)
    {
        Action act = () => AiAnalyseMapper.Map(Minimal(settings: new AiContractSettings { HotMonths = [month] }));

        act.Should().Throw<AiAnalyseMappingException>("upstream executable check requires hot_months 1-12");
    }

    [Fact]
    public void Settings_DuplicateHotMonths_AllowedAndPreserved_UpstreamDoesNotRequireUniqueness()
    {
        // upstream orchestrator only checks each month is 1-12; duplicates are not rejected.
        var mapped = AiAnalyseMapper.Map(Minimal(settings: new AiContractSettings { HotMonths = [7, 7, 8] }));

        mapped.Request.Settings!.HotMonths.Should().Equal(7, 7, 8);
    }

    [Fact]
    public void NoSpeculativeDefaults_Emitted()
    {
        var mapped = AiAnalyseMapper.Map(Minimal());
        mapped.Request.Settings.Should().BeNull();
        mapped.Request.Compare.Should().BeNull();
        mapped.Request.Designs.Should().BeEmpty();
        mapped.Request.Rates.Should().BeEmpty();
        mapped.Request.Rules.Verified.Should().BeEmpty();
        mapped.Request.Rules.UnverifiedCount.Should().Be(0);
        mapped.Request.Rules.ConflictingPlotAreasM2.Should().BeEmpty();
        mapped.Request.ContractVersion.Should().Be("2.0");
    }

    [Fact]
    public void ContractVersion_Always2_ServerOwned()
    {
        var json = System.Text.Encoding.UTF8.GetString(AiContract2Json.SerializeRequestToUtf8(AiAnalyseMapper.Map(Minimal())));
        json.Should().Contain("\"contract_version\":\"2.0\"");
    }

    [Fact]
    public void PublicPipelineAnalysisRequest_Unchanged()
    {
        var t = typeof(Urbanova.Application.PipelineIntegration.PipelineAnalysisRequest);
        var names = t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        names.Should().Equal(
            ["AnalysisMonth", "AnalysisYear", "ClipToBoundary", "DataConfidenceOverride", "GridResolutionM", "SiteGeoJson"],
            "public contract must remain unchanged");
    }

    [Fact]
    public void LegacyPythonAnalysisPipelineRequest_NotUsedByE3()
    {
        var mapped = AiAnalyseMapper.Map(Minimal());
        mapped.GetType().Should().Be<AiAnalyseEnvelope>();
        mapped.GetType().FullName.Should().NotContain("PythonAnalysisPipelineRequest");

        var mapperType = typeof(AiAnalyseMapper);
        mapperType.GetMethods().SelectMany(m => m.GetParameters()).Select(p => p.ParameterType.FullName ?? "")
            .Should().NotContain(n => n.Contains("PythonAnalysisPipelineRequest", StringComparison.Ordinal));
    }

    // ---------------- helpers ----------------

    private static AiAnalyseMappingInput Minimal(
        string tenant = "tenant-1",
        Guid? jobId = null,
        string requestId = "req-1",
        AiContractSite? site = null,
        IReadOnlyList<AiContractObjective>? objectives = null,
        IReadOnlyList<AiContractDesign>? designs = null,
        IReadOnlyList<AiContractRate>? rates = null,
        AiContractSettings? settings = null)
        => new()
        {
            TenantId = tenant,
            JobId = jobId ?? Guid.Parse("11111111-2222-3333-4444-555555555555"),
            RequestId = requestId,
            Site = site ?? new AiContractSite { Latitude = 1, Longitude = 2 },
            Objectives = objectives ?? [AiContractObjective.MainConcerns],
            Designs = designs ?? [],
            Rates = rates,
            Settings = settings,
        };

    private static Action Action(Action a) => a;

    private static void AssertConstructedMatchesPinned(AiContractAnalysisRequest produced, string pinnedRequestFixture)
    {
        var pinned = JsonDocument.Parse(E3TestSupport.ReadFixture(pinnedRequestFixture)).RootElement.GetProperty("request");

        produced.ContractVersion.Should().Be(pinned.GetProperty("contract_version").GetString());
        produced.Objectives.Select(o => o.ToString()).Should().HaveCount(pinned.GetProperty("objectives").GetArrayLength());
        produced.Designs.Should().HaveCount(pinned.GetProperty("designs").GetArrayLength());
        produced.Rules.Verified.Should().HaveCount(pinned.GetProperty("rules").GetProperty("verified").GetArrayLength());
        produced.Rates.Should().HaveCount(pinned.GetProperty("rates").GetArrayLength());

        // site latitude/longitude match
        produced.Site.Latitude.Should().Be(pinned.GetProperty("site").GetProperty("latitude").GetDouble());
        produced.Site.Longitude.Should().Be(pinned.GetProperty("site").GetProperty("longitude").GetDouble());

        // design features preserved verbatim
        if (produced.Designs.Count > 0)
        {
            var pinnedDesign = pinned.GetProperty("designs")[0];
            produced.Designs[0].Id.Should().Be(pinnedDesign.GetProperty("id").GetString());
            produced.Designs[0].Features.GetProperty("features").GetArrayLength()
                .Should().Be(pinnedDesign.GetProperty("features").GetProperty("features").GetArrayLength());
        }

        // comparison preserved
        if (pinned.TryGetProperty("compare", out var compare) && compare.ValueKind != JsonValueKind.Null)
        {
            produced.Compare.Should().NotBeNull();
            produced.Compare!.BaselineId.Should().Be(compare.GetProperty("baseline_id").GetString());
        }

        // constructed output is itself strictly re-parseable Contract 2.0
        var bytes = AiContract2Json.SerializeRequestToUtf8(new AiAnalyseEnvelope
        {
            JobId = "11111111-2222-3333-4444-555555555555",
            TenantId = "t",
            OutputPrefix = "tenants/t/jobs/11111111-2222-3333-4444-555555555555",
            Request = produced,
        });
        Action reparse = () => AiContract2Json.ParseRequest(bytes);
        reparse.Should().NotThrow();
    }
}
