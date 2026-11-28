using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Enriches Module 1 operations with sequential summaries, detailed descriptions,
/// pre-populated parameter examples, and security indicators.
/// </summary>
public sealed class Module1OperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath?.Trim('/') ?? "";
        var method = context.ApiDescription.HttpMethod?.ToUpperInvariant() ?? "";

        // Check if endpoint is anonymous - if so, make security list empty so lock icon is not shown
        var isAnonymous = context.ApiDescription.ActionDescriptor.EndpointMetadata
            .OfType<AllowAnonymousAttribute>()
            .Any();

        if (isAnonymous)
        {
            operation.Security = new List<OpenApiSecurityRequirement>();
        }

        // Apply path parameter examples and descriptions
        if (operation.Parameters != null)
        {
            foreach (var param in operation.Parameters)
            {
                if (param.In == ParameterLocation.Path)
                {
                    if (param.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
                    {
                        if (path.StartsWith("api/organizations", StringComparison.OrdinalIgnoreCase))
                        {
                            param.Description = "Organization (Company) Unique Identifier (GUID)";
                            param.Example = new OpenApiString("9791909d-280b-4d4f-ba8b-c267b17982a7");
                        }
                        else if (path.Contains("sessions", StringComparison.OrdinalIgnoreCase))
                        {
                            param.Description = "Session Unique Identifier (GUID)";
                            param.Example = new OpenApiString("c89138f0-ce96-48dc-9cfd-fe000e0bab62");
                        }
                    }
                    else if (param.Name.Equals("userId", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "User Unique Identifier (GUID)";
                        param.Example = new OpenApiString("72d0e137-7737-4987-b996-08df389d0c55");
                    }
                    else if (param.Name.Equals("invitationId", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "Invitation Unique Identifier (GUID)";
                        param.Example = new OpenApiString("e1d24774-3fc1-4958-9c62-eaa1f93b1c0b");
                    }
                    else if (param.Name.Equals("transferId", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "Ownership Transfer Proposal Identifier (GUID)";
                        param.Example = new OpenApiString("3af7962b-0f5f-4370-9b97-08c96e91d76c");
                    }
                }
                else if (param.In == ParameterLocation.Query && param.Name.Equals("limit", StringComparison.OrdinalIgnoreCase))
                {
                    param.Description = "Maximum number of audit logs to return (default 50)";
                    param.Example = new OpenApiInteger(50);
                }
            }
        }

        // Operation-specific summaries and descriptions
        if (path.Equals("api/auth/register", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.1 Simple Registration";
            operation.Description = "Registers a new user account with personal profile details. Returns 201 Created with JWT tokens, or 202 Accepted if email verification is required.";
        }
        else if (path.Equals("api/auth/register-with-company", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.2 Multi-Step Wizard: Register Account + Organization";
            operation.Description = "Atomically registers a user account, company profile, and creates Owner membership in a single transactional unit.";
        }
        else if (path.Equals("api/auth/login", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.3 User Login";
            operation.Description = "Authenticates using email and password. Returns 200 OK with JWT accessToken, refreshToken, and user profile.";
        }
        else if (path.Equals("api/auth/refresh", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.4 Refresh Access Token";
            operation.Description = "Exchanges a valid refresh token for a new access token and rotated refresh token with automatic replay detection.";
        }
        else if (path.Equals("api/auth/verify-email", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.5 Verify Email (Direct Token Link)";
            operation.Description = "Redeems a single-use verification token received via email link to activate the user account.";
        }
        else if (path.Equals("api/auth/verify-email/otp", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.6 Verify Email (6-digit OTP Code)";
            operation.Description = "Verifies email address using the 6-digit numeric OTP code sent to the user's inbox.";
        }
        else if (path.Equals("api/auth/resend-verification", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.7 Resend Verification Code / Link";
            operation.Description = "Requests a new verification code or email link. Rate limited to 5 requests/hour per IP.";
        }
        else if (path.Equals("api/auth/forgot-password", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.8 Request Password Reset";
            operation.Description = "Initiates password reset. Always returns 202 Accepted neutrally to prevent account enumeration.";
        }
        else if (path.Equals("api/auth/reset-password", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "1.9 Reset Password with Token";
            operation.Description = "Resets account password using a single-use token and a new password adhering to complexity requirements.";
        }
        else if (path.Equals("api/auth/me", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "2.1 Get Current User Profile";
            operation.Description = "Requires Bearer token. Returns authenticated user ID, email, display name, professional role, and linked company.";
        }
        else if (path.Equals("api/auth/change-password", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "2.2 Change Password (Authenticated)";
            operation.Description = "Requires Bearer token. Updates user password after validating the current password.";
        }
        else if (path.Equals("api/auth/logout", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "2.3 Logout Current Session";
            operation.Description = "Requires Bearer token. Revokes the current session and associated refresh token.";
        }
        else if (path.Equals("api/auth/sessions", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "2.4 List Active Sessions";
            operation.Description = "Requires Bearer token. Lists all currently active sessions for the authenticated user, highlighting the current one.";
        }
        else if (path.StartsWith("api/auth/sessions/") && path.EndsWith("/revoke") && method == "POST")
        {
            operation.Summary = "2.5 Revoke Specific Session";
            operation.Description = "Requires Bearer token. Terminates a specific active session by its ID.";
        }
        else if (path.Equals("api/auth/sessions/revoke-others", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "2.6 Revoke All Other Sessions";
            operation.Description = "Requires Bearer token. Terminates all active sessions except the caller's current session.";
        }
        else if (path.Equals("api/organizations", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "3.1 Create Organization";
            operation.Description = "Requires Bearer token. Creates a new organization/company. Creator automatically becomes the Owner.";
        }
        else if (path.Equals("api/organizations/{id}", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "3.2 Get Organization Details";
            operation.Description = "Requires Bearer token. Retrieves organization metadata and members list. Caller must be an active member.";
        }
        else if (path.Equals("api/organizations/{id}/subscription-plan", StringComparison.OrdinalIgnoreCase) && method == "PUT")
        {
            operation.Summary = "3.3 Update Subscription Plan";
            operation.Description = "Requires Owner role. Updates subscription tier (0=Individual, 1=Professional, 2=Business, 3=Enterprise).";
        }
        else if (path.Equals("api/organizations/{id}/members", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "3.4 List Organization Members";
            operation.Description = "Requires Bearer token. Lists all active members and their roles in the organization.";
        }
        else if (path.Equals("api/organizations/{id}/members/{userId}/role", StringComparison.OrdinalIgnoreCase) && method == "PUT")
        {
            operation.Summary = "3.5 Update Member Role";
            operation.Description = "Requires Owner/Admin role. Updates member role (0=Member, 1=Admin). Owner cannot demote self without ownership transfer.";
        }
        else if (path.Equals("api/organizations/{id}/members/{userId}", StringComparison.OrdinalIgnoreCase) && method == "DELETE")
        {
            operation.Summary = "3.6 Remove Member";
            operation.Description = "Requires Owner/Admin role. Immediately removes a member from the organization.";
        }
        else if (path.Equals("api/organizations/{id}/invitations", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "3.7 List Pending Invitations";
            operation.Description = "Requires Owner/Admin role. Lists pending member invitations for the organization.";
        }
        else if (path.Equals("api/organizations/{id}/invitations", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "3.8 Invite Member";
            operation.Description = "Requires Owner/Admin role. Sends an invitation email with a secure join link (0=Member, 1=Admin).";
        }
        else if (path.Contains("/invitations/") && path.EndsWith("/resend") && method == "POST")
        {
            operation.Summary = "3.9 Resend Invitation";
            operation.Description = "Requires Owner/Admin role. Resends invitation email with refreshed expiration.";
        }
        else if (path.Contains("/invitations/") && path.EndsWith("/revoke") && method == "POST")
        {
            operation.Summary = "3.10 Revoke Invitation";
            operation.Description = "Requires Owner/Admin role. Cancels a pending invitation.";
        }
        else if (path.Equals("api/organizations/invitations/accept", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "3.11 Accept Invitation";
            operation.Description = "Requires Bearer token of invitee. Redeems single-use invitation token from email link fragment.";
        }
        else if (path.Equals("api/organizations/{id}/transfer-ownership", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "4.1 Initiate Ownership Transfer";
            operation.Description = "Requires Owner role. Proposes transferring organization ownership to another active member.";
        }
        else if (path.Equals("api/organizations/{id}/transfer-ownership/pending", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "4.2 Get Pending Ownership Transfer";
            operation.Description = "Requires Bearer token. Checks if there is an active pending ownership transfer proposal.";
        }
        else if (path.Contains("/transfer-ownership/") && path.EndsWith("/accept") && method == "POST")
        {
            operation.Summary = "4.3 Accept Ownership Transfer";
            operation.Description = "Requires proposed new Owner. Formally accepts ownership transfer, promoting caller to Owner and former Owner to Admin.";
        }
        else if (path.Contains("/transfer-ownership/") && path.EndsWith("/cancel") && method == "POST")
        {
            operation.Summary = "4.4 Cancel Ownership Transfer";
            operation.Description = "Requires current Owner. Cancels a pending ownership transfer proposal.";
        }
        else if (path.Equals("api/organizations/{id}/audit", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "3.12 List Organization Audit Logs";
            operation.Description = "Requires Owner/Admin role. Returns security and membership audit log trail.";
        }
        else if (path.Equals("api/platform/organizations", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "5.1 List All Organizations (Platform Admin)";
            operation.Description = "Requires Platform Admin policy. Internal administrative directory of all organizations.";
        }
        else if (path.Equals("api/platform/accounts/{userId}/status", StringComparison.OrdinalIgnoreCase) && method == "PUT")
        {
            operation.Summary = "5.2 Update Account Status (Platform Admin)";
            operation.Description = "Requires Platform Admin policy. Suspend or activate any user account (1=Active, 2=Suspended, 3=Deactivated).";
        }
    }
}
