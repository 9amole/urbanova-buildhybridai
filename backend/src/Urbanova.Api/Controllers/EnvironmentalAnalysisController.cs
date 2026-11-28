using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Urbanova.Application.Analysis;
using Urbanova.Application.Common;

namespace Urbanova.Api.Controllers;

/// <summary>
/// Module 5: Environmental Analysis Engine metadata, readiness, and project run queries.
/// Keeps the legacy HeatV01 AnalysisController focused solely on run execution while
/// exposing the Module 5 Supported Analysis Registry and Pre-flight Readiness Verification.
/// </summary>
[ApiController]
[Route("api")]
[Authorize]
[Produces("application/json")]
public sealed class EnvironmentalAnalysisController(
    IAnalysisService analysis,
    ICurrentUserService me) : ControllerBase
{
    private Guid OwnerId() => me.UserId ?? Guid.Empty;

    /// <summary>
    /// Lists all supported and candidate environmental analysis types with their implementation and validation status (AE FR 001, BR 01).
    /// </summary>
    [HttpGet("analysis/types")]
    [ProducesResponseType(typeof(IReadOnlyList<SupportedAnalysisTypeDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SupportedAnalysisTypeDto>>> GetSupportedTypes(CancellationToken ct)
    {
        var types = await analysis.GetSupportedTypesAsync(ct);
        var dtos = types.Select(t => new SupportedAnalysisTypeDto(
            AnalysisType: t.AnalysisType,
            DisplayName: t.DisplayName,
            Purpose: t.Purpose,
            Status: t.Status.ToString(),
            ScientificValidationStatus: t.ScientificValidationStatus,
            Metric: t.Metric,
            Unit: t.Unit,
            Method: t.Method,
            MethodVersion: t.MethodVersion,
            EngineName: t.EngineName,
            RequiredInputs: t.RequiredInputs,
            OptionalInputs: t.OptionalInputs,
            SupportedOutputs: t.SupportedOutputs,
            Prerequisites: t.Prerequisites,
            Limitations: t.Limitations)).ToList();

        return Ok(dtos);
    }

    /// <summary>
    /// Performs a pre-flight readiness validation for a project before executing an analysis (AE FR 002, BR 02, BR 03).
    /// </summary>
    [HttpGet("projects/{projectId:guid}/analysis/readiness")]
    [ProducesResponseType(typeof(AnalysisReadinessDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AnalysisReadinessDto>> CheckReadiness(
        Guid projectId,
        [FromQuery] string? type,
        [FromQuery] Guid? fileId,
        CancellationToken ct)
    {
        try
        {
            var result = await analysis.CheckReadinessAsync(OwnerId(), projectId, type, fileId, parameters: null, ct);
            return Ok(result);
        }
        catch (AnalysisException ex)
        {
            return Map(ex);
        }
    }

    /// <summary>
    /// Lists all successful analysis runs associated with the specified project (AE FR 018, AE FR 021).
    /// </summary>
    [HttpGet("projects/{projectId:guid}/analysis")]
    [ProducesResponseType(typeof(IReadOnlyList<AnalysisRunResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<AnalysisRunResponse>>> ListByProject(
        Guid projectId,
        CancellationToken ct)
    {
        try
        {
            var runs = await analysis.ListRunsAsync(OwnerId(), projectId, ct);
            return Ok(runs);
        }
        catch (AnalysisException ex)
        {
            return Map(ex);
        }
    }

    private ActionResult Map(AnalysisException ex) => ex.ErrorCode switch
    {
        "NOT_FOUND" => NotFound(),
        "FORBIDDEN" => Forbid(),
        "INVALID_FILE" or "GEOMETRY_EXTRACTION_FAILED"
            or "UNSUPPORTED_ANALYSIS_TYPE" or "UNAPPROVED_CLUSTERING_METHOD"
            or "INVALID_CLASSIFICATION_THRESHOLDS" or "INCOMPATIBLE_UNITS_OR_CRS"
            or "ANALYSIS_READINESS_FAILED" => StatusCode(
            StatusCodes.Status422UnprocessableEntity,
            ProblemDetail(ex.ErrorCode, ex.Message, StatusCodes.Status422UnprocessableEntity)),
        "INVALID_SCENARIO_PARAMETER" or "UNSUPPORTED_SCENARIO_PARAMETER"
            or "TOO_MANY_SCENARIO_PARAMETERS" or "INVALID_ANALYSIS_PARAMETER" => BadRequest(
            ProblemDetail(ex.ErrorCode, ex.Message, StatusCodes.Status400BadRequest)),
        _ => StatusCode(
            StatusCodes.Status500InternalServerError,
            ProblemDetail(ex.ErrorCode, ex.Message, StatusCodes.Status500InternalServerError)),
    };

    private ProblemDetails ProblemDetail(string code, string detail, int status) => new()
    {
        Type = $"https://urbanova.local/errors/{code.ToLowerInvariant()}",
        Title = code,
        Status = status,
        Detail = detail,
        Instance = Request.Path,
        Extensions = { ["traceId"] = HttpContext.TraceIdentifier, ["code"] = code },
    };
}
