using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;
using Urbanova.Application.Auth;
using Urbanova.Application.Organizations;
using Urbanova.Application.Platform;
using Urbanova.Domain;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Pre-populates realistic, ready-to-execute sample payloads and field descriptions
/// for all Module 1 requests in Swagger UI.
/// </summary>
public sealed class Module1SchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type == typeof(LoginRequest))
        {
            schema.Example = new OpenApiObject
            {
                ["email"] = new OpenApiString("sarah.architect@urbanova.io"),
                ["password"] = new OpenApiString("Password123!"),
            };
        }
        else if (context.Type == typeof(RefreshRequest))
        {
            schema.Example = new OpenApiObject
            {
                ["refreshToken"] = new OpenApiString("bIA+K+LyCZaleXmD7UGbGsEAiVe/ad2skI3kgvEZdAM="),
            };
        }
        else if (context.Type == typeof(ChangePasswordRequest))
        {
            schema.Example = new OpenApiObject
            {
                ["currentPassword"] = new OpenApiString("Password123!"),
                ["newPassword"] = new OpenApiString("NewPassword123!"),
                ["confirmPassword"] = new OpenApiString("NewPassword123!"),
            };
        }
        else if (context.Type == typeof(CreateOrganizationRequest))
        {
            if (schema.Properties.TryGetValue("subscriptionPlan", out var prop))
            {
                prop.Description = "0 = Individual, 1 = Professional, 2 = Business, 3 = Enterprise";
            }
            schema.Example = new OpenApiObject
            {
                ["name"] = new OpenApiString("Urban Design Studio"),
                ["subscriptionPlan"] = new OpenApiInteger((int)SubscriptionPlan.Business),
            };
        }
        else if (context.Type == typeof(UpdateOrganizationPlanRequest))
        {
            if (schema.Properties.TryGetValue("subscriptionPlan", out var prop))
            {
                prop.Description = "0 = Individual, 1 = Professional, 2 = Business, 3 = Enterprise";
            }
            schema.Example = new OpenApiObject
            {
                ["subscriptionPlan"] = new OpenApiInteger((int)SubscriptionPlan.Enterprise),
            };
        }
        else if (context.Type == typeof(CreateInvitationRequest))
        {
            if (schema.Properties.TryGetValue("role", out var prop))
            {
                prop.Description = "0 = Member, 1 = Admin (Owner cannot be invited directly; use transfer ownership)";
            }
            schema.Example = new OpenApiObject
            {
                ["email"] = new OpenApiString("marcus.editor@urbanova.io"),
                ["role"] = new OpenApiInteger((int)OrganizationRole.Member),
            };
        }
        else if (context.Type == typeof(UpdateMemberRoleRequest))
        {
            if (schema.Properties.TryGetValue("role", out var prop))
            {
                prop.Description = "0 = Member, 1 = Admin";
            }
            schema.Example = new OpenApiObject
            {
                ["role"] = new OpenApiInteger((int)OrganizationRole.Admin),
            };
        }
        else if (context.Type == typeof(TransferOwnershipRequest))
        {
            if (schema.Properties.TryGetValue("newOwnerId", out var prop))
            {
                prop.Description = "User ID of an active organization member who will become the new Owner";
            }
            schema.Example = new OpenApiObject
            {
                ["newOwnerId"] = new OpenApiString("18eb40cf-e68a-4007-b998-08df389d0c55"),
            };
        }
        else if (context.Type == typeof(UpdateAccountStatusRequest))
        {
            if (schema.Properties.TryGetValue("status", out var prop))
            {
                prop.Description = "1 = Active, 2 = Suspended, 3 = Deactivated";
            }
            schema.Example = new OpenApiObject
            {
                ["status"] = new OpenApiInteger((int)AccountStatus.Suspended),
            };
        }
    }
}
