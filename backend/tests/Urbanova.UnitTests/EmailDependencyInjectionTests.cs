using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Urbanova.Application.Email;
using Urbanova.Infrastructure.Email;

namespace Urbanova.UnitTests;

/// <summary>
/// VULN-004: provider policy for verification-email delivery. Non-Development must never
/// start with a transport that cannot deliver (wizard accounts would be stranded without a
/// verification email), and FileDrop must never be usable outside Development.
/// </summary>
public sealed class EmailDependencyInjectionTests
{
    private static IConfiguration Config(params (string Key, string Value)[] pairs) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(pairs.ToDictionary(p => p.Key, p => (string?)p.Value))
            .Build();

    private static IHostEnvironment Env(string name) => new FakeHostEnvironment { EnvironmentName = name };

    [Fact]
    public void NoneProvider_OutsideDevelopment_FailsFast()
    {
        var act = () => EmailDependencyInjection.AddUrbanovaEmail(
            new ServiceCollection(), Config(("Email:Provider", "None")), Env(Environments.Production));

        act.Should().Throw<InvalidOperationException>().WithMessage("*Email:Provider*");
    }

    [Fact]
    public void MissingProvider_OutsideDevelopment_FailsFast()
    {
        var act = () => EmailDependencyInjection.AddUrbanovaEmail(
            new ServiceCollection(), Config(), Env(Environments.Production));

        act.Should().Throw<InvalidOperationException>().WithMessage("*Missing email provider*");
    }

    [Fact]
    public void FileDropProvider_OutsideDevelopment_FailsFast()
    {
        var act = () => EmailDependencyInjection.AddUrbanovaEmail(
            new ServiceCollection(), Config(("Email:Provider", "FileDrop")), Env(Environments.Production));

        act.Should().Throw<InvalidOperationException>().WithMessage("*Development-only*");
    }

    [Fact]
    public void SmtpProvider_WithoutHost_FailsFast()
    {
        var act = () => EmailDependencyInjection.AddUrbanovaEmail(
            new ServiceCollection(), Config(("Email:Provider", "Smtp")), Env(Environments.Production));

        act.Should().Throw<InvalidOperationException>().WithMessage("*Smtp:Host*");
    }

    [Fact]
    public void FileDropProvider_InDevelopment_RegistersSenderAndQueue()
    {
        var services = new ServiceCollection();
        EmailDependencyInjection.AddUrbanovaEmail(
            services, Config(("Email:Provider", "FileDrop")), Env(Environments.Development));

        services.Should().Contain(d => d.ServiceType == typeof(IEmailSender));
        services.Should().Contain(d => d.ServiceType == typeof(IEmailQueue));
    }

    [Fact]
    public void SmtpProvider_WithHost_RegistersOutsideDevelopment()
    {
        var services = new ServiceCollection();
        EmailDependencyInjection.AddUrbanovaEmail(
            services,
            Config(
                ("Email:Provider", "Smtp"),
                ("Email:Smtp:Host", "smtp.example.com"),
                ("EmailVerification:OtpHashKey", "unit-test-otp-hash-key-0123456789abcdef")),
            Env(Environments.Production));

        services.Should().Contain(d => d.ServiceType == typeof(IEmailSender));
    }

    [Fact]
    public void MissingOtpHashKey_OutsideDevelopment_FailsFast()
    {
        var act = () => EmailDependencyInjection.AddUrbanovaEmail(
            new ServiceCollection(),
            Config(
                ("Email:Provider", "Smtp"),
                ("Email:Smtp:Host", "smtp.example.com")),
            Env(Environments.Production));

        act.Should().Throw<InvalidOperationException>().WithMessage("*OtpHashKey*");
    }

    [Fact]
    public void WeakOtpHashKey_OutsideDevelopment_FailsFast()
    {
        var act = () => EmailDependencyInjection.AddUrbanovaEmail(
            new ServiceCollection(),
            Config(
                ("Email:Provider", "Smtp"),
                ("Email:Smtp:Host", "smtp.example.com"),
                ("EmailVerification:OtpHashKey", "too-short")),
            Env(Environments.Production));

        act.Should().Throw<InvalidOperationException>().WithMessage("*OtpHashKey*256 bits*");
    }

    [Fact]
    public void MissingOtpHashKey_InDevelopment_UsesEphemeralKey()
    {
        var services = new ServiceCollection();
        EmailDependencyInjection.AddUrbanovaEmail(
            services, Config(("Email:Provider", "FileDrop")), Env(Environments.Development));
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<
            Microsoft.Extensions.Options.IOptions<Urbanova.Infrastructure.Auth.EmailVerificationOptions>>();
        options.Value.OtpHashKey.Should().NotBeNullOrWhiteSpace();
        options.Value.OtpHashKey.Length.Should().BeGreaterThanOrEqualTo(32);
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "urbanova-tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
