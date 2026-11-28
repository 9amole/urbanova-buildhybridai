using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Enriches Module 2 (Project Management) operations in Swagger UI with clear summaries,
/// detailed descriptions, and parameter examples.
/// </summary>
public sealed class Module2OperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath?.Trim('/') ?? "";
        var method = context.ApiDescription.HttpMethod?.ToUpperInvariant() ?? "";

        // Provide parameter descriptions and examples for Project IDs
        if (operation.Parameters != null)
        {
            foreach (var param in operation.Parameters)
            {
                if (param.In == ParameterLocation.Path)
                {
                    if (param.Name.Equals("id", StringComparison.OrdinalIgnoreCase) && path.StartsWith("api/projects", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "Project Unique Identifier (GUID)";
                        param.Example = new OpenApiString("b1c2d3e4-f5a6-4b7c-8d9e-0f1a2b3c4d5e");
                    }
                    else if (param.Name.Equals("projectId", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "Project Unique Identifier (GUID)";
                        param.Example = new OpenApiString("b1c2d3e4-f5a6-4b7c-8d9e-0f1a2b3c4d5e");
                    }
                }
            }
        }

        if (path.Equals("api/projects", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "PM 1.1 Create Project";
            operation.Description = "Creates a new urban design project with site coordinates, boundary, metadata (ProjectType, AnalysisObjective). Links to caller's active organization if applicable.";
        }
        else if (path.Equals("api/projects", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "PM 1.2 List Accessible Projects";
            operation.Description = "Returns a paginated list of projects accessible to the authenticated user (Owner, Org Admin, or Project Member) along with child records count summary.";
        }
        else if (path.Equals("api/projects/{id}", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "PM 1.3 Get Project By ID";
            operation.Description = "Returns project details, site coordinates, boundary, metadata, and associated records summary. Requires View access.";
        }
        else if (path.Equals("api/projects/{id}", StringComparison.OrdinalIgnoreCase) && method == "PUT")
        {
            operation.Summary = "PM 1.4 Update Project";
            operation.Description = "Updates permitted project metadata and site information. Optimistic concurrency checked via RowVersion. Marks previous analysis runs as stale if coordinates or boundary change.";
        }
        else if (path.Equals("api/projects/{id}", StringComparison.OrdinalIgnoreCase) && method == "DELETE")
        {
            operation.Summary = "PM 1.5 Delete Project";
            operation.Description = "Deletes a project and all associated resources atomically in explicit dependency order. Requires Project Owner or Organization Admin.";
        }
        else if (path.Equals("api/projects/{id}/readiness", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "PM 1.6 Check Analysis Readiness";
            operation.Description = "Pre-analysis verification: checks for valid site coordinates, validated engineering files, and current analysis status. Returns missing inputs and warnings.";
        }
        else if (path.Equals("api/projects/{projectId}/members", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "PM 2.1 List Project Members";
            operation.Description = "Lists users assigned directly to this project with their roles (Project Editor, Project Viewer).";
        }
        else if (path.Equals("api/projects/{projectId}/members", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "PM 2.2 Assign Project Member";
            operation.Description = "Assigns an active organization member to the project with an Editor or Viewer role. Requires Project Owner or Organization Admin.";
        }
        else if (path.Equals("api/projects/{projectId}/members/{userId}", StringComparison.OrdinalIgnoreCase) && method == "DELETE")
        {
            operation.Summary = "PM 2.3 Remove Project Member";
            operation.Description = "Removes a user's assigned role from the project. Requires Project Owner or Organization Admin.";
        }
    }
}
