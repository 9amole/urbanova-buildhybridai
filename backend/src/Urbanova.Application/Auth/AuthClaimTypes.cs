namespace Urbanova.Application.Auth;

/// <summary>Custom claim names shared by token issuance and API authorization.</summary>
public static class AuthClaimTypes
{
    /// <summary>Refresh-token row id that represents the authenticated session.</summary>
    public const string SessionId = "sid";

    /// <summary>Internal operational role claim; never a customer role.</summary>
    public const string PlatformAdmin = "platform_admin";
}
