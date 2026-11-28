using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Urbanova.Infrastructure.Organizations;

namespace Urbanova.UnitTests;

/// <summary>
/// Module 1 invitation configuration guard: one fragment placeholder, no query token,
/// HTTPS outside Development and HTTP only for loopback hosts in Development. Missing
/// production configuration must fail fast instead of emailing unusable links.
/// </summary>
public sealed class InvitationOptionsTests
{
    private static InvitationOptions Options(string? url = null) => new()
    {
        UrlTemplate = url ?? "http://localhost:5173/#/accept-invite?token={token}",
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
        var options = new InvitationOptions();
        options.TokenLifetimeDays.Should().Be(7);
        options.UrlTemplate.Should().Be("http://localhost:5173/#/accept-invite?token={token}");
    }

    [Fact]
    public void NonDevelopment_ExplicitHttpsFragment_Passes()
    {
        var action = () => Options("https://app.example.com/#/accept-invite?token={token}")
            .Validate(Env(Environments.Production), urlTemplateConfigured: true);
        action.Should().NotThrow();
    }

    [Fact]
    public void NonDevelopment_MissingTemplate_FailsFast()
    {
        var action = () => Options().Validate(Env(Environments.Production), urlTemplateConfigured: false);
        action.Should().Throw<InvalidOperationException>().WithMessage("*Missing Invitations:UrlTemplate*");
    }

    [Fact]
    public void NonDevelopment_Http_FailsFast()
    {
        var action = () => Options("http://app.example.com/#/accept-invite?token={token}")
            .Validate(Env(Environments.Production), urlTemplateConfigured: true);
        action.Should().Throw<InvalidOperationException>().WithMessage("*HTTPS*");
    }

    [Fact]
    public void Development_HttpNonLoopback_FailsFast()
    {
        var action = () => Options("http://app.example.com/#/accept-invite?token={token}")
            .Validate(Env(Environments.Development), urlTemplateConfigured: true);
        action.Should().Throw<InvalidOperationException>().WithMessage("*loopback*");
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("https://app.example.com/#/accept-invite")]
    [InlineData("https://app.example.com/#/accept-invite?token={token}&token={token}")]
    [InlineData("https://app.example.com/accept-invite?token={token}#/done")]
    [InlineData("https://app.example.com/accept-invite/{token}")]
    [InlineData("https://user:pass@app.example.com/#/accept-invite?token={token}")]
    [InlineData("ftp://app.example.com/#/accept-invite?token={token}")]
    public void UnsafeOrMalformedTemplate_FailsFast(string url)
    {
        var action = () => Options(url).Validate(Env(Environments.Production), urlTemplateConfigured: true);
        action.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void InvalidLifetime_FailsFast()
    {
        new InvitationOptions { TokenLifetimeDays = 0 }
            .Invoking(options => options.Validate(Env(Environments.Development), true))
            .Should().Throw<InvalidOperationException>().WithMessage("*TokenLifetimeDays*");
    }

    [Fact]
    public void BuildAcceptUrl_SubstitutesOnlyTheFragmentPlaceholder()
    {
        var options = Options("https://app.example.com/#/accept-invite?token={token}");
        options.BuildAcceptUrl("abc_-123")
            .Should().Be("https://app.example.com/#/accept-invite?token=abc_-123");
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
