using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.UnitTests;

public sealed class AuthKeyConfigurationTests
{
    [Fact]
    public void Production_WithoutSigningKey_RejectsSharedFallback()
    {
        var services = new ServiceCollection();
        var act = () => AuthDependencyInjection.AddUrbanovaAuth(services, Config(), Env(Environments.Production));
        act.Should().Throw<InvalidOperationException>().WithMessage("*Jwt:Key*");
    }

    [Fact]
    public void Development_WithoutSigningKey_UsesDifferentKeysPerHost()
    {
        var first = ResolveKey(null);
        var second = ResolveKey(null);
        Convert.FromBase64String(first).Length.Should().BeGreaterThanOrEqualTo(32);
        first.Should().NotBe(second);
    }

    [Fact]
    public void ExplicitSigningKey_RemainsStable()
    {
        const string key = "unit-test-only-signing-key-0123456789abcdef";
        ResolveKey(key).Should().Be(key);
    }

    private static string ResolveKey(string? key)
    {
        var services = new ServiceCollection();
        AuthDependencyInjection.AddUrbanovaAuth(services, Config(key), Env(Environments.Development));
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<JwtOptions>>().Value.Key;
    }

    private static IConfiguration Config(string? key = null) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Jwt:Key"] = key,
            ["PasswordReset:UrlTemplate"] = "https://example.com/reset-password#token={token}",
            ["Invitations:UrlTemplate"] = "https://example.com/#/accept-invite?token={token}",
        }).Build();

    private static IHostEnvironment Env(string name) => new TestEnvironment { EnvironmentName = name };
    private sealed class TestEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "KeyConfigurationTests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
