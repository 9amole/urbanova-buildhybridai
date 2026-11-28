using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Enriches Module 5 (Analysis Engine) operations in Swagger UI with clear summaries,
/// detailed descriptions, parameter examples, and scientific validation notes.
/// </summary>
public sealed class Module5OperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath?.Trim('/') ?? "";
        var method = context.ApiDescription.HttpMethod?.ToUpperInvariant() ?? "";

        // Provide parameter descriptions and examples for Project and Run IDs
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
                    else if (param.Name.Equals("runId", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "Analysis Run Unique Identifier (GUID)";
                        param.Example = new OpenApiString("a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d");
                    }
                }
            }
        }

        if (path.Equals("api/analysis/types", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "AE 1.1 List Supported Environmental Analysis Types";
            operation.Description = "Returns the explicit registry of environmental analysis types enabled for the Phase 1 MVP (HeatAnalysis) alongside candidate/planned analyses (GreenArea, BuildingDensity, SunExposure, Shading, Wind, OutdoorComfort) with their requirements and validation statuses (AE FR 001, BR 01).";
        }
        else if (path.Equals("api/projects/{projectId}/analysis/readiness", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "AE 1.2 Validate Environmental Analysis Readiness";
            operation.Description = "Performs pre-flight validation verifying project site coordinates, validated engineering file geometry, and parameter ranges. Distinguishes missing parameters from genuine numeric zero (AE FR 002, BR 02, BR 03).";
        }
        else if (path.Equals("api/projects/{projectId}/analysis", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "AE 1.3 List Project Environmental Analysis Runs";
            operation.Description = "Retrieves all successful environmental analysis runs for the project, including input hashes, current staleness indicator (IsCurrent), and execution timestamps (AE FR 018, AE FR 019).";
        }
        else if (path.Equals("api/projects/{projectId}/analysis", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "AE 1.4 Execute Environmental Analysis (Heat Analysis)";
            operation.Description = "Executes the deterministic Heat Analysis workflow, calculating LandSurfaceTempProxy in Celsius across design polygons, applying versioned classification thresholds, and grouping contiguous findings into thermal zones via Union-Find (AE FR 003, AE FR 005, AE FR 008).";
        }
        else if (path.Equals("api/analysis/{runId}", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "AE 1.5 Get Analysis Run Details";
            operation.Description = "Retrieves an environmental analysis run by ID, returning its classified values, clustered thermal zones, method provenance, configuration snapshot, and explicit scientific limitations (AE FR 014, AE FR 018).";
        }
    }
}
