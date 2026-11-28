using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Urbanova.Application.Auth;
using Urbanova.Application.Email;
using Urbanova.Infrastructure.Auth;

namespace Urbanova.Infrastructure.Email;

/// <summary>
/// Email-delivery wiring. Provider policy:
/// Smtp (any environment), FileDrop (Development only), None (Development only — messages
/// are logged as NOT delivered). Non-Development without a usable provider fails fast at
/// startup: wizard registrations create accounts that REQUIRE a delivered verification
/// email, so a silent no-op transport would strand every new account.
/// </summary>
public static class EmailDependencyInjection
{
    public static void AddUrbanovaEmail(
        IServiceCollection services,
        IConfiguration config,
        IHostEnvironment env)
    {
        services.Configure<EmailOptions>(config.GetSection(EmailOptions.SectionName));

        var email = config.GetSection(EmailOptions.SectionName).Get<EmailOptions>() ?? new EmailOptions();

        // Provider policy is validated in this switch, before the unrelated OTP pepper check
        // below, so a misconfigured deployment fails on the transport that cannot deliver mail
        // instead of being pointed at a secret it does not need yet.
        var emailSection = config.GetSection(EmailOptions.SectionName);
        var providerConfigured = !string.IsNullOrWhiteSpace(emailSection[nameof(EmailOptions.Provider)]);
        switch (email.Provider)
        {
            case EmailProvider.Smtp:
                if (string.IsNullOrWhiteSpace(email.Smtp.Host))
                    throw new InvalidOperationException(
                        "Email:Provider is 'Smtp' but Email:Smtp:Host is not configured.");
                if (string.IsNullOrWhiteSpace(email.FromAddress))
                    throw new InvalidOperationException(
                        "Email:Provider is 'Smtp' but Email:FromAddress is not configured.");
                services.AddSingleton<IEmailSender, SmtpEmailSender>();
                break;

            case EmailProvider.FileDrop:
                if (!env.IsDevelopment())
                    throw new InvalidOperationException(
                        "Email:Provider is 'FileDrop', which is Development-only. Configure a real provider for non-Development environments.");
                services.AddSingleton<IEmailSender, FileDropEmailSender>();
                break;

            default:
                if (!env.IsDevelopment())
                {
                    if (!providerConfigured)
                        throw new InvalidOperationException(
                            "Missing email provider. Configure Email:Provider with a transport that can deliver mail outside Development.");
                    throw new InvalidOperationException(
                        "Email:Provider is 'None', which is not permitted outside Development. Configure a real provider so verification emails can be delivered.");
                }
                services.AddSingleton<IEmailSender, NoneEmailSender>();
                break;
        }

        // PR2 OTP hashing pepper. Policy mirrors Jwt:Key: explicit value must be at least
        // 256 bits; Development gets an ephemeral per-process key with a warning; every other
        // environment fails fast so a deployment can never silently hash OTPs with a weak or
        // shared default.
        var verification = config.GetSection(EmailVerificationOptions.SectionName)
                               .Get<EmailVerificationOptions>() ?? new EmailVerificationOptions();
        if (string.IsNullOrWhiteSpace(verification.OtpHashKey))
        {
            if (!env.IsDevelopment())
                throw new InvalidOperationException("Configure EmailVerification:OtpHashKey with a persistent secret of at least 32 UTF-8 bytes.");
            verification.OtpHashKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            Console.WriteLine("[Urbanova] Using an ephemeral Development OTP key; configure EmailVerification:OtpHashKey for persistent verification challenges.");
        }
        else if (Encoding.UTF8.GetByteCount(verification.OtpHashKey) < 32)
        {
            throw new InvalidOperationException(
                "EmailVerification:OtpHashKey must be at least 256 bits (32 bytes when UTF-8 encoded).");
        }

        // Persist the resolved values (covers the ephemeral Development key and keeps OTP
        // limits/lifetimes in one validated options object).
        services.Configure<EmailVerificationOptions>(o =>
        {
            o.TokenLifetimeHours = verification.TokenLifetimeHours;
            o.UrlTemplate = verification.UrlTemplate;
            o.OtpHashKey = verification.OtpHashKey;
            o.OtpLifetimeMinutes = verification.OtpLifetimeMinutes;
            o.OtpMaxAttempts = verification.OtpMaxAttempts;
            o.OtpResendCooldownSeconds = verification.OtpResendCooldownSeconds;
            o.OtpMaxIssuancesPerHour = verification.OtpMaxIssuancesPerHour;
        });

        services.AddSingleton<IEmailOtpCodeService, EmailOtpCodeService>();
        services.AddSingleton<ChannelEmailQueue>();
        services.AddSingleton<IEmailQueue>(sp => sp.GetRequiredService<ChannelEmailQueue>());
        services.AddHostedService<EmailDispatchService>();
    }
}
