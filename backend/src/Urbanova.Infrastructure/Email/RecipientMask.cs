namespace Urbanova.Infrastructure.Email;

/// <summary>Masks a recipient address for logs (first character + domain) — never the body.</summary>
internal static class RecipientMask
{
    public static string Apply(string email)
    {
        var at = email.IndexOf('@');
        return at <= 0 ? "***" : $"{email[0]}***{email[at..]}";
    }
}
