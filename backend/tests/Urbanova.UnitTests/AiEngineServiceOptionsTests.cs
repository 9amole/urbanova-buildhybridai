using FluentAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Urbanova.Application.AiEngine;

namespace Urbanova.UnitTests;

/// <summary>
/// Startup-validation tests for <see cref="AiEngineServiceOptions"/>. A bad configuration must
/// fail fast (OptionsValidationException at host start) instead of failing the first probe.
/// </summary>
public sealed class AiEngineServiceOptionsTests
{
    private static readonly IHostEnvironment Production = new TestHostEnvironment("Production");
    private static readonly IHostEnvironment Development = new TestHostEnvironment("Development");

    [Fact]
    public void SectionName_IsTheCommittedConfigurationSection()
        => AiEngineServiceOptions.SectionName.Should().Be("AiEngineService");

    [Fact]
    public void Defaults_AreDisabledWithoutHostAndKey()
    {
        var options = new AiEngineServiceOptions();

        options.Enabled.Should().BeFalse("disabled by default: there is no default external host");
        options.BaseUrl.Should().BeEmpty();
        options.ServiceKey.Should().BeEmpty();
        new AiEngineServiceOptionsValidator(Production).Validate(null, options).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Disabled_WithOutboundSettingsSet_IsStillValidWhenWithinBounds()
    {
        var options = new AiEngineServiceOptions
        {
            BaseUrl = "https://engine.example.test",
            ServiceKey = "some-key",
            ProbeTimeoutSeconds = 10,
            MaxResponseBytes = 1_048_576,
        };

        new AiEngineServiceOptionsValidator(Production).Validate(null, options).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Enabled_WithValidHttpsUrlAnd32CharacterKey_IsValid()
    {
        var options = ValidEnabled();

        options.Enabled = true;
        Validate(options, Production).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Enabled_With32CharacterKey_IsValid()
    {
        var options = ValidEnabled();

        options.ServiceKey = new string('k', 32);
        Validate(options, Production).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Enabled_MissingBaseUrl_Fails()
    {
        var options = ValidEnabled();
        options.BaseUrl = "";

        var result = Validate(options, Production);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message => message.Contains("AiEngineService:BaseUrl", StringComparison.Ordinal));
    }

    [Fact]
    public void Enabled_MissingKey_Fails()
    {
        var options = ValidEnabled();
        options.ServiceKey = "";

        var result = Validate(options, Production);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message => message.Contains("AiEngineService:ServiceKey", StringComparison.Ordinal));
    }

    [Fact]
    public void Enabled_WithShortKey_Fails()
    {
        var options = ValidEnabled();
        options.ServiceKey = new string('k', 31);

        var result = Validate(options, Production);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message => message.Contains("at least 32 characters", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidationErrors_NeverContainTheServiceKeyValue()
    {
        const string secretKey = "not-a-real-but-unique-key-0123456789abcdef";
        var options = ValidEnabled();
        options.Enabled = true;
        options.BaseUrl = "";
        options.ServiceKey = secretKey;

        var result = new AiEngineServiceOptionsValidator(Production).Validate(null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().NotContain(message => message.Contains(secretKey, StringComparison.Ordinal),
            "validation messages must not echo the key value");
    }

    [Theory]
    [InlineData("https://user:pass@engine.test")]
    [InlineData("https://user@engine.test")]
    public void Enabled_BaseUrlWithCredentials_Fails(string baseUrl)
    {
        var options = ValidEnabled();
        options.BaseUrl = baseUrl;

        var result = Validate(options, Production);

        result.Failed.Should().BeTrue();
        result.Failures.Should().Contain(message => message.Contains("credentials", StringComparison.Ordinal));
    }

    [Fact]
    public void Enabled_BaseUrlWithQuery_Fails()
    {
        var options = ValidEnabled();
        options.BaseUrl = "https://engine.test?x=1";

        Validate(options, Production).Failed.Should().BeTrue();
    }

    [Fact]
    public void Enabled_BaseUrlWithFragment_Fails()
    {
        var options = ValidEnabled();
        options.BaseUrl = "https://engine.test#frag";

        Validate(options, Production).Failed.Should().BeTrue();
    }

    [Fact]
    public void Enabled_BaseUrlNotAbsoluteOrNotHttp_Fails()
    {
        Validate(With(options => options.BaseUrl = "engine.test"), Production).Failed.Should().BeTrue();
        Validate(With(options => options.BaseUrl = "ftp://engine.test"), Production).Failed.Should().BeTrue();
    }

    [Theory]
    [InlineData("http://engine.test")]
    public void Enabled_HttpOutsideDevelopment_Fails(string baseUrl)
    {
        Validate(With(options => options.BaseUrl = baseUrl), Production).Failed.Should().BeTrue();
    }

    [Theory]
    [InlineData("http://localhost:8000")]
    [InlineData("http://127.0.0.1:8000")]
    [InlineData("http://[::1]:8000")]
    public void Enabled_HttpLoopbackInDevelopment_IsAccepted(string baseUrl)
    {
        Validate(With(options => options.BaseUrl = baseUrl), Development).Succeeded.Should().BeTrue();
    }

    [Fact]
    public void Enabled_HttpNonLoopbackInDevelopment_Fails()
    {
        Validate(With(options => options.BaseUrl = "http://engine.test"), Development).Failed.Should().BeTrue();
    }

    [Fact]
    public void Enabled_HttpsInDevelopment_IsAccepted()
    {
        Validate(With(options => options.BaseUrl = "https://engine.test"), Development).Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData(0.49)]
    [InlineData(301d)]
    [InlineData(double.NaN)]
    public void ProbeTimeout_OutOfRangeOrNonFinite_Fails(double value)
        => Validate(With(options => options.ProbeTimeoutSeconds = value), Production).Failed.Should().BeTrue();

    [Theory]
    [InlineData(0.5)]
    [InlineData(300d)]
    public void ProbeTimeout_BoundsAreAccepted(double value)
        => Validate(With(options => options.ProbeTimeoutSeconds = value), Production).Succeeded.Should().BeTrue();

    [Fact]
    public void ProbeTimeout_DefaultIsWithinBounds()
        => Validate(new AiEngineServiceOptions(), Production).Succeeded.Should().BeTrue();

    [Theory]
    [InlineData(65_535)]
    [InlineData(8_388_609)]
    public void MaxResponseBytes_OutOfBounds_Fails(long value)
        => Validate(With(options => options.MaxResponseBytes = value), Production).Failed.Should().BeTrue();

    [Theory]
    [InlineData(AiEngineServiceOptionsValidator.MinimumMaxResponseBytes)]
    [InlineData(8_388_608)]
    public void MaxResponseBytes_BoundsAreAccepted(long value)
        => Validate(With(options => options.MaxResponseBytes = value), Production).Succeeded.Should().BeTrue();

    private static AiEngineServiceOptions ValidEnabled() =>
        new()
        {
            Enabled = true,
            BaseUrl = "https://engine.test",
            ServiceKey = "0123456789abcdef0123456789abcdef",
        };

    private static AiEngineServiceOptions With(Action<AiEngineServiceOptions> mutation)
    {
        var options = ValidEnabled();
        mutation(options);
        return options;
    }

    private static ValidateOptionsResult Validate(AiEngineServiceOptions options, IHostEnvironment environment)
        => new AiEngineServiceOptionsValidator(environment).Validate(null, options);

    private sealed class TestHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string Name { get; set; } = "Test";

        public string ApplicationName { get; set; } = "Urbanova.UnitTests";

        public string EnvironmentName { get; set; } = environmentName;

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
