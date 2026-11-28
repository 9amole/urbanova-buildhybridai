using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Enriches Module 3 (Input Processing & Data Ingestion) operations in Swagger UI with clear summaries,
/// detailed descriptions, format capabilities, and parameter examples.
/// </summary>
public sealed class Module3OperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var path = context.ApiDescription.RelativePath?.Trim('/') ?? "";
        var method = context.ApiDescription.HttpMethod?.ToUpperInvariant() ?? "";

        // Provide parameter descriptions and examples for Project and File IDs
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
                    else if (param.Name.Equals("fileId", StringComparison.OrdinalIgnoreCase))
                    {
                        param.Description = "Engineering File Unique Identifier (GUID)";
                        param.Example = new OpenApiString("f1a2b3c4-d5e6-4f7a-8b9c-0d1e2f3a4b5c");
                    }
                }
            }
        }

        if (path.Equals("api/projects/{projectId}/files", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "IP 1.1 Upload Engineering File";
            operation.Description = "Uploads a supported geospatial or engineering asset (MVP: GeoJSON .geojson/.json) to the target project. Performs synchronous eager validation, SHA-256 deduplication, and stores metadata.";
        }
        else if (path.Equals("api/projects/{projectId}/files", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "IP 1.2 List Project Files";
            operation.Description = "Retrieves all engineering files associated with the specified project, including format detection, validation status, file sizes, and metadata summaries.";
        }
        else if (path.Equals("api/files/{fileId}", StringComparison.OrdinalIgnoreCase) && method == "GET")
        {
            operation.Summary = "IP 1.3 Get File Details";
            operation.Description = "Retrieves file metadata, validation status, SHA-256 hash, and structural diagnostics for a specific engineering file.";
        }
        else if (path.Equals("api/files/{fileId}/validate", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "IP 1.4 Re-Validate Stored File";
            operation.Description = "Re-executes structural and spatial validation against the stored file content in-place without producing duplicate records.";
        }
        else if (path.Equals("api/files/{fileId}/extract-geometry", StringComparison.OrdinalIgnoreCase) && method == "POST")
        {
            operation.Summary = "IP 1.5 Extract Usable Geometry";
            operation.Description = "Extracts normalized polygonal geometry (rings, planar areas, bounding boxes) from a validated engineering file. Rejects non-polygonal or invalid geometries.";
        }
        else if (path.Equals("api/files/{fileId}", StringComparison.OrdinalIgnoreCase) && method == "DELETE")
        {
            operation.Summary = "IP 1.6 Delete File";
            operation.Description = "Removes the engineering file record and cleans up stored assets on disk. Dependent analysis runs preserve historical input snapshots.";
        }
    }
}
