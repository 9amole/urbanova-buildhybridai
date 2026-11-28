using Urbanova.Application.Email;
using Urbanova.Domain;

namespace Urbanova.Infrastructure.Email;

/// <summary>
/// Formats outbound organization invitation emails. The raw token is only present in the link
/// and is never stored in the database or logged.
/// </summary>
internal static class InvitationEmail
{
    public static EmailMessage Compose(
        string to,
        string companyName,
        OrganizationRole role,
        string acceptUrl,
        int tokenLifetimeDays)
    {
        var body =
            $"""
            Hello,

            You have been invited to join {companyName} on Urbanova as {role}.

            To accept this invitation and access shared projects and resources, follow this link:
            {acceptUrl}

            This link can be used once and expires in {tokenLifetimeDays} days.
            If you did not expect this invitation, you can safely ignore this email.
            """;

        return new EmailMessage(to, $"Invitation to join {companyName} on Urbanova", body);
    }
}
