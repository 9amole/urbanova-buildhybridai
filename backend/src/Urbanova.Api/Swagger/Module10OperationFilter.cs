using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Enriches Module 10 (User Feedback &amp; Learning) operations in Swagger UI with clear summaries,
/// detailed descriptions, parameter examples, and governance boundaries.
/// </summary>
public sealed class Module10OperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath?.Trim('/') ?? "";
        var method = context.ApiDescription.HttpMethod?.ToUpperInvariant() ?? "";

        if (operation.Parameters != null)
        {
            foreach (var param in operation.Parameters)
            {
                if (param.In == ParameterLocation.Path)
                {
                    if (param.Name.Equals("projectId", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "Project Unique Identifier (GUID)";
                        param.Example = new OpenApiString("b1c2d3e4-f5a6-4b7c-8d9e-0f1a2b3c4d5e");
                    }
                    else if (param.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "Feedback Record Unique Identifier (GUID)";
                        param.Example = new OpenApiString("f1a2b3c4-d5e6-4a7b-8c9d-0e1f2a3b4c5d");
                    }
                }
            }
        }

        if (path.Equals("api/projects/{projectId}/feedback", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "FB 1.1 Submit Feedback for Evaluated Output";
            operation.Description = "Records user rating (Positive/Negative), category, and comments against a specific versioned system output from Modules 5-9. Supports optional client idempotency key (FB FR 001 - FB FR 019).";
        }
        else if (path.Equals("api/projects/{projectId}/feedback", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "FB 1.2 List Project Feedback Records";
            operation.Description = "Returns paginated and filtered feedback records for a given project. Accessible to all authorized project members (FB FR 020 - FB FR 024).";
        }
        else if (path.Equals("api/feedback/{id}", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "FB 1.3 Get Feedback Record Details";
            operation.Description = "Retrieves full feedback details alongside chronological, immutable audit history of review state transitions (FB FR 025).";
        }
        else if (path.Equals("api/feedback/{id}/status", StringComparison.OrdinalIgnoreCase) && method == "PATCH")
        {
            operation.Summary = "FB 1.4 Transition Feedback Review Status";
            operation.Description = "Transitions feedback lifecycle status (New -> UnderReview -> Resolved/Rejected) with mandatory outcome on resolution and mandatory reason on rejection (FB FR 026 - FB FR 029).";
        }
        else if (path.Equals("api/feedback/{id}/evaluation-approval", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "FB 1.5 Approve Feedback for Future Evaluation Pipeline";
            operation.Description = "Marks a verified feedback item as eligible for future benchmarking/evaluation datasets without triggering automated model re-training (FB FR 031, FB BR 21).";
        }
        else if (path.Equals("api/feedback/{id}", StringComparison.OrdinalIgnoreCase) && method == "DELETE")
        {
            operation.Summary = "FB 1.6 Delete Feedback Record";
            operation.Description = "Permanently removes a feedback record and associated audit histories. Restricted strictly to Organization Owners.";
        }
        else if (path.Equals("api/projects/{projectId}/feedback/summary", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "FB 1.7 Get Project Feedback Summary Analytics";
            operation.Description = "Calculates descriptive statistics (positive/negative counts, percentages with zero-denominator safety, breakdown by category, module, status) across project feedback (FB FR 030).";
        }
        else if (path.Equals("api/organizations/{id}/feedback/summary", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "FB 1.8 Get Organization Feedback Summary Analytics";
            operation.Description = "Calculates aggregated descriptive feedback statistics across all projects owned by the specified organization. Restricted to Org Owners and Admins (FB FR 030).";
        }
    }
}
