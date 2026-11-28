using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.UnitTests;

/// <summary>
/// PR3 startup configuration guard: one fragment placeholder, no query token, HTTPS outside
/// Development and HTTP only for loopback hosts in Development. Missing production configuration
/// must fail fast rather than silently using the committed Development default.
/// </summary>
public sealed class PasswordResetOptionsTests
{
    private static PasswordResetOptions Options(string? url = null) => new()
    {
        UrlTemplate = url ?? "http://localhost:5173/reset-password#token={token}",
    };

    private static IHostEnvironment Env(string name) => new FakeEnvironment(name);

    [Fact]
    public void DevelopmentDefault_Passes()
    {
        var action = () => Options().Validate(Env(Environments.Development), urlTemplateConfigured: false);
        action.Should().NotThrow();
    }

    [Fact]
    public void Defaults_MatchApprovedLimits()
    {
        var options = new PasswordResetOptions();
        options.TokenLifetimeMinutes.Should().Be(30);
        options.CooldownSeconds.Should().Be(60);
        options.MaxIssuancesPerHour.Should().Be(5);
    }

    [Fact]
    public void NonDevelopment_ExplicitHttpsFragment_Passes()
    {
        var action = () => Options("https://app.example.com/reset-password#token={token}")
            .Validate(Env(Environments.Production), urlTemplateConfigured: true);
        action.Should().NotThrow();
    }

    [Fact]
    public void NonDevelopment_MissingTemplate_FailsFast()
    {
        var action = () => Options().Validate(Env(Environments.Production), urlTemplateConfigured: false);
        action.Should().Throw<InvalidOperationException>().WithMessage("*Missing PasswordReset:UrlTemplate*");
    }

    [Fact]
    public void NonDevelopment_Http_FailsFast()
    {
        var action = () => Options("http://app.example.com/reset-password#token={token}")
            .Validate(Env(Environments.Production), urlTemplateConfigured: true);
        action.Should().Throw<InvalidOperationException>().WithMessage("*HTTPS*");
    }

    [Fact]
    public void Development_HttpNonLoopback_FailsFast()
    {
        var action = () => Options("http://app.example.com/reset-password#token={token}")
            .Validate(Env(Environments.Development), urlTemplateConfigured: true);
        action.Should().Throw<InvalidOperationException>().WithMessage("*loopback*");
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("https://app.example.com/reset-password")]
    [InlineData("https://app.example.com/reset-password#token={token}&token={token}")]
    [InlineData("https://app.example.com/reset-password?token={token}#fragment")]
    [InlineData("https://app.example.com/reset-password/{token}#fragment")]
    [InlineData("https://user:pass@app.example.com/reset-password#token={token}")]
    [InlineData("ftp://app.example.com/reset-password#token={token}")]
    public void UnsafeOrMalformedTemplate_FailsFast(string url)
    {
        var action = () => Options(url).Validate(Env(Environments.Production), urlTemplateConfigured: true);
        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void InvalidLimits_FailFast()
    {
        new PasswordResetOptions { CooldownSeconds = -1 }
            .Invoking(options => options.Validate(Env(Environments.Development), true))
            .Should().Throw<InvalidOperationException>().WithMessage("*CooldownSeconds*");
        new PasswordResetOptions { TokenLifetimeMinutes = 0 }
            .Invoking(options => options.Validate(Env(Environments.Development), true))
            .Should().Throw<InvalidOperationException>().WithMessage("*TokenLifetimeMinutes*");
        new PasswordResetOptions { MaxIssuancesPerHour = 0 }
            .Invoking(options => options.Validate(Env(Environments.Development), true))
            .Should().Throw<InvalidOperationException>().WithMessage("*MaxIssuancesPerHour*");
    }

    [Fact]
    public void BuildResetUrl_SubstitutesOnlyTheFragmentPlaceholder()
    {
        var options = Options("https://app.example.com/reset-password#token={token}");
        options.BuildResetUrl("abc_-123")
            .Should().Be("https://app.example.com/reset-password#token=abc_-123");
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Urbanova.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
