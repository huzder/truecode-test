using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Common.Infrastructure;

internal sealed class DomainResponseFilter(ProblemDetailsFactory problemDetailsFactory) : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        var value = context.Result switch
        {
            ObjectResult result => result.Value,
            JsonResult result => result.Value,
            _ => null
        };

        if (value is not IDomainResponse response)
            return;

        var status = response.Code;
        if (status >= StatusCodes.Status400BadRequest)
        {
            var problem = problemDetailsFactory.CreateProblemDetails(context.HttpContext, status);
            if (response.Reason is { } reason)
                problem.Extensions["reason"] = reason;

            context.Result = new ObjectResult(problem) { StatusCode = status };
            return;
        }

        if (status < StatusCodes.Status200OK || status is StatusCodes.Status204NoContent
            or StatusCodes.Status205ResetContent or StatusCodes.Status304NotModified)
        {
            context.Result = new StatusCodeResult(status);
            return;
        }

        if (context.Result is ObjectResult objectResult)
            objectResult.StatusCode = status;
        else if (context.Result is JsonResult jsonResult)
            jsonResult.StatusCode = status;
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
