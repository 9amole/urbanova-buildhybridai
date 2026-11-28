using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Orders and describes OpenAPI tags so Module 1, 2, and 3 tags appear prominently and descriptively.
/// </summary>
public sealed class SwaggerTagOrderDocumentFilter : IDocumentFilter
{
    public void Apply(OpenApiDocument swaggerDoc, DocumentFilterContext context)
    {
        var orderedTags = new List<OpenApiTag>
        {
            new()
            {
                Name = "Auth",
                Description = "🔐 **Authentication & Registration** — User signup, login, JWT token refresh, email verification (6-digit OTP & link), and password reset flows.",
            },
            new()
            {
                Name = "Account",
                Description = "👤 **Account & Sessions** — Current user profile (/me), authenticated password change, active sessions monitoring, and single/bulk session termination.",
            },
            new()
            {
                Name = "Organizations",
                Description = "🏢 **Organizations & RBAC** — Multi-tenant organization management, member directory, role assignment, email invitations, and two-step ownership transfer.",
            },
            new()
            {
                Name = "PlatformAdmin",
                Description = "🛡️ **Platform Administration** — Operational administration: global organization directory and administrative user account status management (active/suspended/deactivated).",
            },
            new()
            {
                Name = "Projects",
                Description = "📁 **Module 2: Project Management** — Urban design project creation (coordinate & boundary workflows), metadata lifecycle, analysis readiness verification, and project-level RBAC (Editor / Viewer).",
            },
            new()
            {
                Name = "Files",
                Description = "📄 **Module 3: Input Processing & Data Ingestion** — Engineering file upload, format validation, spatial reference and CRS checks, usable geometry extraction, and pre-flight analysis readiness.",
            },
            new()
            {
                Name = "Analysis",
                Description = "🌡️ **Module 5: Analysis Engine** — Supported environmental analysis registry, pre-flight readiness checks, deterministic Heat Analysis (LandSurfaceTempProxy), thermal classification, spatial adjacency grouping (Union-Find), and provenance tracking.",
            },
            new()
            {
                Name = "Scenarios",
                Description = "📐 **Scenarios** — Urban design master plan scenarios and alternative proposals.",
            },
            new()
            {
                Name = "PipelineAnalysis",
                Description = "🔬 **Scientific Analysis Pipeline** — Environmental analysis execution, progress polling, and results.",
            },
            new()
            {
                Name = "CostEstimates",
                Description = "💰 **Cost Estimates** — Infrastructure costing and Bill of Quantities estimation.",
            },
            new()
            {
                Name = "Reports",
                Description = "📊 **Reports** — Comprehensive project summary and export generation.",
            },
        };

        // Preserve any additional tags discovered from other controllers
        var existingTagNames = new HashSet<string>(orderedTags.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
        if (swaggerDoc.Tags != null)
        {
            foreach (var tag in swaggerDoc.Tags)
            {
                if (!existingTagNames.Contains(tag.Name))
                {
                    orderedTags.Add(tag);
                }
            }
        }

        swaggerDoc.Tags = orderedTags;
    }
}
