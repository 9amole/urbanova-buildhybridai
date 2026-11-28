namespace Urbanova.Infrastructure.Email;

/// <summary>
/// Binds to the "Email" configuration section. Credentials (Smtp.Username/Password) must be
/// supplied through user-secrets or environment variables — never committed.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public EmailProvider Provider { get; set; } = EmailProvider.None;

    public string FromAddress { get; set; } = "no-reply@urbanova.local";

    public string FromName { get; set; } = "Urbanova";

    public SmtpOptions Smtp { get; set; } = new();

    /// <summary>FileDrop target folder (Development only), relative to the content root.</summary>
    public string DropPath { get; set; } = "AppData/mail";
}

/// <summary>
/// None  — Development only; messages are logged as NOT delivered (accounts stay unverified).
/// Smtp  — real delivery (any environment).
/// FileDrop — Development only; writes messages to <see cref="EmailOptions.DropPath"/>.
/// Non-Development without a usable provider fails fast at startup.
/// </summary>
public enum EmailProvider
{
    None,
    Smtp,
    FileDrop,
}

public sealed class SmtpOptions
{
    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 587;

    public bool UseStartTls { get; set; } = true;

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}
