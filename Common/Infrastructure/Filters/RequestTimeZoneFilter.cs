using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Common.Infrastructure.Filters;

internal sealed class RequestTimeZoneFilter(ProblemDetailsFactory problemDetailsFactory) : IActionFilter
{
    internal const string HeaderName = "Time-Zone";

    public void OnActionExecuting(ActionExecutingContext context)
    {
        var httpContext = context.HttpContext;
        if (!httpContext.Request.Headers.TryGetValue(HeaderName, out var value))
            return;

        if (value.Count == 1 && TimeZoneInfo.TryFindSystemTimeZoneById(value[0]!, out var zone))
        {
            httpContext.Features.Set(new ResponseTimeZone(zone));
            return;
        }

        var problem = problemDetailsFactory.CreateProblemDetails(httpContext, StatusCodes.Status400BadRequest,
            title: "Invalid Time-Zone header");
        context.Result = new BadRequestObjectResult(problem);
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}

internal sealed record ResponseTimeZone(TimeZoneInfo Zone);
