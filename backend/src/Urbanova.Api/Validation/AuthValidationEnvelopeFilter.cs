using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Urbanova.Api.Validation;

/// <summary>
/// Result filter applied only to the Auth POST actions that opt in via <c>[TypeFilter]</c>. <c>[ApiController]</c>
/// short-circuits automatic model-state failures before the action runs, returning the
/// framework's own ValidationProblemDetails; this filter replaces only that framework shape
/// with the approved envelope. Other actions/controllers, service ProblemDetails, and
/// FluentValidation JsonResults are left untouched.
/// </summary>
public sealed class AuthValidationEnvelopeFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult
            {
                StatusCode: StatusCodes.Status400BadRequest,
                Value: ValidationProblemDetails problem,
            })
        {
            context.Result = AuthValidationProblemFactory.Create(context.HttpContext, problem.Errors);
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
